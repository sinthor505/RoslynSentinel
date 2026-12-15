using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>
/// A field or field-like event declaration with several variables (<c>int a, b;</c>) resolves to the whole declaration from any
/// of its names, so an edit of one name would silently take the others with it. This guard refuses such an edit.
/// </summary>
public static class MultiVariableFieldGuard
{
    /// <summary>
    /// Throws <see cref="ToolTargetIneligibleException"/> when <paramref name="target"/> declares several variables and
    /// <paramref name="replacements"/> (empty for a removal) does not declare every one other than <paramref name="targetName"/>.
    /// The message carries a ready ReplaceSnippet call that splits the declaration into one per variable.
    /// </summary>
    public static void RequireSiblingsKept(SyntaxNode target, string targetName, IReadOnlyList<MemberDeclarationSyntax> replacements, string filePath)
    {
        if (target is not BaseFieldDeclarationSyntax field || field.Declaration.Variables.Count < 2)
        {
            return;
        }

        var declared = replacements
            .SelectMany(d => d is BaseFieldDeclarationSyntax f
                ? f.Declaration.Variables.Select(v => v.Identifier.Text)
                : new[] { SyntaxTargetResolver.GetMemberName(d) ?? string.Empty })
            .ToHashSet(StringComparer.Ordinal);
        var lost = field.Declaration.Variables
            .Select(v => v.Identifier.Text)
            .Where(name => name != targetName && !declared.Contains(name))
            .ToList();
        if (lost.Count == 0)
        {
            return;
        }

        var (oldContent, newContent, line) = BuildSplit(field);
        var fact = $"'{targetName}' shares one declaration with {string.Join(", ", lost.Select(name => $"'{name}'"))} at line {line} of '{filePath}', and this edit would also remove those, so nothing was written. ";
        if (HasTriviaTheSplitDrops(field))
        {
            throw new ToolTargetIneligibleException(
                fact + "No split call is offered: the declaration holds comments or preprocessor directives that splitting it would drop.");
        }

        var call = ToolCallHint.Call("ReplaceSnippet", ("action", "apply"), ("filePath", filePath), ("oldContent", oldContent), ("newContent", newContent), ("matchLine", line.ToString()));
        throw new ToolTargetIneligibleException(
            fact + $"This call splits it into one declaration per name; repeat the refused call afterwards:\n{call}");
    }

    /// <summary>
    /// True when a comment or directive sits inside the declaration but outside its attribute lists and variables, the parts
    /// <see cref="BuildSplit"/> copies verbatim.
    /// </summary>
    private static bool HasTriviaTheSplitDrops(BaseFieldDeclarationSyntax field)
    {
        var copied = field.AttributeLists.Select(list => list.Span)
            .Concat(field.Declaration.Variables.Select(v => v.Span))
            .ToList();
        return field.DescendantTrivia()
            .Where(t => field.Span.Contains(t.Span) && !copied.Any(span => span.Contains(t.Span)))
            .Any(t => t.IsDirective
                || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                || t.IsKind(SyntaxKind.DisabledTextTrivia));
    }

    /// <summary>
    /// The text of the declaration as it is (from its doc comment when nothing but whitespace separates the two), the same
    /// declaration once per variable, and the 1-based line the text starts on.
    /// </summary>
    private static (string OldContent, string NewContent, int Line) BuildSplit(BaseFieldDeclarationSyntax field)
    {
        var text = field.SyntaxTree.GetText();
        var start = field.SpanStart;
        var docLines = new List<string>();
        var doc = field.GetLeadingTrivia().LastInOrderOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia));
        if (!doc.IsKind(SyntaxKind.None) && string.IsNullOrWhiteSpace(text.ToString(TextSpan.FromBounds(doc.FullSpan.End, start))))
        {
            start = doc.FullSpan.Start;
            docLines.AddRange(TrimmedLines(doc.ToFullString()));
        }

        var headLines = docLines.Concat(field.AttributeLists.SelectMany(list => TrimmedLines(list.ToString()))).ToList();
        var head = field.Modifiers.Select(m => m.Text).ToList();
        if (field is EventFieldDeclarationSyntax eventField)
        {
            head.Add(eventField.EventKeyword.Text);
        }

        head.Add(field.Declaration.Type.ToString());
        var declarations = field.Declaration.Variables
            .Select(v => string.Join("\n", headLines.Append($"{string.Join(" ", head)} {v};")));

        var oldContent = text.ToString(TextSpan.FromBounds(start, field.Span.End)).ReplaceLineEndings("\n");
        var newContent = string.Join("\n", declarations).ReplaceLineEndings("\n");
        return (oldContent, newContent, text.Lines.GetLineFromPosition(start).LineNumber + 1);
    }

    private static IEnumerable<string> TrimmedLines(string source) =>
        source.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
}
