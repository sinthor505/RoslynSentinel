using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using Microsoft.CodeAnalysis.CSharp;
using RoslynSentinel.Common.Resolution;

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
    private const int MaxSnippetContextLines = 20;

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
                // An explicit implementation's Name is IFoo.M, so compare its last segment.
                : symbol.Name.Split('.')[^1] == segment)
            && (string.IsNullOrWhiteSpace(containingType)
                || SyntaxTargetResolver.ContainerMatches(symbol, containingType));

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
    /// A snippet that resolves <paramref name="symbol"/>'s first source declaration: passing ContextSnippet, the symbol's name
    /// and LineBefore to <see cref="FindNamedSymbolInSnippetAsync"/> returns that symbol. The snippet is the declaration line
    /// or, where that is not enough, a part of it or a few lines around it, always verbatim from the file. Line is the
    /// declaration's line, also when the snippet starts above it. Null when the symbol has no source location or no tried
    /// snippet resolves back to it.
    /// </summary>
    public static async Task<SymbolDeclarationSnippet?> GetDeclarationSnippetAsync(
        Solution solution, ISymbol symbol, CancellationToken cancellationToken)
    {
        var location = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        if (location?.SourceTree is not { } tree || solution.GetDocument(tree) is not { } document)
        {
            return null;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        var text = await document.GetTextAsync(cancellationToken);
        if (root == null || model == null)
        {
            return null;
        }

        var line = text.Lines.GetLineFromPosition(location.SourceSpan.Start);

        // The spelling at the declaration, which is what a caller passes as symbolName (a constructor's Name is ".ctor").
        var name = root.FindToken(location.SourceSpan.Start).ValueText;
        foreach (var span in DeclarationSnippetSpans(text, line.LineNumber, location.SourceSpan))
        {
            var snippet = text.ToString(span);
            var firstLine = text.Lines.GetLineFromPosition(span.Start).LineNumber;
            var previous = firstLine > 0 ? text.Lines[firstLine - 1].ToString().Trim() : string.Empty;

            // A blank lineBefore counts as not supplied, so it is not worth a second try.
            string?[] lineBeforeOptions = previous.Length > 0 ? [null, previous] : [null];
            foreach (var lineBefore in lineBeforeOptions)
            {
                if (!SnippetLookup.TryResolve(text, snippet, lineBefore, null, out var result))
                {
                    continue;
                }

                var match = result.Matches.Single();
                var named = SymbolsNamedInSpan(root, model, new TextSpan(match.Start, match.Length), name, cancellationToken);
                if (named.Count == 1 && SymbolEqualityComparer.Default.Equals(named[0], symbol.OriginalDefinition))
                {
                    return new SymbolDeclarationSnippet(
                        document.FilePath ?? document.Name, line.LineNumber + 1, snippet, lineBefore);
                }
            }
        }

        // TODO: only spans bounded by the line ends or the declared name, up to MaxSnippetContextLines away, are tried. When
        // each one matches several places or also names another symbol of that name (same-named symbols on both sides, or a
        // longer duplicated block), the ambiguity candidate carries the unverified declaration line.
        return null;
    }

    /// <summary>
    /// The spans to try as a declaration's snippet, narrowest context first: the declaration line and its parts cut at the
    /// declared name, then the same extended upwards, then downwards, to one non-blank line at a time.
    /// </summary>
    private static IEnumerable<TextSpan> DeclarationSnippetSpans(SourceText text, int declarationLine, TextSpan name)
    {
        int Start(int index)
        {
            var content = text.Lines[index].ToString();
            return text.Lines[index].Start + content.Length - content.TrimStart().Length;
        }

        int End(int index) => text.Lines[index].Start + text.Lines[index].ToString().TrimEnd().Length;

        bool IsBlank(int index) => string.IsNullOrWhiteSpace(text.Lines[index].ToString());

        var lineStart = Start(declarationLine);
        var lineEnd = End(declarationLine);

        yield return TextSpan.FromBounds(lineStart, lineEnd);
        yield return TextSpan.FromBounds(lineStart, name.End);
        yield return TextSpan.FromBounds(name.Start, lineEnd);
        yield return name;

        for (var i = declarationLine - 1; i >= Math.Max(0, declarationLine - MaxSnippetContextLines); i--)
        {
            if (!IsBlank(i))
            {
                yield return TextSpan.FromBounds(Start(i), lineEnd);
                yield return TextSpan.FromBounds(Start(i), name.End);
            }
        }

        for (var i = declarationLine + 1; i <= Math.Min(text.Lines.Count - 1, declarationLine + MaxSnippetContextLines); i++)
        {
            if (!IsBlank(i))
            {
                yield return TextSpan.FromBounds(lineStart, End(i));
                yield return TextSpan.FromBounds(name.Start, End(i));
            }
        }
    }

    /// <summary>
    /// The distinct source symbols (original definitions) that the identifier tokens spelled <paramref name="symbolName"/>
    /// and starting inside <paramref name="span"/> declare or reference, in document order.
    /// </summary>
    private static List<ISymbol> SymbolsNamedInSpan(
        SyntaxNode root, SemanticModel model, TextSpan span, string symbolName, CancellationToken cancellationToken)
    {
        var symbols = new List<ISymbol>();
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var token in root.DescendantTokens(span))
        {
            if (!token.IsKind(SyntaxKind.IdentifierToken) || token.ValueText != symbolName
                || token.SpanStart < span.Start || token.SpanStart >= span.End || token.Parent is not { } parent)
            {
                continue;
            }

            // TODO: a name bound through a reduced extension method call is not mapped back to the static declaration, so
            // it counts as a second symbol when the declaration is in the same snippet (not run, from reading).
            var symbol = MapRecordParameterToProperty(model.GetDeclaredSymbol(parent, cancellationToken)
                ?? model.GetSymbolInfo(parent, cancellationToken).Symbol);
            if (symbol != null && symbol.Locations.Any(l => l.IsInSource) && seen.Add(symbol.OriginalDefinition))
            {
                symbols.Add(symbol.OriginalDefinition);
            }
        }

        return symbols;
    }

    /// <summary>
    /// Resolves the symbol that <paramref name="symbolName"/> names inside the contextSnippet match: every identifier token
    /// in the match with that exact (case-sensitive) name is resolved, as a declaration or as a reference. Symbols without a
    /// source location are ignored. Returns null when none remain.
    /// </summary>
    /// <exception cref="ToolNotFoundException">The snippet matches nothing, or lineBefore/lineAfter is malformed.</exception>
    /// <exception cref="ToolAmbiguousMatchException">The snippet matches several places, or the name stands for several
    /// different symbols inside it; the candidates are those symbols' declarations.</exception>
    public static async Task<ISymbol?> FindNamedSymbolInSnippetAsync(
        Document document, string contextSnippet, string symbolName,
        string? lineBefore, string? lineAfter, CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        var text = await document.GetTextAsync(cancellationToken);
        if (root == null || model == null)
        {
            return null;
        }

        var match = SnippetLookup.ResolveOrThrow(text, contextSnippet, lineBefore, lineAfter);
        var symbols = SymbolsNamedInSpan(root, model, new TextSpan(match.Start, match.Length), symbolName, cancellationToken);
        if (symbols.Count <= 1)
        {
            return symbols.FirstOrDefault();
        }

        var candidates = new List<AmbiguousCandidate>();
        foreach (var symbol in symbols)
        {
            var verified = await GetDeclarationSnippetAsync(document.Project.Solution, symbol, cancellationToken);
            var declaration = verified ?? await UnverifiedDeclarationLineAsync(symbol, cancellationToken);
            candidates.Add(new AmbiguousCandidate(
                declaration.FilePath, declaration.Line, symbol.Kind.ToString().ToLowerInvariant(), symbol.ToDisplayString(),
                symbol.ContainingType?.Name, declaration.ContextSnippet, declaration.LineBefore, true)
            {
                Selections = await SelectionsInDeclaringFileAsync(
                    document.Project.Solution, symbol, symbolName, verified is { LineBefore: null } ? verified.ContextSnippet : null, cancellationToken),
            });
        }

        throw new ToolAmbiguousMatchException(
            $"symbolName '{symbolName}' names {symbols.Count} different symbols in contextSnippet \"{contextSnippet}\". " +
            "No single symbol was selected.",
            candidates);
    }

    /// <summary>The declaration line of a source symbol as is, for a candidate that has no verified snippet.</summary>
    private static async Task<SymbolDeclarationSnippet> UnverifiedDeclarationLineAsync(
        ISymbol symbol, CancellationToken cancellationToken)
    {
        var location = symbol.Locations.First(l => l.IsInSource);
        var tree = location.SourceTree!;
        var text = await tree.GetTextAsync(cancellationToken);
        var line = text.Lines.GetLineFromPosition(location.SourceSpan.Start);
        return new SymbolDeclarationSnippet(tree.FilePath, line.LineNumber + 1, line.ToString().Trim(), null);
    }

    /// <summary>
    /// The contextSnippet selection for <paramref name="symbol"/> in its declaring file, kept only when resolving it there
    /// names that symbol alone. <paramref name="partSnippet"/> is a narrower verified snippet used when the line is not enough.
    /// </summary>
    private static async Task<IReadOnlyList<CandidateSelection>> SelectionsInDeclaringFileAsync(
        Solution solution, ISymbol symbol, string symbolName, string? partSnippet, CancellationToken cancellationToken)
    {
        var location = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        if (location?.SourceTree is not { } tree || solution.GetDocument(tree) is not { } document)
        {
            return [];
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        var text = await document.GetTextAsync(cancellationToken);
        if (root == null || model == null)
        {
            return [];
        }

        bool Selects(string snippet)
        {
            if (!SnippetLookup.TryResolve(text, snippet, null, null, out var result))
            {
                return false;
            }

            var match = result.Matches.Single();
            var named = SymbolsNamedInSpan(root, model, new TextSpan(match.Start, match.Length), symbolName, cancellationToken);
            return named.Count == 1 && SymbolEqualityComparer.Default.Equals(named[0], symbol.OriginalDefinition);
        }

        var line = text.Lines.GetLineFromPosition(location.SourceSpan.Start).LineNumber;
        var snippet = CandidateSelectionBuilder.WidenedSnippet(text, CandidateSelectionBuilder.TrimmedLine(text, line), Selects);
        if (!Selects(snippet))
        {
            if (partSnippet is null || !Selects(partSnippet))
            {
                return [];
            }

            snippet = partSnippet;
        }

        return [new RoslynSentinel.Common.Resolution.CandidateSelection { ContextSnippet = snippet, FilePath = document.FilePath ?? document.Name }];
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
            // Resolving the retry snippet again must declare this member alone.
            bool Selects(string retry)
            {
                if (!SnippetLookup.TryResolve(text, retry, null, null, out var result))
                {
                    return false;
                }

                var match = result.Matches.Single();
                var found = Outermost(DeclaredInSpan(node.SyntaxTree.GetRoot(), new TextSpan(match.Start, match.Length)));
                return found.Count == 1 && found[0].Node == node;
            }

            var widened = CandidateSelectionBuilder.WidenedSnippet(text, new TextSpan(name.SpanStart, snippet.Length), Selects);
            candidates.Add(new AmbiguousCandidate(
                filePath, line.LineNumber + 1, KindOf(node), name.ValueText, container, snippet, lineBefore, true)
            {
                Selections = Selects(widened) ? [new CandidateSelection { ContextSnippet = widened }] : [],
            });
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
