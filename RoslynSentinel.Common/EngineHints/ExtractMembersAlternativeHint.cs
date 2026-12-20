namespace RoslynSentinel.Common.EngineHints;

/// <summary>Which member extraction was asked for and is not done by the refusing operation.</summary>
public enum ExtractMembersAlternativeKey
{
    /// <summary>Extracting into a new base class.</summary>
    Superclass,

    /// <summary>Moving members to another class.</summary>
    Class,
}

/// <summary>
/// An engine fact: the requested member extraction is done by other operations. The Rendering layer renders it into the
/// sentence naming them; the fact itself carries no wording and names no tool.
/// </summary>
/// <param name="Key">Which extraction was asked for.</param>
public sealed record ExtractMembersAlternativeHint(ExtractMembersAlternativeKey Key) : IEngineHint;
