namespace RoslynSentinel.Common.ToolSurface;

/// <summary>Well-known names used by the toolset surface.</summary>
// TODO: interim in Common (tool-surface names, child process): Engines.BuildTest (TestInstanceSurface, TestInstanceLauncher), SubAgent.Harness SubAgentChildServerLauncher and Utilities.PlanStepRunner RunnerOptions use it
public static class ToolSurfaceNames
{
    /// <summary>The server status tool.</summary>
    public const string StatusTool = "McpServerStatus";

    /// <summary>The toolset control tool.</summary>
    public const string ControlTool = "McpToolsetControl";

    /// <summary>The startup flag that switches tool, class or toolset names on, in addition to the surface.</summary>
    public const string AdditionalToolsFlag = "--additional-tools";

    /// <summary>The tool listing and schema lookup tool.</summary>
    public const string SearchTool = "McpToolSearch";

    /// <summary>The tools every surface serves (unless a toolset excludes one) and that cannot be disabled.</summary>
    public static readonly IReadOnlySet<string> AlwaysAvailable = new HashSet<string>([StatusTool, SearchTool], StringComparer.Ordinal);

    /// <summary>The wildcard entry that expands to every class in a Tools list.</summary>
    public const string Wildcard = "*";

    /// <summary>The claude-lean toolset name.</summary>
    public const string ClaudeLean = "claude-lean";

    /// <summary>The subagent-child toolset name.</summary>
    public const string SubAgentChild = "subagent-child";

    /// <summary>The planstep-runner toolset name.</summary>
    public const string PlanStepRunner = "planstep-runner";

    /// <summary>The eval-lean toolset name.</summary>
    public const string EvalLean = "eval-lean";

    /// <summary>The eval-full toolset name.</summary>
    public const string EvalFull = "eval-full";

    /// <summary>The inline source label.</summary>
    public const string Inline = "inline";
}
