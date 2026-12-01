using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ModelContextProtocol.Server;
using RoslynSentinel.Common;

// ToolRegistry.cs - every tool built once, ordered ordinal by declaring class name, then tool name (Q27).
namespace RoslynSentinel.Common.ToolSurface;

/// <summary>Builds every tool once, ordered ordinal by declaring class name then tool name.</summary>
public sealed class ToolRegistry
{
    /// <summary>Creates the registry over the service provider and the startup tool-type requests.</summary>
    public ToolRegistry(IServiceProvider services, IEnumerable<ToolSurfaceStartupRequest> requests)
    {
        _services = services;
        _requests = requests;
        _built = new Lazy<(IReadOnlyList<McpServerTool> Tools, IReadOnlyDictionary<string, McpServerTool> ByName)>(Build, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    private readonly IServiceProvider _services;
    private readonly IEnumerable<ToolSurfaceStartupRequest> _requests;
    private readonly Lazy<(IReadOnlyList<McpServerTool> Tools, IReadOnlyDictionary<string, McpServerTool> ByName)> _built;

    /// <summary>All tools, built lazily on first read (thread-safe).</summary>
    public IReadOnlyList<McpServerTool> Tools => _built.Value.Tools;

    /// <summary>Returns the tool with the given name, or null when none is registered.</summary>
    public McpServerTool? Find(string toolName) => _built.Value.ByName.TryGetValue(toolName, out var tool) ? tool : null;

    private (IReadOnlyList<McpServerTool> Tools, IReadOnlyDictionary<string, McpServerTool> ByName) Build()
    {
        var entries = new List<(string TypeName, McpServerTool Tool)>();
        foreach (var type in _requests.SelectMany(r => r.ToolTypes).Distinct())
        {
            foreach (var (method, _) in McpToolSchemaPatcher.ToolMethodsOf(type))
            {
                entries.Add((type.Name, McpToolSchemaPatcher.CreateSentinelTool(method, type, _services)));
            }
        }

        var tools = entries
            .OrderBy(e => e.TypeName, StringComparer.Ordinal)
            .ThenBy(e => e.Tool.ProtocolTool.Name, StringComparer.Ordinal)
            .Select(e => e.Tool)
            .ToList();
        var byName = new Dictionary<string, McpServerTool>(StringComparer.Ordinal);
        foreach (var tool in tools)
        {
            // The first tool of a duplicate name wins, as the SDK's own registration does.
            byName.TryAdd(tool.ProtocolTool.Name, tool);
        }

        return (tools, byName);
    }
}
