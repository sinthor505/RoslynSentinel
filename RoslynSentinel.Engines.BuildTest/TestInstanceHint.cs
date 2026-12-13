using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>The situation a <see cref="TestInstanceHint"/> reports. Names are situations, not wording.</summary>
public enum TestInstanceHintKey
{
    /// <summary>The pid is not a test instance this server tracks.</summary>
    InstanceNotTracked,

    /// <summary>The loaded solution is not the RoslynSentinel development solution that a launch needs.</summary>
    NotDevelopmentSolution,

    /// <summary>The server build output a launch needs is missing.</summary>
    BuildOutputMissing,

    /// <summary>The build a launch needs failed.</summary>
    BuildFailed,

    /// <summary>A launched test instance is running and should be stopped when done.</summary>
    StopWhenDone,
}

/// <summary>An engine fact about a test instance outcome; the Rendering layer renders it into next-call hints.</summary>
public sealed record TestInstanceHint(TestInstanceHintKey Key, int? Pid = null) : IEngineHint;
