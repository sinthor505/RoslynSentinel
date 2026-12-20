namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// An engine fact: a multi-variable field edit was refused because it would have removed sibling names that share the
/// declaration. Splitting the declaration into one declaration per name lets the refused edit run on one name alone.
/// The Rendering layer renders it into the split call; the fact itself carries no wording and names no tool.
/// </summary>
/// <param name="FilePath">The file that holds the declaration.</param>
/// <param name="OldContent">The declaration as it is now, from its doc comment or attribute lists to its end.</param>
/// <param name="NewContent">The same declaration once per variable, each on its own declaration line.</param>
/// <param name="Line">The 1-based line that <paramref name="OldContent"/> starts on.</param>
public sealed record FieldSplitHint(string FilePath, string OldContent, string NewContent, int Line) : IEngineHint;
