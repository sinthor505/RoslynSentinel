using RoslynSentinel.Tests.Resolution.Corpus;

namespace RoslynSentinel.Tests.Resolution;

[TestFixture]
public sealed class ResolverConformanceTests
{
    private static IEnumerable<TestCaseData> NonSnippetCases() =>
        AmbiguityCorpus.Cases.Where(c => c.Snippet is null).Select(c => new TestCaseData(c).SetName(c.Id));

    private static IEnumerable<TestCaseData> SnippetCases() =>
        AmbiguityCorpus.Cases.Where(c => c.Snippet is not null).Select(c => new TestCaseData(c).SetName(c.Id));

    [Test]
    [TestCaseSource(nameof(NonSnippetCases))]
    public async Task CandidateQuery_MatchesCorpus(AmbiguityCase testCase)
    {
        var solution = AmbiguityCorpus.BuildSolution(testCase);

        var (outcome, targets) = await ResolverAdapters.CandidateQueryAsync(solution, testCase, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(testCase.Expected));
        Assert.That(targets, Is.EquivalentTo(testCase.Targets));
    }

    [Test]
    [TestCaseSource(nameof(NonSnippetCases))]
    public async Task RequireSingle_MatchesCorpus(AmbiguityCase testCase)
    {
        var solution = AmbiguityCorpus.BuildSolution(testCase);

        var (outcome, targets) = await ResolverAdapters.RequireSingleAsync(solution, testCase, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(testCase.SingleExpected ?? testCase.Expected));
        if (outcome == ExpectedOutcome.Resolved)
        {
            Assert.That(targets, Has.Count.EqualTo(1));
            Assert.That(testCase.Targets, Does.Contain(targets[0]));
        }
    }

    [Test]
    [TestCaseSource(nameof(SnippetCases))]
    public async Task SnippetResolution_MatchesCorpus(AmbiguityCase testCase)
    {
        var solution = AmbiguityCorpus.BuildSolution(testCase);

        var (outcome, targets) = await ResolverAdapters.SnippetResolutionAsync(solution, testCase, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(testCase.Expected));
        if (outcome == ExpectedOutcome.Resolved)
        {
            Assert.That(targets, Has.Count.EqualTo(1));
            Assert.That(testCase.Targets, Does.Contain(targets[0]));
        }
    }

    private static IEnumerable<TestCaseData> AllCases() =>
        AmbiguityCorpus.Cases.Select(c => new TestCaseData(c).SetName(c.Id));

    [Test]
    [TestCaseSource(nameof(AllCases))]
    public async Task UsageTarget_MatchesCorpus(AmbiguityCase testCase)
    {
        var solution = AmbiguityCorpus.BuildSolution(testCase);

        var (outcome, targets) = await ResolverAdapters.UsageTargetAsync(solution, testCase, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(testCase.UsageExpected ?? testCase.Expected));
        if (outcome == ExpectedOutcome.Resolved)
        {
            Assert.That(targets, Has.Count.EqualTo(1));
            Assert.That(testCase.Targets, Does.Contain(targets[0]));
        }
    }
}
