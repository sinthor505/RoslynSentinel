namespace RoslynSentinel.Rendering;

/// <summary>Per-call inputs for rendering a fact into a response hint.</summary>
/// <param name="ToolName">Name of the tool whose response is being rendered, or null when unknown.</param>
/// <param name="IsCallable">Returns true when the named tool is callable in the current tool surface.</param>
/// <param name="OnPending">Receives the reason when a renderer branch has no next step yet, or null.</param>
public sealed record RenderContext(string? ToolName, Func<string, bool> IsCallable, Action<string>? OnPending = null);
