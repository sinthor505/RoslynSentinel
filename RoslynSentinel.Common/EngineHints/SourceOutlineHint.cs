namespace RoslynSentinel.Common.EngineHints;

/// <summary>What the caller can learn from the outline of the file.</summary>
public enum SourceOutlinePurpose
{
    /// <summary>Whether the file parses.</summary>
    CheckParses,

    /// <summary>The line ranges in the file, for a request that takes a line number.</summary>
    LocateLines,

    /// <summary>The line range of each member.</summary>
    LocateMember,
}

/// <summary>
/// An engine fact: the structure of one file is what the next step needs. The Rendering layer renders it into the outline
/// call; the fact itself carries no wording and names no tool.
/// </summary>
/// <param name="FilePath">The file whose structure is needed.</param>
/// <param name="Purpose">What the outline is needed for.</param>
public sealed record SourceOutlineHint(string FilePath, SourceOutlinePurpose Purpose) : IEngineHint;
