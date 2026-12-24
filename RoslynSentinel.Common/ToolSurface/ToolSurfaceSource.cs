namespace RoslynSentinel.Common.ToolSurface;

/// <summary>Where a resolved tool surface came from.</summary>
// TODO: stays in Common because Engines.BuildTest TestInstanceSurface.ForLaunch uses it; re-check in 6e
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ToolSurfaceSource
{
    Shipped, File, Inline, ModeAlias
}
