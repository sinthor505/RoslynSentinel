using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic;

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
    /// Builds the message for a container that could not be found, listing the type names the file
    /// actually declares. Names similar to the requested one come first and get a "Did you mean" retry line.
    /// </summary>
    /// <remarks>
    /// Replaces three identical <c>"// Container not found."</c> literals, which said nothing
    /// actionable and -> being prefixed with <c>//</c> -> read as commented-out code rather than an
    /// error. Listing the available names is the single most useful thing to return here: the
    /// caller's next move is always to pick one, and it also reveals a wrong-file mistake
    /// immediately. Generic spellings resolve, so a listed name can be given back verbatim; see
    /// <see cref="SyntaxTargetResolver.NormalizeTypeName"/>.
    /// </remarks>
    public static string BuildContainerNotFoundMessage(SyntaxNode root, string requestedName)
        => BuildContainerNotFoundMessage(root, requestedName, includeReportOption: true);

    /// <summary>
    /// Shared body of <see cref="SyntaxTargetResolver.BuildContainerNotFoundMessage(SyntaxNode, string)"/>. With
    /// <paramref name="includeReportOption"/> false the "does not exist" sentence is left out, for callers that
    /// append other-file hits (the type then exists).
    /// </summary>
    private static string BuildContainerNotFoundMessage(SyntaxNode root, string requestedName, bool includeReportOption)
    {
        var declared = root.DescendantNodes()
            .OfType<BaseTypeDeclarationSyntax>()
            .Select(t => t.Identifier.Text)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var reportOption = includeReportOption
            ? " " + SpeculativeAdvice.Resolve($"A type named '{requestedName}' that no file declares does not exist.")
            : string.Empty;

        if (declared.Count == 0)
        {
            return $"No type named '{requestedName}' was found - this file declares no types at all. " +
                   "Check the filePath." + reportOption;
        }

        // Similar names first (nearest first), then the rest in source order.
        var similar = NameCandidates.Rank(SyntaxTargetResolver.NormalizeTypeName(requestedName), declared, name => name)
            .Select(r => r.Item)
            .ToList();
        var ordered = similar.Concat(declared.Where(name => !similar.Contains(name, StringComparer.Ordinal))).ToList();
        var shown = ordered.Take(10).ToList();
        var suffix = ordered.Count > shown.Count ? $" (+{ordered.Count - shown.Count} more)" : "";
        var message = $"No type named '{requestedName}' was found in this file. Types declared here: " +
                      $"{string.Join(", ", shown)}{suffix}. Pass one of those as containerName - a type " +
                      "argument list is optional, so both 'Foo' and 'Foo<T>' resolve.";

        if (similar.Count > 0)
        {
            return message + string.Concat(similar.Select(name => $" Did you mean '{name}'? Retry with containerName: '{name}'."));
        }

        var outline = string.IsNullOrEmpty(root.SyntaxTree.FilePath)
            ? string.Empty
            : $" To list the file's types and members, call {ToolCallHint.Call("GetFileOutline", ("filePath", root.SyntaxTree.FilePath))}.";
        return message + " No type declared in this file has a similar name." + outline + reportOption;
    }

    /// <summary>
    /// Async form of <see cref="SyntaxTargetResolver.BuildContainerNotFoundMessage(SyntaxNode, string)"/>: the same message, plus a pointer to up to three
    /// other documents in the solution that declare a type with the same bare name. An other-file hit means the type
    /// exists, so the "does not exist" sentence is then left out.
    /// </summary>
    public static async Task<string> BuildContainerNotFoundMessageAsync(Solution solution, SyntaxNode root, string requestedName, CancellationToken cancellationToken)
    {
        var bareName = SyntaxTargetResolver.NormalizeTypeName(requestedName);
        var localPath = root.SyntaxTree.FilePath;
        var hits = new List<string>();
        foreach (var project in solution.Projects)
        {
            foreach (var document in project.Documents)
            {
                if (hits.Count >= 3)
                {
                    break;
                }

                if (document.FilePath != null && string.Equals(document.FilePath, localPath, PathComparison.Comparison))
                {
                    continue;
                }

                // Cheap text pre-filter: only parse documents that mention the name at all.
                var text = await document.GetTextAsync(cancellationToken);
                if (!text.ToString().Contains(bareName, StringComparison.Ordinal))
                {
                    continue;
                }

                var otherRoot = await document.GetSyntaxRootAsync(cancellationToken);
                var declares = otherRoot != null && otherRoot.DescendantNodes()
                    .OfType<BaseTypeDeclarationSyntax>()
                    .Any(t => t.Identifier.Text == bareName);
                if (declares)
                {
                    hits.Add(document.FilePath ?? document.Name);
                }
            }
        }

        if (hits.Count == 0)
        {
            return BuildContainerNotFoundMessage(root, requestedName, includeReportOption: true);
        }

        return BuildContainerNotFoundMessage(root, requestedName, includeReportOption: false) + $" A type named '{bareName}' is declared in {string.Join(", ", hits)}; pass that file's path as filePath.";
    }

    /// <summary>
    /// Returns the text after the last '.' that is outside angle brackets, so <c>Outer&lt;T&gt;.Inner&lt;U&gt;</c>
    /// yields <c>Inner&lt;U&gt;</c>. Returns the whole trimmed name when there is no such dot, and an empty
    /// string for a trailing dot.
    /// </summary>
    private static string LastSegment(string name)
    {
        var trimmed = name.Trim();
        var depth = 0;
        for (var i = trimmed.Length - 1; i >= 0; i--)
        {
            switch (trimmed[i])
            {
                case '>':
                    depth++;
                    break;
                case '<':
                    depth--;
                    break;
                case '.' when depth == 0:
                    return trimmed[(i + 1)..];
            }
        }

        return trimmed;
    }

    /// <summary>
    /// Strict container match: true when <paramref name="actualTypeName"/> equals the last segment of
    /// <paramref name="requestedContainer"/>, ignoring case and type-argument spelling.
    /// </summary>
    /// <remarks>
    /// A dotted request is compared by its last segment only, so <c>Outer.Inner</c> matches a type named
    /// <c>Inner</c>; the qualifier is not verified. A top-level declaration (null actual name) matches no container.
    /// </remarks>
    public static bool ContainingTypeMatches(string? actualTypeName, string requestedContainer)
    {
        var requested = LastSegment(requestedContainer);
        if (actualTypeName is null || requested.Length == 0)
        {
            return false;
        }

        return NormalizeTypeName(actualTypeName).Equals(NormalizeTypeName(requested), StringComparison.OrdinalIgnoreCase);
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
        return candidates.Where(c => c.Kind == CandidateKind.LocalFunction ? CandidateMatchesContainer(c, containerName) : ContainingTypeMatches(c.ContainingTypeName, containerName)).ToList();
    }

    /// <summary>
    /// Reports whether a candidate sits inside <paramref name="containerName"/>. For a local function the
    /// container may also name its enclosing member: <c>Outer</c> or <c>Type.Outer</c> matches a local
    /// function declared in method <c>Outer</c>. Every other kind compares the containing type only.
    /// </summary>
    public static bool CandidateMatchesContainer(SyntaxNodeCandidate candidate, string containerName)
    {
        if (candidate.Kind != CandidateKind.LocalFunction)
        {
            return ContainingTypeMatches(candidate.ContainingTypeName, containerName);
        }

        if (ContainingTypeMatches(candidate.ContainingTypeName, containerName))
        {
            return true;
        }

        var lastDot = containerName.LastIndexOf('.');
        var lastSegment = lastDot < 0 ? containerName : containerName.Substring(lastDot + 1);
        if (candidate.EnclosingMemberName is null || !lastSegment.Equals(candidate.EnclosingMemberName, StringComparison.Ordinal))
        {
            return false;
        }

        var prefix = lastDot < 0 ? null : containerName.Substring(0, lastDot);
        return prefix is null || ContainingTypeMatches(candidate.ContainingTypeName, prefix);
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
    /// Explains a strict container miss: names the types the file declares, where the member lives,
    /// and a retry call per container, plus the exact line range to read. Behind <see cref="BuildContainerMissDetailAsync"/>.
    /// </summary>
    /// <remarks>
    /// <paramref name="retryCallTemplate"/> is the whole call to retry, with placeholders <c>{file}</c>,
    /// <c>{member}</c> and <c>{container}</c>. A top-level declaration drops its container argument.
    /// Never throws for a bad <paramref name="containerName"/>.
    /// When <paramref name="containerNotFoundMessage"/> is supplied it replaces the file-local not-found text;
    /// null keeps <see cref="BuildContainerNotFoundMessage"/>.
    /// </remarks>
    private static (string Message, IReadOnlyList<AmbiguousCandidate> Candidates) BuildContainerMissDetailCore(
        SyntaxNode root, SourceText sourceText, string memberName, string containerName, string filePath,
        string retryCallTemplate, bool methodsOnly, bool includeTypeKinds, string? containerNotFoundMessage)
    {
        var containerExists = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
            .Any(t => SyntaxTargetResolver.ContainingTypeMatches(t.Identifier.Text, containerName));

        var listed = SyntaxTargetResolver.PreferNonInterfaceMember(SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName));
        if (!includeTypeKinds)
        {
            listed = listed.Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)).ToList();
        }

        if (methodsOnly)
        {
            listed = listed.Where(c => c.Kind is CandidateKind.Method or CandidateKind.Constructor).ToList();
        }

        var kindWord = methodsOnly ? "method or constructor" : includeTypeKinds ? "declaration" : "member";
        var parts = new List<string>
        {
            containerExists
                ? $"Type '{containerName}' declares no {kindWord} named '{memberName}' (searched the whole file '{filePath}'; type arguments optional, case ignored)."
                : containerNotFoundMessage ?? BuildContainerNotFoundMessage(root, containerName),
        };

        if (listed.Count > 0)
        {
            var entries = listed.Take(10).Select((c, i) =>
            {
                var label = c.ContainingTypeName is null ? $"(top level) {c.Preview}" : $"{c.ContainingTypeName}.{c.Preview}";
                return $"{i + 1}. {label} - lines {c.StartLine}-{c.EndLine}";
            });
            var more = listed.Count > 10 ? $" (+{listed.Count - 10} more)" : string.Empty;
            parts.Add($"'{memberName}' is declared in: {string.Join("; ", entries)}{more}.");
        }
        else
        {
            parts.Add($"No type in this file declares '{memberName}'; list the file's members with {ToolCallHint.Call("GetFileOutline", ("filePath", filePath))}.");
        }

        string Expand(string container, bool topLevel)
        {
            var text = topLevel
                ? System.Text.RegularExpressions.Regex.Replace(retryCallTemplate, @", \w+: ['""]\{container\}['""]", string.Empty)
                : retryCallTemplate;
            // ToolCallHint renders string values double-quoted with JSON escapes, so escape the substituted values to match.
            var escape = retryCallTemplate.Contains("\"{file}\"");
            string Fit(string value) => escape ? value.Replace("\\", "\\\\").Replace("\"", "\\\"") : value;
            return text.Replace("{file}", Fit(filePath)).Replace("{member}", Fit(memberName)).Replace("{container}", Fit(container));
        }

        if (listed.Count > 0)
        {
            var retries = listed
                .Where(c => c.ContainingTypeName is not null)
                .GroupBy(c => c.ContainingTypeName!)
                .Where(g => g.Count() == 1)
                .Take(3);
            foreach (var group in retries)
            {
                parts.Add($"Retry {Expand(group.Key, false)}.");
            }

            var topLevel = listed.Where(c => c.ContainingTypeName is null).ToList();
            if (topLevel.Count == 1)
            {
                parts.Add($"Retry {Expand(string.Empty, true)}; the declaration is top level, so omit the container.");
            }

            parts.Add($"To read exact lines: {ToolCallHint.Call("ReadFile", ("filePath", filePath), ("startLine", listed[0].StartLine.ToString()), ("endLine", listed[0].EndLine.ToString()))}.");
        }

        return (string.Join(" ", parts), SyntaxTargetResolver.BuildDeclarationCandidates(listed, sourceText, filePath));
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

    /// <summary>
    /// <see cref="SyntaxTargetResolver.BuildHintForCandidates"/> plus, for an "ambiguous" outcome over plain overloads or constructors of one type, the working next
    /// call. Member does not read a signature out of memberName (the lookup compares the bare identifier), so the call it names selects the
    /// overload by passing that overload's declaration line as contextSnippet. Falls back to the plain hint when the candidates are not all
    /// methods/constructors of one type, or no declaration line picks out a single candidate.
    /// </summary>
    public static string BuildOverloadHintForCandidates(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode, SourceText sourceText, string filePath, string operation, string memberName)
    {
        var hint = SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode);
        if (failureMode != "ambiguous" || candidates.Count < 2 || candidates.Any(c => c.Kind == CandidateKind.LocalFunction))
        {
            return hint;
        }

        if (!candidates.All(c => c.Node is MethodDeclarationSyntax or ConstructorDeclarationSyntax) || candidates.Select(c => c.ContainingTypeName).Distinct().Count() != 1)
        {
            return hint;
        }

        // The snippet lookup ignores whitespace and case, so compare the declaration lines the same way.
        var lines = candidates.Select(c => DeclarationLine(c.Node, sourceText)).ToList();
        var squeezed = lines.Select(l => string.Concat(l.Where(ch => !char.IsWhiteSpace(ch))).ToLowerInvariant()).ToList();
        if (squeezed.Any(s => s.Length == 0) || squeezed.Distinct().Count() != squeezed.Count)
        {
            return hint;
        }

        // The first candidate whose line is not contained in another candidate's line (Foo(int a) is inside Foo(int a, int b) only without the closing paren).
        var pick = Enumerable.Range(0, squeezed.Count).FirstOrDefault(i => !squeezed.Where((_, j) => j != i).Any(other => other.Contains(squeezed[i], StringComparison.Ordinal)), -1);
        if (pick < 0)
        {
            return hint;
        }

        var next = ToolCallHint.Next("Member", "to act on that overload; use another candidate's declaration line as contextSnippet for a different one.",
            ("filePath", filePath), ("operation", operation), ("memberName", memberName), ("contextSnippet", lines[pick]));
        return $"{hint} These {candidates.Count} candidates are overloads of '{memberName}' that differ by signature. A signature in memberName is not matched, so select one by passing its declaration line as contextSnippet. {next}";
    }

    private static string DeclarationLine(SyntaxNode node, SourceText sourceText)
    {
        var identifier = node switch
        {
            MethodDeclarationSyntax m => m.Identifier,
            ConstructorDeclarationSyntax c => c.Identifier,
            _ => default,
        };
        return identifier == default ? string.Empty : sourceText.Lines.GetLineFromPosition(identifier.SpanStart).ToString().Trim();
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
    /// Async entry point for the strict container-miss explanation. When the container is missing from
    /// this file, the not-found message also names up to three other solution files that declare a type with the
    /// same bare name (via <see cref="BuildContainerNotFoundMessageAsync"/>). Otherwise it is the plain container-miss result.
    /// </summary>
    public static async Task<(string Message, IReadOnlyList<AmbiguousCandidate> Candidates)> BuildContainerMissDetailAsync(
        Solution solution, SyntaxNode root, SourceText sourceText, string memberName, string containerName, string filePath,
        string retryCallTemplate, bool methodsOnly, bool includeTypeKinds = false, CancellationToken cancellationToken = default)
    {
        var containerExists = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
            .Any(t => SyntaxTargetResolver.ContainingTypeMatches(t.Identifier.Text, containerName));
        string? containerNotFoundMessage = containerExists
            ? null
            : await BuildContainerNotFoundMessageAsync(solution, root, containerName, cancellationToken);
        return BuildContainerMissDetailCore(root, sourceText, memberName, containerName, filePath, retryCallTemplate, methodsOnly, includeTypeKinds, containerNotFoundMessage);
    }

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
