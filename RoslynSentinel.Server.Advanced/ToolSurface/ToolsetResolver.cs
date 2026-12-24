using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Server.Advanced.ToolSurface;

/// <summary>Resolves a toolset definition's extends, tools and exclude lists into concrete tool names.</summary>
public static class ToolsetResolver
{
    /// <summary>Resolves a root toolset definition to its enabled and locked tool names.</summary>
    /// <param name="root">The root toolset definition.</param>
    /// <param name="source">Where the root definition came from.</param>
    /// <param name="loadByName">Loads a shipped toolset by name, or null when unknown.</param>
    /// <param name="catalog">The declared tool catalog.</param>
    public static ToolsetResolveResult Resolve(ToolsetDefinition root, ToolSurfaceSource source,
        Func<string, ToolsetDefinition?> loadByName, IDeclaredToolCatalog catalog)
    {
        var problems = new List<ToolsetProblem>();
        var enabled = WalkChain(root, loadByName, catalog, problems, out var locked);
        enabled.UnionWith(ToolSurfaceNames.AlwaysAvailable.Where(name => !locked.Contains(name)));

        if (problems.Count > 0)
        {
            throw new ToolsetValidationException(problems);
        }

        return new ToolsetResolveResult(root.Name, source, enabled, locked);
    }

    /// <summary>Resolves a list of toolset or tool names to the set of tool names they enable.</summary>
    /// <param name="names">The names to resolve.</param>
    /// <param name="loadByName">Loads a shipped toolset by name, or null when unknown.</param>
    /// <param name="catalog">The declared tool catalog.</param>
    public static IReadOnlySet<string> ResolveNames(IReadOnlyCollection<string> names,
        Func<string, ToolsetDefinition?> loadByName, IDeclaredToolCatalog catalog)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var problems = new List<ToolsetProblem>();
        foreach (var name in names)
        {
            if (catalog.ClassByTool.ContainsKey(name))
            {
                result.Add(name);
                continue;
            }

            var classTools = ClassTools(name, catalog);
            if (classTools.Count > 0)
            {
                result.UnionWith(classTools);
                continue;
            }

            var toolset = loadByName(name);
            if (toolset is not null)
            {
                result.UnionWith(WalkChain(toolset, loadByName, catalog, problems, out _));
                continue;
            }

            problems.Add(new ToolsetProblem(ToolsetProblemKind.UnknownName, name, ToolSurfaceNames.Inline, null,
                RankCandidates(name, DeclaredNames(catalog).Concat(ShippedNamesOrEmpty()))));
        }

        if (problems.Count > 0)
        {
            throw new ToolsetValidationException(problems);
        }

        return result;
    }

    /// <summary>True when <see cref="ResolveNames"/> reads <paramref name="name"/> as a toolset, not as a tool or class name.</summary>
    /// <param name="name">The requested name.</param>
    /// <param name="loadByName">Loads a shipped toolset by name, or null when unknown.</param>
    /// <param name="catalog">The declared tool catalog.</param>
    public static bool IsToolsetName(string name, Func<string, ToolsetDefinition?> loadByName, IDeclaredToolCatalog catalog) =>
        !catalog.ClassByTool.ContainsKey(name) && ClassTools(name, catalog).Count == 0 && loadByName(name) is not null;

    private static HashSet<string> WalkChain(ToolsetDefinition root, Func<string, ToolsetDefinition?> loadByName,
        IDeclaredToolCatalog catalog, List<ToolsetProblem> problems, out HashSet<string> locked)
    {
        var chain = new List<ToolsetDefinition>();
        WalkExtends(root, loadByName, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), chain, problems);

        var tools = new HashSet<string>(StringComparer.Ordinal);
        locked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in chain)
        {
            foreach (var entry in definition.Tools)
            {
                ExpandEntry(entry, false, definition.Name, catalog, tools, problems);
            }

            foreach (var entry in definition.Exclude)
            {
                ExpandEntry(entry, true, definition.Name, catalog, locked, problems);
            }
        }

        tools.ExceptWith(locked);
        return tools;
    }

    private static void WalkExtends(ToolsetDefinition definition, Func<string, ToolsetDefinition?> loadByName,
        HashSet<string> path, HashSet<string> done, List<ToolsetDefinition> chain, List<ToolsetProblem> problems)
    {
        chain.Add(definition);
        path.Add(definition.Name);
        foreach (var parent in definition.Extends)
        {
            if (path.Contains(parent))
            {
                problems.Add(new ToolsetProblem(ToolsetProblemKind.Cycle, parent, definition.Name, null,
                    Array.Empty<string>()));
                continue;
            }

            if (done.Contains(parent))
            {
                continue;
            }

            var loaded = loadByName(parent);
            if (loaded is null)
            {
                problems.Add(new ToolsetProblem(ToolsetProblemKind.UnknownToolset, parent, definition.Name, null,
                    Array.Empty<string>()));
                continue;
            }

            WalkExtends(loaded, loadByName, path, done, chain, problems);
        }

        path.Remove(definition.Name);
        done.Add(definition.Name);
    }

    private static void ExpandEntry(string entry, bool isExclude, string source, IDeclaredToolCatalog catalog,
        HashSet<string> into, List<ToolsetProblem> problems)
    {
        if (catalog.ClassByTool.ContainsKey(entry))
        {
            into.Add(entry);
            return;
        }

        var classTools = ClassTools(entry, catalog);
        if (classTools.Count > 0)
        {
            into.UnionWith(classTools);
            return;
        }

        if (entry == ToolSurfaceNames.Wildcard)
        {
            if (isExclude)
            {
                problems.Add(new ToolsetProblem(ToolsetProblemKind.WildcardOutsideTools, entry, source, null,
                    Array.Empty<string>()));
                return;
            }

            into.UnionWith(catalog.ClassByTool.Where(pair => catalog.WildcardClasses.Contains(pair.Value))
                .Select(pair => pair.Key));
            return;
        }

        problems.Add(new ToolsetProblem(ToolsetProblemKind.UnknownName, entry, source, null,
            RankCandidates(entry, DeclaredNames(catalog))));
    }

    private static List<string> ClassTools(string className, IDeclaredToolCatalog catalog) =>
        catalog.ClassByTool.Where(pair => string.Equals(pair.Value, className, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key).ToList();

    private static List<string> DeclaredNames(IDeclaredToolCatalog catalog) =>
        catalog.ClassByTool.Keys.Concat(catalog.ClassByTool.Values).Distinct(StringComparer.Ordinal).ToList();

    private static IReadOnlyList<string> RankCandidates(string wanted, IEnumerable<string> pool) =>
        NameCandidates.Rank(wanted, pool, name => name).Select(match => match.Item).ToList();

    private static IReadOnlyList<string> ShippedNamesOrEmpty() => ToolsetFileLoader.ShippedNames;
}
