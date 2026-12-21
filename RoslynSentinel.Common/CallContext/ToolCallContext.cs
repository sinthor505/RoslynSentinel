namespace RoslynSentinel.Common.CallContext;

/// <summary>
/// The per-call companion of <see cref="OperationContext"/> for MCP tool calls, where the operation name is the tool
/// name. Set by the request filter through <see cref="OperationContext.Set"/>. It adds no delivery state; the
/// delivery members stay on the base class for now.
/// </summary>
public sealed class ToolCallContext : OperationContext
{
    /// <summary>Creates the context for one tool call; the parameters are those of the base constructor.</summary>
    public ToolCallContext(string? agentId, string? agentType, string operationName, string? reason, long startSeq)
        : base(agentId, agentType, operationName, reason, startSeq)
    {
    }

    /// <summary>The tool-call context of the current async flow, or null when none is set or the current one is not a tool call.</summary>
    public static new ToolCallContext? Current => OperationContext.Current as ToolCallContext;
}
