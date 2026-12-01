using System;
using System.Collections.Generic;

// ToolSurfaceFilter.cs - the one enabled-name set (Q18); thread-safe (lock); registered once per host from one
// resolved surface; the controller is its only runtime writer.
namespace RoslynSentinel.Common.ToolSurface;

/// <summary>The one enabled-name set for the tool surface; thread-safe.</summary>
public sealed class ToolSurfaceFilter
{
    /// <summary>Creates the filter from the resolved startup names and the names excluded by the toolset.</summary>
    public ToolSurfaceFilter(IEnumerable<string> startupToolNames, IEnumerable<string> lockedToolNames)
    {
        throw new NotImplementedException(); // TODO implement (Step 5)
    }

    /// <summary>The resolved startup set; never changes.</summary>
    public IReadOnlySet<string> StartupToolNames => throw new NotImplementedException(); // TODO implement (Step 5)

    /// <summary>Names excluded by the toolset (Q23).</summary>
    public IReadOnlySet<string> LockedToolNames => throw new NotImplementedException(); // TODO implement (Step 5)

    /// <summary>Snapshot copy of the current enabled set.</summary>
    public IReadOnlySet<string> EnabledToolNames => throw new NotImplementedException(); // TODO implement (Step 5)

    /// <summary>Bumped on every real change to the enabled set.</summary>
    public long Version => throw new NotImplementedException(); // TODO implement (Step 5)

    /// <summary>Returns true when the named tool is currently enabled.</summary>
    public bool IsEnabled(string toolName)
    {
        throw new NotImplementedException(); // TODO implement (Step 5)
    }

    /// <summary>Enables or disables a tool; returns true when the set changed; never enables a locked name.</summary>
    public bool Set(string toolName, bool enabled)
    {
        throw new NotImplementedException(); // TODO implement (Step 5)
    }
}
