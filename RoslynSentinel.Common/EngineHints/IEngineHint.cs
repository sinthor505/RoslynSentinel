namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// Marker for a typed fact an engine reports about a situation (for example "the doc ID was not found"). A fact carries no
/// wording and names no tool; a renderer in the Services layer turns it into a sentence.
/// </summary>
public interface IEngineHint
{
}
