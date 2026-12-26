using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace RoslynSentinel.Engines.Basic.SignatureEdit;

/// <summary>The doc-comment side of removing parameters in ChangeSignature.</summary>
internal static class ChangeSignatureDocTags
{
    /// <summary>
    /// <paramref name="owner"/> with the <c>param</c> element of each removed parameter deleted from its doc comment (a left one
    /// is CS1572) and each <c>paramref</c> to it replaced by <c>&lt;c&gt;name&lt;/c&gt;</c>. The leading trivia is parsed again,
    /// so a project that does not parse doc comments loses the tags too.
    /// </summary>
    public static SyntaxNode Remove(SyntaxNode owner, IReadOnlySet<string> removedNames)
    {
        var written = owner.GetLeadingTrivia().ToFullString();
        var text = SourceText.From(written);
        var changes = new List<TextChange>();
        foreach (var trivia in SyntaxFactory.ParseLeadingTrivia(written))
        {
            if (trivia.GetStructure() is not DocumentationCommentTriviaSyntax comment)
            {
                continue;
            }

            foreach (var attribute in comment.DescendantNodes().OfType<XmlNameAttributeSyntax>())
            {
                var name = attribute.Identifier.Identifier.ValueText;
                if (!removedNames.Contains(name))
                {
                    continue;
                }

                SyntaxNode element = attribute.Parent is XmlEmptyElementSyntax empty ? empty : attribute.Parent!.Parent!;
                var tag = element is XmlEmptyElementSyntax emptyElement ? emptyElement.Name : ((XmlElementSyntax)element).StartTag.Name;
                changes.Add(tag.LocalName.ValueText == "param"
                    ? new TextChange(ChangeSignatureRenameStage.WholeLinesWhenAlone(text, element.Span), string.Empty)
                    : new TextChange(element.Span, $"<c>{name}</c>"));
            }
        }

        if (changes.Count == 0)
        {
            return owner;
        }

        // A paramref inside a deleted param element goes with it.
        var applied = changes
            .Where(change => !changes.Any(other => other.Span != change.Span && other.Span.Contains(change.Span)))
            .OrderBy(change => change.Span.Start);
        return owner.WithLeadingTrivia(SyntaxFactory.ParseLeadingTrivia(text.WithChanges(applied).ToString()));
    }
}
