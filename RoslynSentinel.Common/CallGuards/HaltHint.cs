using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Common.CallGuards;

/// <summary>The next step a <see cref="HaltHint"/> reports for a halted or restricted state.</summary>
public enum HaltHintKey
{
    /// <summary>The workspace can be listed to get oriented.</summary>
    ListWorkspace,

    /// <summary>The batch-mutation breaker is open and can be reset.</summary>
    ResetMutationBreaker,
}

/// <summary>An engine fact about a circuit breaker or halt.</summary>
/// <param name="Key">The next step available.</param>
public sealed record HaltHint(HaltHintKey Key) : IEngineHint;
