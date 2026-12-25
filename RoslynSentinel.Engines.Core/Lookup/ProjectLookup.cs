using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Engines.Core.Lookup;

public static class ProjectLookup
{
    /// <summary>
    /// Finds the project with the given name in the loaded solution. Returns null when the name is null or empty or no project has that name; the caller keeps its own not-found handling. Throws AmbiguousTargetException when several projects share the name but have different file paths. Several projects that share one file path (a multi-target load) count as one project and the first is returned.
    /// </summary>
    public static Microsoft.CodeAnalysis.Project? FindProject(Microsoft.CodeAnalysis.Solution solution, string? name, bool ignoreCase = false)
    {
        if (string.IsNullOrEmpty(name)) { return null; }
        var comparison = ignoreCase ? System.StringComparison.OrdinalIgnoreCase : System.StringComparison.Ordinal;
        var matches = solution.Projects.Where(p => string.Equals(p.Name, name, comparison)).ToList();
        if (matches is not [var first, ..]) { return null; }
        if (matches.Select(p => (p.FilePath ?? "<null>").ToUpperInvariant()).Distinct().Count() > 1)
        {
            var candidates = string.Join("; ", matches.Select(p => $"{p.Name} ({p.FilePath ?? "<null>"})"));
            throw new AmbiguousTargetException(
                $"Project name '{name}' matches {matches.Count} projects in the loaded solution: {candidates}. Next: rename one of the projects or scope by file instead.");
        }
        return first;
    }

    /// <summary>
    /// Finds the project by name or throws a NotFoundException whose message carries ranked candidates and the loaded project names (ProjectNotFoundDetail); the shared not-found handling for tools that resolve a project by name.
    /// </summary>
    public static Microsoft.CodeAnalysis.Project RequireProject(Microsoft.CodeAnalysis.Solution solution, string projectName, bool ignoreCase = true, string paramName = "projectName")
    {
        return FindProject(solution, projectName, ignoreCase) ?? throw NotFound(projectName, solution, paramName);
    }

    /// <summary>
    /// The not-found error for a project name that did not resolve: the facts and ranked retry options of
    /// <see cref="ProjectNotFoundDetail"/> over the loaded projects, with kind "project" and the wanted name.
    /// <paramref name="paramName"/> is the tool parameter a retry sets.
    /// </summary>
    public static NotFoundException NotFound(string projectName, Microsoft.CodeAnalysis.Solution solution, string paramName = "projectName")
    {
        return new NotFoundException(ProjectNotFoundDetail.Build(projectName, solution.Projects.Select(p => p.Name).ToList(), paramName), MissingTargetKinds.Project, projectName);
    }

    /// <summary>
    /// Every project named projectName (case-insensitive; a multi-target load has one entry per target framework), or every project when projectName is null or whitespace. A name that no project carries throws a NotFoundException built from ProjectNotFoundDetail (ranked candidates and the loaded project names).
    /// </summary>
    public static IReadOnlyList<Microsoft.CodeAnalysis.Project> RequireProjects(Microsoft.CodeAnalysis.Solution solution, string? projectName, string paramName = "projectName")
    {
        if (string.IsNullOrWhiteSpace(projectName))
        {
            return solution.Projects.ToList();
        }

        var matches = solution.Projects.Where(p => p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            throw new NotFoundException(ProjectNotFoundDetail.Build(projectName, solution.Projects.Select(p => p.Name).ToList(), paramName), MissingTargetKinds.Project, projectName);
        }

        return matches;
    }
}
