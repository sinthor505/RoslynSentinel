using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>An engine fact: a solution path did not resolve, and solution files can be searched for under a directory.</summary>
/// <param name="WorkspacePath">The directory to search, or null when none is known.</param>
public sealed record SolutionSearchHint(string? WorkspacePath) : IEngineHint;
