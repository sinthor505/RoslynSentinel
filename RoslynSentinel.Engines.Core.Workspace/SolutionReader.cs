using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

// DTO-EXEMPT: behavioural reader over the workspace kernel and load tracker, not a data carrier.
internal sealed class SolutionReader(WorkspaceKernel kernel, WorkspaceLoadTracker loadTracker)
{
    /// <summary>
    /// Timeout the LoadSolutionAsync overloads without an explicit timeout apply; defaults to
    /// SolutionLoadWait.DefaultTimeout (30 s). Test factories raise it because full/parallel runs
    /// contend on MSBuild loads. It also bounds the wait of GetCurrentSolutionAsync and
    /// ResolveFromWire for a load in progress.
    /// </summary>
    public TimeSpan DefaultLoadTimeout { get; set; } = SolutionLoadWait.DefaultTimeout;

    public async Task<Solution> GetCurrentSolutionAsync(CancellationToken cancellationToken)
    {
        // A call that arrives while a load is queued or running waits for it (bounded) instead of queueing
        // on the workspace write lock with no explanation.
        if (loadTracker.SolutionLoadStatus == SolutionLoadStatus.Loading)
        {
            if (await loadTracker.WaitForLoadAsync(DefaultLoadTimeout, cancellationToken) == SolutionLoadStatus.Loading)
            {
                // D18: when the load being waited on includes a post-write background reload, the text names it.
                throw new SolutionLoadTimeoutException(SolutionNotLoadedMessage.LoadWaitTimedOutFor(loadTracker, DefaultLoadTimeout))
                {
                    Facts = [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.WaitTimedOut)],
                };
            }
        }

        var solution = await kernel.ReadAfterWritersAsync(cancellationToken);
        return solution ?? throw new SolutionNotLoadedException(SolutionNotLoadedMessage.Build(loadTracker.LoadState)) { Facts = SolutionNotLoadedMessage.FactsFor(loadTracker.LoadState) };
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

    public FilePathWrapper ResolveFromWire(string? filepath)
    {
        string? solutionRoot = kernel.SolutionRoot();

        // Validated == false is ambiguous on its own: it means either "filepath itself was
        // empty/invalid" or "no solution is loaded" (so there was no root to resolve against).
        // Callers must be able to tell these apart instead of always reporting "path is invalid"
        // when the actual fix is to call LoadSolution. Check CurrentSolution directly rather than
        // GetSolutionRoot(): an in-memory test solution (SetTestSolution) has CurrentSolution set
        // but no on-disk path, so GetSolutionRoot() returns null even though a solution genuinely
        // is loaded -> that case must fall through to normal path resolution, not be misreported as
        // "no solution loaded."
        if (kernel.Solution is null && loadTracker.SolutionLoadStatus == SolutionLoadStatus.Loading)
        {
            // This is the only sanctioned synchronous wait on a load: every file-path tool resolves its path
            // here before it touches the solution, and ResolveFromWire is synchronous, so waiting here covers
            // them all with one bounded (DefaultLoadTimeout, 60 s unless a test factory raised it) block of a pool thread. There is no
            // SynchronizationContext on the server, so this cannot deadlock the load. After a timeout the
            // NoSolutionLoaded result below is returned as before (ReadFile of an absolute path still falls
            // back to the disk).
            loadTracker.WaitForLoadAsync(DefaultLoadTimeout, CancellationToken.None).GetAwaiter().GetResult();
            // The root was read before the wait, when no solution was loaded yet.
            solutionRoot = kernel.SolutionRoot();
        }

        if (kernel.Solution is null)
        {
            return new FilePathWrapper(string.Empty, failureReason: FilePathFailureReason.NoSolutionLoaded);
        }

        if (string.IsNullOrWhiteSpace(filepath))
        {
            return new FilePathWrapper(string.Empty, failureReason: FilePathFailureReason.PathInvalid);
        }

        return FilePathWrapper.ResolveFromWire(filepath, solutionRoot);
    }
}
