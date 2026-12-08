using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ModelContextProtocol.Server;
using RoslynSentinel.Common;

// ToolRegistry.cs - every registered tool, each built once on first use, ordered ordinal by declaring class name, then tool name (Q27).
namespace RoslynSentinel.Common.ToolSurface;

/// <summary>
/// Every registered tool, ordered ordinal by declaring class name then tool name. The names come from reflection; a tool
/// itself is built once, on first use, because building its JSON schema is the slow part and a server serves only a
/// fraction of the registered tools.
/// </summary>
public sealed class ToolRegistry
{
    /// <summary>Creates the registry over the service provider and the startup tool-type requests.</summary>
    public ToolRegistry(IServiceProvider services, IEnumerable<ToolSurfaceStartupRequest> requests)
    {
        _services = services;
        _requests = requests;
        _entries = new Lazy<(IReadOnlyList<(string ToolName, Lazy<McpServerTool> Tool)> Ordered, IReadOnlyDictionary<string, Lazy<McpServerTool>> ByName)>(Discover, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    private readonly IServiceProvider _services;
    private readonly IEnumerable<ToolSurfaceStartupRequest> _requests;
    private readonly Lazy<(IReadOnlyList<(string ToolName, Lazy<McpServerTool> Tool)> Ordered, IReadOnlyDictionary<string, Lazy<McpServerTool>> ByName)> _entries;

    /// <summary>All tools. Builds every tool that was not built yet; use <see cref="ToolsWhere"/> for a subset.</summary>
    public IReadOnlyList<McpServerTool> Tools => ToolsWhere(_ => true);

    /// <summary>The tools whose name <paramref name="include"/> accepts, in registry order. Builds only those.</summary>
    public IReadOnlyList<McpServerTool> ToolsWhere(Func<string, bool> include) =>
        _entries.Value.Ordered.Where(e => include(e.ToolName)).Select(e => e.Tool.Value).ToList();

    /// <summary>Whether a tool with the given name is registered. Never builds a tool.</summary>
    public bool IsRegistered(string toolName) => _entries.Value.ByName.ContainsKey(toolName);

    /// <summary>Returns the tool with the given name (building it on first use), or null when none is registered.</summary>
    public McpServerTool? Find(string toolName) => _entries.Value.ByName.TryGetValue(toolName, out var tool) ? tool.Value : null;

    private (IReadOnlyList<(string ToolName, Lazy<McpServerTool> Tool)> Ordered, IReadOnlyDictionary<string, Lazy<McpServerTool>> ByName) Discover()
    {
        var entries = new List<(string TypeName, string ToolName, Lazy<McpServerTool> Tool)>();
        foreach (var type in _requests.SelectMany(r => r.ToolTypes).Distinct())
        {
            foreach (var (method, toolName) in McpToolSchemaPatcher.ToolMethodsOf(type))
            {
                // Thread-safe: concurrent first uses share one instance.
                entries.Add((type.Name, toolName, new Lazy<McpServerTool>(
                    () => McpToolSchemaPatcher.CreateSentinelTool(method, type, _services), LazyThreadSafetyMode.ExecutionAndPublication)));
            }
        }

        var ordered = entries
            .OrderBy(e => e.TypeName, StringComparer.Ordinal)
            .ThenBy(e => e.ToolName, StringComparer.Ordinal)
            .Select(e => (e.ToolName, e.Tool))
            .ToList();
        var byName = new Dictionary<string, Lazy<McpServerTool>>(StringComparer.Ordinal);
        foreach (var (toolName, tool) in ordered)
        {
            // The first tool of a duplicate name wins, as the SDK's own registration does.
            byName.TryAdd(toolName, tool);
        }

        return (ordered, byName);
    }
}
