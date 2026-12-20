using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>One declaration a docCommentId resolved to: the symbol, the compilation it came from, its source files and the projects that can see it.</summary>
/// <param name="Symbol">The symbol, taken from the declaring project's compilation when one is known.</param>
/// <param name="Compilation">The compilation that owns <paramref name="Symbol"/>.</param>
/// <param name="DeclaringFilePaths">Sorted source file paths of the declaration; empty for a symbol with no source.</param>
/// <param name="SeenFromProjects">Names of every project whose compilation resolves the id to this declaration (the declaring projects and their consumers), in solution order.</param>
public sealed record ResolvedDeclaration(ISymbol Symbol, Compilation Compilation, IReadOnlyList<string> DeclaringFilePaths, IReadOnlyList<string> SeenFromProjects);

/// <summary>The declarations a docCommentId resolved to across the solution; several when two projects declare the same name.</summary>
public sealed record DocCommentIdResolveResult(string DocCommentId, IReadOnlyList<ResolvedDeclaration> Declarations)
{
    /// <summary>The only declaration, or null when there are none or several.</summary>
    public ResolvedDeclaration? Single => Declarations.Count == 1 ? Declarations[0] : null;

    /// <summary>
    /// Returns the only declaration; throws NotFoundException when there is none and AmbiguousTargetException (one candidate per declaration,
    /// ProjectNames set) when there are several. The latter carries one <see cref="RetryInputsHint"/> per declaration that a single project selects.
    /// </summary>
    /// <param name="parameterName">Wire name of the filter the retry sets (for example "projectFilter").</param>
    /// <param name="retryEffect">A sentence on what else the filter changes for this caller, added when a retry exists; null when nothing.</param>
    public ResolvedDeclaration RequireSingle(string parameterName, string? retryEffect = null)
    {
        if (Declarations.Count == 0)
        {
            throw new NotFoundException($"No declaration found for docCommentId '{DocCommentId}'.", MissingTargetKinds.Declaration, DocCommentId);
        }

        if (Declarations is [var only])
        {
            return only;
        }

        var candidates = new List<AmbiguousCandidate>(Declarations.Count);
        var retries = new List<IEngineHint>();
        foreach (var declaration in Declarations)
        {
            var filePath = "";
            var line = 0;
            var contextSnippet = "";
            var reference = declaration.Symbol.DeclaringSyntaxReferences.AnyOneOrDefault();
            if (reference is not null)
            {
                var lineIndex = reference.SyntaxTree.GetLineSpan(reference.Span).StartLinePosition.Line;
                filePath = reference.SyntaxTree.FilePath;
                line = lineIndex + 1;
                contextSnippet = reference.SyntaxTree.GetText().Lines[lineIndex].ToString().Trim();
            }

            candidates.Add(new AmbiguousCandidate(
                filePath,
                line,
                declaration.Symbol.Kind.ToString(),
                declaration.Symbol.ToDisplayString(),
                null,
                contextSnippet,
                null,
                true)
            {
                ProjectNames = declaration.SeenFromProjects,
            });

            // The retry must select this declaration alone, so it names a project that sees no other one; with none there is no retry.
            var ownProject = declaration.SeenFromProjects.FirstInOrderOrDefault(name =>
                Declarations.Count(other => other.SeenFromProjects.Contains(name, StringComparer.OrdinalIgnoreCase)) == 1);
            if (ownProject is not null)
            {
                retries.Add(new RetryInputsHint(new Dictionary<string, string> { [parameterName] = ownProject }, []));
            }
        }

        var projects = string.Join(", ", candidates.SelectMany(candidate => candidate.ProjectNames ?? []).Distinct(StringComparer.Ordinal));
        var unselectable = Declarations.Count - retries.Count;
        var advice = retries.Count == 0
            ? $"every project that sees one of them also sees another, so no {parameterName} value selects one."
            : $"pass {parameterName} naming one project."
                + (retryEffect is null ? "" : " " + retryEffect)
                + (unselectable == 0 ? "" : $" No {parameterName} value selects {unselectable} of them alone: every project that sees it also sees another.");
        var message = $"docCommentId '{DocCommentId}' is declared in {Declarations.Count} places (projects: {projects}); {advice}";
        throw new AmbiguousTargetException(message, candidates) { Facts = retries };
    }
}

/// <summary>Resolves a docCommentId against every project of a solution, keeping same-named declarations in different projects apart.</summary>
public static class DocCommentIdResolver
{
    /// <summary>
    /// One pass over the solution's projects collects every GetSymbolsForDeclarationId hit and groups hits by the sorted set of
    /// declaring file paths (a file linked into two projects is one declaration; a symbol with no source is keyed by assembly identity).
    /// <paramref name="projectFilter"/> keeps the declarations seen from at least one named project (names compared ignoring case).
    /// </summary>
    public static async Task<DocCommentIdResolveResult> ResolveAsync(Solution solution, string docCommentId, IReadOnlyCollection<string>? projectFilter, CancellationToken ct)
    {
        var groups = new Dictionary<string, Group>(StringComparer.Ordinal);
        var order = new List<Group>();

        foreach (var project in solution.Projects)
        {
            ct.ThrowIfCancellationRequested();
            var compilation = await project.GetCompilationAsync(ct).ConfigureAwait(false);
            if (compilation is null)
            {
                continue;
            }

            foreach (var symbol in DocumentationCommentId.GetSymbolsForDeclarationId(docCommentId, compilation))
            {
                var paths = symbol.DeclaringSyntaxReferences
                    .Select(reference => reference.SyntaxTree.FilePath)
                    .Where(path => !string.IsNullOrEmpty(path))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var key = paths.Count > 0
                    ? "files:" + string.Join("|", paths)
                    : "assembly:" + symbol.ContainingAssembly?.Identity;

                if (!groups.TryGetValue(key, out var group))
                {
                    group = new Group(paths);
                    groups[key] = group;
                    order.Add(group);
                }

                group.Projects.Add(project.Name);
                // Prefer the compilation that owns the symbol over one that only references it.
                var owns = SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly);
                if (group.Symbol is null || (owns && !group.Owned))
                {
                    group.Symbol = symbol;
                    group.Compilation = compilation;
                    group.Owned = owns;
                }
            }
        }

        var declarations = new List<ResolvedDeclaration>();
        foreach (var group in order)
        {
            if (projectFilter is { Count: > 0 } && !group.Projects.Any(name => projectFilter.Contains(name, StringComparer.OrdinalIgnoreCase)))
            {
                continue;
            }

            declarations.Add(new ResolvedDeclaration(group.Symbol!, group.Compilation!, group.Paths, group.Projects));
        }

        return new DocCommentIdResolveResult(docCommentId, declarations);
    }

    private sealed class Group(List<string> paths)
    {
        public List<string> Paths { get; } = paths;

        public List<string> Projects { get; } = [];

        public ISymbol? Symbol { get; set; }

        public Compilation? Compilation { get; set; }

        public bool Owned { get; set; }
    }
}
