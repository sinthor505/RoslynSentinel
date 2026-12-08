namespace RoslynSentinel.Common;

/// <summary>Where a tool entry in the exposed surface came from.</summary>
public enum ToolSurfaceOrigin
{
    /// <summary>Registered when the server started.</summary>
    Startup,

    /// <summary>Added or removed at runtime by enabling a toolset.</summary>
    RuntimeToolset,
}

/// <summary>One tool row in a tool-surface snapshot.</summary>
/// <param name="Name">Tool name as exposed to clients.</param>
/// <param name="ClassName">Declaring tool class.</param>
/// <param name="Origin">Whether the tool was registered at startup or by a toolset.</param>
/// <param name="ToolSet">Runtime toolset whose apply added the tool; null for a startup tool or a runtime tool named by itself or its class.</param>
/// <param name="ListedParameters">Parameter names still listed in the emitted schema.</param>
/// <param name="HiddenParameters">Parameter names stripped from the emitted schema but still accepted.</param>
public sealed record ToolSurfaceTool(string Name, string ClassName, ToolSurfaceOrigin Origin, string? ToolSet,
    IReadOnlyList<string> ListedParameters, IReadOnlyList<string> HiddenParameters);

/// <summary>
/// Point-in-time view of the tools exposed to clients. Name keeps the repo's *Snapshot convention
/// (ToolTelemetrySnapshot, GitBackendSnapshot) rather than *Result.
/// </summary>
/// <param name="Version">Monotonic version, incremented on each rebuild.</param>
/// <param name="BuiltUtc">UTC time the snapshot was built.</param>
/// <param name="Trigger">What caused the rebuild.</param>
/// <param name="Fingerprint">Stable digest of the exposed tool set and schemas.</param>
/// <param name="Tools">Exposed tool rows.</param>
/// <param name="EnabledToolSets">Toolsets enabled when the snapshot was built.</param>
/// <param name="SchemaPatches">Schema patches applied to emitted tool schemas.</param>
/// <param name="Parameters">Parameter-visibility rules this surface was built with, or null when not recorded.</param>
/// <param name="HiddenParameterGroups">Hidden parameters grouped by the winning rule.</param>
/// <param name="UnmatchedHideRules">Hide rules that hid nothing.</param>
public sealed record ToolSurfaceSnapshot(long Version, DateTime BuiltUtc, string Trigger, string Fingerprint,
    IReadOnlyList<ToolSurfaceTool> Tools, IReadOnlyList<string> EnabledToolSets, IReadOnlyList<string> SchemaPatches,
    ParameterSurface? Parameters = null, IReadOnlyList<HiddenParameterGroup>? HiddenParameterGroups = null,
    IReadOnlyList<ParameterVisibilityRule>? UnmatchedHideRules = null)
{
    /// <summary>Snapshot used before the first build.</summary>
    public static ToolSurfaceSnapshot Empty { get; } = new(0, DateTime.MinValue, "none", "", [], [], []);

    /// <summary>True when <paramref name="toolName"/> is exposed in this snapshot.</summary>
    public bool IsExposed(string toolName) => Find(toolName) is not null;

    /// <summary>Returns the row for <paramref name="toolName"/>, or null when it is not exposed.</summary>
    public ToolSurfaceTool? Find(string toolName)
    {
        foreach (var tool in Tools)
        {
            if (string.Equals(tool.Name, toolName, StringComparison.Ordinal))
            {
                return tool;
            }
        }

        return null;
    }
}
