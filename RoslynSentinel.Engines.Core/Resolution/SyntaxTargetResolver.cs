using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Engines.Core.SnippetMatching;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>
/// Resolves a name plus a context snippet to one declaration, syntax-only and stateless.
/// </summary>
public static class SyntaxTargetResolver
{
    /// <summary>
    /// Reduces a type name to the bare identifier Roslyn's <c>Identifier.Text</c> exposes, by
    /// stripping a trailing type-argument list (<c>Foo<T></c>, <c>Foo<TKey, TValue></c>)
    /// or backtick arity (<c>Foo`1</c>).
    /// </summary>
    /// <remarks>
    /// Needed because <c>Identifier.Text</c> is already arity-stripped, so comparing it against a
    /// caller's raw string rejected the type's own declared spelling: run 20260910-013550-398 had
    /// <c>containerName: "Wrapper<T>"</c> fail and the bare
    /// <c>"Wrapper"</c> succeed on the next turn. Third recorded instance
    /// (cf. project_qwen36_35b_smoketest_and_member_containername_gap). Applied to both sides of
    /// the comparison so all three spellings resolve identically.
    /// </remarks>
    public static string NormalizeTypeName(string typeName)
    {
        var name = typeName.Trim();

        var backtick = name.IndexOf('`');
        if (backtick > 0)
        {
            return name[..backtick];
        }

        // Only a trailing argument list is stripped -> an angle bracket anywhere else isn't arity
        // (a caller passing a whole declaration line, say), and truncating there would silently
        // resolve to the wrong type rather than reporting a miss.
        var open = name.IndexOf('<');
        return open > 0 && name.EndsWith('>') ? name[..open].TrimEnd() : name;
    }

    /// <summary>
    /// Disambiguation helper: a type's own name and its constructor's name are identical, so when
    /// both appear in the candidate set, prefer the constructor over the enclosing type declaration
    /// -- mirrors the inline check previously duplicated in ResolveMemberByNameOrSnippet and
    /// ResolveMemberOrEnumMemberByNameOrSnippet.
    /// </summary>
    public static List<SyntaxNodeCandidate> PreferConstructorOverType(List<SyntaxNodeCandidate> candidates)
    {
        if (candidates.Count > 1 && candidates.Any(c => c.Kind == CandidateKind.Constructor))
        {
            var narrowed = candidates.Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)).ToList();
            if (narrowed.Count > 0)
            {
                return narrowed;
            }
        }

        return candidates;
    }

    /// <summary>
    /// Disambiguation helper: with <see cref="PreferredTarget.constructor"/> delegates to <see cref="PreferConstructorOverType"/>; with <see cref="PreferredTarget.class"/> keeps only the type declarations when a constructor and its enclosing type are both candidates.
    /// </summary>
    public static List<SyntaxNodeCandidate> PreferKind(List<SyntaxNodeCandidate> candidates, PreferredTarget preferred)
    {
        if (preferred == PreferredTarget.constructor)
        {
            return PreferConstructorOverType(candidates);
        }

        if (candidates.Count > 1 && candidates.Any(c => c.Kind == CandidateKind.Constructor))
        {
            var types = candidates.Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum).ToList();
            if (types.Count > 0)
            {
                return types;
            }
        }

        return candidates;
    }

    /// <summary>
    /// Disambiguation helper: when an interface member and a same-named implementer member both
    /// match, prefer the implementer -- mirrors the inline check previously duplicated across the
    /// same two resolvers as PreferConstructorOverType.
    /// </summary>
    public static List<SyntaxNodeCandidate> PreferNonInterfaceMember(List<SyntaxNodeCandidate> candidates)
    {
        var interfaceMembers = candidates.Where(c => c.Node.Parent is InterfaceDeclarationSyntax).ToList();
        var nonInterfaceMembers = candidates.Where(c => c.Node.Parent is not InterfaceDeclarationSyntax).ToList();
        if (interfaceMembers.Count > 0 && nonInterfaceMembers.Count > 0)
        {
            return nonInterfaceMembers;
        }

        return candidates;
    }

    /// <summary>
    /// Disambiguation helper: narrows candidates to those declared inside a given containing type,
    /// when doing so doesn't drop the set to empty (a caller-supplied hint that doesn't match reality
    /// should not zero out otherwise-valid candidates).
    /// </summary>
    public static List<SyntaxNodeCandidate> FilterByContainingType(List<SyntaxNodeCandidate> candidates, string? containingTypeName)
    {
        if (containingTypeName == null || candidates.Count <= 1)
        {
            return candidates;
        }

        var narrowed = candidates.Where(c => c.Kind == CandidateKind.LocalFunction ? CandidateMatchesContainer(c, containingTypeName) : c.ContainingTypeName == containingTypeName).ToList();
        return narrowed.Count > 0 ? narrowed : candidates;
    }

    /// <summary>
    /// Narrows candidates to those whose containing type matches <paramref name="containerName"/> strictly.
    /// A null or whitespace container returns the input unchanged.
    /// </summary>
    public static List<SyntaxNodeCandidate> FilterByContainingTypeStrict(List<SyntaxNodeCandidate> candidates, string? containerName)
    {
        if (string.IsNullOrWhiteSpace(containerName))
        {
            return candidates;
        }

        // Deliberate deviation from FilterByContainingType: this never falls back to the unfiltered
        // candidates. A container the caller named must match, or the result is empty.
        return candidates.Where(c => CandidateMatchesContainer(c, containerName)).ToList();
    }

    /// <summary>
    /// True when <paramref name="requestedContainer"/> names <paramref name="type"/> itself: the request must equal the
    /// tail of the type's own chain (namespace segments, enclosing type names, then the type's name), ordinal and
    /// arity-insensitive. <see cref="ContainerMatches(SyntaxNode, string)"/> tests the chain that declares a member instead.
    /// </summary>
    public static bool IsNamedContainer(BaseTypeDeclarationSyntax type, string requestedContainer)
    {
        var request = ParseContainerRequest(requestedContainer);
        return request is not null && TailMatches(request, DeclarationChain(type, includeSelf: true));
    }

    /// <summary>
    /// Exact container match for a declaration. The request is split on dots outside angle brackets, a leading
    /// <c>global::</c> is dropped, each segment goes through <see cref="NormalizeTypeName"/>, and segments compare
    /// ordinally (case-sensitive); an empty segment never matches. The request must equal the tail of the declaration's
    /// chain: namespace segments, then enclosing type names (outermost first). A local function also matches the chain
    /// plus its enclosing member's name. The declaration's own name is not part of the chain, so a type target accepts
    /// its namespace or outer type.
    /// </summary>
    public static bool ContainerMatches(SyntaxNode declaration, string requestedContainer)
    {
        var request = ParseContainerRequest(requestedContainer);
        if (request is null)
        {
            return false;
        }

        var chain = DeclarationChain(declaration, includeSelf: false);
        if (TailMatches(request, chain))
        {
            return true;
        }

        if (declaration is not LocalFunctionStatementSyntax)
        {
            return false;
        }

        var enclosingMember = declaration.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault();
        var enclosingName = enclosingMember is null ? null : GetMemberName(enclosingMember);
        if (enclosingName is null)
        {
            return false;
        }

        chain.Add(enclosingName);
        return TailMatches(request, chain);
    }

    /// <summary>
    /// Splits a container request into normalized segments, or returns null when it is blank or holds an empty segment.
    /// </summary>
    private static List<string>? ParseContainerRequest(string requestedContainer)
    {
        var trimmed = requestedContainer.Trim();
        if (trimmed.StartsWith("global::", StringComparison.Ordinal))
        {
            trimmed = trimmed["global::".Length..];
        }

        var segments = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i <= trimmed.Length; i++)
        {
            var atEnd = i == trimmed.Length;
            if (!atEnd)
            {
                switch (trimmed[i])
                {
                    case '<':
                        depth++;
                        break;
                    case '>':
                        depth--;
                        break;
                }
            }

            if (atEnd || (trimmed[i] == '.' && depth == 0))
            {
                var segment = NormalizeTypeName(trimmed[start..i]);
                if (segment.Length == 0)
                {
                    return null;
                }

                segments.Add(segment);
                start = i + 1;
            }
        }

        return segments;
    }

    /// <summary>True when the request segments equal the last segments of the chain, ordinally.</summary>
    private static bool TailMatches(List<string> request, List<string> chain)
    {
        if (request.Count == 0 || request.Count > chain.Count)
        {
            return false;
        }

        var offset = chain.Count - request.Count;
        for (var i = 0; i < request.Count; i++)
        {
            if (!string.Equals(request[i], NormalizeTypeName(chain[offset + i]), StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Namespace segments then enclosing type names (outermost first) of a declaration; with
    /// <paramref name="includeSelf"/> a type declaration's own name ends the chain.
    /// </summary>
    private static List<string> DeclarationChain(SyntaxNode node, bool includeSelf)
    {
        var chain = new List<string>();
        foreach (var ancestor in includeSelf ? node.AncestorsAndSelf() : node.Ancestors())
        {
            switch (ancestor)
            {
                case BaseTypeDeclarationSyntax type:
                    chain.Add(type.Identifier.Text);
                    break;
                case BaseNamespaceDeclarationSyntax ns:
                    chain.AddRange(ns.Name.ToString().Trim().Split('.').Reverse());
                    break;
            }
        }

        chain.Reverse();
        return chain;
    }

    /// <summary>
    /// Symbol counterpart of <see cref="ContainerMatches(SyntaxNode, string)"/>: the same rule over the chain built from
    /// <c>ContainingNamespace</c> and <c>ContainingType</c> (a local function adds its enclosing member's name).
    /// </summary>
    public static bool ContainerMatches(ISymbol symbol, string requestedContainer)
    {
        var request = ParseContainerRequest(requestedContainer);
        if (request is null)
        {
            return false;
        }

        var chain = new List<string>();
        string? enclosingMemberName = null;
        var isLocalFunction = symbol is IMethodSymbol { MethodKind: MethodKind.LocalFunction };
        for (var container = symbol.ContainingSymbol; container is not null; container = container.ContainingSymbol)
        {
            switch (container)
            {
                case INamedTypeSymbol type:
                    chain.Add(type.Name);
                    break;
                case INamespaceSymbol { IsGlobalNamespace: false } ns:
                    chain.Add(ns.Name);
                    break;
                case IMethodSymbol { MethodKind: not MethodKind.LocalFunction } method when isLocalFunction && enclosingMemberName is null:
                    enclosingMemberName = method.MethodKind is MethodKind.Constructor or MethodKind.StaticConstructor
                        ? method.ContainingType.Name
                        : method.AssociatedSymbol?.Name ?? method.Name;
                    break;
            }
        }

        chain.Reverse();
        if (TailMatches(request, chain))
        {
            return true;
        }

        if (enclosingMemberName is null)
        {
            return false;
        }

        chain.Add(enclosingMemberName);
        return TailMatches(request, chain);
    }

    /// <summary>
    /// Narrows one candidate set (members and types together) to a named container. A blank container returns the input.
    /// Otherwise <c>strict</c> is the candidates that pass <see cref="ContainerMatches(SyntaxNode, string)"/> and
    /// <c>named</c> the type declarations that pass <see cref="IsNamedContainer"/>. With <paramref name="preferType"/> the
    /// result is strict plus named (each node once); without it, strict, or named when strict is empty.
    /// </summary>
    public static List<SyntaxNodeCandidate> FilterByContainerKeepingNamedType(List<SyntaxNodeCandidate> candidates, string? containerName, bool preferType)
    {
        if (string.IsNullOrWhiteSpace(containerName))
        {
            return candidates;
        }

        var strict = candidates.Where(c => ContainerMatches(c.Node, containerName)).ToList();
        var named = candidates.Where(c => c.Node is BaseTypeDeclarationSyntax type && IsNamedContainer(type, containerName)).ToList();
        if (!preferType)
        {
            return strict.Count > 0 ? strict : named;
        }

        var strictNodes = strict.Select(c => c.Node).ToHashSet();
        return strict.Concat(named.Where(c => !strictNodes.Contains(c.Node))).ToList();
    }

    /// <summary>
    /// A type's own constructors share its name. When <paramref name="memberMatches"/> holds a constructor and
    /// <paramref name="typeMatches"/> is not empty, returns the members followed by the types (members first, so a snippet
    /// inside the constructor selects it before the enclosing type); otherwise returns <paramref name="memberMatches"/>.
    /// </summary>
    public static List<SyntaxNodeCandidate> IncludeOwnTypeBesideConstructors(List<SyntaxNodeCandidate> memberMatches, List<SyntaxNodeCandidate> typeMatches)
    {
        if (typeMatches.Count > 0 && memberMatches.Any(c => c.Kind == CandidateKind.Constructor))
        {
            return memberMatches.Concat(typeMatches).ToList();
        }

        return memberMatches;
    }

    /// <summary>Skeleton: implemented in Step 16.</summary>
    public static SyntaxNodeCandidate DescribeNode(SyntaxNode node, string name, SourceText sourceText, CandidateKind? kind = null, string? enclosingMemberName = null)
    {
        throw new NotImplementedException(); // TODO: implement (Step 16)
    }

    /// <summary>
    /// Reports whether a candidate sits inside <paramref name="containerName"/>. For a local function the
    /// container may also name its enclosing member: <c>Outer</c> or <c>Type.Outer</c> matches a local
    /// function declared in method <c>Outer</c>. Every other kind compares the containing type only.
    /// </summary>
    public static bool CandidateMatchesContainer(SyntaxNodeCandidate candidate, string containerName)
    {
        return ContainerMatches(candidate.Node, containerName);
    }

    /// <summary>
    /// Drops local-function candidates when a candidate of any other kind (a member or a type) is also
    /// present, so a local function never shadows a real declaration. Otherwise returns the list unchanged.
    /// </summary>
    public static List<SyntaxNodeCandidate> PreferMembersOverLocalFunctions(List<SyntaxNodeCandidate> candidates)
    {
        var hasLocalFunction = candidates.Any(c => c.Kind == CandidateKind.LocalFunction);
        var hasOtherKind = candidates.Any(c => c.Kind != CandidateKind.LocalFunction);
        if (!hasLocalFunction || !hasOtherKind)
        {
            return candidates;
        }

        return candidates.Where(c => c.Kind != CandidateKind.LocalFunction).ToList();
    }

    /// <summary>
    /// Explains local-function candidates that sit beside a candidate of another kind, so an agent can tell
    /// the shadowed local function from the declaration it was dropped for. Returns null when the list does
    /// not hold both kinds.
    /// </summary>
    public static string? BuildShadowedLocalFunctionHint(IReadOnlyList<SyntaxNodeCandidate> candidates, SourceText sourceText)
    {
        var hasLocalFunction = candidates.Any(c => c.Kind == CandidateKind.LocalFunction);
        var hasOtherKind = candidates.Any(c => c.Kind != CandidateKind.LocalFunction);
        if (!hasLocalFunction || !hasOtherKind)
        {
            return null;
        }

        var lines = candidates
            .Where(c => c.Kind == CandidateKind.LocalFunction)
            .Select(c => $"Also a local function '{c.Name}' inside {c.ContainingTypeName}.{c.EnclosingMemberName} (lines {c.StartLine}-{c.EndLine}); retry with containerName: \"{c.EnclosingMemberName}\".");
        return string.Join(" ", lines);
    }

    /// <summary>
    /// Describes one local-function candidate by its enclosing type and member, with the containerName retry
    /// that selects it. Keeps a local function from being reported with the wording of a member.
    /// </summary>
    private static string LocalFunctionDescription(SyntaxNodeCandidate c)
    {
        var owner = string.IsNullOrEmpty(c.ContainingTypeName) ? c.EnclosingMemberName : $"{c.ContainingTypeName}.{c.EnclosingMemberName}";
        return $"local function inside {owner} (lines {c.StartLine}-{c.EndLine}); retry with containerName: \"{c.EnclosingMemberName}\"";
    }

    /// <summary>
    /// The one formatter for hint messages over a list of <see cref="SyntaxNodeCandidate"/> records,
    /// for every member, type and enum-member lookup. Reads the precomputed
    /// <see cref="SyntaxNodeCandidate.StartLine"/> and <see cref="SyntaxNodeCandidate.Preview"/> rather
    /// than re-deriving them from the syntax node. This is the formatter for all hintBuilder callbacks
    /// passed to <see cref="ResolveBySnippetOrThrow"/>.
    /// </summary>
    /// <remarks>
    /// Wording is deliberately identical to the two node-based formatters this replaced: each preview is
    /// cut to 50 characters here even though <see cref="SyntaxNodeCandidate.Preview"/> allows 80, because
    /// 50 is what agents have always been shown. Do not widen it without checking the hint-wording tests.
    /// </remarks>
    public static string BuildHintForCandidates(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode)
    {
        if (candidates.Count == 0)
        {
            return $"contextSnippet {failureMode}: no candidates found.";
        }

        var previews = candidates.Take(3).Select(c =>
        {
            if (c.Kind == CandidateKind.LocalFunction)
            {
                return LocalFunctionDescription(c);
            }

            var text = c.Preview.Length > 50 ? string.Concat(c.Preview.AsSpan(0, 47), "...") : c.Preview;
            var inNamespace = IsTopLevelType(c) && NamespaceOf(c.Node) is { } ns ? $" in namespace {ns}" : string.Empty;
            return $"line {c.StartLine} `{text}`{inNamespace}";
        });
        var count = candidates.Count;
        var suffix = count > 3 ? $" (+{count - 3} more)" : "";
        return $"contextSnippet {failureMode} ({count} candidates): {string.Join(", ", previews)}{suffix}. " + "Provide a more specific contextSnippet or use lineBefore/lineAfter.";
    }

    public static bool IsTopLevelType(SyntaxNodeCandidate candidate) =>
        candidate.ContainingTypeName is null && candidate.Node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax;

    /// <summary>Dotted name of the namespaces enclosing <paramref name="node"/>, or null in the global namespace.</summary>
    public static string? NamespaceOf(SyntaxNode node)
    {
        var names = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()).ToList();
        return names.Count == 0 ? null : string.Join(".", names);
    }

    private static string GetMemberName(LocalFunctionStatementSyntax localFunction) => localFunction.Identifier.Text;

    public static string? GetMemberName(MemberDeclarationSyntax member)
    {
        return member switch
        {
            MethodDeclarationSyntax m => m.Identifier.Text,
            PropertyDeclarationSyntax p => p.Identifier.Text,
            ClassDeclarationSyntax c => c.Identifier.Text,
            InterfaceDeclarationSyntax i => i.Identifier.Text,
            FieldDeclarationSyntax f => f.Declaration.Variables.FirstOrDefault()?.Identifier.Text,
            ConstructorDeclarationSyntax ctor => ctor.Identifier.Text,
            // EnumDeclarationSyntax/RecordDeclarationSyntax/StructDeclarationSyntax are all
            // MemberDeclarationSyntax (via BaseTypeDeclarationSyntax) and so are already collected
            // as candidates by ResolveMemberByNameOrSnippet's DescendantNodes().OfType<...>() scan ->
            // omitting them here didn't exclude them, it silently made GetMemberName return null for
            // them, so the `GetMemberName(m) == memberName` filter dropped them regardless of what
            // name was searched for. Confirmed: AddSummaryCommentAsync("OrderStatus", ...) against a
            // real, unambiguous top-level enum failed "target not found" purely because of this gap.
            EnumDeclarationSyntax e => e.Identifier.Text,
            RecordDeclarationSyntax r => r.Identifier.Text,
            StructDeclarationSyntax s => s.Identifier.Text,
            // Events and indexers have no Identifier-named member in the field/method sense: an accessor
            // event names itself, a field-like event names its first variable, and an indexer has no
            // identifier at all, so "this" (the keyword the caller writes) is used as its anchor name.
            EventDeclarationSyntax ev => ev.Identifier.Text,
            EventFieldDeclarationSyntax evf => evf.Declaration.Variables.FirstOrDefault()?.Identifier.Text,
            IndexerDeclarationSyntax => "this",
            _ => null
        };
    }

    /// <summary>
    /// Returns every syntax-level declaration matching <paramref name="name"/> in this file's parse
    /// tree, unfiltered by kind or container. Replaces ResolveMemberByNameOrSnippet,
    /// ResolveMemberOrEnumMemberByNameOrSnippet, and ResolveTypeByNameOrSnippet's candidate-collection
    /// step with one kind-complete query -- see docs/current/proposals/proposal_universal_symbol_resolver.md.
    ///
    /// Never throws: zero matches is an empty list, full stop. This is what preserves the
    /// member-then-type fallback chain callers like AddAttributeAsync depend on (a discarded
    /// earlier attempt at throw-on-empty regressed four tests by breaking that fallback -- see the
    /// proposal's Motivation section). Disambiguation (constructor-over-type, contextSnippet
    /// narrowing, etc.) is deliberately not performed here; callers apply the narrowest helper(s)
    /// they need over the returned list (see PreferConstructorOverType, PreferNonInterfaceMember,
    /// FilterByContainingType, ResolveBySnippetOrThrow below).
    ///
    /// Use this when you want to disambiguate down to ONE target declaration in the current file
    /// (rename it, replace it, read it, etc.) and don't need solution-wide ISymbol data. For a
    /// solution-wide ISymbol per match, call ResolveCandidatesWithSemanticAsync instead. For a
    /// flattened, display-ready report of EVERY match (name, signature, containing type/namespace,
    /// file, line, docCommentId) -- e.g. building a "did you mean" hint or a discovery listing --
    /// use LocateSymbolAsync instead; that is a different consumer shape than this method solves.
    /// </summary>
    /// <param name="includeLocalFunctions">Opt-in: when true, also returns every local function named <paramref name="name"/>, with EnclosingMemberName set to its nearest enclosing member. Default false returns member and type candidates only, so existing callers are unchanged.</param>
    /// <param name="includePositionalRecordProperties">Opt-in: when true, also returns every positional record parameter named <paramref name="name"/> that synthesizes a property (Kind Property, Node is the ParameterSyntax). Default false, because editing callers expect member declarations only.</param>
    public static List<SyntaxNodeCandidate> ResolveCandidates(SyntaxNode root, SourceText sourceText, string name, CancellationToken cancellationToken = default, bool includeLocalFunctions = false, bool includePositionalRecordProperties = false)
    {
        var normalizedName = SyntaxTargetResolver.NormalizeTypeName(name);
        var results = new List<SyntaxNodeCandidate>();
        var lines = sourceText.Lines;

        void Add(SyntaxNode node, CandidateKind kind, string candidateName, string? enclosingMemberName = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var containingTypeName = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
            var startLine = lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
            var endLine = lines.GetLineFromPosition(node.Span.End).LineNumber + 1;
            var preview = node.ToString().Split('\n').First().Trim();
            if (preview.Length > 80)
            {
                preview = string.Concat(preview.AsSpan(0, 77), "...");
            }

            results.Add(new SyntaxNodeCandidate(node, kind, candidateName, containingTypeName, startLine, endLine, preview, enclosingMemberName));
        }

        foreach (var member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            switch (member)
            {
                case MethodDeclarationSyntax m when m.Identifier.Text == name:
                    Add(m, CandidateKind.Method, m.Identifier.Text);
                    break;
                case PropertyDeclarationSyntax p when p.Identifier.Text == name:
                    Add(p, CandidateKind.Property, p.Identifier.Text);
                    break;
                case FieldDeclarationSyntax f:
                    foreach (var v in f.Declaration.Variables.Where(v => v.Identifier.Text == name))
                    {
                        Add(f, CandidateKind.Field, v.Identifier.Text);
                    }

                    break;
                case ConstructorDeclarationSyntax ctor when ctor.Identifier.Text == name:
                    Add(ctor, CandidateKind.Constructor, ctor.Identifier.Text);
                    break;
                case EventDeclarationSyntax ev when ev.Identifier.Text == name:
                    Add(ev, CandidateKind.Event, ev.Identifier.Text);
                    break;
                case EventFieldDeclarationSyntax evf:
                    foreach (var v in evf.Declaration.Variables.Where(v => v.Identifier.Text == name))
                    {
                        Add(evf, CandidateKind.Event, v.Identifier.Text);
                    }

                    break;
                case IndexerDeclarationSyntax idx when normalizedName == "this":
                    Add(idx, CandidateKind.Indexer, "this");
                    break;
                case ClassDeclarationSyntax c when SyntaxTargetResolver.NormalizeTypeName(c.Identifier.Text) == normalizedName:
                    Add(c, CandidateKind.Class, c.Identifier.Text);
                    break;
                case InterfaceDeclarationSyntax i when SyntaxTargetResolver.NormalizeTypeName(i.Identifier.Text) == normalizedName:
                    Add(i, CandidateKind.Interface, i.Identifier.Text);
                    break;
                case StructDeclarationSyntax s when SyntaxTargetResolver.NormalizeTypeName(s.Identifier.Text) == normalizedName:
                    Add(s, CandidateKind.Struct, s.Identifier.Text);
                    break;
                case RecordDeclarationSyntax r when SyntaxTargetResolver.NormalizeTypeName(r.Identifier.Text) == normalizedName:
                    Add(r, CandidateKind.Record, r.Identifier.Text);
                    break;
                case EnumDeclarationSyntax e when SyntaxTargetResolver.NormalizeTypeName(e.Identifier.Text) == normalizedName:
                    Add(e, CandidateKind.Enum, e.Identifier.Text);
                    break;
            }
        }

        if (includeLocalFunctions)
        {
            foreach (var localFunction in root.DescendantNodes().OfType<LocalFunctionStatementSyntax>().Where(l => l.Identifier.Text == name))
            {
                var enclosingMember = localFunction.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault();
                Add(localFunction, CandidateKind.LocalFunction, localFunction.Identifier.Text, enclosingMember is null ? null : GetMemberName(enclosingMember));
            }
        }

        foreach (var enumMember in root.DescendantNodes().OfType<EnumMemberDeclarationSyntax>().Where(m => m.Identifier.Text == name))
        {
            Add(enumMember, CandidateKind.EnumMember, enumMember.Identifier.Text);
        }

        if (includePositionalRecordProperties)
        {
            foreach (var parameter in FindPositionalRecordParameters(root, n => n == name))
            {
                Add(parameter, CandidateKind.Property, parameter.Identifier.ValueText);
            }
        }

        return results;
    }

    /// <summary>
    /// The positional record parameters whose name satisfies <paramref name="nameMatches"/> and that synthesize a property (a record
    /// that declares a member of that name itself is skipped; that member is an ordinary declaration). These are not
    /// MemberDeclarationSyntax, so a declaration walk cannot see them.
    /// </summary>
    public static List<ParameterSyntax> FindPositionalRecordParameters(SyntaxNode root, Func<string, bool> nameMatches)
    {
        return root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
            .OfType<RecordDeclarationSyntax>()
            .SelectMany(record => record.ParameterList?.Parameters
                .Where(p => nameMatches(p.Identifier.ValueText) && !record.Members.Any(m => GetMemberName(m) == p.Identifier.ValueText))
                ?? [])
            .ToList();
    }

    /// <summary>The property a positional record parameter declares, or null when the node is not one.</summary>
    public static IPropertySymbol? PositionalRecordProperty(SemanticModel model, ParameterSyntax parameter, CancellationToken cancellationToken = default)
    {
        if (parameter.Parent is not ParameterListSyntax { Parent: RecordDeclarationSyntax record }
            || model.GetDeclaredSymbol(record, cancellationToken) is not INamedTypeSymbol recordSymbol)
        {
            return null;
        }

        return recordSymbol.GetMembers(parameter.Identifier.ValueText).OfType<IPropertySymbol>().SingleOrDefault();
    }

    /// <summary>
    /// <paramref name="declared"/> (a Compilation.GetSymbolsWithName result) plus the positional record properties of the compilation
    /// whose name satisfies <paramref name="nameMatches"/>, which GetSymbolsWithName does not return. Nothing is added when
    /// <paramref name="filter"/> excludes members. No symbol is listed twice.
    /// </summary>
    public static IReadOnlyList<ISymbol> WithPositionalRecordProperties(
        Compilation compilation, IEnumerable<ISymbol> declared, Func<string, bool> nameMatches, SymbolFilter filter, CancellationToken cancellationToken = default)
    {
        var symbols = declared.ToList();
        if ((filter & SymbolFilter.Member) == 0)
        {
            return symbols;
        }

        foreach (var tree in compilation.SyntaxTrees)
        {
            var parameters = FindPositionalRecordParameters(tree.GetRoot(cancellationToken), nameMatches);
            if (parameters.Count == 0)
            {
                continue;
            }

            var model = compilation.GetSemanticModel(tree);
            symbols.AddRange(parameters
                .Select(p => PositionalRecordProperty(model, p, cancellationToken))
                .OfType<IPropertySymbol>());
        }

        return symbols.Distinct<ISymbol>(SymbolEqualityComparer.Default).ToList();
    }

    /// <summary>
    /// Disambiguation helper: resolves a contextSnippet against a candidate list the same way
    /// ResolveMemberByNameOrSnippet/ResolveTypeByNameOrSnippet did inline. Returns the single
    /// unambiguous candidate; when the set already has &lt;= 1 entry, returns
    /// the sole candidate (or null) without requiring a snippet at all -- a defensively-supplied
    /// snippet must never fail a call that didn't actually need disambiguating.
    /// Throws ToolNotFoundException (snippet matched nothing) or ToolAmbiguousMatchException (2+ snippet
    /// matches, a null snippet with 2+ candidates, or the single match fell outside every candidate), each carrying the hintBuilder-produced
    /// message. Callers catch ToolException and copy ex.ErrorCode onto their result.
    /// trustSingleCandidate: true keeps the single-candidate shortcut (a lone candidate is returned without
    /// requiring contextSnippet to select it); this wrapper discards the warning that
    /// <see cref="ResolveBySnippetWithWarning"/> produces for a snippet the shortcut ignored. It is unrelated to the
    /// whitespace tolerance tier. Default false validates every supplied snippet.
    /// </summary>
    public static SyntaxNodeCandidate? ResolveBySnippetOrThrow(
        List<SyntaxNodeCandidate> candidates,
        SourceText sourceText,
        string? contextSnippet,
        string? lineBefore,
        string? lineAfter,
        Func<List<SyntaxNodeCandidate>, List<int>, string, string> hintBuilder, bool trustSingleCandidate = false, string? filePath = null)
    {
        return ResolveBySnippetWithWarning(
            candidates, sourceText, contextSnippet, lineBefore, lineAfter, hintBuilder, trustSingleCandidate, filePath).Candidate;
    }

    /// <summary>
    /// Same resolution and exceptions as <see cref="ResolveBySnippetOrThrow"/>, but also returns a non-fatal warning.
    /// The warning is non-null only when trustSingleCandidate is true, exactly one candidate exists, and a non-blank
    /// contextSnippet does not match anywhere inside that candidate's declaration (so the shortcut ignored a snippet
    /// that the validating path would have rejected or resolved elsewhere). Candidate is null only when there are no candidates.
    /// A null contextSnippet with more than one candidate throws ToolAmbiguousMatchException instead of returning the first candidate.
    /// </summary>
    public static (SyntaxNodeCandidate? Candidate, string? Warning) ResolveBySnippetWithWarning(
        List<SyntaxNodeCandidate> candidates,
        SourceText sourceText,
        string? contextSnippet,
        string? lineBefore,
        string? lineAfter,
        Func<List<SyntaxNodeCandidate>, List<int>, string, string> hintBuilder, bool trustSingleCandidate = false, string? filePath = null)
    {
        if (contextSnippet == null && candidates.Count > 1)
        {
            throw new ToolAmbiguousMatchException(hintBuilder(candidates, [], "ambiguous"), filePath == null ? null : BuildDeclarationCandidates(candidates, sourceText, filePath));
        }

        if (contextSnippet == null || candidates.Count == 0)
        {
            return (candidates.FirstOrDefault(), null);
        }

        // trustSingleCandidate: true keeps the single-candidate shortcut for the two tool paths (ReplaceMember and
        // ConvertExpressionBody). A blank snippet is silent; a non-blank one that does not match inside the candidate warns.
        if (trustSingleCandidate && candidates.Count == 1)
        {
            var only = candidates[0];
            if (string.IsNullOrWhiteSpace(contextSnippet) || SnippetMatchesInside(sourceText, contextSnippet, lineBefore, lineAfter, only.Node.Span))
            {
                return (only, null);
            }

            return (only, $"contextSnippet did not match inside the only candidate declaration '{only.Name}'; it was ignored because there is exactly one candidate. Verify the edit targeted the member you intended.");
        }

        // A blank snippet cannot be validated against anything; with one candidate it is the same as no snippet.
        if (candidates.Count == 1 && string.IsNullOrWhiteSpace(contextSnippet))
        {
            return (candidates[0], null);
        }

        var result = SnippetLookup.Resolve(sourceText, contextSnippet, lineBefore, lineAfter);
        var matchStarts = result.Matches.Select(m => m.Start).ToList();

        if (result.Outcome is not (SnippetMatchOutcome.Matched or SnippetMatchOutcome.Ambiguous or SnippetMatchOutcome.StillAmbiguous))
        {
            if (result.Outcome == SnippetMatchOutcome.InvalidDisambiguator)
            {
                throw SnippetErrorFormatter.Build(result, sourceText, contextSnippet, SnippetLookup.DefaultSnippetLabel);
            }

            string? scope = null;
            if (result.Outcome == SnippetMatchOutcome.NoMatch)
            {
                (result, scope) = ScopeNoMatchToCandidates(candidates, sourceText, contextSnippet, result);
            }

            throw ComposeFailure(
                SnippetErrorFormatter.Build(result, sourceText, contextSnippet, SnippetLookup.DefaultSnippetLabel),
                lead: null, scope, hintBuilder(candidates, matchStarts, "not found"));
        }

        var survivors = new List<(SyntaxNodeCandidate Candidate, SnippetMatch Match)>();
        foreach (var match in result.Matches)
        {
            var position = FirstNonWhitespacePosition(sourceText, match);
            var owner = candidates.FirstOrDefault(c => c.Node.Span.Contains(position));
            if (owner != null && !survivors.Any(s => ReferenceEquals(s.Candidate, owner)))
            {
                survivors.Add((owner, match));
            }
        }

        if (survivors.Count == 1)
        {
            return (survivors[0].Candidate, null);
        }

        var outcome = result.Outcome == SnippetMatchOutcome.StillAmbiguous
            ? SnippetMatchOutcome.StillAmbiguous
            : SnippetMatchOutcome.Ambiguous;
        SnippetMatchResult Ambiguity(IReadOnlyList<SnippetMatch> matches) => SnippetMatchResult.WithAmbiguity(result, outcome, matches);

        var described = filePath == null ? null : BuildDeclarationCandidates(candidates, sourceText, filePath);
        var survivorCandidates = filePath == null ? null : BuildDeclarationCandidates(survivors.Select(s => s.Candidate).ToList(), sourceText, filePath);
        if (survivors.Count == 0)
        {
            // The snippet is in the file but not in any candidate, so it selects none of them. List where it is.
            var lead = $"contextSnippet matches {result.Matches.Count} place(s) in the file, but none is inside the " +
                       $"{candidates.Count} candidate declaration(s) ({DescribeCandidateRanges(candidates)}), so it does not select any of them. " +
                       "The place(s) it does match:";
            throw ComposeFailure(
                SnippetErrorFormatter.Build(Ambiguity(result.Matches), sourceText, contextSnippet, SnippetLookup.DefaultSnippetLabel),
                lead, scope: null, hintBuilder(candidates, matchStarts, "ambiguous"), described);
        }

        string? MemberNameAt(int position) =>
            candidates.FirstOrDefault(c => c.Node.Span.Contains(position)) is { } owner ? $"{owner.Kind} {owner.Name}" : null;

        var outside = result.Matches.Count - survivors.Count;
        throw ComposeFailure(
            SnippetErrorFormatter.Build(
                Ambiguity(survivors.Select(s => s.Match).ToList()), sourceText, contextSnippet,
                SnippetLookup.DefaultSnippetLabel, MemberNameAt),
            lead: null,
            scope: outside > 0 ? $"{outside} further match(es) of contextSnippet lie outside the candidate declarations and are not listed." : null,
            hintBuilder(candidates, matchStarts, "ambiguous"), survivorCandidates);
    }

    /// <summary>
    /// Structured candidates for an ambiguous member snippet: up to 10 declarations (Counted=true). Each carries its
    /// 1-based start line, kind, preview as the signature, and the trimmed first-line text; LineBefore is set only when
    /// that first-line text is not unique in the file. Mirrors SymbolNavigationEngine.BuildAmbiguousCandidates.
    /// </summary>
    public static IReadOnlyList<AmbiguousCandidate> BuildDeclarationCandidates(
        IReadOnlyList<SyntaxNodeCandidate> declarations, SourceText sourceText, string filePath)
    {
        var lines = sourceText.Lines;
        var result = new List<AmbiguousCandidate>();
        foreach (var c in declarations.Take(10))
        {
            var index = c.StartLine - 1;
            var inRange = index >= 0 && index < lines.Count;
            var snippet = inRange ? lines[index].ToString().Trim() : string.Empty;
            var lineBefore = inRange && index > 0 ? lines[index - 1].ToString().Trim() : string.Empty;
            var isUnique = lines.Where(l => l.ToString().Trim() == snippet).Count() == 1;
            var isTopLevel = IsTopLevelType(c);
            result.Add(new AmbiguousCandidate(
                filePath, c.StartLine, c.Kind.ToString().ToLowerInvariant(), c.Preview,
                c.ContainingTypeName, snippet, isUnique ? null : lineBefore, true)
            {
                IsTopLevel = isTopLevel,
                ContainingNamespace = isTopLevel ? NamespaceOf(c.Node) : null,
            });
        }

        return result;
    }

    /// <summary>
    /// True when contextSnippet (lookup policy: all-whitespace-insensitive, case-insensitive) has at least one match whose
    /// first visible character lies inside <paramref name="span"/>, the same ownership test the validating path uses.
    /// </summary>
    private static bool SnippetMatchesInside(SourceText sourceText, string contextSnippet, string? lineBefore, string? lineAfter, TextSpan span)
    {
        var result = SnippetLookup.Resolve(sourceText, contextSnippet, lineBefore, lineAfter);
        return result.Matches.Any(m => span.Contains(FirstNonWhitespacePosition(sourceText, m)));
    }

    /// <summary>
    /// Wraps the formatter's exception with an optional lead sentence (before) and the scope sentence and the caller's
    /// hint (after), keeping the exception type, and so the ErrorCode callers copy, unchanged.
    /// </summary>
    private static ToolException ComposeFailure(ToolException formatted, string? lead, string? scope, string hint, IReadOnlyList<AmbiguousCandidate>? candidates = null)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(lead))
        {
            parts.Add(lead);
        }

        parts.Add(formatted.Message);
        if (!string.IsNullOrEmpty(scope))
        {
            parts.Add(scope);
        }

        parts.Add(hint);
        var message = string.Join("\n", parts);
        return formatted switch
        {
            ToolAmbiguousMatchException => new ToolAmbiguousMatchException(message, candidates),
            ToolNotFoundException nf => new ToolNotFoundException(message, nf.MissingTargetKind, nf.MissingTargetName, nf.Snippet, nf.Candidates),
            _ => formatted,
        };
    }

    /// <summary>
    /// Where a match visibly begins: a collapsed-whitespace window match starts at its first line's start, before the
    /// indentation, which is outside the declaration's span even when the match is the declaration's own first line.
    /// </summary>
    private static int FirstNonWhitespacePosition(SourceText sourceText, SnippetMatch match)
    {
        var end = Math.Min(sourceText.Length, match.Start + match.Length);
        var position = match.Start;
        while (position < end - 1 && char.IsWhiteSpace(sourceText[position]))
        {
            position++;
        }

        return position;
    }

    /// <summary>
    /// Re-ranks the closest windows of a no-match so they come from inside the candidate declarations, the only places a
    /// snippet could have selected. Each candidate's own lines are searched on their own and the windows are shifted back
    /// to file line numbers, ranked by score then position and capped. When no candidate holds anything close, the
    /// file-wide result is returned unchanged (its windows, if any, are outside every candidate; the scope sentence says so).
    /// </summary>
    private static (SnippetMatchResult Result, string Scope) ScopeNoMatchToCandidates(
        List<SyntaxNodeCandidate> candidates, SourceText sourceText, string snippet, SnippetMatchResult fileResult)
    {
        var windows = new List<SnippetClosestWindow>();
        var qualifying = 0;
        var linesExamined = 0;
        var windowsExamined = 0;
        foreach (var candidate in candidates)
        {
            var span = candidate.Node.Span;
            var firstLine = sourceText.Lines.GetLineFromPosition(span.Start).LineNumber;
            var lastLine = sourceText.Lines.GetLineFromPosition(Math.Max(span.Start, span.End - 1)).LineNumber;
            var body = sourceText.ToString(TextSpan.FromBounds(sourceText.Lines[firstLine].Start, sourceText.Lines[lastLine].End));
            var local = SnippetResolver.Resolve(
                SourceText.From(body), snippet, WhitespaceTolerance.IgnoreAllWhitespace, SnippetCaseMode.CaseInsensitive);
            linesExamined += local.LinesExamined;
            windowsExamined += local.WindowsExamined;
            qualifying += local.ClosestWindowTotalCount;
            windows.AddRange(local.ClosestWindows.Select(w => w with { StartLine = w.StartLine + firstLine }));
        }

        var ranges = DescribeCandidateRanges(candidates);
        if (windows.Count == 0)
        {
            var scope = fileResult.ClosestWindows.Count > 0
                ? $"No text inside the {candidates.Count} candidate declaration(s) ({ranges}) is close to contextSnippet; the closest windows above are elsewhere in the file and are NOT inside any candidate."
                : $"None of the {candidates.Count} candidate declaration(s) ({ranges}) contains text close to contextSnippet.";
            return (fileResult, scope);
        }

        var ranked = windows.OrderByDescending(w => w.Score).ThenBy(w => w.StartLine).Take(MaxScopedWindows).ToList();
        var scoped = SnippetMatchResult.WithScopedClosestWindows(fileResult, ranked, Math.Max(qualifying, ranked.Count), linesExamined, windowsExamined);
        return (scoped, $"The closest windows above come only from inside the {candidates.Count} candidate declaration(s) that were considered ({ranges}).");
    }

    private static string DescribeCandidateRanges(List<SyntaxNodeCandidate> candidates)
    {
        const int maxListed = 5;
        var ranges = candidates.Take(maxListed)
            .Select(c => c.StartLine == c.EndLine ? $"line {c.StartLine}" : $"lines {c.StartLine}-{c.EndLine}")
            .ToList();
        var more = candidates.Count > maxListed ? $", +{candidates.Count - maxListed} more" : string.Empty;
        return string.Join(", ", ranges) + more;
    }

    // Same cap as the resolver's own closest-window list (SnippetCandidateFinder.MaxClosestWindows, internal to Common).
    private const int MaxScopedWindows = 5;

    /// <summary>
    /// A bare type name also matches its own constructor (a ConstructorDeclaration shares the type's name).
    /// When a type of that name is declared, its constructor candidates are dropped so the type is the target.
    /// Returns memberCandidates unchanged when a snippet can point at the constructor, or when containerName
    /// names that type itself.
    /// </summary>
    public static List<SyntaxNodeCandidate> PreferTypeOverOwnConstructors(List<SyntaxNodeCandidate> allCandidates, List<SyntaxNodeCandidate> memberCandidates, string memberName, string? containerName, string? contextSnippet, string? lineBefore, string? lineAfter)
    {
        // The attribute paths used to keep constructors when a non-constructor shared the name; now only the constructors are dropped.
        if (!string.IsNullOrWhiteSpace(contextSnippet) || !string.IsNullOrWhiteSpace(lineBefore) || !string.IsNullOrWhiteSpace(lineAfter))
            return memberCandidates;

        if (containerName is not null)
        {
            var containerTypeName = containerName;
            var genericStart = containerTypeName.IndexOf('<');
            if (genericStart >= 0)
                containerTypeName = containerTypeName[..genericStart];
            var lastDot = containerTypeName.LastIndexOf('.');
            if (lastDot >= 0)
                containerTypeName = containerTypeName[(lastDot + 1)..];
            if (string.Equals(containerTypeName, memberName, StringComparison.Ordinal))
                return memberCandidates;
        }

        var hasType = allCandidates.Any(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum);
        return hasType ? memberCandidates.Where(c => c.Kind != CandidateKind.Constructor).ToList() : memberCandidates;
    }
}

/// <summary>
/// A closed set of declaration kinds recognized by ResolveCandidates, replacing the ad-hoc
/// per-call-site MemberDeclarationSyntax/BaseTypeDeclarationSyntax/EnumMemberDeclarationSyntax
/// switch statements previously duplicated across GetMemberName, GetContainerMembersAsync, and
/// FindImplementationsForMemberAsync (see docs/current/proposals/proposal_universal_symbol_resolver.md).
/// </summary>
public enum CandidateKind
{
    Method, Property, Field, Constructor, Event, Indexer,
    Class, Interface, Struct, Record, Enum, EnumMember, LocalFunction
}

/// <summary>
/// One syntax-level declaration matching a requested name in a single file, as returned by
/// ResolveCandidates. Unfiltered by kind or container -- callers narrow with ordinary LINQ over
/// Kind, rather than threading an extraFilter callback into the query itself.
/// </summary>
public sealed record SyntaxNodeCandidate(
    SyntaxNode Node,
    CandidateKind Kind,
    string Name,
    string? ContainingTypeName,
    int StartLine,
    int EndLine,
    /// <summary>First-line declaration text, for hints/diagnostics.</summary>
    string Preview,
    string? EnclosingMemberName = null);
