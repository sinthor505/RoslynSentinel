using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// One file's unresolved call sites in a MoveMember refuse or retarget report: how many there are, why they were not retargeted,
/// the lines they sit on, the candidate receivers found in that file and the fix the caller should apply.
/// FixupLines are the lines holding a site a callSiteFixups entry can resolve; null means all Lines when any reason takes a fixup.
/// </summary>
public sealed record UnresolvedCallSiteGroup(string FilePath, int SiteCount, IReadOnlyList<UnresolvedReasonCount> Reasons, IReadOnlyList<int> Lines, IReadOnlyList<string> Candidates, string SuggestedFix, IReadOnlyList<int>? FixupLines = null);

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
        return entries
            .GroupBy(e => e.FilePath, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new UnresolvedCallSiteGroup(
                g.Key,
                g.Count(),
                g.GroupBy(e => e.Status.ToString(), StringComparer.Ordinal)
                    .OrderBy(r => r.Key, StringComparer.Ordinal)
                    .Select(r => new UnresolvedReasonCount(r.Key, r.Count()))
                    .ToList(),
                g.Select(e => e.Line).Distinct().OrderBy(l => l).ToList(),
                g.SelectMany(e => e.CandidatesInScope).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList(),
                suggestedFix))
            .ToList();
    }

    /// <summary>Groups the retarget's unresolved sites by file.</summary>
    /// <param name="sites">Sites the retarget left unchanged, each with its refusal reason.</param>
    /// <param name="suggestedFix">Fix text attached to every group.</param>
    public static IReadOnlyList<UnresolvedCallSiteGroup> FromRetarget(IReadOnlyList<UnresolvedSite> sites, string suggestedFix)
    {
        return sites
            .GroupBy(s => s.FilePath, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new UnresolvedCallSiteGroup(
                g.Key,
                g.Count(),
                g.GroupBy(s => s.Reason.ToString(), StringComparer.Ordinal)
                    .OrderBy(r => r.Key, StringComparer.Ordinal)
                    .Select(r => new UnresolvedReasonCount(r.Key, r.Count()))
                    .ToList(),
                g.Select(s => s.Line).Distinct().OrderBy(l => l).ToList(),
                g.Where(s => s.Reason == RetargetRefusalReason.Ambiguous).SelectMany(s => s.RelatedNames).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList(),
                suggestedFix,
                g.Where(s => TakesFixup(s.Reason.ToString())).Select(s => s.Line).Distinct().OrderBy(l => l).ToList()))
            .ToList();
    }

    /// <summary>Groups the engine's skipped call sites by file; <see cref="UnresolvedCallSiteGroup.FilePath"/> is the full path, the callSiteFixups key.</summary>
    /// <param name="sites">Sites the engine did not rewrite, each with its reason text.</param>
    /// <param name="suggestedFix">Fix text attached to every group.</param>
    public static IReadOnlyList<UnresolvedCallSiteGroup> FromSkipped(IReadOnlyList<SkippedCallSite> sites, string suggestedFix)
    {
        return sites
            .GroupBy(s => s.FilePath.Absolute, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new UnresolvedCallSiteGroup(
                g.Key,
                g.Count(),
                g.GroupBy(s => s.Reason, StringComparer.Ordinal)
                    .OrderBy(r => r.Key, StringComparer.Ordinal)
                    .Select(r => new UnresolvedReasonCount(r.Key, r.Count()))
                    .ToList(),
                g.Select(s => s.LineNumber).Distinct().OrderBy(l => l).ToList(),
                Array.Empty<string>(),
                suggestedFix))
            .ToList();
    }

    /// <summary>Formats one group as a single report line.</summary>
    /// <param name="group">The group to format.</param>
    public static string FormatLine(UnresolvedCallSiteGroup group)
    {
        var reasons = string.Join(", ", group.Reasons.Select(r => r.Reason + "=" + r.Count.ToString()));
        var fixupLines = group.FixupLines ?? (group.Reasons.Any(r => TakesFixup(r.Reason)) ? group.Lines : []);
        string Keys(IEnumerable<int> lines) => string.Join(", ", lines.Select(l => group.FilePath + ":" + l.ToString()));

        var line = group.FilePath + ": " + group.SiteCount.ToString() + " site(s) (" + reasons + "); ";
        if (fixupLines.Count == 0)
        {
            line += "sites: " + Keys(group.Lines);
        }
        else
        {
            line += "callSiteFixups keys: " + Keys(fixupLines);
            var otherLines = group.Lines.Except(fixupLines).ToList();
            if (otherLines.Count > 0)
            {
                line += "; other sites: " + Keys(otherLines);
            }

            if (group.Candidates.Count > 0)
            {
                line += "; candidate receivers: " + string.Join(", ", group.Candidates);
            }
        }

        foreach (var reason in group.Reasons.Select(r => r.Reason).Where(r => !TakesFixup(r)))
        {
            line += "; " + reason + " sites take no fixup: " + reason switch
            {
                nameof(RetargetRefusalReason.ReceiverHasSideEffect) => "a call or write in the receiver would be lost, the site needs a hand edit",
                nameof(RetargetRefusalReason.MissingAccessor) => "the property needs a propertyAccessors entry",
                nameof(RetargetRefusalReason.OverlappingEdit) => "the site overlaps another edit of the same change",
                _ => "the site needs a hand edit",
            };
        }

        return line;
    }

    // The reasons the retargeter raises without applying any callSiteFixups entry (ForwarderSiteRetargeter); every other reason takes one.
    private static bool TakesFixup(string reason) => reason is not (
        nameof(RetargetRefusalReason.NonSimpleReceiver)
        or nameof(RetargetRefusalReason.MethodGroup)
        or nameof(RetargetRefusalReason.NameOfUse)
        or nameof(RetargetRefusalReason.ConditionalAccess)
        or nameof(RetargetRefusalReason.DocCommentReference)
        or nameof(RetargetRefusalReason.InsideOldClass)
        or nameof(RetargetRefusalReason.ReceiverNotOldClass)
        or nameof(RetargetRefusalReason.ReceiverHasSideEffect)
        or nameof(RetargetRefusalReason.MissingAccessor)
        or nameof(RetargetRefusalReason.OverlappingEdit));
}
