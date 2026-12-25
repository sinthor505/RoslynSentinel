using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class TestRunHintRendererTests
{
    private const string CallingTool = "RunTest";
    private const string Filter = "FullyQualifiedName~Foo";
    private const string SearchPurpose = "to confirm the test name exists, or drop the filter. No test matched the filter, so nothing ran and nothing was verified.";

    // Purposes that come from constants are checked by a prefix plus the constant they must contain.
    private sealed record ExpectedCall(string Tool, string Arguments, string PurposeStart, string? PurposeContains = null);

    private static readonly ExpectedCall SearchCall = new("Search", "mode=method;query=<TestMethodName>", SearchPurpose);
    private static readonly ExpectedCall FullRunCall = new("RunTest", "suite=full;filter=" + Filter, "to run the filter as written");
    private static readonly ExpectedCall QuickBuildCall = new("Build", "level=quickBuild", "to rule out compile errors");
    private static readonly ExpectedCall CorrectedFilterCall = new("RunTest", "filter=FullyQualifiedName~ClassName", "with a corrected filter expression");

    private static readonly Dictionary<TestRunHintKey, ExpectedCall[]> Cases = new()
    {
        [TestRunHintKey.ZeroMatch] = [SearchCall],
        [TestRunHintKey.ZeroMatchFastSuite] =
        [
            SearchCall,
            new ExpectedCall("RunTest", "suite=full;filter=" + Filter, "to include the [Category(", TestSuiteFilter.OutOfProcessCategory),
        ],
        [TestRunHintKey.AllSkipped] =
        [
            new ExpectedCall("RunTest", "suite=full;filter=" + Filter, "to run the filter as written; the fast suite adds", TestSuiteFilter.ExcludeOutOfProcess),
        ],
        [TestRunHintKey.IncompleteRun] = [QuickBuildCall],
        [TestRunHintKey.RejectedFilter] = [CorrectedFilterCall],
        [TestRunHintKey.RerunFirstFailure] = [new ExpectedCall("RunTest", "filter=" + Filter, "to re-run only the first failing test")],
    };

    private static IEnumerable<TestRunHintKey> CaseKeys() => Cases.Keys;

    [TestCaseSource(nameof(CaseKeys))]
    public void Render_Key_CallsToolsWithArguments(TestRunHintKey key)
    {
        var hints = Render(new TestRunHint(key, Filter), _ => true);

        var expected = Cases[key];
        Assert.That(hints, Has.Count.EqualTo(expected.Length));
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.That(hints[i].Kind, Is.EqualTo(ResponseHintKind.NextCall));
            Assert.That(hints[i].Tool, Is.EqualTo(expected[i].Tool));
            Assert.That(hints[i].Arguments, Is.EquivalentTo(ParseArguments(expected[i].Arguments)));
            Assert.That(hints[i].Text, Does.StartWith(expected[i].PurposeStart));
            if (expected[i].PurposeContains is { } contains)
            {
                Assert.That(hints[i].Text, Does.Contain(contains));
            }
        }
    }

    [Test]
    public void Render_ScopeNotSolution_AddsScopeAndScopeName()
    {
        var scoped = Render(new TestRunHint(TestRunHintKey.AllSkipped, Filter, ScopeLevel.project, "My.Tests"), _ => true).Single();
        var defaults = Render(new TestRunHint(TestRunHintKey.AllSkipped, Filter), _ => true).Single();

        Assert.That(scoped.Arguments, Is.EquivalentTo(ParseArguments("suite=full;filter=" + Filter + ";scope=project;scopeName=My.Tests")));
        Assert.That(defaults.Arguments, Is.EquivalentTo(ParseArguments("suite=full;filter=" + Filter)));
    }

    [TestCase(TestRunHintKey.ZeroMatchFastSuite, "Search", new[] { "RunTest" })]
    [TestCase(TestRunHintKey.ZeroMatchFastSuite, "RunTest", new[] { "Search" })]
    [TestCase(TestRunHintKey.AllSkipped, "RunTest", new string[0])]
    public void Render_ToolNotCallable_OmitsThatCall(TestRunHintKey key, string blockedTool, string[] expectedTools)
    {
        var hints = Render(new TestRunHint(key, Filter), tool => tool != blockedTool);

        Assert.That(hints.Select(hint => hint.Tool).ToArray(), Is.EqualTo(expectedTools));
    }

    [Test]
    public void IncompleteRun_NamesQuickBuild()
    {
        var hint = Render(new TestRunHint(TestRunHintKey.IncompleteRun, Filter), _ => true).Single();

        Assert.That(hint.Tool, Is.EqualTo("Build"));
        Assert.That(hint.Arguments, Is.EquivalentTo(ParseArguments("level=quickBuild")));
    }

    [Test]
    public void RejectedFilter_NamesRunTest()
    {
        var hint = Render(new TestRunHint(TestRunHintKey.RejectedFilter, Filter), _ => true).Single();

        Assert.That(hint.Tool, Is.EqualTo("RunTest"));
        Assert.That(hint.Arguments, Is.EquivalentTo(ParseArguments("filter=FullyQualifiedName~ClassName")));
    }

    [Test]
    public void Render_EveryKey_HasACase()
    {
        Assert.That(Cases.Keys, Is.EquivalentTo(Enum.GetValues<TestRunHintKey>()));
    }

    private static IReadOnlyList<ResponseHint> Render(TestRunHint fact, Func<string, bool> isCallable)
    {
        IFactRenderer renderer = new TestRunHintRenderer();

        return renderer.Render(fact, new RenderContext(CallingTool, isCallable));
    }

    private static Dictionary<string, string> ParseArguments(string arguments) =>
        arguments
            .Split(';')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1]);
}
