namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// A result that carries engine hint facts. Implementers mark both members <c>[JsonIgnore]</c> so they never reach the wire.
/// </summary>
public interface IHasFacts
{
    /// <summary>The facts the engine reported. Empty when there are none.</summary>
    IReadOnlyList<IEngineHint> Facts { get; }

    /// <summary>True once the facts have been rendered into the result's text (set by the hint applier).</summary>
    bool HintsRendered => false;
}
