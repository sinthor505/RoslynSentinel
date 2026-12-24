using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

/// <summary>
/// Tests for the typed <see cref="SnippetHint"/> facts that <see cref="SnippetErrorFormatter"/> attaches to a snippet
/// failure, and that <see cref="SnippetLookup.ResolveOrThrow"/> keeps on the exception it throws. Facts are asserted by
/// key; the message wording is not asserted here.
/// </summary>
[Parallelizable(ParallelScope.All)]
public class SnippetFactTests
{
    private const string OldContentLabel = "oldContent";

    private const string SmallFile = "public class A\n{\n    public void M()\n    {\n        Run();\n    }\n}";

    private static SnippetMatchResult Resolve(string source, string snippet)
        => SnippetResolver.Resolve(SourceText.From(source), snippet, WhitespaceTolerance.Exact, SnippetCaseMode.CaseSensitive, null, null);

    private static SentinelException Format(string source, string snippet, SnippetMatchResult result, string label)
        => SnippetErrorFormatter.Build(result, SourceText.From(source), snippet, label);

    private static List<SnippetHintKey> HintKeys(SentinelException ex)
        => ex.Facts.OfType<SnippetHint>().Select(fact => fact.Key).ToList();

    [Test]
    public void EditContentNoMatch_Fact()
    {
        const string snippet = "qqqq zzzz\nwwww jjjj";
        var result = Resolve(SmallFile, snippet);
        Assert.That(result.Outcome, Is.EqualTo(SnippetMatchOutcome.NoMatch));

        var ex = Format(SmallFile, snippet, result, OldContentLabel);

        Assert.That(ex, Is.InstanceOf<NotFoundException>());
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(HintKeys(ex), Does.Contain(SnippetHintKey.EditContentNoMatch));
    }

    [Test]
    public void EditContentNoMatch_OtherLabel_NoFact()
    {
        const string snippet = "qqqq zzzz\nwwww jjjj";
        var result = Resolve(SmallFile, snippet);
        Assert.That(result.Outcome, Is.EqualTo(SnippetMatchOutcome.NoMatch));

        var ex = Format(SmallFile, snippet, result, "newContent");

        Assert.That(ex, Is.InstanceOf<NotFoundException>());
        Assert.That(HintKeys(ex), Does.Not.Contain(SnippetHintKey.EditContentNoMatch));
    }

    [Test]
    public void TruncatedCandidate_Fact()
    {
        // Sixty long lines: the closest window alone is larger than the message budget, so the first candidate is shortened.
        var padding = new string('x', 200);
        var longLines = Enumerable.Range(0, 60).Select(i => $"    var value{i} = Compute(\"{padding}\");").ToArray();
        var fileLines = (string[])longLines.Clone();
        fileLines[30] = "    var value30 = Compute(\"changed in the file\");";
        var snippetLines = (string[])longLines.Clone();
        snippetLines[10] = "    var value10 = Compute(\"changed in the snippet\");";
        var source = string.Join("\n", fileLines);
        var snippet = string.Join("\n", snippetLines);
        var result = Resolve(source, snippet);
        Assert.That(result.Outcome, Is.EqualTo(SnippetMatchOutcome.NoMatch));
        Assert.That(result.ClosestWindows, Is.Not.Empty);

        var ex = Format(source, snippet, result, OldContentLabel);

        Assert.That(HintKeys(ex), Does.Contain(SnippetHintKey.CandidateTruncated));
    }

    [Test]
    public void SmallCandidate_NoTruncatedFact()
    {
        var shared = Enumerable.Range(0, 25).Select(i => $"    Step{i}();").ToArray();
        var fileLines = (string[])shared.Clone();
        fileLines[12] = "    var result = Compute(31);";
        var snippetLines = (string[])shared.Clone();
        snippetLines[12] = "    var result = Compute(13);";
        var source = string.Join("\n", fileLines);
        var snippet = string.Join("\n", snippetLines);
        var result = Resolve(source, snippet);
        Assert.That(result.Outcome, Is.EqualTo(SnippetMatchOutcome.NoMatch));
        Assert.That(result.ClosestWindows, Is.Not.Empty);

        var ex = Format(source, snippet, result, OldContentLabel);

        Assert.That(HintKeys(ex), Does.Not.Contain(SnippetHintKey.CandidateTruncated));
    }

    // SnippetLookup.ResolveOrThrow is the public throw path over SnippetErrorFormatter.Build. The private
    // SyntaxTargetResolver.ComposeFailure wrapper is not reachable from this project, so this asserts the facts
    // on the exception the throw path produces.
    [Test]
    public void ResolveOrThrow_KeepsFacts()
    {
        var ex = Assert.Throws<NotFoundException>(() =>
            SnippetLookup.ResolveOrThrow(SourceText.From(SmallFile), "qqqq zzzz\nwwww jjjj", snippetLabel: OldContentLabel));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(HintKeys(ex), Does.Contain(SnippetHintKey.EditContentNoMatch));
    }
}
