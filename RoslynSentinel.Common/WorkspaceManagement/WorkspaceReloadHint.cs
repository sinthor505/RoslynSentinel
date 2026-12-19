using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>An engine fact: the loaded solution may not match disk and can be reloaded.</summary>
/// <param name="SolutionPath">The loaded solution's path, or null when it is not known.</param>
public sealed record WorkspaceReloadHint(string? SolutionPath) : IEngineHint;
