using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>The description of what a rejected edit would affect, as a fragment of the rejection error.</summary>
/// <param name="Text">The text that goes into the rejection message; null when there is nothing to say.</param>
/// <param name="StructuredDetail">Wire-safe rows for the error's structured detail; null when there are none.</param>
/// <param name="Facts">Facts a layer above turns into hints; empty when there are none.</param>
public sealed record ImpactDescription(string? Text, IReadOnlyList<object>? StructuredDetail, IReadOnlyList<IEngineHint> Facts)
{
    /// <summary>No text, no rows and no facts.</summary>
    public static ImpactDescription Empty { get; } = new(null, null, []);
}
