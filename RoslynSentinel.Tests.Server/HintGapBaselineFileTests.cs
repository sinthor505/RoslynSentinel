namespace RoslynSentinel.Tests.Server;

[TestFixture]
internal sealed class HintGapBaselineFileTests
{
    [Test]
    public void Parse_LineWithKnownReason_ReturnsEntry()
    {
        var result = HintGapBaselineFile.Parse(new[] { "claude|FileNotFoundHint|some.key|DeferredGapFixWhenItBites" });

        Assert.That(result.Entries, Has.Count.EqualTo(1));
        var entry = result.Entries[0];
        Assert.Multiple(() =>
        {
            Assert.That(entry.Toolset, Is.EqualTo("claude"));
            Assert.That(entry.FactType, Is.EqualTo("FileNotFoundHint"));
            Assert.That(entry.Key, Is.EqualTo("some.key"));
            Assert.That(entry.Reason, Is.EqualTo(KnownHintGapReason.DeferredGapFixWhenItBites));
            Assert.That(entry.Identity, Is.EqualTo("claude|FileNotFoundHint|some.key"));
        });
        Assert.That(result.Problems, Is.Empty);
    }

    [Test]
    public void Parse_LineWithoutReason_ReportsMissingReason()
    {
        var result = HintGapBaselineFile.Parse(new[] { "claude|FileNotFoundHint|some.key" });

        Assert.That(result.Problems.Select(problem => problem.Kind), Is.EqualTo(new[] { HintGapBaselineProblemKind.MissingReason }));
        Assert.That(result.Entries, Has.Count.EqualTo(1));
        Assert.That(result.Entries[0].Reason, Is.Null);
    }

    [TestCase("NotAReason")]
    [TestCase("deferredgapfixwhenitbites")]
    [TestCase("0")]
    public void Parse_UnknownReasonName_ReportsUnknownReason(string reasonField)
    {
        var result = HintGapBaselineFile.Parse(new[] { $"claude|FileNotFoundHint|some.key|{reasonField}" });

        Assert.That(result.Problems.Select(problem => problem.Kind), Is.EqualTo(new[] { HintGapBaselineProblemKind.UnknownReason }));
        Assert.That(result.Entries, Has.Count.EqualTo(1));
        Assert.That(result.Entries[0].Reason, Is.Null);
    }

    [TestCase("claude|FileNotFoundHint")]
    [TestCase("claude|FileNotFoundHint|k|DeferredGapFixWhenItBites|extra")]
    public void Parse_WrongFieldCount_ReportsWrongFieldCount(string line)
    {
        var result = HintGapBaselineFile.Parse(new[] { line });

        Assert.That(result.Problems.Select(problem => problem.Kind), Is.EqualTo(new[] { HintGapBaselineProblemKind.WrongFieldCount }));
        Assert.That(result.Entries, Is.Empty);
    }

    [Test]
    public void Parse_SameIdentityTwice_ReportsDuplicateIdentity()
    {
        var result = HintGapBaselineFile.Parse(new[]
        {
            "claude|FileNotFoundHint|k|DeferredGapFixWhenItBites",
            "claude|FileNotFoundHint|k|AdminToolsNotOnToolset",
        });

        Assert.That(result.Problems.Select(problem => problem.Kind), Is.EqualTo(new[] { HintGapBaselineProblemKind.DuplicateIdentity }));
        Assert.That(result.Entries, Has.Count.EqualTo(1));
        Assert.That(result.Entries[0].Reason, Is.EqualTo(KnownHintGapReason.DeferredGapFixWhenItBites));
    }
}
