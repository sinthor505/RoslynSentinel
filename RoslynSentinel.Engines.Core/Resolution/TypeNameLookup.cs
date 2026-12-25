using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Resolution;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>The one type a name resolved to; <see cref="Selection"/> is set when a rule picked it among several.</summary>
public sealed record TypeLookup(INamedTypeSymbol Type, SelectionFact? Selection);

/// <summary>
/// The one lookup for "the type named X". Rules, in order: source declarations only; a dotted name is split at the last
/// dot outside angle brackets (<c>global::</c> means the global namespace); the dotted prefix and the container name must
/// both match the containing types or namespace; a bare name takes the non-generic type when one exists and
/// <c>Foo&lt;T&gt;</c> takes that arity; a declaration seen by several projects counts once (the first project in solution
/// order); partial parts are one type.
/// </summary>
public static class TypeNameLookup
{
    private const int MaxRows = 10;
    private const string TracePath = "type-name";
    private const string GlobalPrefix = "global::";

    /// <summary>Every type that passes the rules, possibly none. A blank container or project name does not filter.</summary>
    public static async Task<IReadOnlyList<INamedTypeSymbol>> FindCandidatesAsync(Solution solution, string typeName, string? containerName, string? projectName, Func<INamedTypeSymbol, bool>? kind, CancellationToken cancellationToken)
    {
        var (survivors, _, _) = await MatchAsync(solution, typeName, containerName, projectName, kind, cancellationToken);
        return survivors;
    }

    /// <summary>
    /// The one type that passes the rules. Throws <see cref="NotFoundException"/> for none (or an unknown project) and
    /// <see cref="AmbiguousTargetException"/> for several.
    /// </summary>
    public static async Task<TypeLookup> FindSingleAsync(Solution solution, string typeName, string? containerName, string? projectName, Func<INamedTypeSymbol, bool>? kind, CancellationToken cancellationToken)
    {
        var criteria = $"typeName={typeName}; containerName={containerName}; projectName={projectName}";
        if (!string.IsNullOrWhiteSpace(projectName) && !solution.Projects.Any(p => IsNamedProject(p, projectName)))
        {
            throw new NotFoundException(
                ProjectNotFoundDetail.Build(projectName, solution.Projects.Select(p => p.Name).ToList()),
                MissingTargetKinds.Project,
                projectName)
            {
                Trace = ResolutionTrace.Create(TracePath, criteria, 0, ResolutionOutcomes.NotFound, null),
            };
        }

        var (survivors, rejected, arityDropped) = await MatchAsync(solution, typeName, containerName, projectName, kind, cancellationToken);
        var excluded = arityDropped.Select(t => new ExcludedCandidate(Describe(t), SelectionRules.Arity)).ToList();
        var universe = survivors.Concat(rejected).Concat(arityDropped).ToList();

        if (survivors.Count == 1)
        {
            var type = survivors[0];
            if (excluded.Count == 0)
            {
                return new TypeLookup(type, null);
            }

            var others = await BuildRowsAsync(arityDropped, false, typeName, universe, kind, cancellationToken);
            var trace = ResolutionTrace.Create(TracePath, criteria, arityDropped.Count + 1, ResolutionOutcomes.Resolved, SelectionRules.Arity, excluded);
            return new TypeLookup(type, new SelectionFact(Describe(type), SelectionRules.Arity, others, trace));
        }

        if (survivors.Count == 0)
        {
            var rows = await BuildRowsAsync(rejected, false, typeName, universe, kind, cancellationToken);
            throw new NotFoundException(
                NotFoundMessage(solution, typeName, containerName, projectName, kind is not null, rejected),
                MissingTargetKinds.Type,
                typeName,
                candidates: rows.Count == 0 ? null : rows)
            {
                Trace = ResolutionTrace.Create(TracePath, criteria, 0, ResolutionOutcomes.NotFound, null),
            };
        }

        var candidates = await BuildRowsAsync(survivors, true, typeName, universe, kind, cancellationToken);
        throw new AmbiguousTargetException(AmbiguousMessage(typeName, survivors), candidates)
        {
            Trace = ResolutionTrace.Create(TracePath, criteria, survivors.Count, ResolutionOutcomes.Ambiguous, null, excluded),
        };
    }

    // Survivors pass every rule; rejected are same-named types that missed the container, kind or requested arity;
    // arityDropped are the generic types a bare name passed over for the non-generic one.
    private static async Task<(List<INamedTypeSymbol> Survivors, List<INamedTypeSymbol> Rejected, List<INamedTypeSymbol> ArityDropped)> MatchAsync(Solution solution, string typeName, string? containerName, string? projectName, Func<INamedTypeSymbol, bool>? kind, CancellationToken cancellationToken)
    {
        var (name, arity, prefix, isGlobal) = ParseTypeName(typeName);
        var matching = new List<INamedTypeSymbol>();
        var rejected = new List<INamedTypeSymbol>();
        if (name.Length == 0)
        {
            return (matching, rejected, []);
        }

        var seenDeclarations = new HashSet<string>(PathComparison.Comparer);
        foreach (var project in solution.Projects)
        {
            if (!string.IsNullOrWhiteSpace(projectName) && !IsNamedProject(project, projectName))
            {
                continue;
            }

            var declared = await SymbolFinder.FindSourceDeclarationsAsync(project, name, false, SymbolFilter.Type, cancellationToken);
            var types = declared.OfType<INamedTypeSymbol>()
                .Where(t => t.DeclaringSyntaxReferences.Length > 0)
                .OrderBy(t => t.DeclaringSyntaxReferences is [var first, ..] ? first.SyntaxTree.FilePath : string.Empty, PathComparison.Comparer)
                .ThenBy(t => t.DeclaringSyntaxReferences is [var first, ..] ? first.Span.Start : 0);
            foreach (var type in types)
            {
                var alreadySeen = false;
                foreach (var reference in type.DeclaringSyntaxReferences)
                {
                    var path = reference.SyntaxTree.FilePath;
                    if (!string.IsNullOrEmpty(path))
                    {
                        alreadySeen |= !seenDeclarations.Add($"{path}|{reference.Span.Start}|{reference.Span.Length}");
                    }
                }

                if (alreadySeen)
                {
                    continue;
                }

                (PassesRules(type, arity, prefix, isGlobal, containerName, kind) ? matching : rejected).Add(type);
            }
        }

        if (arity is null && matching.Any(t => t.Arity == 0))
        {
            return (matching.Where(t => t.Arity == 0).ToList(), rejected, matching.Where(t => t.Arity != 0).ToList());
        }

        return (matching, rejected, []);
    }

    private static bool IsNamedProject(Project project, string projectName)
        => string.Equals(project.Name, projectName, StringComparison.OrdinalIgnoreCase);

    // Arity is null for a bare name. Prefix is the part before the last dot outside angle brackets, null when undotted.
    private static (string Name, int? Arity, string? Prefix, bool IsGlobal) ParseTypeName(string typeName)
    {
        var text = typeName.Trim();
        var isGlobal = text.StartsWith(GlobalPrefix, StringComparison.Ordinal);
        if (isGlobal)
        {
            text = text[GlobalPrefix.Length..];
        }

        var depth = 0;
        var lastDot = -1;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '<':
                    depth++;
                    break;
                case '>':
                    depth--;
                    break;
                case '.' when depth == 0:
                    lastDot = i;
                    break;
            }
        }

        var segment = text[(lastDot + 1)..];
        var prefix = lastDot < 0 ? null : text[..lastDot];
        return (SyntaxTargetResolver.NormalizeTypeName(segment), ParseArity(segment), prefix, isGlobal);
    }

    private static int? ParseArity(string segment)
    {
        var backtick = segment.IndexOf('`');
        if (backtick > 0)
        {
            return int.TryParse(segment[(backtick + 1)..], out var count) ? count : null;
        }

        var open = segment.IndexOf('<');
        if (open <= 0 || !segment.EndsWith('>'))
        {
            return null;
        }

        var arity = 1;
        var depth = 0;
        foreach (var character in segment[(open + 1)..^1])
        {
            switch (character)
            {
                case '<':
                    depth++;
                    break;
                case '>':
                    depth--;
                    break;
                case ',' when depth == 0:
                    arity++;
                    break;
            }
        }

        return arity;
    }

    // For a global:: name the containing chain must be exactly the prefix, not merely end with it.
    private static bool IsAtExactChain(INamedTypeSymbol type, string? prefix)
    {
        var chainLength = 0;
        for (var container = type.ContainingSymbol; container is not null; container = container.ContainingSymbol)
        {
            if (container is INamedTypeSymbol or INamespaceSymbol { IsGlobalNamespace: false })
            {
                chainLength++;
            }
        }

        if (prefix is null)
        {
            return chainLength == 0;
        }

        var prefixLength = 1;
        var depth = 0;
        foreach (var character in prefix)
        {
            switch (character)
            {
                case '<':
                    depth++;
                    break;
                case '>':
                    depth--;
                    break;
                case '.' when depth == 0:
                    prefixLength++;
                    break;
            }
        }

        return chainLength == prefixLength && SyntaxTargetResolver.ContainerMatches(type, prefix);
    }

    private static string Describe(INamedTypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

    private static string ListTypes(IReadOnlyList<INamedTypeSymbol> types)
    {
        var listed = string.Join("; ", types.Take(MaxRows).Select(Describe));
        return types.Count > MaxRows ? $"{listed} (+{types.Count - MaxRows} more)" : listed;
    }

    private static string NotFoundMessage(Solution solution, string typeName, string? containerName, string? projectName, bool restrictedByKind, IReadOnlyList<INamedTypeSymbol> rejected)
    {
        var scope = string.IsNullOrWhiteSpace(projectName)
            ? $"the source of the {solution.ProjectIds.Count} loaded project(s)"
            : $"the source of project '{projectName}'";
        var container = string.IsNullOrWhiteSpace(containerName) ? string.Empty : $" with containerName '{containerName}'";
        var kindNote = restrictedByKind ? " of the kind this operation needs" : string.Empty;
        var message = $"No type '{typeName}'{container}{kindNote} was found in {scope}. Names are case-sensitive; types from referenced assemblies are not searched.";
        if (rejected.Count > 0)
        {
            return $"{message} Types with that name that do not match the requested container, type argument count or kind: {ListTypes(rejected)}.";
        }

        var widen = string.IsNullOrWhiteSpace(projectName) ? string.Empty : " Without projectName every loaded project is searched.";
        return $"{message} Check the spelling against the type declarations in the solution.{widen}";
    }

    // TODO: candidate selections never carry projectName, and containerName only for tools that take it, so the last
    // sentence stays the only statement of those selectors.
    private static string AmbiguousMessage(string typeName, IReadOnlyList<INamedTypeSymbol> types)
        => $"Type name '{typeName}' matches {types.Count} types: {ListTypes(types)}. "
            + "A dotted name (container.Type) or containerName selects by namespace or containing type; projectName selects by project.";

    // One row per type, from its first declaring part, anchored on the identifier line rather than an attribute line.
    // Selector values are verified against every same-named type found (universe), by the rules of this lookup.
    private static async Task<IReadOnlyList<AmbiguousCandidate>> BuildRowsAsync(IReadOnlyList<INamedTypeSymbol> types, bool counted, string typeName, IReadOnlyList<INamedTypeSymbol> universe, Func<INamedTypeSymbol, bool>? kind, CancellationToken cancellationToken)
    {
        var shown = types.Take(MaxRows).ToList();
        var selections = CandidateSelectionBuilder.Build<INamedTypeSymbol>(
            shown,
            type => RetryValues(type, typeName, universe),
            selection => Retry(universe, selection.Name ?? typeName, selection.ContainerName, kind));

        var rows = new List<AmbiguousCandidate>();
        for (var index = 0; index < shown.Count; index++)
        {
            var type = shown[index];
            var reference = type.DeclaringSyntaxReferences[0];
            var node = await reference.GetSyntaxAsync(cancellationToken);
            var text = await reference.SyntaxTree.GetTextAsync(cancellationToken);
            var identifierLine = 0;
            foreach (var location in type.Locations)
            {
                if (location.SourceTree == reference.SyntaxTree && reference.Span.Contains(location.SourceSpan))
                {
                    identifierLine = location.GetLineSpan().StartLinePosition.Line + 1;
                }
            }

            var declaration = SyntaxTargetResolver.DescribeNode(node, type.Name, text);
            if (identifierLine > 0)
            {
                declaration = declaration with { StartLine = identifierLine };
            }

            foreach (var row in SyntaxTargetResolver.BuildDeclarationCandidates([declaration], text, reference.SyntaxTree.FilePath))
            {
                rows.Add(row with { Kind = type.TypeKind.ToString().ToLowerInvariant(), Signature = Describe(type), Counted = counted, Selections = selections[index] });
            }
        }

        return rows;
    }

    // The types a retry with this name and container would be left with.
    private static List<INamedTypeSymbol> Retry(IReadOnlyList<INamedTypeSymbol> universe, string typeName, string? containerName, Func<INamedTypeSymbol, bool>? kind)
    {
        var (_, arity, prefix, isGlobal) = ParseTypeName(typeName);
        var matching = universe.Where(t => PassesRules(t, arity, prefix, isGlobal, containerName, kind)).ToList();
        return arity is null && matching.Any(t => t.Arity == 0) ? matching.Where(t => t.Arity == 0).ToList() : matching;
    }

    // A name is offered only when the one the caller wrote would not do: a dotted or arity-qualified spelling, a generic
    // type beside another arity, or a global-namespace type, which no containerName can name.
    private static RoslynSentinel.Common.Resolution.CandidateSelection RetryValues(INamedTypeSymbol type, string typeName, IReadOnlyList<INamedTypeSymbol> universe)
    {
        var chain = new List<string>();
        for (var container = type.ContainingSymbol; container is not null; container = container.ContainingSymbol)
        {
            if (container is INamedTypeSymbol or INamespaceSymbol { IsGlobalNamespace: false })
            {
                chain.Add(container.Name);
            }
        }

        chain.Reverse();
        var arityName = type.Arity == 0 ? type.Name : $"{type.Name}<{string.Join(", ", type.TypeParameters.Select(p => p.Name))}>";
        var (_, arity, prefix, isGlobal) = ParseTypeName(typeName);
        var respell = isGlobal || prefix is not null || arity is not null
            || (type.Arity != 0 && universe.Any(t => t.Arity != type.Arity));
        return new RoslynSentinel.Common.Resolution.CandidateSelection
        {
            Name = chain.Count == 0 ? GlobalPrefix + arityName : respell ? arityName : null,
            ContainerName = chain.Count == 0 ? null : string.Join(".", chain),
        };
    }

    private static bool PassesRules(INamedTypeSymbol type, int? arity, string? prefix, bool isGlobal, string? containerName, Func<INamedTypeSymbol, bool>? kind)
        => (kind is null || kind(type))
            && (isGlobal ? IsAtExactChain(type, prefix) : prefix is null || SyntaxTargetResolver.ContainerMatches(type, prefix))
            && (string.IsNullOrWhiteSpace(containerName) || SyntaxTargetResolver.ContainerMatches(type, containerName))
            && (arity is null || type.Arity == arity);
}
