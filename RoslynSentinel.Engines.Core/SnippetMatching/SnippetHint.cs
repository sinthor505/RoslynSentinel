using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.SnippetMatching;

/// <summary>The situation a <see cref="SnippetHint"/> reports. Names are situations, not wording.</summary>
public enum SnippetHintKey
{
    /// <summary>The edit's old content matched no text in the file.</summary>
    EditContentNoMatch,

    /// <summary>The candidate list was cut short, so more matches exist than are shown.</summary>
    CandidateTruncated,
}

/// <summary>An engine fact about a snippet match; the Services layer renders it into a sentence.</summary>
/// <param name="Key">The situation reported.</param>
public sealed record SnippetHint(SnippetHintKey Key) : IEngineHint;
