using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>Read-only access to the currently loaded solution and its on-disk location.</summary>
public interface ISolutionProvider
{
    /// <summary>Root directory used to resolve relative solution/project paths.</summary>
    string? BaseRepoDirectory
    {
        get;
        set;
    }
    /// <summary>The most recently loaded Roslyn solution, or null if none is loaded.</summary>
    [Obsolete("Ambiguous once staged writes exist -- use IWorkspaceReader.GetSolutionAsync(ReadSource.Committed/.IncludeStaged) instead. See docs/current/design/design_read_chokepoint.md.", error: false)]
    Solution? CurrentSolution
    {
        get;
    }
    /// <summary>Number of projects in the current solution.</summary>
    int ProjectCount
    {
        get;
    }
    /// <summary>Path to the loaded .sln or .csproj, or null if none is loaded.</summary>
    string? SolutionPath
    {
        get;
        set;
    }
    /// <summary>Monotonically increasing version bumped on every workspace mutation.</summary>
    int WorkspaceVersion
    {
        get;
    }
    /// <summary>Whether this server process has loaded a solution yet; lets "no solution" messages say the server was freshly (re)started.</summary>
    SolutionLoadState LoadState
    {
        get;
    }
    /// <summary>Lock-free status of the solution load: <see cref="SolutionLoadStatus.Loading"/> while any load is queued or running, otherwise the outcome of the last load.</summary>
    SolutionLoadStatus SolutionLoadStatus
    {
        get;
    }

    /// <summary>Returns the current in-memory solution. Roslyn's <see cref="Solution"/> is immutable, so callers can apply speculative edits (e.g. <c>WithDocumentText</c>) without affecting this instance or other callers.</summary>
    [Obsolete("Ambiguous once staged writes exist -- use IWorkspaceReader.GetSolutionAsync(ReadSource.Committed/.IncludeStaged) instead. See docs/current/design/design_read_chokepoint.md.", error: false)]
    Task<Solution> GetCurrentSolutionAsync(CancellationToken cancellationToken);
    /// <summary>Waits up to <paramref name="timeout"/> for any queued or running solution load to finish and returns the status afterwards. <see cref="SolutionLoadStatus.Loading"/> means the wait timed out; a timeout never cancels the load. A cancelled <paramref name="cancellationToken"/> propagates.</summary>
    Task<SolutionLoadStatus> WaitForLoadAsync(TimeSpan timeout, CancellationToken cancellationToken);
    /// <summary>Lists solution-folder items (non-project files shown in Solution Explorer).</summary>
    List<SolutionFolderItem> GetSolutionFolderItems();
    /// <summary>Directory containing the loaded solution/project, or null if none is loaded.</summary>
    string? GetSolutionRoot();
    /// <summary>Resolves a wire-format relative path against the solution root into a validated FilePathWrapper.</summary>
    FilePathWrapper ResolveFromWire(string? filepath);
}
