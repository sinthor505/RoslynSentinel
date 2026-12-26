using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.SubAgent;
using RoslynSentinel.SubAgent.Harness;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Hints;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Tools.SubAgent;

[McpServerToolType]
public class SubAgentTools
{
    private readonly SubAgentService _service;
    private readonly ILogger<SubAgentTools> _logger;

    public SubAgentTools(IWorkspaceManager workspaceManager, ILogger<SubAgentTools> logger, IBackgroundReloadSource? backgroundReloadSource = null)
    {
        _logger = logger;
        // TODO: SubAgentTools and SubAgentEvalTools still build their *Service here; register and inject them like the Basic/Advanced tool classes
        _service = new SubAgentService(workspaceManager, new AgentLoopSubAgentHarness(logger), logger, backgroundReloadSource);
    }

    [McpServerTool(Name = "SubAgent")]
    [Produces(DataTag.Report)]
    [Description("Runs a prompt against a real model on a model host in a fresh, worktree-isolated copy of the repo " +
        "(branched from committed HEAD) and returns the model's final message. General-purpose dispatch with no " +
        "build or test step. The worktree is deleted afterward, so any edits the model makes are discarded; only " +
        "its final message and a transcript path come back. The dispatched model is given the Claude tool " +
        "surface minus SubAgent and SubAgentEval, so it cannot dispatch further. Slow: builds a private server " +
        "before the model runs. Only usable when the loaded solution is the RoslynSentinel repo. Before any launch it " +
        "checks that the model host answers and lists the model, and refuses otherwise.")]
    public Task<SubAgentResult> SubAgentTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Full task text for the dispatched model, inlined by value - never a file path.")]
        string prompt,
        [Description("Name of a model already loaded on the model host, exactly as the host lists it (same value as --llm-model).")]
        string model,
        [Description("Required, no default. Per-turn output token ceiling sent to the model host. Size it for the prompt's expected reasoning load; too small truncates a turn mid-reasoning.")]
        int maxTokensPerTurn,
        [Description("Most model turns allowed. Omit for the default (25).")]
        int? turnCap = null,
        [Description("Wall-clock limit for the model run, in minutes. Omit for the default (10).")]
        int? wallClockCapMinutes = null,
        [Description("Text (default): the model's final message verbatim. Json: the prompt asks the model to end with a single JSON value; the message is still returned verbatim, unvalidated.")]
        SubAgentResponseFormat responseFormat = SubAgentResponseFormat.Text,
        [Description("Whether to dispose the worktree after the model run.")]
        bool disposeWorktree = true,
        [Description(SubAgentToolText.HostAliasDescription)]
        string? hostAlias = null,
        CancellationToken cancellationToken = default)
        => _service.SubAgent(reason, prompt, model, maxTokensPerTurn, turnCap, wallClockCapMinutes, responseFormat, disposeWorktree, hostAlias, ChildPromptPreamble(), cancellationToken);

    /// <summary>
    /// Goes in front of the task text both SubAgent tools send to the dispatched model; the child server
    /// launcher has already loaded the solution.
    /// </summary>
    internal static string ChildPromptPreamble() =>
        $"The solution is already loaded - do not call {ToolCallHint.Call("LoadSolution")} or {ToolCallHint.Call("ListWorkspaceSolutions")}, " +
        "go straight to reading/editing.\n\n";
}
