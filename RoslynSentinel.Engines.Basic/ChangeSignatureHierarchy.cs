using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Engines.Basic;

internal sealed record HierarchyDeclaration(IMethodSymbol Symbol, Document Document, ParameterListSyntax ParameterList);

/// <summary>The target's own declaration is included.</summary>
internal sealed record HierarchyDeclarations(IReadOnlyList<HierarchyDeclaration> Declarations, string? Refusal);

internal static class ChangeSignatureHierarchy
{
    internal static Task<HierarchyDeclarations> FindAsync(Solution solution, IMethodSymbol symbol, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO: implement (Step 5)
    }
}
