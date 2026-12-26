using System.Globalization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Git;

namespace RoslynSentinel.Services.Basic.GitOps;

/// <summary>The warning for list results the Git engine cut short.</summary>
internal static class GitTruncationWarnings
{
    /// <summary>
    /// For a list result the engine cut short (status, tag list, stash list, hunks): returns the text of the Caution <c>otherData</c>
    /// item, and when the caller's own call with a larger cap would list everything, appends that retry to <see cref="GitResult.Facts"/>.
    /// The text then only says that the list is cut; otherwise it also gives the totals and the parameter. Null when the result is
    /// complete or has no cap. <paramref name="callReadsCap"/> is false when the call that produced the result ignores the cap parameter.
    /// </summary>
    internal static string? Apply(GitResult result, bool callReadsCap)
    {
        switch (result)
        {
            case GitStatusResult s when IsStatusCapped(s):
                var entries = (s.TotalStagedCount ?? 0) + (s.TotalUnstagedCount ?? 0) + (s.TotalUntrackedCount ?? 0);
                if (callReadsCap && entries <= GitEngine.MaxStatusMaxEntries)
                {
                    AddRetry(result, "maxEntries", entries);
                    return "Status is truncated.";
                }

                var capFact = callReadsCap
                    ? "maxEntries (up to 5000) lists every entry."
                    : "This operation ignores maxEntries; operation status reads it (up to 5000) and lists every entry.";
                return $"Status is truncated: {s.TotalStagedCount} staged, {s.TotalUnstagedCount} unstaged and {s.TotalUntrackedCount} untracked entries in total, " +
                    $"and each list shows only its first {Math.Max(s.Staged.Count, Math.Max(s.Unstaged.Count, s.Untracked.Count))}. " +
                    "stagedByStatus and unstagedByStatus hold the per-status counts; " + capFact;
            case GitTagResult t when t.TotalCount > t.Tags.Count:
                if (callReadsCap && t.TotalCount <= MaxCount)
                {
                    AddRetry(result, "count", t.TotalCount.Value);
                    return "Tag list is truncated.";
                }

                return $"Tag list is truncated: {t.Tags.Count} of {t.TotalCount} tags returned; count (up to 100) returns more.";
            case GitStashResult s when s.TotalCount > s.Entries.Count:
                if (callReadsCap && s.TotalCount <= MaxCount)
                {
                    AddRetry(result, "count", s.TotalCount.Value);
                    return "Stash list is truncated.";
                }

                return $"Stash list is truncated: {s.Entries.Count} of {s.TotalCount} entries returned; count (up to 100) returns more.";
            case GitHunksResult h when h.TotalHunks > h.Hunks.Count:
                const string fingerprintCaveat = " The fingerprint still covers the whole file diff.";
                if (callReadsCap && h.TotalHunks <= MaxCount)
                {
                    AddRetry(result, "count", h.TotalHunks);
                    return "Hunk list is truncated." + fingerprintCaveat;
                }

                return $"Hunk list is truncated: {h.Hunks.Count} of {h.TotalHunks} hunks listed; count (up to 100) lists more." + fingerprintCaveat;
            default:
                return null;
        }
    }

    // The engine sets the Total*Count fields only on the capped branch, so a total above the listed count means the lists were cut.
    private static bool IsStatusCapped(GitStatusResult s)
    {
        return (s.TotalStagedCount ?? 0) > s.Staged.Count
            || (s.TotalUnstagedCount ?? 0) > s.Unstaged.Count
            || (s.TotalUntrackedCount ?? 0) > s.Untracked.Count;
    }

    // The engine clamps count to 1-100 (tag list, stash list, hunks).
    private const int MaxCount = 100;

    private static void AddRetry(GitResult result, string parameter, int total) =>
    result.Facts = [.. result.Facts, new RetryInputsHint(new Dictionary<string, string> { [parameter] = total.ToString(CultureInfo.InvariantCulture) }, [])];
}
