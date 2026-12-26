using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;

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

    /// <summary>
    /// The parameters, as written, of the declaration a call bound to <paramref name="bound"/> takes its argument names and defaults from;
    /// <paramref name="targetParameters"/> when that symbol is not one of the changed declarations.
    /// </summary>
    internal static IReadOnlyList<ParameterSyntax> BoundParameters(IMethodSymbol bound, IReadOnlyDictionary<ISymbol, HierarchyDeclaration> changed, IReadOnlyList<ParameterSyntax> targetParameters)
    {
        var definition = (bound.ReducedFrom ?? bound).OriginalDefinition;
        if (changed.TryGetValue(definition, out var declaration))
        {
            return declaration.ParameterList.Parameters;
        }

        // A caller in another project of a linked or retargeted declaration binds a different symbol for the same source text.
        foreach (var reference in definition.DeclaringSyntaxReferences)
        {
            foreach (var candidate in changed.Values)
            {
                if (candidate.ParameterList.Parent is { } declared
                    && declared.Span == reference.Span
                    && string.Equals(declared.SyntaxTree.FilePath, reference.SyntaxTree.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate.ParameterList.Parameters;
                }
            }
        }

        return targetParameters;
    }

    /// <summary>
    /// Re-reads every declaration's parameter list from the one root kept per file path (loading and registering a file not seen yet), so
    /// that declarations and call sites in a file are rewritten against the same tree. A declaration listed twice (a linked file) is
    /// returned once. Null when a declaration cannot be located.
    /// </summary>
    internal static async Task<IReadOnlyList<HierarchyDeclaration>?> OntoRootsAsync(IReadOnlyList<HierarchyDeclaration> declarations, Dictionary<FilePathWrapper, SyntaxNode> rootByPath, Dictionary<FilePathWrapper, Document> documentByPath, Dictionary<FilePathWrapper, SemanticModel> modelByPath, CancellationToken cancellationToken)
    {
        var resolved = new List<HierarchyDeclaration>();
        var seen = new HashSet<(FilePathWrapper Path, TextSpan Span)>();
        foreach (var declaration in declarations)
        {
            if (declaration.Document.FilePath is not { } filePath)
            {
                return null;
            }

            var path = (FilePathWrapper)filePath;
            if (!seen.Add((path, declaration.ParameterList.Span)))
            {
                continue;
            }

            if (!rootByPath.ContainsKey(path))
            {
                var loadedRoot = await declaration.Document.GetSyntaxRootAsync(cancellationToken);
                var loadedModel = await declaration.Document.GetSemanticModelAsync(cancellationToken);
                if (loadedRoot is null || loadedModel is null)
                {
                    return null;
                }

                rootByPath[path] = loadedRoot;
                documentByPath[path] = declaration.Document;
                modelByPath[path] = loadedModel;
            }

            if (rootByPath[path].FindNode(declaration.ParameterList.Span, getInnermostNodeForTie: true) is not ParameterListSyntax parameterList)
            {
                return null;
            }

            resolved.Add(declaration with { ParameterList = parameterList });
        }

        return resolved;
    }

    /// <summary>
    /// The removed-parameter-still-used refusal for one declaration (its body, expression body and constructor initializer; the whole
    /// type for a primary constructor). A use inside an argument that this change drops from a call to a changed declaration does not count.
    /// </summary>
    internal static string? RemovedParameterUseRefusal(HierarchyDeclaration declaration, SemanticModel model, IReadOnlyDictionary<ISymbol, HierarchyDeclaration> changed, IReadOnlyCollection<int> keptIndexes, string methodName, CancellationToken cancellationToken, bool singleRemoval = false)
    {
        var scopes = new List<SyntaxNode>();
        switch (declaration.ParameterList.Parent)
        {
            case BaseMethodDeclarationSyntax method:
                if (method.Body is not null)
                {
                    scopes.Add(method.Body);
                }

                if (method.ExpressionBody is not null)
                {
                    scopes.Add(method.ExpressionBody);
                }

                if (method is ConstructorDeclarationSyntax { Initializer: { } initializer })
                {
                    scopes.Add(initializer);
                }

                break;
            case TypeDeclarationSyntax type:
                scopes.Add(type);
                break;
        }

        return SignatureEditEngine.RefuseWhenRemovedParameterIsStillUsed(model, scopes, declaration.ParameterList.Parameters.ToList(), keptIndexes, methodName, cancellationToken,
            use => IsInDroppedArgument(use, model, changed, keptIndexes, cancellationToken), singleRemoval);
    }

    private static bool IsInDroppedArgument(SyntaxNode use, SemanticModel model, IReadOnlyDictionary<ISymbol, HierarchyDeclaration> changed, IReadOnlyCollection<int> keptIndexes, CancellationToken cancellationToken)
    {
        foreach (var argument in use.Ancestors().OfType<ArgumentSyntax>())
        {
            // NOTE: the bound symbol is looked up by identity only, so a removed parameter passed to a linked or retargeted copy from another project counts as a body use and the change is refused (safe side).
            if (argument.Parent is not BaseArgumentListSyntax list
                || list.Parent is not (InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax)
                || model.GetSymbolInfo(list.Parent, cancellationToken).Symbol is not IMethodSymbol bound
                || !changed.ContainsKey((bound.ReducedFrom ?? bound).OriginalDefinition))
            {
                continue;
            }

            int ordinal;
            if (argument.NameColon is { } nameColon)
            {
                // Not exactly one parameter of that name: which one is meant is unknown, so the use is never treated as dropped here.
                if (bound.Parameters.Where(p => p.Name == nameColon.Name.Identifier.ValueText).ToArray() is not [var named])
                {
                    continue;
                }

                ordinal = named.Ordinal;
            }
            else
            {
                var index = list.Arguments.IndexOf(argument);
                if (index < bound.Parameters.Length)
                {
                    ordinal = index;
                }
                else if (bound.Parameters is [.., { IsParams: true } last])
                {
                    ordinal = last.Ordinal;
                }
                else
                {
                    continue;
                }
            }

            // A reduced extension call numbers its parameters without the receiver.
            if (!keptIndexes.Contains(ordinal + (bound.ReducedFrom is null ? 0 : 1)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The new parameter list of one declaration, built from that declaration's own parameters (its types, modifiers and attributes). A new
    /// parameter gets no default on an explicit interface implementation or a partial implementation part, where it would have no effect (CS1066).
    /// </summary>
    internal static ParameterListSyntax BuildParameterList(HierarchyDeclaration declaration, IReadOnlyList<SignatureParameterSpec> parameters, HashSet<int> nonConstantDefaultSlots, bool wrapperMode)
    {
        var declared = declaration.ParameterList;
        var originalParams = declared.Parameters.ToList();
        var ignoresDefaults = declaration.Symbol.MethodKind == MethodKind.ExplicitInterfaceImplementation || declaration.Symbol.PartialDefinitionPart is not null;
        var newParameterSyntaxes = new ParameterSyntax[parameters.Count];
        var declaredSlots = ChangeSignatureEngine.ClassifySlots(parameters, originalParams, nonConstantDefaultSlots, wrapperMode);
        for (var slot = parameters.Count - 1; slot >= 0; slot--)
        {
            if (parameters[slot] is ExistingParameterSpec keptSpec)
            {
                var kept = originalParams[keptSpec.OriginalIndex].WithoutTrivia();
                if (declaredSlots.DefaultDropped[slot])
                {
                    kept = kept.WithDefault(null);
                }

                newParameterSyntaxes[slot] = kept;
            }
            else if (parameters[slot] is NewParameterSpec addedSpec)
            {
                // Built with its own whitespace (type, space, name, " = ", default), so a list that keeps its layout needs no formatter pass over it.
                var addedParameter = SyntaxFactory.Parameter(SyntaxFactory.Identifier(addedSpec.Name))
                    .WithType(SyntaxFactory.ParseTypeName(addedSpec.Type.Trim()).WithTrailingTrivia(SyntaxFactory.Space));
                newParameterSyntaxes[slot] = declaredSlots.AddedRequired[slot] || ignoresDefaults
                    ? addedParameter
                    : addedParameter.WithDefault(SyntaxFactory.EqualsValueClause(
                        SyntaxFactory.Token(SyntaxKind.EqualsToken).WithLeadingTrivia(SyntaxFactory.Space).WithTrailingTrivia(SyntaxFactory.Space),
                        SyntaxFactory.ParseExpression(addedSpec.DefaultValueExpression.Trim())));
            }
        }

        // A multi-line parameter list keeps its layout (RebuildListKeepingLayout); a single-line one is rebuilt as before.
        return declared.WithParameters(ChangeSignatureEngine.RebuildListKeepingLayout(
            declared.Parameters,
            newParameterSyntaxes.Select((syntax, slot) => (syntax, parameters[slot] is ExistingParameterSpec existingSpec ? existingSpec.OriginalIndex : -1)).ToList()));
    }
}
