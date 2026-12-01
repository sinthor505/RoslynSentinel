using System;
using System.Collections.Generic;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Server.Advanced;

/// <summary>Startup settings that select the tool surface.</summary>
[StartupSettingGroup("Tool surface", PostConfigure = nameof(ResolveSurface))]
public static class ToolSurfaceSettings
{
    // TODO Step 10: add the --toolset, --toolset-file and --tools StartupSetting fields here.

    /// <summary>Resolved tool surface; null until resolved or when resolution failed.</summary>
    public static ToolsetResolveResult? Resolved => throw new NotImplementedException(); // TODO implement (Step 10)

    private static IReadOnlyList<ConfigurationProblem> ResolveSurface()
    {
        throw new NotImplementedException(); // TODO implement (Step 10)
    }
}

/// <summary>Builds the tool surface from the legacy mode-based flags.</summary>
public static class LegacyModeToolset
{
    public static ToolsetResolveResult Build(HashSet<string> activeModes, HashSet<string> includeTools,
        HashSet<string> excludeTools, IReadOnlySet<string> hideTools, IDeclaredToolCatalog catalog)
    {
        throw new NotImplementedException(); // TODO implement (Step 10)
    }
}
