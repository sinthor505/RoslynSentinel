using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>A fact: the name is a declared member, so the next step is looking up the member's call sites.</summary>
/// <param name="MemberName">The simple name of a member that was found in the solution.</param>
/// <param name="ContainerName">The declaring type, set only when the caller qualified the name and one type declares it; null otherwise.</param>
public sealed record MemberCallSitesHint(string MemberName, string? ContainerName = null) : IEngineHint;
