using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Engines.Core.Support;

public static class SplitFileRewriter
{
    // Builds the compilation unit for a type being split into its own file, handling:
    // - extern alias declarations (not in root.Usings -> must be copied separately)
    // - global using aliases filtered out (project-scoped; duplicating them causes CS1537)
    // - file-scoped types promoted to internal (file modifier = visible only in declaring file)
    public static (CompilationUnitSyntax newRoot, BaseTypeDeclarationSyntax cleanNode) BuildSplitFileRoot(CompilationUnitSyntax root, BaseTypeDeclarationSyntax typeNode)
    {
        // Keeps every doc comment (/// and /** */) in the type's leading trivia, as before, plus the contiguous block of
        // // comments directly above the type: walking up from the type, a comment joins the block while no blank line
        // separates it from the item below. A blank line, a #region or any other directive ends the block, so anything
        // above it is dropped (a detached // comment is dropped; #region/#endregion are always dropped).
        var leading = typeNode.GetLeadingTrivia();
        var blockStart = PlainCommentBlockStart(leading);
        var keptTrivia = leading.Where((t, j) => j >= blockStart ? !(j == leading.Count - 1 && t.IsKind(SyntaxKind.WhitespaceTrivia)) : IsDocComment(t));
        var cleanNode = typeNode.WithoutLeadingTrivia().WithLeadingTrivia(SyntaxFactory.TriviaList(keptTrivia.Prepend(SyntaxFactory.ElasticCarriageReturnLineFeed)));
        // Promote `file` modifier to `internal` -> the type is now in its own file and must be accessible
        if (cleanNode.Modifiers.Any(m => m.IsKind(SyntaxKind.FileKeyword)))
        {
            var fileToken = cleanNode.Modifiers.FirstInOrder(m => m.IsKind(SyntaxKind.FileKeyword));
            var internalToken = SyntaxFactory.Token(SyntaxKind.InternalKeyword).WithLeadingTrivia(fileToken.LeadingTrivia).WithTrailingTrivia(fileToken.TrailingTrivia);
            var newModifiers = cleanNode.Modifiers.Replace(fileToken, internalToken);
            cleanNode = (BaseTypeDeclarationSyntax)cleanNode.WithModifiers(newModifiers);
        }

        var cleanExterns = SyntaxFactory.List(root.Externs.Select(e => e.WithoutTrailingTrivia().WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed)));
        // Exclude global using aliases -> they are project-scoped; duplicating them across split files causes CS1537
        var cleanUsings = SyntaxFactory.List(root.Usings.Where(u => u.GlobalKeyword.IsKind(SyntaxKind.None)).Select(u => u.WithoutTrailingTrivia().WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed)));
        var newRoot = SyntaxFactory.CompilationUnit().WithExterns(cleanExterns).WithUsings(cleanUsings);
        return (newRoot, cleanNode);
    }

    // Index in the leading trivia where the // and doc comment block directly above the type starts (the trivia count when there is none).
    // A comment belongs to the block when the line breaks between it and the item below it total exactly one (no blank line).
    // Whitespace and end-of-line trivia are walked over; any other trivia (a directive, a block comment, a token) ends the block.
    private static int PlainCommentBlockStart(SyntaxTriviaList leading)
    {
        var start = leading.Count;
        for (var i = leading.Count - 1; i >= 0; i--)
        {
            var t = leading[i];
            if (t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                continue;
            }

            if (!IsLineCommentTrivia(t))
            {
                break;
            }

            // A doc comment's text carries its own trailing newline; the gap holds the line breaks up to the item below.
            var gap = string.Concat(leading.Skip(i + 1).Take(start - i - 1).Select(x => x.ToFullString()));
            var breaks = (t.ToFullString().EndsWith('\n') ? 1 : 0) + gap.Count(c => c == '\n');
            if (breaks != 1)
            {
                break;
            }

            start = i;
        }

        return start;
    }

    private static bool IsLineCommentTrivia(SyntaxTrivia t) =>
        t.IsKind(SyntaxKind.SingleLineCommentTrivia) || IsDocComment(t);

    private static bool IsDocComment(SyntaxTrivia t) =>
        t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    // Removes #endregion directives that have no matching #region (orphaned when types are removed from a file).
    public static CompilationUnitSyntax RemoveOrphanedRegionDirectives(CompilationUnitSyntax root)
    {
        var toRemove = new HashSet<SyntaxTrivia>();
        int depth = 0;
        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: true))
        {
            if (trivia.IsKind(SyntaxKind.RegionDirectiveTrivia))
            {
                depth++;
            }
            else if (trivia.IsKind(SyntaxKind.EndRegionDirectiveTrivia))
            {
                if (depth == 0)
                {
                    toRemove.Add(trivia);
                }
                else
                {
                    depth--;
                }
            }
        }

        return toRemove.Count == 0 ? root : (CompilationUnitSyntax)root.ReplaceTrivia(toRemove, (_, _) => SyntaxFactory.Whitespace(""));
    }

    // Removes the compiler's unused-using diagnostics (CS8019) from a freshly scaffolded split file. The caller passes a
    // project whose original document no longer declares the type: a duplicate declaration would leave parts of the new
    // one unbound and report their usings as unused.
    public static async Task<Document> RemoveUnusedUsingsAsync(Document newDoc, CancellationToken cancellationToken)
    {
        var semanticModel = await newDoc.GetSemanticModelAsync(cancellationToken);
        var root = await newDoc.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (semanticModel == null || root == null)
        {
            return newDoc;
        }

        var unusedUsings = semanticModel.GetDiagnostics(cancellationToken: cancellationToken)
            .Where(d => d.Id == "CS8019")
            .Select(d => root.FindNode(d.Location.SourceSpan).AncestorsAndSelf().OfType<UsingDirectiveSyntax>().FirstInOrderOrDefault())
            .OfType<UsingDirectiveSyntax>()
            .Distinct()
            .ToList();
        if (unusedUsings.Count == 0)
        {
            return newDoc;
        }

        return newDoc.WithSyntaxRoot(root.RemoveNodes(unusedUsings, SyntaxRemoveOptions.KeepNoTrivia)!);
    }
}
