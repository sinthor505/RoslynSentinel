using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Common.NotFound;

/// <summary>The situation a <see cref="SolutionNotLoadedHint"/> reports.</summary>
public enum SolutionNotLoadedHintKey
{
    /// <summary>No solution is loaded.</summary>
    NotLoaded,

    /// <summary>The wait for a load in progress timed out; the load is still running.</summary>
    WaitTimedOut,

    /// <summary>A load exceeded its time limit and was cancelled.</summary>
    CancelledAfterTimeout,
}

/// <summary>An engine fact: the call could not run because no solution is loaded.</summary>
/// <param name="Key">The situation.</param>
/// <param name="TimeoutSeconds">For <see cref="SolutionNotLoadedHintKey.CancelledAfterTimeout"/>: the time limit, in seconds, to give the next load.</param>
/// <param name="SolutionPath">The solution to load, when it is known.</param>
public sealed record SolutionNotLoadedHint(SolutionNotLoadedHintKey Key, int? TimeoutSeconds = null, string? SolutionPath = null) : IEngineHint;
