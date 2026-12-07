using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Parse guards for member snippets: parsing, splitting and describing the declarations a caller supplies.
/// </summary>
internal static class MemberSnippetParser
{
    /// <summary>
    /// Reports a closing brace with no opening brace in <paramref name="source"/> (typically the closing brace of the enclosing
    /// type pasted after the member), or null. Braces inside string and char literals and comments are ignored. A stray brace
    /// makes the parse report a generic "not a valid member declaration"; naming it tells the caller what to remove.
    /// Eval run 20261112-151531-550 T32.
    /// </summary>
    internal static string? DetectUnbalancedClosingBrace(string source)
    {
        var depth = 0;
        var i = 0;
        while (i < source.Length)
        {
            var c = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                while (i < source.Length && source[i] != '\n')
                {
                    i++;
                }
            }
            else if (c == '/' && next == '*')
            {
                var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 2;
            }
            else if (c == '"')
            {
                var quotes = 1;
                while (i + quotes < source.Length && source[i + quotes] == '"')
                {
                    quotes++;
                }

                if (quotes >= 3)
                {
                    // Raw string literal: ends at a run of the same number of quotes.
                    var end = source.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
                    i = end < 0 ? source.Length : end + quotes;
                }
                else
                {
                    var verbatim = (i >= 1 && source[i - 1] == '@') || (i >= 2 && source[i - 1] == '$' && source[i - 2] == '@');
                    i++;
                    while (i < source.Length)
                    {
                        if (verbatim && source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"')
                        {
                            i += 2;
                        }
                        else if (!verbatim && source[i] == '\\')
                        {
                            i += 2;
                        }
                        else if (source[i] == '"')
                        {
                            i++;
                            break;
                        }
                        else if (!verbatim && source[i] == '\n')
                        {
                            break;
                        }
                        else
                        {
                            i++;
                        }
                    }
                }
            }
            else if (c == '\'')
            {
                i++;
                while (i < source.Length && source[i] != '\n')
                {
                    if (source[i] == '\\')
                    {
                        i += 2;
                    }
                    else if (source[i] == '\'')
                    {
                        i++;
                        break;
                    }
                    else
                    {
                        i++;
                    }
                }
            }
            else
            {
                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}' && --depth < 0)
                {
                    return "newMemberSource has an extra or unbalanced '}'. Remove the closing brace of the enclosing type (or any other '}' with no matching '{') and send only the member's own declaration.";
                }

                i++;
            }
        }

        return null;
    }

    /// <summary>
    /// SyntaxFactory.ParseMemberDeclaration parses only the FIRST declaration in a multi-declaration
    /// string and silently discards the rest - it does not throw and the returned node's FullSpan
    /// covers the whole input (the unconsumed text is folded in as SkippedTokensTrivia, not left as
    /// unconsumed suffix), so comparing span lengths against the input length can never detect this.
    /// The one reliable signal is ContainsDiagnostics: a second declaration's leading token (e.g.
    /// "private") is unexpected inside the first declaration's grammar and is reported as CS1073
    /// ("Unexpected token"). See blocking_error_member_addmember_silent_partial_write.md and
    /// blocking_error_member_addmember_silently_drops_second_declaration.md.
    /// </summary>
    internal static string? DetectTrailingUnparsedDeclaration(string source, MemberDeclarationSyntax parsed)
    {
        if (!parsed.ContainsDiagnostics)
        {
            return null;
        }

        if (DetectUnbalancedClosingBrace(source) is { } braceIssue)
        {
            return braceIssue;
        }

        // Reconstructing preview text from SkippedTokensTrivia loses the original inter-token
        // whitespace (each skipped token's own trivia isn't preserved the same way), so locate the
        // skipped region's offset in the original source string instead and slice from there -
        // that keeps the preview readable instead of "privatereadonlyint_b;...".
        var firstSkippedTokenStart = parsed.DescendantTrivia(descendIntoTrivia: true)
            .Where(t => t.IsKind(SyntaxKind.SkippedTokensTrivia))
            .SelectMany(t => t.GetStructure()!.DescendantTokens())
            .Select(tok => (int?)tok.SpanStart)
            .FirstOrDefault();

        var trailingPreview = firstSkippedTokenStart is int offset && offset < source.Length
            ? source[offset..].Trim()
            : string.Empty;

        var extraDeclaration = trailingPreview.Length > 0 ? SyntaxFactory.ParseMemberDeclaration(trailingPreview) : null;
        return extraDeclaration != null
            ? $"The source contains more than one declaration; only the first ({parsed.Kind()}) would be used and the rest silently dropped. Split into separate calls, one declaration per call. First dropped declaration starts with: \"{trailingPreview[..Math.Min(80, trailingPreview.Length)]}\"."
            : $"The source does not parse as a single valid declaration ({parsed.Kind()}, with parse errors): {string.Join("; ", parsed.GetDiagnostics().Select(d => d.GetMessage()))}";
    }

    internal static string DescribeParsedMember(MemberDeclarationSyntax member)
    {
        var kind = member.Kind().ToString().Replace("Declaration", string.Empty);
        var names = member switch
        {
            BaseTypeDeclarationSyntax type => new[] { type.Identifier.Text },
            MethodDeclarationSyntax method => new[] { method.Identifier.Text },
            ConstructorDeclarationSyntax ctor => new[] { ctor.Identifier.Text },
            PropertyDeclarationSyntax property => new[] { property.Identifier.Text },
            EventDeclarationSyntax evt => new[] { evt.Identifier.Text },
            FieldDeclarationSyntax field => field.Declaration.Variables.Select(v => v.Identifier.Text).ToArray(),
            EventFieldDeclarationSyntax eventField => eventField.Declaration.Variables.Select(v => v.Identifier.Text).ToArray(),
            _ => Array.Empty<string>()
        };

        return names.Length == 0
            ? kind
            : $"{kind} '{string.Join("', '", names)}'";
    }

    /// <summary>Parses source inside the probe class wrapper; returns false unless it holds exactly one class declaration.</summary>
    private static bool TryParseProbe(string source, out CompilationUnitSyntax probe, out ClassDeclarationSyntax probeClass)
    {
        probe = SyntaxFactory.ParseCompilationUnit("class __SentinelMemberCountProbe__\n{\n" + source + "\n}\n");
        if (probe.Members.Count == 1 && probe.Members[0] is ClassDeclarationSyntax c)
        {
            probeClass = c;
            return true;
        }

        probeClass = null!;
        return false;
    }

    /// <summary>
    /// Counts the member declarations in source (0 included), or returns null when source is not a member list
    /// (the probe fails or holds an IncompleteMemberSyntax). Deliberately has no ContainsDiagnostics check: this
    /// is the predicate DetectMultipleMemberDeclarations and the rejected-content classifier share.
    /// </summary>
    internal static int? CountCompleteMembers(string source)
    {
        if (!TryParseProbe(source, out _, out var probeClass) || probeClass.Members.Any(m => m is IncompleteMemberSyntax))
        {
            return null;
        }

        return probeClass.Members.Count;
    }

    /// <summary>
    /// Detects a newMemberSource that holds 2+ complete member declarations and returns a specific,
    /// recovery-oriented message (count, each member's kind+name, and the per-operation fix), or null
    /// when the source is not a multi-member block. Needed because the single-member parse
    /// (SyntaxFactory.ParseMemberDeclaration) only sees the first declaration: for replace, the
    /// trailing declarations surfaced as a generic "not a valid member declaration" error that sent
    /// agents off rewriting a perfectly valid member instead of splitting the call. The source is
    /// parsed as the body of a throwaway class so every declaration is counted; any
    /// IncompleteMemberSyntax (a statement or body fragment, not a member) makes this return null so
    /// those inputs keep their existing "not a valid member" diagnosis.
    /// </summary>
    /// <param name="source">The caller-supplied newMemberSource.</param>
    /// <param name="operation">"replace" or "addMember" - selects the recovery advice. "replace" is the live rejection for multi-declaration source. "addMember" now serves only the AddFieldAsync / AddPropertyAsync single-declaration guard (RequireSingleDeclaration); the member add and insert paths batch through AddMembersAsync and no longer call it.</param>
    /// <param name="targetMemberName">replace only: the member being replaced.</param>
    // TODO: drop the operation parameter of DetectMultipleMemberDeclarations once the typed callers move to AddMembersAsync
    internal static string? DetectMultipleMemberDeclarations(string source, string operation, string? targetMemberName = null)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        if (!TryParseProbe(source, out _, out var probeClass))
        {
            return null;
        }

        var members = probeClass.Members;
        if (members.Count < 2 || members.Any(m => m is IncompleteMemberSyntax))
        {
            return null;
        }

        var described = string.Join(", ", members.Select(DescribeParsedMember));
        if (operation == "replace")
        {
            var target = string.IsNullOrEmpty(targetMemberName) ? "the target member" : $"'{targetMemberName}'";
            return $"newMemberSource contains {members.Count} member declarations ({described}), but replace takes exactly one member - the single declaration that replaces {target}. " +
                $"Recovery: call {ToolCallHint.Call("Member", ("operation", "replace"))} once per existing member you want to replace, passing just that member's full declaration, " +
                $"and call {ToolCallHint.Call("Member", ("operation", "addMember"), ("containerName", "<ContainerName>"), ("insertAfterMemberName", "<MemberName>"))} once for each member that is new.";
        }

        return $"newMemberSource contains {members.Count} member declarations ({described}), but {operation} takes exactly one member per call. " +
            $"Recovery: call {ToolCallHint.Call("Member", ("operation", operation))} once per member, passing one full declaration each time; to keep them in order, make each call after the first as {ToolCallHint.Call("Member", ("operation", operation), ("insertAfterMemberName", "<previous member's name>"))}.";
    }

    /// <summary>Splits newMemberSource into its member declarations, or null when it is not a clean member list.</summary>
    internal static IReadOnlyList<MemberDeclarationSyntax>? TrySplitMemberDeclarations(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        if (!TryParseProbe(source, out var probe, out var probeClass) || probe.ContainsDiagnostics)
        {
            return null;
        }

        var members = probeClass.Members;
        if (members.Count < 2 || members.Any(m => m is IncompleteMemberSyntax))
        {
            return null;
        }

        // Blank lines between declarations are the next member's leading trivia in the probe; the insertion
        // step adds its own separator, so the leading run of blank lines and whitespace is dropped here.
        return members.Select(StripLeadingBlankLines).ToArray();

        static MemberDeclarationSyntax StripLeadingBlankLines(MemberDeclarationSyntax member)
        {
            var trivia = member.GetLeadingTrivia();
            var skip = 0;
            while (skip < trivia.Count && (trivia[skip].IsKind(SyntaxKind.EndOfLineTrivia) || trivia[skip].IsKind(SyntaxKind.WhitespaceTrivia)))
            {
                skip++;
            }

            return member.WithLeadingTrivia(SyntaxFactory.TriviaList(trivia.Skip(skip)));
        }
    }

    /// <summary>Parses newMemberSource into one or more member declarations, throwing unparsableMessage when it is not a member list.</summary>
    internal static IReadOnlyList<MemberDeclarationSyntax> ParseNewMemberDeclarations(string newMemberSource, string unparsableMessage = "Failed to parse new member.")
    {
        var split = TrySplitMemberDeclarations(newMemberSource);
        if (split != null)
        {
            return split;
        }

        if (TryParseProbe(newMemberSource, out var probe, out var probeClass) && probeClass.Members.Count >= 2 && !probeClass.Members.Any(m => m is IncompleteMemberSyntax))
        {
            var probeMembers = probeClass.Members;
            var braceIssue = DetectUnbalancedClosingBrace(newMemberSource);
            if (braceIssue != null)
            {
                throw new ToolInvalidArgumentException(braceIssue);
            }

            for (var i = 0; i < probeMembers.Count; i++)
            {
                if (!probeMembers[i].ContainsDiagnostics)
                {
                    continue;
                }

                var memberError = probeMembers[i].GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.GetMessage() ?? "malformed declaration";
                throw new ToolInvalidArgumentException($"newMemberSource holds {probeMembers.Count} member declarations; declaration {i + 1} ({DescribeParsedMember(probeMembers[i])}) does not parse: {memberError}. The declarations are applied together or not at all.");
            }

            var listError = probe.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.GetMessage() ?? "malformed declaration";
            throw new ToolInvalidArgumentException($"newMemberSource holds {probeMembers.Count} member declarations but does not parse as a list: {listError}. The declarations are applied together or not at all.");
        }

        var parsed = SyntaxFactory.ParseMemberDeclaration(newMemberSource);
        if (parsed == null)
        {
            throw new ToolInvalidArgumentException(unparsableMessage);
        }

        if (DetectTrailingUnparsedDeclaration(newMemberSource, parsed) is { } issue)
        {
            throw new ToolInvalidArgumentException($"newMemberSource is invalid: {issue}");
        }

        return new[] { parsed };
    }

    /// <summary>Describes the added members for a multi-member add result.</summary>
    internal static string DescribeAddedMembers(IReadOnlyList<MemberDeclarationSyntax> members)
    {
        if (members.Count == 1)
        {
            return DescribeParsedMember(members[0]);
        }

        return $"{members.Count} members: {string.Join(", ", members.Select(DescribeParsedMember))}";
    }

    /// <summary>
    /// Splits newMemberSource into its member declarations (one or more) and guards each one: a stray '}', an incomplete member
    /// (a statement or body fragment) or any declaration with parse errors throws a ToolInvalidArgumentException, so the declarations
    /// are applied together or not at all. Wraps the probe-class parse of <see cref="DetectMultipleMemberDeclarations"/>.
    /// </summary>
    internal static IReadOnlyList<MemberDeclarationSyntax> SplitMemberDeclarations(string source)
    {
        if (DetectUnbalancedClosingBrace(source) is { } braceIssue)
        {
            throw new ToolInvalidArgumentException(braceIssue);
        }

        var declarations = ParseNewMemberDeclarations(source, "newMemberSource is not a valid member declaration. Provide each full member (signature + body, e.g. 'private decimal Foo() { ... }'), not just a statement or method body fragment.");
        for (var i = 0; i < declarations.Count; i++)
        {
            if (declarations[i] is IncompleteMemberSyntax || declarations[i].ContainsDiagnostics)
            {
                var error = declarations[i].GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.GetMessage() ?? "incomplete member";
                throw new ToolInvalidArgumentException($"newMemberSource holds {declarations.Count} member declaration(s); declaration {i + 1} does not parse as a full member: {error}. The declarations are applied together or not at all.");
            }
        }

        return declarations;
    }
}
