using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Engines.Basic;

internal sealed record HierarchyDeclaration(IMethodSymbol Symbol, Document Document, ParameterListSyntax ParameterList);

/// <summary>The target's own declaration is included.</summary>
internal sealed record HierarchyDeclarations(IReadOnlyList<HierarchyDeclaration> Declarations, string? Refusal);

internal static class ChangeSignatureHierarchy
{
    internal static async Task<HierarchyDeclarations> FindAsync(Solution solution, IMethodSymbol symbol, CancellationToken cancellationToken)
    {
        var target = (symbol.ReducedFrom ?? symbol).OriginalDefinition;
        target = target.PartialDefinitionPart ?? target;

        // MemberHierarchy returns the related members only, and a partial method as its definition part.
        var members = new List<IMethodSymbol> { target };
        members.AddRange((await MemberHierarchy.FindAsync(solution, target, cancellationToken)).OfType<IMethodSymbol>());

        var declarations = new List<HierarchyDeclaration>();
        foreach (var member in members)
        {
            IMethodSymbol?[] parts = [member, member.PartialImplementationPart];
            foreach (var part in parts.OfType<IMethodSymbol>())
            {
                // No syntax: a metadata member, or one the compiler synthesizes (a record's members).
                if (part.DeclaringSyntaxReferences.IsEmpty)
                {
                    return Refused(part);
                }

                foreach (var reference in part.DeclaringSyntaxReferences)
                {
                    var syntax = await reference.GetSyntaxAsync(cancellationToken);
                    var document = solution.GetDocument(syntax.SyntaxTree);
                    var parameterList = syntax switch
                    {
                        BaseMethodDeclarationSyntax method => method.ParameterList,
                        LocalFunctionStatementSyntax localFunction => localFunction.ParameterList,
                        TypeDeclarationSyntax type => type.ParameterList,
                        DelegateDeclarationSyntax @delegate => @delegate.ParameterList,
                        _ => null
                    };

                    if (document is null or SourceGeneratedDocument || parameterList is null)
                    {
                        return Refused(part);
                    }

                    declarations.Add(new HierarchyDeclaration(part, document, parameterList));
                }
            }
        }

        return new HierarchyDeclarations(declarations, null);

        HierarchyDeclarations Refused(IMethodSymbol member) =>
            new(declarations, ChangeSignatureMessages.MetadataMember(member.ToDisplayString()));
    }
}
