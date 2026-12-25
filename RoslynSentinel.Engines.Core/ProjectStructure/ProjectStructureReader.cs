using RoslynSentinel.Common.WorkspaceManagement;
using System.Xml.Linq;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Core.ProjectStructure;

/// <summary>Read-only views of the loaded solution's project structure (dependencies, target frameworks).</summary>
public class ProjectStructureReader
{
    private readonly IWorkspaceManager _workspaceManager;

    public ProjectStructureReader(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Returns all project and NuGet dependencies for a specific project.
    /// </summary>
    public async Task<ProjectDependencyReport> GetProjectDependenciesAsync(string projectName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true) ?? throw ProjectLookup.NotFound(projectName, solution);
        var projectRefs = project.ProjectReferences
            .Select(r => solution.Projects.FirstInOrder(p => p.Id == r.ProjectId).Name)
            .ToList();

        var packageRefs = new List<string>();
        if (project.FilePath != null && File.Exists(project.FilePath))
        {
            var content = await File.ReadAllTextAsync(project.FilePath, cancellationToken: cancellationToken);
            var matches = System.Text.RegularExpressions.Regex.Matches(content, "<PackageReference\\s+Include=\"([^\"]+)\"");
            foreach (System.Text.RegularExpressions.Match match in matches)
            {
                packageRefs.Add(match.Groups[1].Value);
            }
        }

        return new ProjectDependencyReport(projectRefs, packageRefs);
    }

    /// <summary>
    /// Returns a structured summary of all project names and their TargetFramework values.
    /// Useful for a quick overview before diving into specific inconsistencies.
    /// </summary>
    public async Task<List<ProjectFrameworkSummary>> GetProjectFrameworkSummaryAsync(CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<ProjectFrameworkSummary>();

        foreach (var project in solution.Projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? framework = null;

            if (!string.IsNullOrEmpty(project.FilePath) && File.Exists(project.FilePath))
            {
                try
                {
                    var xml = await File.ReadAllTextAsync(project.FilePath, cancellationToken);
                    var doc = XDocument.Parse(xml);
                    framework = doc.Descendants("TargetFramework").FirstInOrderOrDefault()?.Value?.Trim()
                             ?? doc.Descendants("TargetFrameworks").FirstInOrderOrDefault()?.Value?.Trim();
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { /* malformed - leave null */ }
            }

            results.Add(new ProjectFrameworkSummary(project.Name, framework ?? "unknown", project.FilePath));
        }

        return results.OrderBy(r => r.ProjectName).ToList();
    }
}
