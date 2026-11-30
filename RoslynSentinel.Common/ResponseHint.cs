namespace RoslynSentinel.Common;

/// <summary>Kind of typed advice carried on a response envelope.</summary>
public enum ResponseHintKind
{
    /// <summary>Suggests a specific follow-up tool call.</summary>
    NextCall,

    /// <summary>Tells the caller not to repeat the same call as-is.</summary>
    DoNotRepeat,

    /// <summary>Notes a limitation or assumption that applies to the result.</summary>
    Caveat
}

/// <summary>Typed advice for the caller, carried on the response envelope beside the success data.</summary>
/// <param name="Kind">What sort of advice this is.</param>
/// <param name="Text">Human-readable advice text. Must not embed absolute paths.</param>
public sealed record ResponseHint(ResponseHintKind Kind, string Text);
