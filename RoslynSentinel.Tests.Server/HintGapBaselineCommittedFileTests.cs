namespace RoslynSentinel.Tests.Server;

// Strict dead-end check for Phase 5.0: every line of the committed docs/known-hint-surface-gaps.txt carries a known reason.
[TestFixture]
internal sealed class HintGapBaselineCommittedFileTests
{
    [Test]
    public void EveryBaselineLineCarriesAKnownReason()
    {
        // The reader returns an empty set for a missing file, which would pass vacuously, so the file must exist first.
        var path = Path.Combine(GeneratedDocFile.GetRepoRoot(), HintGapBaselineFile.RepoRelativePath);
        Assert.That(File.Exists(path), Is.True, path);

        var result = HintGapBaselineFile.Read();
        var names = string.Join(", ", Enum.GetNames<KnownHintGapReason>());

        Assert.That(result.Problems, Is.Empty, Describe(result.Problems, names));
    }

    private static string Describe(IEnumerable<HintGapBaselineProblem> problems, string names)
    {
        return string.Join("\n", problems.Select(problem =>
            $"line \"{problem.Line}\" ({problem.Kind}): {FixFor(problem.Kind, names)}"));
    }

    private static string FixFor(HintGapBaselineProblemKind kind, string names)
    {
        return kind switch
        {
            HintGapBaselineProblemKind.MissingReason => $"append |<Reason> to the line, Reason one of {names}",
            HintGapBaselineProblemKind.UnknownReason => $"replace the fourth field with one of {names}",
            HintGapBaselineProblemKind.DuplicateIdentity => "delete this line; an earlier line has the same toolset|factType|key",
            HintGapBaselineProblemKind.WrongFieldCount => $"rewrite the line as toolset|factType|key|Reason, Reason one of {names}",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }
}
