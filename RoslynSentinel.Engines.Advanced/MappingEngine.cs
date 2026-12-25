using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Advanced;

public class MappingEngine
{
    private readonly IWorkspaceReader _workspaceManager;

    public MappingEngine(IWorkspaceReader workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Resolves a type by fully-qualified metadata name first, then by simple name; null when neither finds it.
    /// Throws AmbiguousTargetException when several distinct types share the simple name; never picks one.
    /// </summary>
    private static INamedTypeSymbol? ResolveType(Compilation? compilation, string typeName, CancellationToken cancellationToken)
    {
        if (compilation is null)
        {
            return null;
        }

        var exact = compilation.GetTypeByMetadataName(typeName);
        if (exact is not null)
        {
            return exact;
        }

        var matches = compilation
            .GetSymbolsWithName(n => n == typeName || n == typeName.Split('.').LastInOrder(), SymbolFilter.Type, cancellationToken)
            .OfType<INamedTypeSymbol>()
            .GroupBy(t => t.ToDisplayString())
            .Select(g => g.AnyOne())
            .ToList();

        if (matches.Count == 0)
        {
            return null;
        }

        if (matches is [var onlyMatch])
        {
            return onlyMatch;
        }

        var shown = matches.Take(10).Select(t => t.ToDisplayString()).ToList();
        var exampleName = shown is [var firstShown, ..] ? firstShown : string.Empty;
        var listing = string.Join("; ", shown) + (matches.Count > shown.Count ? "; ..." : string.Empty);
        throw new AmbiguousTargetException(
            $"Type name '{typeName}' matches {matches.Count} types: {listing} (listing at most 10 by display string). " +
            $"ResolveType never picks one for you. Next: pass the fully-qualified name, e.g. '{exampleName}'.");
    }

    /// <summary>
    /// Generates a mapping method between two types based on property names.
    /// </summary>
    public async Task<DocumentEditResult> GenerateMappingAsync(
        FilePathWrapper filePath,
        string fromType,
        string toType,
        CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var compilation = await document.Project.GetCompilationAsync(cancellationToken);

        // Try fully-qualified name first, then fall back to simple name search
        var fromSymbol = ResolveType(compilation, fromType, cancellationToken);
        var toSymbol = ResolveType(compilation, toType, cancellationToken);

        if (fromSymbol == null || toSymbol == null)
        {
            throw new NotFoundException($"Could not resolve type '{fromType}' or '{toType}'. Searched: the loaded solution's compilation by fully-qualified metadata name, then by simple name. Next: pass the simple class name (e.g. 'CreateRecipeCommand') or the fully-qualified name (e.g. 'MyApp.Commands.CreateRecipeCommand'), and confirm both types are in the loaded solution.", MissingTargetKinds.Type, fromSymbol == null ? fromType : toType);
        }

        var fromProps = fromSymbol.GetMembers().OfType<IPropertySymbol>().ToList();
        var toProps = toSymbol.GetMembers().OfType<IPropertySymbol>().ToList();

        var assignments = new List<StatementSyntax>();
        foreach (var toProp in toProps)
        {
            var match = fromProps.AnyOneOrDefault(p => p.Name == toProp.Name && p.Type.Equals(toProp.Type, SymbolEqualityComparer.Default));
            if (match != null)
            {
                assignments.Add(SyntaxFactory.ExpressionStatement(
                    SyntaxFactory.AssignmentExpression(
                        SyntaxKind.SimpleAssignmentExpression,
                        SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName("dest"), SyntaxFactory.IdentifierName(toProp.Name)),
                        SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName("source"), SyntaxFactory.IdentifierName(match.Name)))));
            }
        }

        var mappingMethod = SyntaxFactory.MethodDeclaration(SyntaxFactory.ParseTypeName("void"), $"Map{fromSymbol.Name}To{toSymbol.Name}")
            .AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword), SyntaxFactory.Token(SyntaxKind.StaticKeyword))
            .AddParameterListParameters(
                SyntaxFactory.Parameter(SyntaxFactory.Identifier("source")).WithType(SyntaxFactory.ParseTypeName(fromSymbol.Name)),
                SyntaxFactory.Parameter(SyntaxFactory.Identifier("dest")).WithType(SyntaxFactory.ParseTypeName(toSymbol.Name)))
            .WithBody(SyntaxFactory.Block(assignments));

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Mapping method generated for {fromSymbol.Name} to {toSymbol.Name}",
            UpdatedText = await RoslynFormattingHelper.FormatNewSnippetAsync(document, mappingMethod, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    /// <summary>
    /// Generates the mapping from <paramref name="fromType"/> to <paramref name="toType"/> as the full text of a NEW file
    /// (never an edit of an existing one): a <c>static class {From}To{To}Mapper</c> holding the method
    /// <see cref="GenerateMappingAsync"/> produces, in the source type's namespace (file-scoped when the source file uses
    /// one) and in the same folder as the source type's file. <see cref="DocumentEditResult.FilePath"/> is the new file's path
    /// and <see cref="DocumentEditResult.UpdatedText"/> its whole text. The class is public only when both types are public
    /// (otherwise the public mapping method would expose a less accessible type). Refuses with
    /// <see cref="FailureCode.InvalidArgument"/> when a document or file already exists at that path.
    /// </summary>
    public async Task<DocumentEditResult> GenerateMappingFileAsync(
        FilePathWrapper filePath,
        string fromType,
        string toType,
        CancellationToken cancellationToken = default)
    {
        var snippetResult = await GenerateMappingAsync(filePath, fromType, toType, cancellationToken);
        if (snippetResult.Outcome != EditOutcome.Modified || string.IsNullOrEmpty(snippetResult.UpdatedText))
        {
            return snippetResult;
        }

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).AnyOneOrDefault();
        var compilation = document == null ? null : await document.Project.GetCompilationAsync(cancellationToken);
        var fromSymbol = ResolveType(compilation, fromType, cancellationToken);
        var toSymbol = ResolveType(compilation, toType, cancellationToken);
        if (document == null || fromSymbol == null || toSymbol == null)
        {
            throw new NotFoundException($"Could not find the document or the types '{fromType}' and '{toType}' for '{filePath}'. Searched: the document in the loaded solution and both type symbols.", document == null ? MissingTargetKinds.Document : MissingTargetKinds.Type, document == null ? (string)filePath : (fromSymbol == null ? fromType : toType)) { Facts = [new NameSearchHint(SearchMode.@class, fromType), new NameSearchHint(SearchMode.@class, toType)] };
        }

        var sourceTree = fromSymbol.DeclaringSyntaxReferences.AnyOneOrDefault()?.SyntaxTree;
        string sourcePath = sourceTree?.FilePath ?? document.FilePath ?? (string)filePath;
        var directory = Path.GetDirectoryName(sourcePath);
        var className = $"{fromSymbol.Name}To{toSymbol.Name}Mapper";
        var fileName = className + ".cs";
        FilePathWrapper newPath = string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
        if (solution.GetDocumentIdsWithFilePath(newPath).Any() || File.Exists(newPath))
        {
            throw new InvalidArgumentException($"GenerateMapping: '{newPath}' already exists. GenerateMapping never overwrites a file - delete or rename the existing file, or add the mapping method to it yourself.");
        }

        var sourceNamespace = fromSymbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null;
        var sourceRoot = sourceTree == null ? null : await sourceTree.GetRootAsync(cancellationToken);
        var fileScoped = sourceRoot?.DescendantNodes().OfType<FileScopedNamespaceDeclarationSyntax>().Any() == true;

        // Only the two mapped types are named in the method, so their namespaces are the only usings it can need.
        var usings = new[] { fromSymbol, toSymbol }
            .Select(s => s.ContainingNamespace)
            .Where(n => !n.IsGlobalNamespace)
            .Select(n => n.ToDisplayString())
            .Where(n => n != sourceNamespace)
            .Distinct()
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        var method = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(snippetResult.UpdatedText)!;
        var classAccessibility = fromSymbol.DeclaredAccessibility == Accessibility.Public && toSymbol.DeclaredAccessibility == Accessibility.Public
            ? SyntaxKind.PublicKeyword
            : SyntaxKind.InternalKeyword;
        MemberDeclarationSyntax topLevel = SyntaxFactory.ClassDeclaration(className)
            .AddModifiers(SyntaxFactory.Token(classAccessibility), SyntaxFactory.Token(SyntaxKind.StaticKeyword))
            .AddMembers(method);
        if (sourceNamespace != null)
        {
            var namespaceName = SyntaxFactory.ParseName(sourceNamespace);
            topLevel = fileScoped
                ? SyntaxFactory.FileScopedNamespaceDeclaration(namespaceName).AddMembers(topLevel)
                : SyntaxFactory.NamespaceDeclaration(namespaceName).AddMembers(topLevel);
        }

        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        var body = await RoslynFormattingHelper.FormatNewSnippetAsync(document, topLevel, eol, cancellationToken);
        var header = usings.Count == 0 ? string.Empty : string.Concat(usings.Select(u => $"using {u};{eol}")) + eol;

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = newPath,
            Message = $"// Mapping class {className} generated for {fromSymbol.Name} to {toSymbol.Name} in a new file",
            UpdatedText = header + body + eol
        };
    }

    /// <summary>
    /// Inverts the direction of all assignments in a selected block of code.
    /// </summary>
    public async Task<DocumentEditResult> InvertAssignmentsAsync(FilePathWrapper filePath, int startLine, int endLine, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        var span = Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(sourceText.Lines[startLine - 1].Start, sourceText.Lines[endLine - 1].End);

        var nodes = root?.DescendantNodes(span).OfType<AssignmentExpressionSyntax>().ToList();
        if (nodes == null || nodes.Count == 0)
        {
            throw new NotFoundException($"No assignment expressions found in the specified range: {startLine}-{endLine}", MissingTargetKinds.Expression, $"{startLine}-{endLine}");
        }

        var annotation = Formatter.Annotation;
        var newRoot = root!.ReplaceNodes(nodes, (oldNode, newNode) =>
            SwapAssignmentOperands(oldNode, newNode, annotation));

        var formattedDoc = await RoslynSentinel.Engines.Core.Support.RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Assignment expressions inverted in the specified range: {startLine}-{endLine}",
            UpdatedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString()
        };
    }

    /// <summary>
    /// Inverts all assignment expressions within a code snippet (identified via contextSnippet, lineBefore/lineAfter).
    /// Uses SnippetLookup.ResolveOrThrow to locate the snippet, then inverts assignments near that position.
    /// </summary>
    public async Task<DocumentEditResult> InvertAssignmentsAsync(FilePathWrapper filePath, string contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException($"Syntax root or source text is unavailable for '{filePath}'.") { Facts = [new SourceOutlineHint(filePath.ToString(), SourceOutlinePurpose.CheckParses)] };
        }

        // Find the snippet position
        var snippetMatch = SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter);
        var snippetPos = snippetMatch.Start;

        // Find assignment expressions near/at the snippet position
        var nodes = root.DescendantNodes()
            .Where(n => n is AssignmentExpressionSyntax &&
                       (n.Span.Contains(snippetPos) ||
                        (n.Span.Start <= snippetPos && n.Span.End >= snippetPos)))
            .OfType<AssignmentExpressionSyntax>()
            .ToList();

        if (nodes.Count == 0)
        {
            // Fallback: try to find assignments on the same line as the snippet
            var linePos = sourceText.Lines.GetLinePosition(snippetPos);
            var lineNumber = linePos.Line;
            var line = sourceText.Lines[lineNumber];
            var span = line.Span;

            nodes = root.DescendantNodes(span)
                .OfType<AssignmentExpressionSyntax>()
                .ToList();
        }

        if (nodes.Count == 0)
        {
            throw new NotFoundException(SnippetNodeKindError.Describe(sourceText, root, snippetMatch, "assignment expression", "directly contains the assignment to invert"), MissingTargetKinds.Expression);
        }

        var annotation = Formatter.Annotation;
        var newRoot = root.ReplaceNodes(nodes, (oldNode, newNode) =>
            SwapAssignmentOperands(oldNode, newNode, annotation));

        var formattedDoc = await RoslynSentinel.Engines.Core.Support.RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Assignment expressions inverted in the snippet",
            UpdatedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString()
        };
    }

    /// <summary>
    /// Swaps the operands of an assignment while keeping each operand's leading trivia (comments, blank lines, indentation) in its original position.
    /// </summary>
    private static AssignmentExpressionSyntax SwapAssignmentOperands(AssignmentExpressionSyntax oldNode, AssignmentExpressionSyntax newNode, SyntaxAnnotation annotation)
    {
        var newLeft = oldNode.Right.WithLeadingTrivia(oldNode.Left.GetLeadingTrivia());
        var newRight = oldNode.Left.WithLeadingTrivia(oldNode.Right.GetLeadingTrivia());
        return newNode.WithLeft(newLeft).WithRight(newRight).WithAdditionalAnnotations(annotation);
    }
}
