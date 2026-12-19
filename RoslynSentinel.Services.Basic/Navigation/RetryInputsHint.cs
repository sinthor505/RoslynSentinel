using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>
/// A fact: the caller's own call with these inputs set or removed is the next step.
/// The service reports the changed inputs; the renderer repeats the caller's call with them applied.
/// </summary>
/// <param name="Set">Input name to its new value, spelled as the tool's caller writes the name; replaces the original value or adds the input.</param>
/// <param name="Remove">Input names to drop from the caller's call, spelled as the tool's caller writes them.</param>
/// <param name="FirstHit">Text naming the first hit when the changed call was verified; null when it was not.</param>
public sealed record RetryInputsHint(IReadOnlyDictionary<string, string> Set, IReadOnlyList<string> Remove, string? FirstHit = null) : IEngineHint;
