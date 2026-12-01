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
        _startup = new HashSet<string>(startupToolNames, StringComparer.Ordinal);
        _locked = new HashSet<string>(lockedToolNames, StringComparer.Ordinal);
        _enabled = new HashSet<string>(_startup, StringComparer.Ordinal);
    }

    private readonly object _gate = new();
    private readonly HashSet<string> _startup;
    private readonly HashSet<string> _locked;
    private readonly HashSet<string> _enabled; // guarded by _gate
    private long _version; // guarded by _gate

    /// <summary>The resolved startup set; never changes.</summary>
    public IReadOnlySet<string> StartupToolNames => _startup;

    /// <summary>Names excluded by the toolset (Q23).</summary>
    public IReadOnlySet<string> LockedToolNames => _locked;

    /// <summary>Snapshot copy of the current enabled set.</summary>
    public IReadOnlySet<string> EnabledToolNames
    {
        get
        {
            lock (_gate)
            {
                return new HashSet<string>(_enabled, StringComparer.Ordinal);
            }
        }
    }

    /// <summary>Bumped on every real change to the enabled set.</summary>
    public long Version
    {
        get
        {
            lock (_gate)
            {
                return _version;
            }
        }
    }

    /// <summary>Returns true when the named tool is currently enabled.</summary>
    public bool IsEnabled(string toolName)
    {
        lock (_gate)
        {
            return _enabled.Contains(toolName);
        }
    }

    /// <summary>Enables or disables a tool; returns true when the set changed; never enables a locked name.</summary>
    public bool Set(string toolName, bool enabled)
    {
        if (enabled && _locked.Contains(toolName))
        {
            return false;
        }

        lock (_gate)
        {
            var changed = enabled ? _enabled.Add(toolName) : _enabled.Remove(toolName);
            if (changed)
            {
                _version++;
            }

            return changed;
        }
    }
}
