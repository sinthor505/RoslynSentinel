using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Engines.Core.WorkspaceManagement;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Fakes;

// IWorkspaceManager test double: a real PersistentWorkspaceManager over InMemoryFileSystem, plus test controls.
// Prefer FakeWorkspaceManager.ReadOnly() / ReadWrite(); or pass the WorkspaceAccess explicitly: ReadOnly refuses
// ApplyProposedChangesAsync (it throws and counts RejectedWriteAttempts) and suits a test that never applies edits;
// ReadWrite runs the real write path, so a refused or failed write throws what production throws.
// External file changes, load status, stale count and candidates are test controls (no watcher, no disk scan).
// LoadSolutionAsync refuses a missing file and otherwise throws LoadException, or NotImplementedException when unset. If a test needs a real
// on-disk solution (file I/O, MSBuild load, watcher behavior), use RoslynSentinel.Tests.TestSolutionFixture instead.
public sealed class FakeWorkspaceManager : IDisposable, IWorkspaceManager, ISolutionProvider, IWorkspaceMutator, IRateLimiter, IWorkspaceReader, IObservedContentLedger, IWorkspaceDrift, IWorkspaceStatusReporter, IFileSystemSource
{
    IFileSystem IFileSystemSource.FileSystem => Files;

    private readonly PersistentWorkspaceManager _inner;

    private readonly SymbolResolver _symbols;

    private readonly ToolCallRateLimiter _rateLimiter = new();

    public FakeWorkspaceManager(WorkspaceAccess access, int? orientationBreakerThreshold = null)
    {
        Access = access;
        _inner = new PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance, fileSystem: Files);
        _symbols = new SymbolResolver(ct => GetSolutionAsync(ReadSource.Committed, ct));
        Breakers = orientationBreakerThreshold is { } threshold
            ? _inner.Breakers with
            {
                Orientation = new OrientationCircuitBreaker(NullLogger.Instance, threshold)
            }
            : _inner.Breakers;
    }

    /// <summary>The file system the inner manager reads and writes.</summary>
    public InMemoryFileSystem Files { get; } = new();

    /// <summary>The stored text of any file, C# document or not; null when the file does not exist.</summary>
    public string? ReadStoredText(string path) => Files.FileExists(path) ? Files.ReadAllTextShared(path) : null;

    public void RecordObserved(FilePathWrapper path, string text) => _inner.ObservedContent.RecordObserved(path, text);

    public bool TryGetObservedHash(FilePathWrapper path, out string hash) => _inner.TryGetObservedHash(path, out hash);

    /// <summary>For a test that never applies edits; a refused apply throws and is counted.</summary>
    public static FakeWorkspaceManager ReadOnly() => new(WorkspaceAccess.ReadOnly);

    /// <summary>For a test that applies edits to the in-memory solution.</summary>
    public static FakeWorkspaceManager ReadWrite() => new(WorkspaceAccess.ReadWrite);

    public WorkspaceAccess Access
    {
        get;
    }

    public int RejectedWriteAttempts
    {
        get; private set;
    }

    public Solution? CurrentSolution => _inner.CurrentSolution;

    public void SetTestSolution(Solution solution) => _inner.SetTestSolution(solution);

    /// <summary>Per-instance EOL mode override of the inner manager.</summary>
    public EolMode? EolModeOverride
    {
        get => _inner.EolModeOverride; set => _inner.EolModeOverride = value;
    }

    public string ResolveEol(string filePath, string? preImageText) => _inner.ResolveEol(filePath, preImageText);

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

    // The read members stay here (not on the inner manager) so OnSolutionRead sees every read.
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

    public Task SyncFileFromDiskIfStaleAsync(FilePathWrapper path, CancellationToken ct) => _inner.SyncFileFromDiskIfStaleAsync(path, ct);

    public Task FlushPendingFoldsAsync(CancellationToken ct) => _inner.FlushPendingFoldsAsync(ct);

    public string? BaseRepoDirectory
    {
        get => _inner.BaseRepoDirectory; set => _inner.BaseRepoDirectory = value;
    }

    /// <summary>The inner manager's breaker roles; the orientation breaker is replaced when a threshold is given.</summary>
    public WorkspaceBreakers Breakers
    {
        get;
    }

    /// <summary>Rate limiter role; the fake implements IRateLimiter itself.</summary>
    public IRateLimiter RateLimiter => this;

    /// <summary>Observed-content ledger role; forwards to the inner manager's ledger.</summary>
    public IObservedContentLedger ObservedContent => this;

    /// <summary>Scoped operation ledger role of the inner manager.</summary>
    public IScopedOperationLedger OperationLedger => _inner.OperationLedger;

    /// <summary>Symbol resolver role; the real SymbolResolver over this fake's reads.</summary>
    public ISymbolResolver Symbols => _symbols;

    /// <summary>Load-tracking role of the inner manager.</summary>
    public IWorkspaceLoadTracking LoadTracking => _inner.LoadTracking;

    /// <summary>Drift role; the fake implements IWorkspaceDrift itself.</summary>
    public IWorkspaceDrift Drift => this;

    /// <summary>Status role; the fake implements IWorkspaceStatusReporter itself.</summary>
    public IWorkspaceStatusReporter Status => this;

    /// <summary>Candidate-solution role; finds nothing. Never null: DI registers the accessor value eagerly.</summary>
    public ISolutionCandidateSource Candidates { get; } = new EmptyCandidateSource();

    private sealed class EmptyCandidateSource : ISolutionCandidateSource
    {
        public SolutionCandidates GetSolutionCandidates() => new(null, []);
    }

    /// <summary>Edit attribution role of the inner manager.</summary>
    public IEditAttributionState EditAttribution => _inner.EditAttribution;

    public int ProjectCount => _inner.ProjectCount;

    public string? SolutionPath
    {
        get => _inner.SolutionPath; set => _inner.SolutionPath = value;
    }

    public int WorkspaceVersion => _inner.WorkspaceVersion;

    /// <summary>Settable stand-in for the real manager's sticky reload failure; null (no failure) by default.</summary>
    public WorkspaceReloadFailure? ReloadFailure
    {
        get => _inner.LoadTrackerForTest.ReloadFailure;
        set => _inner.LoadTrackerForTest.SetReloadFailureForTest(value);
    }

    /// <summary>Makes <see cref="SolutionLoadStatus"/> (and so <see cref="WaitForLoadAsync"/>) report this value, e.g. a load that never finishes.</summary>
    public SolutionLoadStatus? LoadStatusOverride
    {
        get; set;
    }

    public SolutionLoadStatus SolutionLoadStatus => LoadStatusOverride ?? _inner.SolutionLoadStatus;

    public Task<SolutionLoadStatus> WaitForLoadAsync(TimeSpan timeout, CancellationToken cancellationToken) => Task.FromResult(SolutionLoadStatus);

    /// <summary>
    /// Awaited at the start of every <see cref="ApplyProposedChangesAsync"/> call, so a test can hold one call in flight (block inside the hook on the first
    /// call, let later calls through) while another call runs to completion. Null means no hook.
    /// </summary>
    public Func<Task>? BeforeApply
    {
        get; set;
    }

    // Extra items appended to a successful apply's result; null adds none.
    public List<OtherDataItem>? ApplyOtherData
    {
        get; set;
    }

    /// <summary>The rollbackOnPartialFailure argument of the last ApplyProposedChangesAsync call; null before any call.</summary>
    public bool? LastRollbackOnPartialFailure
    {
        get; private set;
    }

    public async Task<ApplyChangesResult> ApplyProposedChangesAsync(Dictionary<FilePathWrapper, string> changes, int retryCount = 3, bool validateChanges = false, bool rollbackOnPartialFailure = false, CancellationToken cancellationToken = default, IReadOnlyCollection<FilePathWrapper>? deletePaths = null, bool exactRestore = false, string? operationLabel = null, StaleReadPolicy staleReadPolicy = StaleReadPolicy.None, bool verbatim = false, bool reportCompileErrors = false)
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

        var result = await _inner.ApplyProposedChangesAsync(changes, retryCount, validateChanges, rollbackOnPartialFailure, cancellationToken, deletePaths, exactRestore, operationLabel, staleReadPolicy, verbatim, reportCompileErrors);
        return ApplyOtherData is null ? result : result with { OtherData = [.. result.OtherData ?? [], .. ApplyOtherData] };
    }

    // Under limit unless a test sets EnforceRateLimits; then the real ToolCallRateLimiter decides.
    public bool EnforceRateLimits
    {
        get; set;
    }

    public string? CheckRateLimit(string operationName, int defaultLimit) => EnforceRateLimits ? _rateLimiter.CheckRateLimit(operationName, defaultLimit) : null;

    /// <summary>Paths a test adds here to simulate external drift; the fake runs no watcher and no disk scan.</summary>
    public List<string> ExternalFileChanges { get; } = [];

    public void ClearExternalFileChanges() => ExternalFileChanges.Clear();

    public void ClearExternalFileChanges(IReadOnlyCollection<string> paths)
    {
        var toClear = new HashSet<string>(paths, PathComparison.Comparer);
        ExternalFileChanges.RemoveAll(entry => toClear.Contains(entry));
    }

    public void RegisterOwnWrites(IReadOnlyCollection<string> paths) => _inner.Drift.RegisterOwnWrites(paths);

    public void Dispose() => _inner.Dispose();

    // The fake has no disk scan, so the content-checked list is the same as the settable ExternalFileChanges list.
    public Task<List<string>> GetContentExternalFileChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(GetExternalFileChanges());

    public List<string> GetExternalFileChanges() => ExternalFileChanges.Distinct(PathComparison.Comparer).ToList();

    public HealthComponents GetHealthComponents() => _inner.Status.GetHealthComponents();

    public List<SolutionFolderItem> GetSolutionFolderItems() => _inner.GetSolutionFolderItems();

    public string? GetSolutionRoot() => _inner.GetSolutionRoot();

    // A fake was never "loaded" from disk, so there are no accumulated load errors to report.
    public List<string> GetWorkspaceLoadErrors() => new();

    // A fake was never "loaded" from disk, so staleness is the settable count.
    public WorkspaceStatus GetWorkspaceStatus() => new(
        State: CurrentSolution != null ? 2 : 0,
        SolutionLoaded: CurrentSolution != null,
        SolutionPath: SolutionPath,
        ProjectCount: ProjectCount,
        DocumentCount: CurrentSolution?.Projects.SelectMany(p => p.Documents).Count() ?? 0,
        StaleDocumentCount: StaleDocumentCount,
        RequiresReload: StaleDocumentCount > 0);

    /// <summary>Stale document count reported by GetWorkspaceStatus; above zero means a reload is required.</summary>
    public int StaleDocumentCount
    {
        get; set;
    }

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

        if (LoadException is not null)
        {
            throw LoadException;
        }

        throw new NotImplementedException("FakeWorkspaceManager has no disk load; use SetTestSolution or InMemoryWorkspace.");
    }

    /// <summary>Thrown by <c>LoadSolutionAsync</c> for a solution file that exists, to stand in for a load that failed; null means no failure is staged.</summary>
    public Exception? LoadException
    {
        get; set;
    }

    public Task RemoveDocumentByPathAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default) => _inner.RemoveDocumentByPathAsync(filePath, cancellationToken);

    public Task<ISymbol?> ResolveByDocCommentIdAsync(string symbolId, string projectName, CancellationToken cancellationToken = default) => _symbols.ResolveByDocCommentIdAsync(symbolId, projectName, cancellationToken);

    public Task<ISymbol?> ResolveSymbolAsync(SymbolHandle handle, CancellationToken cancellationToken) => _symbols.ResolveSymbolAsync(handle, cancellationToken);

    public Task<ApplyChangesResult> RetryFailedChangesAsync(List<string>? specificFiles = null, int retryCount = 3, CancellationToken cancellationToken = default, string? operationLabel = null) => _inner.RetryFailedChangesAsync(specificFiles, retryCount, cancellationToken, operationLabel);

    public FilePathWrapper ResolveFromWire(string? filepath) => _inner.ResolveFromWire(filepath);

    public void TrackSymbol(string agentHandle, SymbolHandle handle) => _inner.TrackSymbol(agentHandle, handle);
}
