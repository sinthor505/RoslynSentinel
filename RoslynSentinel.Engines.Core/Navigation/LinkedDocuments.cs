using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>
/// The one definition of "set or remove a path's text in every document". A file linked into several projects (or
/// multi-targeted) has one document per project; changing only one of them leaves the others stale.
/// </summary>
public static class LinkedDocuments
{
    /// <summary>
    /// Sets the text of every source document at <paramref name="filePath"/>. When the path has no document, the
    /// solution is returned unchanged with no project ids.
    /// </summary>
    public static LinkedDocumentUpdate WithText(Solution solution, string filePath, SourceText text)
    {
        var documentIds = FindDocumentIds(solution, filePath);
        var updated = solution;
        foreach (var documentId in documentIds)
        {
            updated = updated.WithDocumentText(documentId, text);
        }

        return new LinkedDocumentUpdate(updated, ProjectIdsOf(documentIds));
    }

    /// <summary>
    /// Removes every source document at <paramref name="filePath"/>. When the path has no document, the solution is
    /// returned unchanged with no project ids.
    /// </summary>
    public static LinkedDocumentUpdate Remove(Solution solution, string filePath)
    {
        var documentIds = FindDocumentIds(solution, filePath);
        var updated = documentIds.IsEmpty ? solution : solution.RemoveDocuments(documentIds);
        return new LinkedDocumentUpdate(updated, ProjectIdsOf(documentIds));
    }

    // GetDocumentIdsWithFilePath also returns additional and analyzer config documents, which take no source text.
    private static ImmutableArray<DocumentId> FindDocumentIds(Solution solution, string filePath) =>
        solution.GetDocumentIdsWithFilePath(filePath).Where(id => solution.GetDocument(id) != null).ToImmutableArray();

    private static IReadOnlyList<ProjectId> ProjectIdsOf(ImmutableArray<DocumentId> documentIds) =>
        documentIds.Select(id => id.ProjectId).Distinct().ToList();
}

/// <summary>The updated solution and the projects whose documents changed; no project ids means the path has no document.</summary>
public sealed record LinkedDocumentUpdate(Solution Solution, IReadOnlyList<ProjectId> ProjectIds);
