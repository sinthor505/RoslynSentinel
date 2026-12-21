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
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }

    public static HintGapBaselineParseResult Parse(IEnumerable<string> lines)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }

    public static string IdentityOf(string toolset, string factType, string key)
    {
        return $"{toolset}|{factType}|{key}";
    }
}
