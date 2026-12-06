using RoslynSentinel.Git;

namespace RoslynSentinel.Services.Basic.GitOps;

/// <summary>The envelope warning for list results the Git engine cut short.</summary>
internal static class GitTruncationWarnings
{
    /// <summary>
    /// The envelope <c>warningDetails</c> text for a list result the engine cut short (status, tag list, stash list, hunks):
    /// what was returned, the totals and the parameter that raises the cap. Null when the result is complete or has no cap.
    /// </summary>
    internal static string? TruncationWarning(GitResult result)
    {
        return result switch
        {
            GitStatusResult s when IsStatusCapped(s) =>
                $"Status is truncated: {s.TotalStagedCount} staged, {s.TotalUnstagedCount} unstaged and {s.TotalUntrackedCount} untracked entries in total, " +
                $"and each list shows only its first {Math.Max(s.Staged.Count, Math.Max(s.Unstaged.Count, s.Untracked.Count))}. " +
                "stagedByStatus and unstagedByStatus hold the per-status counts; maxEntries (up to 5000) lists every entry.",
            GitTagResult t when t.TotalCount > t.Tags.Count =>
                $"Tag list is truncated: {t.Tags.Count} of {t.TotalCount} tags returned; count (up to 100) returns more.",
            GitStashResult s when s.TotalCount > s.Entries.Count =>
                $"Stash list is truncated: {s.Entries.Count} of {s.TotalCount} entries returned; count (up to 100) returns more.",
            GitHunksResult h when h.TotalHunks > h.Hunks.Count =>
                $"Hunk list is truncated: {h.Hunks.Count} of {h.TotalHunks} hunks listed; count (up to 100) lists more. The fingerprint still covers the whole file diff.",
            _ => null,
        };
    }

    // The engine sets the Total*Count fields only on the capped branch, so a total above the listed count means the lists were cut.
    private static bool IsStatusCapped(GitStatusResult s)
    {
        return (s.TotalStagedCount ?? 0) > s.Staged.Count
            || (s.TotalUnstagedCount ?? 0) > s.Unstaged.Count
            || (s.TotalUntrackedCount ?? 0) > s.Untracked.Count;
    }
}
