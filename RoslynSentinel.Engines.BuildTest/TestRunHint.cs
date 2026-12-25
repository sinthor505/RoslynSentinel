using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>The situation a <see cref="TestRunHint"/> reports. Names are situations, not wording.</summary>
public enum TestRunHintKey
{
    /// <summary>The filter matched no test.</summary>
    ZeroMatch,

    /// <summary>The filter matched no test on the fast suite, which also skips OutOfProcess fixtures.</summary>
    ZeroMatchFastSuite,

    /// <summary>Every test the filter matched was skipped on the fast suite.</summary>
    AllSkipped,

    /// <summary>At least one project did not complete its run (timeout, hang or no TRX).</summary>
    IncompleteRun,

    /// <summary>The test adapter rejected the filter expression.</summary>
    RejectedFilter,

    /// <summary>Tests failed; the first failing one can be run alone.</summary>
    RerunFirstFailure,
}

/// <summary>An engine fact about a RunTest outcome; the Rendering layer renders it into next-call hints.</summary>
public sealed record TestRunHint(TestRunHintKey Key, string Filter, ScopeLevel Scope = ScopeLevel.solution, string? ScopeName = null) : IEngineHint;
