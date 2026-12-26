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

    /// <summary>
    /// The document that holds <paramref name="filePath"/>'s text, of any kind: a source document when there is one, else an
    /// AdditionalFiles or analyzer config (.editorconfig) item; null when no project has the path.
    /// </summary>
    public static TextDocument? FindTextDocument(Solution solution, string filePath)
    {
        TextDocument? nonSource = null;
        foreach (var id in solution.GetDocumentIdsWithFilePath(filePath))
        {
            if (solution.GetDocument(id) is { } document)
            {
                return document;
            }

            nonSource ??= (TextDocument?)solution.GetAdditionalDocument(id) ?? solution.GetAnalyzerConfigDocument(id);
        }

        return nonSource;
    }

    /// <summary>
    /// Sets the text of every AdditionalFiles and analyzer config item at <paramref name="filePath"/> (a null
    /// <paramref name="text"/> removes them). When there is none, the solution is returned unchanged with no project ids.
    /// </summary>
    public static LinkedDocumentUpdate WithNonSourceText(Solution solution, string filePath, SourceText? text)
    {
        var updated = solution;
        var changed = new List<DocumentId>();
        foreach (var id in solution.GetDocumentIdsWithFilePath(filePath))
        {
            if (solution.GetAdditionalDocument(id) != null)
            {
                updated = text is null ? updated.RemoveAdditionalDocument(id) : updated.WithAdditionalDocumentText(id, text);
                changed.Add(id);
            }
            else if (solution.GetAnalyzerConfigDocument(id) != null)
            {
                updated = text is null ? updated.RemoveAnalyzerConfigDocument(id) : updated.WithAnalyzerConfigDocumentText(id, text);
                changed.Add(id);
            }
        }

        return new LinkedDocumentUpdate(updated, ProjectIdsOf([.. changed]));
    }

    // GetDocumentIdsWithFilePath also returns additional and analyzer config documents, which take no source text.
    private static ImmutableArray<DocumentId> FindDocumentIds(Solution solution, string filePath) =>
        solution.GetDocumentIdsWithFilePath(filePath).Where(id => solution.GetDocument(id) != null).ToImmutableArray();

    private static IReadOnlyList<ProjectId> ProjectIdsOf(ImmutableArray<DocumentId> documentIds) =>
        documentIds.Select(id => id.ProjectId).Distinct().ToList();
}

/// <summary>The updated solution and the projects whose documents changed; no project ids means the path has no document.</summary>
public sealed record LinkedDocumentUpdate(Solution Solution, IReadOnlyList<ProjectId> ProjectIds);
