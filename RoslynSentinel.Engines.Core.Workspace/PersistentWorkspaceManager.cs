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

using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Locking;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.RepoQuery;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>
/// Production <see cref="IWorkspaceManager"/>: loads and mutates a real MSBuild-backed
/// <see cref="Microsoft.CodeAnalysis.Solution"/> on disk. For tests, prefer
/// <c>RoslynSentinel.Tests.Fakes.FakeWorkspaceManager</c> (lightweight, in-memory, throws
/// NotImplementedException on unstubbed members) unless the test specifically needs this class's
/// real load/write/watch behavior against actual files -> in that case use
/// <c>RoslynSentinel.Tests.TestSolutionFixture</c>, which stands up a disposable on-disk copy of
/// the Samples/ContosoOrders scenario and loads it through this class.
/// Views (narrower interfaces over this class): <c>IWorkspaceManager</c>, <c>ISolutionProvider</c>,
/// <c>IWorkspaceReader</c>, <c>IWorkspaceMutator</c>, <c>IEolResolver</c>. This class only holds, loads,
/// reads and writes the solution; other work lives in role objects reached through accessors.
/// </summary>
public class PersistentWorkspaceManager : IDisposable, IWorkspaceManager, ISolutionProvider, IWorkspaceHealthReporter, IWorkspaceMutator, IWorkspaceReader, ISolutionCandidateSource
{

    private readonly ILogger<IWorkspaceManager> _logger;
    
    private readonly WorkspaceKernel _kernel;
    // Keyed by file path: PathComparison.Comparer (OrdinalIgnoreCase), not the default comparer, so
    // a watcher path and a caller path that differ only in casing (c:\ vs C:\) are one entry.
    private readonly PendingFoldQueue _pendingFolds = new();
    private readonly DriftList _driftList = new();
    private volatile bool _disposed = false;
    // The expected-write registry (in _fileBaseline) and _driftList are the older path-key + ~5s-freshness-window
    // self-write-suppression mechanism (see AcceptWatcherEvent). The hash baseline (_fileBaseline, below) is a
    // newer, content-based check layered IN FRONT of this one, not a replacement -> deliberately,
    // per docs/current/ideas/closed/idea_external_drift_hard_blocker.md's "Decisions" section. The hash check
    // is the authoritative signal for "did this file's content actually change"; these older
    // mechanisms remain unreplaced behind it for now. Do not read the coexistence of both mechanisms
    // as an unintentional half-finished migration -> it is a deliberate staged rollout, and
    // the expected-write registry/_driftList are an intentional future-removal candidate once the
    // hash-based gate has proven itself in production, not a bug to "clean up" reflexively.
    // The registry is keyed by FilePathWrapper: written with the caller's casing, read with the watcher's
    // e.FullPath casing (via PathKeys.Of) -> the wrapper's canonical form makes a c:\ vs C:\ difference still match.

    /// <summary>Per-instance EOL mode override; the effective mode is this, else <see cref="EolPolicyOptions.Mode"/>. Lets tests pick a mode without touching the static.</summary>
    public EolMode? EolModeOverride
    {
        get => _eolPrePass.ModeOverride; set => _eolPrePass.ModeOverride = value;
    }

    // Edit attribution role: owns the ledger and the effect index.
    private readonly EditAttributionState _editAttribution = new();

    /// <inheritdoc/>
    public IEditAttributionState EditAttribution => _editAttribution;

    /// <inheritdoc/>
    public IWorkspaceLoadTracking LoadTracking => _loadTracker;

    // Content-hash baseline: path (normalized via FilePathWrapper's own case-insensitive, separator-
    // canonicalized equality/hashing) -> SHA-256 of the last content RoslynSentinel itself wrote or
    // loaded for that file. Populated wholesale on LoadSolutionAsync, updated per-file on a
    // successful ApplyProposedChangesAsync write, and consulted first in AcceptWatcherEvent: a
    // watcher event whose on-disk hash still matches the recorded hash is provably our own echo or
    // a no-op, regardless of path-key formatting or timing -> see the hard-blocker doc for why this
    // closes a whole class of false positive, not just today's two known bugs.
    // BOM tracking (same helper): path -> whether the file has a UTF-8 BOM, used to preserve its
    // encoding when writing changes back. Populated wholesale on LoadSolutionAsync and by RegisterOwnWrites, and re-read
    // from disk for every existing target at the start of each chokepoint write, because the hash gate is BOM-blind and
    // never reports a BOM-only external change. A missing file keeps its entry, so restoring a deleted file keeps its BOM.
    private readonly FileBaseline _fileBaseline = new();
    private readonly ObservedHashLedger _observedLedger = new();

    internal FileBaseline FileBaselineForTest => _fileBaseline;

    // Load counters, the load-wait signal and the last load outcome (set in the constructor, over the kernel).
    private readonly WorkspaceLoadTracker _loadTracker;
    // The file-system watchers (solution directory plus out-of-tree project roots) and the trailing-edge debounce timer.
    private readonly DebouncedFileWatcher _fileWatcher;
    // Delay before the automatic debounce retry (test seam); forwards to the coordinator, which owns the retry state.
    internal int DebounceRetryDelayMs { get => _coordinator.DebounceRetryDelayMs; set => _coordinator.DebounceRetryDelayMs = value; }

    public SolutionLoadState LoadState => _loadTracker.LoadState;

    /// <inheritdoc/>
    public SolutionCandidates GetSolutionCandidates()
        => SolutionCandidateFinder.Find(_loader.LastRequestedSolutionPath, BaseRepoDirectory, Directory.GetCurrentDirectory());

    // Test seam: the load tracker that owns the reload failure and the fold sets.
    internal WorkspaceLoadTracker LoadTrackerForTest => _loadTracker;

    public SolutionLoadStatus SolutionLoadStatus => _loadTracker.SolutionLoadStatus;

    public Task<SolutionLoadStatus> WaitForLoadAsync(TimeSpan timeout, CancellationToken cancellationToken)
        => _loadTracker.WaitForLoadAsync(timeout, cancellationToken);

    /// <summary>
    /// Base repository directory used to resolve relative solution paths passed to <see cref="LoadSolutionAsync"/>.
    /// Defaults to <see cref="AppDomain.CurrentDomain"/>'s base directory when not explicitly set
    /// (e.g. via the server's --base-repo-dir startup argument).
    /// </summary>
    public string? BaseRepoDirectory
    {
        get; set;
    }

    /// <summary>The three breaker roles (manual, orientation, unrecoverable). Built once in the constructor; no per-call allocation.</summary>
    public WorkspaceBreakers Breakers
    {
        get;
    }

    /// <summary>Per-tool-call rate limiter for this workspace.</summary>
    public IRateLimiter RateLimiter => _rateLimiter;

    /// <summary>Observed-content ledger for this workspace.</summary>
    public IObservedContentLedger ObservedContent => _observedLedger;

    /// <summary>Scoped operation ledger for this workspace.</summary>
    public IScopedOperationLedger OperationLedger => _ledger;

    /// <summary>Symbol resolver for this workspace.</summary>
    public ISymbolResolver Symbols => _symbolResolver;
    // Points at the solution-wide shared instance rather than constructing its own, per
    // docs/current/plans/closed/plan_shared_json_serializer_options.md.
    private static readonly JsonSerializerOptions _jsonOptions = SharedJsonOptions.Default;

    // Guards MSBuildLocator.RegisterInstance, which is process-global and not safe to call
    // from more than one thread at a time (e.g. multiple test fixtures constructing this type
    // concurrently under NUnit's ParallelScope.Fixtures).
    private static readonly Lock MsBuildRegistrationLock = new();

    /// <summary>
    /// Timeout the LoadSolutionAsync overloads without an explicit timeout apply; forwards to
    /// <see cref="SolutionReader.DefaultLoadTimeout"/>, which owns the default (SolutionLoadWait.DefaultTimeout, 30 s).
    /// </summary>
    public TimeSpan DefaultLoadTimeout
    {
        get => _reader.DefaultLoadTimeout; set => _reader.DefaultLoadTimeout = value;
    }

    private readonly SolutionReader _reader;

    private readonly EolPrePass _eolPrePass;

    private readonly IRepoProbe? _repoProbe;

    private readonly IWorkspaceWarmup? _warmup;

    private readonly SentinelConfiguration? _analyzerRuleConfig;

    private readonly WorkspaceStartupMaintenance _startupMaintenance;

    // Folds on-disk changes into the in-memory solution (read-path folds, the in-memory document update, deleted-document removal).
    private readonly DocumentFolder _folder;

    // P6b helpers (contract skeleton, Step 2): unused until Steps 3-6 move the bodies in.
    private readonly StructuralBaselineRecorder _structuralBaseline;
    private readonly WorkspaceOpenAndSwap _openAndSwap;
    private readonly SolutionLoader _loader;
    private readonly ReloadCoordinator _coordinator;
    private readonly WriteChokepoint _chokepoint;

    public PersistentWorkspaceManager(ILogger<IWorkspaceManager> logger, IRepoProbe? repoProbe = null, SentinelConfiguration? analyzerRuleConfig = null, IWorkspaceWarmup? warmup = null)
    {
        _logger = logger;
        _kernel = new WorkspaceKernel(logger);
        _loadTracker = new WorkspaceLoadTracker(_kernel);
        _folder = new DocumentFolder(_kernel, _pendingFolds, _loadTracker, _fileBaseline, () => _fileWatcher!.HasPendingOverflow, logger);
        _reader = new SolutionReader(_kernel, _loadTracker);
        _eolPrePass = new EolPrePass(logger);
        _ledger = new OpenerTrackingLedger(new ScopedOperationLedgerEngine(), logger);
        _repoProbe = repoProbe;
        _warmup = warmup;
        _analyzerRuleConfig = analyzerRuleConfig;
        _startupMaintenance = new WorkspaceStartupMaintenance(_logger, _analyzerRuleConfig, _editAttribution);
        _unrecoverableBreaker = new UnrecoverableCircuitBreaker(logger);
        _mutationBreaker = new MutationCircuitBreaker(logger);
        _orientationBreaker = new OrientationCircuitBreaker(logger, OrientationBreakerOptions.TripThreshold);
        Breakers = new WorkspaceBreakers(_mutationBreaker, _orientationBreaker, _unrecoverableBreaker);
        _symbolResolver = new SymbolResolver(ct => _reader.GetSolutionAsync(ReadSource.Committed, ct));
        // Dependency order: recorder, open-and-swap, loader, coordinator. The watcher is built after them; they reach it through a lambda over the field.
        _structuralBaseline = new StructuralBaselineRecorder(_kernel, _fileBaseline, logger);
        _openAndSwap = new WorkspaceOpenAndSwap(_kernel, _loadTracker, _fileBaseline, _warmup, _structuralBaseline, logger);
        _loader = new SolutionLoader(_kernel, _loadTracker, _structuralBaseline, _openAndSwap, () => _fileWatcher!, () => BaseRepoDirectory, _driftList, _editAttribution, _startupMaintenance, _repoProbe, _warmup, logger);
        _coordinator = new ReloadCoordinator(_kernel, _loadTracker, _structuralBaseline, _openAndSwap, _pendingFolds, _folder, () => _fileWatcher!, () => _disposed, () => AfterPendingSnapshotForTest, _warmup, logger);
        _chokepoint = new WriteChokepoint(_kernel, _fileBaseline, _observedLedger, _loadTracker, _editAttribution, _eolPrePass, _ledger, _unrecoverableBreaker, _folder, _coordinator, () => AfterWriteLockAcquiredForTest, () => AfterWriteLeaseDisposeForTest, () => PostWriteFoldOverride, logger);
        _fileWatcher = new DebouncedFileWatcher(WatcherPathFilters.CreateDefaultOptions(), AcceptWatcherEvent, _coordinator.OnDebounceElapsedAsync, logger);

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

    /// <summary>
    /// Returns a list of files that have been modified externally since the last sync.
    /// </summary>
    public List<string> GetExternalFileChanges()
    {
        return _driftList.Snapshot();
    }

    // Test-only seam: flags a path as externally drifted so tests can exercise the drift latch, which runs before the stale-read guard in ApplyProposedChangesAsync.
    internal void AddExternalChangeForTest(string path) => _driftList.Add(PathKeys.Of(path));

    // Test-only seam: queues a pending external change WITHOUT arming the debounce timer, so tests can drive FlushPendingFoldsAsync directly.
    internal void AddPendingChangeForTest(string path) => _pendingFolds.Enqueue(PathKeys.Of(path));

    // Test-only seam: whether a path is still queued in the pending-fold queue.
    internal bool IsPendingChangeForTest(string path) => _pendingFolds.Contains(PathKeys.Of(path));

    // Test-only seam: runs the watcher handler for a synthetic event, so tests do not depend on FileSystemWatcher timing.
    internal void RaiseFileSystemEventForTest(FileSystemEventArgs e) => _fileWatcher.RaiseEventForTest(e);

    // Test-only seam: runs the watcher error handler, so tests do not depend on FileSystemWatcher faults.
    internal void RaiseWatcherErrorForTest(Exception ex) => _fileWatcher.RaiseErrorForTest(ex);

    // Test-only fault injection: runs right after the chokepoint takes the cross-process write lock and before any write.
    internal Action? AfterWriteLockAcquiredForTest
    {
        get; set;
    }

    // Test-only fault injection: runs in OnDebounceElapsedAsync right after the pending-change snapshot is taken and before the snapshotted keys are removed.
    internal Action? AfterPendingSnapshotForTest
    {
        get; set;
    }

    // Test-only fault injection: runs in the WriteChokepoint.ApplyCoreAsync finally right after the write lease is disposed, inside the try whose finally releases the workspace write lock.
    internal Action? AfterWriteLeaseDisposeForTest
    {
        get; set;
    }

    /// <summary>
    /// Clears the drift list, indicating the AI has acknowledged and synced with disk.
    /// </summary>
    public void ClearExternalFileChanges()
    {
        _driftList.Clear();
    }

    /// <summary>
    /// Clears only the specified paths from the external-file-change list; other drift entries remain.
    /// Paths are matched by their canonical FilePathWrapper form (PathKeys.Of): case-insensitive, and
    /// "/" and "\" spellings are the same path.
    /// </summary>
    public void ClearExternalFileChanges(IReadOnlyCollection<string> paths)
    {
        _driftList.Remove(paths.Select(PathKeys.Of).ToList());
    }

    /// <summary>
    /// Records the current on-disk content of files the server itself wrote outside the write chokepoint
    /// (for example CreateProject's child process) as their hash baseline, then drops them from the drift list.
    /// With the baseline in place, any later watcher event for these paths hash-matches in AcceptWatcherEvent
    /// and is suppressed, so there is no timing race with watcher events that arrive after the writer exits.
    /// Only the listed paths are touched: unrelated drift stays flagged, and the pending-fold queue is left alone so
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
                _fileBaseline.RecordHash(key, WorkspaceFileContent.ComputeContentHash(WorkspaceFileContent.ReadAllTextShared(path)));
                if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    _fileBaseline.RecordBom(key, WorkspaceFileContent.HasUtf8BomAsync(path));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked/unreadable -> leave unbaselined; a watcher event for it will flag as before.
            }
        }

        _driftList.Remove(paths.Select(PathKeys.Of).ToList());
    }

    internal bool TryGetObservedHash(FilePathWrapper path, out string hash) => _observedLedger.TryGetObservedHash(path, out hash);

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

            return WorkspaceFileContent.DocumentTextMatchesDisk(inMemoryText.ToString(), WorkspaceFileContent.ReadAllTextShared(fullPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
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
            if (!WorkspaceFileContent.DocumentTextMatchesDisk(inMemoryText, onDiskText))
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
    public Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, TimeSpan timeout, WorkspaceReloadTriggerKind trigger, CancellationToken cancellationToken = default)
        => LoadSolutionAsync(solutionPath, baseRepoDir, timeout, trigger, null, cancellationToken);

    /// <param name="startAfter">
    /// When set, the load registers as pending at once (SolutionLoadStatus.Loading, so calls wait for it) but does its work only after this task completes. Pass a task whose continuations run asynchronously, or the load runs on the completing thread.
    /// </param>
    public Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, TimeSpan timeout, WorkspaceReloadTriggerKind trigger, Task? startAfter, CancellationToken cancellationToken)
        => _loader.LoadSolutionAsync(solutionPath, baseRepoDir, timeout, trigger, startAfter, cancellationToken);

    // The accept predicate the file watcher calls for each event that passed its extension and ignored-directory gates
    // (runs on the watcher thread). True queues the path for the next fold, flags drift and arms the debounce; false is an
    // own-write echo. The helper never arms the timer itself for a false.
    private bool AcceptWatcherEvent(WatchedFileEvent e)
    {
        // The old name of a rename is queued like a delete, also when the new name is not watched (Foo.cs -> Foo.txt): the
        // fold drops its document and baseline, or refolds it if a safe-save re-created the file before the debounce.
        if (e.Kind == WatchedFileEventKind.RenamedFrom)
        {
            QueueExternalChange(PathKeys.Of(e.FullPath));
            return true;
        }

        var changeType = e.Kind switch
        {
            WatchedFileEventKind.Renamed => WatcherChangeTypes.Renamed,
            WatchedFileEventKind.Deleted => WatcherChangeTypes.Deleted,
            WatchedFileEventKind.Created => WatcherChangeTypes.Created,
            _ => WatcherChangeTypes.Changed,
        };

        if (_fileBaseline.IsOwnWriteEcho(e.FullPath, changeType, IsTrackedDocumentUnchangedOnDisk, _logger))
        {
            return false;
        }

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug(
                "Flagging external drift for {PathKey} (ChangeType={ChangeType}) - hash gate found no recorded baseline or a mismatch, falling through to path-key/timestamp tracking.",
                e.FullPath, changeType);
        }

        QueueExternalChange(PathKeys.Of(e.FullPath));
        return true;
    }

    // Queues a watcher-seen change for the next fold and flags it as drift; the file watcher arms the debounce.
    private void QueueExternalChangeNoArm(FilePathWrapper path)
    {
        _pendingFolds.Enqueue(path);
        _driftList.Add(path);
    }

    // Queues a watcher-seen change for the next fold and flags it as drift; the file watcher arms the debounce.
    private void QueueExternalChange(FilePathWrapper path)
    {
        _pendingFolds.Enqueue(path);
        _driftList.Add(path);
    }

    /// <summary>Forwards to <see cref="DocumentFolder.SyncFileFromDiskIfStaleAsync"/>.</summary>
    public Task SyncFileFromDiskIfStaleAsync(FilePathWrapper path, CancellationToken ct)
        => _folder.SyncFileFromDiskIfStaleAsync(path, ct);

    /// <summary>Forwards to <see cref="DocumentFolder.FlushPendingFoldsAsync"/>.</summary>
    public Task FlushPendingFoldsAsync(CancellationToken ct)
        => _folder.FlushPendingFoldsAsync(ct);

    // Test-only seam: runs the debounce handler directly, so tests do not depend on the timer.
    internal Task RunDebounceElapsedForTestAsync() => _coordinator.OnDebounceElapsedAsync();

    // Test seam: the coordinator that owns the debounce handler and the background reloads.
    internal ReloadCoordinator ReloadCoordinatorForTest => _coordinator;

    public Solution? CurrentSolution => _kernel.Solution;

    public int ProjectCount => CurrentSolution?.ProjectIds.Count ?? 0;

    /// <summary>
    /// Monotonically increasing counter bumped on every successful in-memory workspace update.
    /// Tools surface this so a caller can tell whether the workspace changed between two calls
    /// (e.g. a cached line number from an earlier response may no longer be valid) without
    /// having to diff file contents itself.
    /// </summary>
    public int WorkspaceVersion => _kernel.Version;

    public string? SolutionPath
    {
        get => _kernel.SolutionPath;
        set => _kernel.SolutionPath = value;
    }

    /// <summary>
    /// Returns the directory that contains the loaded solution file, or <c>null</c> if no
    /// solution is loaded. Documentation tools use this to anchor their docs/ subdirectory.
    /// </summary>
    public string? GetSolutionRoot() => _kernel.SolutionRoot();

    /// <summary>
    /// Relative paths of files attached via the .sln's Solution Folders (i.e. lines inside a
    /// <c>ProjectSection(SolutionItems)</c> block), paired with the enclosing folder's name.
    /// MSBuildWorkspace never represents these as Roslyn Projects/Documents -> <c>Solution.Projects</c>
    /// only contains real buildable projects -> so tools built on top of it (SearchSolutionText,
    /// ListSolutionItems(kind: files)) can never see them. This reads the raw .sln text directly
    /// to surface them instead. Classic .sln format only; .slnx (XML) solutions and in-memory/test
    /// solutions (no real .sln backing) return an empty list.
    /// </summary>
    public List<SolutionFolderItem> GetSolutionFolderItems()
        => SolutionFolderItemReader.Read(CurrentSolution, SolutionPath);

    public IEnumerable<string> GetDiagnostics()
    {
        return _kernel.Workspace?.Diagnostics.Select(d => d.Message) ?? Enumerable.Empty<string>();
    }

    public List<string> GetWorkspaceLoadErrors() => _loader.GetWorkspaceLoadErrors();

    /// <summary>Forwards to <see cref="DocumentFolder.RemoveDocumentByPathAsync"/>: drops a document's in-memory tracking after its file was deleted from disk; no-op if untracked.</summary>
    public Task RemoveDocumentByPathAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
        => _folder.RemoveDocumentByPathAsync(filePath, cancellationToken);

    /// <summary>Forwards to <see cref="SolutionReader.GetCurrentSolutionAsync"/>.</summary>
    public Task<Solution> GetCurrentSolutionAsync(CancellationToken cancellationToken) => _reader.GetCurrentSolutionAsync(cancellationToken);

    /// <summary><see cref="IWorkspaceReader"/> implementation; forwards to <see cref="SolutionReader.GetSolutionAsync"/>.</summary>
    public Task<Solution> GetSolutionAsync(ReadSource source, CancellationToken cancellationToken) => _reader.GetSolutionAsync(source, cancellationToken);

    /// <summary><see cref="IWorkspaceReader"/> implementation; forwards to <see cref="SolutionReader.GetDocumentTextAsync"/>.</summary>
    public Task<string?> GetDocumentTextAsync(FilePathWrapper path, ReadSource source, CancellationToken cancellationToken) => _reader.GetDocumentTextAsync(path, source, cancellationToken);

    /// <summary><see cref="IWorkspaceReader"/> implementation; forwards to <see cref="SolutionReader.GetDocumentAsync"/>.</summary>
    public Task<DocumentLookupResult> GetDocumentAsync(FilePathWrapper path, ReadSource source, CancellationToken cancellationToken) => _reader.GetDocumentAsync(path, source, cancellationToken);

    /// <summary><see cref="IWorkspaceReader"/> implementation; forwards to <see cref="SolutionReader.GetDocumentsAsync"/>.</summary>
    public Task<IReadOnlyList<Document>> GetDocumentsAsync(DocumentScope scope, ReadSource source, CancellationToken cancellationToken) => _reader.GetDocumentsAsync(scope, source, cancellationToken);

    /// <summary>Replaces the edit attribution ledger so a test can make recording throw.</summary>
    public void SetTestEditAttributionLedger(EditAttributionLedger ledger)
    {
        _editAttribution.SetLedger(ledger);
    }

    /// <summary>
    /// Forces an in-memory solution for testing purposes, bypassing disk loading.
    /// </summary>
    public void SetTestSolution(Solution solution)
    {
        _kernel.PublishForTest(solution);
    }

    /// <summary>
    /// Test seam: the solution root for the cross-process write lock (see the kernel's WriteLockRoot). Tests point it at a temp
    /// directory, never the repo root. Production leaves it unset and uses GetSolutionRoot().
    /// </summary>
    internal void SetTestSolutionRoot(string root)
    {
        _kernel.TestSolutionRoot = root;
    }

    /// <summary>Wait budgets for the write lock; tests shorten ChokepointWait.</summary>
    internal CrossProcessWriteLockOptions WriteLockOptions
    {
        get => _kernel.WriteLockOptions;
        set => _kernel.WriteLockOptions = value;
    }

    public HealthComponents GetHealthComponents()
        => WorkspaceStatusBuilder.BuildHealthComponents();

    public WorkspaceStatus GetWorkspaceStatus()
    {
        // Compute staleness: count workspace documents whose on-disk file is newer than
        // the last successful load (not the kernel's loaded-at time, which in-memory folds bump). A file we folded after that load
        // is judged against its own fold time.
        var sampleStaleFiles = new List<string>();
        int staleCount = 0;
        if (CurrentSolution != null && _kernel.LastSuccessfulLoadUtc is { } loadedUtc)
        {
            foreach (var doc in CurrentSolution.Projects.SelectMany(p => p.Documents))
            {
                var path = doc.FilePath;
                if (path == null || !File.Exists(path))
                {
                    continue;
                }

                var baseline = _loadTracker.TryGetFoldedAt(PathKeys.Of(path), out var foldedAt) && foldedAt > loadedUtc ? foldedAt : loadedUtc;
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
            LastLoadedAt: _kernel.LastLoadedAt == DateTime.MinValue ? null : _kernel.LastLoadedAt,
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
    public Task<ApplyChangesResult> ApplyProposedChangesAsync(
        Dictionary<FilePathWrapper, string> changes,
        int retryCount = 3,
        bool validateChanges = false,
        bool rollbackOnPartialFailure = false,
        IProgress<EngineProgress>? progress = default,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<FilePathWrapper>? deletePaths = null,
        bool exactRestore = false, string? operationLabel = null, StaleReadPolicy staleReadPolicy = StaleReadPolicy.None, bool verbatim = false)
        => _chokepoint.ApplyAsync(new WriteRequest(changes, retryCount, validateChanges, rollbackOnPartialFailure, progress, deletePaths ?? [], exactRestore, operationLabel, staleReadPolicy, verbatim), cancellationToken);

    /// <inheritdoc/>
    public string ResolveEol(string filePath, string? preImageText)
        => _eolPrePass.ResolveEol(filePath, preImageText);

    /// <summary>Forwards to <see cref="DocumentFolder.ApplyInMemoryDocumentUpdatesAsync"/>.</summary>
    internal Task<bool> ApplyInMemoryDocumentUpdatesAsync(WorkspaceWriteScope scope, List<string> affectedFiles, CancellationToken cancellationToken)
        => _folder.ApplyInMemoryDocumentUpdatesAsync(scope, affectedFiles, cancellationToken);

    /// <summary>Test seam: enters a write scope and folds the files in memory, for tests that call the fold without holding the lock.</summary>
    internal async Task<bool> ApplyDocumentUpdatesForTestAsync(List<string> affectedFiles, CancellationToken cancellationToken)
    {
        var scope = await _kernel.EnterWriteAsync(cancellationToken);
        try
        {
            return await ApplyInMemoryDocumentUpdatesAsync(scope, affectedFiles, cancellationToken);
        }
        finally
        {
            await scope.DisposeAsync();
        }
    }

    // Test seam so tests can make the MSBuild open throw; default is the real open.
    internal Func<MSBuildWorkspace, string, CancellationToken, Task<Solution>> OpenSolutionOverride { get => _openAndSwap.OpenSolutionOverride; set => _openAndSwap.OpenSolutionOverride = value; }

    // Test seam: when set, replaces the post-write in-memory fold call so a test can make the fold throw; null in production.
    internal Func<WorkspaceWriteScope, List<string>, CancellationToken, Task<bool>>? PostWriteFoldOverride
    {
        get; set;
    }

    /// <summary>
    /// Attempts to re-write files that failed in previous attempts using cached content.
    /// </summary>
    public Task<ApplyChangesResult> RetryFailedChangesAsync(List<string>? specificFiles = null, int retryCount = 3, CancellationToken cancellationToken = default)
        => _chokepoint.RetryFailedChangesAsync(specificFiles, retryCount, cancellationToken);

    public void Dispose()
    {
        _disposed = true;
        _warmup?.OnManagerDisposed();

        // Dispose order: watcher first, then the workspace, then the kernel; the coordinator holds no disposable state.
        // Non-blocking: stops the debounce timer and the watchers, never waits on a running debounce callback
        // (see DebouncedFileWatcher.Dispose for why).
        _fileWatcher.Dispose();

        _kernel.Workspace?.Dispose();
        _kernel.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Forwards to <see cref="SolutionReader.ResolveFromWire"/>.</summary>
    public FilePathWrapper ResolveFromWire(string? filepath) => _reader.ResolveFromWire(filepath);

    // In PersistentWorkspaceManager
    private readonly Dictionary<string, SymbolHandle> _trackedSymbols = new();

    public void TrackSymbol(string agentHandle, SymbolHandle handle)
    {
        _trackedSymbols[agentHandle] = handle;
    }

    public Task<ISymbol?> ResolveSymbolAsync(SymbolHandle handle, CancellationToken cancellationToken) => _symbolResolver.ResolveSymbolAsync(handle, cancellationToken);
    public Task<ISymbol?> ResolveByDocCommentIdAsync(string symbolId, string projectName, CancellationToken cancellationToken = default) => _symbolResolver.ResolveByDocCommentIdAsync(symbolId, projectName, cancellationToken);

    private readonly OpenerTrackingLedger _ledger;

    private readonly UnrecoverableCircuitBreaker _unrecoverableBreaker;

    private readonly MutationCircuitBreaker _mutationBreaker;

    private readonly OrientationCircuitBreaker _orientationBreaker;

    private readonly ToolCallRateLimiter _rateLimiter = new();

    private readonly SymbolResolver _symbolResolver;
}
