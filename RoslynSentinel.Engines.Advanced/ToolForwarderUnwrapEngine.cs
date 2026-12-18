using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Advanced.Meta;

/// <summary>
/// Meta-tool engine for this repository's own conventions: plans the conversion of [McpServerTool] ToolCall
/// forwarders into plain returns and the wrapping of awaited test call sites in TestCall.Run.
/// </summary>
public class ToolForwarderUnwrapEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ToolForwarderUnwrapEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Plans the unwrap for a class. A null methodNames means every [McpServerTool] method of the class.
    /// The engine takes no error policy: it always returns every acceptable method's change, every refusal,
    /// and the test call sites it wraps or lists as manual.
    /// </summary>
    public Task<ToolForwarderUnwrapPlan> PlanAsync(
        FilePathWrapper filePath, string className, IReadOnlyList<string>? methodNames, CancellationToken cancellationToken = default)
    {
        _ = _workspaceManager;
        throw new NotImplementedException(); // TODO: implement (plan_tool_migration Step 3)
    }
}
