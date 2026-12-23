using System.Runtime.CompilerServices;

using ModelContextProtocol.Server;

namespace RoslynSentinel.Server.Advanced.ToolSurface;

/// <summary>
/// Records which parameters were stripped from an MCP tool's schema, keyed by tool instance.
/// </summary>
public static class StrippedToolParameters
{
    // Keyed by instance identity, so a host never sees another host's strips and nothing needs clearing.
    private static readonly ConditionalWeakTable<McpServerTool, string[]> Table = new();

    /// <summary>Records the parameter names stripped from a tool.</summary>
    /// <param name="tool">The tool whose schema was patched.</param>
    /// <param name="parameterNames">The parameter names removed from its schema.</param>
    public static void Record(McpServerTool tool, IReadOnlyList<string> parameterNames)
    {
        Table.AddOrUpdate(tool, parameterNames.OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }

    /// <summary>Returns the parameter names recorded as stripped from a tool.</summary>
    /// <param name="tool">The tool to look up.</param>
    /// <returns>The stripped parameter names, or an empty list.</returns>
    public static IReadOnlyList<string> For(McpServerTool tool)
    {
        if (Table.TryGetValue(tool, out var names))
        {
            return names;
        }

        return [];
    }
}
