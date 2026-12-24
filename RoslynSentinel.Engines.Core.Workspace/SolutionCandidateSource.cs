using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>Candidate-solution role of the workspace manager: finds solutions a caller could load.</summary>
internal sealed class SolutionCandidateSource(SolutionLoader loader, Func<string?> baseRepoDirectory) : ISolutionCandidateSource
{
    private readonly SolutionLoader _loader = loader;
    private readonly Func<string?> _baseRepoDirectory = baseRepoDirectory;

    /// <inheritdoc/>
    public SolutionCandidates GetSolutionCandidates()
        => SolutionCandidateFinder.Find(_loader.LastRequestedSolutionPath, _baseRepoDirectory(), Directory.GetCurrentDirectory());
}
