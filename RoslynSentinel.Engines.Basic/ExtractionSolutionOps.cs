using Microsoft.CodeAnalysis;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

internal static class ExtractionSolutionOps
{
    internal static readonly IReadOnlySet<string> ToolsOnlyAttributeNames = new HashSet<string> { "McpServerToolType", "McpServerTool", "Description" };

    internal static string NewSentinelName(string typeName, IReadOnlySet<string> takenNames)
    {
        const string alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
        while (true)
        {
            var chars = new char[8];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)];
            }

            var candidate = typeName + "_" + new string(chars);
            if (!takenNames.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    internal static Task<Solution> RenameTypeAsync(Solution solution, INamedTypeSymbol type, string newName, CancellationToken cancellationToken)
    {
        // Comments and strings are left alone: Roslyn's renamer would otherwise rewrite unrelated
        // string/comment substrings that merely contain the old type name.
        var renameOptions = new Microsoft.CodeAnalysis.Rename.SymbolRenameOptions
        {
            RenameInComments = false,
            RenameInStrings = false,
        };
        return Microsoft.CodeAnalysis.Rename.Renamer.RenameSymbolAsync(solution, type, renameOptions, newName, cancellationToken);
    }

    internal static async Task<DocumentChangeSet> DiffAsync(Solution original, Solution changed, string? solutionRoot, CancellationToken cancellationToken)
    {
        var result = new DocumentChangeSet();
        foreach (var projectChange in changed.GetChanges(original).GetProjectChanges())
        {
            var removedIds = projectChange.GetRemovedDocuments().ToList();
            if (removedIds.Count > 0)
            {
                var removedName = original.GetDocument(removedIds[0])?.Name ?? removedIds[0].ToString();
                throw new InvalidOperationException($"Document '{removedName}' was removed; DiffAsync does not support removed documents.");
            }

            foreach (var id in projectChange.GetChangedDocuments())
            {
                var oldText = (await original.GetDocument(id)!.GetTextAsync(cancellationToken)).ToString();
                var doc = changed.GetDocument(id)!;
                var newText = (await doc.GetTextAsync(cancellationToken)).ToString();
                // Roslyn flags a document as changed after a text-identical round trip; skip those.
                if (string.Equals(oldText, newText, StringComparison.Ordinal))
                {
                    continue;
                }

                var key = new FilePathWrapper(doc.FilePath ?? doc.Name, solutionRoot);
                result[key] = newText;
            }

            foreach (var id in projectChange.GetAddedDocuments())
            {
                var doc = changed.GetDocument(id)!;
                var key = new FilePathWrapper(doc.FilePath ?? doc.Name, solutionRoot);
                result[key] = (await doc.GetTextAsync(cancellationToken)).ToString();
            }
        }

        return result;
    }

    internal static Task<Solution> AddImplDocumentAsync(Solution solution, DocumentId sourceDocument, string sentinelName, string targetClassName, IReadOnlyList<string> rootMethodNames, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }

    internal static Task<Solution> ForwardMethodsAsync(Solution solution, DocumentId sourceDocument, string sentinelName, IReadOnlyList<string> methodNames, string targetClassName, string implFieldName, string eol, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 7)
    }

    internal static Task<IReadOnlySet<string>> FindUnreferencedMembersAsync(Solution solution, IReadOnlyList<DocumentId> documents, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 9)
    }

    internal static Task<Solution> PruneAsync(Solution solution, IReadOnlyList<DocumentId> documents, IReadOnlySet<string> preexistingUnreferenced, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 9)
    }
}
