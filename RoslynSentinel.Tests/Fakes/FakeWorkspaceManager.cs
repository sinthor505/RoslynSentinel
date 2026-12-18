using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Migration;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Fakes;

// In-memory IWorkspaceManager test double. Prefer FakeWorkspaceManager.ReadOnly() / ReadWrite(); or pass the WorkspaceAccess explicitly: ReadOnly refuses
// ApplyProposedChangesAsync (it throws and counts RejectedWriteAttempts) and suits a test that never applies edits;
// ReadWrite applies edits to the in-memory solution and suits a test that does.
// Apply, the scoped-operation ledger, pre-apply validation, and the manual, automatic and unrecoverable breakers (all forwarded to the real breaker classes) are implemented.
// GetCurrentSolutionAsync honours cancellation. External file changes are a settable list (ExternalFileChanges; no watcher, no disk scan).
// LoadSolutionAsync refuses a missing file with ToolNotFoundException and otherwise throws NotImplementedException.
// The bare ICircuitBreaker view, symbol resolution (except ResolveFromWireAsync, which uses SymbolResolver) and
// undo throw NotImplementedException - extend as a test actually needs a member. If a test needs a real on-disk
// solution (actual file I/O, MSBuild load, watcher behavior), use RoslynSentinel.Tests.TestSolutionFixture (backed by
// PersistentWorkspaceManager) instead of this class.
public sealed class FakeWorkspaceManager : IDisposable, IWorkspaceManager, ISolutionProvider, IManualCircuitBreaker, IAutomaticCircuitBreaker, IUnrecoverableBreaker, IWorkspaceHealthReporter, IWorkspaceMutator, IRateLimiter, ISymbolResolver, IScopedOperationLedger, IWorkspaceReader, IObservedContentLedger, IWorkspaceReloadFailureProvider

{
    private readonly ScopedOperationLedgerEngine _ledger = new();

    private readonly MutationCircuitBreaker _mutationBreaker = new(NullLogger.Instance);

    // Forwarded to the real class, like the other two breakers.
    private readonly UnrecoverableCircuitBreaker _unrecoverableBreaker = new(NullLogger.Instance);

    private readonly OrientationCircuitBreaker _orientationBreaker;

    private readonly ToolCallRateLimiter _rateLimiter = new();

    // Mirrors PersistentWorkspaceManager's observed-content ledger (per-agent key); not the scoped operation ledger.
    private readonly ConcurrentDictionary<(string AgentKey, FilePathWrapper Path), string> _observedHashes = new();

    public FakeWorkspaceManager(WorkspaceAccess access, int? orientationBreakerThreshold = null)
    {
        Access = access;
        _orientationBreaker = new(NullLogger.Instance, orientationBreakerThreshold ?? OrientationBreakerOptions.TripThreshold);
        Breakers = new WorkspaceBreakers(_mutationBreaker, _orientationBreaker, _unrecoverableBreaker);
    }

    public void RecordObserved(FilePathWrapper path, string text) => _observedHashes[(ToolCallContext.Current?.AgentId ?? "", path)] = ContentFingerprint.Compute(text);

    // Refreshes the writer's own entry. Update-only by default. Creates the entry only when
    // createIfMissing is true (the fake has no rollback, so a successful write creates it).
    private void RefreshObservedForWriter(FilePathWrapper path, string hash, bool createIfMissing = false)
    {
        var key = (ToolCallContext.Current?.AgentId ?? "", path);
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

    public bool TryGetObservedHash(FilePathWrapper path, out string hash)
    {
        if (_observedHashes.TryGetValue((ToolCallContext.Current?.AgentId ?? "", path), out var found))
        {
            hash = found;
            return true;
        }

        hash = "";
        return false;
    }

    /// <summary>For a test that never applies edits; a refused apply throws and is counted.</summary>
    public static FakeWorkspaceManager ReadOnly() => new(WorkspaceAccess.ReadOnly);

    /// <summary>For a test that applies edits to the in-memory solution.</summary>
    public static FakeWorkspaceManager ReadWrite() => new(WorkspaceAccess.ReadWrite);

    public WorkspaceAccess Access { get; }

    public int RejectedWriteAttempts { get; private set; }

    public Solution? CurrentSolution
    {
        get; private set;
    }

    public void SetTestSolution(Solution solution) => CurrentSolution = solution;

    /// <summary>Per-instance EOL mode override, mirroring PersistentWorkspaceManager; the effective mode is this, else EolPolicyOptions.Mode.</summary>
    public EolMode? EolModeOverride { get; set; }

    public string ResolveEol(string filePath, string? preImageText) =>
        EolResolver.Resolve(EolModeOverride ?? EolPolicyOptions.Mode, preImageText, EditorConfigEolReader.Read(filePath));

    // When set, ApplyProposedChangesAsync throws it, so a test can simulate e.g. SessionHaltedException from the chokepoint.
    public Exception? ApplyException
    {
        get; set;
    }

    /// <summary>
    /// Invoked on every solution read (GetCurrentSolutionAsync, which GetSolutionAsync and the document reads go through), on the
    /// calling thread and after the cancellation check, so a test can throw from one specific read (e.g. OperationCanceledException
    /// from inside a service's own try block) without pre-cancelling the token, which would fail the first read in the call chain
    /// instead. The callback inspects the stack (Environment.StackTrace) to pick its read, so it does not depend on the read count.
    /// Null (default) means no hook. Used by RenameSymbolMissingParameterListTests (snippet-route cancellation).
    /// </summary>
    public Action? OnSolutionRead
    {
        get; set;
    }

    public Task<Solution> GetCurrentSolutionAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OnSolutionRead?.Invoke();
        return Task.FromResult(CurrentSolution
            ?? throw new SolutionNotLoadedException(SolutionNotLoadedMessage.Build(LoadState)));
    }

    // Settable so a test can simulate a freshly started server (default) or one that has loaded before.
    public SolutionLoadState LoadState
    {
        get; set;
    } = new(SolutionLoadState.ProcessStartedUtc, null);

    public Task<Solution> GetSolutionAsync(ReadSource source, CancellationToken cancellationToken)
        => GetCurrentSolutionAsync(cancellationToken);

    // The three document members delegate to the same static core PersistentWorkspaceManager uses
    // (DocumentLookup), so fake-backed tests exercise the production lookup rules, not a stand-in.
    public async Task<string?> GetDocumentTextAsync(FilePathWrapper path, ReadSource source, CancellationToken cancellationToken)
    {
        var lookup = await GetDocumentAsync(path, source, cancellationToken);
        if (!lookup.TryGetDocument(out var document))
        {
            return null;
        }

        return (await document.GetTextAsync(cancellationToken)).ToString();
    }

    public async Task<DocumentLookupResult> GetDocumentAsync(FilePathWrapper path, ReadSource source, CancellationToken cancellationToken)
        => DocumentLookup.TryGetDocument(await GetSolutionAsync(source, cancellationToken), path);

    public async Task<IReadOnlyList<Document>> GetDocumentsAsync(DocumentScope scope, ReadSource source, CancellationToken cancellationToken)
        => DocumentLookup.GetDocuments(await GetSolutionAsync(source, cancellationToken), scope);

    // No-op: the fake has no disk-backed document state to fold.
    public Task SyncFileFromDiskIfStaleAsync(FilePathWrapper path, CancellationToken ct) => Task.CompletedTask;

    // No-op: the fake has no pending external changes to fold.
    public Task FlushPendingFoldsAsync(CancellationToken ct) => Task.CompletedTask;

    // --- Everything below: not needed by DiagnosticEngine, so left unimplemented on purpose ---

    public string? BaseRepoDirectory
    {
        get; set;
    }

    /// <summary>The three breaker roles, forwarded to this fake's own breaker instances.</summary>
    public WorkspaceBreakers Breakers
    {
        get;
    }

    /// <summary>Rate limiter role; the fake implements IRateLimiter itself.</summary>
    public IRateLimiter RateLimiter => this;

    /// <summary>Observed-content ledger role; the fake implements IObservedContentLedger itself.</summary>
    public IObservedContentLedger ObservedContent => this;

    public int ProjectCount => CurrentSolution?.ProjectIds.Count ?? 0;
    public string? SolutionPath
    {
        get; set;
    }
    // Bumped once per successful apply, like the real manager, so version assertions are not vacuous on the fake.
    private int _workspaceVersion;
    public int WorkspaceVersion => Volatile.Read(ref _workspaceVersion);

    /// <summary>Settable stand-in for the real manager's sticky reload failure; null (no failure) by default.</summary>
    public WorkspaceReloadFailure? ReloadFailure
    {
        get; set;
    }

    /// <summary>Makes <see cref="SolutionLoadStatus"/> (and so <see cref="WaitForLoadAsync"/>) report this value, e.g. a load that never finishes.</summary>
    public SolutionLoadStatus? LoadStatusOverride
    {
        get; set;
    }

    public SolutionLoadStatus SolutionLoadStatus => LoadStatusOverride
        ?? (CurrentSolution is null ? SolutionLoadStatus.NotLoaded : SolutionLoadStatus.Loaded);

    public Task<SolutionLoadStatus> WaitForLoadAsync(TimeSpan timeout, CancellationToken cancellationToken) => Task.FromResult(SolutionLoadStatus);

    /// <summary>
    /// Awaited at the start of every <see cref="ApplyProposedChangesAsync"/> call, so a test can hold one call in flight (block inside the hook on the first
    /// call, let later calls through) while another call runs to completion. Null means no hook.
    /// </summary>
    public Func<Task>? BeforeApply
    {
        get; set;
    }

    // Stands in for the items the real write chokepoint adds to a successful apply; null adds none.
    public List<OtherDataItem>? ApplyOtherData { get; set; }

    /// <summary>The rollbackOnPartialFailure argument of the last ApplyProposedChangesAsync call; null before any call.</summary>
    public bool? LastRollbackOnPartialFailure
    {
        get; private set;
    }

    public async Task<ApplyChangesResult> ApplyProposedChangesAsync(Dictionary<FilePathWrapper, string> changes, int retryCount = 3, bool validateChanges = false, bool rollbackOnPartialFailure = false, IProgress<EngineProgress>? progress = null, CancellationToken cancellationToken = default, IReadOnlyCollection<FilePathWrapper>? deletePaths = null, bool exactRestore = false, string? operationLabel = null, StaleReadPolicy staleReadPolicy = StaleReadPolicy.None, bool verbatim = false) // ignored: the fake does no EOL work
    {
        LastRollbackOnPartialFailure = rollbackOnPartialFailure;

        if (BeforeApply is not null)
        {
            await BeforeApply();
        }

        if (ApplyException is not null)
        {
            throw ApplyException;
        }

        if (Access == WorkspaceAccess.ReadOnly)
        {
            RejectedWriteAttempts++;
            try
            {
                var auditPath = Environment.GetEnvironmentVariable("ROSLYNSENTINEL_FAKE_WRITE_AUDIT");
                if (!string.IsNullOrEmpty(auditPath))
                {
                    File.AppendAllText(auditPath, NUnit.Framework.TestContext.CurrentContext.Test.FullName + Environment.NewLine);
                }
            }
            catch
            {
                // The audit must never change test behaviour.
            }

            throw new InvalidOperationException("This FakeWorkspaceManager was created with WorkspaceAccess.ReadOnly, so ApplyProposedChangesAsync was refused. Construct it with WorkspaceAccess.ReadWrite if this test applies edits.");
        }

        var solution = CurrentSolution ?? throw new SolutionNotLoadedException("Solution not loaded.");

        // Scoped operation ledger gate: mirrors PersistentWorkspaceManager's per-target check.
        // While a ledger is open, a target is refused unless it is one of the ledger's own
        // tracked files (IsBlocked deliberately allows those through).
        foreach (var target in changes.Keys.Concat(deletePaths ?? []))
        {
            if (_ledger.IsBlocked(target, out var ledgerBlockReason))
            {
                return new ApplyChangesResult(
                    IsError: true,
                    SucceededFiles: [],
                    FailedFiles: new Dictionary<FilePathWrapper, string> { [target] = ledgerBlockReason ?? "Blocked by an open scoped operation ledger entry." },
                    Summary: $"Refused - '{Path.GetFileName(target)}' has an open scoped operation ledger entry: {ledgerBlockReason}",
                    RefusalCode: FailureCode.ScopedLedgerBlocked);
            }
        }

        // Mirrors PersistentWorkspaceManager's pre-apply validation: a change that introduces a new compile error is
        // rejected and nothing is applied, so tests of that rejection path can run on an in-memory workspace.
        if (validateChanges)
        {
            var validationReport = await ValidationEngine.ValidateChangesAsync(solution, changes, deletePaths, cancellationToken);
            if (validationReport.IsError)
            {
                return new ApplyChangesResult(
                    IsError: true,
                    SucceededFiles: [],
                    FailedFiles: [],
                    Summary: $"Validation failed with {validationReport.Diagnostics.Count} new error(s); no files written.",
                    ValidationResult: validationReport);
            }
        }

        // Stale-read guard: a separate copy of the logic in PersistentWorkspaceManager; a green fake test says nothing about the production path.
        if (staleReadPolicy != StaleReadPolicy.None && !exactRestore)
        {
            var staleFiles = new Dictionary<FilePathWrapper, string>();
            foreach (var target in changes.Keys.Concat(deletePaths ?? []))
            {
                if (!TryGetObservedHash(target, out var observedHash))
                {
                    continue;
                }

                // no document in the fake (no disk): treated as stale
                var memoryDocumentId = solution.GetDocumentIdsWithFilePath(target).FirstOrDefault();
                var memoryMatches = false;
                if (memoryDocumentId is not null)
                {
                    var memoryText = (await solution.GetDocument(memoryDocumentId)!.GetTextAsync(cancellationToken)).ToString();
                    memoryMatches = ContentFingerprint.Compute(memoryText) == observedHash;
                }

                if (!memoryMatches)
                {
                    staleFiles[target] = "changed in the workspace since you last read it";
                }
            }

            if (staleFiles.Count > 0)
            {
                return new ApplyChangesResult(
                    IsError: true,
                    SucceededFiles: [],
                    FailedFiles: staleFiles,
                    Summary: $"StaleRead: {staleFiles.Count} target file(s) changed after you last read them; nothing was written. Next: re-read them with ReadFile, then repeat the edit against the fresh content.",
                    WorkspaceInSync: true,
                    RefusalCode: FailureCode.StaleRead);
            }
        }

        var preImages = new Dictionary<string, string?>();
        var succeeded = new List<string>();

        foreach (var (path, newText) in changes)
        {
            string key = path;
            var documentId = solution.GetDocumentIdsWithFilePath(key).FirstOrDefault();
            if (documentId is null)
            {
                preImages[key] = null;
                // Owning project = the one whose csproj directory is the longest prefix of the new file's path; falls back to the first project.
                var project = solution.Projects
                    .Where(p => !string.IsNullOrEmpty(p.FilePath)
                        && Path.GetDirectoryName(p.FilePath) is { } dir
                        && key.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(p => Path.GetDirectoryName(p.FilePath)!.Length)
                    .FirstOrDefault() ?? solution.Projects.First();
                solution = solution.AddDocument(DocumentId.CreateNewId(project.Id), Path.GetFileName(key), SourceText.From(newText), filePath: key);
            }
            else
            {
                preImages[key] = (await solution.GetDocument(documentId)!.GetTextAsync(cancellationToken)).ToString();
                solution = solution.WithDocumentText(documentId, SourceText.From(newText));
            }

            succeeded.Add(key);
            RefreshObservedForWriter(key, ContentFingerprint.Compute(newText), createIfMissing: true);
        }

        foreach (var path in deletePaths ?? [])
        {
            string key = path;
            var documentId = solution.GetDocumentIdsWithFilePath(key).FirstOrDefault();
            if (documentId is null)
            {
                continue;
            }

            preImages[key] = (await solution.GetDocument(documentId)!.GetTextAsync(cancellationToken)).ToString();
            solution = solution.RemoveDocument(documentId);
            succeeded.Add(key);
            RemoveObservedForAllAgents(key);
        }

        CurrentSolution = solution;
        Interlocked.Increment(ref _workspaceVersion);
        return new ApplyChangesResult(IsError: false, SucceededFiles: succeeded, FailedFiles: [], Summary: ApplyChangesResult.BuildSummary(succeeded.Count, deletePaths?.Count ?? 0, 0, 0, [], []), WorkspaceInSync: true, PreImages: preImages) with { OtherData = ApplyOtherData };
    }
    public BatchResultSummary? CheckBreaker() => _mutationBreaker.CheckBreaker();
    // Under limit unless a test sets EnforceRateLimits; then the real ToolCallRateLimiter decides.
    public bool EnforceRateLimits { get; set; }

    public string? CheckRateLimit(string toolName, int defaultLimit) => EnforceRateLimits ? _rateLimiter.CheckRateLimit(toolName, defaultLimit) : null;
    /// <summary>Paths a test adds here to simulate external drift; there is no watcher and no disk scan in the fake.</summary>
    public List<string> ExternalFileChanges { get; } = [];

    public void ClearExternalFileChanges() => ExternalFileChanges.Clear();

    public void ClearExternalFileChanges(IReadOnlyCollection<string> paths)
    {
        var toClear = new HashSet<string>(paths, PathComparison.Comparer);
        ExternalFileChanges.RemoveAll(entry => toClear.Contains(entry));
    }
    // No-op: the fake has no watcher or drift guard, so there is nothing to register own writes against.
    public void RegisterOwnWrites(IReadOnlyCollection<string> paths)
    {
    }
    public void ClearSessionHalt() => throw new NotImplementedException();
    public void Dispose()
    {
    }
    public string GetBreakerDirective() => _mutationBreaker.GetBreakerDirective();
    public string GetBreakerSeverity() => _mutationBreaker.GetBreakerSeverity();
    public BreakerStatusReport GetBreakerStatus() => _mutationBreaker.GetBreakerStatus();
    // The fake has no disk scan, so the content-checked list is the same as the settable ExternalFileChanges list.
    public Task<List<string>> GetContentExternalFileChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(GetExternalFileChanges());
    public IEnumerable<string> GetDiagnostics() => throw new NotImplementedException();
    public List<string> GetExternalFileChanges() => ExternalFileChanges.Distinct(PathComparison.Comparer).ToList();
    public HealthComponents GetHealthComponents() => WorkspaceStatusBuilder.BuildHealthComponents();
    public bool IsSessionHalted() => SessionHalted;

    /// <summary>Settable stand-in for the real manager's session halt; false by default.</summary>
    public bool SessionHalted { get; set; }
    public List<SolutionFolderItem> GetSolutionFolderItems() => SolutionFolderItemReader.Read(CurrentSolution, SolutionPath);

    // Mirrors PersistentWorkspaceManager.GetSolutionRoot(): CurrentSolution built via
    // TestSolutionBuilder has no FilePathWrapper (it's an AdhocWorkspace solution), so this falls
    // back to SolutionPath, which tests can set directly when a root is needed.
    public string? GetSolutionRoot()
    {
        var filePath = CurrentSolution?.FilePath ?? SolutionPath;
        return filePath is not null ? Path.GetDirectoryName(filePath) : null;
    }

    // A fake was never "loaded" from disk, so there are no accumulated load errors to report.
    public List<string> GetWorkspaceLoadErrors() => new();

    // A fake was never "loaded" from disk, so there's no staleness to report - always fresh.
    public WorkspaceStatus GetWorkspaceStatus() => new(
        State: CurrentSolution != null ? 2 : 0,
        SolutionLoaded: CurrentSolution != null,
        SolutionPath: SolutionPath,
        ProjectCount: ProjectCount,
        DocumentCount: CurrentSolution?.Projects.SelectMany(p => p.Documents).Count() ?? 0);

    public Task LoadSolutionAsync(string solutionPath, CancellationToken cancellationToken = default) => LoadSolutionAsync(solutionPath, null, Timeout.InfiniteTimeSpan, cancellationToken);
    public Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, CancellationToken cancellationToken = default) => LoadSolutionAsync(solutionPath, baseRepoDir, Timeout.InfiniteTimeSpan, cancellationToken);
    // Resolves the path the way the real manager does (ResolveSolutionPath throws on a bad path). A resolved file that does not exist is refused
    // with ToolNotFoundException. One that exists still throws NotImplementedException, because the fake has no disk load; a silent no-op would
    // let a test pass with nothing loaded.
    public Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var resolved = SolutionPathResolver.ResolveSolutionPath(solutionPath, baseRepoDir, BaseRepoDirectory);
        if (!File.Exists(resolved))
        {
            throw new NotFoundException($"Solution '{resolved}' failed to load: the file does not exist.", missingTargetKind: MissingTargetKinds.File, missingTargetName: resolved);
        }

        throw new NotImplementedException("FakeWorkspaceManager has no disk load; use SetTestSolution or InMemoryWorkspace.");
    }
    public void RecordBatchOutcome(int succeeded, int failed, int rolledBack, int skipped) => _mutationBreaker.RecordBatchOutcome(succeeded, failed, rolledBack, skipped);
    public Task RemoveDocumentByPathAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    bool ICircuitBreaker.IsTripped() => throw new NotImplementedException();
    string? ICircuitBreaker.StateMessage() => throw new NotImplementedException();
    void IManualCircuitBreaker.Reset() => _mutationBreaker.Reset();
    bool IManualCircuitBreaker.IsTripped() => _mutationBreaker.IsTripped();
    string? IManualCircuitBreaker.StateMessage() => _mutationBreaker.StateMessage();
    bool IAutomaticCircuitBreaker.RecordSearchOutcome(int matchCount) => _orientationBreaker.RecordSearchOutcome(matchCount);
    bool IAutomaticCircuitBreaker.IsTripped() => _orientationBreaker.IsTripped();
    string? IAutomaticCircuitBreaker.StateMessage() => _orientationBreaker.StateMessage();
    string? IAutomaticCircuitBreaker.StateMessage(Func<string, bool>? isCallable) => _orientationBreaker.StateMessage(isCallable);
    void IAutomaticCircuitBreaker.Reset() => _orientationBreaker.Reset();

    void IUnrecoverableBreaker.Trip(string toolName, string changeId, string diagnostic) => _unrecoverableBreaker.Trip(toolName, changeId, diagnostic);
    bool IUnrecoverableBreaker.IsTripped() => _unrecoverableBreaker.IsTripped();
    string? IUnrecoverableBreaker.StateMessage() => _unrecoverableBreaker.StateMessage();
    public Task<ISymbol?> ResolveByDocCommentIdAsync(string symbolId, string projectName, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<SymbolResolution> ResolveFromWireAsync(string projectName, string docCommentId, CancellationToken cancellationToken, Func<string, string?>? retryCall = null) =>
        // Same shared not-found path as PersistentWorkspaceManager (SymbolWireResolver), so a fake-backed tool test sees the production text.
        SymbolWireResolver.ResolveAsync(
            (handle, ct) => new SymbolResolver(this).ResolveSymbolAsync(handle, ct),
            ct => GetSolutionAsync(ReadSource.Committed, ct),
            projectName,
            docCommentId,
            cancellationToken,
            retryCall);
    public Task<ISymbol?> ResolveSymbolAsync(SymbolHandle handle, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<ApplyChangesResult> RetryFailedChangesAsync(List<string>? specificFiles = null, int retryCount = 3, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    // Mirrors PersistentWorkspaceManager.ResolveFromWire(): checks CurrentSolution directly (not
    // GetSolutionRoot()) to distinguish "no solution loaded" from "a solution is loaded but has no
    // on-disk root" (e.g. an in-memory SetTestSolution solution) -> the latter must fall through to
    // normal path resolution, not be misreported as "no solution loaded."
    public FilePathWrapper ResolveFromWire(string? filepath)
    {
        var solutionRoot = GetSolutionRoot();

        if (CurrentSolution is null)
        {
            return new FilePathWrapper(string.Empty, solutionRoot, failureReason: FilePathFailureReason.NoSolutionLoaded);
        }

        if (string.IsNullOrWhiteSpace(filepath))
        {
            return new FilePathWrapper(string.Empty, solutionRoot, failureReason: FilePathFailureReason.PathInvalid);
        }

        return FilePathWrapper.ResolveFromWire(filepath, solutionRoot);
    }

    public void TrackSymbol(string agentHandle, SymbolHandle handle) => throw new NotImplementedException();

    // IScopedOperationLedger: delegates to a real ScopedOperationLedgerEngine so fake-backed tests
    // can exercise the ledger-opening and blocking behavior of MoveMember and other refactoring tools.
    // The engine enforces the invariant that only one ledger is open at a time, and tracks which files
    // are blocked by unresolved ledger entries.
    bool IScopedOperationLedger.TryOpen(string operationName, IReadOnlyList<LedgerEntryBase> entries, out string? rejectionReason, string? openingChangeId)
        => _ledger.TryOpen(operationName, entries, out rejectionReason, openingChangeId);

    bool IScopedOperationLedger.IsBlocked(FilePathWrapper filePath, out string? blockReason)
        => _ledger.IsBlocked(filePath, out blockReason);

    void IScopedOperationLedger.RecordFix(IReadOnlyList<string> entryIds, string changeId)
        => _ledger.RecordFix(entryIds, changeId);

    void IScopedOperationLedger.RecordUndo(string changeId)
        => _ledger.RecordUndo(changeId);

    bool IScopedOperationLedger.TryRelease()
        => _ledger.TryRelease();

    IReadOnlyList<LedgerEntryBase> IScopedOperationLedger.GetOpenEntries()
        => _ledger.GetOpenEntries();

    public string? OpenOperationName => _ledger.OpenOperationName;

    public string? OpeningChangeId => _ledger.OpeningChangeId;

    public int ForceRelease() => _ledger.ForceRelease();
}
