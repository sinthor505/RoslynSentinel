using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic;

/// <summary>The situation a <see cref="TestRunHint"/> reports. Names are situations, not wording.</summary>
public enum TestRunHintKey
{
    /// <summary>The filter matched no test.</summary>
    ZeroMatch,

    /// <summary>The filter matched no test on the fast suite, which also skips OutOfProcess fixtures.</summary>
    ZeroMatchFastSuite,

    /// <summary>Every test the filter matched was skipped on the fast suite.</summary>
    AllSkipped,
}

/// <summary>An engine fact about a RunTest outcome; the Rendering layer renders it into next-call hints.</summary>
public sealed record TestRunHint(TestRunHintKey Key, string Filter, ToolScope Scope = ToolScope.solution, string? ScopeName = null) : IEngineHint;
