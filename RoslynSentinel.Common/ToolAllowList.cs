namespace RoslynSentinel.Common;

/// <summary>
/// Optional per-tool allow-list: <c>McpToolSchemaPatcher.ToolMethodsOf</c> keeps only the tool methods whose MCP
/// name is in <see cref="ToolNames"/>. The live surface is narrowed by <c>ToolSurfaceFilter</c> instead.
/// </summary>
[Obsolete("Use ToolSurfaceFilter")]
public sealed class ToolAllowList
{
    public IReadOnlySet<string> ToolNames { get; }

    public ToolAllowList(IEnumerable<string> toolNames)
    {
        ToolNames = new HashSet<string>(toolNames, StringComparer.Ordinal);
    }

    public bool Allows(string toolName) => ToolNames.Contains(toolName);
}
