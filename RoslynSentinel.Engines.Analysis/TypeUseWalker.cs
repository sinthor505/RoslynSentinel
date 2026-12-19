using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Analysis;

/// <summary>Walks a syntax tree and collects the type uses that matter for type placement.</summary>
public static class TypeUseWalker
{
    private const int CancellationBatchMask = 0xFF;

    /// <summary>Collects the type uses under a syntax root, classifying each by the declaring assembly.</summary>
    /// <param name="model">The semantic model for the syntax tree.</param>
    /// <param name="root">The syntax root to walk.</param>
    /// <param name="declaringAssembly">The assembly that declares the types under analysis.</param>
    /// <param name="cancellationToken">Cancels the walk.</param>
    /// <returns>The type uses found under the root.</returns>
    public static IReadOnlyList<TypeUse> Collect(SemanticModel model, SyntaxNode root, IAssemblySymbol declaringAssembly, CancellationToken cancellationToken)
    {
        var walk = new Walk(model, declaringAssembly, cancellationToken);
        var visited = 0;
        foreach (var node in root.DescendantNodes(descendIntoTrivia: true))
        {
            // One cancellation check per batch of 256 nodes (and on the first node).
            if ((visited++ & CancellationBatchMask) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            walk.Visit(node);
        }

        return walk.Uses;
    }

    /// <summary>Key of the top-level container type: namespace-qualified metadata name with arity. Used by the walker and the engine.</summary>
    /// <param name="type">The top-level container type.</param>
    /// <returns>The key that identifies the container type.</returns>
    public static string KeyOf(INamedTypeSymbol type)
    {
        // A nested type counts as its top-level container; a generic construction counts as its definition.
        var top = type.OriginalDefinition;
        while (top.ContainingType is { } outer)
        {
            top = outer.OriginalDefinition;
        }

        var containingNamespace = top.ContainingNamespace;
        return containingNamespace is null || containingNamespace.IsGlobalNamespace
            ? top.MetadataName
            : containingNamespace.ToDisplayString() + "." + top.MetadataName;
    }

    /// <summary>The outermost class/struct/record/interface/enum/delegate declaration containing (or being) <paramref name="node"/>, or null outside any type.</summary>
    private static SyntaxNode? OutermostTypeDeclaration(SyntaxNode node)
    {
        SyntaxNode? outermost = null;
        foreach (var candidate in node.AncestorsAndSelf())
        {
            if (candidate is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
            {
                outermost = candidate;
            }
        }

        return outermost;
    }

    /// <summary>State of one walk: the semantic model, the declaring assembly and the distinct uses found so far.</summary>
    private sealed class Walk
    {
        private readonly SemanticModel _model;
        private readonly IAssemblySymbol _declaringAssembly;
        private readonly CancellationToken _cancellationToken;
        private readonly HashSet<TypeUse> _seen = new();
        private readonly Dictionary<SyntaxNode, string?> _enclosingKeys = new();

        public Walk(SemanticModel model, IAssemblySymbol declaringAssembly, CancellationToken cancellationToken)
        {
            _model = model;
            _declaringAssembly = declaringAssembly;
            _cancellationToken = cancellationToken;
        }

        public List<TypeUse> Uses { get; } = new();

        public void Visit(SyntaxNode node)
        {
            switch (node)
            {
                case SimpleNameSyntax name:
                    VisitName(name);
                    break;
                case MemberAccessExpressionSyntax access:
                    AddExpressionType(access.Expression, access);
                    break;
                case ConditionalAccessExpressionSyntax conditional:
                    AddExpressionType(conditional.Expression, conditional);
                    break;
                case InvocationExpressionSyntax invocation:
                    AddExpressionType(invocation, invocation);
                    break;
                case ImplicitObjectCreationExpressionSyntax creation:
                    AddExpressionType(creation, creation);
                    break;
            }

            VisitImplicitExtensionScope(node);
        }

        // ImplicitExtensionUses.Collect reports no per-node location, so it runs once per top-level type declaration
        // (the use is attributed to that type) and once per global statement (no enclosing type). Nested types are
        // covered by their top-level declaration's run; running it on the whole root would lose the attribution.
        private void VisitImplicitExtensionScope(SyntaxNode node)
        {
            var isScope = node is GlobalStatementSyntax
                || (node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax && ReferenceEquals(OutermostTypeDeclaration(node), node));
            if (!isScope)
            {
                return;
            }

            foreach (var owner in ImplicitExtensionUses.Collect(node, _model, _cancellationToken))
            {
                AddNamed(owner, node);
            }
        }

        private void VisitName(SimpleNameSyntax name)
        {
            var info = _model.GetSymbolInfo(name, _cancellationToken);
            if (info.Symbol is { } symbol)
            {
                AddSymbol(symbol, name);
                return;
            }

            foreach (var candidate in info.CandidateSymbols)
            {
                AddSymbol(candidate, name);
            }
        }

        private void AddExpressionType(ExpressionSyntax expression, SyntaxNode site)
        {
            AddType(_model.GetTypeInfo(expression, _cancellationToken).Type, site);
        }

        private void AddSymbol(ISymbol symbol, SyntaxNode site)
        {
            switch (symbol)
            {
                case IAliasSymbol alias:
                    AddSymbol(alias.Target, site);
                    break;
                case ITypeSymbol type:
                    AddType(type, site);
                    break;
                case ILocalSymbol local:
                    AddType(local.Type, site);
                    break;
                case IParameterSymbol parameter:
                    AddType(parameter.Type, site);
                    break;
                case IFieldSymbol field:
                    AddType(field.ContainingType, site);
                    AddType(field.Type, site);
                    break;
                case IPropertySymbol property:
                    AddType(property.ContainingType, site);
                    AddType(property.Type, site);
                    break;
                case IEventSymbol @event:
                    AddType(@event.ContainingType, site);
                    AddType(@event.Type, site);
                    break;
                case IMethodSymbol method:
                    AddType(method.ContainingType, site);
                    break;
            }
        }

        // Unwraps arrays, pointers and generic constructions (nullable value types are the generic Nullable<T>;
        // annotated references are the same named type), so only named types reach AddNamed.
        private void AddType(ITypeSymbol? type, SyntaxNode site)
        {
            switch (type)
            {
                case IArrayTypeSymbol array:
                    AddType(array.ElementType, site);
                    break;
                case IPointerTypeSymbol pointer:
                    AddType(pointer.PointedAtType, site);
                    break;
                case INamedTypeSymbol named:
                    AddNamed(named, site);
                    break;
            }
        }

        private void AddNamed(INamedTypeSymbol named, SyntaxNode site)
        {
            for (var level = named; level is not null; level = level.ContainingType)
            {
                foreach (var argument in level.TypeArguments)
                {
                    AddType(argument, site);
                }
            }

            // Compiler-generated types (anonymous types, the top-level-statements Program) have no stable key.
            // Compare by assembly name, not symbol: a consumer project binds the declaring project through a
            // retargeting assembly symbol that is never symbol-equal to the declaring compilation's source assembly.
            var definition = named.OriginalDefinition;
            if (definition.IsImplicitlyDeclared
                || !string.Equals(definition.ContainingAssembly?.Name, _declaringAssembly.Name, StringComparison.Ordinal))
            {
                return;
            }

            Record(KeyOf(definition), site);
        }

        private void Record(string usedKey, SyntaxNode site)
        {
            var enclosingKey = EnclosingKey(site);
            if (usedKey == enclosingKey)
            {
                return;
            }

            var use = new TypeUse(usedKey, enclosingKey);
            if (_seen.Add(use))
            {
                Uses.Add(use);
            }
        }

        private string? EnclosingKey(SyntaxNode site)
        {
            var declaration = OutermostTypeDeclaration(site);
            if (declaration is null)
            {
                return null;
            }

            if (!_enclosingKeys.TryGetValue(declaration, out var key))
            {
                key = _model.GetDeclaredSymbol(declaration, _cancellationToken) is INamedTypeSymbol symbol ? KeyOf(symbol) : null;
                _enclosingKeys[declaration] = key;
            }

            return key;
        }
    }
}
