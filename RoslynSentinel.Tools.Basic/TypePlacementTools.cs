using System.ComponentModel;

using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// Read-only project-level consumer and placement queries: <c>TypeConsumers</c> and <c>SuggestTypePlacement</c>.
/// Toolset projectAdmin; registration is added in later steps.
/// </summary>
[McpServerToolType]
public class TypePlacementTools
{
    private readonly TypePlacementImpl _impl;

    public TypePlacementTools(TypePlacementImpl impl)
    {
        _impl = impl;
    }

    [McpServerTool(Name = "TypeConsumers", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("TODO description (Step 11)")]
    public Task<SentinelCallToolResult<TypeConsumersResult, ResultError>> TypeConsumersTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("TODO (Step 11)")]
        [Consumes(DataTag.ProjectName)] string project,
        [Description("TODO (Step 11)")] ListAllKind[]? kinds = null,
        [Description("TODO (Step 11)")] bool includeTests = false,
        [Description("TODO (Step 11)")] string[]? treatAsTestProjects = null,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default) =>
        // TODO wire progress from requestParams via McpProgressAdapter (Step 11)
        _impl.TypeConsumersAsync(project, kinds, includeTests, treatAsTestProjects, null, cancellationToken);

    [McpServerTool(Name = "SuggestTypePlacement", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("TODO description (Step 11)")]
    public Task<SentinelCallToolResult<SuggestTypePlacementResult, ResultError>> SuggestTypePlacementTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        // deliberate deviation: a list parameter cannot carry [Consumes(DataTag.ProjectName)]
        [Description("TODO (Step 11)")] string[] projects,
        CancellationToken cancellationToken = default) =>
        _impl.SuggestTypePlacementAsync(projects, cancellationToken);
}
