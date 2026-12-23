using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Server.Advanced.ToolSurface;

/// <summary>
/// Adds the startup tools to every <see cref="McpServerOptions"/> the options system builds (stateless HTTP builds one
/// per request), creating the collection when it is null. <see cref="ToolSurfaceFilter"/> picks the enabled names on every
/// call, and <see cref="ToolRegistry"/> builds each of those tools once, on first use.
/// </summary>
public sealed class ToolSurfaceStartupPopulation : IPostConfigureOptions<McpServerOptions>
{
    private readonly ToolRegistry _registry;
    private readonly ToolSurfaceFilter _filter;

    /// <summary>Creates the population service over the tool registry and the enabled-name filter.</summary>
    /// <param name="registry">Every registered tool, each built on first use.</param>
    /// <param name="filter">The enabled-name set, read on every options build.</param>
    public ToolSurfaceStartupPopulation(ToolRegistry registry, ToolSurfaceFilter filter)
    {
        _registry = registry;
        _filter = filter;
    }

    /// <summary>The currently enabled tools in registry order; recomputed on every read.</summary>
    public IReadOnlyList<McpServerTool> Tools => _registry.ToolsWhere(_filter.IsEnabled);

    /// <summary>
    /// Adds the startup tools to the given options, creating its tool collection when it is null, even when there are no tools.
    /// Runs inside options construction, so it never reads <c>IOptions&lt;McpServerOptions&gt;.Value</c> and never resolves
    /// <see cref="ToolSurfaceController"/> from the provider.
    /// </summary>
    /// <param name="name">The options instance name, or null for the default instance.</param>
    /// <param name="options">The options instance to populate.</param>
    public void PostConfigure(string? name, McpServerOptions options)
    {
        options.ToolCollection ??= new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var tool in Tools)
        {
            // TryAdd keeps the first tool of a duplicate name, as the SDK's own registration does.
            options.ToolCollection.TryAdd(tool);
        }
    }
}
