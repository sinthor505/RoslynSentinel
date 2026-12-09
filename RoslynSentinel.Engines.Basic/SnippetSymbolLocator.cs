using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Resolves the symbol a contextSnippet points at. The Roslyn-bound successor of
/// the removed legacy ContextHelper symbol locator (slice 4b of the whitespace-tolerance proposal): the text lookup goes
/// through <see cref="SnippetLookup"/> (the loosest tier, case-insensitive, never a best-guess near-match, failures list
/// the file's candidates) instead of the legacy tolerant helpers.
/// </summary>
public static class SnippetSymbolLocator
{
    private const int MaxListedDeclarations = 10;

    /// <summary>
    /// Gets the ISymbol the contextSnippet names. When the matched span contains the name of a member-level declaration (type,
    /// delegate, method, constructor, operator, indexer, property, field, event, enum member, or a record positional parameter,
    /// mapped to its property), that declaration is the result, never a type referenced next to it. A snippet that declares
    /// nothing (a usage, a local statement) resolves at the snippet start: the node's own declared symbol, otherwise the symbol
    /// the node references. Returns null when the document has no syntax tree or semantic model, or when nothing at the
    /// position has a symbol.
    /// </summary>
    /// <remarks>
    /// Deliberately does NOT walk up <c>AncestorsAndSelf()</c> looking for the first ancestor with a declared symbol
    /// (that silently resolves a plain reference such as <c>_x = x;</c> to its enclosing constructor). A declaration nested
    /// inside another declared in the same span (a type's members, a record's parameters) does not count as a second one.
    /// </remarks>
    /// <exception cref="ToolNotFoundException">The snippet matches nothing, or lineBefore/lineAfter is malformed; the message lists the file's closest candidates.</exception>
    /// <exception cref="ToolAmbiguousMatchException">The snippet matches several places, or declares several sibling members.</exception>
    public static async Task<ISymbol?> FindSymbolAtSnippetAsync(
        Document document, string contextSnippet,
        string? lineBefore = null, string? lineAfter = null,
        CancellationToken cancellationToken = default)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        var text = await document.GetTextAsync(cancellationToken);
        if (root == null || model == null)
        {
            return null;
        }

        var match = SnippetLookup.ResolveOrThrow(text, contextSnippet, lineBefore, lineAfter);
        var declared = Outermost(DeclaredInSpan(root, new TextSpan(match.Start, match.Length)));
        if (declared.Count > 1)
        {
            throw SeveralDeclarations(document, text, declared);
        }

        if (declared.Count == 1)
        {
            return MapRecordParameterToProperty(model.GetDeclaredSymbol(declared[0].Node, cancellationToken));
        }

        return ResolveAtStart(document, root, model, text, match.Start, cancellationToken);
    }

    /// <summary>
    /// Resolves the symbol at the contextSnippet like the overload above, but accepts it only when its name matches
    /// expectedName (compared on the last dotted segment of expectedName; a constructor matches on its containing
    /// type's name) and, when containingType is given, only when that type declares it. A declaration in the span with that
    /// name wins; otherwise the symbol at the snippet start, otherwise (for example snippet <c>void Target();</c> resolving to
    /// System.Void) the enclosing declaration whose header contains the position. Returns null when nothing matches; never
    /// returns a symbol that differs from what was asked.
    /// </summary>
    /// <exception cref="ToolAmbiguousMatchException">The snippet matches several places, or declares several matching members.</exception>
    public static async Task<ISymbol?> FindSymbolAtSnippetAsync(
        Document document, string contextSnippet, string expectedName,
        string? lineBefore, string? lineAfter, CancellationToken cancellationToken, string? containingType = null)
    {
        var segment = expectedName.Split('.')[^1];

        bool Matches(ISymbol? symbol) =>
            symbol != null
            && (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } ctor
                ? ctor.ContainingType?.Name == segment
                : symbol.Name == segment)
            && (string.IsNullOrWhiteSpace(containingType)
                || SyntaxTargetResolver.ContainingTypeMatches(symbol.ContainingType?.Name, containingType));

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        var text = await document.GetTextAsync(cancellationToken);
        if (root == null || model == null)
        {
            return null;
        }

        var match = SnippetLookup.ResolveOrThrow(text, contextSnippet, lineBefore, lineAfter);
        var declared = Outermost(DeclaredInSpan(root, new TextSpan(match.Start, match.Length))
            .Where(d => Matches(MapRecordParameterToProperty(model.GetDeclaredSymbol(d.Node, cancellationToken))))
            .ToList());
        if (declared.Count > 1)
        {
            throw SeveralDeclarations(document, text, declared);
        }

        if (declared.Count == 1)
        {
            return MapRecordParameterToProperty(model.GetDeclaredSymbol(declared[0].Node, cancellationToken));
        }

        var pos = SkipLeadingWhitespace(text, match.Start);
        var node = root.FindNode(new TextSpan(pos, 0));
        if (node is not BaseFieldDeclarationSyntax)
        {
            var resolved = ResolveAtStart(document, root, model, text, match.Start, cancellationToken);
            if (Matches(resolved))
            {
                return resolved;
            }
        }

        foreach (var declaration in FindHeaderDeclarations(node, pos))
        {
            var candidates = declaration is BaseFieldDeclarationSyntax field
                ? field.Declaration.Variables.Select(v => model.GetDeclaredSymbol(v, cancellationToken))
                : [model.GetDeclaredSymbol(declaration, cancellationToken)];

            var hit = candidates.Select(MapRecordParameterToProperty).Where(Matches).Take(2).ToList();
            if (hit.Count == 1)
            {
                return hit[0];
            }
        }

        return null;
    }

    /// <summary>
    /// The name of the type that declares or encloses the use of <paramref name="name"/> inside the contextSnippet match, or
    /// null when that is not one determined type (the snippet does not match one place, does not contain the name, the name is
    /// outside every type, or its occurrences sit in different types). For the name of a type itself, the enclosing type is
    /// meant, not the type.
    /// </summary>
    public static async Task<string?> FindEnclosingTypeNameAsync(
        Document document, string contextSnippet, string name,
        string? lineBefore = null, string? lineAfter = null,
        CancellationToken cancellationToken = default)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var text = await document.GetTextAsync(cancellationToken);
        if (root == null || !SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var match, out _))
        {
            return null;
        }

        var span = new TextSpan(match.Start, match.Length);
        var types = root.DescendantTokens(span)
            .Where(t => t.ValueText == name && t.SpanStart >= span.Start && t.SpanStart < span.End)
            .Select(t => t.Parent?.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault(type => type.Identifier != t)?.Identifier.ValueText)
            .Distinct()
            .ToList();
        return types.Count == 1 ? types[0] : null;
    }

    private static ISymbol? ResolveAtStart(
        Document document, SyntaxNode root, SemanticModel model, SourceText text, int matchStart, CancellationToken cancellationToken)
    {
        var node = root.FindNode(new TextSpan(SkipLeadingWhitespace(text, matchStart), 0));

        // "private int a, b;" with a snippet that stops before the names: neither variable is the one asked for.
        if (node is BaseFieldDeclarationSyntax { Declaration.Variables.Count: > 1 } field)
        {
            throw SeveralDeclarations(document, text, field.Declaration.Variables.Select(v => ((SyntaxNode)v, v.Identifier)).ToList());
        }

        return MapRecordParameterToProperty(model.GetDeclaredSymbol(node, cancellationToken)
               ?? model.GetSymbolInfo(node, cancellationToken).Symbol
               ?? node.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                      .Select(v => model.GetDeclaredSymbol(v, cancellationToken))
                      .FirstOrDefault(s => s != null));
    }

    /// <summary>The member-level declarations whose name starts inside the span, in document order.</summary>
    private static List<(SyntaxNode Node, SyntaxToken Name)> DeclaredInSpan(SyntaxNode root, TextSpan span)
    {
        var declared = new List<(SyntaxNode Node, SyntaxToken Name)>();
        foreach (var node in root.DescendantNodes(n => n.FullSpan.IntersectsWith(span)))
        {
            if (DeclaredNameToken(node) is { } name && name.SpanStart >= span.Start && name.SpanStart < span.End)
            {
                declared.Add((node, name));
            }
        }

        return declared;
    }

    private static List<(SyntaxNode Node, SyntaxToken Name)> Outermost(List<(SyntaxNode Node, SyntaxToken Name)> declared)
    {
        var nodes = declared.Select(d => d.Node).ToHashSet();
        return declared.Where(d => !d.Node.Ancestors().Any(nodes.Contains)).ToList();
    }

    private static SyntaxToken? DeclaredNameToken(SyntaxNode node)
    {
        return node switch
        {
            BaseTypeDeclarationSyntax type => type.Identifier,
            DelegateDeclarationSyntax @delegate => @delegate.Identifier,
            MethodDeclarationSyntax method => method.Identifier,
            ConstructorDeclarationSyntax ctor => ctor.Identifier,
            DestructorDeclarationSyntax destructor => destructor.Identifier,
            OperatorDeclarationSyntax @operator => @operator.OperatorToken,
            ConversionOperatorDeclarationSyntax conversion => conversion.OperatorKeyword,
            IndexerDeclarationSyntax indexer => indexer.ThisKeyword,
            PropertyDeclarationSyntax property => property.Identifier,
            EventDeclarationSyntax @event => @event.Identifier,
            EnumMemberDeclarationSyntax member => member.Identifier,
            VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax } variable => variable.Identifier,
            ParameterSyntax { Parent: ParameterListSyntax { Parent: RecordDeclarationSyntax } } parameter => parameter.Identifier,
            _ => null,
        };
    }

    /// <summary>
    /// The ambiguity for a snippet that declares several members. Each candidate's ContextSnippet starts at its own name and
    /// stops before the next listed name on the line, so passing it back selects that member alone.
    /// </summary>
    private static ToolAmbiguousMatchException SeveralDeclarations(
        Document document, SourceText text, IReadOnlyList<(SyntaxNode Node, SyntaxToken Name)> declared)
    {
        var filePath = document.FilePath ?? document.Name;
        var candidates = new List<AmbiguousCandidate>();
        for (var i = 0; i < declared.Count && i < MaxListedDeclarations; i++)
        {
            var (node, name) = declared[i];
            var line = text.Lines.GetLineFromPosition(name.SpanStart);
            var end = i + 1 < declared.Count && declared[i + 1].Name.SpanStart < line.End ? declared[i + 1].Name.SpanStart : line.End;
            var snippet = text.ToString(TextSpan.FromBounds(name.SpanStart, end)).TrimEnd();
            var isUnique = SnippetLookup.TryResolve(text, snippet, null, null, out _, out _);
            var lineBefore = !isUnique && line.LineNumber > 0 ? text.Lines[line.LineNumber - 1].ToString().Trim() : null;
            var container = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText;
            candidates.Add(new AmbiguousCandidate(
                filePath, line.LineNumber + 1, KindOf(node), name.ValueText, container, snippet, lineBefore, true));
        }

        var listed = string.Join(", ", candidates.Select(c => $"{c.Signature} (line {c.Line})"));
        return new ToolAmbiguousMatchException(
            $"contextSnippet declares {declared.Count} members in '{filePath}': {listed}. No single symbol was selected. " +
            $"A contextSnippet that contains one declared name and starts at it selects that member, for example \"{candidates[0].ContextSnippet}\".",
            candidates);
    }

    private static string KindOf(SyntaxNode node)
    {
        return node switch
        {
            ParameterSyntax => "property",
            VariableDeclaratorSyntax { Parent.Parent: EventFieldDeclarationSyntax } => "event",
            VariableDeclaratorSyntax => "field",
            EnumMemberDeclarationSyntax => "enummember",
            _ => node.GetType().Name.Replace("DeclarationSyntax", string.Empty, StringComparison.Ordinal).ToLowerInvariant(),
        };
    }

    /// <summary>
    /// Advances pos past leading spaces and tabs so a snippet that starts in the indentation of its line still
    /// resolves to the declaration on that line. Never moves past the end of the line.
    /// </summary>
    private static int SkipLeadingWhitespace(SourceText text, int pos)
    {
        while (pos < text.Length && (text[pos] == ' ' || text[pos] == '\t'))
        {
            pos++;
        }

        return pos;
    }

    /// <summary>
    /// Maps a positional record parameter to the synthesized property that references bind to. Any other symbol
    /// (primary-constructor parameters of classes and structs, explicit constructor parameters, non-parameters) is
    /// returned unchanged.
    /// </summary>
    private static ISymbol? MapRecordParameterToProperty(ISymbol? s)
    {
        if (s is not IParameterSymbol p)
        {
            return s;
        }

        var syntax = p.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
        if (syntax is not ParameterSyntax { Parent: ParameterListSyntax { Parent: RecordDeclarationSyntax } })
        {
            return s;
        }

        var containingType = p.ContainingType ?? p.ContainingSymbol?.ContainingType;
        return containingType?.GetMembers(p.Name).OfType<IPropertySymbol>().SingleOrDefault() ?? s;
    }

    /// <summary>
    /// Walks from node up through its ancestors and returns each member, type, variable declarator or parameter
    /// whose header (everything before its body, arrow expression, accessor list or type member list) contains pos.
    /// </summary>
    private static IEnumerable<SyntaxNode> FindHeaderDeclarations(SyntaxNode node, int pos)
    {
        foreach (var candidate in node.AncestorsAndSelf())
        {
            if (candidate is not (MemberDeclarationSyntax or BaseTypeDeclarationSyntax or VariableDeclaratorSyntax or ParameterSyntax))
            {
                continue;
            }

            int headerEnd = candidate is BaseTypeDeclarationSyntax type
                ? (type.OpenBraceToken.Span.IsEmpty ? candidate.Span.End : type.OpenBraceToken.SpanStart)
                : (candidate.ChildNodes().FirstOrDefault(c => c is BlockSyntax or ArrowExpressionClauseSyntax or AccessorListSyntax)?.SpanStart
                   ?? candidate.Span.End);

            if (pos >= candidate.SpanStart && pos <= headerEnd)
            {
                yield return candidate;
            }
        }
    }
}
