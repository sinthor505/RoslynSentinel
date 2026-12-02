using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Core;

/// <summary>Turns one engine fact into a sentence.</summary>
public interface IEngineHintRenderer<in TFact> where TFact : IEngineHint
{
    /// <summary>The sentence for <paramref name="fact"/>, or null when the tool the sentence names is not callable on the active surface.</summary>
    string? Render(TFact fact);
}
