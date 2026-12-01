using System;
using System.Collections.Generic;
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
        throw new NotImplementedException(); // TODO implement (Step 5)
    }

    /// <summary>All tools, built lazily on first read (thread-safe).</summary>
    public IReadOnlyList<McpServerTool> Tools => throw new NotImplementedException(); // TODO implement (Step 5)

    /// <summary>Returns the tool with the given name, or null when none is registered.</summary>
    public McpServerTool? Find(string toolName)
    {
        throw new NotImplementedException(); // TODO implement (Step 5)
    }
}
