namespace RoslynSentinel.Tools.Basic;

/// <summary>The <c>structuredDetail</c> item of a launch refused for a name that is not a shipped toolset.</summary>
/// <param name="Toolset">The name that was given.</param>
/// <param name="Candidates">The similar shipped toolset names, or every shipped name when none is similar.</param>
public sealed record UnknownToolsetDetail(string Toolset, IReadOnlyList<string> Candidates);
