using System.ComponentModel;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Server.Advanced.ServerControl;

/// <summary>
/// <c>McpToolsetControlTool</c>: switches tools on and off at runtime (by tool, class or toolset name) so a lean session
/// (<c>--mode claude-lean</c>, ~26 tools) can pull in the rest only when needed. Registered only in claude-lean
/// (see ServiceRegistrationExtensionsBasic); the state lives in <see cref="ToolSurfaceController"/> (ApplyNames),
/// names are resolved by <see cref="ToolsetService"/>, and the SDK turns the collection change into <c>tools/list_changed</c>.
/// proposal_reduce_tool_schema_token_cost.md, Step 4b stage 2.
/// </summary>
[McpServerToolType]
public class ToolsetControlTools
{
    private readonly ToolsetService _toolsets;

    private readonly ILogger _logger;

    public ToolsetControlTools(ToolsetService toolsets, ILogger<ToolsetControlTools>? logger = null)
    {
        _toolsets = toolsets;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    [McpServerTool(Name = ToolSurfaceNames.ControlTool)]
    [Produces(DataTag.ResultOnly)]
    [Description("Enables or disables tools on this server's surface by tool, class or toolset name; McpToolSearch(mode: showList) lists every tool and whether it is active.")]
    public SentinelCallToolResult<object> McpToolsetControlTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Tool, class or toolset names.")] string[] names,
        [Description("true = add the named tools; false = remove them.")] bool enabled,
        CancellationToken cancellationToken = default)
    {
        _ = reason;
        cancellationToken.ThrowIfCancellationRequested();

        return ToolCall.Run<object>(ToolSurfaceNames.ControlTool, _logger, () => SwitchTools(names, enabled));
    }

    private object SwitchTools(string[] names, bool enabled)
    {
        ToolSurfaceChange change;
        try
        {
            change = _toolsets.SetEnabled(names ?? [], enabled);
        }
        catch (ToolsetValidationException ex)
        {
            var unknown = ex.Problems
                .Select(p => p.Candidates.Count > 0
                    ? $"'{p.Name}' (closest: {string.Join(", ", p.Candidates)})"
                    : $"'{p.Name}'")
                .ToList();
            var listHint = ToolCallHint.Call(ToolSurfaceNames.SearchTool, ("mode", "showList"));
            throw new InvalidArgumentException(
                $"Not a tool, class or toolset name: {string.Join(", ", unknown)}. Nothing was changed. " +
                $"names takes tool names (for example Git), class names (for example GitTools) or toolset names. {listHint} lists the declared tools.");
        }
        catch (InvalidOperationException)
        {
            throw new OperationBlockedException(
                FailureCode.ToolsetsUnavailable,
                "This server cannot switch tools at runtime (no mutable tool collection or enabled-name filter). " +
                "A server started in a mode with a mutable tool collection, such as --mode claude-lean, can switch tools at runtime.");
        }

        var state = change.Enabled ? "on" : "off";
        var summary = change.Changed
            ? $"Tools {string.Join(", ", change.Names)} are now {state}: {change.AddedTools.Count} tool(s) added, {change.RemovedTools.Count} removed."
            : $"Tools {string.Join(", ", change.Names)} were already {state}; nothing changed.";
        if (change.Refused.Count > 0)
        {
            summary += $" Not applied: {string.Join(", ", change.Refused)}.";
        }

        if (change.Changed)
        {
            summary += " A server started by the launcher saves the enabled tools per Claude Code tab and restores them after a restart, a /mcp reconnect or a tab resume; other servers start from --toolsets. A client that does not refresh its tool list after this call needs a /mcp reconnect.";
        }

        return change.WithOtherData([new OtherDataItem(OtherDataItem.Sources.McpToolsetControl, summary)]);
    }
}
