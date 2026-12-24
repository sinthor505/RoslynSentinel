using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>How much work a compilation warm-up pass performs.</summary>
public enum CompilationWarmupDepth
{
    /// <summary>No warm-up pass runs.</summary>
    Off,

    /// <summary>Builds every project's compilation.</summary>
    Compilations,

    /// <summary>Builds every project's compilation and binds every tree's semantic model.</summary>
    Models,
}

/// <summary>What started a compilation warm-up pass.</summary>
public enum CompilationWarmupTrigger
{
    /// <summary>The solution was loaded.</summary>
    Load,

    /// <summary>The solution was reloaded after a workspace swap.</summary>
    Reload,
}

/// <summary>Lifecycle state of the compilation warm-up pass.</summary>
public enum CompilationWarmupState
{
    /// <summary>No pass has run for the current workspace.</summary>
    NotRun,

    /// <summary>The pass is building project compilations.</summary>
    RunningCompilations,

    /// <summary>The pass is binding semantic models.</summary>
    RunningModels,

    /// <summary>The pass finished.</summary>
    Completed,

    /// <summary>The pass was cancelled before it finished.</summary>
    Cancelled,

    /// <summary>The pass failed.</summary>
    Failed,
}

/// <summary>Counts and timings of a finished compilation warm-up pass.</summary>
/// <param name="ProjectsCompiled">Number of project compilations built.</param>
/// <param name="TreesBound">Number of syntax trees whose semantic model was bound.</param>
/// <param name="CompilationsMs">Elapsed milliseconds spent building compilations.</param>
/// <param name="ModelsMs">Elapsed milliseconds spent binding semantic models.</param>
public sealed record CompilationWarmupResult(int ProjectsCompiled, int TreesBound, long CompilationsMs, long ModelsMs) : IOperationSuccess;

/// <summary>Point-in-time view of the compilation warm-up pass for status reporting.</summary>
/// <param name="State">Current lifecycle state.</param>
/// <param name="Trigger">What started the current pass, or null when none has run.</param>
/// <param name="Depth">Depth the current pass was configured to run.</param>
/// <param name="StartedUtc">UTC start time of the current pass, or null when none has run.</param>
/// <param name="WorkspaceVersion">Workspace version the pass was started for.</param>
/// <param name="Result">Result of the last finished pass, or null when none has finished.</param>
public sealed record CompilationWarmupSnapshot(CompilationWarmupState State, CompilationWarmupTrigger? Trigger, CompilationWarmupDepth Depth, DateTime? StartedUtc, int WorkspaceVersion, CompilationWarmupResult? Result);
