using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>The situation a <see cref="BuildHint"/> reports. Names are situations, not wording.</summary>
public enum BuildHintKey
{
    /// <summary>A Build scope or scopeName resolved to no project.</summary>
    ScopeResolvedNothing,

    /// <summary>The loaded solution has no projects.</summary>
    SolutionHasNoProjects,

    /// <summary>The build ran and failed with compile errors.</summary>
    FixBuildErrors,
}

/// <summary>An engine fact about a Build request; the Rendering layer renders it into a next-call hint.</summary>
public sealed record BuildHint(BuildHintKey Key) : IEngineHint;
