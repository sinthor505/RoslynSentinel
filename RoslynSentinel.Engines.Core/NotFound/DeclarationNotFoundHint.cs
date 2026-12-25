using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>The situation a <see cref="DeclarationNotFoundHint"/> reports. Names are situations, not wording.</summary>
public enum DeclarationNotFoundHintKey
{
    /// <summary>The wanted name has no similar declared name in the file, so the file outline is the next lookup.</summary>
    NoSimilarName,

    /// <summary>The file declares no member of the wanted kind at all.</summary>
    NoneDeclared,
}

/// <summary>An engine fact about a declaration lookup; the Services layer renders it into a sentence.</summary>
/// <param name="Key">The situation reported.</param>
/// <param name="FilePath">The file the lookup searched.</param>
public sealed record DeclarationNotFoundHint(DeclarationNotFoundHintKey Key, string FilePath) : IEngineHint;
