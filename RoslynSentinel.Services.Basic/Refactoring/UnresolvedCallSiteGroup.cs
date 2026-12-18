using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// One file's unresolved call sites in a MoveMember refuse or retarget report: how many there are, why they were not retargeted,
/// the lines they sit on, the candidate receivers found in that file and the fix the caller should apply.
/// </summary>
public sealed record UnresolvedCallSiteGroup(string FilePath, int SiteCount, IReadOnlyList<UnresolvedReasonCount> Reasons, IReadOnlyList<int> Lines, IReadOnlyList<string> Candidates, string SuggestedFix);

/// <summary>A count of unresolved call sites that share one reason.</summary>
public sealed record UnresolvedReasonCount(string Reason, int Count);

/// <summary>Builds and formats the per-file unresolved call site groups for MoveMember reports.</summary>
public static class UnresolvedCallSiteGroups
{
    /// <summary>Groups the ledger's unresolved call site entries by file.</summary>
    /// <param name="entries">Per-site ledger entries with a non-resolved status.</param>
    /// <param name="suggestedFix">Fix text attached to every group.</param>
    public static IReadOnlyList<UnresolvedCallSiteGroup> FromLedgerEntries(IReadOnlyList<CallSiteLedgerEntry> entries, string suggestedFix)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }

    /// <summary>Groups the retarget's unresolved sites by file.</summary>
    /// <param name="sites">Sites the retarget left unchanged, each with its refusal reason.</param>
    /// <param name="suggestedFix">Fix text attached to every group.</param>
    public static IReadOnlyList<UnresolvedCallSiteGroup> FromRetarget(IReadOnlyList<UnresolvedSite> sites, string suggestedFix)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }

    /// <summary>Formats one group as a single report line.</summary>
    /// <param name="group">The group to format.</param>
    public static string FormatLine(UnresolvedCallSiteGroup group)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }
}
