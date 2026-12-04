namespace RoslynSentinel.Rendering;

/// <summary>Per-call inputs for rendering a fact into a response hint.</summary>
/// <param name="ToolName">Name of the tool whose response is being rendered, or null when unknown.</param>
/// <param name="IsCallable">Returns true when the named tool is callable in the current tool surface.</param>
public sealed record RenderContext(string? ToolName, Func<string, bool> IsCallable);
