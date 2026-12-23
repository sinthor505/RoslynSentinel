namespace RoslynSentinel.Common.ToolSurface;

/// <summary>Where a resolved tool surface came from.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ToolSurfaceSource
{
    Shipped, File, Inline, ModeAlias
}
