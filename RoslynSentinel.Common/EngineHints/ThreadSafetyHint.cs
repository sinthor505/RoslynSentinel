using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Common.EngineHints;

/// <summary>The situation a <see cref="ThreadSafetyHint"/> reports. Names are situations, not wording.</summary>
public enum ThreadSafetyHintKey
{
    /// <summary>The method has no block body (expression-bodied or abstract), so there is no block to show.</summary>
    MethodHasNoBlockBody,
}

/// <summary>An engine fact about a thread-safety lookup; the Services layer renders it into a sentence.</summary>
public sealed record ThreadSafetyHint(ThreadSafetyHintKey Key, string FilePath, string MethodName) : IEngineHint;
