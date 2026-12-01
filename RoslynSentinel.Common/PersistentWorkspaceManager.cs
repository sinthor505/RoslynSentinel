using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Common;

/// <summary>
/// Production <see cref="IWorkspaceManager"/>: loads and mutates a real MSBuild-backed
/// <see cref="Microsoft.CodeAnalysis.Solution"/> on disk. For tests, prefer
/// <c>RoslynSentinel.Tests.Fakes.FakeWorkspaceManager</c> (lightweight, in-memory, throws
/// NotImplementedException on unstubbed members) unless the test specifically needs this class's
/// real load/write/watch behavior against actual files -> in that case use
/// <c>RoslynSentinel.Tests.TestSolutionFixture</c>, which stands up a disposable on-disk copy of
/// the Samples/ContosoOrders scenario and loads it through this class.
/// </summary>
public class PersistentWorkspaceManager : IDisposable, IWorkspaceManager, ISolutionProvider, IManualCircuitBreaker, IAutomaticCircuitBreaker, IUnrecoverableBreaker, IWorkspaceHealthReporter, IWorkspaceMutator, IRateLimiter, ISymbolResolver, IScopedOperationLedger, IWorkspaceReader, IWorkspaceReloadFailureProvider, IEditAttributionLedgerProvider, IEditEffectIndexProvider, IObservedContentLedger, IEdgeGateLeaseSource, IBackgroundReloadSource
{
    private readonly ILogger<IWorkspaceManager> _logger;
    private readonly ActiveToolSurface? _activeToolSurface;
    private MSBuildWorkspace? _workspace;
    private readonly SemaphoreSlim _solutionLock = new(1, 1);
    private FileSystemWatcher? _watcher;
    private readonly List<FileSystemWatcher> _outOfTreeWatchers = new();
    // Keyed by file path: PathComparison.Comparer (OrdinalIgnoreCase), not the default comparer, so
    // a watcher path and a caller path that differ only in casing (c:\ vs C:\) are one entry.
    private readonly ConcurrentDictionary<string, DateTime> _pendingChanges = new(PathComparison.Comparer);
    private readonly List<string> _workspaceLoadErrors = new();
    private readonly ConcurrentBag<string> _externalChanges = new();
    private volatile bool _watcherOverflowed;
    // Set by OnWatcherError so a watcher fault is reported as WatcherError, not WatcherOverflow.
    private volatile bool _watcherErrored;
    // Session-wide fatal latch: set once by ApplyProposedChangesAsync on a confirmed hash-backed
    // drift hit (see docs/current/ideas/closed/idea_external_drift_hard_blocker.md proposal item 2). While
    // true, every mutating call fails immediately via SessionHaltedException, regardless of which
    // file it targets. Cleared only out-of-band via ClearSessionHalt (AdminTools), never
    // by the exception's own throw path.
    private volatile bool _sessionHalted;
    private volatile bool _disposed = false;
    private readonly ConcurrentDictionary<FilePathWrapper, string> _failedChangesCache = new();
    // Per-project Compilation cache (docs/current/proposals/proposal_compilation_cache.md). Invalidated
    // lazily for exactly the project(s) touched by a successful ApplyProposedChangesAsync write;
    // never invalidated eagerly and never scoped solution-wide. Both ReadSource values are unified
    // today (see GetSolutionAsync), same as everywhere else in this class -- the split becomes real
    // once staged writes exist. Keyed by Task, not Compilation, so concurrent callers for the same
    // uncached project await the same in-flight build instead of racing separate ones.
    // TODO _compilationCache has no production readers (GetCompilationAsync callers: 0); see docs/current/INBOX.md
    private readonly ConcurrentDictionary<ProjectId, Task<Compilation>> _compilationCache = new();
    // _internalChanges/_externalChanges are the older path-key + ~5s-freshness-window
    // self-write-suppression mechanism (see OnFileSystemChanged). _knownFileHashes (below) is a
    // newer, content-based check layered IN FRONT of this one, not a replacement -> deliberately,
    // per docs/current/ideas/closed/idea_external_drift_hard_blocker.md's "Decisions" section. The hash check
    // is the authoritative signal for "did this file's content actually change"; these older
    // fields remain unreplaced behind it for now. Do not read the coexistence of both mechanisms
    // as an unintentional half-finished migration -> it is a deliberate staged rollout, and
    // _internalChanges/_externalChanges are an intentional future-removal candidate once the
    // hash-based gate has proven itself in production, not a bug to "clean up" reflexively.
    // Keyed by file path with PathComparison.Comparer: written with the caller's FilePathWrapper
    // casing, read with the watcher's e.FullPath casing -> a default (ordinal) comparer made a
    // c:\ vs C:\ difference miss the self-write suppression and read as external drift.
    private readonly ConcurrentDictionary<string, (DateTime Timestamp, string Content)> _internalChanges = new(PathComparison.Comparer);
    // While the workspace is stale, UndoChange (the only exactRestore caller) is refused like any other
    // source write. Flip to true to let undo through, since it writes back a pre-image this server captured
    // itself. See docs/current/proposals/closed/proposal_workspace_reload_failure_visibility.md slice 3.
    private const bool AllowExactRestoreWhenWorkspaceStale = false;

    /// <summary>Per-instance EOL mode override; the effective mode is this, else <see cref="EolPolicyOptions.Mode"/>. Lets tests pick a mode without touching the static.</summary>
    public EolMode? EolModeOverride { get; set; }

    // Edit attribution ledger, not the scoped operation ledger. Owned here and deliberately not registered in DI,
    // so there is only one live instance; ScopedOperationLedgerEngine has a DI copy that differs from the live one.
    private EditAttributionLedger _editAttributions = new();

    /// <inheritdoc/>
    public EditAttributionLedger EditAttributions => _editAttributions;

    // Edit effect index: symbol-level facts (renamed, removed, moved, ...) committed by the write chokepoint. Owned here like the edit
    // attribution ledger and deliberately not registered in DI, so there is only one live instance.
    private readonly EditEffectIndex _editEffects = new();

    /// <inheritdoc/>
    public EditEffectIndex EditEffects => _editEffects;

    // Content-hash baseline: path (normalized via FilePathWrapper's own case-insensitive, separator-
    // canonicalized equality/hashing) -> SHA-256 of the last content RoslynSentinel itself wrote or
    // loaded for that file. Populated wholesale on LoadSolutionAsync, updated per-file on a
    // successful ApplyProposedChangesAsync write, and consulted first in OnFileSystemChanged: a
    // watcher event whose on-disk hash still matches the recorded hash is provably our own echo or
    // a no-op, regardless of path-key formatting or timing -> see the hard-blocker doc for why this
    // closes a whole class of false positive, not just today's two known bugs.
    private readonly ConcurrentDictionary<FilePathWrapper, string> _knownFileHashes = new();
    // Observed-content ledger: what each agent was last shown per file (SHA-256). NOT the scoped
    // operation ledger and NOT the edit attribution ledger. Not cleared on reload, because the
    // comparison is by content.
    private readonly ConcurrentDictionary<(string AgentKey, FilePathWrapper Path), string> _observedHashes = new();
    // BOM tracking: path (normalized via FilePathWrapper) -> whether the original file on disk
    // has a UTF-8 BOM. Populated wholesale on LoadSolutionAsync, updated per-file on a successful
    // ApplyProposedChangesAsync write (checked by reading the file's first bytes after initial load).
    // Used to preserve the original file's encoding when writing changes back.
    private readonly ConcurrentDictionary<FilePathWrapper, bool> _knownFileBomPresence = new();

    /// <summary>
    /// Changesets rejected by <c>ApplyDiff</c>'s whole-file-rewrite size guard, keyed by a
    /// randomly generated confirmation code. A caller that intended the large rewrite replays
    /// <c>ApplyDiff(action: confirmationCode, confirmationCode: "...")</c> to apply the exact
    /// changeset that was rejected, without resending file content. Entries expire after
    /// <see cref="PendingConfirmationTtl"/> and are swept lazily on each cache/take call.
    /// </summary>
    private readonly ConcurrentDictionary<string, PendingChangeset> _pendingConfirmations = new();
    private static readonly TimeSpan PendingConfirmationTtl = TimeSpan.FromMinutes(10);

    private sealed record PendingChangeset(
        DocumentChangeSet Changes, int RetryCount, bool ValidateOnApply, DateTime ExpiresAtUtc);

    /// <summary>
    /// Caches <paramref name="changes"/> under a fresh confirmation code and returns the code.
    /// Also opportunistically sweeps expired entries so the cache doesn't grow unbounded across
    /// a long-running server session.
    /// </summary>
    public string CachePendingChangeset(DocumentChangeSet changes, int retryCount, bool validateOnApply)
    {
        foreach (var kvp in _pendingConfirmations)
        {
            if (kvp.Value.ExpiresAtUtc <= DateTime.UtcNow)
            {
                _pendingConfirmations.TryRemove(kvp.Key, out _);
            }
        }

        var code = Guid.NewGuid().ToString("N")[..8];
        _pendingConfirmations[code] = new PendingChangeset(changes, retryCount, validateOnApply, DateTime.UtcNow.Add(PendingConfirmationTtl));
        return code;
    }

    /// <summary>
    /// Retrieves and removes the changeset cached under <paramref name="confirmationCode"/>.
    /// Returns null if the code is unrecognized or has expired (one-time use).
    /// </summary>
    public (DocumentChangeSet Changes, int RetryCount, bool ValidateOnApply)? TakePendingChangeset(string confirmationCode)
    {
        if (!_pendingConfirmations.TryRemove(confirmationCode, out var pending))
        {
            return null;
        }

        if (pending.ExpiresAtUtc <= DateTime.UtcNow)
        {
            return null;
        }

        return (pending.Changes, pending.RetryCount, pending.ValidateOnApply);
    }
    private volatile int _workspaceVersion = 0;
    private DateTime _lastLoadedAt = DateTime.MinValue;
    // Unlike _lastLoadedAt (also bumped by in-memory updates and reloads, and set before a failed
    // load is detected), this is set only when LoadSolutionAsync finishes successfully -> it backs
    // LoadState, i.e. "has this process ever had a solution". It also backs GetWorkspaceStatus staleness (measured from
    // this time) and is set by a successful reload swap (SwapInFreshWorkspaceLocked).
    private DateTime? _lastSuccessfulLoadUtc;
    // Counts LoadSolutionAsync calls that are queued for or holding _solutionLock and backs
    // LoadState.LoadInProgress and SolutionLoadStatus. Mutated only under _loadStatusSync (never
    // _solutionLock) via BeginLoadTracking/EndLoadTracking; read lock-free with Volatile.Read.
    private int _loadsInProgress;
    private readonly object _loadStatusSync = new();
    // Outcome of the last finished load (a SolutionLoadStatus value); written before _loadsInProgress falls to zero.
    private int _terminalLoadStatus;
    // Completed when the pending-load count returns to zero; null while no load is pending.
    private TaskCompletionSource? _loadSignal;
    // Failure text of the last finished load, cleared by the next successful one; backs LoadState.LastLoadFailure.
    private string? _lastLoadFailure;
    // Post-write background reloads currently tracked as loads (a subset of _loadsInProgress); lets the load-wait timeout text
    // say that the wait was for such a reload. Interlocked; read lock-free.
    private int _backgroundReloadsInProgress;

    /// <inheritdoc/>
    public bool BackgroundReloadInProgress => Volatile.Read(ref _backgroundReloadsInProgress) > 0;
    // Sticky record of the last failed load/reload, cleared by the next successful full load or reload.
    private WorkspaceReloadFailure? _reloadFailure;
    // Changed .cs files the per-file fold could not read, so CurrentSolution still holds their old text. Non-empty means the
    // workspace is not in sync with disk; a later successful fold of the file, or any successful full load, removes it.
    private readonly ConcurrentDictionary<string, byte> _unfoldedFiles = new(StringComparer.OrdinalIgnoreCase);
    // Paths already refused once with FoldPending since their last fold; a second mismatch for a path in here proceeds with a
    // Finding instead of refusing again. Cleared per path in NoteFileFolded and wholesale in ClearReloadFailure.
    private readonly ConcurrentDictionary<string, byte> _foldRefusedFiles = new(StringComparer.OrdinalIgnoreCase);
    // Per-file UTC time of the last in-memory fold; GetWorkspaceStatus judges a folded file against max(last successful load, this).
    private readonly ConcurrentDictionary<string, DateTime> _foldedAtUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _debounceTimer;
    // Bounded automatic retry of a failed debounce reload; every attempt holds _solutionLock for a full MSBuild load, so keep it bounded.
    private int _debounceRetryCount;
    // 0/1 guard: at most one reload queued after a failed post-write fold (see the finally in ApplyProposedChangesAsync).
    private int _foldFailureReloadQueued;
    private const int MaxDebounceRetries = 1;
    // Delay before the automatic debounce retry (test seam).
    internal int DebounceRetryDelayMs { get; set; } = 3000;

    public SolutionLoadState LoadState => new(SolutionLoadState.ProcessStartedUtc, _lastSuccessfulLoadUtc, Volatile.Read(ref _loadsInProgress) > 0, Volatile.Read(ref _lastLoadFailure));

    /// <summary>The last failed workspace reload, or null when none is recorded.</summary>
    public WorkspaceReloadFailure? ReloadFailure => Volatile.Read(ref _reloadFailure);

    internal void RecordReloadFailure(WorkspaceReloadTriggerKind trigger, string? triggerFile, Exception ex, bool oldWorkspaceKept)
    {
        var previous = Volatile.Read(ref _reloadFailure);
        var record = new WorkspaceReloadFailure(
            trigger,
            triggerFile is null ? null : Path.GetFileName(triggerFile),
            DateTime.UtcNow,
            previous is null ? 1 : previous.Attempts + 1,
            oldWorkspaceKept,
            WorkspaceReloadCause.Sanitize(ex));
        Volatile.Write(ref _reloadFailure, record);
    }

    internal void ClearReloadFailure()
    {
        Volatile.Write(ref _reloadFailure, null);
        _unfoldedFiles.Clear();
        _foldRefusedFiles.Clear();
    }

    /// <summary>True when a changed file could not be read by the per-file fold, so the loaded solution is behind disk for it.</summary>
    internal bool HasUnfoldedFiles => !_unfoldedFiles.IsEmpty;

    // A fold read failed: remember the file and record a sticky SourceFileChange failure naming it (file name only).
    private void RecordUnfoldedFile(string filePath, Exception ex)
    {
        _unfoldedFiles[filePath] = 0;
        RecordReloadFailure(
            WorkspaceReloadTriggerKind.SourceFileChange,
            filePath,
            new InvalidOperationException($"the changed file could not be read for the in-memory update ({ex.GetType().Name}: {ex.Message})"),
            oldWorkspaceKept: true);
    }

    // The file was read (or is gone) so it no longer lags disk. Clears the sticky record when this was the last unfolded
    // file and the record is still the one RecordUnfoldedFile wrote (a later reload failure of another kind is left alone).
    private void NoteFileFolded(string filePath)
    {
        _foldedAtUtc[filePath] = DateTime.UtcNow;
        _foldRefusedFiles.TryRemove(filePath, out _);
        if (_unfoldedFiles.TryRemove(filePath, out _)
            && _unfoldedFiles.IsEmpty
            && Volatile.Read(ref _reloadFailure) is { Trigger: WorkspaceReloadTriggerKind.SourceFileChange })
        {
            ClearReloadFailure();
        }
    }

    public SolutionLoadStatus SolutionLoadStatus => Volatile.Read(ref _loadsInProgress) > 0 ? SolutionLoadStatus.Loading : (SolutionLoadStatus)Volatile.Read(ref _terminalLoadStatus);

    public async Task<SolutionLoadStatus> WaitForLoadAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (SolutionLoadStatus == SolutionLoadStatus.Loading)
        {
            TaskCompletionSource? signal;
            lock (_loadStatusSync)
            {
                signal = _loadSignal;
            }

            if (signal is null)
            {
                // The load finished between the status read and taking the lock; re-check the status.
                continue;
            }

            var remaining = timeout == Timeout.InfiniteTimeSpan
                ? Timeout.InfiniteTimeSpan
                : timeout - System.Diagnostics.Stopwatch.GetElapsedTime(started);
            if (remaining < TimeSpan.Zero && remaining != Timeout.InfiniteTimeSpan)
            {
                return SolutionLoadStatus;
            }

            try
            {
                await signal.Task.WaitAsync(remaining, cancellationToken);
            }
            catch (TimeoutException)
            {
                return SolutionLoadStatus;
            }
        }

        return SolutionLoadStatus;
    }

    // Registers a pending load. Called before the _solutionLock wait so a request that arrives while the
    // load is still queued already sees Loading.
    private void BeginLoadTracking()
    {
        lock (_loadStatusSync)
        {
            if (_loadsInProgress == 0)
            {
                _loadSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            Volatile.Write(ref _loadsInProgress, _loadsInProgress + 1);
        }
    }

    // Records the load outcome, then lowers the pending count; the terminal status is written first so a
    // lock-free reader that sees count 0 never sees a stale terminal status. The signal completes outside
    // the lock, after the caller has released _solutionLock.
    // keepLastFailure: leave _lastLoadFailure as it is (a background reload that failed with the old workspace kept must not
    // erase the text of the last LoadSolution failure).
    private void EndLoadTracking(SolutionLoadStatus terminal, string? failure, bool keepLastFailure = false)
    {
        TaskCompletionSource? toComplete = null;
        lock (_loadStatusSync)
        {
            Volatile.Write(ref _terminalLoadStatus, (int)terminal);
            if (!keepLastFailure)
            {
                Volatile.Write(ref _lastLoadFailure, failure);
            }
            var remaining = _loadsInProgress - 1;
            Volatile.Write(ref _loadsInProgress, remaining);
            if (remaining == 0)
            {
                toComplete = _loadSignal;
                _loadSignal = null;
            }
        }

        toComplete?.TrySetResult();
    }

    // Starts a post-write background reload (the work in body) as a tracked load: the status is already Loading when this returns
    // (Begin runs synchronously, before the pool hop), so the writing call's caller and the next call's read entry see it, and the
    // writing call itself never waits. Every Begin is paired with an End: in the task's finally, or here when the task could not be queued.
    // The terminal status follows the LoadSolutionAsync rule: a reload that fails keeps the old workspace, which stays usable, so
    // it ends Loaded; _lastLoadFailure is left alone (the failure is recorded by RecordReloadFailure in body).
    private void RunTrackedBackgroundReload(Func<Task> body)
    {
        BeginLoadTracking();
        Interlocked.Increment(ref _backgroundReloadsInProgress);
        try
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await body();
                }
                finally
                {
                    EndBackgroundReloadTracking();
                }
            });
        }
        catch
        {
            EndBackgroundReloadTracking();
            throw;
        }
    }

    private void EndBackgroundReloadTracking()
    {
        var terminal = CurrentSolution is { ProjectIds.Count: > 0 } ? SolutionLoadStatus.Loaded : SolutionLoadStatus.Failed;
        EndLoadTracking(terminal, null, keepLastFailure: true);
        Interlocked.Decrement(ref _backgroundReloadsInProgress);
    }

    /// <summary>
    /// Base repository directory used to resolve relative solution paths passed to <see cref="LoadSolutionAsync"/>.
    /// Defaults to <see cref="AppDomain.CurrentDomain"/>'s base directory when not explicitly set
    /// (e.g. via the server's --base-repo-dir startup argument).
    /// </summary>
    public string? BaseRepoDirectory
    {
        get; set;
    }
    // Points at the solution-wide shared instance rather than constructing its own, per
    // docs/current/plans/closed/plan_shared_json_serializer_options.md.
    private static readonly JsonSerializerOptions _jsonOptions = SharedJsonOptions.Default;

    // Guards MSBuildLocator.RegisterInstance, which is process-global and not safe to call
    // from more than one thread at a time (e.g. multiple test fixtures constructing this type
    // concurrently under NUnit's ParallelScope.Fixtures).
    private static readonly Lock MsBuildRegistrationLock = new();

    /// <summary>
    /// Timeout the LoadSolutionAsync overloads without an explicit timeout apply; defaults to
    /// SolutionLoadWait.DefaultTimeout (30 s). Test factories raise it because full/parallel runs
    /// contend on MSBuild loads. It also bounds the wait of GetCurrentSolutionAsync and
    /// ResolveFromWire for a load in progress.
    /// </summary>
    public TimeSpan DefaultLoadTimeout { get; set; } = SolutionLoadWait.DefaultTimeout;

    // In-process edge-gate lease (plan_multi_file_movefile Step 20, D13(f)). Not _solutionLock and not CrossProcessWriteLock: it is a plain
    // in-process object that other writers wait on at the top of ApplyProposedChangesAsync. Tests shorten it via Lease.MaxWait.
    private readonly EdgeGateLease _edgeGateLease = new();

    /// <inheritdoc />
    public EdgeGateLease Lease => _edgeGateLease;

    private readonly IRepoProbe? _repoProbe;

    private readonly IWorkspaceWarmup? _warmup;

    private readonly SentinelConfiguration? _analyzerRuleConfig;

    public PersistentWorkspaceManager(ILogger<IWorkspaceManager> logger, IScopedOperationLedger? ledger = null, ActiveToolSurface? activeToolSurface = null, IRepoProbe? repoProbe = null, SentinelConfiguration? analyzerRuleConfig = null, IWorkspaceWarmup? warmup = null)
    {
        _logger = logger;
        _ledger = ledger ?? new ScopedOperationLedgerEngine();
        _activeToolSurface = activeToolSurface;
        _repoProbe = repoProbe;
        _warmup = warmup;
        _analyzerRuleConfig = analyzerRuleConfig;
        _unrecoverableBreaker = new UnrecoverableCircuitBreaker(logger);
        _mutationBreaker = new MutationCircuitBreaker(logger);
        _orientationBreaker = new OrientationCircuitBreaker(logger, OrientationBreakerOptions.TripThreshold);
        _symbolResolver = new SymbolResolver(this);
        _debounceTimer = new Timer(OnDebounceTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);

        lock (MsBuildRegistrationLock)
        {
            if (!MSBuildLocator.IsRegistered)
            {
                _logger.LogInformation("Registering MSBuild defaults...");
                var instance = MSBuildLocator.RegisterDefaults();
                Debug.WriteLine($"MSBuild: {instance.MSBuildPath}");
                Debug.WriteLine($"Version: {instance.Version}");
            }
        }
    }

    // Delegates to FilePathWrapper.NormalizeWirePath -> the same sanitization every other tool's path
    // argument gets via _workspaceManager.ResolveFromWire -> so LoadSolution doesn't drift from that behavior.
    private static string? SanitizePathArgument(string? path)
    {
        return string.IsNullOrEmpty(path) ? path : FilePathWrapper.NormalizeWirePath(path);
    }

    /// <summary>
    /// Resolves a solution path that may be absolute or relative. Relative paths are checked,
    /// in order, against: the current working directory, <paramref name="baseRepoDirOverride"/>
    /// (if supplied for this call), <see cref="BaseRepoDirectory"/> (the server-wide default set
    /// via --base-repo-dir, if any), and the server's <see cref="AppDomain.CurrentDomain"/> base directory.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="baseRepoDirOverride"/> is supplied but does not exist as a
    /// directory on this host. A caller-supplied override that doesn't exist is treated as a
    /// fabricated/guessed value (e.g. an agent inventing a plausible-looking path instead of
    /// omitting the argument as the tool description recommends for relative paths) rather than
    /// silently discarded -> discarding it would fall through to other candidates and could
    /// resolve to an unintended solution that happens to share the same relative path under a
    /// different base directory, with no error to signal the mismatch.
    /// </exception>
    /// <exception cref="FileNotFoundException">
    /// Thrown when a relative <paramref name="solutionPath"/> does not exist under any of the
    /// candidate directories. Lists every candidate tried so the caller can diagnose a missing
    /// or misconfigured base repo directory.
    /// </exception>
    private string ResolveSolutionPath(string solutionPath, string? baseRepoDirOverride = null)
    {
        solutionPath = SanitizePathArgument(solutionPath) ?? solutionPath;
        baseRepoDirOverride = SanitizePathArgument(baseRepoDirOverride);

        if (string.IsNullOrWhiteSpace(solutionPath) || Path.IsPathRooted(solutionPath))
        {
            return solutionPath;
        }

        if (!string.IsNullOrWhiteSpace(baseRepoDirOverride) && !Directory.Exists(baseRepoDirOverride))
        {
            throw new ArgumentException(
                $"baseRepoDir '{baseRepoDirOverride}' does not exist on this host. If you don't know " +
                "the exact repo root, omit baseRepoDir entirely - LoadSolution resolves a relative " +
                "solutionPath against the server's configured base directory automatically. Do not " +
                "guess or fabricate a path.", nameof(baseRepoDirOverride));
        }

        var candidates = new List<string> { Path.GetFullPath(solutionPath) };

        if (!string.IsNullOrWhiteSpace(baseRepoDirOverride))
        {
            candidates.Add(Path.GetFullPath(Path.Combine(baseRepoDirOverride, solutionPath)));
        }

        if (!string.IsNullOrWhiteSpace(BaseRepoDirectory))
        {
            candidates.Add(Path.GetFullPath(Path.Combine(BaseRepoDirectory, solutionPath)));
        }

        candidates.Add(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, solutionPath)));

        foreach (var candidate in candidates.Distinct())
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        // TODO name ListWorkspaceSolutions (it lists the solutions under the base directory) as an option here once Common
        // has an isCallable gate for tool names; until then only LoadSolution's own parameters are named. The Tried list
        // is the last sentence the path-sanitization tests split on, so keep quote characters out of what follows it.
        throw new ToolNotFoundException(
            $"Could not resolve relative solution path '{solutionPath}'. Tried: {string.Join(", ", candidates.Distinct())}. " +
            $"LoadSolution accepts an absolute path, or a baseRepoDir to resolve the relative path against; --base-repo-dir at server startup sets a default.", missingTargetKind: MissingTargetKinds.File, missingTargetName: solutionPath);
    }

    /// <summary>
    /// Returns a list of files that have been modified externally since the last sync.
    /// </summary>
    public List<string> GetExternalFileChanges()
    {
        return _externalChanges.Distinct(PathComparison.Comparer).ToList();
    }

    // Test-only seam: flags a path as externally drifted so tests can exercise the drift latch, which runs before the stale-read guard in ApplyProposedChangesAsync.
    internal void AddExternalChangeForTest(string path) => _externalChanges.Add(path);

    // Test-only seam: queues a pending external change WITHOUT arming the debounce timer, so tests can drive FlushPendingFoldsAsync directly.
    internal void AddPendingChangeForTest(string path) => _pendingChanges.TryAdd(path, DateTime.UtcNow);

    // Test-only seam: whether a path is still queued in _pendingChanges.
    internal bool IsPendingChangeForTest(string path) => _pendingChanges.ContainsKey(path);

    /// <summary>
    /// Clears the drift list, indicating the AI has acknowledged and synced with disk.
    /// </summary>
    public void ClearExternalFileChanges()
    {
        // ConcurrentBag has no Clear(); swap to a new instance atomically is not possible,
        // so drain it with TryTake instead.
        while (_externalChanges.TryTake(out _)) { }
    }

    /// <summary>
    /// Clears only the specified paths from the external-file-change list; other drift entries remain.
    /// Paths are matched using PathComparison.Comparer (case-insensitive, normalized separators).
    /// </summary>
    public void ClearExternalFileChanges(IReadOnlyCollection<string> paths)
    {
        var toClear = new HashSet<string>(paths, PathComparison.Comparer);
        var keptEntries = new List<string>();
        while (_externalChanges.TryTake(out var entry))
        {
            if (!toClear.Contains(entry))
            {
                keptEntries.Add(entry);
            }
        }
        foreach (var entry in keptEntries)
        {
            _externalChanges.Add(entry);
        }
    }

    /// <summary>
    /// Records the current on-disk content of files the server itself wrote outside the write chokepoint
    /// (for example CreateProject's child process) as their hash baseline, then drops them from the drift list.
    /// With the baseline in place, any later watcher event for these paths hash-matches in OnFileSystemChanged
    /// and is suppressed, so there is no timing race with watcher events that arrive after the writer exits.
    /// Only the listed paths are touched: unrelated drift stays flagged, and _pendingChanges is left alone so
    /// the debounced reload still picks up what was written.
    /// </summary>
    public void RegisterOwnWrites(IReadOnlyCollection<string> paths)
    {
        foreach (var path in paths)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                var key = new FilePathWrapper(path);
                _knownFileHashes[key] = ComputeContentHash(ReadAllTextShared(path));
                if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    _knownFileBomPresence[key] = HasUtf8BomAsync(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/unreadable -> leave unbaselined; a watcher event for it will flag as before.
            }
        }

        ClearExternalFileChanges(paths);
    }

    /// <summary>
    /// True once a confirmed drift hit has tripped the session-wide halt latch. See
    /// <see cref="SessionHaltedException"/> and docs/current/ideas/closed/idea_external_drift_hard_blocker.md.
    /// </summary>
    public bool IsSessionHalted() => _sessionHalted;

    /// <summary>
    /// Out-of-band recovery: clears the session-wide halt latch after a human/operator has
    /// reviewed the drift that tripped it. Deliberately not reachable from the model's normal
    /// tool surface -> only via the Admin-gated AdminTools.
    /// </summary>
    public void ClearSessionHalt()
    {
        _sessionHalted = false;
    }

    // SHA-256 of the given content, hex-encoded lowercase. Cheap relative to the I/O already
    // being done on both the write side (content is already in memory) and the watcher side
    // (which already reads the file to do an equivalent content comparison -> see
    // OnFileSystemChanged). Not a security boundary -> just a fast, collision-safe-enough content
    // fingerprint -> so SHA-256 is used for its BCL support and zero extra dependency, not because
    // cryptographic strength matters here.
    private static string ComputeContentHash(string content) => ContentFingerprint.Compute(content);

    // The text a File.ReadAllText of the written file returns: a verbatim write of text that starts with U+FEFF emits the UTF-8 BOM, which that read drops.
    private static string DiskReadView(string writtenText, bool verbatim) => verbatim && writtenText.Length > 0 && writtenText[0] == '﻿' ? writtenText[1..] : writtenText;

    private static string ObservedAgentKey() => ToolCallContext.Current?.AgentId ?? "";

    public void RecordObserved(FilePathWrapper path, string text) => _observedHashes[(ObservedAgentKey(), path)] = ContentFingerprint.Compute(text);

    internal bool TryGetObservedHash(FilePathWrapper path, out string hash)
    {
        if (_observedHashes.TryGetValue((ObservedAgentKey(), path), out var found))
        {
            hash = found;
            return true;
        }

        hash = "";
        return false;
    }

    // Refreshes the writer's own ledger entry. Update-only by default. Creates the entry only when
    // createIfMissing is true, which the success path passes after the rollback decision (a
    // rolled-back batch creates nothing). The in-loop and rollback refreshes stay update-only.
    private void RefreshObservedForWriter(FilePathWrapper path, string hash, bool createIfMissing = false)
    {
        var key = (ObservedAgentKey(), path);
        if (_observedHashes.TryGetValue(key, out var existing))
        {
            _observedHashes.TryUpdate(key, hash, existing);
        }
        else if (createIfMissing)
        {
            _observedHashes[key] = hash;
        }
    }

    // A removed path has no content any agent can still be measured against: drop it under every agent key.
    private void RemoveObservedForAllAgents(FilePathWrapper path)
    {
        foreach (var key in _observedHashes.Keys.Where(k => k.Path.Equals(path)).ToList())
        {
            _observedHashes.TryRemove(key, out _);
        }
    }

    // Same decoding as File.ReadAllText (UTF-8 default, BOM detection) so hashes/comparisons are
    // byte-identical, but opened FileShare.ReadWrite | Delete: File.ReadAllText uses FileShare.Read, which
    // makes a concurrent File.Delete/rename of the same path by another fixture or process fail with an
    // IOException while this (watcher-thread) read has it open.
    private static string ReadAllTextShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    // The single definition of "this document's in-memory text equals what is on disk", shared by
    // GetContentExternalFileChangesAsync (full scan) and IsTrackedDocumentUnchangedOnDisk (watcher).
    private static bool DocumentTextMatchesDisk(string inMemoryText, string onDiskText)
        => string.Equals(inMemoryText, onDiskText, StringComparison.Ordinal);

    // Watcher-side check for a Changed event on a path with NO recorded baseline hash: true only when
    // the path is a CurrentSolution document whose ALREADY-MATERIALIZED text equals the file on disk,
    // i.e. a timestamp-only touch (nothing to reload, nothing to refuse a write over). Every doubt
    // returns false so the caller falls back to flagging: not a document (.csproj/.slnx), text not
    // materialized (an unloaded FileTextLoader would just re-read disk and always look equal), file
    // locked/missing/unreadable.
    private bool IsTrackedDocumentUnchangedOnDisk(string fullPath)
    {
        try
        {
            var solution = CurrentSolution;
            if (solution is null || FilePathLock.IsLocked(fullPath) || !File.Exists(fullPath))
            {
                return false;
            }

            var documentId = solution.GetDocumentIdsWithFilePath(fullPath).FirstOrDefault();
            if (documentId is null || solution.GetDocument(documentId) is not { } document || !document.TryGetText(out var inMemoryText))
            {
                return false;
            }

            return DocumentTextMatchesDisk(inMemoryText.ToString(), ReadAllTextShared(fullPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Rebuilds _knownFileHashes wholesale from CurrentSolution's just-loaded documents. Must fully
    // reset (clear then repopulate), not merge, so a hash left over from a previous load can never
    // survive a reload and be compared against unrelated new content -> the same "stale state
    // survives reload" shape ClearExternalFileChanges already guards against for _externalChanges.
    // Called with _solutionLock already held (from within LoadSolutionAsync).
    private void PopulateKnownFileHashes()
    {
        _knownFileHashes.Clear();
        _knownFileBomPresence.Clear();
        if (CurrentSolution is not { } solution)
        {
            return;
        }

        foreach (var document in solution.Projects.SelectMany(p => p.Documents))
        {
            if (document.FilePath is null || !File.Exists(document.FilePath))
            {
                continue;
            }

            try
            {
                var content = ReadAllTextShared(document.FilePath);
                var filePath = new FilePathWrapper(document.FilePath);
                _knownFileHashes[filePath] = ComputeContentHash(content);
                // Detect whether the file has a UTF-8 BOM by checking the first three bytes.
                _knownFileBomPresence[filePath] = HasUtf8BomAsync(document.FilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/mid-write (or unreadable) during load -> leave unhashed; the next write or watcher event
                // that touches this path will populate it then.
            }
        }

        // The watcher also reports .csproj/.sln/.slnx, which are not documents and so were never
        // baselined above: a timestamp-only touch of them was flagged as external drift.
        RecordStructuralFileHashes(solution);
    }

    // Baselines the content hash of the given solution's project files and of the solution file(s), so
    // the hash gate suppresses timestamp-only touches of them. Called after a load (PopulateKnownFileHashes)
    // and before a debounce-driven .csproj/.sln reload swaps in its new CurrentSolution. Does not clear or
    // re-hash tracked documents. Hash only (no BOM/EOL): nothing writes these through the document path.
    // Called with _solutionLock already held.
    private void RecordStructuralFileHashes(Solution solution)
    {
        var structuralFilePaths = solution.Projects.Select(p => p.FilePath)
            .Append(SolutionPath)
            .Append(solution.FilePath);
        foreach (var structuralFilePath in structuralFilePaths)
        {
            if (string.IsNullOrEmpty(structuralFilePath) || !File.Exists(structuralFilePath))
            {
                continue;
            }

            try
            {
                _knownFileHashes[new FilePathWrapper(structuralFilePath)] = ComputeContentHash(ReadAllTextShared(structuralFilePath));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/mid-write (or unreadable) during load -> leave unhashed (keeps flagging, the old behavior).
            }
        }
    }

    // Baselines the content hash of the .props/.targets files that triggered a full reload, so a later timestamp-only touch of one
    // is hash-confirmed as a no-op instead of reloading again. Not part of RecordStructuralFileHashes: the build-config files a
    // project imports are not known without evaluating it, so they are baselined lazily, once they have changed. Called with
    // _solutionLock held; never throws on IO errors.
    private void RecordBuildConfigFileHashes(IEnumerable<string> changedPaths)
    {
        foreach (var path in changedPaths)
        {
            if (!WorkspaceStaleText.IsBuildConfigFile(path) || !File.Exists(path))
            {
                continue;
            }

            try
            {
                _knownFileHashes[new FilePathWrapper(path)] = ComputeContentHash(ReadAllTextShared(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/mid-write -> leave unhashed (keeps flagging, the old behavior).
            }
        }
    }

    // A reload that failed because a project file did not load keeps the old workspace, whose baseline hashes are the
    // previous good file content. Without re-baselining, restoring exactly that content is hash-confirmed as a no-op
    // by OnFileSystemChanged, no reload runs, and the sticky failure never clears. Re-hash the project and solution
    // files as they are on disk now (the broken content), so any later edit - including a revert - triggers the
    // reload that clears it. Called with _solutionLock held, from the debounce handler's catch (must not throw).
    private void RebaselineStructuralFileHashesAfterProjectLoadFailure()
    {
        try
        {
            if (CurrentSolution is { } solution)
            {
                RecordStructuralFileHashes(solution);
            }
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Re-baselining project file hashes after a failed reload did not complete.");
            }
        }
    }

    /// <summary>
    /// Returns true if the file at the given path starts with a UTF-8 BOM (0xEF 0xBB 0xBF).
    /// </summary>
    private static bool HasUtf8BomAsync(string filePath)
    {
        try
        {
            using var file = System.IO.File.OpenRead(filePath);
            Span<byte> buffer = stackalloc byte[3];
            int bytesRead = file.Read(buffer);
            return bytesRead == 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF;
        }
        catch
        {
            // If we can't read the file, assume no BOM.
            return false;
        }
    }

    /// <summary>
    /// Compares every tracked document's in-memory text against the bytes currently on disk.
    /// Unlike <see cref="GetExternalFileChanges"/> (which relies on the FileSystemWatcher and can miss
    /// events under overflow), this reads disk directly, so it also catches drift the watcher
    /// never reported.
    /// </summary>
    public async Task<List<string>> GetContentExternalFileChangesAsync(CancellationToken cancellationToken = default)
    {
        var solution = CurrentSolution;
        if (solution is null)
        {
            return [];
        }

        var driftedFiles = new List<string>();
        foreach (var document in solution.Projects.SelectMany(p => p.Documents))
        {
            if (document.FilePath is null || !File.Exists(document.FilePath))
            {
                continue;
            }

            string onDiskText;
            try
            {
                onDiskText = await File.ReadAllTextAsync(document.FilePath, cancellationToken);
            }
            catch (IOException)
            {
                // File locked/being written concurrently -> skip rather than false-positive.
                continue;
            }

            var inMemoryText = (await document.GetTextAsync(cancellationToken)).ToString();
            if (!DocumentTextMatchesDisk(inMemoryText, onDiskText))
            {
                driftedFiles.Add(document.FilePath);
            }
        }

        return driftedFiles;
    }

    public async Task LoadSolutionAsync(string solutionPath, CancellationToken cancellationToken = default)
        => await LoadSolutionAsync(solutionPath, baseRepoDir: null, cancellationToken);

    /// <param name="baseRepoDir">
    /// Optional per-call base directory used to resolve a relative <paramref name="solutionPath"/>.
    /// Takes precedence over the server-wide <see cref="BaseRepoDirectory"/>.
    /// </param>
    public Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, CancellationToken cancellationToken = default)
        => LoadSolutionAsync(solutionPath, baseRepoDir, DefaultLoadTimeout, cancellationToken);

    /// <param name="baseRepoDir">
    /// Optional per-call base directory used to resolve a relative <paramref name="solutionPath"/>.
    /// Takes precedence over the server-wide <see cref="BaseRepoDirectory"/>.
    /// </param>
    /// <param name="timeout">
    /// Covers waiting for the workspace lock and the load itself. When it expires (and the caller's own token
    /// did not) the load is cancelled and <see cref="SolutionLoadTimeoutException"/> is thrown.
    /// </param>
    public Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, TimeSpan timeout, CancellationToken cancellationToken = default)
        => LoadSolutionAsync(solutionPath, baseRepoDir, timeout, WorkspaceReloadTriggerKind.ExplicitLoad, cancellationToken);

    /// <param name="baseRepoDir">
    /// Optional per-call base directory used to resolve a relative <paramref name="solutionPath"/>.
    /// Takes precedence over the server-wide <see cref="BaseRepoDirectory"/>.
    /// </param>
    /// <param name="timeout">
    /// Covers waiting for the workspace lock and the load itself. When it expires (and the caller's own token
    /// did not) the load is cancelled and <see cref="SolutionLoadTimeoutException"/> is thrown.
    /// </param>
    /// <param name="trigger">
    /// The <see cref="WorkspaceReloadTriggerKind"/> a failure is recorded under: ExplicitLoad for tool calls,
    /// StartupLoad for the startup auto-load.
    /// </param>
    // The trigger overload is on the concrete manager only (not IWorkspaceMutator) because only the startup caller needs it.
    public async Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, TimeSpan timeout, WorkspaceReloadTriggerKind trigger, CancellationToken cancellationToken = default)
    {
        solutionPath = ResolveSolutionPath(solutionPath, baseRepoDir);

        // Created before BeginLoadTracking so a bad timeout value (CancelAfter throws) cannot leave a pending
        // load registered. The token covers BOTH the _solutionLock wait and OpenSolutionAsync.
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        var loadToken = timeoutCts.Token;

        // Register as a pending load BEFORE waiting for _solutionLock, so a request arriving while this
        // load is still queued already sees SolutionLoadStatus.Loading.
        BeginLoadTracking();
        var terminal = SolutionLoadStatus.Failed;
        string? failure = null;
        var failureRecorded = false;
        try
        {
            await _solutionLock.WaitAsync(loadToken);
            try
            {
                var loadStopwatch = System.Diagnostics.Stopwatch.StartNew();
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Loading solution: {SolutionPath}", solutionPath);
                }

                // Build the new workspace beside the old one and swap only after the open produced a solution:
                // a failed or cancelled explicit load must not destroy a previously good solution.
                // Same MSBuild properties as before: suppress NuGet audit (NU1901-NU1904), which blocks design-time loads.
                var newWorkspace = MSBuildWorkspace.Create(new Dictionary<string, string>
                {
                    { "NuGetAudit", "false" },
                    { "NuGetAuditLevel", "critical" }
                });
                _workspaceLoadErrors.Clear();
                var projectFailures = new ProjectLoadFailureCollector();
                newWorkspace.RegisterWorkspaceFailedHandler((d) =>
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        _logger.LogWarning("Workspace error: {Message}", d.Diagnostic.Message);
                    }
                    _workspaceLoadErrors.Add(d.Diagnostic.Message);
                    projectFailures.Observe(d.Diagnostic);
                });

                var hadUsableSolution = CurrentSolution is { ProjectIds.Count: > 0 };
                Solution opened;
                try
                {
                    opened = await OpenSolutionOverride(newWorkspace, solutionPath, loadToken);
                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Solution loaded with {ProjectCount} projects in {ElapsedMs} ms.", opened.ProjectIds.Count, loadStopwatch.ElapsedMilliseconds);
                    }
                }
                catch (Exception) when (timeoutCts.IsCancellationRequested)
                {
                    // A cancelled load (timeout or caller cancel) must stop here instead of being turned into a
                    // "partial solution" by the catch-all below. The old workspace was never touched.
                    newWorkspace.Dispose();
                    throw;
                }
                catch (Exception ex)
                {
                    if (_logger.IsEnabled(LogLevel.Error))
                    {
                        _logger.LogError(ex, "Failed to open solution '{SolutionPath}'. Some projects might not load correctly.", solutionPath);
                    }
                    _workspaceLoadErrors.Add($"Failed to open solution: {ex.Message}");
                    RecordReloadFailure(trigger, Path.GetFileName(solutionPath), ex, oldWorkspaceKept: hadUsableSolution);
                    failureRecorded = true;
                    if (hadUsableSolution)
                    {
                        // Keep the previously loaded solution and workspace untouched; report the failure to the caller.
                        newWorkspace.Dispose();
                        // TODO a load failure is not a lookup miss (inventory C5b); it is coded NotFound through ToolNotFoundException; reclassify when a load-failure code exists.
                        throw new ToolNotFoundException($"Solution '{solutionPath}' failed to load: {string.Join(" ", _workspaceLoadErrors)} The previously loaded solution is still active.", missingTargetKind: MissingTargetKinds.File, missingTargetName: solutionPath);
                    }

                    // First load: even if the solution fails to open, keep the partial solution if any (existing behaviour).
                    opened = newWorkspace.CurrentSolution;
                    if (opened.ProjectIds.Count == 0 && _workspaceLoadErrors.Count == 0)
                    {
                        _workspaceLoadErrors.Add($"Solution '{solutionPath}' opened but no projects were found. This often indicates MSBuild errors. Check server logs for details.");
                    }
                }

                if (!failureRecorded && projectFailures.HasFailures)
                {
                    // The open returned a solution in which at least one project failed to load (no throw, that project has
                    // no documents). An explicit load still swaps it in, like any partial load, but reports the failure so
                    // the workspace is flagged stale; the next fully clean load clears it. The debounce reload keeps the old
                    // workspace instead (OpenFreshWorkspaceAsync), because there nobody asked to replace a good solution.
                    RecordReloadFailure(trigger, Path.GetFileName(solutionPath), new ProjectLoadFailedException(projectFailures.Describe()), oldWorkspaceKept: false);
                    failureRecorded = true;
                }

                // SolutionPath must be set before the swap: RecordStructuralFileHashes reads it.
                var previousSolutionPath = SolutionPath;
                SolutionPath = solutionPath;
                try
                {
                    // clearReloadFailure: false - this method clears the record itself below, only on a full success
                    // (a partial load keeps its ExplicitLoad failure).
                    SwapInFreshWorkspaceLocked(newWorkspace, opened, pruneInternalChanges: false, clearReloadFailure: false);
                }
                catch
                {
                    if (!ReferenceEquals(_workspace, newWorkspace))
                    {
                        newWorkspace.Dispose();
                    }
                    throw;
                }

                // A different solution replaced the loaded one: the held edit effects name the old solution's symbols and files, so they go before the
                // new solution's blobs are seeded (SeedEditEffectsInBackground, below). A reload of the same solution keeps them. After the swap, so a
                // load that failed and kept the old workspace keeps its effects too. No new lock: we already hold _solutionLock, and the index's own gate
                // is a leaf (the chokepoint appends to it under _solutionLock the same way), so the order _solutionLock -> index gate is unchanged.
                // TODO a seeding task still running from the previous load can add the old solution's effects after this clear (bounded by the seeder's 5 s budget); give the seeder a per-load generation if that shows up.
                if (previousSolutionPath is not null && !IsSameSolutionFile(previousSolutionPath, solutionPath))
                {
                    _editEffects.Clear();
                }

                // TODO an open that succeeds with zero projects still replaces a previously good solution (same as before this change); consider keeping the old one.
                var solutionDirectory = Path.GetDirectoryName(solutionPath)!;
                // The repo whose commits decide binary staleness is the loaded solution's, not the binary's location.
                ServerBinaryStaleness.LoadedSolutionDirectory = solutionDirectory;
                SetupWatcher(solutionDirectory);
                SetupOutOfTreeWatchers(solutionDirectory);

                // A full reload re-derives CurrentSolution from disk, so any drift flagged against the
                // previous in-memory state is stale by construction -> otherwise a flag raised before
                // the reload permanently blocks writes to that file for the rest of the session, since
                // a reload does not drain _externalChanges by itself; the ClearExternalFileChanges call
                // just below does.
                ClearExternalFileChanges();

                // The recorded file moves (old path -> new path) describe the previous load's files.
                FileMoveMemory.Shared.Clear();

                // Rebuild the content-hash baseline from what was just loaded -> same "full reset, not
                // just added-to" requirement as ClearExternalFileChanges just above, so a stale hash
                // from a previous load never survives a reload and is compared against genuinely new
                // content.
                PopulateKnownFileHashes();

                // OpenSolutionAsync throwing (e.g. solutionPath doesn't exist on disk) previously left
                // _workspaceLoadErrors populated but returned normally, so a bad path silently reported
                // success with an empty CurrentSolution. Surface it as a real failure instead -> the
                // LoadSolution tool wrapper's catch block already turns a thrown ToolException into a
                // correct IsError=true SentinelCallToolResult.
                if (CurrentSolution == null || CurrentSolution.ProjectIds.Count == 0)
                {
                    var detail = _workspaceLoadErrors.Count > 0
                        ? string.Join(" ", _workspaceLoadErrors)
                        : "no projects were found.";
                    // TODO a load failure is not a lookup miss (inventory C5b); it is coded NotFound through ToolNotFoundException; reclassify when a load-failure code exists.
                    throw new ToolNotFoundException($"Solution '{solutionPath}' failed to load: {detail}", missingTargetKind: MissingTargetKinds.File, missingTargetName: solutionPath);
                }

                _lastSuccessfulLoadUtc = DateTime.UtcNow;
                // A partial load (open threw but projects remain) keeps its failure record; only a full success clears it.
                if (!failureRecorded)
                {
                    ClearReloadFailure();
                }
                terminal = SolutionLoadStatus.Loaded;
                SweepLargeResultsInBackground(GetSolutionRoot());
                // Runtime state retention for operation and validation blobs; build instances are swept from BuildIsolation.GetArtifactsPath.
                SweepRuntimeStateInBackground(GetSolutionRoot());
                SeedEditEffectsInBackground(GetSolutionRoot());
                if (CurrentSolution is { } warmSolution) { _warmup?.OnSolutionLoaded(warmSolution, _workspaceVersion); }
                AttachAnalyzerRuleStore(GetSolutionRoot());
                // Fire-and-forget: the repo probe is never awaited here and the load response does not depend on it (McpServerStatus is its only waiter).
                // A null probe (no IRepoProbe registered) means no probe.
                _repoProbe?.StartRepoProbe(solutionDirectory);
            }
            finally
            {
                _solutionLock.Release();
            }
        }
        catch (Exception) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Our own timeout fired (not the caller's token): report it as a timeout with an actionable message.
            failure = SolutionNotLoadedMessage.LoadCancelledAfterTimeout(timeout);
            var timeoutException = new SolutionLoadTimeoutException(failure);
            RecordReloadFailure(trigger, Path.GetFileName(solutionPath), timeoutException, oldWorkspaceKept: CurrentSolution is { ProjectIds.Count: > 0 });
            throw timeoutException;
        }
        catch (Exception ex)
        {
            failure = WorkspaceReloadCause.Sanitize(ex.Message);
            if (!failureRecorded)
            {
                RecordReloadFailure(trigger, Path.GetFileName(solutionPath), ex, oldWorkspaceKept: CurrentSolution is { ProjectIds.Count: > 0 });
            }
            throw;
        }
        finally
        {
            // A reload that fails or is cancelled before assigning a new snapshot leaves the earlier usable
            // solution in place -> keep reporting Loaded for it.
            if (terminal == SolutionLoadStatus.Failed && CurrentSolution is { ProjectIds.Count: > 0 })
            {
                terminal = SolutionLoadStatus.Loaded;
            }

            EndLoadTracking(terminal, failure);
        }
    }

    private void SweepLargeResultsInBackground(string? solutionRoot)
    {
        if (string.IsNullOrWhiteSpace(solutionRoot))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var deleted = LargeResultHelper.SweepExpired(solutionRoot, TimeSpan.FromDays(LargeResultHelper.RetentionDays));
                if (deleted > 0)
                {
                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Swept {DeletedCount} expired large result files from {SolutionRoot}", deleted, solutionRoot);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Large-result sweep failed under {Root}", solutionRoot);
            }
        });
    }

    private void SweepRuntimeStateInBackground(string? solutionRoot)
    {
        if (string.IsNullOrWhiteSpace(solutionRoot))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var operations = RuntimeStateRetention.SweepOperations(solutionRoot, RuntimeStateRetention.OperationsMaxAge, RuntimeStateRetention.OperationsMaxCount);
                var validation = RuntimeStateRetention.SweepValidation(solutionRoot, RuntimeStateRetention.ValidationMaxAge);
                if ((operations + validation) > 0 && _logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Swept {OperationCount} operation blobs and {ValidationCount} validation files from {SolutionRoot}", operations, validation, solutionRoot);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Runtime-state sweep failed under {Root}", solutionRoot);
            }
        });
    }

    // True when both paths name the same solution file: full paths (separators and relative segments normalised) compared with the repo's
    // path comparison (case-insensitive), not ordinal string equality. A path that cannot be normalised is compared as given.
    private static bool IsSameSolutionFile(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), PathComparison.Comparison);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(left, right, PathComparison.Comparison);
        }
    }

    /// <summary>Applies the disabled analyzer rules persisted under the solution root (.roslynsentinel/analyzer-rules.json) and makes later rule changes persist there.</summary>
    private void AttachAnalyzerRuleStore(string? solutionRoot)
    {
        if (_analyzerRuleConfig is null || string.IsNullOrWhiteSpace(solutionRoot))
        {
            return;
        }

        _analyzerRuleConfig.AttachStore(new AnalyzerRuleStore(solutionRoot, _logger));
    }

    // Reads the last hour of operation blobs into the edit effect index (EditEffectSeeder), so an agent's own renames and removals from before a
    // server restart still explain a not-found. Off the load path and outside every lock: the load response never waits for it, and the
    // index has its own gate. Fail-open (the seeder never throws; the catch is for a thread-pool fault only).
    private void SeedEditEffectsInBackground(string? solutionRoot)
    {
        if (string.IsNullOrWhiteSpace(solutionRoot))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var offered = EditEffectSeeder.Seed(_editEffects, solutionRoot, DateTime.UtcNow);
                if (offered > 0 && _logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Seeded the edit effect index with {EffectCount} effect(s) from recent operation blobs under {SolutionRoot}", offered, solutionRoot);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Edit effect seeding failed under {Root}", solutionRoot);
            }
        });
    }

    // Filename patterns the solution and out-of-tree watchers subscribe to (FileSystemWatcher.Filters).
    // .props/.targets cover Directory.Build.props, Directory.Build.targets and Directory.Packages.props; a change to one takes the full reload like a .csproj.
    internal static readonly string[] WatchedFilePatterns = { "*.cs", "*.csproj", "*.sln", "*.slnx", "*.props", "*.targets" };

    // True when the file extension (with the dot) is one OnFileSystemChanged acts on; must stay in step with WatchedFilePatterns.
    // TODO derive IsWatchedExtension from WatchedFilePatterns (single definition)
    internal static bool IsWatchedExtension(string extension)
        => extension.ToLowerInvariant() is ".cs" or ".csproj" or ".sln" or ".slnx" or ".props" or ".targets";

    // Directory-segment names whose contents are never watched (build output, VCS, IDE, packages, harness clones).
    private static readonly string[] IgnoredWatcherDirectoryNames = { "bin", "obj", ".git", ".vs", "node_modules", "Worktree" };

    // True when any DIRECTORY segment of the path equals an ignored name. The final file-name segment is
    // excluded, so a file called "obj.cs" is not ignored.
    internal static bool IsIgnoredWatcherPath(string fullPath)
    {
        var segments = fullPath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segments.Length - 1; i++)
        {
            foreach (var ignored in IgnoredWatcherDirectoryNames)
            {
                if (string.Equals(segments[i], ignored, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void SetupWatcher(string directory)
    {
        _watcher?.Dispose();
        _watcher = new FileSystemWatcher(directory)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
            InternalBufferSize = 64 * 1024
        };
        _watcher.Filters.Clear();
        foreach (var pattern in WatchedFilePatterns)
        {
            _watcher.Filters.Add(pattern);
        }

        _watcher.Changed += OnFileSystemChanged;
        _watcher.Created += OnFileSystemChanged;
        _watcher.Deleted += OnFileSystemChanged;
        _watcher.Renamed += OnFileSystemChanged;
        _watcher.Error += OnWatcherError;
        _watcher.EnableRaisingEvents = true;
    }

    // The main watcher only covers the solution directory's own subtree
    // (SetupWatcher(Path.GetDirectoryName(solutionPath))). A project or document referenced from
    // outside that tree -> a linked file, a shared project pulled in via a relative "..\" path, a
    // solution folder pointing elsewhere -> is invisible to it: edits there never populate
    // _externalChanges and the drift write-guard in ApplyProposedChangesAsync never fires for
    // them either, so reads would silently serve stale content indefinitely. This sets up one
    // extra watcher per distinct out-of-tree project directory found in the freshly loaded
    // solution, deduped to the shortest common ancestor so a project nested inside another
    // watched project's directory doesn't get its own redundant watcher.
    private void SetupOutOfTreeWatchers(string solutionDirectory)
    {
        foreach (var watcher in _outOfTreeWatchers)
        {
            watcher.Dispose();
        }
        _outOfTreeWatchers.Clear();

        if (CurrentSolution is null)
        {
            return;
        }

        var solutionDirFull = Path.GetFullPath(solutionDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var outOfTreeDirs = CurrentSolution.Projects
            .Select(p => p.FilePath)
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => Path.GetDirectoryName(p!))
            .Where(d => !string.IsNullOrEmpty(d))
            .Select(d => Path.GetFullPath(d!).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .Where(d => !IsUnderDirectory(d, solutionDirFull))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Drop any directory that is itself a subdirectory of another candidate -> the parent's
        // recursive watcher already covers it.
        var roots = outOfTreeDirs
            .Where(d => !outOfTreeDirs.Any(other =>
                !string.Equals(other, d, StringComparison.OrdinalIgnoreCase) && IsUnderDirectory(d, other)))
            .ToList();

        foreach (var dir in roots)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            try
            {
                var watcher = new FileSystemWatcher(dir)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    InternalBufferSize = 64 * 1024
                };
                watcher.Filters.Clear();
                foreach (var pattern in WatchedFilePatterns)
                {
                    watcher.Filters.Add(pattern);
                }

                watcher.Changed += OnFileSystemChanged;
                watcher.Created += OnFileSystemChanged;
                watcher.Deleted += OnFileSystemChanged;
                watcher.Renamed += OnFileSystemChanged;
                watcher.Error += OnWatcherError;
                watcher.EnableRaisingEvents = true;

                _outOfTreeWatchers.Add(watcher);

                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Watching out-of-tree project directory: {Directory}", dir);
                }
            }
            catch (Exception ex)
            {
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning(ex, "Failed to set up watcher for out-of-tree directory {Directory}", dir);
                }
            }
        }
    }

    internal static bool IsUnderDirectory(string candidate, string root)
    {
        var rootWithSep = root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
    }

    // FileSystemWatcher has a fixed-size internal buffer; a burst of changes arriving faster
    // than we can drain them (bulk git checkout, a codetransform touching hundreds of files, etc.)
    // overflows it and the OS silently drops the events -> Changed/Created/Deleted/Renamed
    // simply never fire for them. Without this handler that loss was invisible: CurrentSolution
    // would keep serving whatever it last had, forever, with no drift recorded and nothing to
    // reconcile. We don't know which files were affected, so -> same as a .sln change -> force a
    // full reload rather than silently continuing on stale content.
    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        if (_logger.IsEnabled(LogLevel.Error))
        {
            _logger.LogError(e.GetException(), "FileSystemWatcher error - file change notifications may have been lost. Forcing a full solution reload.");
        }

        _watcherErrored = true;
        _watcherOverflowed = true;
        _debounceTimer.Change(500, Timeout.Infinite);
    }

    private void OnFileSystemChanged(object sender, FileSystemEventArgs e)
    {
        if (!IsWatchedExtension(Path.GetExtension(e.FullPath)))
        {
            return;
        }

        // Path check comes first, before any file I/O: bin/obj/Worktree output floods the watcher, and
        // skipping it here keeps the watcher buffer draining instead of touching disk for every event.
        if (IsIgnoredWatcherPath(e.FullPath))
        {
            return;
        }

        // ── Content-hash baseline gate (layered in FRONT of the older path-key/timestamp check
        // below -> see _knownFileHashes's declaration-site comment for why both exist) ──────────
        // Only meaningful for Changed/Created, which have real on-disk content to compare;
        // Renamed/Deleted fall through to the older check unchanged, same as that check already
        // treats them specially.
        if (e.ChangeType is WatcherChangeTypes.Changed or WatcherChangeTypes.Created)
        {
            var hashKey = new FilePathWrapper(e.FullPath);
            if (_knownFileHashes.TryGetValue(hashKey, out var recordedHash))
            {
                try
                {
                    if (FilePathLock.IsLocked(e.FullPath))
                    {
                        // Write in flight for this exact path -> same race the older check guards
                        // against below; skip the verification read rather than race the writer's
                        // open handle.
                        return;
                    }

                    // Throws here are common if the watcher checks are fill in response to the server writing it, and does not indicate a problem. The exception will be caught and handled.
                    var onDiskContent = File.Exists(e.FullPath) ? ReadAllTextShared(e.FullPath) : null;
                    var onDiskHash = onDiskContent is null ? null : ComputeContentHash(onDiskContent);
                    if (_logger.IsEnabled(LogLevel.Debug))
                    {
                        _logger.LogDebug(
                            "Drift hash check for {PathKey}: recorded={RecordedHash} onDisk={OnDiskHash} match={Match}",
                            hashKey, recordedHash, onDiskHash ?? "(missing)", onDiskHash == recordedHash);
                    }
                    if (onDiskHash == recordedHash)
                    {
                        // Hash-confirmed no-op or echo of our own write -> never flag as drift,
                        // regardless of what the older path-key/timestamp check below would decide.
                        return;
                    }
                }
                catch (IOException)
                {
                    // Locked/being written concurrently -> can't verify; assume it's our own write
                    // in progress rather than false-positive an external edit, matching the older
                    // check's identical fallback below.
                    return;
                }
            }
            else if (e.ChangeType is WatcherChangeTypes.Changed && IsTrackedDocumentUnchangedOnDisk(e.FullPath))
            {
                // No baseline hash (so the gate above could not run), but the file is a workspace
                // document whose in-memory text already equals the disk -> a timestamp-only touch, not
                // drift. Deliberately NOT recording a baseline here: a first event cannot tell a real
                // edit from a touch. Created/Deleted/Renamed and non-document files keep flagging.
                return;
            }
        }

        // Ignore files written by ApplyProposedChangesAsync -> they are already reflected in
        // the in-memory workspace and a redundant reload would hold _solutionLock for tens of
        // seconds, starving every other caller. Path+timing alone isn't enough to tell our own
        // write apart from a human editing the same file within the suppression window, so we
        // also verify the on-disk content still matches what we wrote (Changed/Created events);
        // Renamed always falls through as real (no content to compare, and always someone else's
        // action -> nothing in this codebase renames a tracked file directly outside a rename-shaped
        // multi-file apply that writes both paths' *content*, not a rename). Deleted gets its own
        // narrower check just below, for a genuine tracked delete via deletePaths.
        if (_internalChanges.TryGetValue(e.FullPath, out var recordedChange) &&
            (DateTime.UtcNow - recordedChange.Timestamp).TotalSeconds < 5)
        {
            if (e.ChangeType is WatcherChangeTypes.Deleted && recordedChange.Content.Length == 0 && !File.Exists(e.FullPath))
            {
                // Our own tracked delete (ApplyProposedChangesAsync's deletePaths branch records
                // an empty-string sentinel before deleting -> see its call site). Content can't be
                // compared the way Changed/Created is, but "we just deleted this path ourselves,
                // recently, and it's still gone" is unambiguous enough to suppress without a false
                // positive risk that matters here -> unlike Changed/Created, nothing else could have
                // legitimately produced a content match to check against for a delete.
                return;
            }
            else if (e.ChangeType is WatcherChangeTypes.Renamed or WatcherChangeTypes.Deleted)
            {
                // Fall through -> treat as a real external change.
            }
            else if (FilePathLock.IsLocked(e.FullPath))
            {
                // A write to this exact path is still in flight -> reading now would race the
                // writer's open handle. Skip the verification read entirely rather than let it
                // throw; this is our own write in progress, not a false-positive external edit.
                return;
            }
            else
            {
                try
                {
                    var onDiskContent = File.Exists(e.FullPath) ? ReadAllTextShared(e.FullPath) : null;
                    if (onDiskContent == recordedChange.Content)
                    {
                        return;
                    }
                }
                catch (IOException)
                {
                    // File locked/being written concurrently -> can't verify, assume it's our
                    // own write in progress rather than false-positive an external edit.
                    return;
                }
            }
        }

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug(
                "Flagging external drift for {PathKey} (ChangeType={ChangeType}) - hash gate found no recorded baseline or a mismatch, falling through to path-key/timestamp tracking.",
                e.FullPath, e.ChangeType);
        }

        _pendingChanges[e.FullPath] = DateTime.UtcNow;
        _externalChanges.Add(e.FullPath);
        _debounceTimer.Change(500, Timeout.Infinite);
    }

    internal static WorkspaceReloadTriggerKind ClassifyReloadTrigger(IReadOnlyList<string> changes, bool watcherErrored, bool overflowed, out string? triggerFile)
    {
        if (watcherErrored)
        {
            triggerFile = null;
            return WorkspaceReloadTriggerKind.WatcherError;
        }

        if (overflowed)
        {
            triggerFile = null;
            return WorkspaceReloadTriggerKind.WatcherOverflow;
        }

        foreach (var path in changes)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".sln" or ".slnx")
            {
                triggerFile = Path.GetFileName(path);
                return WorkspaceReloadTriggerKind.SolutionFileChange;
            }
        }

        foreach (var path in changes)
        {
            if (string.Equals(Path.GetExtension(path), ".csproj", StringComparison.OrdinalIgnoreCase) || WorkspaceStaleText.IsBuildConfigFile(path))
            {
                triggerFile = Path.GetFileName(path);
                return WorkspaceReloadTriggerKind.ProjectFileChange;
            }
        }

        triggerFile = changes.Count > 0 ? Path.GetFileName(changes[0]) : null;
        return WorkspaceReloadTriggerKind.SourceFileChange;
    }

    // Read-path fold for one file. Lock rules: (a) _solutionLock is taken first, then the OS write lock, never the reverse;
    // (b) the OS lock is a FileShare.None FileStream and NOT re-entrant, so it is taken only at this entry point and in
    // FlushPendingFoldsAsync, never inside ApplyInMemoryDocumentUpdatesAsync and never from a region already holding it;
    // (c) it is never held across compile validation or a full MSBuild reload. Never throws on IO errors.
    public async Task SyncFileFromDiskIfStaleAsync(FilePathWrapper path, CancellationToken ct)
    {
        if (CurrentSolution is null)
        {
            return;
        }

        try
        {
            await _solutionLock.WaitAsync(ct);
            try
            {
                var solution = CurrentSolution;
                if (solution is null)
                {
                    return;
                }

                var documentId = solution.GetDocumentIdsWithFilePath(path).FirstOrDefault();
                if (documentId is null)
                {
                    return;
                }

                var diskText = await FileIoHelper.ReadAllTextIfExistsAsync(path, ct);
                if (diskText is null)
                {
                    return;
                }

                var memoryText = (await solution.GetDocument(documentId)!.GetTextAsync(ct)).ToString();
                if (string.Equals(memoryText, diskText, StringComparison.Ordinal))
                {
                    return;
                }

                WriteLockLease? lease = null;
                var lockRoot = WriteLockRoot();
                if (lockRoot is not null)
                {
                    var ctx = ToolCallContext.Current;
                    var holder = new WriteLockHolder(ctx?.SessionId, ctx?.AgentId, ctx?.ToolName ?? "FoldOnRead", ctx?.Reason, DateTime.UtcNow);
                    var acquired = await CrossProcessWriteLock.AcquireAsync(lockRoot, holder, WriteLockOptions.FoldOnReadWait, ct);
                    if (!acquired.Acquired)
                    {
                        return;
                    }

                    lease = acquired.Lease;
                }

                try
                {
                    var needsReload = await ApplyInMemoryDocumentUpdatesAsync(new List<string> { (string)path }, CancellationToken.None);
                    if (needsReload)
                    {
                        // The debounce path owns reloads; the path stays queued.
                        return;
                    }

                    Interlocked.Increment(ref _workspaceVersion);
                }
                finally
                {
                    if (lease is not null)
                    {
                        await lease.DisposeAsync();
                    }
                }

                _pendingChanges.TryRemove((string)path, out _);
            }
            finally
            {
                _solutionLock.Release();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Read path: a vanished or unreadable file must not fail the read; nothing is folded.
        }
    }

    // Folds every queued external change in one pass, with the same lock rules (a)-(c) as SyncFileFromDiskIfStaleAsync.
    // A full reload, a watcher overflow, a busy lock or a missing solution leaves everything queued for the debounce handler.
    // Never throws on IO errors.
    public async Task FlushPendingFoldsAsync(CancellationToken ct)
    {
        if (_pendingChanges.IsEmpty)
        {
            return;
        }

        try
        {
            await _solutionLock.WaitAsync(ct);
            try
            {
                var snapshot = _pendingChanges.Keys.ToList();
                if (CurrentSolution is null || _watcherOverflowed || RequiresFullReload(snapshot))
                {
                    return;
                }

                WriteLockLease? lease = null;
                var lockRoot = WriteLockRoot();
                if (lockRoot is not null)
                {
                    var ctx = ToolCallContext.Current;
                    var holder = new WriteLockHolder(ctx?.SessionId, ctx?.AgentId, ctx?.ToolName ?? "FoldOnRead", ctx?.Reason, DateTime.UtcNow);
                    var acquired = await CrossProcessWriteLock.AcquireAsync(lockRoot, holder, WriteLockOptions.FoldOnReadWait, ct);
                    if (!acquired.Acquired)
                    {
                        return;
                    }

                    lease = acquired.Lease;
                }

                try
                {
                    foreach (var changed in snapshot)
                    {
                        _pendingChanges.TryRemove(changed, out _);
                    }

                    bool needsReload;
                    try
                    {
                        needsReload = await ApplyInMemoryDocumentUpdatesAsync(snapshot, CancellationToken.None);
                    }
                    catch
                    {
                        // Put the paths back so the debounce handler still folds them.
                        foreach (var changed in snapshot)
                        {
                            _pendingChanges.TryAdd(changed, DateTime.UtcNow);
                        }

                        throw;
                    }

                    if (needsReload)
                    {
                        foreach (var changed in snapshot)
                        {
                            _pendingChanges.TryAdd(changed, DateTime.UtcNow);
                        }

                        return;
                    }

                    Interlocked.Increment(ref _workspaceVersion);
                }
                finally
                {
                    if (lease is not null)
                    {
                        await lease.DisposeAsync();
                    }
                }
            }
            finally
            {
                _solutionLock.Release();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Read path: nothing is folded; the changes stay queued for the debounce handler.
        }
    }

    // True when a change set needs a full solution reload: a .sln/.slnx, a .csproj, or a build config file (.props/.targets)
    // that can change any project's evaluation. A changed .csproj cannot be reopened per project (OpenProjectAsync throws
    // "already part of the workspace"), and the full reload also refreshes the structural file hashes.
    private static bool RequiresFullReload(IEnumerable<string> changes)
    {
        foreach (var path in changes)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is (".sln" or ".slnx") || ext == ".csproj" || WorkspaceStaleText.IsBuildConfigFile(path))
            {
                return true;
            }
        }

        return false;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("AsyncUsage", "AsyncFixer03:Fire-and-forget async-void methods or delegates", Justification = "Event handler")]
    private async void OnDebounceTimerElapsed(object? state)
    {
        if (_disposed)
        {
            return;
        }

        List<string> changes = [];
        bool overflowed = false;
        bool watcherErrored = false;
        bool acquired = false;
        try
        {
            await _solutionLock.WaitAsync();
            acquired = true;
            changes = _pendingChanges.Keys.ToList();
            _pendingChanges.Clear();
            overflowed = _watcherOverflowed;
            _watcherOverflowed = false;
            watcherErrored = _watcherErrored;
            _watcherErrored = false;

            if (_workspace == null || CurrentSolution == null)
            {
                return;
            }

            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Processing {Count} file system changes and reloading solution if necessary...", changes.Count);
            }

            bool solutionNeedsReload = overflowed || RequiresFullReload(changes);

            if (solutionNeedsReload)
            {
                _logger.LogInformation(overflowed ? "Reloading entire solution (watcher overflow - change set unknown)..." : "Reloading entire solution...");
                var slnPath = _workspace.CurrentSolution.FilePath;
                if (!string.IsNullOrEmpty(slnPath))
                {
                    // Reload into a fresh MSBuildWorkspace rather than reusing _workspace: if
                    // OpenSolutionAsync throws partway through (e.g. the .sln transiently
                    // disappears mid-write during a concurrent git checkout), a reused workspace
                    // is left in a half-reloaded state whose projects resolve with broken
                    // references -> every subsequent build/diagnostic call then reports mass
                    // CS0234/CS0246 errors until the next explicit LoadSolution. Building a new
                    // instance and only swapping it in on success keeps the existing _workspace
                    // (and CurrentSolution) untouched and valid on failure.
                    var (newWorkspace, newSolution) = await OpenFreshWorkspaceAsync(slnPath, CancellationToken.None);
                    try
                    {
                        // pruneInternalChanges: false keeps this path's existing behaviour (it never pruned).
                        SwapInFreshWorkspaceLocked(newWorkspace, newSolution, pruneInternalChanges: false);
                        _warmup?.OnSolutionReloaded(newSolution, _workspaceVersion);
                        RecordBuildConfigFileHashes(changes);
                    }
                    catch
                    {
                        // The swap throws only before it assigns _workspace (RecordStructuralFileHashes runs first);
                        // dispose the unused new instance, but never one that has already become _workspace.
                        if (!ReferenceEquals(_workspace, newWorkspace))
                        {
                            newWorkspace.Dispose();
                        }
                        throw;
                    }
                }
                else
                {
                    var emptyPathTrigger = ClassifyReloadTrigger(changes, watcherErrored, overflowed, out var emptyPathFile);
                    RecordReloadFailure(emptyPathTrigger, emptyPathFile, new InvalidOperationException("The loaded solution has no file path, so it cannot be reloaded."), oldWorkspaceKept: true);
                }
            }
            else
            {
                // No .csproj/.sln involved -> resetting to the workspace's own CurrentSolution
                // here would discard every edit accumulated in-memory since the last full
                // load/reload (WithDocumentText/AddDocument only ever update this manager's
                // in-memory CurrentSolution property, never the underlying _workspace). Fold just
                // the changed .cs files into the existing CurrentSolution instead.
                // Lock rules (same as the write chokepoint): (a) _solutionLock is already held here, so the OS write
                // lock is taken inside it, never the reverse; (b) the FileStream lock is NOT re-entrant, so it is taken
                // only at this entry point - ApplyInMemoryDocumentUpdatesAsync must never take it; (c) it is released
                // before the reload handling below and is never held across a full MSBuild reload.
                WriteLockLease? foldLease = null;
                var foldLockRoot = WriteLockRoot();
                if (foldLockRoot is not null)
                {
                    var foldHolder = new WriteLockHolder(null, "server-debounce", "DebounceFold", "folding external file changes into the workspace", DateTime.UtcNow);
                    // TODO the debounce busy path waits up to DebounceWait while holding _solutionLock (accepted for v1, plan_stale_read_guard_followups Step 9c)
                    var foldAcquired = await CrossProcessWriteLock.AcquireAsync(foldLockRoot, foldHolder, WriteLockOptions.DebounceWait, CancellationToken.None);
                    if (!foldAcquired.Acquired)
                    {
                        // Busy: re-queue the changes and retry later. No disk read, no latch, no reload-failure record.
                        foreach (var changed in changes)
                        {
                            _pendingChanges.TryAdd(changed, DateTime.UtcNow);
                        }
                        if (watcherErrored)
                        {
                            _watcherErrored = true;
                        }
                        _debounceTimer.Change(DebounceRetryDelayMs, Timeout.Infinite);
                        return;
                    }
                    foldLease = foldAcquired.Lease;
                }

                bool needsReloadAfterAll;
                try
                {
                    needsReloadAfterAll = await ApplyInMemoryDocumentUpdatesAsync(changes, CancellationToken.None);
                }
                finally
                {
                    if (foldLease is not null)
                    {
                        await foldLease.DisposeAsync();
                    }
                }
                if (needsReloadAfterAll)
                {
                    var slnPath = _workspace.CurrentSolution.FilePath;
                    if (!string.IsNullOrEmpty(slnPath))
                    {
                        // Unreachable in practice: a .sln/.slnx/.csproj change already took the full reload above.
                        // Re-queue through the fresh-workspace reload path (which retries) instead of reusing _workspace.
                        _watcherOverflowed = true;
                        _debounceTimer.Change(0, Timeout.Infinite);
                    }
                    else
                    {
                        var emptyPathTrigger = ClassifyReloadTrigger(changes, watcherErrored, overflowed, out var emptyPathFile);
                        RecordReloadFailure(emptyPathTrigger, emptyPathFile, new InvalidOperationException("The loaded solution has no file path, so it cannot be reloaded."), oldWorkspaceKept: true);
                    }
                }
                else
                {
                    Interlocked.Increment(ref _workspaceVersion);
                }
            }
            _debounceRetryCount = 0;
        }
        catch (ObjectDisposedException)
        {
            // Timer fired after Dispose() -> semaphore or workspace already gone, safe to ignore.
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
            {
                _logger.LogError(ex, "ErrorData refreshing workspace.");
            }

            if (_debounceRetryCount < MaxDebounceRetries && !_disposed)
            {
                _debounceRetryCount++;
                foreach (var changed in changes)
                {
                    _pendingChanges.TryAdd(changed, DateTime.UtcNow);
                }
                if (overflowed)
                {
                    _watcherOverflowed = true;
                }
                if (watcherErrored)
                {
                    _watcherErrored = true;
                }
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning("Debounced workspace reload failed; one automatic retry is queued.");
                }
                try
                {
                    _debounceTimer.Change(DebounceRetryDelayMs, Timeout.Infinite);
                }
                catch (ObjectDisposedException)
                {
                    // Dispose() raced the retry; nothing left to schedule.
                }
            }
            else
            {
                _debounceRetryCount = 0;
                var trigger = ClassifyReloadTrigger(changes, watcherErrored, overflowed, out var triggerFile);
                RecordReloadFailure(trigger, triggerFile, ex, oldWorkspaceKept: true);
                if (ex is ProjectLoadFailedException)
                {
                    RebaselineStructuralFileHashesAfterProjectLoadFailure();
                }
            }
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _solutionLock.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Dispose() raced us between WaitAsync() returning and this Release() ->
                    // the lock object is gone, nothing left to release into.
                }
            }
        }
    }

    public Solution? CurrentSolution
    {
        get; private set;
    }

    public int ProjectCount => CurrentSolution?.ProjectIds.Count ?? 0;

    /// <summary>
    /// Monotonically increasing counter bumped on every successful in-memory workspace update.
    /// Tools surface this so a caller can tell whether the workspace changed between two calls
    /// (e.g. a cached line number from an earlier response may no longer be valid) without
    /// having to diff file contents itself.
    /// </summary>
    public int WorkspaceVersion => _workspaceVersion;

    public string? SolutionPath
    {
        get; set;
    }

    /// <summary>
    /// Returns the directory that contains the loaded solution file, or <c>null</c> if no
    /// solution is loaded. Documentation tools use this to anchor their docs/ subdirectory.
    /// </summary>
    public string? GetSolutionRoot()
    {
        var filePath = CurrentSolution?.FilePath ?? SolutionPath;
        return filePath is not null ? Path.GetDirectoryName(filePath) : null;
    }

    /// <summary>
    /// Relative paths of files attached via the .sln's Solution Folders (i.e. lines inside a
    /// <c>ProjectSection(SolutionItems)</c> block), paired with the enclosing folder's name.
    /// MSBuildWorkspace never represents these as Roslyn Projects/Documents -> <c>Solution.Projects</c>
    /// only contains real buildable projects -> so tools built on top of it (SearchSolutionText,
    /// ListSolutionItems(kind: files)) can never see them. This reads the raw .sln text directly
    /// to surface them instead. Classic .sln format only; .slnx (XML) solutions and in-memory/test
    /// solutions (no real .sln backing) return an empty list.
    /// </summary>
    public List<(string RelativePath, string SolutionFolder)> GetSolutionFolderItems()
    {
        var slnPath = CurrentSolution?.FilePath ?? SolutionPath;
        if (string.IsNullOrEmpty(slnPath) || !slnPath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || !File.Exists(slnPath))
        {
            return [];
        }

        var items = new List<(string, string)>();
        var currentFolderName = "";
        var inSolutionItemsSection = false;

        foreach (var rawLine in File.ReadLines(slnPath))
        {
            var line = rawLine.Trim();

            if (line.StartsWith("Project(", StringComparison.Ordinal))
            {
                // Project("{TYPE-GUID}") = "Name", "Path-or-Name", "{PROJECT-GUID}"
                var eq = line.IndexOf('=');
                if (eq >= 0)
                {
                    var firstField = line[(eq + 1)..].Split(',').FirstOrDefault();
                    currentFolderName = firstField?.Trim().Trim('"') ?? "";
                }
                continue;
            }

            if (line.StartsWith("ProjectSection(SolutionItems)", StringComparison.OrdinalIgnoreCase))
            {
                inSolutionItemsSection = true;
                continue;
            }

            if (line.StartsWith("EndProjectSection", StringComparison.OrdinalIgnoreCase))
            {
                inSolutionItemsSection = false;
                continue;
            }

            if (inSolutionItemsSection)
            {
                // Each line is "relative\path = relative\path" (the two sides are always identical).
                var eq = line.IndexOf('=');
                if (eq > 0)
                {
                    var relativePath = line[..eq].Trim();
                    if (!string.IsNullOrEmpty(relativePath))
                    {
                        items.Add((relativePath, currentFolderName));
                    }
                }
            }
        }

        return items;
    }

    /// <summary>
    /// Sliding-window rate limiter for MCP tool calls.
    /// Returns <c>null</c> if the call is within the allowed rate, or a diagnostic error
    /// message if the limit is exceeded. The caller should return that message as an error.
    /// </summary>
    /// <param name="toolName">The MCP tool name (used as the per-tool counter key).</param>
    /// <param name="defaultLimit">Calls-per-minute limit to use when no override is configured.</param>
    public string? CheckRateLimit(string toolName, int defaultLimit) => _rateLimiter.CheckRateLimit(toolName, defaultLimit);

    public IEnumerable<string> GetDiagnostics()
    {
        return _workspace?.Diagnostics.Select(d => d.Message) ?? Enumerable.Empty<string>();
    }

    public List<string> GetWorkspaceLoadErrors() => _workspaceLoadErrors.Distinct().ToList();

    /// <summary>
    /// Removes a document's in-memory tracking from CurrentSolution after its underlying file
    /// has been deleted from disk directly (e.g. as the old half of a file rename). Without this,
    /// the deleted file's Document stays tracked -> and if a new Document was added at a different
    /// path with the same type declaration (as SyncTypeAndFilename does), the two coexist as a
    /// duplicate type in the compilation, corrupting symbol resolution for everything downstream.
    /// No-op if the path isn't currently tracked.
    /// </summary>
    public async Task RemoveDocumentByPathAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        await _solutionLock.WaitAsync(cancellationToken);
        try
        {
            var docId = CurrentSolution?.GetDocumentIdsWithFilePath(filePath).FirstOrDefault();
            if (docId != null)
            {
                CurrentSolution = CurrentSolution!.RemoveDocument(docId);
                _compilationCache.TryRemove(docId.ProjectId, out _);
            }
        }
        finally
        {
            _solutionLock.Release();
        }
    }

    public async Task<Solution> GetCurrentSolutionAsync(CancellationToken cancellationToken)
    {
        // A call that arrives while a load is queued or running waits for it (bounded) instead of queueing
        // on _solutionLock with no explanation.
        if (SolutionLoadStatus == SolutionLoadStatus.Loading)
        {
            if (await WaitForLoadAsync(DefaultLoadTimeout, cancellationToken) == SolutionLoadStatus.Loading)
            {
                // D18: when the load being waited on includes a post-write background reload, the text names it.
                throw new SolutionLoadTimeoutException(SolutionNotLoadedMessage.LoadWaitTimedOutFor(this, DefaultLoadTimeout));
            }
        }

        await _solutionLock.WaitAsync(cancellationToken);
        try
        {
            return CurrentSolution ?? throw new SolutionNotLoadedException(SolutionNotLoadedMessage.Build(LoadState));
        }
        finally
        {
            _solutionLock.Release();
        }
    }

    /// <summary>
    /// <see cref="IWorkspaceReader"/> implementation. Both <see cref="ReadSource"/> values currently
    /// behave identically -- delegates straight to <see cref="GetCurrentSolutionAsync"/> -- because
    /// staged/uncommitted writes do not exist yet. Once they do, ReadSource.IncludeStaged is the one
    /// that starts diverging; see docs/current/design/design_read_chokepoint.md.
    /// </summary>
    public async Task<Solution> GetSolutionAsync(ReadSource source, CancellationToken cancellationToken)
    {
        return await GetCurrentSolutionAsync(cancellationToken);
    }

    /// <summary>
    /// <see cref="IWorkspaceReader"/> implementation. Returns null if no document is tracked at
    /// <paramref name="path"/>, rather than throwing -- callers that need "does this file exist in
    /// the solution" as a yes/no question get it without a try/catch.
    /// </summary>
    public async Task<string?> GetDocumentTextAsync(FilePathWrapper path, ReadSource source, CancellationToken cancellationToken)
    {
        // Same lookup as GetDocumentAsync, so a text read and a document lookup can never disagree.
        // A not-found or ambiguous path reads as null here (the documented contract); callers that
        // need to know which, or to name the candidates, use GetDocumentAsync.
        var lookup = await GetDocumentAsync(path, source, cancellationToken);
        if (!lookup.TryGetDocument(out var document))
        {
            return null;
        }

        var text = await document.GetTextAsync(cancellationToken);
        return text.ToString();
    }

    /// <summary>
    /// <see cref="IWorkspaceReader"/> implementation: runs <see cref="DocumentLookup.TryGetDocument"/> on the
    /// snapshot <paramref name="source"/> selects.
    /// </summary>
    public async Task<DocumentLookupResult> GetDocumentAsync(FilePathWrapper path, ReadSource source, CancellationToken cancellationToken)
    {
        var solution = await GetSolutionAsync(source, cancellationToken);
        return DocumentLookup.TryGetDocument(solution, path);
    }

    /// <summary>
    /// <see cref="IWorkspaceReader"/> implementation: runs <see cref="DocumentLookup.GetDocuments"/> on the
    /// snapshot <paramref name="source"/> selects.
    /// </summary>
    public async Task<IReadOnlyList<Document>> GetDocumentsAsync(DocumentScope scope, ReadSource source, CancellationToken cancellationToken)
    {
        var solution = await GetSolutionAsync(source, cancellationToken);
        return DocumentLookup.GetDocuments(solution, scope);
    }

    /// <summary>Replaces the edit attribution ledger so a test can make recording throw.</summary>
    public void SetTestEditAttributionLedger(EditAttributionLedger ledger)
    {
        _editAttributions = ledger;
    }

    /// <summary>
    /// Forces an in-memory solution for testing purposes, bypassing disk loading.
    /// </summary>
    public void SetTestSolution(Solution solution)
    {
        CurrentSolution = solution;
        // A forced solution swap can reuse ProjectIds from a prior test's solution -> clear
        // rather than risk a stale or mismatched cached Compilation leaking between tests.
        _compilationCache.Clear();
    }

    private string? _testSolutionRoot;

    /// <summary>
    /// Test seam: the solution root for the cross-process write lock (see WriteLockRoot). Tests point it at a temp
    /// directory, never the repo root. Production leaves it unset and uses GetSolutionRoot().
    /// </summary>
    internal void SetTestSolutionRoot(string root)
    {
        _testSolutionRoot = root;
    }

    /// <summary>
    /// Root for the cross-process write lock file. Null (no test root and no on-disk solution) means no OS lock is
    /// taken, which keeps the in-memory SetTestSolution tests off the filesystem.
    /// </summary>
    private string? WriteLockRoot() => _testSolutionRoot ?? GetSolutionRoot();

    /// <summary>Wait budgets for the write lock; tests shorten ChokepointWait.</summary>
    internal CrossProcessWriteLockOptions WriteLockOptions { get; set; } = new();

    public HealthComponents GetHealthComponents()
    {
        var roslynVersion = typeof(Solution).Assembly.GetName().Version?.ToString() ?? "Unknown";
        var msbuildInstance = MSBuildLocator.IsRegistered
            ? MSBuildLocator.QueryVisualStudioInstances().FirstOrDefault(i => i.MSBuildPath == MSBuildLocator.QueryVisualStudioInstances().First().MSBuildPath)
            : null; // Simplified logic to find registered instance

        // Better way to find if any instance is registered
        var instances = MSBuildLocator.QueryVisualStudioInstances().ToList();
        var registeredInstance = instances.FirstOrDefault(); // MSBuildLocator doesn't expose which one is registered easily without trying

        return new HealthComponents(
            RoslynAvailable: true,
            RoslynVersion: roslynVersion,
            MsBuildFound: MSBuildLocator.IsRegistered || instances.Count != 0,
            MsBuildVersion: instances.FirstOrDefault()?.Version.ToString(),
            DotnetSdkAvailable: true, // We know it's available since we are running
            DotnetSdkVersion: Environment.Version.ToString()
        );
    }

    public WorkspaceStatus GetWorkspaceStatus()
    {
        // Compute staleness: count workspace documents whose on-disk file is newer than
        // the last successful load (not _lastLoadedAt, which in-memory folds bump). A file we folded after that load
        // is judged against its own fold time.
        var sampleStaleFiles = new List<string>();
        int staleCount = 0;
        if (CurrentSolution != null && _lastSuccessfulLoadUtc is { } loadedUtc)
        {
            foreach (var doc in CurrentSolution.Projects.SelectMany(p => p.Documents))
            {
                var path = doc.FilePath;
                if (path == null || !File.Exists(path))
                {
                    continue;
                }

                var baseline = _foldedAtUtc.TryGetValue(path, out var foldedAt) && foldedAt > loadedUtc ? foldedAt : loadedUtc;
                if (File.GetLastWriteTimeUtc(path) > baseline)
                {
                    staleCount++;
                    if (sampleStaleFiles.Count < 5)
                    {
                        sampleStaleFiles.Add(path);
                    }
                }
            }
        }

        return new WorkspaceStatus(
            State: CurrentSolution != null ? 2 : 0,
            SolutionLoaded: CurrentSolution != null,
            SolutionPath: SolutionPath,
            ProjectCount: ProjectCount,
            DocumentCount: CurrentSolution?.Projects.SelectMany(p => p.Documents).Count() ?? 0,
            LastLoadedAt: _lastLoadedAt == DateTime.MinValue ? null : _lastLoadedAt,
            StaleDocumentCount: staleCount,
            RequiresReload: staleCount > 0,
            SampleStaleFiles: sampleStaleFiles.Count > 0 ? sampleStaleFiles : null
        );
    }

    /// <summary>
    /// Writes proposed file changes to disk and updates the in-memory workspace.
    /// Captures a pre-image of every file before writing so callers can populate
    /// BeforeSource on OperationItemRecords for undo support.
    /// Retries on IOExceptions (e.g. file locks).
    /// </summary>
    /// <remarks>
    /// This is the shared chokepoint for writing modified source (.cs) file content to disk ->
    /// every tool/engine that persists an edit to a workspace file should route through this
    /// method (directly or via a caller that does), rather than calling File.WriteAllText*
    /// itself. Bypassing it loses external-drift refusal, pre-image capture for undo,
    /// no-op/whitespace-only-write skipping, FileSystemWatcher loop suppression, retry-on-lock,
    /// and rollback-on-partial-failure -> see docs/reference-code-file-write-paths-v1.md for the
    /// full inventory of callers and the divergent paths found (and fixed) by bypassing this.
    /// There is no IWorkspaceManager interface enforcing this, so it is a convention, not a
    /// compiler-checked constraint -> keep it in mind when adding a new write path.
    /// </remarks>
    public async Task<ApplyChangesResult> ApplyProposedChangesAsync(
        Dictionary<FilePathWrapper, string> changes,
        int retryCount = 3,
        bool validateChanges = false,
        bool rollbackOnPartialFailure = false,
        IProgress<EngineProgress>? progress = default,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null,
        bool exactRestore = false, string? operationLabel = null, StaleReadPolicy staleReadPolicy = StaleReadPolicy.None, bool verbatim = false)
    {
        try
        {
            // Waits (bounded by Lease.MaxWait) only while ANOTHER flow holds the edge-gate lease; a no-op otherwise. Holds no workspace lock.
            var leaseWait = await _edgeGateLease.WaitForOtherHolderAsync(cancellationToken);
            var applied = await ApplyProposedChangesCoreAsync(
                changes, retryCount, validateChanges, rollbackOnPartialFailure, progress, cancellationToken,
                deletePaths, exactRestore, operationLabel, staleReadPolicy, verbatim);
            return leaseWait is { } waitResult ? waitResult.AppendFindingTo(applied) : applied;
        }
        finally
        {
            // The core commits the call's pending edit effects (CommitEditEffects) only when a write stands. Anything still pending here
            // belongs to a refused, failed, rolled-back, partially failed or no-op apply (or one that threw), so it is dropped, never
            // left for a later apply in the same call to commit.
            ToolCallContext.Current?.TakePendingEffects();
        }
    }

    // The chokepoint body; see ApplyProposedChangesAsync, the public wrapper, for the contract.
    private async Task<ApplyChangesResult> ApplyProposedChangesCoreAsync(
        Dictionary<FilePathWrapper, string> changes,
        int retryCount,
        bool validateChanges,
        bool rollbackOnPartialFailure,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken,
        IReadOnlyCollection<FilePathWrapper>? deletePaths,
        bool exactRestore,
        string? operationLabel,
        StaleReadPolicy staleReadPolicy,
        bool verbatim)
    {
        // A long single tool call (batch edits) keeps resetting the idle clock at every write.
        ServerActivityTracker.Shared.Touch();
        deletePaths ??= [];

        // Session-wide fatal latch (see docs/current/ideas/closed/idea_external_drift_hard_blocker.md
        // proposal item 2): once tripped by a confirmed drift hit below, every subsequent
        // mutating call fails immediately and unconditionally, regardless of which file it
        // targets -> checked first, ahead of every other validation in this method.
        // Drift is recoverable via ExternalFileDrift(operation: Acknowledge); unrecoverable halts
        // (see below) have no reset.
        if (_sessionHalted)
        {
            throw new SessionHaltedException(DriftMessages.DriftHaltMessage);
        }

        // Unrecoverable blob-integrity halt (see IUnrecoverableBreaker). Enforced here, at the
        // write chokepoint every .cs mutation routes through, rather than from a list of mutating
        // tool names in the request filter: a name list would silently omit any tool added later,
        // which is the same forget-a-call-site mode this whole change exists to close. Read-only
        // tools never reach this method, so they stay available with nothing to maintain.
        // The request filter adds a matching IsError at the protocol level; this is the guarantee.
        string? unrecoverableHalt = _unrecoverableBreaker.StateMessage();
        if (unrecoverableHalt is not null)
        {
            throw new SessionHaltedException(unrecoverableHalt);
        }

        // A failed reload leaves the loaded solution possibly out of sync with disk, so refuse source
        // edits until a reload succeeds. Structural targets stay allowed so the file that broke the
        // reload can be repaired. exactRestore (undo) is refused too unless AllowExactRestoreWhenWorkspaceStale is set.
        // See docs/current/proposals/closed/proposal_workspace_reload_failure_visibility.md slice 3.
        var reloadFailure = Volatile.Read(ref _reloadFailure);
        if (reloadFailure is not null && !(exactRestore && AllowExactRestoreWhenWorkspaceStale))
        {
            var staleBlocked = changes.Keys.Concat(deletePaths)
                .Where(target => !WorkspaceStaleText.IsStructuralTarget(target))
                .ToList();
            if (staleBlocked.Count > 0)
            {
                return new ApplyChangesResult(
                    IsError: true,
                    SucceededFiles: [],
                    FailedFiles: staleBlocked.ToDictionary(f => f, _ => "Workspace is stale after a failed reload."),
                    Summary: $"Refused - the workspace is stale. {WorkspaceStaleText.Reason(reloadFailure)} {WorkspaceStaleText.Recovery}",
                    RefusalCode: ToolErrorCode.WorkspaceStale);
            }
        }

        // Single-agent opener check: only the agent that opened the open ledger may write (see ScopedLedgerOpenerConflict).
        if (!exactRestore && ScopedLedgerOpenerConflict() is { } openerConflict)
        {
            return new ApplyChangesResult(
                IsError: true,
                SucceededFiles: [],
                FailedFiles: changes.Keys.Concat(deletePaths).Distinct().ToDictionary(t => t, _ => openerConflict),
                Summary: $"Refused - {openerConflict}",
                RefusalCode: ToolErrorCode.ScopedLedgerBlocked);
        }

        // Scoped operation ledger (see docs/current/plans/closed/plan_scoped_operation_ledger.md, Decision 2):
        // while a ledger is open, a target is refused unless it is one of the ledger's own tracked
        // files (IsBlocked deliberately allows those through, since that's exactly where RecordFix's
        // resolving edits must land). Unlike the two halts above, this is scoped to specific files
        // rather than the whole session -> checked per-target, not unconditionally.
        foreach (var target in changes.Keys.Concat(deletePaths))
        {
            if (_ledger.IsBlocked(target, out var ledgerBlockReason))
            {
                return new ApplyChangesResult(
                    IsError: true,
                    SucceededFiles: [],
                    FailedFiles: new Dictionary<FilePathWrapper, string> { [target] = ledgerBlockReason ?? "Blocked by an open scoped operation ledger entry." },
                    Summary: $"Refused - '{Path.GetFileName(target)}' has an open scoped operation ledger entry: {ledgerBlockReason}",
                    RefusalCode: ToolErrorCode.ScopedLedgerBlocked);
            }
        }

        if (deletePaths.Count > 0 && changes.Keys.Any(deletePaths.Contains))
        {
            var overlap = changes.Keys.Where(deletePaths.Contains).ToList();
            return new ApplyChangesResult(
                IsError: true,
                SucceededFiles: [],
                FailedFiles: overlap.ToDictionary(f => f, _ => "Path given as both a write and a delete target."),
                Summary: $"Refused - {overlap.Count} path(s) appear in both changes and deletePaths: " +
                         $"{string.Join(", ", overlap.Select(f => Path.GetFileName(f)))}.",
                RefusalCode: ToolErrorCode.InvalidArgument);
        }

        // External drift no longer halts the session (replaced by per-file protection): drift on a file the agent
        // read or edited is caught per agent by StaleRead (observed-content ledger), and an in-memory document that
        // differs from disk is caught by FoldPending. _externalChanges is kept for ExternalFileDrift visibility only.
        // TODO _sessionHalted can no longer be set; remove the dead latch and its readers (HaltInfo, IdleRestartPolicy, HaltStamp) in a cleanup slice

        // Pre-lock validation: compiles an in-memory fork without holding the write lock,
        // consistent with the existing external validate-then-apply pattern.
        DiagnosticReport? validationReport = null;
        if (validateChanges && CurrentSolution != null)
        {
            // deleted files are dropped from the candidate so a delete that breaks other code is refused before any write
            validationReport = await ValidationEngine.ValidateChangesAsync(CurrentSolution, changes, deletePaths.Count > 0 ? deletePaths : null, cancellationToken: cancellationToken);
            if (validationReport.IsError)
            {
                return new ApplyChangesResult(
                    IsError: true,
                    SucceededFiles: [],
                    FailedFiles: [],
                    Summary: $"Validation failed with {validationReport.Diagnostics.Count} new error(s); no files written.",
                    ValidationResult: validationReport);
            }

            ToolCallContext.Current?.MarkGatePassed();
        }

        await _solutionLock.WaitAsync(cancellationToken);
        var succeeded = new List<string>();
        var noOp = new List<string>();
        var failed = new Dictionary<FilePathWrapper, string>();
        bool needsFullReload = false;
        bool foldFailed = false;
        WriteLockLease? writeLease = null;

        // Clear retry cache for this specific batch
        foreach (var key in changes.Keys.Concat(deletePaths))
        {
            _failedChangesCache.TryRemove(key, out _);
        }

        try
        {
            if (CurrentSolution == null)
            {
                throw new SolutionNotLoadedException("Solution not loaded.");
            }

            // Another agent wrote a target after this call started: refuse the whole batch before any write.
            var conflict = CheckConcurrentEditConflict(changes.Keys.Concat(deletePaths).Select(p => (string)p), exactRestore);
            if (conflict is not null)
            {
                return conflict;
            }

            // Another agent wrote elsewhere while this call ran: the compile gate saw an older solution, so run it again here.
            var revalidation = await RevalidateAfterForeignWriteAsync(changes, deletePaths, exactRestore, cancellationToken);
            if (revalidation is not null)
            {
                return revalidation;
            }

            // Cross-process write lock (OS level, FileShare.None) so a second server process writing the same
            // solution is refused here instead of racing us. Rules: (a) _solutionLock is always taken first, then
            // this lock, never the reverse; (b) the FileStream lock is NOT re-entrant, so it is taken only at this
            // entry point - ApplyInMemoryDocumentUpdatesAsync must never take it; (c) it is never held across compile
            // validation (above, before _solutionLock) or a full MSBuild reload (the background reload in finally runs
            // after release). Accepted gap: the blob write happens after this method returns, so it is not covered.
            var lockRoot = WriteLockRoot();
            if (lockRoot is not null)
            {
                var lockCtx = ToolCallContext.Current;
                var lockHolder = new WriteLockHolder(lockCtx?.SessionId, lockCtx?.AgentId, lockCtx?.ToolName ?? operationLabel, lockCtx?.Reason, DateTime.UtcNow);
                var lockAcquired = await CrossProcessWriteLock.AcquireAsync(lockRoot, lockHolder, WriteLockOptions.ChokepointWait, cancellationToken);
                if (!lockAcquired.Acquired)
                {
                    var busy = lockAcquired.BusyMessage();
                    return new ApplyChangesResult(
                        IsError: true,
                        SucceededFiles: [],
                        FailedFiles: changes.Keys.Concat(deletePaths).Distinct().ToDictionary(t => t, _ => busy),
                        Summary: $"{ToolErrorCode.WriteLockBusy}: {busy}",
                        RefusalCode: ToolErrorCode.WriteLockBusy);
                }
                writeLease = lockAcquired.Lease;
            }

            // ── Pre-image capture ─────────────────────────────────────────────
            // Read every file BEFORE writing. null means the file did not previously
            // exist (undo should delete it rather than restore content).
            // Must run inside the lock and before the first write.
            var preImages = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            // Keys whose pre-image read returned null without throwing, i.e. the file did not exist. A failed read
            // also leaves preImages[key] null, so null alone cannot tell absent from unreadable: the catch block
            // below leaves this set alone, so a file that may exist is never reported as created.
            var missingBeforeWrite = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in changes.Keys.Concat(deletePaths))
            {
                try
                {
                    var preImage = await FileIoHelper.ReadAllTextIfExistsAsync(key, cancellationToken);
                    preImages[key] = preImage;
                    if (preImage is null && changes.ContainsKey(key) && !deletePaths.Contains(key))
                    {
                        missingBeforeWrite.Add(key);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Cannot read pre-image -> log and record null so the caller knows undo
                    // for this specific file is unavailable, but do not abort the whole batch.
                    preImages[key] = null;
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        _logger.LogWarning("Pre-image capture failed for {FilePathWrapper}: {Message}", key, ex.Message);
                    }
                }
            }

            // Targets written without a prior read by this agent; reported as an info finding on success.
            var unobservedTargets = new List<FilePathWrapper>();

            // Stale-read guard (observed-content ledger): refuse the whole batch, non-latching, when a target this agent has read
            // changed since (in memory or on disk). Targets without a ledger entry are allowed. exactRestore (UndoChange) is exempt.
            if (staleReadPolicy != StaleReadPolicy.None && !exactRestore)
            {
                var staleFiles = new Dictionary<FilePathWrapper, string>();
                foreach (var target in changes.Keys.Concat(deletePaths))
                {
                    if (!TryGetObservedHash(target, out var observedHash))
                    {
                        // unobserved target: allowed, but reported as a finding when it exists on disk (a new file cannot have been read)
                        if (staleReadPolicy == StaleReadPolicy.RefuseIfObservedStale && preImages.TryGetValue(target, out var unobservedDiskText) && unobservedDiskText is not null)
                        {
                            unobservedTargets.Add(target);
                        }
                        continue;
                    }

                    // null = file missing or unreadable: counts as stale
                    preImages.TryGetValue(target, out var diskText);
                    var diskMatches = diskText is not null && ContentFingerprint.Compute(diskText) == observedHash;

                    // no document: disk-only comparison
                    var memoryDocumentId = CurrentSolution.GetDocumentIdsWithFilePath(target).FirstOrDefault();
                    var memoryMatches = true;
                    if (memoryDocumentId is not null)
                    {
                        var memoryText = (await CurrentSolution.GetDocument(memoryDocumentId)!.GetTextAsync(cancellationToken)).ToString();
                        memoryMatches = ContentFingerprint.Compute(memoryText) == observedHash;
                    }

                    if (!diskMatches || !memoryMatches)
                    {
                        staleFiles[target] = diskMatches ? "changed in the workspace since you last read it" : "changed on disk since you last read it";
                    }
                }

                if (staleFiles.Count > 0)
                {
                    var firstStale = staleFiles.Keys.First();
                    return new ApplyChangesResult(
                        true,
                        [],
                        staleFiles,
                        $"{ToolErrorCode.StaleRead}: {staleFiles.Count} target file(s) changed after you last read them; nothing was written. Next: re-read with {ToolCallHint.Call("ReadFile", ("filePath", (string)firstStale))}, then repeat the edit against the fresh content. If refused again, wait a moment (the server may still be syncing an external change).",
                        WorkspaceInSync: true,
                        WorkspaceVersion: _workspaceVersion,
                        PreImages: preImages,
                        ValidationResult: validationReport,
                        RefusalCode: ToolErrorCode.StaleRead);
                }
            }

            // Fold-pending guard: runs for every policy (deletes included) and before any write or delete, so a target whose
            // in-memory text lags disk is folded and refused rather than written over. StaleRead above takes precedence.
            var foldFindings = new List<Finding>();
            if (!exactRestore)
            {
                var foldRefusal = await CheckFoldPendingAsync(changes.Keys.Concat(deletePaths), preImages, changes, validationReport, foldFindings, cancellationToken);
                if (foldRefusal is not null)
                {
                    return foldRefusal;
                }
            }

            // Resolver-based EOL pre-pass: computes the bytes to write per file and any attribution findings, and
            // refuses (before any delete or write) only on a non-uniform result.
            var prePass = ComputeEolPrePass(changes, preImages, exactRestore, operationLabel, verbatim);
            if (prePass.Refusal is not null)
            {
                return new ApplyChangesResult(
                    true,
                    [],
                    new Dictionary<FilePathWrapper, string> { [(FilePathWrapper)prePass.RefusalFile!] = prePass.Refusal },
                    $"{ToolErrorCode.EolChangeRefused}: {prePass.Refusal}",
                    WorkspaceInSync: true,
                    WorkspaceVersion: _workspaceVersion,
                    PreImages: preImages,
                    ValidationResult: validationReport,
                    RefusalCode: ToolErrorCode.EolChangeRefused);
            }

            var contentsToWrite = prePass.ContentsToWrite;
            var eolFindings = prePass.Findings;

            // ── Deletes ──────────────────────────────────────────────────────
            // Handled as their own pass, before the write loop below, so a delete failure is
            // tracked the same way a write failure is (failed/succeeded/rollback), and so a
            // deleted path ends up in `succeeded` for ApplyInMemoryDocumentUpdatesAsync -> which
            // already removes the tracked Document for any affected file that no longer exists
            // on disk (originally written for the old half of a rename, but generically correct
            // here too).
            foreach (var filePath in deletePaths)
            {
                _internalChanges[filePath] = (DateTime.UtcNow, string.Empty);
                try
                {
                    await FileIoHelper.DeleteAsync(filePath, cancellationToken);
                    succeeded.Add(filePath);
                    _knownFileHashes.TryRemove(filePath, out _);
                    RemoveObservedForAllAgents(filePath);
                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Deleted {FilePathWrapper}", filePath);
                    }
                }
                // TODO cancellation: rethrowing mid-loop would skip rollbackOnPartialFailure and workspace sync and leave written files on disk; decide cancel-vs-rollback semantics; see docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md S1a
                catch (Exception ex)
                {
                    failed[filePath] = ex.Message;
                    if (_logger.IsEnabled(LogLevel.Error))
                    {
                        _logger.LogError(ex, "Failed to delete {FilePathWrapper}", filePath);
                    }
                }
            }

            // Exact text written per file (post EOL pre-pass). No-op writes, deletes and failed writes get no entry; rollback clears it.
            var postImages = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var createdFiles = new List<string>();

            foreach (var change in changes)
            {
                var filePath = change.Key;
                var newContent = change.Value;
                bool success = false;
                string lastError = "";

                preImages.TryGetValue(filePath, out var preImage);
                if (preImage == contentsToWrite[filePath])
                {
                    _logger.LogWarning("Skipping no-op write for {FilePathWrapper}: proposed content is identical to existing content.", filePath);
                    Debug.WriteLine($"[WarningDetails] Skipping no-op write for {filePath}: proposed content is identical to existing content.");
                    succeeded.Add(filePath);
                    noOp.Add(filePath);
                    continue;
                }

                // Dev diagnostic only: measure how far this write's content diverges from what
                // Roslyn's own formatter would produce, purely for observability -> never mutates
                // newContent or affects what gets written below. See
                // docs/reference-code-file-write-paths-v1.md ("Format-and-log diagnostic").
                if (_logger.IsEnabled(LogLevel.Debug) &&
                    string.Equals(Path.GetExtension(filePath), ".cs", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var tree = CSharpSyntaxTree.ParseText(newContent, cancellationToken: cancellationToken);
                        using var formattingWorkspace = new AdhocWorkspace();
                        var formattedRoot = Formatter.Format(await tree.GetRootAsync(cancellationToken), formattingWorkspace, cancellationToken: cancellationToken);
                        var formattedText = formattedRoot.ToFullString();
                        if (formattedText != newContent)
                        {
                            var lineDelta = CountLines(formattedText) - CountLines(newContent);
                            _logger.LogDebug("Formatter divergence for {FilePathWrapper}: written content differs from Formatter.Format output (line delta {LineDelta}).", filePath, lineDelta);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Diagnostic-only -> a parse/format failure here must never block the real write.
                    }
                }

                // The EOL pre-pass above already computed the bytes to write for this file.
                var contentToWrite = contentsToWrite[filePath];
                // What a disk read of the written bytes returns: File.ReadAllText drops the BOM, so a verbatim text that starts
                // with U+FEFF is compared against (watcher), hashed and recorded without it. Identical to contentToWrite otherwise.
                var contentAsRead = DiskReadView(contentToWrite, verbatim);

                // Mark as internal change before writing to avoid FileSystemWatcher loop.
                // Content is recorded alongside the timestamp so the watcher handler can verify
                // an incoming event actually matches what we wrote, rather than suppressing by
                // path+timing alone (see OnFileSystemChanged). Use the EOL-normalized content
                // so the watcher sees what we actually wrote to disk.
                _internalChanges[filePath] = (DateTime.UtcNow, contentAsRead);

                for (int attempt = 0; attempt <= retryCount; attempt++)
                {
                    try
                    {
                        // FileIoHelper holds the per-path lock for the duration of the write, so
                        // OnFileSystemChanged can check FilePathLock.IsLocked and skip its
                        // verification read instead of racing the open handle (see the
                        // Changed-event branch above).
                        // Determine the encoding to use: if the file originally had a UTF-8 BOM, preserve it.
                        System.Text.Encoding? encoding = null;
                        // verbatim writes with no BOM encoder: a leading U+FEFF in the text is itself the BOM and must be emitted once, not twice, and the
                        // file's previous BOM state must not add or drop one.
                        if (!verbatim && _knownFileBomPresence.TryGetValue(filePath, out var hadBom) && hadBom)
                        {
                            encoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
                        }
                        await FileIoHelper.WriteAllTextAsync(filePath, contentToWrite, encoding, cancellationToken);
                        success = true;
                        succeeded.Add(filePath);
                        postImages[filePath] = contentAsRead;
                        if (missingBeforeWrite.Contains(filePath))
                        {
                            createdFiles.Add(filePath);
                        }
                        // Update the hash baseline with what we just wrote -> no extra I/O, contentToWrite
                        // is already in memory. See _knownFileHashes's declaration-site comment.
                        _knownFileHashes[filePath] = ComputeContentHash(contentAsRead);
                        // Hash of contentToWrite (the EOL-normalized text that reached disk), not newContent.
                        RefreshObservedForWriter(filePath, ComputeContentHash(contentAsRead));
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            _logger.LogInformation("Wrote changes to {FilePathWrapper} (Attempt {Attempt})", filePath, attempt + 1);
                        }
                        break;
                    }
                    catch (IOException ex)
                    {
                        lastError = ex.Message;
                        if (_logger.IsEnabled(LogLevel.Warning))
                        {
                            _logger.LogWarning("IO error writing to {FilePathWrapper}: {Message}. Retrying... ({Attempt}/{Max})", filePath, ex.Message, attempt + 1, retryCount);
                        }
                        if (attempt < retryCount)
                        {
                            await Task.Delay(500);
                        }
                    }
                    // TODO cancellation: rethrowing mid-loop would skip rollbackOnPartialFailure and workspace sync and leave written files on disk; decide cancel-vs-rollback semantics; see docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md S1a
                    catch (Exception ex)
                    {
                        lastError = ex.Message;
                        if (_logger.IsEnabled(LogLevel.Error))
                        {
                            _logger.LogError(ex, "Permanent failure writing to {FilePathWrapper}", filePath);
                        }
                        break;
                    }
                }

                if (!success)
                {
                    failed[filePath] = lastError;
                    _failedChangesCache[filePath] = newContent; // Cache for efficient retry
                }
            }

            // ── Rollback on partial failure ─────────────────────────────────────
            // A multi-file change (e.g. a rename touching 5 files) is not atomic across the
            // per-file write loop above. If some files failed after others already succeeded,
            // restore the succeeded files to their pre-images so the change doesn't land
            // half-applied. Best-effort: a rollback write failure is logged, not thrown -> the
            // caller already sees IsError=true and can inspect Summary/FailedFiles.
            var rolledBack = new List<string>();
            if (rollbackOnPartialFailure && failed.Count > 0 && succeeded.Count > 0)
            {
                foreach (var filePath in succeeded)
                {
                    try
                    {
                        preImages.TryGetValue(filePath, out var original);
                        _internalChanges[filePath] = (DateTime.UtcNow, original ?? "");
                        if (original is null)
                        {
                            await FileIoHelper.DeleteAsync(filePath, CancellationToken.None);
                            _knownFileHashes.TryRemove(filePath, out _);
                            RemoveObservedForAllAgents(filePath);
                        }
                        else
                        {
                            await FileIoHelper.WriteAllTextAsync(filePath, original, _knownFileBomPresence.TryGetValue(filePath, out var hadBomOnRestore) && hadBomOnRestore ? new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true) : null, CancellationToken.None);
                            _knownFileHashes[filePath] = ComputeContentHash(original);
                            RefreshObservedForWriter(filePath, ComputeContentHash(original));
                        }
                        rolledBack.Add(filePath);
                    }
                    catch (Exception ex)
                    {
                        if (_logger.IsEnabled(LogLevel.Error))
                        {
                            _logger.LogError(ex, "Rollback failed for {FilePathWrapper} after partial-apply failure - file may be left in a partially-applied state.", filePath);
                        }
                    }
                }
                succeeded.Clear();
                postImages.Clear();
                createdFiles.Clear();
            }

            // Ledger creation happens here, after the rollback decision, not in the write loop above:
            // a rolled-back batch has cleared succeeded and so creates nothing. The in-loop refresh
            // stays update-only. No-op writes (noOp) changed nothing, so they are skipped.
            foreach (var change in changes)
            {
                var filePath = change.Key;
                if (!succeeded.Contains(filePath) || noOp.Contains(filePath))
                {
                    continue;
                }
                RefreshObservedForWriter(filePath, ComputeContentHash(DiskReadView(contentsToWrite[filePath], verbatim)), createIfMissing: true);
            }

            if (succeeded.Count > 0)
            {
                ToolCallContext.Current?.MarkWritten(DateTime.UtcNow);
            }

            RecordEditAttributions(succeeded, noOp, deletePaths, preImages);
            CommitEditEffects(succeeded, noOp, failed.Count == 0);

            // --- Proactive Workspace Sync ---
            bool workspaceInSync = false;
            if (succeeded.Count > 0)
            {
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Synchronizing workspace with disk changes...");
                }
                try
                {
                    needsFullReload = await (PostWriteFoldOverride ?? ApplyInMemoryDocumentUpdatesAsync)(succeeded, CancellationToken.None);
                    // A changed file the fold could not read leaves the workspace behind disk, so it is not in sync either.
                    workspaceInSync = !needsFullReload && !HasUnfoldedFiles;
                    if (!needsFullReload)
                    {
                        Interlocked.Increment(ref _workspaceVersion);
                    }

                    // Compilation cache invalidation (docs/current/proposals/proposal_compilation_cache.md):
                    // a full reload replaces CurrentSolution wholesale, so every cached entry is
                    // stale regardless of which files changed -> clear the whole cache rather than
                    // trying to map succeeded paths against a solution that's about to be swapped
                    // out from under this method. Otherwise, invalidate exactly the project(s) the
                    // just-applied write touched -- nothing broader.
                    if (needsFullReload)
                    {
                        _compilationCache.Clear();
                    }
                    else if (CurrentSolution is { } postWriteSolution)
                    {
                        foreach (var filePath in succeeded)
                        {
                            foreach (var documentId in postWriteSolution.GetDocumentIdsWithFilePath(filePath))
                            {
                                _compilationCache.TryRemove(documentId.ProjectId, out _);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        // hint-ok: log message for operators; never returned to an agent
                        _logger.LogWarning(ex, "Workspace refresh failed after applying changes. Workspace may be stale; call LoadSolution with forceReload: true to resync.");
                    }
                    RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteSync, null, ex, oldWorkspaceKept: true);
                    foldFailed = true;
                }
            }

            var summary = rolledBack.Count > 0
                ? $"Partial write failure - {rolledBack.Count} already-written/deleted file(s) rolled back to keep the change atomic. {failed.Count} file(s) failed: {string.Join(", ", failed.Keys.Select(f => Path.GetFileName(f)))}."
                : $"Applied changes to {succeeded.Count} file(s) successfully ({deletePaths.Count} delete(s)). {failed.Count} failures.";
            if (noOp.Count > 0)
            {
                summary += $" The operation was successful. The old and new content of {noOp.Count} file(s) were semantically identical: {string.Join(", ", noOp.Select(Path.GetFileName))}.";
            }

            // Merge EOL findings with the unobserved-target finding; the list stays empty (null on the result) when neither applies.
            var resultFindings = new List<Finding>(eolFindings);
            resultFindings.AddRange(foldFindings);
            if (unobservedTargets.Count > 0)
            {
                resultFindings.Add(BuildUnobservedTargetFinding(unobservedTargets));
            }

            return new ApplyChangesResult(!(failed.Count == 0), succeeded, failed, summary,
                workspaceInSync, _workspaceVersion, preImages, validationReport,
                rolledBack.Count > 0 ? rolledBack : null,
                noOp.Count > 0 ? noOp : null,
                Findings: resultFindings is { Count: > 0 } ? resultFindings : null,
                NeedsFullReload: needsFullReload,
                PostImages: postImages,
                CreatedFiles: createdFiles);
        }
        finally
        {
            // TODO the release-on-exception path (Step 9b test row X) is untested: it needs a fault-injection seam (a test hook that throws after the lock is acquired and before the write completes) so a test can prove the lock is released when the write faults.
            if (writeLease is not null)
            {
                await writeLease.DisposeAsync();
            }
            _solutionLock.Release();

            // The watcher suppresses the echo of our own write, so a failed post-write fold is not repaired by it.
            // Without this reload only a manual LoadSolution(forceReload: true) clears the PostWriteSync latch.
            // The reload is one-shot per failing write and never stacked (the guard). A successful swap clears the
            // latch (SwapInFreshWorkspaceLocked); a failure leaves the PostWriteReload latch.
            if (foldFailed && !needsFullReload && _workspace != null && !string.IsNullOrEmpty(SolutionPath)
                && Interlocked.CompareExchange(ref _foldFailureReloadQueued, 1, 0) == 0)
            {
                // Tracked as a load (D12): the status is Loading from here until the reload ends.
                RunTrackedBackgroundReload(async () =>
                {
                    try
                    {
                        await ReloadWorkspaceFromDiskAsync(CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        if (_logger.IsEnabled(LogLevel.Error))
                        {
                            _logger.LogError(ex, "Background workspace reload after a failed post-write fold failed.");
                        }
                        RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteReload, null, ex, oldWorkspaceKept: true);
                    }
                    finally
                    {
                        Volatile.Write(ref _foldFailureReloadQueued, 0);
                    }
                });
            }

            if (needsFullReload && _workspace != null && !string.IsNullOrEmpty(SolutionPath))
            {
                // Tracked as a load (D12): the status is Loading when this call returns, so the next call's read entry waits for the reload.
                RunTrackedBackgroundReload(async () =>
                {
                    try
                    {
                        await ReloadWorkspaceFromDiskAsync(CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        if (_logger.IsEnabled(LogLevel.Error))
                        {
                            _logger.LogError(ex, "Background workspace reload failed.");
                        }
                        RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteReload, null, ex, oldWorkspaceKept: true);
                    }
                });
            }
        }
    }

    /// <summary>
    /// Refuses a batch when a different agent wrote one of its targets after the current call started (see
    /// <see cref="EditAttributionLedger"/>). Returns null when the write may proceed. A check failure is logged and the
    /// write proceeds, so this check never blocks a write on its own.
    /// </summary>
    private ApplyChangesResult? CheckConcurrentEditConflict(IEnumerable<string> targets, bool exactRestore)
    {
        try
        {
            // Undo restores a pre-image rather than a new agent edit; a later step handles it.
            if (exactRestore)
            {
                return null;
            }

            var ctx = ToolCallContext.Current;
            if (ctx is null || ctx.AgentId is null)
            {
                return null;
            }

            var conflicts = new Dictionary<FilePathWrapper, string>();
            string? firstPath = null;
            foreach (var target in targets)
            {
                var latest = _editAttributions.GetLatest(target);
                if (latest is null
                    || latest.Seq <= ctx.StartSeq
                    || latest.AgentId is null
                    || string.Equals(latest.AgentId, ctx.AgentId, StringComparison.Ordinal))
                {
                    continue;
                }

                var writer = "Written by " + DescribeWriter(latest);
                conflicts[(FilePathWrapper)target] = writer;
                firstPath ??= target;
            }

            if (conflicts.Count == 0 || firstPath is null)
            {
                return null;
            }

            var writers = string.Join("; ", conflicts.Values);
            return new ApplyChangesResult(
                true,
                [],
                conflicts,
                $"Refused - {conflicts.Count} target file(s) were changed by another agent after this call started; nothing was written. " +
                $"{writers}. Next: re-read the file with {ToolCallHint.Call("ReadFile", ("filePath", firstPath))}, check that your change still applies, then retry. " +
                "If your change conflicts with the other agent's slice, stop and report to your dispatcher with a line starting MULTI-AGENT: and the writer named above.",
                WorkspaceInSync: true,
                WorkspaceVersion: _workspaceVersion,
                RefusalCode: ToolErrorCode.ConcurrentEditRefused);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Concurrent edit check failed; the write proceeds.");
            }

            return null;
        }
    }

    private static string DescribeWriter(EditAttribution entry) =>
    $"agent '{entry.AgentId}'"
    + (string.IsNullOrEmpty(entry.AgentType) ? string.Empty : $" ({entry.AgentType})")
    + $" via {entry.Tool ?? "an unknown tool"} at {entry.UtcTime:HH:mm:ss}Z"
    + (string.IsNullOrEmpty(entry.Reason) ? string.Empty : $": \"{entry.Reason}\"");

    /// <summary>
    /// A call's compile gate ran against the solution as it stood then. When a different known agent has written since the call
    /// started, this re-runs the gate against the current solution. It runs inside the lock, so the compile holds up other writers, and
    /// only when such a write exists. Returns null when the write may proceed. A check failure is logged and the write proceeds,
    /// so this check never blocks a write on its own.
    /// </summary>
    private async Task<ApplyChangesResult?> RevalidateAfterForeignWriteAsync(IReadOnlyDictionary<FilePathWrapper, string> changes, IReadOnlyCollection<FilePathWrapper> deletePaths, bool exactRestore, CancellationToken cancellationToken)
    {
        try
        {
            var ctx = ToolCallContext.Current;
            if (exactRestore || ctx is not { AgentId: { } agentId, GatePassed: true } || CurrentSolution is null)
            {
                return null;
            }

            var writer = _editAttributions.LatestForeignSince(ctx.StartSeq, agentId);
            if (writer is null)
            {
                return null;
            }

            var report = await ValidationEngine.ValidateChangesAsync(CurrentSolution, changes, (ctx.GateRemovePaths ?? []).Concat(deletePaths).ToList(), cancellationToken);
            if (!report.IsError || report.Diagnostics.Count == 0)
            {
                return null;
            }

            var first = report.Diagnostics[0];
            var why = $"{DescribeWriter(writer)} wrote while this call was running";
            return new ApplyChangesResult(
                true,
                [],
                changes.Keys.ToDictionary(path => path, _ => why),
                $"Refused - this change passed its compile check, but {why}, and it now introduces {report.Diagnostics.Count} new compiler error(s); nothing was written. " +
                $"First: {first.Id} in {Path.GetFileName((string)first.FilePath)}:{first.StartLine}: {first.Message} " +
                "Next: re-read the files involved, update your change, then retry. " +
                "If your change conflicts with the other agent's slice, stop and report to your dispatcher with a line starting MULTI-AGENT: and the writer named above.",
                WorkspaceInSync: true,
                WorkspaceVersion: _workspaceVersion,
                ValidationResult: report,
                RefusalCode: ToolErrorCode.ConcurrentEditRefused);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Re-validation after another agent's write failed; the write proceeds.");
            }

            return null;
        }
    }

    // Commits the call's pending edit effects to the effect index when this write stands: something was really written (not only no-op
    // files), nothing failed, and the rollback decision did not undo it (a rollback clears `succeeded`). Otherwise the pending effects are
    // dropped. Caller holds _solutionLock and the write lease; this takes neither lock and does no I/O. The change id is not known here (the
    // callers mint it after this method returns), so the effects enter the index without one and the blob writer stamps them
    // (ToolCallContext.StampCommittedEffects). Never fails the write.
    private void CommitEditEffects(List<string> succeeded, List<string> noOp, bool noFailures)
    {
        try
        {
            var context = ToolCallContext.Current;
            if (context is null)
            {
                return;
            }

            var wrote = noFailures && succeeded.Any(filePath => !noOp.Contains(filePath, PathComparison.Comparer));
            if (!wrote)
            {
                context.TakePendingEffects();
                return;
            }

            context.CommitPendingEffects(_editEffects);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Edit effect commit failed; the write itself succeeded.");
            }
        }
    }

    // Records this batch in the edit attribution ledger. Caller holds _solutionLock. Never fails the write: the files are
    // already on disk, so a recording problem only costs attribution. No-op files are in `succeeded` but were not written;
    // recording them would make a later writer look like it conflicts with a write that never happened.
    private void RecordEditAttributions(
        List<string> succeeded,
        List<string> noOp,
        IReadOnlyCollection<FilePathWrapper> deletePaths,
        Dictionary<string, string?> preImages)
    {
        try
        {
            var context = ToolCallContext.Current;
            foreach (var filePath in succeeded)
            {
                if (noOp.Contains(filePath, PathComparison.Comparer))
                {
                    continue;
                }

                if (deletePaths.Any(deleted => PathComparison.Comparer.Equals(deleted, filePath)))
                {
                    _editAttributions.Append(filePath, context, EditAttributionOp.Delete, hashAfter: null);
                    continue;
                }

                // A failed pre-image read is also null, so that rare case is labelled Create.
                var op = preImages.TryGetValue(filePath, out var preImage) && preImage is null
                    ? EditAttributionOp.Create
                    : EditAttributionOp.Write;
                _knownFileHashes.TryGetValue(filePath, out var hashAfter);
                _editAttributions.Append(filePath, context, op, hashAfter);
            }
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Edit attribution recording failed; the write itself succeeded.");
            }
        }
    }

    /// <inheritdoc/>
    public string ResolveEol(string filePath, string? preImageText)
    {
        return EolResolver.Resolve(EolModeOverride ?? EolPolicyOptions.Mode, preImageText, EditorConfigEolReader.Read(filePath));
    }

    // Resolver-based EOL pre-pass for ApplyProposedChangesAsync (plan_eol_policy_and_write_chokepoint.md step 5).
    // For every change: computes the bytes to write (whole-file conversion to the resolved target), and records an
    // attribution finding when the pre-image was itself not in the resolved style (it was written outside the
    // chokepoint). The finding is a record, never a refusal. Refusal is non-null only when the converted content is not
    // a single line-ending style; RefusalFile names the offending file. Nothing is written here.
    private (Dictionary<string, string> ContentsToWrite, List<Finding> Findings, string? Refusal, string? RefusalFile) ComputeEolPrePass(
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyDictionary<string, string?> preImages,
        bool exactRestore,
        string? operationLabel,
        bool verbatim = false)
    {
        var mode = EolModeOverride ?? EolPolicyOptions.Mode;
        var contentsToWrite = new Dictionary<string, string>();
        var findings = new List<Finding>();

        foreach (var change in changes)
        {
            string filePath = change.Key;
            var editorConfigEol = EditorConfigEolReader.Read(filePath);
            preImages.TryGetValue(filePath, out var pre);

            if (!EolWritePolicy.TryComputeContentToWrite(mode, filePath, pre, change.Value, editorConfigEol, exactRestore, out var contentToWrite, out var refusalMessage, verbatim))
            {
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning("{Message}", refusalMessage);
                }

                return (contentsToWrite, findings, refusalMessage ?? $"EOL change refused for '{filePath}'.", filePath);
            }

            contentsToWrite[filePath] = contentToWrite;

            // A verbatim write keeps the text as given, so a differing pre-image style is not an attribution concern either.
            if (exactRestore || verbatim || pre is null)
            {
                continue;
            }

            var preCounts = EolChangeGuard.Count(pre);
            if (preCounts.Total > 0 && (!preCounts.IsSingleStyle || preCounts.DominantTerminator != ResolveEol(filePath, pre)))
            {
                var message = $"pre-image of '{filePath}' was written outside the chokepoint (line endings: {preCounts.Describe()}); caller: {operationLabel ?? "unknown caller"}";
                findings.Add(new Finding("WriteChokepoint", message, FindingSeverity.Caution));
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning("{Message}", message);
                }
            }
        }

        return (contentsToWrite, findings, null, null);
    }

    /// <summary>
    /// Builds the info finding reported when a batch wrote existing files this agent never read, so the stale-read guard could not check them.
    /// </summary>
    private static Finding BuildUnobservedTargetFinding(IReadOnlyList<FilePathWrapper> targets)
    {
        var message = $"{targets.Count} target file(s) were changed without this agent having read them first, so staleness could not be checked: {string.Join(", ", targets.Select(t => Path.GetFileName((string)t)))}. Next: read a file with {ToolCallHint.Call("ReadFile", ("filePath", (string)targets[0]))} before editing it so a concurrent change is detected.";
        return new Finding("WriteChokepoint", message, FindingSeverity.Info);
    }

    // Fold-pending guard (non-latching). Runs only under the held _solutionLock. A target whose in-memory text differs from its
    // disk pre-image (beyond the BOM/EOL/trailing-whitespace trivia FoldComparison converges) is folded once from disk and
    // refused with FoldPending; a path already refused since its last fold proceeds with a Warning finding instead.
    // No-op rule: a target whose proposed content equals its disk pre-image (ordinal) is folded inline and never refused.
    private async Task<ApplyChangesResult?> CheckFoldPendingAsync(IEnumerable<FilePathWrapper> targets, Dictionary<string, string?> preImages, IReadOnlyDictionary<FilePathWrapper, string> proposed, DiagnosticReport? validationReport, List<Finding> foldFindings, CancellationToken cancellationToken)
    {
        var refuse = new List<FilePathWrapper>();
        var foldInline = new List<FilePathWrapper>();
        foreach (var target in targets.Distinct())
        {
            var solution = CurrentSolution;
            var documentId = solution?.GetDocumentIdsWithFilePath(target).FirstOrDefault();
            if (solution is null || documentId is null || !preImages.TryGetValue(target, out var diskText) || diskText is null)
            {
                continue;
            }

            var memoryText = (await solution.GetDocument(documentId)!.GetTextAsync(cancellationToken)).ToString();
            var fileName = Path.GetFileName((string)target);
            switch (FoldComparison.Compare(diskText, memoryText))
            {
                case FoldComparisonOutcome.Converged:
                    foldFindings.Add(new Finding("WriteChokepoint", $"{fileName}: the in-memory text and the disk text differ only by a BOM, line endings or trailing whitespace; treated as converged.", FindingSeverity.Info));
                    break;
                case FoldComparisonOutcome.Mismatch:
                    if (proposed.TryGetValue(target, out var proposedText) && string.Equals(proposedText, diskText, StringComparison.Ordinal))
                    {
                        foldInline.Add(target);
                    }
                    else if (_foldRefusedFiles.ContainsKey((string)target))
                    {
                        // TODO this persisting-mismatch Warning reuses WorkspaceStaleText.Recovery, whose text talks about a broken .csproj/.sln; the persisting-mismatch case needs its own recovery wording.
                        foldFindings.Add(new Finding("WriteChokepoint", $"{fileName} still differs from disk after a fold; the write proceeded against the in-memory text. {WorkspaceStaleText.Recovery}", FindingSeverity.Warning));
                    }
                    else
                    {
                        refuse.Add(target);
                    }
                    break;
            }
        }

        if (refuse.Count == 0 && foldInline.Count == 0)
        {
            return null;
        }

        // Fold the no-op and refused files from disk now (the lock is already held) so the retry sees the fresh text.
        await ApplyInMemoryDocumentUpdatesAsync(refuse.Concat(foldInline).Select(p => (string)p).ToList(), CancellationToken.None);
        Interlocked.Increment(ref _workspaceVersion);
        if (refuse.Count == 0)
        {
            return null;
        }

        // Re-compare after the fold. Marking must follow the fold, because NoteFileFolded clears the marker.
        var refused = new Dictionary<FilePathWrapper, string>();
        foreach (var target in refuse)
        {
            refused[target] = "changing on disk; retry in a moment";
            var solution = CurrentSolution;
            var documentId = solution?.GetDocumentIdsWithFilePath(target).FirstOrDefault();
            if (solution is null || documentId is null || !preImages.TryGetValue(target, out var diskText) || diskText is null)
            {
                continue;
            }

            var memoryText = (await solution.GetDocument(documentId)!.GetTextAsync(cancellationToken)).ToString();
            if (FoldComparison.Compare(diskText, memoryText) == FoldComparisonOutcome.Mismatch)
            {
                _foldRefusedFiles[(string)target] = 0;
            }
        }

        return new ApplyChangesResult(
            true,
            [],
            refused,
            $"{ToolErrorCode.FoldPending}: {refused.Count} target file(s) are changing on disk; nothing was written. Next: retry the same call in a moment.",
            WorkspaceInSync: true,
            WorkspaceVersion: _workspaceVersion,
            PreImages: preImages,
            ValidationResult: validationReport,
            RefusalCode: ToolErrorCode.FoldPending);
    }

    // A document whose text was just folded into CurrentSolution from disk (WithDocumentText/AddDocument)
    // now holds constant, recoverable text that is exactly `content`. Record that content's hash as its
    // baseline, using the same hash/key convention as PopulateKnownFileHashes and the successful-write
    // updates: otherwise the document would be baseline-less, and a later real external edit could be
    // missed by the hash gate while the workspace still serves the folded (stale) text.
    private void RecordFoldedDocumentBaseline(string filePath, string content)
        => _knownFileHashes[new FilePathWrapper(filePath)] = ComputeContentHash(content);

    // Fast in-memory path -> O(files), no MSBuild, no I/O beyond reading .cs file content.
    // Returns true when a structural file (.csproj / .sln / .props / .targets) was among the affected files and a
    // full MSBuild reload is needed; the caller fires that reload after releasing the lock.
    // A .cs file that cannot be read is skipped and recorded (RecordUnfoldedFile), so HasUnfoldedFiles and ReloadFailure report it.
    // Guards only on CurrentSolution == null so it also works in SetTestSolution test scenarios.
    internal async Task<bool> ApplyInMemoryDocumentUpdatesAsync(List<string> affectedFiles, CancellationToken cancellationToken)
    {
        if (CurrentSolution == null)
        {
            return false;
        }

        bool needsFullReload = false;

        foreach (var filePath in affectedFiles)
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();

            if (ext is ".csproj" or ".sln" or ".slnx" || WorkspaceStaleText.IsBuildConfigFile(filePath))
            {
                needsFullReload = true;
                continue;
            }

            if (ext != ".cs")
            {
                continue;
            }

            if (!File.Exists(filePath))
            {
                NoteFileFolded(filePath);
                // File is gone (e.g. the old half of a rename) -> drop its tracked Document so
                // the type it declared doesn't keep existing twice in the compilation.
                var deletedDocId = CurrentSolution.GetDocumentIdsWithFilePath(filePath).FirstOrDefault();
                if (deletedDocId != null)
                {
                    CurrentSolution = CurrentSolution.RemoveDocument(deletedDocId);
                }
                continue;
            }

            string content;
            try
            {
                content = await FileIoHelper.ReadAllTextAsync(filePath, cancellationToken);
            }
            catch (Exception ex)
            {
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning("Could not read {FilePathWrapper} for in-memory update: {Message}", filePath, ex.Message);
                }
                RecordUnfoldedFile(filePath, ex);
                continue;
            }

            NoteFileFolded(filePath);

            var sourceText = SourceText.From(content, Encoding.UTF8);

            var doc = CurrentSolution.Projects
                .SelectMany(p => p.Documents)
                .FirstOrDefault(d => string.Equals(d.FilePath, filePath, StringComparison.OrdinalIgnoreCase));

            if (doc != null)
            {
                CurrentSolution = CurrentSolution.WithDocumentText(doc.Id, sourceText);
                RecordFoldedDocumentBaseline(filePath, content);
            }
            else
            {
                var project = SolutionProjectLocator.FindContainingProject(CurrentSolution, filePath);
                if (project != null)
                {
                    var docId = DocumentId.CreateNewId(project.Id);
                    var fileName = Path.GetFileName(filePath);
                    CurrentSolution = CurrentSolution.AddDocument(docId, fileName, sourceText, filePath: filePath);
                    RecordFoldedDocumentBaseline(filePath, content);
                }
                else
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        _logger.LogWarning("New .cs file {FilePathWrapper} does not belong to any project in the solution; skipping in-memory update.", filePath);
                    }
                }
            }
        }

        _lastLoadedAt = DateTime.UtcNow;

        // Prune expired _internalChanges entries to prevent the FileSystemWatcher from
        // treating stale entries as live and re-arming the debounce timer.
        var cutoff = DateTime.UtcNow.AddSeconds(-5);
        foreach (var key in _internalChanges.Keys.ToList())
        {
            if (_internalChanges.TryGetValue(key, out var entry) && entry.Timestamp < cutoff)
            {
                _internalChanges.TryRemove(key, out _);
            }
        }

        return needsFullReload;
    }

    // Full MSBuild reload -> runs outside the lock, re-acquires it only to swap CurrentSolution.
    // Callers fire this on a background Task.Run after releasing the main lock.
    private async Task ReloadWorkspaceFromDiskAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        var slnPath = SolutionPath;
        if (string.IsNullOrEmpty(slnPath))
        {
            return;
        }

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Background MSBuild reload: {SlnPath}", slnPath);
        }

        // Open outside the lock (slow MSBuild load); OpenFreshWorkspaceAsync disposes the new instance itself if the open throws.
        MSBuildWorkspace newWorkspace;
        Solution newSolution;
        try
        {
            (newWorkspace, newSolution) = await OpenFreshWorkspaceAsync(slnPath, cancellationToken);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
            {
                _logger.LogError(ex, "Background MSBuild reload failed for {SlnPath}", slnPath);
            }
            // TODO a ProjectLoadFailedException here does not re-baseline the structural file hashes (the debounce path does, under the lock), so reverting a broken project file to its previous content is hash-confirmed as a no-op and the failure stays until a LoadSolution(forceReload) or another edit.
            RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteReload, slnPath, ex, oldWorkspaceKept: true);
            return;
        }

        // Brief re-acquisition of the lock only to swap the workspace and solution.
        try
        {
            await _solutionLock.WaitAsync(cancellationToken);
        }
        catch
        {
            newWorkspace.Dispose();
            throw;
        }

        try
        {
            SwapInFreshWorkspaceLocked(newWorkspace, newSolution, pruneInternalChanges: true);
            _warmup?.OnSolutionReloaded(newSolution, _workspaceVersion);
        }
        catch
        {
            // The swap throws only before it assigns _workspace; never dispose an instance that already became _workspace.
            if (!ReferenceEquals(_workspace, newWorkspace))
            {
                newWorkspace.Dispose();
            }
            throw;
        }
        finally
        {
            _solutionLock.Release();
        }
    }

    // Test seam so tests can make the MSBuild open throw; default is the real open.
    internal Func<MSBuildWorkspace, string, CancellationToken, Task<Solution>> OpenSolutionOverride { get; set; } = static (ws, path, ct) => ws.OpenSolutionAsync(path, null, ct);

    // Test seam: when set, replaces the post-write in-memory fold call so a test can make the fold throw; null in production.
    internal Func<List<string>, CancellationToken, Task<bool>>? PostWriteFoldOverride { get; set; }

    // No lock needed; the old workspace is never touched here.
    private async Task<(MSBuildWorkspace Workspace, Solution Solution)> OpenFreshWorkspaceAsync(string solutionPath, CancellationToken cancellationToken)
    {
        // Same MSBuild properties as LoadSolutionAsync so NuGet audit (NU1901-NU1904) does not block loading.
        var workspace = MSBuildWorkspace.Create(new Dictionary<string, string>
        {
            { "NuGetAudit", "false" },
            { "NuGetAuditLevel", "critical" }
        });
        var projectFailures = new ProjectLoadFailureCollector();
        workspace.RegisterWorkspaceFailedHandler(d =>
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning("Refresh error: {Message}", d.Diagnostic.Message);
            }
            projectFailures.Observe(d.Diagnostic);
        });

        try
        {
            var solution = await OpenSolutionOverride(workspace, solutionPath, cancellationToken);
            if (projectFailures.HasFailures)
            {
                // MSBuildWorkspace reports an unparseable or missing project file only through WorkspaceFailed and still
                // returns a solution in which that project has no documents, so the open does not throw. Fail the reload
                // here instead: the callers keep the previous (complete) workspace, record the failure, and the debounce
                // path retries once. A swap would silently drop the project's documents.
                throw new ProjectLoadFailedException(projectFailures.Describe());
            }

            return (workspace, solution);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    // Caller must hold _solutionLock. Step order matters: hashes are recorded before anything is swapped,
    // so a throw leaves the old state intact; the old workspace is disposed last.
    private void SwapInFreshWorkspaceLocked(MSBuildWorkspace newWorkspace, Solution newSolution, bool pruneInternalChanges, bool clearReloadFailure = true)
    {
        RecordStructuralFileHashes(newSolution);

        var old = _workspace;
        _workspace = newWorkspace;
        CurrentSolution = newSolution;

        // ProjectIds are not stable across a full workspace recreation, so cached Compilations are unusable.
        _compilationCache.Clear();
        _warmup?.OnWorkspaceSwapped();

        _lastLoadedAt = DateTime.UtcNow;
        Interlocked.Increment(ref _workspaceVersion);

        if (pruneInternalChanges)
        {
            var cutoff = DateTime.UtcNow.AddSeconds(-5);
            foreach (var key in _internalChanges.Keys.ToList())
            {
                if (_internalChanges.TryGetValue(key, out var entry) && entry.Timestamp < cutoff)
                {
                    _internalChanges.TryRemove(key, out _);
                }
            }
        }

        if (clearReloadFailure)
        {
            // A successful reload swap is a successful full load; LoadSolutionAsync passes clearReloadFailure: false
            // and sets the field itself on full success.
            _lastSuccessfulLoadUtc = DateTime.UtcNow;
            ClearReloadFailure();
        }

        try
        {
            old?.Dispose();
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Disposing the replaced workspace failed");
            }
        }
    }

    /// <summary>
    /// Attempts to re-write files that failed in previous attempts using cached content.
    /// </summary>
    public async Task<ApplyChangesResult> RetryFailedChangesAsync(List<string>? specificFiles = null, int retryCount = 3, CancellationToken cancellationToken = default)
    {
        var toRetry = new DocumentChangeSet();

        if (specificFiles == null || specificFiles.Count == 0)
        {
            foreach (var kvp in _failedChangesCache)
            {
                toRetry[kvp.Key] = kvp.Value;
            }
        }
        else
        {
            foreach (var file in specificFiles)
            {
                if (_failedChangesCache.TryGetValue(file, out var content))
                {
                    toRetry[file] = content;
                }
            }
        }

        if (toRetry.Count == 0)
        {
            return new ApplyChangesResult(false, new List<string>(), new Dictionary<FilePathWrapper, string>(), "No matching failed changes found in cache to retry.");
        }

        return await ApplyProposedChangesAsync(toRetry, retryCount);
    }

    public void Dispose()
    {
        _disposed = true;
        _warmup?.OnManagerDisposed();

        // A plain _debounceTimer.Dispose() does not wait for an already-running
        // OnDebounceTimerElapsed callback to finish, so that callback's finally block can still run
        // concurrently with (or after) _solutionLock.Dispose() below. That used to throw an unguarded
        // ObjectDisposedException from inside the finally block -> fatal, since the callback is async
        // void and the exception has no caller to propagate to. Blocking here on the callback's
        // completion (via the Dispose(WaitHandle) overload) was tried as the fix, but that wait is
        // itself unbounded on _solutionLock contention the callback is waiting on -> if the lock is
        // held by slow, unrelated work (an LLM round-trip, a build) when Dispose() runs, this blocks
        // indefinitely instead of crashing, trading a crash for a silent hang. See
        // docs/current/project_dispose_waithandle_deadlock_found.md. The actual fix is the guard
        // directly around the throwing call, in OnDebounceTimerElapsed's finally block below (catches
        // ObjectDisposedException from _solutionLock.Release()) -> that alone closes the crash without
        // Dispose() ever needing to block on the callback.
        _debounceTimer.Dispose();

        _workspace?.Dispose();
        _watcher?.Dispose();
        foreach (var watcher in _outOfTreeWatchers)
        {
            watcher.Dispose();
        }
        _outOfTreeWatchers.Clear();
        _solutionLock.Dispose();
        GC.SuppressFinalize(this);
    }

    // ── Circuit breaker public API ────────────────────────────────────────────

    /// <summary>
    /// Records the outcome of a batch operation and advances the circuit breaker state.
    /// Call once per batch-first mutation tool after work completes.
    /// Rollbacks are weighted 2× against plain failures (skips are benign and do not advance the streak).
    /// </summary>
    public void RecordBatchOutcome(int succeeded, int failed, int rolledBack, int skipped) =>
        _mutationBreaker.RecordBatchOutcome(succeeded, failed, rolledBack, skipped);

    /// <summary>
    /// Returns a halt BatchResultSummary if the breaker is open (call at the top of every mutating tool).
    /// Returns null when tools may proceed.
    /// </summary>
    public BatchResultSummary? CheckBreaker() => _mutationBreaker.CheckBreaker();

    /// <summary>
    /// Clears all circuit breaker state and re-enables mutating tools.
    /// Manual only -> never auto-reset by design.
    /// </summary>
    void IManualCircuitBreaker.Reset() => _mutationBreaker.Reset();

    // This class implements three distinct breakers (IManualCircuitBreaker,
    // IAutomaticCircuitBreaker, IUnrecoverableBreaker) that each redeclare ICircuitBreaker's
    // members with their own meaning -> there is no single correct answer for "IsTripped()" on the
    // bare ICircuitBreaker view, so it isn't meant to be called through that type. Cast to the
    // specific breaker interface instead.
    private static NotSupportedException AmbiguousBreakerView() =>
        new($"Ambiguous: cast to {nameof(IManualCircuitBreaker)}, {nameof(IAutomaticCircuitBreaker)} or {nameof(IUnrecoverableBreaker)} instead of calling through the base {nameof(ICircuitBreaker)}.");

    bool ICircuitBreaker.IsTripped() => throw AmbiguousBreakerView();
    string? ICircuitBreaker.StateMessage() => throw AmbiguousBreakerView();

    // ── IUnrecoverableBreaker ─────────────────────────────────────────────────

    /// <summary>
    /// Records an unrecoverable blob-integrity fault. Not reversible: see
    /// <see cref="IUnrecoverableBreaker"/> for why no reset exists.
    /// </summary>
    void IUnrecoverableBreaker.Trip(string toolName, string changeId, string diagnostic) =>
        _unrecoverableBreaker.Trip(toolName, changeId, diagnostic);

    bool IUnrecoverableBreaker.IsTripped() => _unrecoverableBreaker.IsTripped();

    string? IUnrecoverableBreaker.StateMessage() => _unrecoverableBreaker.StateMessage();

    /// <summary>True when the mutating-tools breaker is currently open.</summary>
    bool IManualCircuitBreaker.IsTripped() => _mutationBreaker.IsTripped();

    /// <summary>Same directive text as CheckBreaker()/GetBreakerStatus(); null when not tripped.</summary>
    string? IManualCircuitBreaker.StateMessage() => _mutationBreaker.StateMessage();

    /// <summary>Returns the current severity tier for inclusion in BatchResultSummary.</summary>
    public string GetBreakerSeverity() => _mutationBreaker.GetBreakerSeverity();

    /// <summary>Returns the human-readable directive for inclusion in BatchResultSummary.</summary>
    public string GetBreakerDirective() => _mutationBreaker.GetBreakerDirective();

    /// <summary>Returns a full snapshot of circuit breaker state for the get_breaker_status tool.</summary>
    public BreakerStatusReport GetBreakerStatus() => _mutationBreaker.GetBreakerStatus();

    // ── Orientation breaker public API ────────────────────────────────────────

    /// <summary>
    /// Records a SearchSolutionText outcome; trips after OrientationBreakerTripThreshold
    /// consecutive zero-match calls. Returns true only on the call that flips the breaker open.
    /// </summary>
    public bool RecordSearchOutcome(int matchCount) => _orientationBreaker.RecordSearchOutcome(matchCount);

    /// <summary>True when the orientation breaker is currently restricting tool calls to the orienting allowlist.</summary>
    bool IAutomaticCircuitBreaker.IsTripped() => _orientationBreaker.IsTripped();

    /// <summary>Directive describing the orientation breaker's tripped state; null when not tripped.</summary>
    string? IAutomaticCircuitBreaker.StateMessage() => _orientationBreaker.StateMessage();

    /// <summary>The orientation directive naming only tools <paramref name="isCallable"/> accepts.</summary>
    string? IAutomaticCircuitBreaker.StateMessage(Func<string, bool>? isCallable) => _orientationBreaker.StateMessage(isCallable);

    /// <summary>Clears the orientation breaker and its zero-match streak. Called automatically by the request filter -> no manual reset tool.</summary>
    void IAutomaticCircuitBreaker.Reset() => _orientationBreaker.Reset();

    public FilePathWrapper ResolveFromWire(string? filepath)
    {
        string? solutionRoot = this.GetSolutionRoot();

        // Validated == false is ambiguous on its own: it means either "filepath itself was
        // empty/invalid" or "no solution is loaded" (so there was no root to resolve against).
        // Callers must be able to tell these apart instead of always reporting "path is invalid"
        // when the actual fix is to call LoadSolution. Check CurrentSolution directly rather than
        // GetSolutionRoot(): an in-memory test solution (SetTestSolution) has CurrentSolution set
        // but no on-disk path, so GetSolutionRoot() returns null even though a solution genuinely
        // is loaded -> that case must fall through to normal path resolution, not be misreported as
        // "no solution loaded."
        if (CurrentSolution is null && SolutionLoadStatus == SolutionLoadStatus.Loading)
        {
            // This is the only sanctioned synchronous wait on a load: every file-path tool resolves its path
            // here before it touches the solution, and ResolveFromWire is synchronous, so waiting here covers
            // them all with one bounded (DefaultLoadTimeout, 30 s unless a test factory raised it) block of a pool thread. There is no
            // SynchronizationContext on the server, so this cannot deadlock the load. After a timeout the
            // NoSolutionLoaded result below is returned as before (ReadFile of an absolute path still falls
            // back to the disk).
            WaitForLoadAsync(DefaultLoadTimeout, CancellationToken.None).GetAwaiter().GetResult();
            // The root was read before the wait, when no solution was loaded yet.
            solutionRoot = this.GetSolutionRoot();
        }

        if (CurrentSolution is null)
        {
            return new FilePathWrapper(string.Empty, failureReason: FilePathFailureReason.NoSolutionLoaded);
        }

        if (string.IsNullOrWhiteSpace(filepath))
        {
            return new FilePathWrapper(string.Empty, failureReason: FilePathFailureReason.PathInvalid);
        }

        return FilePathWrapper.ResolveFromWire(filepath, solutionRoot);
    }

    // In PersistentWorkspaceManager
    private readonly Dictionary<string, SymbolHandle> _trackedSymbols = new();

    public void TrackSymbol(string agentHandle, SymbolHandle handle)
    {
        _trackedSymbols[agentHandle] = handle;
    }

    public Task<ISymbol?> ResolveSymbolAsync(SymbolHandle handle, CancellationToken cancellationToken) => _symbolResolver.ResolveSymbolAsync(handle, cancellationToken);
    public Task<ISymbol?> ResolveByDocCommentIdAsync(string symbolId, string projectName, CancellationToken cancellationToken = default) => _symbolResolver.ResolveByDocCommentIdAsync(symbolId, projectName, cancellationToken);

    // v1 -> single integration point for all symbol-accepting tools
    public Task<SymbolResolution> ResolveFromWireAsync(
        string projectName,
        string docCommentId,
        CancellationToken cancellationToken,
        Func<string, string?>? retryCall = null) =>
        // The not-found path (shape check, missing-parameter-list fallback, ranked candidates) is shared with the test fake.
        SymbolWireResolver.ResolveAsync(
            this.ResolveSymbolAsync,
            ct => this.GetSolutionAsync(ReadSource.Committed, ct),
            projectName,
            docCommentId,
            cancellationToken,
            retryCall,
            _activeToolSurface is null ? null : _activeToolSurface.IsCallable);

    private static int CountLines(string text)
    {
        int count = 1;
        foreach (var c in text)
        {
            if (c == '\n')
            {
                count++;
            }
        }
        return count;
    }

    private readonly IScopedOperationLedger _ledger;
    // Who opened the open scoped operation ledger, for the SingleAgent opener check; only meaningful while `_ledger.OpenOperationName` is not null.
    private string? _ledgerOpenerAgentId;
    private string? _ledgerOpenerAgentType;
    private string? _ledgerOpenerTool;

    // Single-agent opener check: while a ledger is open, only the agent that opened it may write.
    private string? ScopedLedgerOpenerConflict()
    {
        try
        {
            if (AgentOperatingModeOptions.Effective != AgentOperatingMode.SingleAgent)
            {
                return null;
            }

            if (_ledger.OpenOperationName is null)
            {
                return null;
            }

            var ctx = ToolCallContext.Current;
            if (_ledgerOpenerAgentId is null || ctx?.AgentId is null)
            {
                return null;
            }

            if (string.Equals(_ledgerOpenerAgentId, ctx.AgentId, StringComparison.Ordinal))
            {
                return null;
            }

            var openerType = string.IsNullOrEmpty(_ledgerOpenerAgentType) ? string.Empty : $" ({_ledgerOpenerAgentType})";
            return $"The scoped operation ledger for '{_ledger.OpenOperationName}' was opened by agent '{_ledgerOpenerAgentId}'" + openerType + $" via {_ledgerOpenerTool ?? "an unknown tool"}; only that agent may write until it resolves the unresolved call sites. Wait for it, or if you must edit now, stop and report to your dispatcher with a line starting MULTI-AGENT: and the opener named above.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Scoped ledger opener check failed; allowing the write");
            return null;
        }
    }

    // -- IScopedOperationLedger -- pass-through to the injected engine; see ScopedOperationLedgerEngine.

    public bool TryOpen(string operationName, IReadOnlyList<LedgerEntryBase> entries, out string? rejectionReason, string? openingChangeId = null)
    {
        if (AgentOperatingModeOptions.Effective == AgentOperatingMode.MultiAgent)
        {
            rejectionReason = "Multi-step edits through a scoped operation ledger are refused in MultiAgent mode, because another agent could be editing the same files. Resolve the unresolved call sites in one step, or restart the server with --operating-mode=single-agent.";
            return false;
        }

        var opened = _ledger.TryOpen(operationName, entries, out rejectionReason, openingChangeId);
        if (opened)
        {
            var ctx = ToolCallContext.Current;
            _ledgerOpenerAgentId = ctx?.AgentId;
            _ledgerOpenerAgentType = ctx?.AgentType;
            _ledgerOpenerTool = ctx?.ToolName;
        }

        return opened;
    }
    public bool IsBlocked(FilePathWrapper filePath, out string? blockReason) => _ledger.IsBlocked(filePath, out blockReason);
    public void RecordFix(IReadOnlyList<string> entryIds, string changeId) => _ledger.RecordFix(entryIds, changeId);
    public void RecordUndo(string changeId) => _ledger.RecordUndo(changeId);
    public bool TryRelease() => _ledger.TryRelease();
    public IReadOnlyList<LedgerEntryBase> GetOpenEntries() => _ledger.GetOpenEntries();
    public string? OpenOperationName => _ledger.OpenOperationName;
    public string? OpeningChangeId => _ledger.OpeningChangeId;
    public int ForceRelease() => _ledger.ForceRelease();

    private readonly UnrecoverableCircuitBreaker _unrecoverableBreaker;

    private readonly MutationCircuitBreaker _mutationBreaker;

    private readonly OrientationCircuitBreaker _orientationBreaker;

    private readonly ToolCallRateLimiter _rateLimiter = new();

    private readonly SymbolResolver _symbolResolver;

    /// <summary>
    /// <see cref="IWorkspaceReader"/> implementation. Serves a cached <see cref="Compilation"/> for
    /// <paramref name="projectId"/> when one exists; otherwise builds it once and caches the build
    /// task so concurrent callers for the same project await the same build rather than racing
    /// separate ones. Invalidated only by <see cref="ApplyProposedChangesAsync"/> for exactly the
    /// project(s) a successful write touched -- see docs/current/proposals/proposal_compilation_cache.md.
    /// </summary>
    public async Task<Compilation> GetCompilationAsync(ProjectId projectId, ReadSource source, CancellationToken cancellationToken)
    {
        var solution = await GetSolutionAsync(source, cancellationToken);
        if (solution.GetProject(projectId) is null)
        {
            throw new ArgumentException($"No project with id '{projectId}' in the current solution.", nameof(projectId));
        }

        var buildTask = _compilationCache.GetOrAdd(projectId, static (id, sol) => BuildCompilationAsync(sol, id, CancellationToken.None), solution);
        try
        {
            return await buildTask.WaitAsync(cancellationToken);
        }
        catch
        {
            // A failed build must not poison the cache for the next caller.
            _compilationCache.TryRemove(new KeyValuePair<ProjectId, Task<Compilation>>(projectId, buildTask));
            throw;
        }

        static async Task<Compilation> BuildCompilationAsync(Solution solution, ProjectId projectId, CancellationToken cancellationToken)
        {
            var project = solution.GetProject(projectId)!;
            return await project.GetCompilationAsync(cancellationToken)
                ?? throw new InvalidOperationException($"Project '{project.Name}' does not support compilation.");
        }
    }
}
