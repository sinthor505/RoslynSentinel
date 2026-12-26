using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>Splits a declaration's leading trivia into what moves with it and what stays in the source file.</summary>
public static class DeclarationComments
{
    // NOTE: one comment rule for every type and member move (owner decision 2026-12-25): doc comments and the comments
    // directly above a declaration move with it; a comment separated by a blank line (section divider, detached note)
    // stays in the source file, because dropping it loses the text from both files. No move deletes its source file
    // today; one that does must hand these comments to the next type.

    /// <summary>
    /// Index in <paramref name="leading"/> where the part that belongs to the declaration starts: after the last blank line
    /// or #region/#endregion line (after any directive when <paramref name="anyDirectiveSeparates"/>). A blank line
    /// below a doc comment does not separate it: the compiler still binds it to the declaration.
    /// </summary>
    public static int AttachedStart(SyntaxTriviaList leading, bool anyDirectiveSeparates)
    {
        var start = 0;
        var atLineStart = true;
        var afterDocComment = false;
        for (var i = 0; i < leading.Count; i++)
        {
            var t = leading[i];
            if (t.IsKind(SyntaxKind.WhitespaceTrivia))
            {
                continue;
            }

            if (t.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                if (atLineStart && !afterDocComment)
                {
                    start = i + 1;
                }

                atLineStart = true;
                continue;
            }

            if (IsRegionDirective(t) || (anyDirectiveSeparates && t.IsDirective))
            {
                start = i + 1;
            }

            afterDocComment = IsDocComment(t);
            atLineStart = t.ToFullString().EndsWith('\n');
        }

        return start;
    }

    /// <summary>
    /// Index where a moved member's text starts; 0 (the whole leading trivia) when nothing has to stay behind, or when
    /// cutting would leave an #if/#else that guards the member in the source file.
    /// </summary>
    public static int MemberMoveStart(SyntaxTriviaList leading)
    {
        var start = AttachedStart(leading, anyDirectiveSeparates: false);
        var staying = leading.Take(start).ToList();
        if (!staying.Any(t => IsComment(t) || IsRegionDirective(t)))
        {
            return 0;
        }

        var depth = 0;
        var insideOuterBranch = false;
        foreach (var t in staying)
        {
            if (t.IsKind(SyntaxKind.IfDirectiveTrivia))
            {
                depth++;
            }
            else if (t.IsKind(SyntaxKind.ElseDirectiveTrivia) || t.IsKind(SyntaxKind.ElifDirectiveTrivia))
            {
                insideOuterBranch |= depth == 0;
            }
            else if (t.IsKind(SyntaxKind.EndIfDirectiveTrivia))
            {
                if (depth > 0)
                {
                    depth--;
                }
                else
                {
                    insideOuterBranch = false;
                }
            }
        }

        return depth == 0 && !insideOuterBranch ? start : 0;
    }

    /// <summary>
    /// The text of the plain comments before <paramref name="start"/> (with their blank lines, without directives or
    /// doc comments), ending after the last comment's line; empty when there are none.
    /// </summary>
    public static string DetachedCommentText(SyntaxTriviaList leading, int start)
    {
        var staying = new List<SyntaxTrivia>();
        for (var i = 0; i < start; i++)
        {
            var t = leading[i];
            var indentOfDirective = t.IsKind(SyntaxKind.WhitespaceTrivia) && i + 1 < start && leading[i + 1].IsDirective;
            if (!indentOfDirective && !t.IsDirective && !t.IsKind(SyntaxKind.DisabledTextTrivia) && !IsDocComment(t))
            {
                staying.Add(t);
            }
        }

        var last = staying.FindLastIndex(IsComment);
        if (last < 0)
        {
            return string.Empty;
        }

        var end = last + 1 < staying.Count && staying[last + 1].IsKind(SyntaxKind.EndOfLineTrivia) ? last + 2 : last + 1;
        return string.Concat(staying.Take(end).Select(t => t.ToFullString()));
    }

    public static bool IsDocComment(SyntaxTrivia t) =>
        t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    private static bool IsComment(SyntaxTrivia t) =>
        t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia) || IsDocComment(t);

    private static bool IsRegionDirective(SyntaxTrivia t) =>
        t.IsKind(SyntaxKind.RegionDirectiveTrivia) || t.IsKind(SyntaxKind.EndRegionDirectiveTrivia);
}
