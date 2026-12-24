
namespace RoslynSentinel.Rendering;

/// <summary>Predicts, from the renderers' sample facts, which shared facts would render a hint naming a tool that is not callable.</summary>
public static class SharedFactSurfaceCheck
{
    /// <summary>Tells whether a fact type is shared between toolsets rather than owned by one tool. Shared facts come from RoslynSentinel.Common, RoslynSentinel.Engines.Core and any RoslynSentinel.Services.* assembly.</summary>
    /// <param name="factType">The fact type to classify.</param>
    /// <returns>True when the fact type is shared.</returns>
    public static bool IsSharedFact(Type factType)
    {
        var assemblyName = factType.Assembly.GetName().Name;
        return string.Equals(assemblyName, "RoslynSentinel.Common", StringComparison.Ordinal)
            || string.Equals(assemblyName, "RoslynSentinel.Engines.Core", StringComparison.Ordinal)
            || (assemblyName?.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal) ?? false);
    }

    /// <summary>Renders each renderer's sample facts and reports the hints that name a tool for which <paramref name="isCallable"/> is false.</summary>
    /// <param name="renderers">The renderers to check.</param>
    /// <param name="isCallable">Tells whether a tool name is callable in the active toolset.</param>
    /// <returns>The predicted gaps; empty when there are none.</returns>
    public static IReadOnlyList<HintGap> Check(IEnumerable<IFactRenderer> renderers, Func<string, bool> isCallable)
    {
        var gaps = new List<HintGap>();
        foreach (var renderer in renderers)
        {
            if (!IsSharedFact(renderer.FactType))
            {
                continue;
            }

            foreach (var sample in renderer.Samples)
            {
                var context = new RenderContext(null, isCallable);
                if (renderer.Render(sample, context).Count > 0)
                {
                    continue;
                }

                var probe = FactRenderDispatcher.ProbeZeroHintFact(renderer, sample, context);
                if (probe.Kind == HintGapKind.SurfaceGap)
                {
                    gaps.Add(new HintGap(renderer.FactType.Name, FactKeys.KeyOf(sample), HintGapKind.SurfaceGap, probe.Tools, null, 0));
                }
            }
        }

        return gaps;
    }
}
