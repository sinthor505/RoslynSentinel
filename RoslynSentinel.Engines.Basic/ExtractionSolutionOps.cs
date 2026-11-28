using Microsoft.CodeAnalysis;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

internal static class ExtractionSolutionOps
{
    internal static readonly IReadOnlySet<string> ToolsOnlyAttributeNames = new HashSet<string> { "McpServerToolType", "McpServerTool", "Description" };

    internal static string NewSentinelName(string typeName, IReadOnlySet<string> takenNames)
    {
        throw new NotImplementedException(); // TODO implement (Step 2)
    }

    internal static Task<Solution> RenameTypeAsync(Solution solution, INamedTypeSymbol type, string newName, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 2)
    }

    internal static Task<DocumentChangeSet> DiffAsync(Solution original, Solution changed, string? solutionRoot, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 2)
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
