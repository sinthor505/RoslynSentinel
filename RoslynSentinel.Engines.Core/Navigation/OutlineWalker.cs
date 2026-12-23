using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>Syntax-tree walk that produces the outline entries shared by GetFileOutline and ListAll.</summary>
public static class OutlineWalker
{

    /// <summary>docCommentId (N:Full.Qualified.Name) for a namespace declaration node, or null for any other node. The full name is the dotted names of the node and every enclosing namespace declaration, outermost first (so a nested `namespace B` in `namespace A` is N:A.B); a `global::` prefix is dropped.</summary>
    public static string? NamespaceDocCommentId(SyntaxNode node)
    {
        if (node is not BaseNamespaceDeclarationSyntax)
        {
            return null;
        }

        var parts = new List<string>();
        foreach (var declaration in node.AncestorsAndSelf().OfType<BaseNamespaceDeclarationSyntax>())
        {
            var written = string.Concat(declaration.Name.ToString().Where(c => !char.IsWhiteSpace(c)));
            if (written.StartsWith("global::", StringComparison.Ordinal))
            {
                written = written.Substring("global::".Length);
            }

            parts.Add(written);
        }

        parts.Reverse();
        return "N:" + string.Join(".", parts);
    }

    /// <summary>Walks the outline declarations and also yields the declaring syntax node of each item -> lets ListAll derive node-based data (e.g. a namespace's full docCommentId) without widening <see cref="OutlineItem"/>, which GetFileOutline serializes.</summary>
    /// <param name="root">The syntax root to walk.</param>
    /// <param name="includePositionalRecordProperties">When true, a positional record parameter that synthesizes a property is a property row (ListAll). GetFileOutline leaves it off.</param>
    public static List<OutlineDeclaration> ExtractDeclarations(SyntaxNode root, bool includePositionalRecordProperties = false)
    {
        var positional = includePositionalRecordProperties
            ? SyntaxTargetResolver.FindPositionalRecordParameters(root, _ => true).ToHashSet()
            : [];
        var items = new List<OutlineDeclaration>();
        foreach (var node in root.DescendantNodes())
        {
            string? kind = null;
            string? name = null;
            string? container = null;
            switch (node)
            {
                case BaseNamespaceDeclarationSyntax ns:
                    kind = OutlineKinds.Namespace;
                    name = ns.Name.ToString();
                    break;
                case ClassDeclarationSyntax cls:
                    kind = OutlineKinds.Class;
                    name = cls.Identifier.Text;
                    container = (cls.Parent as BaseNamespaceDeclarationSyntax)?.Name.ToString() ?? (cls.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case InterfaceDeclarationSyntax iface:
                    kind = OutlineKinds.Interface;
                    name = iface.Identifier.Text;
                    container = (iface.Parent as BaseNamespaceDeclarationSyntax)?.Name.ToString() ?? (iface.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case MethodDeclarationSyntax method:
                    kind = OutlineKinds.Method;
                    name = method.Identifier.Text;
                    container = (method.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case PropertyDeclarationSyntax prop:
                    kind = OutlineKinds.Property;
                    name = prop.Identifier.Text;
                    container = (prop.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                // Struct/record/enum, and enum members, constructors, and fields were never
                // covered here -> a file containing only these (e.g. a pure enum file) produced
                // an outline with nothing but a "namespace" entry, silently implying the file had
                // no commentable/editable members at all. Confirmed live: an agent asked to add
                // summary comments to every member skipped OrderStatus.cs's enum entirely because
                // GetFileOutlineTool gave no indication OrderStatus existed, then SummaryCommentTool also
                // failed once the agent tried it anyway (separate gap, see GetMemberName).
                case StructDeclarationSyntax @struct:
                    kind = OutlineKinds.Struct;
                    name = @struct.Identifier.Text;
                    container = (@struct.Parent as BaseNamespaceDeclarationSyntax)?.Name.ToString() ?? (@struct.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case RecordDeclarationSyntax record:
                    kind = OutlineKinds.Record;
                    name = record.Identifier.Text;
                    container = (record.Parent as BaseNamespaceDeclarationSyntax)?.Name.ToString() ?? (record.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case EnumDeclarationSyntax @enum:
                    kind = OutlineKinds.Enum;
                    name = @enum.Identifier.Text;
                    container = (@enum.Parent as BaseNamespaceDeclarationSyntax)?.Name.ToString() ?? (@enum.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case EnumMemberDeclarationSyntax enumMember:
                    kind = OutlineKinds.EnumMember;
                    // The type is part of the name so the model never retypes the member alone.
                    var parentEnum = enumMember.Parent as EnumDeclarationSyntax;
                    name = parentEnum is null
                        ? enumMember.Identifier.Text
                        : $"{parentEnum.Identifier.Text}.{enumMember.Identifier.Text}";
                    container = parentEnum?.Identifier.Text;
                    break;
                case ConstructorDeclarationSyntax ctor:
                    kind = OutlineKinds.Constructor;
                    name = ctor.Identifier.Text;
                    container = (ctor.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case ParameterSyntax parameter when positional.Contains(parameter):
                    kind = OutlineKinds.Property;
                    name = parameter.Identifier.Text;
                    container = (parameter.Parent?.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case FieldDeclarationSyntax field:
                    kind = OutlineKinds.Field;
                    name = field.Declaration.Variables.FirstOrDefault()?.Identifier.Text;
                    container = (field.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case EventDeclarationSyntax @event:
                    kind = OutlineKinds.Event;
                    name = @event.Identifier.Text;
                    container = (@event.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case EventFieldDeclarationSyntax eventField:
                    kind = OutlineKinds.Event;
                    name = eventField.Declaration.Variables.FirstOrDefault()?.Identifier.Text;
                    container = (eventField.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case IndexerDeclarationSyntax indexer:
                    kind = OutlineKinds.Indexer;
                    name = "this";
                    container = (indexer.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case OperatorDeclarationSyntax op:
                    kind = OutlineKinds.Operator;
                    name = "operator " + op.OperatorToken.Text;
                    container = (op.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case ConversionOperatorDeclarationSyntax conversion:
                    kind = OutlineKinds.Conversion;
                    name = $"{conversion.ImplicitOrExplicitKeyword.Text} operator {conversion.Type}";
                    container = (conversion.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case DestructorDeclarationSyntax destructor:
                    kind = OutlineKinds.Destructor;
                    name = "~" + destructor.Identifier.Text;
                    container = (destructor.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
                case DelegateDeclarationSyntax @delegate:
                    kind = OutlineKinds.Delegate;
                    name = @delegate.Identifier.Text;
                    container = (@delegate.Parent as BaseNamespaceDeclarationSyntax)?.Name.ToString() ?? (@delegate.Parent as TypeDeclarationSyntax)?.Identifier.Text;
                    break;
            }

            if (kind == null || name == null)
            {
                continue;
            }

            var span = node.GetLocation().GetLineSpan();
            items.Add(new OutlineDeclaration(new OutlineItem(Kind: kind, Name: name, Container: container, StartLine: span.StartLinePosition.Line + 1, EndLine: span.EndLinePosition.Line + 1), node));
        }

        return AnnotateOverloads(items, root.SyntaxTree.GetText());
    }

    /// <summary>Signature text for a method or constructor row (used to tell overloads apart in outline output).</summary>
    public static string BuildSignature(BaseMethodDeclarationSyntax declaration)
    {
        var name = declaration switch
        {
            MethodDeclarationSyntax method => method.Identifier.Text,
            ConstructorDeclarationSyntax ctor => ctor.Identifier.Text,
            OperatorDeclarationSyntax op => "operator " + op.OperatorToken.Text,
            ConversionOperatorDeclarationSyntax conversion => $"{conversion.ImplicitOrExplicitKeyword.Text} operator {conversion.Type}",
            _ => "?",
        };
        var typeParameters = declaration is MethodDeclarationSyntax generic && generic.TypeParameterList is not null
            ? "<" + string.Join(", ", generic.TypeParameterList.Parameters.Select(p => p.Identifier.Text)) + ">"
            : string.Empty;
        return name + typeParameters + "(" + ParameterTypes(declaration.ParameterList) + ")";
    }

    /// <summary>Signature text for an indexer row, for example <c>this[int, string]</c>.</summary>
    public static string BuildSignature(IndexerDeclarationSyntax declaration) => "this[" + ParameterTypes(declaration.ParameterList) + "]";

    private static string ParameterTypes(BaseParameterListSyntax list) => string.Join(", ", list.Parameters.Select(p =>
    {
        var prefix = string.Concat(p.Modifiers
            .Where(m => m.IsKind(SyntaxKind.RefKeyword) || m.IsKind(SyntaxKind.OutKeyword) || m.IsKind(SyntaxKind.InKeyword)
                || m.IsKind(SyntaxKind.ParamsKeyword) || m.IsKind(SyntaxKind.ThisKeyword) || m.IsKind(SyntaxKind.ScopedKeyword))
            .Select(m => m.Text + " "));
        var type = Regex.Replace(p.Type?.ToString() ?? string.Empty, @"\s+", " ").Trim();
        return prefix + type;
    }));

    /// <summary>Source line near an overloaded method or constructor declaration used as a disambiguating snippet, or null when none is available.</summary>
    public static string? PickContextSnippet(BaseMethodDeclarationSyntax declaration, SourceText text)
        => PickContextSnippet(declaration, declaration.AttributeLists, declaration.ParameterList.CloseParenToken.Span.End, text);

    /// <summary>Source line near an overloaded indexer declaration used as a disambiguating snippet, or null when none is available.</summary>
    public static string? PickContextSnippet(IndexerDeclarationSyntax declaration, SourceText text)
        => PickContextSnippet(declaration, declaration.AttributeLists, declaration.ParameterList.CloseBracketToken.Span.End, text);

    private static string? PickContextSnippet(MemberDeclarationSyntax declaration, SyntaxList<AttributeListSyntax> attributeLists, int endPos, SourceText text)
    {
        var startPos = attributeLists.Count > 0
            ? attributeLists.Last().GetLastToken().GetNextToken().SpanStart
            : declaration.SpanStart;
        var lastPos = Math.Min(endPos, text.Length - 1);
        var firstLine = text.Lines.GetLineFromPosition(startPos).LineNumber;
        var lastLine = text.Lines.GetLineFromPosition(lastPos).LineNumber;
        var candidates = Enumerable.Range(firstLine, lastLine - firstLine + 1)
            .Select(i => text.Lines[i].ToString().Trim())
            .Where(line => line.Length > 0)
            .OrderBy(line => line.Length)
            .Distinct()
            .ToList();
        foreach (var candidate in candidates)
        {
            var result = SnippetLookup.Resolve(text, candidate, null, null);
            if (result.Outcome != SnippetMatchOutcome.Matched)
            {
                continue;
            }

            var match = result.Matches.ExactlyOne();
            if (match.Start >= declaration.Span.Start && match.Start < declaration.Span.End)
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Sets Signature and ContextSnippet on overloaded method, constructor, operator, conversion and indexer entries; other entries pass through unchanged.</summary>
    internal static List<OutlineDeclaration> AnnotateOverloads(List<OutlineDeclaration> entries, SourceText text)
    {
        var overloadNodes = entries
            .Where(e => e.Node is MethodDeclarationSyntax or ConstructorDeclarationSyntax or OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax or IndexerDeclarationSyntax)
            .GroupBy(e => (e.Item.Kind, e.Item.Name, e.Node.Parent))
            .Where(g => g.Count() > 1)
            .SelectMany(g => g)
            .Select(e => e.Node)
            .ToHashSet();
        return entries.Select(entry => overloadNodes.Contains(entry.Node)
            ? new OutlineDeclaration(
                entry.Item with
                {
                    Signature = entry.Node is IndexerDeclarationSyntax indexer ? BuildSignature(indexer) : BuildSignature((BaseMethodDeclarationSyntax)entry.Node),
                    ContextSnippet = entry.Node is IndexerDeclarationSyntax indexerNode ? PickContextSnippet(indexerNode, text) : PickContextSnippet((BaseMethodDeclarationSyntax)entry.Node, text),
                },
                entry.Node)
            : entry).ToList();
    }
}
