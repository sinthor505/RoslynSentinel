using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Engines.Basic.DeclarationEdit;

/// <summary>
/// Builds minimal text-span edits for attribute add/remove/replace so that an attribute change touches only
/// the attribute text itself. Every edit is expressed against ONE original <see cref="SourceText"/>, so edits
/// whose targets are ancestor/descendant (a type and a member inside it) compose by construction, and nothing
/// outside the edited spans is re-formatted.
/// <para>
/// This replaces the earlier "rebuild the whole target node, then Formatter.Format it" approach, which
/// (a) rebuilt a type from its ORIGINAL node and so overwrote a nested member edit made in the same batch, and
/// (b) re-formatted every unrelated member of a type that only needed one attribute line inserted. See
/// docs/current/blockers/closed/blocking_error_modifyattribute_batch_drops_nested_edit_and_reformats_type_body.md.
/// </para>
/// </summary>
public static class AttributeTextEditBuilder
{
    /// <summary>One replacement of <c>[Start, End)</c> in the original text; a zero-length span is a pure insertion.</summary>
    public readonly record struct TextEdit(int Start, int End, string NewText, int EditIndex);

    /// <summary>An existingAttribute string parsed into its name (as written, brackets removed) and optional argument text.</summary>
    public sealed record ExistingAttributeText(string Name, string? ArgumentText);

    /// <summary>Parses attribute source (with or without surrounding brackets) into every attribute list written; empty when none was produced.</summary>
    public static IReadOnlyList<AttributeListSyntax> ParseAttributeLists(string attributeSource)
    {
        var normalized = attributeSource.Trim();
        if (!normalized.StartsWith('['))
        {
            normalized = $"[{normalized}]";
        }

        var snippet = SyntaxFactory.ParseCompilationUnit($"{normalized}\npublic class __Dummy__ {{}}");
        return snippet.DescendantNodes().OfType<AttributeListSyntax>().ToList();
    }

    /// <summary>
    /// Parses an existingAttribute string (with or without brackets, name with or without the <c>Attribute</c> suffix,
    /// kept as written) into its name and optional argument text (the text between the parentheses, trimmed).
    /// Returns null when no attribute was produced.
    /// </summary>
    public static ExistingAttributeText? ParseExistingAttribute(string existingAttribute)
    {
        if (ParseAttributeLists(existingAttribute) is not [var list, ..] || list.Attributes is not [var attribute, ..])
        {
            return null;
        }

        var arguments = attribute.ArgumentList?.Arguments.ToString().Trim();
        return new ExistingAttributeText(attribute.Name.ToString(), string.IsNullOrEmpty(arguments) ? null : arguments);
    }

    /// <summary>
    /// Builds one insertion per list in <paramref name="newLists"/>, in the order written, skipping every attribute the
    /// target already carries and any repeat inside <paramref name="newLists"/> (same name and arguments, whitespace
    /// normalised). A list whose attributes are all duplicates writes nothing; a list with some duplicates keeps only
    /// the new attributes. Returns an empty list when nothing is left to write.
    /// </summary>
    public static List<TextEdit> BuildAddEdits(int editIndex, SyntaxNode target, IReadOnlyList<AttributeListSyntax> newLists, SourceText text, string eol)
    {
        var seen = new HashSet<string>(GetAttributeLists(target).SelectMany(l => l.Attributes).Select(DuplicateKey));
        var edits = new List<TextEdit>();
        foreach (var list in newLists)
        {
            var fresh = list.Attributes.Where(a => seen.Add(DuplicateKey(a))).ToList();
            if (fresh.Count == 0)
            {
                continue;
            }

            var toWrite = fresh.Count == list.Attributes.Count ? list : list.WithAttributes(SyntaxFactory.SeparatedList(fresh));
            edits.Add(BuildAddEdit(editIndex, target, toWrite, text, eol));
        }

        return edits;
    }

    private static string DuplicateKey(AttributeSyntax attribute) => string.Join(" ", attribute.DescendantTokens().Select(token => token.Text));

    /// <summary>
    /// Builds the insertion of <paramref name="newList"/> as a new attribute list on <paramref name="target"/>, after any
    /// existing attribute lists and after any doc comment. When the declaration keyword starts its own line the new
    /// list gets its own line at the same indentation; otherwise it is inserted inline in front of the keyword.
    /// Throws <see cref="InvalidArgumentException"/> when the attribute text contains comments.
    /// </summary>
    public static TextEdit BuildAddEdit(int editIndex, SyntaxNode target, AttributeListSyntax newList, SourceText text, string eol)
    {
        var existing = GetAttributeLists(target);
        var anchor = existing.Count > 0 ? existing[existing.Count - 1].GetLastToken().GetNextToken() : target.GetFirstToken();
        var attributeText = NormalizeAttributeText(newList, eol);

        var line = text.Lines.GetLineFromPosition(anchor.SpanStart);
        var prefix = text.ToString(TextSpan.FromBounds(line.Start, anchor.SpanStart));
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return new TextEdit(line.Start, line.Start, prefix + attributeText + eol, editIndex);
        }

        return new TextEdit(anchor.SpanStart, anchor.SpanStart, attributeText + " ", editIndex);
    }

    /// <summary>
    /// Builds the edits that remove every attribute matching <paramref name="matches"/> from <paramref name="target"/>.
    /// A list left empty is removed whole (its line too, when it stood alone on the line); a list that keeps some
    /// attributes is rewritten in place. Returns an empty list when nothing matched.
    /// </summary>
    public static List<TextEdit> BuildRemoveEdits(int editIndex, MemberDeclarationSyntax target, Func<AttributeSyntax, bool> matches, SourceText text)
    {
        var edits = new List<TextEdit>();
        foreach (var list in target.AttributeLists)
        {
            var remaining = list.Attributes.Where(a => !matches(a)).ToList();
            if (remaining.Count == list.Attributes.Count)
            {
                continue;
            }

            if (remaining.Count == 0)
            {
                edits.Add(BuildRemoveWholeListEdit(editIndex, list, text));
                continue;
            }

            var targetSpecifier = list.Target != null ? list.Target.ToString() + " " : string.Empty;
            var rebuilt = "[" + targetSpecifier + string.Join(", ", remaining.Select(a => a.ToString())) + "]";
            edits.Add(new TextEdit(list.SpanStart, list.Span.End, rebuilt, editIndex));
        }

        return edits;
    }

    /// <summary>
    /// Builds the in-place replacement of one attribute (the text between its brackets/commas only), using the
    /// document's line ending <paramref name="eol"/> (detect it once per document, not per edit). Throws
    /// <see cref="InvalidArgumentException"/> when the new attribute text contains comments. When
    /// <paramref name="newAttribute"/> still sits in the list it was parsed from, the whole list is checked, because a
    /// comment on the list's brackets or on a sibling attribute is not part of the attribute node and would otherwise
    /// be dropped silently.
    /// </summary>
    public static TextEdit BuildReplaceEdit(int editIndex, AttributeSyntax oldAttribute, AttributeSyntax newAttribute, string eol)
    {
        return BuildReplaceEdit(editIndex, oldAttribute, new[] { newAttribute }, eol);
    }

    /// <summary>
    /// Like the single-attribute overload, but writes every attribute of <paramref name="newAttributes"/>, in the order
    /// given and comma-separated, in the place of <paramref name="oldAttribute"/>, so the replaced attribute's own list
    /// keeps its other attributes (<c>[Old, Keep]</c> becomes <c>[A, B, Keep]</c>). Comments are rejected exactly as in
    /// the single-attribute overload, checked on every list the new attributes were parsed from.
    /// </summary>
    public static TextEdit BuildReplaceEdit(int editIndex, AttributeSyntax oldAttribute, IReadOnlyList<AttributeSyntax> newAttributes, string eol)
    {
        foreach (var parsedList in newAttributes.Select(a => a.Parent).OfType<AttributeListSyntax>().Distinct())
        {
            _ = NormalizeAttributeText(parsedList, eol);
        }

        var attributeText = string.Join(", ", newAttributes.Select(a => NormalizeAttributeText(a, eol)));
        return new TextEdit(oldAttribute.SpanStart, oldAttribute.Span.End, attributeText, editIndex);
    }

    /// <summary>
    /// Returns the attributes among <paramref name="attributes"/> that <paramref name="existingAttribute"/> names. It is
    /// parsed once with <see cref="ParseExistingAttribute"/>: brackets are ignored and the <c>Attribute</c> suffix counts
    /// the same on either side. When it carries argument text, an attribute matches only when its own argument text is
    /// equal after whitespace normalisation (the same normalisation as the duplicate check). Empty when nothing matches
    /// or the text holds no attribute.
    /// </summary>
    public static List<AttributeSyntax> FindMatchingAttributes(IEnumerable<AttributeSyntax> attributes, string existingAttribute)
    {
        if (ParseExistingAttribute(existingAttribute) is not { } existing)
        {
            return [];
        }

        var name = CoreAttributeName(existing.Name);
        string? argumentsKey = null;
        if (existing.ArgumentText is not null)
        {
            var parsedArguments = ParseAttributeLists(existing.Name + "(" + existing.ArgumentText + ")") is [var list, ..] && list.Attributes is [var parsed, ..] ? parsed.ArgumentList : null;
            argumentsKey = ArgumentListKey(parsedArguments);
        }

        return attributes
            .Where(a => CoreAttributeName(GetAttributeName(a)) == name && (argumentsKey is null || ArgumentListKey(a.ArgumentList) == argumentsKey))
            .ToList();
    }

    private static string? ArgumentListKey(AttributeArgumentListSyntax? arguments) => arguments is null ? null : string.Join(" ", arguments.DescendantTokens().Select(token => token.Text));

    private static string CoreAttributeName(string name)
    {
        var simple = name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name;
        return simple.Length > "Attribute".Length && simple.EndsWith("Attribute", StringComparison.Ordinal) ? simple[..^"Attribute".Length] : simple;
    }

    /// <summary>
    /// Applies <paramref name="edits"/> to <paramref name="text"/>. Returns null with <paramref name="error"/> set when two
    /// edits touch overlapping spans (never a partial result).
    /// </summary>
    public static string? TryApply(SourceText text, IReadOnlyList<TextEdit> edits, out string? error)
    {
        var ordered = edits.OrderBy(e => e.Start).ThenBy(e => e.End).ThenBy(e => e.EditIndex).ToList();

        var maxEnd = -1;
        var maxEndOwner = -1;
        foreach (var edit in ordered)
        {
            if (edit.Start < maxEnd && edit.EditIndex != maxEndOwner)
            {
                error = $"batchEdits[{maxEndOwner}] and batchEdits[{edit.EditIndex}] change overlapping source text. Split these into separate calls.";
                return null;
            }

            if (edit.End > maxEnd)
            {
                maxEnd = edit.End;
                maxEndOwner = edit.EditIndex;
            }
        }

        var builder = new StringBuilder(text.Length + 64);
        var position = 0;
        foreach (var edit in ordered)
        {
            builder.Append(text.ToString(TextSpan.FromBounds(position, edit.Start)));
            builder.Append(edit.NewText);
            position = edit.End;
        }

        builder.Append(text.ToString(TextSpan.FromBounds(position, text.Length)));
        error = null;
        return builder.ToString();
    }

    private const string CommentsNotAllowedMessage = "attribute text must not contain comments; remove the comment and retry";

    /// <summary>
    /// Renders caller-supplied attribute text (parsed inside a dummy class) with canonical whitespace. The text never
    /// came from a file, so it has no user formatting to keep: every trivia is dropped from a detached copy and
    /// <c>NormalizeWhitespace</c> rebuilds the spacing. This deliberately stays self-contained instead of going through
    /// RoslynFormattingHelper (whitespace slice C9): the result is a string for a text edit, not a node in a document,
    /// so there is no Document to run the annotation formatter on.
    /// <para>
    /// Any trivia other than whitespace and end-of-line (comments, documentation comments, directives, disabled text,
    /// skipped tokens), on the boundary tokens or inside, is rejected with a <see cref="InvalidArgumentException"/>
    /// instead of being dropped silently. A bad <paramref name="eol"/> is checked first and surfaces as the programming
    /// error it is (<see cref="ArgumentException"/> with parameter <c>eol</c>).
    /// </para>
    /// </summary>
    private static string NormalizeAttributeText(SyntaxNode node, string eol)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(eol);
        if (eol != "\n" && eol != "\r\n")
        {
            throw new ArgumentException(
                "The end-of-line sequence must be exactly \"\\n\" or \"\\r\\n\"; pass the target file's or project's line ending.",
                nameof(eol));
        }

        // DescendantTrivia covers the leading trivia of the first token and the trailing trivia of the last token too,
        // so a boundary comment is rejected exactly like an inner one.
        var allTrivia = node.DescendantTrivia(descendIntoTrivia: false).ToList();
        if (allTrivia.Any(t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia)))
        {
            throw new InvalidArgumentException(CommentsNotAllowedMessage);
        }

        var detached = node.WithoutTrivia();
        var innerTrivia = detached.DescendantTrivia(descendIntoTrivia: false).ToList();
        if (innerTrivia.Count > 0)
        {
            detached = detached.ReplaceTrivia(innerTrivia, (_, _) => default);
        }

        return detached.NormalizeWhitespace("    ", eol, elasticTrivia: true).ToString();
    }

    private static SyntaxList<AttributeListSyntax> GetAttributeLists(SyntaxNode target)
    {
        return target is MemberDeclarationSyntax member ? member.AttributeLists : default;
    }

    private static TextEdit BuildRemoveWholeListEdit(int editIndex, AttributeListSyntax list, SourceText text)
    {
        var startLine = text.Lines.GetLineFromPosition(list.SpanStart);
        var endLine = text.Lines.GetLineFromPosition(list.Span.End);
        var before = text.ToString(TextSpan.FromBounds(startLine.Start, list.SpanStart));
        var after = text.ToString(TextSpan.FromBounds(list.Span.End, endLine.End));
        if (string.IsNullOrWhiteSpace(before) && string.IsNullOrWhiteSpace(after))
        {
            return new TextEdit(startLine.Start, endLine.EndIncludingLineBreak, string.Empty, editIndex);
        }

        var end = list.Span.End;
        while (end < text.Length && (text[end] == ' ' || text[end] == '\t'))
        {
            end++;
        }

        return new TextEdit(list.SpanStart, end, string.Empty, editIndex);
    }

    public static string GetAttributeName(AttributeSyntax attr)
    {
        return attr.Name switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            QualifiedNameSyntax q => q.Right.Identifier.Text,
            _ => attr.Name.ToString()
        };
    }
}
