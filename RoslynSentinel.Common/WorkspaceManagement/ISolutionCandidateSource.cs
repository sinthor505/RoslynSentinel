namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>Solution files that could be loaded when none is.</summary>
/// <param name="SearchDirectory">The directory that was searched, or null when none was searched (a drive root or a missing directory).</param>
/// <param name="Paths">Full paths of the candidates, best first; empty when none was found.</param>
public sealed record SolutionCandidates(string? SearchDirectory, IReadOnlyList<string> Paths);

/// <summary>Finds the solution files to offer when no solution is loaded.</summary>
public interface ISolutionCandidateSource
{
    /// <summary>Searches the disk; call only when the candidates are about to be used.</summary>
    SolutionCandidates GetSolutionCandidates();
}
