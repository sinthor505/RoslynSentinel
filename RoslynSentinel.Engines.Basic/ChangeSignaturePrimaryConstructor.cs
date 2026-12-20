using System.Collections.Generic;
using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic;

// Change-signature support for primary constructors. The rewrite itself runs in BasicRefactoringEngine.ChangeSignatureAsync (one planner for every
// constructor, so call sites, defaults and the call-binding gate behave identically); this class holds only what is specific to a primary constructor:
// finding the type, the record policy, the constructor symbol, the scope position of a new default and the wrapper refusal.
internal static class ChangeSignaturePrimaryConstructor
{
    /// <summary>
    /// The type named <paramref name="typeName"/> that declares a primary constructor (a parameter list on the type), or null when there is none. Two such types
    /// of that name in one file (nested or in different namespaces) are told apart by <paramref name="containerName"/> (the same rule as for a declared constructor)
    /// or by <paramref name="contextSnippet"/> (needs <paramref name="text"/>); with neither they cannot be told apart by name, so that is refused instead of picking one.
    /// A container that holds none of them, or a snippet that selects none, is NotFound.
    /// </summary>
    internal static TypeDeclarationSyntax? FindTypeWithPrimaryConstructor(CompilationUnitSyntax root, string typeName, string? containerName = null, SourceText? text = null, string? contextSnippet = null)
    {
        var matches = root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(type => type.Identifier.Text == typeName && type.ParameterList != null)
            .ToList();
        if (matches.Count > 0 && !string.IsNullOrWhiteSpace(containerName))
        {
            var inContainer = matches.Where(type => SyntaxTargetResolver.ContainerMatches(type, containerName)).ToList();
            if (inContainer.Count == 0)
            {
                var holders = string.Join(", ", matches.Select(type => type.Parent is BaseTypeDeclarationSyntax holder ? $"'{holder.Identifier.Text}'" : "(top level)"));
                // With one such type the same call without containerName resolves it; with several the listed holders are the way to pick.
                throw new NotFoundException($"No type '{typeName}' with a primary constructor is inside container '{containerName}'; the types of that name declare it in: {holders}. Nothing was changed.", MissingTargetKinds.Container, containerName)
                {
                    Facts = matches.Count == 1 ? [new RetryInputsHint(new Dictionary<string, string>(), ["containerName"])] : [],
                };
            }

            matches = inContainer;
        }

        if (matches.Count > 0 && text is not null && !string.IsNullOrWhiteSpace(contextSnippet))
        {
            var candidates = SyntaxTargetResolver.ResolveCandidates(root, text, typeName, CancellationToken.None)
                .Where(candidate => candidate.Node is TypeDeclarationSyntax type && matches.Contains(type))
                .ToList();
            return SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, text, contextSnippet, null, null,
                (found, snippetMatches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(found, snippetMatches, failureMode))?.Node as TypeDeclarationSyntax;
        }

        if (matches.Count > 1)
        {
            var lines = string.Join(", ", matches.Select(type => type.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
            throw new TargetIneligibleException($"More than one type named '{typeName}' declares a primary constructor in this file (lines {lines}), so the target is ambiguous. Nothing was changed. Rename one of them first.");
        }

        return matches is [var only] ? only : null;
    }

    /// <summary>
    /// The refusal for changing a record's primary constructor, or null when the change is allowed. A record's positional parameter is also a public property, a
    /// Deconstruct position and a with-expression member. Adding a parameter (with a default) and reordering keep every existing property, so they are allowed;
    /// removing a positional parameter or renaming one (a spec list cannot say rename, so it shows as an existing parameter left out) is refused.
    /// Limit: positional deconstruction (<c>var (x, y) = r</c>) and <c>with</c> expressions are not rewritten by an allowed change; a reorder or an add shifts
    /// the Deconstruct positions, which the call-binding gate does not see.
    /// </summary>
    internal static string? RecordPolicyRefusal(TypeDeclarationSyntax type, IReadOnlyList<SignatureParameterSpec> parameters)
    {
        if (type is not RecordDeclarationSyntax || type.ParameterList is null)
        {
            return null;
        }

        var kept = parameters.OfType<ExistingParameterSpec>().Select(spec => spec.OriginalIndex).ToHashSet();
        var removed = type.ParameterList.Parameters
            .Where((parameter, index) => !kept.Contains(index))
            .Select(parameter => parameter.Identifier.Text)
            .ToList();
        if (removed.Count == 0)
        {
            return null;
        }

        var typeName = type.Identifier.Text;
        var named = string.Join(", ", removed.Select(name => $"'{name}'"));
        return $"'{typeName}' is a record, and its positional parameter(s) {named} would be removed or renamed. A positional parameter is also a public property, a Deconstruct position and a with-expression member, " +
               "so a signature change on a record adds parameters (with a default) and reorders existing ones, and does not remove or rename one. Nothing was changed. " +
               "To rename, rename the record's positional parameter as a symbol, which updates the property and its uses; to remove, edit the record's parameter list after its uses are gone.";
    }

    /// <summary>
    /// The primary constructor of <paramref name="type"/> as a symbol: the instance constructor whose declaring syntax is the type declaration itself
    /// (an implicit default constructor of a struct has no declaring syntax). Null when it cannot be resolved.
    /// </summary>
    internal static IMethodSymbol? ResolvePrimaryConstructor(SemanticModel semanticModel, TypeDeclarationSyntax type, CancellationToken cancellationToken)
    {
        if (semanticModel.GetDeclaredSymbol(type, cancellationToken) is not INamedTypeSymbol typeSymbol)
        {
            return null;
        }

        return typeSymbol.InstanceConstructors.FirstOrDefault(constructor => constructor.DeclaringSyntaxReferences
            .Any(reference => reference.SyntaxTree == type.SyntaxTree && reference.Span == type.Span));
    }

    /// <summary>Where a new parameter's default is bound: inside the type body when it has one, else at the end of the parameter list.</summary>
    internal static int ScopePosition(TypeDeclarationSyntax type) =>
        type.OpenBraceToken.IsMissing ? type.ParameterList!.Span.End : type.OpenBraceToken.Span.End;

    /// <summary>Why a primary constructor cannot keep its old signature as a deprecated wrapper (there is no constructor declaration to place one beside).</summary>
    internal static string WrapperRefusal(string typeName) =>
        $"'{typeName}' declares a primary constructor, which has no constructor declaration to place a deprecated wrapper beside";
}
