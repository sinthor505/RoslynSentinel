using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>
/// Text-edit building blocks for MoveMember. Every helper computes edits against a document's ORIGINAL
/// <see cref="SourceText"/> instead of re-serializing a syntax tree, so everything outside the edited spans
/// (blank lines, wrapped signatures, doc-comment spacing, line endings, final newline) stays byte-identical.
/// See docs/current/blockers/blocking_error_movemember_reformats_entire_source_and_caller_files.md.
/// </summary>
public static class MoveMemberTextEdits
{
    /// <summary>
    /// The span to delete when a member is removed: its moved span (leading doc comment and trivia, trailing
    /// line break) plus, when the member had no blank line of its own above it, the one blank line that
    /// follows it - so removing the first member of a class does not leave a blank line after the open brace.
    /// </summary>
    public static TextSpan GetRemovalSpan(SourceText text, MemberDeclarationSyntax member)
    {
        var moved = GetMovedSpan(member);
        var start = moved.Start;
        var end = moved.End;
        if (!IsBlankLineStartingAt(text, start) && end < text.Length && IsBlankLineStartingAt(text, end))
        {
            end = text.Lines.GetLineFromPosition(end).EndIncludingLineBreak;
        }

        return TextSpan.FromBounds(start, end);
    }

    /// <summary>
    /// The part of a member's <c>FullSpan</c> that a move takes: all of it, unless a detached comment or #region line
    /// stands above the member (see <see cref="DeclarationComments"/>), which stays in the source file.
    /// </summary>
    public static TextSpan GetMovedSpan(MemberDeclarationSyntax member)
    {
        var leading = member.GetLeadingTrivia();
        var start = DeclarationComments.MemberMoveStart(leading);
        return start == 0 ? member.FullSpan : TextSpan.FromBounds(start < leading.Count ? leading[start].FullSpan.Start : member.SpanStart, member.FullSpan.End);
    }

    /// <summary>Merges overlapping or touching spans so adjacent removals produce non-overlapping edits.</summary>
    public static List<TextSpan> MergeSpans(IEnumerable<TextSpan> spans)
    {
        var merged = new List<TextSpan>();
        foreach (var span in spans.OrderBy(s => s.Start).ThenBy(s => s.Length))
        {
            if (merged.Count > 0 && span.Start <= merged[^1].End)
            {
                var last = merged[^1];
                merged[^1] = TextSpan.FromBounds(last.Start, Math.Max(last.End, span.End));
            }
            else
            {
                merged.Add(span);
            }
        }

        return merged;
    }

    /// <summary>
    /// Builds the minimal edit that retargets one reference to a moved static member at <paramref name = "targetClassName"/>.
    /// A qualified reference (<c>A.Norm</c>, a qualified type name, a qualified cref) has only its qualifier span
    /// replaced; a bare reference gets <c>Target.</c> inserted (a zero-length span). Returns null when no safe edit exists
    /// or the qualifier already reads as the target.
    /// </summary>
    public static TextChange? BuildReferenceEdit(SyntaxNode root, TextSpan referenceSpan, string targetClassName)
    {
        var node = root.FindNode(referenceSpan, findInsideTrivia: true, getInnermostNodeForTie: true);
        var name = node.AncestorsAndSelf().OfType<SimpleNameSyntax>().FirstInOrderOrDefault(n => n.Identifier.Span == referenceSpan);
        if (name == null)
        {
            return null;
        }

        switch (name.Parent)
        {
            case MemberAccessExpressionSyntax memberAccess when memberAccess.Name == name:
                return ReplaceQualifier(memberAccess.Expression, targetClassName);
            case QualifiedNameSyntax qualifiedName when qualifiedName.Right == name:
                return ReplaceQualifier(qualifiedName.Left, targetClassName);
            case NameMemberCrefSyntax nameMemberCref:
                if (nameMemberCref.Parent is QualifiedCrefSyntax qualifiedCref && qualifiedCref.Member == nameMemberCref)
                {
                    return ReplaceQualifier(qualifiedCref.Container, targetClassName);
                }

                return new TextChange(new TextSpan(nameMemberCref.SpanStart, 0), targetClassName + ".");
            case MemberBindingExpressionSyntax:
                return null;
            default:
                return new TextChange(new TextSpan(name.SpanStart, 0), targetClassName + ".");
        }
    }

    /// <summary>
    /// The member's source text with <paramref name = "inMemberEdits"/> (spans in the original document) applied,
    /// trimmed of leading blank lines and trailing whitespace/line breaks, with line endings converted to <paramref name = "eol"/>
    /// and its indentation re-based from <paramref name = "fromIndent"/> to <paramref name = "toIndent"/>.
    /// </summary>
    public static string BuildMovedMemberText(SourceText sourceText, MemberDeclarationSyntax member, IReadOnlyList<TextChange> inMemberEdits, string fromIndent, string toIndent, string eol)
    {
        var full = GetMovedSpan(member);
        var raw = sourceText.ToString(full);
        foreach (var edit in inMemberEdits.Where(e => full.Contains(e.Span)).OrderByDescending(e => e.Span.Start))
        {
            var offset = edit.Span.Start - full.Start;
            raw = raw.Remove(offset, edit.Span.Length).Insert(offset, edit.NewText ?? string.Empty);
        }

        var lines = raw.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n').ToList();
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[0]))
        {
            lines.RemoveAt(0);
        }

        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        if (lines.Count > 0)
        {
            lines[^1] = lines[^1].TrimEnd();
        }

        if (fromIndent != toIndent)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].Length > 0 && lines[i].StartsWith(fromIndent, StringComparison.Ordinal))
                {
                    lines[i] = string.Concat(toIndent, lines[i].AsSpan(fromIndent.Length));
                }
            }
        }

        return string.Join(eol, lines);
    }

    /// <summary>Joins moved-member blocks: a blank line between them, except between two consecutive fields.</summary>
    public static string JoinMovedMembers(IReadOnlyList<MemberDeclarationSyntax> members, IReadOnlyList<string> blocks, string eol)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(eol);
                if (!(members[i] is FieldDeclarationSyntax && members[i - 1] is FieldDeclarationSyntax))
                {
                    sb.Append(eol);
                }
            }

            sb.Append(blocks[i]);
        }

        return sb.ToString();
    }

    /// <summary>The leading whitespace of the line a member's first token sits on.</summary>
    public static string GetMemberIndentation(SourceText text, MemberDeclarationSyntax member)
    {
        return LeadingWhitespaceOfLine(text, member.SpanStart);
    }

    /// <summary>
    /// The indentation new members of <paramref name = "targetClass"/> should use: the first existing member's, or the
    /// class's own indentation plus one level (a tab when the class line is tab-indented, otherwise four spaces).
    /// </summary>
    public static string GetTargetMemberIndentation(SourceText text, TypeDeclarationSyntax targetClass)
    {
        if (targetClass.Members.Count > 0)
        {
            return GetMemberIndentation(text, targetClass.Members[0]);
        }

        var classIndent = LeadingWhitespaceOfLine(text, targetClass.SpanStart);
        return classIndent + (classIndent.Contains('\t') ? "\t" : "    ");
    }

    /// <summary>
    /// The insertion that appends <paramref name = "block"/> to <paramref name = "targetClass"/>: after its last member
    /// (preceded by a blank line) or straight after the open brace of an empty class. Touches nothing else.
    /// </summary>
    public static TextChange BuildInsertion(SourceText targetText, TypeDeclarationSyntax targetClass, string block, string eol)
    {
        var hasMembers = targetClass.Members.Count > 0;
        if (!hasMembers && targetClass.OpenBraceToken.IsKind(SyntaxKind.None))
        {
            // A bodyless positional record ("record R(int X);") has no braces: give it a body holding the moved members.
            var recordIndent = LeadingWhitespaceOfLine(targetText, targetClass.SpanStart);
            return new TextChange(targetClass.SemicolonToken.Span, " {" + eol + block + eol + recordIndent + "}");
        }

        if (!hasMembers)
        {
            // A one-line empty body ("class T { }" or "class T {}") has its open brace's trailing space inside FullSpan, so inserting after
            // FullSpan.End would leave "{ " dangling at the end of the line. Replace the whitespace gap between the braces instead. The edit
            // still starts where a zero-length insertion would (just after the open brace), which is what MovePositionMap keys on.
            var gap = TextSpan.FromBounds(targetClass.OpenBraceToken.Span.End, targetClass.CloseBraceToken.SpanStart);
            var gapText = targetText.ToString(gap);
            if (gapText.All(c => c == ' ' || c == '\t'))
            {
                var classIndent = LeadingWhitespaceOfLine(targetText, targetClass.SpanStart);
                return new TextChange(gap, eol + block + eol + classIndent);
            }
        }

        var position = hasMembers ? targetClass.Members[^1].FullSpan.End : targetClass.OpenBraceToken.FullSpan.End;
        var sb = new StringBuilder();
        if (position > 0 && targetText[position - 1] != '\n')
        {
            sb.Append(eol);
        }

        if (hasMembers)
        {
            sb.Append(eol);
        }

        sb.Append(block).Append(eol);
        return new TextChange(new TextSpan(position, 0), sb.ToString());
    }

    /// <summary>Applies non-overlapping edits to the original text and returns the new full text.</summary>
    public static string ApplyChanges(SourceText text, IEnumerable<TextChange> changes) => CollateralChangeGuard.ApplyEdits(text.ToString(), changes as IReadOnlyList<TextChange> ?? changes.ToList());

    /// <summary>
    /// Builds the source document's edit list for a move: reference edits that fall outside the moved members stay
    /// as they are, reference edits inside them are returned in <paramref name = "insideMovedMemberEdits"/> (they travel
    /// with the member text), and each moved member's removal span is added as a deletion.
    /// </summary>
    public static List<TextChange> BuildSourceEdits(SourceText sourceText, IReadOnlyList<MemberDeclarationSyntax> membersToMove, IEnumerable<TextChange> sourceReferenceEdits, out List<TextChange> insideMovedMemberEdits)
    {
        return BuildSourceEdits(sourceText, membersToMove, sourceReferenceEdits, new HashSet<MemberDeclarationSyntax>(), _ => string.Empty, out insideMovedMemberEdits);
    }

    /// <summary>
    /// As the four-argument overload, but a member in <paramref name = "keptMembers"/> is replaced over its <c>Span</c>
    /// by <c>forwarderText(member)</c> instead of being deleted, so its leading doc comment stays in place.
    /// </summary>
    public static List<TextChange> BuildSourceEdits(SourceText sourceText, IReadOnlyList<MemberDeclarationSyntax> membersToMove, IEnumerable<TextChange> sourceReferenceEdits, ISet<MemberDeclarationSyntax> keptMembers, Func<MemberDeclarationSyntax, string> forwarderText, out List<TextChange> insideMovedMemberEdits)
    {
        var all = sourceReferenceEdits.ToList();
        insideMovedMemberEdits = all.Where(e => membersToMove.Any(m => GetMovedSpan(m).Contains(e.Span))).ToList();
        var edits = all.Except(insideMovedMemberEdits).ToList();
        foreach (var removal in MergeSpans(membersToMove.Where(m => !keptMembers.Contains(m)).Select(m => GetRemovalSpan(sourceText, m))))
        {
            edits.Add(new TextChange(removal, string.Empty));
        }

        foreach (var kept in membersToMove.Where(m => keptMembers.Contains(m)))
        {
            edits.Add(new TextChange(kept.Span, forwarderText(kept)));
        }

        return edits;
    }

    /// <summary>
    /// The replacement text for a source method that stays behind as a forwarder: an expression-bodied
    /// <c>M(params) =&gt; receiver.M(args);</c>. Only accessibility, static, unsafe and new modifiers are kept; member and
    /// parameter attributes are not copied; ref/out/in are mirrored at the call. A generic method keeps its type parameters
    /// and constraint clauses and the call passes explicit type arguments. Starts at the member's Span start
    /// (no leading trivia); line breaks use <paramref name = "eol"/>.
    /// ChangeSignature wrapper mode passes <paramref name = "callArguments"/> (the call's argument texts in the new order, instead of the
    /// parameters' own names) and <paramref name = "obsoleteMessage"/> (a plain [Obsolete] with that message instead of the RSDEPRECATED one);
    /// with both null the output is the MoveMember forwarder, unchanged.
    /// </summary>
    public static string BuildForwarder(MethodDeclarationSyntax method, string qualifiedReceiver, bool deprecated, string targetDisplayName, string eol, IReadOnlyList<string>? callArguments = null, string? obsoleteMessage = null)
    {
        var name = method.Identifier.Text;
        var parameters = method.ParameterList.Parameters;
        var signature = new StringBuilder();
        foreach (var modifier in method.Modifiers.Where(m => m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.PrivateKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword) || m.IsKind(SyntaxKind.InternalKeyword) || m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.UnsafeKeyword) || m.IsKind(SyntaxKind.NewKeyword)))
        {
            signature.Append(modifier.ValueText).Append(' ');
        }

        // Generic method: mirror the type parameter list and every constraint clause (declared between ")" and "=>"),
        // and call the target with explicit type arguments so inference never changes the bound overload.
        var typeParameters = method.TypeParameterList?.Parameters ?? default;
        var typeParameterList = typeParameters.Count == 0
            ? string.Empty
            : "<" + string.Join(", ", typeParameters.Select(p => p.ToString().Trim())) + ">";
        var typeArguments = typeParameters.Count == 0
            ? string.Empty
            : "<" + string.Join(", ", typeParameters.Select(p => p.Identifier.Text)) + ">";
        var constraints = method.ConstraintClauses.Count == 0
            ? string.Empty
            : " " + string.Join(" ", method.ConstraintClauses.Select(c => "where " + c.Name.ToString().Trim() + " : " + string.Join(", ", c.Constraints.Select(x => x.ToString().Trim()))));
        signature.Append((method.ReturnType.ToString()).Trim()).Append(' ').Append(name).Append(typeParameterList).Append('(')
            .Append(string.Join(", ", parameters.Select(p => FormatForwarderParameter(p)))).Append(')').Append(constraints).Append(" => ")
            .Append(qualifiedReceiver).Append('.').Append(name).Append(typeArguments).Append('(')
            .Append(string.Join(", ", callArguments ?? parameters.Select(p => FormatForwarderArgument(p)).ToList())).Append(");");
        if (!deprecated)
        {
            return signature.ToString();
        }

        var indent = LeadingWhitespaceOfLine(method.SyntaxTree.GetText(), method.SpanStart);
        if (obsoleteMessage != null)
        {
            // Caller-supplied message (ChangeSignature wrapper): a plain [Obsolete] so callers see the ordinary CS0618 warning.
            return "[global::System.Obsolete(\"" + obsoleteMessage.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\")]" + eol + indent + signature.ToString();
        }

        return "[global::System.Obsolete(\"Deprecated wrapper: call " + targetDisplayName + "." + method.Identifier.ValueText + " instead.\", DiagnosticId = \"RSDEPRECATED\")]" + eol + indent + signature.ToString();
    }

    private static string FormatForwarderParameter(ParameterSyntax parameter)
    {
        var text = new StringBuilder();
        foreach (var modifier in parameter.Modifiers)
        {
            text.Append(modifier.ValueText).Append(' ');
        }

        text.Append((parameter.Type?.ToString() ?? string.Empty).Trim()).Append(' ').Append(parameter.Identifier.Text);
        if (parameter.Default != null)
        {
            text.Append(" = ").Append(parameter.Default.Value.ToString().Trim());
        }

        return text.ToString();
    }

    public static string FormatForwarderArgument(ParameterSyntax parameter)
    {
        var name = parameter.Identifier.Text;
        var passMode = parameter.Modifiers.FirstInOrderOrDefault(m => m.IsKind(SyntaxKind.RefKeyword) || m.IsKind(SyntaxKind.OutKeyword) || m.IsKind(SyntaxKind.InKeyword));
        return passMode.IsKind(SyntaxKind.None) ? name : passMode.ValueText + " " + name;
    }

    /// <summary>
    /// Text edits (spans in the original document) that adjust a member's modifiers for a pull-up into a base
    /// type. A private member of any kind (written <c>private</c> or with no accessibility modifier) becomes
    /// <c>protected</c>, so the derived class still reaches it, and gets no <c>virtual</c>. For other methods and
    /// properties <c>override</c> becomes <c>virtual</c> (or is dropped when the member is already virtual/abstract),
    /// and a member with neither gets <c>virtual</c>; static members are left alone, because <c>static virtual</c>
    /// is not valid.
    /// </summary>
    public static List<TextChange> BuildPullUpModifierEdits(MemberDeclarationSyntax member)
    {
        var edits = new List<TextChange>();
        if (BuildPrivateToProtectedEdit(member) is { } accessibilityEdit)
        {
            edits.Add(accessibilityEdit);
            return edits;
        }

        SyntaxTokenList modifiers;
        SyntaxNode typeNode;
        switch (member)
        {
            case MethodDeclarationSyntax method:
                modifiers = method.Modifiers;
                typeNode = method.ReturnType;
                break;
            case PropertyDeclarationSyntax property:
                modifiers = property.Modifiers;
                typeNode = property.Type;
                break;
            default:
                return edits;
        }

        if (modifiers.Any(t => t.IsKind(SyntaxKind.StaticKeyword)))
        {
            return edits;
        }

        var overrideToken = modifiers.FirstInOrderOrDefault(t => t.IsKind(SyntaxKind.OverrideKeyword));
        var hasOverride = overrideToken.RawKind != 0;
        var hasVirtualOrAbstract = modifiers.Any(t => t.IsKind(SyntaxKind.VirtualKeyword) || t.IsKind(SyntaxKind.AbstractKeyword));
        if (hasOverride)
        {
            edits.Add(hasVirtualOrAbstract ? new TextChange(TextSpan.FromBounds(overrideToken.SpanStart, overrideToken.FullSpan.End), string.Empty) : new TextChange(overrideToken.Span, "virtual"));
        }
        else if (!hasVirtualOrAbstract)
        {
            edits.Add(modifiers.Count > 0 ? new TextChange(new TextSpan(modifiers[^1].Span.End, 0), " virtual") : new TextChange(new TextSpan(typeNode.SpanStart, 0), "virtual "));
        }

        return edits;
    }

    // The edit that makes a private member protected, or null when the member is not private. An explicit interface
    // implementation carries no accessibility modifier but is not private, and "private protected" already reaches derived classes.
    private static TextChange? BuildPrivateToProtectedEdit(MemberDeclarationSyntax member)
    {
        if (member is MethodDeclarationSyntax { ExplicitInterfaceSpecifier: not null } or BasePropertyDeclarationSyntax { ExplicitInterfaceSpecifier: not null })
        {
            return null;
        }

        var modifiers = member.Modifiers;
        if (modifiers.Any(t => t.IsKind(SyntaxKind.PublicKeyword) || t.IsKind(SyntaxKind.ProtectedKeyword) || t.IsKind(SyntaxKind.InternalKeyword)))
        {
            return null;
        }

        var privateToken = modifiers.FirstInOrderOrDefault(t => t.IsKind(SyntaxKind.PrivateKeyword));
        if (privateToken.RawKind != 0)
        {
            return new TextChange(privateToken.Span, "protected");
        }

        // No accessibility written: "protected " goes before the first modifier, or else before the first token after the attributes.
        var next = modifiers.Count > 0 ? modifiers[0]
            : member.AttributeLists.Count > 0 ? member.AttributeLists[^1].GetLastToken().GetNextToken()
            : member.GetFirstToken();
        return new TextChange(new TextSpan(next.SpanStart, 0), "protected ");
    }

    /// <summary>
    /// The full text of a brand-new file holding one public class made of the moved members. There is no original
    /// text to preserve, so the file is written directly: the source file's usings, the source namespace (file-scoped
    /// or block-scoped as in the source), four-space indentation, <paramref name = "eol"/> line endings and a final line break.
    /// </summary>
    public static string BuildNewClassFileText(IReadOnlyList<string> usingLines, string? namespaceName, bool fileScopedNamespace, string className, SourceText sourceText, IReadOnlyList<MemberDeclarationSyntax> members, IReadOnlyList<TextChange> insideMovedMemberEdits, string eol, bool isStatic = false)
    {
        var blockNamespace = namespaceName != null && !fileScopedNamespace;
        var classIndent = blockNamespace ? "    " : string.Empty;
        var memberIndent = classIndent + "    ";
        var sb = new StringBuilder();
        foreach (var usingLine in usingLines)
        {
            sb.Append(usingLine).Append(eol);
        }

        if (usingLines.Count > 0)
        {
            sb.Append(eol);
        }

        if (namespaceName != null)
        {
            if (fileScopedNamespace)
            {
                sb.Append("namespace ").Append(namespaceName).Append(';').Append(eol).Append(eol);
            }
            else
            {
                sb.Append("namespace ").Append(namespaceName).Append(eol).Append('{').Append(eol);
            }
        }

        var blocks = members.Select(m => BuildMovedMemberText(sourceText, m, insideMovedMemberEdits.Where(e => m.FullSpan.Contains(e.Span)).ToList(), GetMemberIndentation(sourceText, m), memberIndent, eol)).ToList();
        sb.Append(classIndent).Append(isStatic ? "public static class " : "public class ").Append(className).Append(eol);
        sb.Append(classIndent).Append('{').Append(eol);
        // A memberless stub gets no line between the braces: the insertion that fills it would otherwise leave that line before the closing brace.
        if (blocks.Count > 0)
        {
            sb.Append(JoinMovedMembers(members, blocks, eol)).Append(eol);
        }

        sb.Append(classIndent).Append('}').Append(eol);
        if (blockNamespace)
        {
            sb.Append('}').Append(eol);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Maps a position in a document's ORIGINAL text to the same position in the text produced by applying
    /// <paramref name = "edits"/>: every edit that ends at or before the position shifts it by its length delta.
    /// Used to report line numbers of rewritten sites against the final text. The position must not lie inside an edit's span.
    /// </summary>
    public static int MapPositionThroughEdits(IEnumerable<TextChange> edits, int position)
    {
        var shift = 0;
        foreach (var edit in edits)
        {
            if (edit.Span.End <= position && edit.Span.Start < position)
            {
                shift += (edit.NewText?.Length ?? 0) - edit.Span.Length;
            }
        }

        return position + shift;
    }

    private static TextChange? ReplaceQualifier(SyntaxNode qualifier, string targetClassName)
    {
        return qualifier.ToString() == targetClassName ? null : new TextChange(qualifier.Span, targetClassName);
    }

    private static bool IsBlankLineStartingAt(SourceText text, int position)
    {
        var line = text.Lines.GetLineFromPosition(position);
        return line.Start == position && line.EndIncludingLineBreak > line.End && string.IsNullOrWhiteSpace(text.ToString(line.Span));
    }

    private static string LeadingWhitespaceOfLine(SourceText text, int position)
    {
        var line = text.Lines.GetLineFromPosition(position);
        var lineText = text.ToString(line.Span);
        var count = 0;
        while (count < lineText.Length && (lineText[count] == ' ' || lineText[count] == '\t'))
        {
            count++;
        }

        return lineText.Substring(0, count);
    }

    /// <summary>
    /// Applies each document's edits to that document's ORIGINAL text (taken from <paramref name = "knownTexts"/> when
    /// already loaded) and returns the new full text keyed by file path. Documents with no edits are omitted.
    /// </summary>
    public static async Task<DocumentChangeSet> MaterializeDocumentEditsAsync(Solution solution, Dictionary<DocumentId, List<TextChange>> editsByDocument, Dictionary<DocumentId, SourceText> knownTexts, CancellationToken cancellationToken) => (await MaterializeDocumentEditsWithAppliedEditsAsync(solution, editsByDocument, knownTexts, cancellationToken)).Texts;

    /// <summary>
    /// The single definition of "apply each document's edits to its ORIGINAL text": returns the new full text keyed by file
    /// path (<c>Texts</c>) together with the exact edits applied to produce each of those texts (<c>AppliedEdits</c>, same
    /// keys, positions in the document's original text). Both dictionaries are built in the same loop, so the recorded edits
    /// can never differ from the ones that made the text. Documents with no edits or no file path are omitted from both.
    /// </summary>
    public static async Task<MaterializedDocumentEdits> MaterializeDocumentEditsWithAppliedEditsAsync(Solution solution, Dictionary<DocumentId, List<TextChange>> editsByDocument, Dictionary<DocumentId, SourceText> knownTexts, CancellationToken cancellationToken)
    {
        var result = new DocumentChangeSet();
        var appliedEdits = new Dictionary<FilePathWrapper, IReadOnlyList<TextChange>>();
        foreach (var (documentId, edits) in editsByDocument)
        {
            var document = solution.GetDocument(documentId);
            if (document?.FilePath == null || edits.Count == 0)
            {
                continue;
            }

            var originalText = knownTexts.TryGetValue(documentId, out var known) ? known : await document.GetTextAsync(cancellationToken);
            result[document.FilePath] = MoveMemberTextEdits.ApplyChanges(originalText, edits);
            appliedEdits[document.FilePath] = edits.ToList();
        }

        return new MaterializedDocumentEdits(result, appliedEdits);
    }
}

/// <summary>The new full text of each edited document, and the edits (positions in the original text) that made it; same keys.</summary>
public sealed record MaterializedDocumentEdits(DocumentChangeSet Texts, Dictionary<FilePathWrapper, IReadOnlyList<TextChange>> AppliedEdits);
