using System.Runtime.CompilerServices;
using RoslynSentinel.Common.Lookup;

namespace RoslynSentinel.Common.Resolution;

/// <summary>How one lookup reached its outcome. For the log only; never serialized to a caller.</summary>
public sealed record ResolutionTrace(string Resolver, string Path, string Criteria, int CandidateCount, string Outcome, string? Rule, IReadOnlyList<ExcludedCandidate> Excluded)
{
    /// <summary>Builds a trace; <paramref name="resolver"/> defaults to the calling member's name.</summary>
    public static ResolutionTrace Create(string path, string criteria, int candidateCount, string outcome, string? rule, IReadOnlyList<ExcludedCandidate>? excluded = null, [CallerMemberName] string resolver = "")
        => new(resolver, path, criteria, candidateCount, outcome, rule, excluded ?? []);

    /// <summary>Writes this trace at Information with the tool name and, when assigned, the call id.</summary>
    public void LogTo(Microsoft.Extensions.Logging.ILogger logger, string toolName, string? toolCallId)
        => Microsoft.Extensions.Logging.LoggerExtensions.LogInformation(
            logger,
            "Resolution trace for tool {ToolName}{CallId}: resolver={Resolver} path={Path} criteria={Criteria} candidates={CandidateCount} outcome={Outcome} rule={Rule} excluded={Excluded}",
            toolName,
            toolCallId is null ? string.Empty : $" call {toolCallId}",
            Resolver,
            Path,
            Criteria,
            CandidateCount,
            Outcome,
            Rule ?? "(none)",
            string.Join("; ", Excluded.Select(e => $"{e.Symbol} ({e.Rule})")));
}

/// <summary>A candidate a rule removed from the match set.</summary>
public sealed record ExcludedCandidate(string Symbol, string Rule);

/// <summary>An automatic pick among several candidates: what was chosen, by which rule, and the alternatives.</summary>
public sealed record SelectionFact(string Chosen, string Rule, IReadOnlyList<AmbiguousCandidate> Others, ResolutionTrace? Trace);

/// <summary>A result that can carry the automatic pick made to produce it.</summary>
public interface ISelectionResult
{
    /// <summary>The automatic pick; null when there was none.</summary>
    SelectionFact? Selection { get; }
}
