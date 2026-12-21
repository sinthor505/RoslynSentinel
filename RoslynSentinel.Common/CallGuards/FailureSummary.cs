namespace RoslynSentinel.Common.CallGuards;

/// <summary>
/// Collapses a failure/skip list down to a reason->count breakdown. Per-item file/method detail
/// isn't actionable to a caller deciding what to do next -> a batch of thousands of members
/// skipped for the same reason (e.g. one validation error, or the same maxMembers cap) is fully
/// described by the reason and how many, not by echoing every row back.
/// </summary>
public static class FailureSummary
{
    public static Dictionary<string, int> ByReason(List<FailureDetail> failures) =>
        failures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count());
}
