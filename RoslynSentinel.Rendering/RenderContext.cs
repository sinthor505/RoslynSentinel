using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Rendering;

/// <summary>Per-call inputs for rendering a fact into a response hint.</summary>
/// <param name="ToolName">Name of the tool whose response is being rendered, or null when unknown.</param>
/// <param name="IsCallable">Returns true when the named tool is callable in the current tool surface.</param>
/// <param name="OnPending">Receives the reason when a renderer branch has no next step yet, or null.</param>
/// <param name="CallArguments">The caller's original arguments, before ArgumentValidation rewrites them; null when unknown (for example in tests that call a service directly).</param>
/// <param name="SolutionCandidates">Searches for loadable solution files, or null when no search is available. It reads the disk: invoke it only when the result is rendered.</param>
public sealed record RenderContext(
    string? ToolName,
    Func<string, bool> IsCallable,
    Action<string>? OnPending = null,
    IReadOnlyDictionary<string, System.Text.Json.JsonElement>? CallArguments = null,
    Func<SolutionCandidates?>? SolutionCandidates = null);
