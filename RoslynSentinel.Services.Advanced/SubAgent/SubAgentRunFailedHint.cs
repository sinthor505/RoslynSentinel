using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Advanced.SubAgent;

/// <summary>A sub-agent run that failed unexpectedly: which run it was and where its logs are.</summary>
/// <param name="RunId">The id of the failed run.</param>
/// <param name="LogFolder">The run's log folder relative to the scratch root, with forward slashes; null when the launch had not returned one.</param>
public sealed record SubAgentRunFailedHint(string RunId, string? LogFolder) : IEngineHint;
