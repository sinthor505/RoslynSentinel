using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>The description of a compile validation failure: the caller-facing text and the typed facts behind its next steps.</summary>
/// <param name="Text">The text that goes into the rejection message.</param>
/// <param name="Facts">Facts a layer above turns into hints; empty when there are none.</param>
public sealed record ValidationFailureText(string Text, IReadOnlyList<IEngineHint> Facts)
{
    /// <summary>A description with no facts.</summary>
    public static ValidationFailureText TextOnly(string text) => new(text, []);
}
