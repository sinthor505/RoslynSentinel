namespace RoslynSentinel.Tests.Server;

// Reads docs/known-hint-surface-gaps.txt: one entry per line as toolset|factType|key|reason; blank lines and lines starting with '#' are skipped.
internal enum HintGapBaselineProblemKind
{
    WrongFieldCount,
    MissingReason,
    UnknownReason,
    DuplicateIdentity,
}

internal sealed record HintGapBaselineProblem(HintGapBaselineProblemKind Kind, string Line);

internal sealed record HintGapBaselineEntry(string Toolset, string FactType, string Key, KnownHintGapReason? Reason)
{
    public string Identity => HintGapBaselineFile.IdentityOf(Toolset, FactType, Key);
}

internal sealed record HintGapBaselineParseResult(IReadOnlyList<HintGapBaselineEntry> Entries, IReadOnlyList<HintGapBaselineProblem> Problems);

internal static class HintGapBaselineFile
{
    public const string RepoRelativePath = "docs/known-hint-surface-gaps.txt";

    public static HintGapBaselineParseResult Read()
    {
        return Parse(BaselineFile.ReadSet(RepoRelativePath));
    }

    public static HintGapBaselineParseResult Parse(IEnumerable<string> lines)
    {
        var entries = new List<HintGapBaselineEntry>();
        var problems = new List<HintGapBaselineProblem>();
        var seenIdentities = new HashSet<string>(StringComparer.Ordinal);
        var reasonNames = Enum.GetNames<KnownHintGapReason>();

        foreach (var line in lines)
        {
            var fields = line.Split('|');
            if (fields.Length is not (3 or 4))
            {
                problems.Add(new HintGapBaselineProblem(HintGapBaselineProblemKind.WrongFieldCount, line));
                continue;
            }

            KnownHintGapReason? reason = null;
            if (fields.Length == 3)
            {
                problems.Add(new HintGapBaselineProblem(HintGapBaselineProblemKind.MissingReason, line));
            }
            else if (reasonNames.Contains(fields[3], StringComparer.Ordinal))
            {
                reason = Enum.Parse<KnownHintGapReason>(fields[3]);
            }
            else
            {
                problems.Add(new HintGapBaselineProblem(HintGapBaselineProblemKind.UnknownReason, line));
            }

            var entry = new HintGapBaselineEntry(fields[0], fields[1], fields[2], reason);
            if (!seenIdentities.Add(entry.Identity))
            {
                problems.Add(new HintGapBaselineProblem(HintGapBaselineProblemKind.DuplicateIdentity, line));
                continue;
            }

            entries.Add(entry);
        }

        return new HintGapBaselineParseResult(entries, problems);
    }

    public static string IdentityOf(string toolset, string factType, string key)
    {
        return $"{toolset}|{factType}|{key}";
    }
}
