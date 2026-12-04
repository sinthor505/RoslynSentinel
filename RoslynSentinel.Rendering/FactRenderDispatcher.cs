using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Rendering;

/// <summary>Maps engine facts to response hints through the registered <see cref="IFactRenderer"/> instances.</summary>
public sealed class FactRenderDispatcher
{
    /// <summary>Creates a dispatcher over the given fact renderers.</summary>
    /// <param name="renderers">The renderers to route facts to, one or more per fact type.</param>
    public FactRenderDispatcher(IEnumerable<IFactRenderer> renderers) => throw new NotImplementedException(); // TODO implement (Step 5a)

    /// <summary>Renders the facts for one call into response hints.</summary>
    /// <param name="facts">The engine facts produced by the call.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <returns>The hints produced by the matching renderers, in fact order.</returns>
    public IReadOnlyList<ResponseHint> Render(IReadOnlyList<IEngineHint> facts, RenderContext context) => throw new NotImplementedException(); // TODO implement (Step 5a)

    /// <summary>Appends the hint sentences to a tool message.</summary>
    /// <param name="message">The tool's base message.</param>
    /// <param name="hints">The hints whose sentences are appended.</param>
    /// <returns>The message with the hint sentences appended.</returns>
    public static string AppendSentences(string message, IReadOnlyList<ResponseHint> hints) => throw new NotImplementedException(); // TODO implement (Step 5a)
}
