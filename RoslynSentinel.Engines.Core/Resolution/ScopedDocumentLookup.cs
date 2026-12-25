using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.Lookup;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>
/// How a project name given to a tool is compared with the loaded project names. Exact requires the whole name, ignoring
/// case; Contains requires a part of the name, ignoring case.
/// </summary>
public enum ProjectNameMatch
{
    Exact,
    Contains,
}

/// <summary>
/// Resolves the documents a scoped tool call names: a file, a project, both, or neither (the whole solution).
/// </summary>
public static class ScopedDocumentLookup
{
    /// <summary>
    /// Returns the documents in scope. A file is resolved with DocumentLookup.RequireDocument and expanded to every document
    /// of that file in the solution, so a file linked into several projects gives one Document per project. A project name is
    /// matched with match (Exact through ProjectLookup.RequireProjects, Contains by a part of the name) and throws a
    /// NotFoundException when no project matches. When both a file and a project are given, the file's documents are kept only
    /// in the matched projects; an empty intersection returns an empty list. Neither given returns every document of the solution.
    /// </summary>
    public static IReadOnlyList<Document> RequireDocuments(Solution solution, FilePathWrapper filePath, string? projectName, ProjectNameMatch match, string paramName = "projectName")
    {
        var projects = string.IsNullOrWhiteSpace(projectName) ? null : RequireMatchedProjects(solution, projectName, match, paramName);

        if (!string.IsNullOrWhiteSpace(filePath.Absolute))
        {
            var fileDocuments = FileDocuments(solution, filePath);
            if (projects is null)
            {
                return fileDocuments;
            }

            var projectIds = projects.Select(p => p.Id).ToHashSet();
            return fileDocuments.Where(d => projectIds.Contains(d.Id.ProjectId)).ToList();
        }

        IReadOnlyList<Project> scope = projects ?? solution.Projects.ToList();
        return scope.SelectMany(p => p.Documents).ToList();
    }

    private static IReadOnlyList<Document> FileDocuments(Solution solution, FilePathWrapper filePath)
    {
        var document = DocumentLookup.RequireDocument(solution, filePath);
        if (document.FilePath is null)
        {
            return [document];
        }

        return solution.GetDocumentIdsWithFilePath(document.FilePath)
            .Select(id => solution.GetDocument(id))
            .OfType<Document>()
            .ToList();
    }

    private static IReadOnlyList<Project> RequireMatchedProjects(Solution solution, string projectName, ProjectNameMatch match, string paramName)
    {
        if (match == ProjectNameMatch.Exact)
        {
            return ProjectLookup.RequireProjects(solution, projectName, paramName);
        }

        var matches = solution.Projects
            .Where(p => p.Name.Contains(projectName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 0)
        {
            throw ProjectLookup.NotFound(projectName, solution, paramName);
        }

        return matches;
    }
}
