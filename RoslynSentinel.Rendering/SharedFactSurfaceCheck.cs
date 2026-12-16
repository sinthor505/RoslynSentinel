using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Rendering;

/// <summary>Predicts, from the renderers' sample facts, which shared facts would render a hint naming a tool that is not callable.</summary>
public static class SharedFactSurfaceCheck
{
    /// <summary>Tells whether a fact type is shared between toolsets rather than owned by one tool.</summary>
    /// <param name="factType">The fact type to classify.</param>
    /// <returns>True when the fact type is shared.</returns>
    public static bool IsSharedFact(Type factType)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4b)
    }

    /// <summary>Renders each renderer's sample facts and reports the hints that name a tool for which <paramref name="isCallable"/> is false.</summary>
    /// <param name="renderers">The renderers to check.</param>
    /// <param name="isCallable">Tells whether a tool name is callable in the active toolset.</param>
    /// <returns>The predicted gaps; empty when there are none.</returns>
    public static IReadOnlyList<HintGap> Check(IEnumerable<IFactRenderer> renderers, Func<string, bool> isCallable)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4b)
    }
}
