using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic;

/// <summary>The situation a <see cref="DocHint"/> reports. Names are situations, not wording.</summary>
public enum DocHintKey
{
    /// <summary>The ID is not a valid doc ID.</summary>
    InvalidDocId,

    /// <summary>A validate lookup found no doc with the ID.</summary>
    IdNotFound,

    /// <summary>A close lookup found no doc with the ID. Separate from <see cref="IdNotFound"/> because the sentences differ.</summary>
    CloseIdNotFound,
}

/// <summary>An engine fact about a doc lookup; the Services layer renders it into a sentence.</summary>
public sealed record DocHint(DocHintKey Key) : IEngineHint;
