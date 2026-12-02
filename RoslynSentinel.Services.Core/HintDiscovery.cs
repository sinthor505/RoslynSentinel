using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Core;

/// <summary>Finds the hint appliers and renderers by reflection (loading <c>RoslynSentinel.Services.Basic</c> by name).</summary>
public static class HintDiscovery
{
    /// <summary>Every <see cref="IResultHintApplier{TResult}"/> implementation for <paramref name="resultType"/>; uniqueness tests assert <c>Count == 1</c>.</summary>
    public static IReadOnlyList<object> FindAppliers(Type resultType)
    {
        throw new NotImplementedException(); // TODO implement (Step 6)
    }

    /// <summary>Every <see cref="IEngineHintRenderer{TFact}"/> implementation for <paramref name="factType"/>; uniqueness tests assert <c>Count == 1</c>.</summary>
    public static IReadOnlyList<object> FindRenderers(Type factType)
    {
        throw new NotImplementedException(); // TODO implement (Step 6)
    }

    /// <summary>One sentence per fact; a fact with no renderer is omitted after a warning, a null sentence is omitted silently.</summary>
    public static IReadOnlyList<string> RenderHints(IReadOnlyList<IEngineHint> hints)
    {
        throw new NotImplementedException(); // TODO implement (Step 6)
    }
}
