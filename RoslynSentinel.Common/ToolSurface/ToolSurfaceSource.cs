namespace RoslynSentinel.Common.ToolSurface;

/// <summary>Where a resolved tool surface came from.</summary>
// TODO: interim in Common (tool-surface names, child process): Engines.BuildTest TestInstanceSurface.ForLaunch uses it
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ToolSurfaceSource
{
    Shipped, File, Inline, Halted
}
