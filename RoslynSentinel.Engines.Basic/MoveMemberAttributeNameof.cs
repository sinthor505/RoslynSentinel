using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Utilities;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// One site a move refuses, as a typed structuredDetail row. <paramref name="SiteText"/> is the source text at the site (the attribute,
/// or the code that raises an event). <paramref name="CorrectedText"/> is the attribute with a type-first argument pair, null when no
/// such text applies. <paramref name="RetryMemberName"/> is the enclosing member that can be added to memberNames so the site moves
/// along with the moved member; null when the site is not inside a movable member.
/// </summary>
public record MoveMemberBlockedSite(string FilePath, int Line, string SiteText, string? CorrectedText, string? RetryMemberName);

/// <summary>What the nameof-in-attribute scan found: the rewrite edits (per document, original spans) and the sites it cannot rewrite.</summary>
public sealed class AttributeNameofScan
{
    private readonly HashSet<(DocumentId Document, int Start)> _handled = new();

    /// <summary>Edits per document, with spans in each document's ORIGINAL text.</summary>
    public Dictionary<DocumentId, List<TextChange>> Edits { get; } = new();

    /// <summary>Attribute nameof sites with no mechanical rewrite.</summary>
    public List<MoveMemberBlockedSite> Refusals { get; } = new();

    /// <summary>True when the reference at <paramref name="span"/> is part of an attribute rewrite (or refusal), so no other edit may touch it.</summary>
    public bool IsHandled(DocumentId documentId, TextSpan span) => _handled.Contains((documentId, span.Start));

    internal void MarkHandled(DocumentId documentId, TextSpan span) => _handled.Add((documentId, span.Start));

    internal void AddEdit(DocumentId documentId, TextChange edit)
    {
        if (!Edits.TryGetValue(documentId, out var edits))
        {
            edits = new List<TextChange>();
            Edits[documentId] = edits;
        }

        if (!edits.Any(e => e.Span == edit.Span))
        {
            edits.Add(edit);
        }
    }
}

/// <summary>
/// nameof(X) in an attribute argument, where X is a moved static member: [TestCaseSource(nameof(X))] and [ValueSource(nameof(X))] (NUnit,
/// one string argument) are rewritten to <c>(typeof(Dest), nameof(Dest.X))</c>, the form NUnit resolves against another type. Any other
/// attribute is refused with the corrected text and the member to move along. One helper for the static route and the
/// static-class conversion route.
/// </summary>
internal static class MoveMemberAttributeNameof
{
    private static readonly HashSet<string> RewrittenAttributeNames = new(StringComparer.Ordinal) { "TestCaseSource", "TestCaseSourceAttribute", "ValueSource", "ValueSourceAttribute" };

    /// <summary>The innermost <c>nameof(...)</c> invocation whose argument list contains <paramref name="span"/>, or null when the span is not inside a nameof.</summary>
    internal static InvocationExpressionSyntax? FindEnclosingNameof(SyntaxNode root, TextSpan span) =>
        root.FindNode(span, findInsideTrivia: false, getInnermostNodeForTie: true).AncestorsAndSelf().OfType<InvocationExpressionSyntax>()
            .FirstInOrderOrDefault(i => i.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" } && i.ArgumentList.Span.Contains(span));

    /// <summary>
    /// Scans the references of the moved symbols for nameof inside an attribute argument. A site inside a moved member is left alone (the
    /// members travel together, so the bare name still resolves). <paramref name="qualifiedTargetName"/> is written in full so the result
    /// compiles in any document.
    /// </summary>
    internal static async Task<AttributeNameofScan> ScanAsync(Solution solution, DocumentId sourceDocumentId, IReadOnlyList<MemberDeclarationSyntax> membersToMove, IEnumerable<ISymbol> memberSymbols, string qualifiedTargetName, CancellationToken cancellationToken)
    {
        var movedSpans = membersToMove.Select(m => m.FullSpan).ToList();
        var scan = new AttributeNameofScan();
        await foreach (var (location, root) in InstanceMoveCrefEdits.EnumerateReferenceLocationsAsync(solution, memberSymbols, cancellationToken))
        {
            var span = location.Location.SourceSpan;
            var nameofInvocation = FindEnclosingNameof(root, span);
            var argument = nameofInvocation?.Ancestors().OfType<AttributeArgumentSyntax>().FirstInOrderOrDefault();
            if (nameofInvocation == null || argument == null)
            {
                continue;
            }

            var document = location.Document;
            if (document.Id == sourceDocumentId && movedSpans.Any(s => s.Contains(span)))
            {
                continue;
            }

            var memberName = root.SyntaxTree.GetText(cancellationToken).ToString(span);
            var rewritten = $"typeof({qualifiedTargetName}), nameof({qualifiedTargetName}.{memberName})";
            var attribute = argument.Parent?.Parent as AttributeSyntax;
            scan.MarkHandled(document.Id, span);
            if (attribute is { ArgumentList.Arguments.Count: 1 } && argument.NameEquals == null && argument.NameColon == null && argument.Expression == nameofInvocation && IsRewrittenAttribute(attribute))
            {
                scan.AddEdit(document.Id, new TextChange(argument.Span, rewritten));
                continue;
            }

            var enclosing = nameofInvocation.Ancestors().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault();
            var retryName = enclosing is BaseTypeDeclarationSyntax or null ? null : MoveMemberStaticness.Names(enclosing)[0];
            var siteText = attribute?.ToString() ?? argument.ToString();
            var corrected = attribute == null ? null : "[" + siteText.Replace(nameofInvocation.ToString(), rewritten) + "]";
            scan.Refusals.Add(new MoveMemberBlockedSite(document.FilePath!, location.Location.GetLineSpan().StartLinePosition.Line + 1, "[" + siteText + "]", corrected, retryName));
        }

        return scan;
    }

    private static bool IsRewrittenAttribute(AttributeSyntax attribute)
    {
        var name = attribute.Name is QualifiedNameSyntax qualified ? qualified.Right.Identifier.Text : (attribute.Name as SimpleNameSyntax)?.Identifier.Text;
        return name != null && RewrittenAttributeNames.Contains(name);
    }

    /// <summary>Throws the refusal for the sites <see cref="ScanAsync"/> could not rewrite; does nothing when there are none. Nothing has been written when it throws.</summary>
    internal static void RequireNoRefusals(AttributeNameofScan scan, string qualifiedTargetName)
    {
        if (scan.Refusals.Count == 0)
        {
            return;
        }

        var sites = string.Join("; ", scan.Refusals.Select(s => $"{s.FilePath}:{s.Line} {s.SiteText}" + (s.CorrectedText == null ? string.Empty : $" -> {s.CorrectedText}")));
        var along = scan.Refusals.Where(s => s.RetryMemberName != null).Select(s => $"'{s.RetryMemberName}'").Distinct().ToList();
        var alongOption = along.Count == scan.Refusals.Select(s => s.RetryMemberName).Distinct().Count() && scan.Refusals.All(s => s.RetryMemberName != null)
            ? $" Option: add the attributed member(s) {string.Join(", ", along)} to memberNames, so the attribute moves with the member and its bare nameof still resolves."
            : " At least one site sits on a type, which cannot move along with the members: that attribute has to be edited by hand.";
        throw new TargetIneligibleException($"Cannot move to '{qualifiedTargetName}': {scan.Refusals.Count} attribute argument(s) use nameof on a moved member and MoveMember rewrites that only for [TestCaseSource] and [ValueSource] with one string argument. A '{qualifiedTargetName}'-qualified nameof compiles but the attribute then looks the member up on its own type. Sites (corrected text where the attribute takes a type first): {sites}.{alongOption} Nothing was written.")
        {
            StructuredDetail = scan.Refusals.Cast<object>().ToList(),
        };
    }
}
