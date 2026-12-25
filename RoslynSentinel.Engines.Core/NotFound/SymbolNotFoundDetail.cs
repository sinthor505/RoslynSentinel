using System.Text;

using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.Snippets;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>
/// One declared symbol offered as a "did you mean" candidate in a symbol-not-found error. <paramref name="Kind"/> uses
/// Search's symbolKind vocabulary (type, method, property, field, event); <paramref name="Container"/> is the containing
/// type's simple name, or the namespace for a top-level type; <paramref name="Distance"/> is the edit distance between
/// the wanted name and <paramref name="Name"/> (see <see cref="NameCandidates.Compare"/>).
/// </summary>
public sealed record SymbolCandidate(string Name, string Kind, string? Container, string? FilePath, int? Line, string? DocCommentId, int Distance);

/// <summary>
/// The shared text builder for "symbol not found" errors. <see cref="DescribeAsync"/> is the one entry point: it looks for
/// similarly named declared symbols in the projects the caller already filtered (this layer cannot see
/// SymbolLocation), lists them with retry facts, or, when none is similar, reports one orientation fact.
/// Syntax and symbols only; no tool is run or named here.
/// </summary>
public static class SymbolNotFoundDetail
{

    // Only the first candidates get a RetryTargetHint; a long list of them is noise.
    private const int CandidatesWithCall = 3;

    /// <summary>
    /// Collects declared named types, ordinary methods, properties (not indexers), fields (including constants and enum
    /// members) and events of the source symbols of <paramref name="searchedProjects"/> whose name is similar to
    /// <paramref name="wantedName"/> by the strict edit-distance rule (<see cref="NameCandidates.Rank{T}"/> with strict), same kind as <paramref name="symbolKind"/> first
    /// (when it is not "any"), then nearest, then in declaration walk order. Implicitly declared symbols and accessors are
    /// skipped; the same name, container and kind (overloads, partials) is listed once. Returns at most
    /// <paramref name="cap"/> candidates; empty for a wanted name shorter than 3 characters.
    /// </summary>
    public static async Task<IReadOnlyList<SymbolCandidate>> FindCandidatesAsync(
        IEnumerable<Project> searchedProjects, string wantedName, string symbolKind = "any", int cap = 3, CancellationToken cancellationToken = default)
    {
        var declared = new List<SymbolCandidate>();
        foreach (var project in searchedProjects)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
            if (compilation is null)
            {
                continue;
            }

            CollectNamespace(compilation.Assembly.GlobalNamespace, declared, cancellationToken);
        }

        // cap: int.MaxValue so the same-kind ordering below happens before the cap. strict: a solution-wide list has many names, and the
        // generous shared-prefix rule offered unrelated ones (ApplyLoyaltyBonus got ApplyDiscount and ApplyPercentage); MemberNotFoundDetail
        // and the file candidates keep the generous rule.
        var ranked = NameCandidates.Rank(wantedName, declared, c => c.Name, int.MaxValue, strict: true);
        var wantKind = !string.IsNullOrWhiteSpace(symbolKind) && !string.Equals(symbolKind, "any", StringComparison.OrdinalIgnoreCase);
        return ranked
            .OrderBy(r => wantKind && !string.Equals(r.Item.Kind, symbolKind, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(r => r.Distance)
            .Select(r => r.Item with { Distance = r.Distance })
            .DistinctBy(c => (c.Name, c.Container, c.Kind))
            .Take(Math.Max(cap, 0))
            .ToList();
    }

    /// <summary>
    /// Returns the declaring file of the type named by the last dotted segment of <paramref name="containerName"/>
    /// (case-sensitive, generic arity ignored) when exactly one type of that name is declared in
    /// <paramref name="searchedProjects"/>; null when none or several are. A partial type reports its first file.
    /// </summary>
    public static async Task<string?> FindContainerFileAsync(
        IEnumerable<Project> searchedProjects, string containerName, CancellationToken cancellationToken = default)
    {
        var wanted = LastSegmentWithoutArity(containerName);
        if (wanted.Length == 0)
        {
            return null;
        }

        var matches = new List<string?>();
        foreach (var project in searchedProjects)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
            if (compilation is null)
            {
                continue;
            }

            CollectTypesNamed(compilation.Assembly.GlobalNamespace, wanted, matches, cancellationToken);
        }

        return matches is [var onlyMatch] ? onlyMatch : null;
    }

    /// <summary>
    /// The one entry point for a symbol-not-found error, with typed facts instead of tool calls in the text. Splits <paramref name="query"/> into a
    /// container (text before the last '.', ignoring anything from the first '(') and a name. With candidates the message lists them (name, kind, container, file; with <paramref name="failedId"/> set also each
    /// docCommentId) and the first <see cref="CandidatesWithCall"/> give a <see cref="RetryTargetHint"/> (with <paramref name="failedId"/> as
    /// <see cref="RetryTargetHint.FailedValue"/> and the candidate's id as the corrected value). Without candidates a container file gives a
    /// <see cref="DeclarationNotFoundHint"/> (<see cref="DeclarationNotFoundHintKey.NoSimilarName"/>), else a <see cref="SymbolListHint"/>; a
    /// whole-solution miss on a current workspace reports no fact. No tool is named here: Rendering turns the facts into calls.
    /// </summary>
    public static async Task<NotFoundText> DescribeAsync(
        IReadOnlyCollection<Project> searchedProjects, string query, string symbolKind, string scopeDescription, string? projectName,
        string? failedId = null, bool wholeSolution = false, string? containingType = null, string? containerFilePath = null,
        CancellationToken cancellationToken = default)
    {
        var (container, name) = SplitQuery(query);
        var candidates = await FindCandidatesAsync(searchedProjects, name, symbolKind, cap: int.MaxValue, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (candidates.Count > 0)
        {
            // Container proximity: candidates declared in the named container's file are listed first. Up to 10 exact-name
            // ties; when fewer than 3 are exact, the nearest near names fill up to 3 shown in total.
            var knownContainer = containingType ?? container;
            var preferredFile = knownContainer is null
                ? null
                : await FindContainerFileAsync(searchedProjects, knownContainer, cancellationToken).ConfigureAwait(false);
            var ordered = preferredFile is null
                ? candidates
                : candidates.OrderBy(c => string.Equals(c.FilePath, preferredFile, StringComparison.Ordinal) ? 0 : 1).ToList();
            var exact = ordered.Where(c => c.Distance == 0).Take(10).ToList();
            var shown = exact.Count >= 3 ? exact : exact.Concat(ordered.Where(c => c.Distance > 0).Take(3 - exact.Count)).ToList();
            var message = DescribeCandidates(name, symbolKind, scopeDescription, shown, failedId, wholeSolution, knownContainer, candidates.Count - shown.Count);
            var retryFacts = shown
                .Take(CandidatesWithCall)
                .Select(c => (IEngineHint)new RetryTargetHint(
                    new CandidateSelection
                    {
                        Name = c.Name,
                        ContainerName = !string.IsNullOrEmpty(c.Container) && c.Kind != "type" ? c.Container : null,
                        FilePath = string.IsNullOrEmpty(c.FilePath) ? null : c.FilePath,
                    },
                    failedId is not null && !string.IsNullOrEmpty(c.DocCommentId) ? failedId : null,
                    failedId is not null && !string.IsNullOrEmpty(c.DocCommentId) ? c.DocCommentId : null))
                .ToList();
            return new NotFoundText(message, retryFacts);
        }

        var containerFile = container is null
            ? null
            : await FindContainerFileAsync(searchedProjects, container, cancellationToken).ConfigureAwait(false);
        var currentWholeSolution = wholeSolution && OperationContext.Current?.WorkspaceCurrent == true;
        string text;
        List<IEngineHint> facts = [];
        if (currentWholeSolution)
        {
            // Nothing narrowed the search and the workspace is current: the miss is settled, so no orientation fact.
            text = $"Symbol `{name}` does not exist in the solution. Searched {scopeDescription} (symbol kind: {symbolKind}); no symbol in the solution has a similar name.";
            var workspaceEffect = SpeculativeAdvice.Resolve(string.Empty);
            if (workspaceEffect.Length > 0)
            {
                text += " " + workspaceEffect;
            }
        }
        else
        {
            text = $"Symbol '{name}' ({symbolKind}) was not found in {scopeDescription}. No symbol in the solution has a similar name.";
            facts.Add(containerFile is not null
                ? new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, containerFile)
                : new SymbolListHint(ListAllKindFor(symbolKind), projectName));
            var effectFact = SpeculativeAdvice.Resolve(string.Empty);
            if (effectFact.Length > 0)
            {
                text += " " + effectFact;
            }
        }

        var inventory = await NotFoundMemberInventory.BuildAsync(searchedProjects, container, containingType, containerFilePath, cancellationToken).ConfigureAwait(false);
        return new NotFoundText(inventory is null ? text : text + " " + inventory, facts);
    }

    // The candidate text of DescribeAsync: one line per candidate, no calls (the facts carry them).
    private static string DescribeCandidates(
        string wantedName, string symbolKind, string scopeDescription, IReadOnlyList<SymbolCandidate> candidates,
        string? failedId, bool wholeSolution, string? containingType, int omittedCount)
    {
        var text = new StringBuilder();
        var exact = candidates.Any(c => c.Distance == 0);
        text.Append($"Symbol '{wantedName}' ({symbolKind})");
        if (containingType is not null)
        {
            text.Append($" in type '{containingType}'");
        }

        text.Append($" was not found in {scopeDescription}.");
        text.Append(exact ? $" '{wantedName}' is declared in:" : " Did you mean one of these?");
        foreach (var candidate in candidates)
        {
            text.Append($"\n  - {candidate.Name} ({candidate.Kind})");
            if (!string.IsNullOrEmpty(candidate.Container))
            {
                text.Append($" in {candidate.Container}");
            }

            if (!string.IsNullOrEmpty(candidate.FilePath))
            {
                text.Append($", {candidate.FilePath}");
            }

            if (failedId is not null && !string.IsNullOrEmpty(candidate.DocCommentId))
            {
                text.Append($", docCommentId '{candidate.DocCommentId}'");
            }
        }

        if (omittedCount > 0)
        {
            text.Append($"\n  (+{omittedCount} more not listed)");
        }

        if (wholeSolution && omittedCount == 0 && !exact)
        {
            text.Append(' ');
            text.Append(SpeculativeAdvice.Resolve("If none of these is the symbol you meant, it does not exist in this solution."));
        }
        else
        {
            var effectFact = SpeculativeAdvice.Resolve(string.Empty);
            if (effectFact.Length > 0)
            {
                text.Append(' ').Append(effectFact);
            }
        }

        return text.ToString();
    }

    // ListAll's kind values: all, namespace, class, interface, method, property, struct, record, enum, enum member, constructor,
    // field. It has no "type" or "event" kind, so those and "any" map to "all".
    private static string ListAllKindFor(string symbolKind) => symbolKind?.ToLowerInvariant() switch
    {
        "method" => "method",
        "property" => "property",
        "field" => "field",
        _ => "all",
    };

    // Splits at the last '.' outside angle brackets, so a dot inside generic arguments ("Box<A.B>") is not a container separator.
    internal static (string? Container, string Name) SplitQuery(string query)
    {
        var text = query ?? string.Empty;
        var paren = text.IndexOf('(');
        if (paren >= 0)
        {
            text = text[..paren];
        }

        text = text.Trim();
        var dot = -1;
        var depth = 0;
        for (var i = text.Length - 1; i >= 0; i--)
        {
            if (text[i] == '>')
            {
                depth++;
            }
            else if (text[i] == '<')
            {
                depth--;
            }
            else if (text[i] == '.' && depth <= 0)
            {
                dot = i;
                break;
            }
        }

        if (dot < 0)
        {
            return (null, text);
        }

        var container = text[..dot].Trim();
        return (container.Length == 0 ? null : container, text[(dot + 1)..].Trim());
    }

    // The last dotted segment of a type name without generic arguments ("Ns.Box<T>" -> "Box", "Box`1" -> "Box").
    private static string LastSegmentWithoutArity(string containerName)
    {
        var text = containerName ?? string.Empty;
        var angle = text.IndexOf('<');
        if (angle >= 0)
        {
            text = text[..angle];
        }

        var tick = text.IndexOf('`');
        if (tick >= 0)
        {
            text = text[..tick];
        }

        var dot = text.LastIndexOf('.');
        return (dot >= 0 ? text[(dot + 1)..] : text).Trim();
    }

    private static void CollectTypesNamed(INamespaceSymbol ns, string wanted, List<string?> matches, CancellationToken cancellationToken)
    {
        foreach (var member in ns.GetMembers())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (member is INamespaceSymbol child)
            {
                CollectTypesNamed(child, wanted, matches, cancellationToken);
            }
            else if (member is INamedTypeSymbol type)
            {
                CollectTypesNamed(type, wanted, matches);
            }
        }
    }

    private static void CollectTypesNamed(INamedTypeSymbol type, string wanted, List<string?> matches)
    {
        if (type.IsImplicitlyDeclared || FirstSourceLocation(type) is not { } location)
        {
            return;
        }

        if (string.Equals(type.Name, wanted, StringComparison.Ordinal))
        {
            matches.Add(location.SourceTree?.FilePath);
        }

        foreach (var nested in type.GetTypeMembers())
        {
            CollectTypesNamed(nested, wanted, matches);
        }
    }

    private static void CollectNamespace(INamespaceSymbol ns, List<SymbolCandidate> sink, CancellationToken cancellationToken)
    {
        foreach (var member in ns.GetMembers())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (member is INamespaceSymbol child)
            {
                CollectNamespace(child, sink, cancellationToken);
            }
            else if (member is INamedTypeSymbol type)
            {
                CollectType(type, sink);
            }
        }
    }

    private static void CollectType(INamedTypeSymbol type, List<SymbolCandidate> sink)
    {
        if (!TryDescribe(type, "type", sink))
        {
            return;
        }

        foreach (var member in type.GetMembers())
        {
            switch (member)
            {
                case INamedTypeSymbol nested:
                    CollectType(nested, sink);
                    break;
                case IMethodSymbol { MethodKind: MethodKind.Ordinary } method:
                    TryDescribe(method, "method", sink);
                    break;
                case IPropertySymbol { IsIndexer: false } property:
                    TryDescribe(property, "property", sink);
                    break;
                case IFieldSymbol field:
                    TryDescribe(field, "field", sink);
                    break;
                case IEventSymbol evt:
                    TryDescribe(evt, "event", sink);
                    break;
            }
        }
    }

    // Adds the symbol when it is declared in source and not compiler-generated; false when it was skipped.
    private static bool TryDescribe(ISymbol symbol, string kind, List<SymbolCandidate> sink)
    {
        if (symbol.IsImplicitlyDeclared || symbol.Name.Length == 0 || symbol.Name[0] == '<' || FirstSourceLocation(symbol) is not { } location)
        {
            return false;
        }

        var container = symbol.ContainingType is { } containingType
            ? containingType.Name
            : symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null;
        var line = location.SourceTree is null ? (int?)null : location.GetLineSpan().StartLinePosition.Line + 1;
        sink.Add(new SymbolCandidate(symbol.Name, kind, container, location.SourceTree?.FilePath, line, symbol.GetDocumentationCommentId(), 0));
        return true;
    }

    private static Location? FirstSourceLocation(ISymbol symbol) => symbol.Locations.FirstOrDefault(l => l.IsInSource);
}
