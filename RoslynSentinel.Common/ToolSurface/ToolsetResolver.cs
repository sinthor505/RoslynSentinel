namespace RoslynSentinel.Common.ToolSurface;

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
        throw new NotImplementedException(); // TODO implement (Step 3)
    }

    /// <summary>Resolves a list of toolset or tool names to the set of tool names they enable.</summary>
    /// <param name="names">The names to resolve.</param>
    /// <param name="loadByName">Loads a shipped toolset by name, or null when unknown.</param>
    /// <param name="catalog">The declared tool catalog.</param>
    public static IReadOnlySet<string> ResolveNames(IReadOnlyCollection<string> names,
        Func<string, ToolsetDefinition?> loadByName, IDeclaredToolCatalog catalog)
    {
        throw new NotImplementedException(); // TODO implement (Step 3)
    }
}
