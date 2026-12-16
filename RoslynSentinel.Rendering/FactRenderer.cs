using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Rendering;

/// <summary>Renders one kind of engine fact into a response hint.</summary>
public interface IFactRenderer
{
    /// <summary>The fact type this renderer handles.</summary>
    Type FactType { get; }

    /// <summary>One sample fact per key of <see cref="FactType"/>; empty when the renderer declares none.</summary>
    IReadOnlyList<IEngineHint> Samples { get; }

    /// <summary>Renders the fact for the given call context into zero or more hints; empty, never null, when no hint applies.</summary>
    /// <param name="fact">The fact to render; must be of <see cref="FactType"/>.</param>
    /// <param name="context">Per-call render inputs.</param>
    IReadOnlyList<ResponseHint> Render(IEngineHint fact, RenderContext context);
}

// The base class and IFactRenderer share this file on purpose: the explicit interface implementation is the only bridge between them.
/// <summary>Typed base for fact renderers; subclasses implement the strongly typed Render.</summary>
/// <typeparam name="TFact">The engine fact type this renderer handles.</typeparam>
public abstract class FactRenderer<TFact> : IFactRenderer
    where TFact : IEngineHint
{
    /// <inheritdoc />
    public Type FactType => typeof(TFact);

    /// <summary>One sample fact per key of the handled fact type; empty when the renderer declares none.</summary>
    protected virtual IReadOnlyList<TFact> SampleFacts => [];

    /// <inheritdoc />
    IReadOnlyList<IEngineHint> IFactRenderer.Samples => SampleFacts.Cast<IEngineHint>().ToList();

    /// <inheritdoc />
    IReadOnlyList<ResponseHint> IFactRenderer.Render(IEngineHint fact, RenderContext context) => Render((TFact)fact, context);

    /// <summary>Renders a fact of the handled type for the given call context.</summary>
    /// <param name="fact">The typed fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected abstract IReadOnlyList<ResponseHint> Render(TFact fact, RenderContext context);
}
