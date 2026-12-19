namespace RoslynSentinel.Common.ToolSurface;

/// <summary>One toolset definition as read from JSON or an inline list.</summary>
/// <param name="Name">The toolset name.</param>
/// <param name="Description">Optional human-readable description.</param>
/// <param name="Extends">Names of toolsets this one includes.</param>
/// <param name="Tools">Tool names or class wildcards this toolset adds.</param>
/// <param name="Exclude">Tool names this toolset removes after extends and tools are applied.</param>
public sealed record ToolsetDefinition(string Name, string? Description, IReadOnlyList<string> Extends,
    IReadOnlyList<string> Tools, IReadOnlyList<string> Exclude);

/// <summary>Where a resolved tool surface came from.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ToolSurfaceSource { Shipped, File, Inline, ModeAlias }

/// <summary>The kind of problem found while loading or resolving a toolset.</summary>
public enum ToolsetProblemKind { UnknownName, UnknownToolset, Cycle, InvalidJson, MissingFile, EmptyList,
    WildcardOutsideTools, MoreThanOneSource }

/// <summary>One problem found in a toolset definition.</summary>
/// <param name="Kind">The problem kind.</param>
/// <param name="Name">The offending name.</param>
/// <param name="Source">The file path or setting that supplied the definition.</param>
/// <param name="Line">The 1-based line in the source, when known.</param>
/// <param name="Candidates">Suggested valid names, when the problem is an unknown name.</param>
public sealed record ToolsetProblem(ToolsetProblemKind Kind, string Name, string Source, int? Line,
    IReadOnlyList<string> Candidates);

/// <summary>The result of resolving a toolset definition to concrete tool names.</summary>
/// <param name="ToolsetName">The name of the root toolset.</param>
/// <param name="Source">Where the definition came from.</param>
/// <param name="EnabledToolNames">Tool names enabled by the resolved toolset.</param>
/// <param name="LockedToolNames">Tool names that cannot be toggled at runtime.</param>
public sealed record ToolsetResolveResult(string ToolsetName, ToolSurfaceSource Source,
    IReadOnlySet<string> EnabledToolNames, IReadOnlySet<string> LockedToolNames);

/// <summary>What one toolset surface change did, shaped for the McpToolsetControl output.</summary>
/// <param name="Names">The toolset names the call addressed.</param>
/// <param name="Enabled">Whether the toolsets are on after the call.</param>
/// <param name="Changed">False when the call was a no-op.</param>
/// <param name="AddedTools">Tools added to the live surface by this call.</param>
/// <param name="RemovedTools">Tools removed from the live surface by this call.</param>
/// <param name="Refused">Names the call could not apply.</param>
/// <param name="ActiveTools">Every tool on the live surface after the call, sorted.</param>
public sealed record ToolSurfaceChange(IReadOnlyList<string> Names, bool Enabled, bool Changed,
    IReadOnlyList<string> AddedTools, IReadOnlyList<string> RemovedTools, IReadOnlyList<string> Refused,
    IReadOnlyList<string> ActiveTools,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOperationResult, IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Always false: a surface change is not an error.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => false;

    /// <summary>Success when the surface changed, AlreadyInState otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => Changed ? ResultStatus.Success : ResultStatus.AlreadyInState;

    /// <summary>No error code.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => null;

    /// <summary>No message.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => null;
}

/// <summary>Supplies the tools declared by the server, used to expand wildcards and validate names.</summary>
public interface IDeclaredToolCatalog
{
    /// <summary>Maps each declared tool name to the class that declares it.</summary>
    IReadOnlyDictionary<string, string> ClassByTool { get; }

    /// <summary>The class names that a wildcard entry expands to.</summary>
    IReadOnlySet<string> WildcardClasses { get; }
}

/// <summary>Thrown when a toolset definition has one or more problems.</summary>
/// <param name="problems">The problems found.</param>
public sealed class ToolsetValidationException(IReadOnlyList<ToolsetProblem> problems)
    : Exception($"{problems.Count} toolset problem(s).")
{
    /// <summary>The problems found.</summary>
    public IReadOnlyList<ToolsetProblem> Problems { get; } = problems;
}

/// <summary>Well-known names used by the toolset surface.</summary>
public static class ToolSurfaceNames
{
    /// <summary>The server status tool.</summary>
    public const string StatusTool = "McpServerStatus";

    /// <summary>The toolset control tool.</summary>
    public const string ControlTool = "McpToolsetControl";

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
