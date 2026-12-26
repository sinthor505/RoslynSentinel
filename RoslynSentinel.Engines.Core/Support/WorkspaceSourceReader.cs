using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>Reads a file's source for analyses that also accept files outside the loaded solution.</summary>
public static class WorkspaceSourceReader
{
    /// <summary>
    /// Reads the source text for a file: the loaded workspace document first (in sync with the
    /// workspace and works for in-memory documents), then disk for files not loaded in the solution.
    /// Throws NotFoundException when the file is neither loaded in the solution nor on disk; other IO errors propagate.
    /// </summary>
    public static async Task<string> ReadAsync(
        IWorkspaceManager workspaceManager, FilePathWrapper filePath, CancellationToken cancellationToken)
    {
        Solution? currentSolution;
        currentSolution = await workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken);

        var wsDoc = currentSolution?.GetDocumentIdsWithFilePath(filePath)
            .Select(currentSolution.GetDocument)
            .FirstInOrderOrDefault();

        if (wsDoc != null)
        {
            var wsText = await wsDoc.GetTextAsync(cancellationToken);
            return wsText.ToString();
        }

        if (!File.Exists(filePath))
        {
            // Not a document and not on disk: the shared text (a directory fact, same-name and similar files as candidates, or the no-similar-name fact).
            // With no solution loaded nothing is searched, so the text states 0 projects.
            var candidates = currentSolution is null ? [] : DocumentLookup.FindFileCandidates(currentSolution, filePath.Absolute);
            var declaring = currentSolution is null ? null : DocumentLookup.FindDeclaringTypeFiles(currentSolution, filePath.Absolute);
            var text = FileNotFoundMessage.Compose(filePath.Absolute, candidates, currentSolution?.Projects.Count() ?? 0, DeclaringTypeFile.From(declaring));
            throw new NotFoundException(text.Message, MissingTargetKinds.File) { Facts = text.Facts };
        }

        return await File.ReadAllTextAsync(filePath, cancellationToken);
    }
}
