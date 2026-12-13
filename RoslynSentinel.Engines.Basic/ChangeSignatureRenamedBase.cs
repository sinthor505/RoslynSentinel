using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Basic;

/// <summary>What ChangeSignatureAsync needs when it plans on the solution the rename stage produced (<see cref="RenamedSignatureRequest"/>).</summary>
internal static class ChangeSignatureRenamedBase
{
    // TODO: line numbers reported from the renamed solution (skipped and rewritten call sites, refusals) are off from the committed file when the rename stage deleted a <param> line above them.

    /// <summary>Starts every placeholder name of the rename stage: this prefix, 8 hex digits, an underscore and the parameter's original index.</summary>
    internal const string PlaceholderPrefix = "__renaming";

    private static readonly Regex Placeholder = new(PlaceholderPrefix + @"[0-9a-f]{8}_(\d+)");

    /// <summary>A text that leaves the engine, with every placeholder replaced by the parameter's old name.</summary>
    internal static string Restore(string text, RenamedSignatureRequest? request) =>
        request is null
            ? text
            : Placeholder.Replace(text, match => request.OldNames.TryGetValue(int.Parse(match.Groups[1].Value), out var name) ? name : match.Value);

    /// <summary>
    /// The declaration of the member in <paramref name="document"/>: a method or constructor, or the type that declares a primary
    /// constructor. Both are null when the document does not hold exactly one.
    /// </summary>
    internal static async Task<(BaseMethodDeclarationSyntax? Method, TypeDeclarationSyntax? PrimaryType)> LocateAsync(Document document, string docCommentId, CancellationToken cancellationToken)
    {
        var tree = await document.GetSyntaxTreeAsync(cancellationToken);
        var compilation = await document.Project.GetCompilationAsync(cancellationToken);
        if (tree is null || compilation is null)
        {
            return (null, null);
        }

        var members = DocumentationCommentId.GetSymbolsForDeclarationId(docCommentId, compilation).OfType<IMethodSymbol>().ToList();
        var references = members.SelectMany(member => member.DeclaringSyntaxReferences).Where(reference => reference.SyntaxTree == tree).ToList();
        if (references.Count == 0)
        {
            // A partial method answers with its definition part; the file may hold only the implementation part.
            references = members.Select(member => member.PartialImplementationPart).OfType<IMethodSymbol>()
                .SelectMany(part => part.DeclaringSyntaxReferences).Where(reference => reference.SyntaxTree == tree).ToList();
        }

        if (references is not [var found])
        {
            return (null, null);
        }

        return await found.GetSyntaxAsync(cancellationToken) switch
        {
            BaseMethodDeclarationSyntax method => (method, null),
            TypeDeclarationSyntax type => (null, type),
            _ => (null, null),
        };
    }

    /// <summary>The token <paramref name="replaced"/> renamed to <paramref name="name"/>, escaped when the name is a keyword.</summary>
    internal static SyntaxToken Rename(SyntaxToken replaced, string name) =>
        SyntaxFactory.Identifier(replaced.LeadingTrivia, SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name, replaced.TrailingTrivia);

    /// <summary>
    /// For a call left on the deprecated wrapper, which keeps the old parameter names: per argument index, the old name a named
    /// argument has to be written with. Empty when no name changes.
    /// </summary>
    internal static Dictionary<int, string> NamesOnWrapper(SeparatedSyntaxList<ArgumentSyntax> arguments, IMethodSymbol bound, int receiverOffset, IReadOnlyDictionary<int, string> oldNames)
    {
        var names = new Dictionary<int, string>();
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index].NameColon is { } nameColon
                && bound.Parameters.Where(p => p.Name == nameColon.Name.Identifier.ValueText).ToList() is [var parameter]
                && oldNames.TryGetValue(parameter.Ordinal + receiverOffset, out var oldName))
            {
                names.Add(index, oldName);
            }
        }

        return names;
    }

    /// <summary>The call with the named arguments at <paramref name="names"/>'s indexes written under those names.</summary>
    internal static SyntaxNode WithArgumentNames(SyntaxNode call, IReadOnlyDictionary<int, string> names)
    {
        var arguments = call switch
        {
            InvocationExpressionSyntax invocation => invocation.ArgumentList.Arguments,
            BaseObjectCreationExpressionSyntax creation => creation.ArgumentList!.Arguments,
            ConstructorInitializerSyntax initializer => initializer.ArgumentList.Arguments,
            PrimaryConstructorBaseTypeSyntax primaryBase => primaryBase.ArgumentList.Arguments,
            _ => throw new NotSupportedException($"Unhandled call-site node type {call.GetType().Name}."),
        };
        var tokens = names.ToDictionary(pair => arguments[pair.Key].NameColon!.Name.Identifier, pair => pair.Value);
        return call.ReplaceTokens(tokens.Keys, (original, _) => Rename(original, tokens[original]));
    }

    /// <summary>
    /// Refuses the change when a placeholder of a removed parameter would still be in a file after it: something the planner does
    /// not rewrite still refers to that parameter. <paramref name="plannedTexts"/> is keyed by the documents' own paths.
    /// </summary>
    internal static async Task RefuseWhenPlaceholderRemainsAsync(Solution committed, RenamedSignatureRequest request, IReadOnlyDictionary<FilePathWrapper, string> plannedTexts, CancellationToken cancellationToken)
    {
        foreach (var documentId in request.Solution.GetChanges(committed).GetProjectChanges().SelectMany(change => change.GetChangedDocuments()))
        {
            var document = request.Solution.GetDocument(documentId)!;
            var text = plannedTexts.TryGetValue((FilePathWrapper)document.FilePath!, out var planned)
                ? planned
                : (await document.GetTextAsync(cancellationToken)).ToString();
            var match = Placeholder.Match(text);
            if (match.Success)
            {
                var line = text.AsSpan(0, match.Index).Count('\n') + 1;
                throw new ToolTargetIneligibleException(ChangeSignatureMessages.RemovedParameterStillReferenced(Restore(match.Value, request), $"{Path.GetFileName(document.FilePath)}:{line}"));
            }
        }
    }
}
