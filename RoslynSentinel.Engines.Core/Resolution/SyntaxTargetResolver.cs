using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.Vocabulary;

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
    /// Splits the <c>Type.Member</c> spelling that outlines print into a bare name and its container. It splits only when
    /// <paramref name="memberName"/> has exactly one '.' not at either end, the dotted text resolves to nothing, the part after
    /// the dot resolves to something, and <paramref name="containerName"/> is blank or equals the part before the dot (so a
    /// conflicting prefix never selects a member of another type). Otherwise both inputs come back unchanged.
    /// </summary>
    public static MemberNameTarget SplitQualifiedMemberName(SyntaxNode root, SourceText sourceText, string memberName, string? containerName, CancellationToken cancellationToken = default)
    {
        var unchanged = new MemberNameTarget(memberName, containerName);
        var dotIndex = memberName.IndexOf('.');
        if (dotIndex <= 0 || dotIndex != memberName.LastIndexOf('.') || dotIndex == memberName.Length - 1)
        {
            return unchanged;
        }

        var prefix = memberName[..dotIndex];
        var suffix = memberName[(dotIndex + 1)..];
        var hasContainer = !string.IsNullOrWhiteSpace(containerName);
        if (hasContainer && !string.Equals(NormalizeTypeName(containerName!), NormalizeTypeName(prefix), StringComparison.Ordinal))
        {
            return unchanged;
        }

        if (ResolveCandidates(root, sourceText, memberName, cancellationToken, includeLocalFunctions: true).Count > 0
            || ResolveCandidates(root, sourceText, suffix, cancellationToken, includeLocalFunctions: true).Count == 0)
        {
            return unchanged;
        }

        return new MemberNameTarget(suffix, hasContainer ? containerName : prefix);
    }

    /// <summary>
    /// Refuses a <c>Type.Member</c> <paramref name="memberName"/> whose prefix names another type than <paramref name="containerName"/>,
    /// when the dotted text resolves to nothing and the bare member exists in one of the two: the error names both and carries one
    /// retry per type that declares the member. Returns otherwise, so the caller's own lookup reports the miss.
    /// </summary>
    public static void RequireNoContainerConflict(SyntaxNode root, SourceText sourceText, string memberName, string? containerName, CancellationToken cancellationToken = default)
    {
        var dotIndex = memberName.IndexOf('.');
        if (string.IsNullOrWhiteSpace(containerName) || dotIndex <= 0 || dotIndex != memberName.LastIndexOf('.') || dotIndex == memberName.Length - 1)
        {
            return;
        }

        var prefix = memberName[..dotIndex];
        var suffix = memberName[(dotIndex + 1)..];
        if (string.Equals(NormalizeTypeName(containerName), NormalizeTypeName(prefix), StringComparison.Ordinal)
            || ResolveCandidates(root, sourceText, memberName, cancellationToken, includeLocalFunctions: true).Count > 0)
        {
            return;
        }

        var candidates = ResolveCandidates(root, sourceText, suffix, cancellationToken, includeLocalFunctions: true);
        var declaring = new[] { containerName, prefix }
            .Where(type => FilterByContainingTypeStrict(candidates, type).Count > 0)
            .ToList();
        if (declaring.Count == 0)
        {
            return;
        }

        throw new NotFoundException(
            $"memberName '{memberName}' names the type '{prefix}' and containerName is '{containerName}'; no member is named '{memberName}' literally. "
            + $"'{suffix}' is declared in {string.Join(" and ", declaring.Select(type => $"'{type}'"))}.",
            MissingTargetKinds.Member, memberName)
        {
            Facts = [.. declaring.Select(type => new RoslynSentinel.Common.EngineHints.RetryInputsHint(new Dictionary<string, string> { ["memberName"] = suffix, ["containerName"] = type }, []))],
        };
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
    /// An explicit <c>preferredTarget: class</c> on a write path is a filter, never a fallback: when <paramref name="candidates"/>
    /// (the same-named declarations that passed the container filter) are not empty and none is a type declaration, throws
    /// <see cref="NotFoundException"/> (<see cref="MissingTargetKinds.Class"/>) carrying the declarations found as rows.
    /// Returns otherwise. Read callers keep their fallback and do not call this.
    /// </summary>
    public static void RequireTypeForExplicitClass(IReadOnlyList<SyntaxNodeCandidate> candidates, SourceText sourceText, string filePath, string targetName)
    {
        if (candidates.Count == 0
            || candidates.Any(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum))
        {
            return;
        }

        throw new NotFoundException(
            $"No type named '{targetName}' exists here, but other declarations of that name do (listed as candidates). Omit preferredTarget or pick the member with containerName or contextSnippet.",
            MissingTargetKinds.Class, targetName, candidates: BuildDeclarationCandidates(candidates, sourceText, filePath))
        {
            // The caller already asked for class, so the retry drops preferredTarget.
            Facts = [new RoslynSentinel.Common.EngineHints.RetryInputsHint(new Dictionary<string, string>(), ["preferredTarget"])],
        };
    }

    /// <summary>
    /// The member-read pick among same-named declarations. <c>constructor</c> is <see cref="PreferKind"/>. <c>class</c> keeps
    /// the types when there are any. Omitted (null) drops only a type's own constructors; with a snippet
    /// (<paramref name="hasSnippet"/>) they stay and come first, so a snippet inside one selects it.
    /// <c>PassedOver</c> holds the declarations the rule removed and <c>Rule</c> names it; both are empty when nothing was removed.
    /// </summary>
    public static (List<SyntaxNodeCandidate> Candidates, List<SyntaxNodeCandidate> PassedOver, string? Rule) SelectForRead(
        List<SyntaxNodeCandidate> candidates, PreferredTarget? preferredTarget, bool hasSnippet)
    {
        if (preferredTarget == PreferredTarget.constructor)
        {
            return (PreferKind(candidates, PreferredTarget.constructor), [], null);
        }

        var types = candidates.Where(c => c.Node is BaseTypeDeclarationSyntax).ToList();
        if (types.Count == 0)
        {
            return (candidates, [], null);
        }

        var ownConstructors = candidates.Where(c => c.Kind == CandidateKind.Constructor && types.Any(t => t.Node == c.Node.Parent)).ToList();
        var otherMatches = candidates.Except(types).Except(ownConstructors).ToList();
        if (preferredTarget == PreferredTarget.@class)
        {
            var classRule = otherMatches.Count > 0 ? RoslynSentinel.Engines.Core.Resolution.SelectionRules.TypeOverMembers
                : ownConstructors.Count > 0 ? RoslynSentinel.Engines.Core.Resolution.SelectionRules.TypeOverOwnConstructor
                : null;
            return (types, [.. otherMatches, .. ownConstructors], classRule);
        }

        if (hasSnippet)
        {
            return ([.. ownConstructors, .. otherMatches, .. types], [], null);
        }

        return (candidates.Except(ownConstructors).ToList(), ownConstructors,
            ownConstructors.Count > 0 ? RoslynSentinel.Engines.Core.Resolution.SelectionRules.TypeOverOwnConstructor : null);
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

        // Never falls back to the unfiltered candidates: a container the caller named must match, or the result is empty.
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

        var enclosingMember = declaration.Ancestors().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault();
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

    /// <summary>
    /// Builds the one <see cref="SyntaxNodeCandidate"/> for a declaration node: containing type, 1-based lines and a
    /// first-line preview. When <paramref name="kind"/> is null it comes from the node type; a variable declarator or an
    /// unknown node is a Field and a parameter (positional record property) is a Property.
    /// </summary>
    public static SyntaxNodeCandidate DescribeNode(SyntaxNode node, string name, SourceText sourceText, CandidateKind? kind = null, string? enclosingMemberName = null)
    {
        var lines = sourceText.Lines;
        var containingTypeName = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text;
        var startLine = lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
        var endLine = lines.GetLineFromPosition(node.Span.End).LineNumber + 1;
        var preview = node.ToString().Split('\n').FirstInOrder().Trim();
        if (preview.Length > 80)
        {
            preview = string.Concat(preview.AsSpan(0, 77), "...");
        }

        var resolvedKind = kind ?? node switch
        {
            MethodDeclarationSyntax => CandidateKind.Method,
            PropertyDeclarationSyntax => CandidateKind.Property,
            ParameterSyntax => CandidateKind.Property,
            ConstructorDeclarationSyntax => CandidateKind.Constructor,
            EventDeclarationSyntax or EventFieldDeclarationSyntax => CandidateKind.Event,
            IndexerDeclarationSyntax => CandidateKind.Indexer,
            ClassDeclarationSyntax => CandidateKind.Class,
            InterfaceDeclarationSyntax => CandidateKind.Interface,
            StructDeclarationSyntax => CandidateKind.Struct,
            RecordDeclarationSyntax => CandidateKind.Record,
            EnumDeclarationSyntax => CandidateKind.Enum,
            LocalFunctionStatementSyntax => CandidateKind.LocalFunction,
            EnumMemberDeclarationSyntax => CandidateKind.EnumMember,
            _ => CandidateKind.Field,
        };
        return new SyntaxNodeCandidate(node, resolvedKind, name, containingTypeName, startLine, endLine, preview, enclosingMemberName);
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
    /// With <paramref name="hasContextSnippet"/> the list is returned unchanged: the snippet decides between a
    /// local function and a same-named enclosing member.
    /// </summary>
    public static List<SyntaxNodeCandidate> PreferMembersOverLocalFunctions(List<SyntaxNodeCandidate> candidates, bool hasContextSnippet = false)
    {
        if (hasContextSnippet)
        {
            return candidates;
        }

        var hasLocalFunction = candidates.Any(c => c.Kind == CandidateKind.LocalFunction);
        var hasOtherKind = candidates.Any(c => c.Kind != CandidateKind.LocalFunction);
        if (!hasLocalFunction || !hasOtherKind)
        {
            return candidates;
        }

        return candidates.Where(c => c.Kind != CandidateKind.LocalFunction).ToList();
    }

    private static bool IsTypeCandidateKind(CandidateKind kind) =>
        kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum;

    /// <summary>
    /// The candidate a snippet position belongs to: among the candidates containing the position, the innermost
    /// (smallest span), restricted to the same type/non-type side as the first containing candidate so a type
    /// still beats its own constructor. Equal spans keep the earlier candidate.
    /// </summary>
    private static SyntaxNodeCandidate? PickInnermostContaining(IReadOnlyList<SyntaxNodeCandidate> candidates, int position)
    {
        SyntaxNodeCandidate? best = null;
        var firstIsType = false;
        foreach (var c in candidates)
        {
            if (!c.Node.Span.Contains(position))
            {
                continue;
            }

            if (best == null)
            {
                best = c;
                firstIsType = IsTypeCandidateKind(c.Kind);
                continue;
            }

            if (IsTypeCandidateKind(c.Kind) == firstIsType && c.Node.Span.Length < best.Node.Span.Length)
            {
                best = c;
            }
        }

        return best;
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
            .Select(c => $"Also a local function '{c.Name}' inside {c.ContainingTypeName}.{c.EnclosingMemberName} (lines {c.StartLine}-{c.EndLine}); containerName \"{c.EnclosingMemberName}\" selects it.");
        return string.Join(" ", lines);
    }

    /// <summary>
    /// The one shadowed local function of <paramref name="candidates"/> whose enclosing member, passed as containerName,
    /// selects it alone. Null when nothing is shadowed, several local functions are, or that container also matches
    /// another candidate: the caller then has no verified retry.
    /// </summary>
    public static SyntaxNodeCandidate? FindSelectableShadowedLocalFunction(IReadOnlyList<SyntaxNodeCandidate> candidates)
    {
        if (candidates.Where(c => c.Kind == CandidateKind.LocalFunction).ToList() is not [var local]
            || candidates.Count == 1
            || string.IsNullOrEmpty(local.EnclosingMemberName))
        {
            return null;
        }

        return FilterByContainerKeepingNamedType(candidates.ToList(), local.EnclosingMemberName, preferType: false) is [var only] && only.Node == local.Node
            ? local
            : null;
    }

    /// <summary>The sentence that ends every ambiguity message: the retry calls are on the candidate rows.</summary>
    public const string CandidateCallSentence = "Each candidate's call selects it.";

    /// <summary>The one fact sentence for a name that matches several declarations.</summary>
    public static string AmbiguityMessage(string name, int count) => $"'{name}' matches {count} {(count == 1 ? "declaration" : "declarations")}. {CandidateCallSentence}";

    /// <summary>
    /// The ambiguity for a per-item report, which carries no candidate rows: the fact without the pointer to their calls,
    /// followed by where the candidates are declared.
    /// </summary>
    public static string DescribeAmbiguityWithLocations(AmbiguousTargetException ambiguity)
    {
        var fact = ambiguity.Message.Replace(" " + CandidateCallSentence, string.Empty);
        return ambiguity.Candidates is not { Count: > 0 } rows
            ? fact
            : $"{fact} Declared at {string.Join(", ", rows.Select(r => $"{r.FilePath}:{r.Line}"))}.";
    }

    /// <summary>
    /// The one formatter for hint messages over a list of <see cref="SyntaxNodeCandidate"/> records,
    /// for every member, type and enum-member lookup. This is the formatter for all hintBuilder callbacks
    /// passed to <see cref="ResolveBySnippetOrThrow"/>. It states the fact only: the candidates and the retry call
    /// for each travel in the structured rows.
    /// </summary>
    public static string BuildHintForCandidates(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode)
    {
        if (candidates is not [var first, ..])
        {
            return $"contextSnippet {failureMode}: no candidates found.";
        }

        return AmbiguityMessage(first.Name, candidates.Count);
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
    /// they need over the returned list (see PreferConstructorOverType, SelectForRead,
    /// FilterByContainingTypeStrict, ResolveBySnippetOrThrow below).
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

        void Add(SyntaxNode node, CandidateKind kind, string candidateName, string? enclosingMemberName = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(DescribeNode(node, candidateName, sourceText, kind, enclosingMemberName));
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
                var enclosingMember = localFunction.Ancestors().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault();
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

        return recordSymbol.GetMembers(parameter.Identifier.ValueText).OfType<IPropertySymbol>().ExactlyOneOrDefault();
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
    /// Throws NotFoundException (snippet matched nothing) or AmbiguousTargetException (2+ snippet
    /// matches, a null snippet with 2+ candidates, or the single match fell outside every candidate), each carrying the hintBuilder-produced
    /// message. Callers catch SentinelException and copy ex.ErrorCode onto their result.
    /// Every supplied non-blank snippet is validated, including against a lone candidate.
    /// </summary>
    public static SyntaxNodeCandidate? ResolveBySnippetOrThrow(
        List<SyntaxNodeCandidate> candidates,
        SourceText sourceText,
        string? contextSnippet,
        string? lineBefore,
        string? lineAfter,
        Func<List<SyntaxNodeCandidate>, List<int>, string, string> hintBuilder, string? filePath = null)
    {
        return ResolveBySnippetWithWarning(
            candidates, sourceText, contextSnippet, lineBefore, lineAfter, hintBuilder, filePath).Candidate;
    }

    /// <summary>
    /// Same resolution and exceptions as <see cref="ResolveBySnippetOrThrow"/>; the Warning slot is always null here
    /// (kept for the tuple shape). Candidate is null only when there are no candidates.
    /// A null contextSnippet with more than one candidate throws AmbiguousTargetException instead of returning the first candidate.
    /// </summary>
    public static (SyntaxNodeCandidate? Candidate, string? Warning) ResolveBySnippetWithWarning(
        List<SyntaxNodeCandidate> candidates,
        SourceText sourceText,
        string? contextSnippet,
        string? lineBefore,
        string? lineAfter,
        Func<List<SyntaxNodeCandidate>, List<int>, string, string> hintBuilder, string? filePath = null)
    {
        // Rows come with every refusal, so a caller that passes no filePath still gets them from the tree's own path.
        filePath ??= candidates.AnyOneOrDefault()?.Node.SyntaxTree.FilePath is { Length: > 0 } treePath ? treePath : null;

        if (contextSnippet == null && candidates.Count > 1)
        {
            throw new AmbiguousTargetException(hintBuilder(candidates, [], "ambiguous"), filePath == null ? null : BuildDeclarationCandidates(candidates, sourceText, filePath));
        }

        if (contextSnippet == null || candidates.Count == 0)
        {
            return (candidates.ExactlyOneOrDefault(), null);
        }

        // A blank snippet cannot be validated against anything; with one candidate it is the same as no snippet.
        if (candidates is [var single] && string.IsNullOrWhiteSpace(contextSnippet))
        {
            return (single, null);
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
                lead: null, scope, hintBuilder(candidates, matchStarts, "not found"),
                filePath == null ? null : BuildDeclarationCandidates(candidates, sourceText, filePath));
        }

        var survivors = new List<(SyntaxNodeCandidate Candidate, SnippetMatch Match)>();
        var matchesWithCandidate = 0;
        foreach (var match in result.Matches)
        {
            var position = FirstNonWhitespacePosition(sourceText, match);
            var touched = TouchedCandidates(candidates, sourceText, match, PickInnermostContaining(candidates, position));
            if (touched.Count > 0)
            {
                matchesWithCandidate++;
            }

            foreach (var candidate in touched)
            {
                if (!survivors.Any(s => ReferenceEquals(s.Candidate, candidate)))
                {
                    survivors.Add((candidate, match));
                }
            }
        }

        if (survivors is [var survivor])
        {
            return (survivor.Candidate, null);
        }

        var outcome = result.Outcome == SnippetMatchOutcome.StillAmbiguous
            ? SnippetMatchOutcome.StillAmbiguous
            : SnippetMatchOutcome.Ambiguous;
        SnippetMatchResult Ambiguity(IReadOnlyList<SnippetMatch> matches) => SnippetMatchResult.WithAmbiguity(result, outcome, matches);

        var described = filePath == null ? null : BuildDeclarationCandidates(candidates, sourceText, filePath);
        var survivorCandidates = filePath == null ? null : BuildDeclarationRows(
            candidates.Select(c => (c, sourceText, filePath)).ToList(),
            survivors.Select(s => candidates.IndexOf(s.Candidate)).Take(10).ToList());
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
            PickInnermostContaining(candidates, position) is { } owner ? $"{owner.Kind} {owner.Name}" : null;

        var survivingMatches = survivors.Select(s => s.Match).Distinct().ToList();
        var outside = result.Matches.Count - matchesWithCandidate;
        var spanLead = survivingMatches.Count == 1
            ? $"contextSnippet spans more than one declaration: its match starts in {survivors[0].Candidate.Kind} {survivors[0].Candidate.Name} " +
              "and continues into " + string.Join(" and ", survivors.Skip(1).Select(s => $"{s.Candidate.Kind} {s.Candidate.Name}")) +
              ", so it does not select one of them."
            : null;
        throw ComposeFailure(
            SnippetErrorFormatter.Build(
                Ambiguity(survivingMatches), sourceText, contextSnippet,
                SnippetLookup.DefaultSnippetLabel, MemberNameAt),
            lead: spanLead,
            scope: outside > 0 ? $"{outside} further match(es) of contextSnippet lie outside the candidate declarations and are not listed." : null,
            hintBuilder(candidates, matchStarts, "ambiguous"), survivorCandidates);
    }

    /// <summary>
    /// The old single-candidate shortcut for the code-transform tools: with exactly one candidate and a non-null snippet, the
    /// candidate is returned without the snippet having to select it. A blank snippet is silent; a non-blank one that does not match
    /// inside the candidate returns a warning. Every other case takes the strict <see cref="ResolveBySnippetWithWarning"/> path.
    /// </summary>
    [Obsolete("D32: code-transform tools keep the single-candidate shortcut; remove with the tool")]
    public static (SyntaxNodeCandidate? Candidate, string? Warning) ResolveBySnippetTrustingSingleCandidate(
        List<SyntaxNodeCandidate> candidates,
        SourceText sourceText,
        string? contextSnippet,
        string? lineBefore,
        string? lineAfter,
        Func<List<SyntaxNodeCandidate>, List<int>, string, string> hintBuilder, string? filePath = null)
    {
        if (contextSnippet != null && candidates is [var only])
        {
            if (string.IsNullOrWhiteSpace(contextSnippet) || SnippetMatchesInside(sourceText, contextSnippet, lineBefore, lineAfter, only.Node.Span))
            {
                return (only, null);
            }

            return (only, $"contextSnippet did not match inside the only candidate declaration '{only.Name}'; it was ignored because there is exactly one candidate. Verify the edit targeted the member you intended.");
        }

        return ResolveBySnippetWithWarning(candidates, sourceText, contextSnippet, lineBefore, lineAfter, hintBuilder, filePath);
    }

    /// <summary>
    /// Structured candidates for an ambiguous member snippet: up to 10 declarations (Counted=true). Each carries its
    /// 1-based start line, kind, preview as the signature, and the trimmed first-line text; LineBefore is set only when
    /// that first-line text is not unique in the file. <c>Selections</c> are verified against
    /// <paramref name="declarations"/>, so pass every declaration the retry would choose among.
    /// Mirrors SymbolNavigationEngine.BuildAmbiguousCandidates.
    /// </summary>
    public static IReadOnlyList<AmbiguousCandidate> BuildDeclarationCandidates(
        IReadOnlyList<SyntaxNodeCandidate> declarations, SourceText sourceText, string filePath)
    {
        var all = declarations.Select(d => (d, sourceText, filePath)).ToList();
        return BuildDeclarationRows(all, Enumerable.Range(0, Math.Min(10, all.Count)).ToList());
    }

    /// <summary>
    /// Rows for the entries of <paramref name="all"/> listed in <paramref name="shown"/>; selector values are verified against
    /// all of <paramref name="all"/>, which may span several files.
    /// </summary>
    internal static IReadOnlyList<AmbiguousCandidate> BuildDeclarationRows(
        IReadOnlyList<(SyntaxNodeCandidate Declaration, SourceText Text, string FilePath)> all, IReadOnlyList<int> shown)
    {
        var everything = Enumerable.Range(0, all.Count).ToList();
        var snippetOwners = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        // The candidates a contextSnippet picks, by the ownership test of ResolveBySnippetWithWarning, over every file involved.
        List<int> SnippetOwners(string snippet, IReadOnlyList<int> among)
        {
            if (!snippetOwners.TryGetValue(snippet, out var owners))
            {
                owners = [];
                foreach (var file in everything.GroupBy(i => all[i].Declaration.Node.SyntaxTree))
                {
                    var text = all[file.AnyOne()].Text;
                    foreach (var match in SnippetLookup.Resolve(text, snippet).Matches)
                    {
                        var position = FirstNonWhitespacePosition(text, match);
                        var owner = file.Where(i => all[i].Declaration.Node.Span.Contains(position)).Take(1).ToList();
                        owners.AddRange(owner.Where(i => !owners.Contains(i)).ToList());
                        if (owner.Count == 0)
                        {
                            continue;
                        }

                        var fileCandidates = file.Select(i => all[i].Declaration).ToList();
                        var touched = TouchedCandidates(fileCandidates, text, match, all[owner[0]].Declaration);
                        owners.AddRange(file.Where(i => !owners.Contains(i) && touched.Any(t => ReferenceEquals(t.Node, all[i].Declaration.Node))).ToList());
                    }
                }

                snippetOwners[snippet] = owners;
            }

            return owners.Where(among.Contains).ToList();
        }

        IReadOnlyList<int> Narrow(RoslynSentinel.Common.Resolution.CandidateSelection selection)
        {
            IReadOnlyList<int> left = everything;
            if (selection.ContainerName is { } container)
            {
                left = left.Where(i => ContainerMatches(all[i].Declaration.Node, container)).ToList();
            }

            if (selection.Name is { } entry)
            {
                left = left.Where(i => all[i].Declaration.Node is BaseMethodDeclarationSyntax method && SignatureEntries.MatchesSignature(method, entry)).ToList();
            }

            return selection.ContextSnippet is { } snippet ? SnippetOwners(snippet, left) : left;
        }

        // The fully qualified name, with parameter types for a method or constructor.
        string FullSymbol(SyntaxNodeCandidate declaration)
        {
            var own = declaration.Node switch
            {
                BaseMethodDeclarationSyntax method => SignatureEntries.SignatureEntryOf(method) ?? declaration.Name,
                TypeDeclarationSyntax type => declaration.Name + type.TypeParameterList,
                _ => declaration.Name,
            };
            return FullContainer(declaration.Node) is { } container ? $"{container}.{own}" : own;
        }

        string? FullContainer(SyntaxNode node)
        {
            var chain = DeclarationChain(node, includeSelf: false);
            if (node is LocalFunctionStatementSyntax
                && node.Ancestors().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault() is { } member
                && GetMemberName(member) is { } enclosing)
            {
                chain.Add(enclosing);
            }

            return chain.Count == 0 ? null : string.Join(".", chain);
        }

        RoslynSentinel.Common.Resolution.CandidateSelection FullValues(int index)
        {
            var (declaration, text, _) = all[index];
            var node = declaration.Node;
            var container = FullContainer(node);
            var isOverload = node is BaseMethodDeclarationSyntax
                && everything.Any(i => i != index && all[i].Declaration.Node is BaseMethodDeclarationSyntax other && FullContainer(other) == container);

            SyntaxNode identified = node is BaseFieldDeclarationSyntax field
                ? SingleElement.OrAmbiguous(field.Declaration.Variables.Where(v => v.Identifier.Text == declaration.Name), "field declarator", declaration.Name) ?? node
                : node;
            var identifierLine = DeclarationLines.IdentifierLine(identified, text);
            var last = text.Lines.GetLineFromPosition(node.Span.End).LineNumber;
            string? snippet = null;
            for (var line = text.Lines.GetLineFromPosition(node.SpanStart).LineNumber; identifierLine.Length > 0 && line <= last; line++)
            {
                if (text.Lines[line].ToString().Trim() != identifierLine)
                {
                    continue;
                }

                snippet = CandidateSelectionBuilder.WidenedSnippet(
                    text,
                    CandidateSelectionBuilder.TrimmedLine(text, line),
                    s => SnippetOwners(s, everything) is [var only] && only == index);
                break;
            }

            return new RoslynSentinel.Common.Resolution.CandidateSelection
            {
                Name = isOverload ? SignatureEntries.SignatureEntryOf((BaseMethodDeclarationSyntax)node) : null,
                ContainerName = container,
                ContextSnippet = snippet,
            };
        }

        var selections = CandidateSelectionBuilder.Build(shown, FullValues, Narrow);
        var result = new List<AmbiguousCandidate>();
        for (var row = 0; row < shown.Count; row++)
        {
            var (c, sourceText, filePath) = all[shown[row]];
            var lines = sourceText.Lines;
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
                Symbol = FullSymbol(c),
                IsTopLevel = isTopLevel,
                ContainingNamespace = isTopLevel ? NamespaceOf(c.Node) : null,
                Selections = selections[row],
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
    private static SentinelException ComposeFailure(SentinelException formatted, string? lead, string? scope, string hint, IReadOnlyList<AmbiguousCandidate>? candidates = null)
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
            AmbiguousTargetException => new AmbiguousTargetException(message, candidates) { Facts = formatted.Facts },
            NotFoundException nf => new NotFoundException(message, nf.MissingTargetKind, nf.MissingTargetName, nf.Snippet, candidates ?? nf.Candidates) { Facts = formatted.Facts },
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
    /// The candidates one match touches, starting with <paramref name="owner"/>, the candidate holding the match's first
    /// non-blank character. Every other candidate whose span overlaps the match's visible range (that character to the
    /// match's last non-blank character) is added unless it nests with the owner: nested declarations are not separate
    /// choices. Returns an empty list when <paramref name="owner"/> is null.
    /// </summary>
    private static List<SyntaxNodeCandidate> TouchedCandidates(IReadOnlyList<SyntaxNodeCandidate> candidates, SourceText sourceText, SnippetMatch match, SyntaxNodeCandidate? owner)
    {
        var touched = new List<SyntaxNodeCandidate>();
        if (owner == null)
        {
            return touched;
        }

        touched.Add(owner);
        var position = FirstNonWhitespacePosition(sourceText, match);
        var last = Math.Min(sourceText.Length, match.Start + match.Length) - 1;
        while (last > position && char.IsWhiteSpace(sourceText[last]))
        {
            last--;
        }

        var visible = TextSpan.FromBounds(position, Math.Max(position, last) + 1);
        foreach (var c in candidates)
        {
            if (c.Node.Span.Contains(owner.Node.Span) || owner.Node.Span.Contains(c.Node.Span) || !c.Node.Span.OverlapsWith(visible))
            {
                continue;
            }

            touched.Add(c);
        }

        return touched;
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
    /// D38: <c>preferredTarget: constructor</c> where a type of that name passes the container filter and no constructor does
    /// throws <see cref="NotFoundException"/> (<see cref="MissingTargetKinds.Constructor"/>) naming the type. Any other
    /// preference, or no matching type, returns.
    /// </summary>
    public static void RequireDeclaredConstructor(List<SyntaxNodeCandidate> allNameCandidates, string memberName, string? containerName, PreferredTarget? preferredTarget)
    {
        if (preferredTarget != PreferredTarget.constructor)
        {
            return;
        }

        var filtered = SyntaxTargetResolver.FilterByContainerKeepingNamedType(allNameCandidates, containerName, preferType: false);
        if (filtered.Any(c => c.Kind == CandidateKind.Constructor))
        {
            return;
        }

        var type = filtered.FirstInOrderOrDefault(c => IsTypeKind(c.Kind));
        if (type is null)
        {
            return;
        }

        var declaresConstructor = type.Node is TypeDeclarationSyntax typeDeclaration && typeDeclaration.Members.OfType<ConstructorDeclarationSyntax>().Any();
        var why = declaresConstructor
            ? $"it declares a constructor, but containerName filtered it out (the constructor's container is the type name '{type.Name}')"
            : "it declares no constructor";
        throw new NotFoundException(
            $"No constructor '{memberName}' was found: type '{type.Name}' matches the name and container, but {why}. preferredTarget: class targets the type.",
            MissingTargetKinds.Constructor, memberName)
        {
            Facts = [new RoslynSentinel.Common.EngineHints.RetryInputsHint(new Dictionary<string, string> { ["preferredTarget"] = "class" }, [])],
        };
    }

    public static bool IsTypeKind(CandidateKind kind) =>
        kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum;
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
