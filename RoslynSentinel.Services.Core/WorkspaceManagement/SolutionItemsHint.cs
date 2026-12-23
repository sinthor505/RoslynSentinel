using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Core.WorkspaceManagement;

/// <summary>A service fact: the loaded solution has solution-folder items that can be listed.</summary>
public sealed record SolutionItemsHint : IEngineHint;
