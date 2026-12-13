using System.ComponentModel;

using Microsoft.Extensions.Logging;
using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// Read-only project-level consumer and placement queries: <c>TypeConsumers</c> and <c>SuggestTypePlacement</c>.
/// Toolset projectAdmin; registration is added in later steps.
/// </summary>
[McpServerToolType]
public class TypePlacementTools
{
    private const string UnusedMeaning = "no compile-time consumers";

    private readonly TypePlacementService _service;
    private readonly ILogger<TypePlacementTools> _logger;

    public TypePlacementTools(TypePlacementService service, ILogger<TypePlacementTools> logger)
    {
        _service = service;
        _logger = logger;
    }

    [McpServerTool(Name = "TypeConsumers", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description($"Finds the consumers of each type declared in a project and suggests where each type belongs. A consumer is any project that needs the type's assembly: a named use, a var or inferred use, or member access on a value of the type. Placement is one of {nameof(Placement.Stays)} (the declaring project is the only candidate), {nameof(Placement.Moves)} (other candidate projects exist), {nameof(Placement.Unused)} ({UnusedMeaning}), or {nameof(Placement.TestOnly)} (only test projects consume it and includeTests is false). placementCandidates are the declaring project and the projects that reach it, narrowest first; the narrowest project is the one every consumer sees. Test projects are always walked: includeTests only changes placement, and {nameof(Placement.TestOnly)} appears only when includeTests is false. treatAsTestProjects names helper projects (for example Tests.Support.*) to treat as test projects. Delegates are not listed. No downward moves are reported: outbound dependencies of a type are not analysed. Reflection and by-name uses are not checked. The result is a Groups summary (placement, candidates, type count) plus a pageable flat Types list. Cost: about 35 to 50 s on a project like RoslynSentinel.Common with tests (a measured floor).")]
    public Task<SentinelCallToolResult<TypeConsumersResult>> TypeConsumersTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Full project name of the declaring project whose types are analysed, matched case-insensitively.")]
        [Consumes(DataTag.ProjectName)] string project,
        [Description("Limits output rows to these kinds: class, interface, struct, record, enum, all. Null or all returns every kind. Planning always covers all kinds.")] ListAllKind[]? kinds = null,
        [Description("true = test projects count as consumers for placement. false = types consumed only by test projects are reported as TestOnly.")] bool includeTests = false,
        [Description("Full names of extra projects to treat as test projects, for example helper projects.")] string[]? treatAsTestProjects = null,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ModelContextProtocol.ProgressNotificationValue> progress = new Progress<ModelContextProtocol.ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ModelContextProtocol.ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        return ToolCall.RunAsync("TypeConsumers", _logger, () => _service.TypeConsumersAsync(project, kinds, includeTests, treatAsTestProjects, progress.ToEngineProgress(), cancellationToken));
    }

    [McpServerTool(Name = "SuggestTypePlacement", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Given projects that share a type, returns the narrowest project(s) every listed project sees, from the project reference graph; no code scan. Project names are full project names, matched case-insensitively.")]
    public Task<SentinelCallToolResult<SuggestTypePlacementResult>> SuggestTypePlacementTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        // deliberate deviation: a list parameter cannot carry [Consumes(DataTag.ProjectName)]
        [Description("Full project names of the projects that share the type, matched case-insensitively.")] string[] projects,
        CancellationToken cancellationToken = default) =>
        ToolCall.RunAsync("SuggestTypePlacement", _logger, () => _service.SuggestTypePlacementAsync(projects, cancellationToken));
}
