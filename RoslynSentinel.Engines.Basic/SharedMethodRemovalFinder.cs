using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic;

/// <summary>The two calls that move a static method's callers to a shared method and then remove the local copy.</summary>
/// <param name="Symbol">docCommentId of the local method to remove.</param>
/// <param name="Factory">docCommentId of the shared method its callers are pointed at.</param>
/// <param name="ReplaceCall">The SemanticFindReplace(replaceInvocation) call, made first.</param>
/// <param name="RemoveCall">The Member(remove) call, made after it.</param>
public sealed record SharedMethodRemovalOffer(string Symbol, string Factory, string ReplaceCall, string RemoveCall);

/// <summary>
/// Looks for the one <c>using static</c> imported method that the callers of a static method can be pointed at, so that
/// Member(remove) of the local copy succeeds afterwards. Nothing is written.
/// </summary>
public static class SharedMethodRemovalFinder
{
    /// <summary>
    /// Returns the offer for the static method declared at <paramref name="declarationSpan"/>, or null unless exactly one
    /// imported method is one that replaceInvocation rewrites every call to, with no reference left to the local method
    /// outside its own declaration afterwards (a doc-comment cref is such a reference: replaceInvocation leaves it).
    /// </summary>
    public static async Task<SharedMethodRemovalOffer?> FindAsync(Solution solution, FilePathWrapper filePath, TextSpan declarationSpan, string removeCall, CancellationToken cancellationToken = default)
    {
        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);
        var root = document is null ? null : await document.GetSyntaxRootAsync(cancellationToken);
        if (document is null || root is null || root.FindNode(declarationSpan) is not MethodDeclarationSyntax declaration)
        {
            return null;
        }

        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model?.GetDeclaredSymbol(declaration, cancellationToken) is not { IsStatic: true, IsAbstract: false, IsVirtual: false, IsOverride: false, MethodKind: MethodKind.Ordinary } source
            || source.GetDocumentationCommentId() is not { } sourceId)
        {
            return null;
        }

        var candidateIds = await ImportedMethodIdsAsync(solution, source, sourceId, declaration, cancellationToken);
        var verified = new List<string>();
        foreach (var candidateId in candidateIds)
        {
            if (await RedirectsEveryUseAsync(solution, document.Id, sourceId, candidateId, cancellationToken))
            {
                verified.Add(candidateId);
            }
        }

        if (verified.Count != 1)
        {
            return null;
        }

        string factoryId = verified.ExactlyOne();
        var replaceCall = ToolCallHint.Call("SemanticFindReplace", ("operation", "replaceInvocation"), ("symbol", sourceId), ("factory", factoryId), ("mode", "apply"));
        return new SharedMethodRemovalOffer(sourceId, factoryId, replaceCall, removeCall);
    }

    // The static methods of the same name on the types a using static directive imports where the method is used.
    private static async Task<IReadOnlyList<string>> ImportedMethodIdsAsync(Solution solution, IMethodSymbol source, string sourceId, MethodDeclarationSyntax declaration, CancellationToken cancellationToken)
    {
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        var projectsSearched = new HashSet<ProjectId>();
        var treesSearched = new HashSet<SyntaxTree>();
        var references = await SymbolFinder.FindReferencesAsync(source, solution, cancellationToken);
        foreach (var location in references.SelectMany(r => r.Locations))
        {
            var tree = location.Location.SourceTree;
            if (tree is null || (tree == declaration.SyntaxTree && declaration.Span.Contains(location.Location.SourceSpan)))
            {
                continue;
            }

            var compilation = await location.Document.Project.GetCompilationAsync(cancellationToken);
            if (compilation is null)
            {
                continue;
            }

            // Global using static directives, once per project that uses the method.
            if (projectsSearched.Add(location.Document.Project.Id))
            {
                foreach (var searched in compilation.SyntaxTrees)
                {
                    var globals = (await searched.GetRootAsync(cancellationToken) as CompilationUnitSyntax)?.Usings
                        .Where(u => u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                        .ToList();
                    if (globals is { Count: > 0 })
                    {
                        AddImportedIds(compilation.GetSemanticModel(searched), globals);
                    }
                }
            }

            // The using static directives of a file that uses the method (a namespace-scoped one is taken as in scope).
            if (treesSearched.Add(tree))
            {
                var directives = (await tree.GetRootAsync(cancellationToken))
                    .DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
                    .OfType<UsingDirectiveSyntax>()
                    .ToList();
                AddImportedIds(compilation.GetSemanticModel(tree), directives);
            }
        }

        return ids.ToList();

        void AddImportedIds(SemanticModel semanticModel, IReadOnlyList<UsingDirectiveSyntax> directives)
        {
            foreach (var directive in directives)
            {
                if (!directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) || directive.Name is null
                    || semanticModel.GetSymbolInfo(directive.Name, cancellationToken).Symbol is not INamedTypeSymbol imported)
                {
                    continue;
                }

                foreach (var method in imported.GetMembers(source.Name).OfType<IMethodSymbol>())
                {
                    if (method is { IsStatic: true, MethodKind: MethodKind.Ordinary }
                        && method.GetDocumentationCommentId() is { } id && id != sourceId)
                    {
                        ids.Add(id);
                    }
                }
            }
        }
    }

    // Plans replaceInvocation and checks, on the planned text in memory, that only the method itself still refers to it.
    private static async Task<bool> RedirectsEveryUseAsync(Solution solution, DocumentId declaringDocument, string sourceId, string factoryId, CancellationToken cancellationToken)
    {
        try
        {
            var plan = await InvocationReplacer.PlanAsync(solution, sourceId, factoryId, null, string.Empty, (_, _) => string.Empty, cancellationToken);
            if (plan.Error is not null || plan.Changes.Count == 0 || plan.Sites.Any(s => s.UnsupportedReason is not null))
            {
                return false;
            }

            var rewritten = solution;
            foreach (var change in plan.Changes)
            {
                foreach (var id in solution.GetDocumentIdsWithFilePath((string)change.Key))
                {
                    rewritten = rewritten.WithDocumentText(id, SourceText.From(change.Value));
                }
            }

            var project = rewritten.GetProject(declaringDocument.ProjectId);
            var compilation = project is null ? null : await project.GetCompilationAsync(cancellationToken);
            var symbol = compilation is null ? null : DocumentationCommentId.GetFirstSymbolForDeclarationId(sourceId, compilation);
            if (symbol is null)
            {
                return false;
            }

            var references = await SymbolFinder.FindReferencesAsync(symbol, rewritten, cancellationToken);
            return references.SelectMany(r => r.Locations).All(l =>
                symbol.DeclaringSyntaxReferences.Any(d => d.SyntaxTree == l.Location.SourceTree && d.Span.Contains(l.Location.SourceSpan)));
        }
        catch (ToolException)
        {
            // An id several projects declare cannot be planned without a project filter: no offer.
            // TODO: no using static removal offer when the method id is declared in several projects.
            return false;
        }
    }
}
