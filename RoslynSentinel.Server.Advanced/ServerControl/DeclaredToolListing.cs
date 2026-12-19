using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Server.Advanced.ServerControl;

/// <summary>
/// One row per declared tool: whether it is active, how to enable it and where it is exposed from. Shared by
/// McpServerStatus and McpToolSearch.
/// </summary>
internal static class DeclaredToolListing
{
    /// <summary>Every declared tool, ordered ordinal by name.</summary>
    /// <param name="activeSurface">The resolved startup surface.</param>
    /// <param name="toolsets">Source of the runtime-enabled names; null without one.</param>
    /// <param name="registry">Tells a registered-but-disabled tool from an unregistered one; null skips that hint.</param>
    /// <param name="filter">The live enabled-name filter; null skips the registered-but-disabled hint.</param>
    /// <param name="snapshot">The built live snapshot (Version above 0), or null to answer by the class and allow-list check.</param>
    public static McpDeclaredTool[] Build(
        ActiveToolSurface activeSurface,
        ToolsetService? toolsets,
        ToolRegistry? registry,
        ToolSurfaceFilter? filter,
        ToolSurfaceSnapshot? snapshot)
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name?.StartsWith("RoslynSentinel", StringComparison.Ordinal) == true)
            .ToArray();

        // A tool McpToolsetControlTool switched on is active too, whatever its class or the allow-list say.
        var dynamicToolNames = toolsets?.DynamicToolNames.ToHashSet(StringComparer.Ordinal) ?? [];

        // Each tool name is declared by exactly one class (guarded by McpServerStatusToolListingTests.EveryToolName_IsDeclaredByExactlyOneClass).
        return McpToolSchemaPatcher.DiscoverAllDeclaredTools(assemblies)
            .Select(t =>
            {
                var row = snapshot?.Find(t.ToolName);
                var active = IsActive(activeSurface, dynamicToolNames, snapshot, t.ClassName, t.ToolName);
                return new McpDeclaredTool(
                    Name: t.ToolName,
                    ClassName: t.ClassName,
                    ActiveForThisMode: active,
                    EnabledBy: active ? null : DescribeHowToEnable(activeSurface, registry, filter, t.ClassName, t.ToolName, snapshot is not null),
                    ExposedBy: row?.Origin switch
                    {
                        ToolSurfaceOrigin.Startup => "startup",
                        // No set: the tool or its class was named, so no toolset exposed it.
                        ToolSurfaceOrigin.RuntimeToolset => row!.ToolSet is { } toolSet ? "toolset:" + toolSet : "runtime",
                        _ => null,
                    },
                    HiddenParameters: row is { HiddenParameters.Count: > 0 } ? row.HiddenParameters : null);
            })
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>True when <paramref name="filter"/> is blank or is a case-insensitive substring of the tool or class name.</summary>
    public static bool MatchesNameFilter(McpDeclaredTool tool, string? filter) =>
        string.IsNullOrWhiteSpace(filter)
        || tool.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || tool.ClassName.Contains(filter, StringComparison.OrdinalIgnoreCase);

    // With a live snapshot, active means exposed in it (startup registration plus runtime toolsets). Without one: the
    // class is active (or the tool is always available, its class being registered outside ActiveToolClasses) and,
    // under a per-tool allow-list (claude-lean), its name is on it too.
    private static bool IsActive(
        ActiveToolSurface activeSurface,
        HashSet<string> dynamicToolNames,
        ToolSurfaceSnapshot? snapshot,
        string className,
        string toolName) =>
        snapshot is not null
            ? snapshot.IsExposed(toolName)
            : dynamicToolNames.Contains(toolName)
                || ((ToolSurfaceNames.AlwaysAvailable.Contains(toolName) || activeSurface.ActiveToolClasses.Contains(className))
                    && activeSurface.IsToolAllowed(toolName));

    private static string DescribeHowToEnable(
        ActiveToolSurface activeSurface,
        ToolRegistry? registry,
        ToolSurfaceFilter? filter,
        string className,
        string toolName,
        bool useSnapshot)
    {
        // Snapshot does not expose the tool although its class is active and the allow-list passes: registration is missing.
        if (useSnapshot
            && (ToolSurfaceNames.AlwaysAvailable.Contains(toolName) || activeSurface.ActiveToolClasses.Contains(className))
            && activeSurface.IsToolAllowed(toolName))
        {
            return "declared and in an active class, but not registered with the server (ToolClassRegistry entry or DI block missing)";
        }

        if (activeSurface.ExcludeTools.Contains(className))
        {
            return $"excluded by --exclude-tools {className}; remove it from --exclude-tools";
        }

        // A registered tool that the enabled-name filter has off: switched on at runtime by name when the control tool is served.
        if (registry is not null && filter is not null && registry.IsRegistered(toolName) && !filter.IsEnabled(toolName))
        {
            // The control tool refuses a locked name, so no enable call is offered for one.
            if (filter.LockedToolNames.Contains(toolName))
            {
                return "registered but not enabled; the toolset excludes this name, so it cannot be enabled at runtime";
            }

            return filter.IsEnabled(ToolSurfaceNames.ControlTool)
                ? "registered but not enabled; " + ToolCallHint.Call(ToolSurfaceNames.ControlTool, ("names", $"[\"{toolName}\"]"), ("enabled", "true")) + " enables it for this server"
                : "registered but not enabled; this server does not serve " + ToolSurfaceNames.ControlTool + ", so the enabled set is fixed at startup (see " + ToolCallHint.Call(ToolSurfaceNames.StatusTool, ("toolListing", "inactive"), ("toolNameFilter", toolName)) + ")";
        }

        // A per-tool allow-list (claude-lean) filters the tool out whether or not its class is active.
        // Point at the wider modes that carry the class, never at --include-tools, which cannot widen
        // an allow-list.
        if (!activeSurface.IsToolAllowed(toolName))
        {
            var widerModes = activeSurface.ClassModes.TryGetValue(className, out var carrying)
                ? carrying.Where(m => !activeSurface.ActiveModes.Contains(m, StringComparer.OrdinalIgnoreCase)).ToArray()
                : [];
            return widerModes.Length > 0
                ? $"not in the claude-lean core toolset; restart with --mode {string.Join(" or ", widerModes)} instead of claude-lean"
                : "not in the claude-lean core toolset; restart without --mode claude-lean";
        }

        return activeSurface.ClassModes.TryGetValue(className, out var modes) && modes.Count > 0
            ? $"--mode {string.Join(" or ", modes)}, or --include-tools {className}"
            : $"--include-tools {className}";
    }
}
