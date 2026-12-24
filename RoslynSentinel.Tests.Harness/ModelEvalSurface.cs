using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Harness;

/// <summary>
/// Builds a ModelEval tool surface in code on top of a shipped toolset, for surfaces that have no toolset file
/// (plan_toolset_consumers_and_parameters D6). Pass the result to the resolved-surface registration overloads.
/// </summary>
public static class ModelEvalSurface
{
    // Must differ from the base name: a definition that extends its own name is a cycle.
    private const string NamePrefix = "modeleval-";

    /// <summary>
    /// Resolves <paramref name="baseToolset"/> plus <paramref name="additions"/> minus <paramref name="exclude"/>.
    /// Excluded names are locked: they are not served and cannot be enabled at run time.
    /// </summary>
    /// <exception cref="ToolsetValidationException">An unknown toolset, tool or class name.</exception>
    public static ToolsetResolveResult Resolve(string baseToolset,
        IReadOnlyList<string>? additions = null, IReadOnlyList<string>? exclude = null) =>
        Resolve([baseToolset], additions, exclude);

    /// <summary>As the single-base overload, for a surface that extends several shipped toolsets.</summary>
    /// <exception cref="ToolsetValidationException">An unknown toolset, tool or class name.</exception>
    public static ToolsetResolveResult Resolve(IReadOnlyList<string> baseToolsets,
        IReadOnlyList<string>? additions = null, IReadOnlyList<string>? exclude = null)
    {
        var definition = new ToolsetDefinition(
            NamePrefix + string.Join("-", baseToolsets), null, baseToolsets, additions ?? [], exclude ?? []);
        return ToolsetResolver.Resolve(definition, ToolSurfaceSource.Inline, ToolsetFileLoader.TryLoadShipped,
            DeclaredToolCatalog.Instance);
    }
}
