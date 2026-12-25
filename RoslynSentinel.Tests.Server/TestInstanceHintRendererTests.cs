using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class TestInstanceHintRendererTests
{
    private const string CallingTool = "McpServerControl";
    private const int TrackedPid = 4321;

    private static readonly Dictionary<TestInstanceHintKey, (string Tool, string Arguments, string PurposeStart)[]> Cases = new()
    {
        [TestInstanceHintKey.InstanceNotTracked] =
        [
            ("McpServerControl", "operation=ListTestInstances", "to list the tracked test instances."),
        ],
        [TestInstanceHintKey.NotDevelopmentSolution] =
        [
            ("LoadSolution", "", "with the RoslynSentinel solution."),
        ],
        [TestInstanceHintKey.BuildOutputMissing] =
        [
            ("Build", "", "(its default level writes the server build output)"),
            ("McpServerControl", "operation=LaunchTestInstance", "with build: Auto to build first."),
        ],
        [TestInstanceHintKey.BuildFailed] =
        [
            ("Build", "", "to see the full error list, then launch again."),
        ],
        [TestInstanceHintKey.StopWhenDone] =
        [
            ("McpServerControl", "operation=StopTestInstance;pid=" + TrackedPid, "to stop the instance when done."),
        ],
    };

    private static IEnumerable<TestInstanceHintKey> CaseKeys() => Cases.Keys;

    [TestCaseSource(nameof(CaseKeys))]
    public void Render_Key_CallsToolsWithArguments(TestInstanceHintKey key)
    {
        var hints = Render(FactFor(key), _ => true);

        var expected = Cases[key];
        Assert.That(hints, Has.Count.EqualTo(expected.Length));
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.That(hints[i].Kind, Is.EqualTo(ResponseHintKind.NextCall));
            Assert.That(hints[i].Tool, Is.EqualTo(expected[i].Tool));
            Assert.That(hints[i].Arguments, Is.EquivalentTo(ParseArguments(expected[i].Arguments)));
            Assert.That(hints[i].Text, Does.StartWith(expected[i].PurposeStart));
        }
    }

    [Test]
    public void Render_PidKeys_FormatThePidIntoTheCall()
    {
        var tracked = Render(new TestInstanceHint(TestInstanceHintKey.StopWhenDone, TrackedPid), _ => true).Single();
        var other = Render(new TestInstanceHint(TestInstanceHintKey.StopWhenDone, 7), _ => true).Single();
        var untracked = Render(new TestInstanceHint(TestInstanceHintKey.StopWhenDone), _ => true);

        Assert.That(tracked.Arguments, Is.EquivalentTo(ParseArguments("operation=StopTestInstance;pid=4321")));
        Assert.That(other.Arguments, Is.EquivalentTo(ParseArguments("operation=StopTestInstance;pid=7")));
        Assert.That(untracked, Is.Empty);
    }

    [TestCase(TestInstanceHintKey.BuildOutputMissing, "Build", new[] { "McpServerControl" })]
    [TestCase(TestInstanceHintKey.BuildOutputMissing, "McpServerControl", new[] { "Build" })]
    [TestCase(TestInstanceHintKey.StopWhenDone, "McpServerControl", new string[0])]
    public void Render_ToolNotCallable_OmitsThatCall(TestInstanceHintKey key, string blockedTool, string[] expectedTools)
    {
        var hints = Render(FactFor(key), tool => tool != blockedTool);

        Assert.That(hints.Select(hint => hint.Tool).ToArray(), Is.EqualTo(expectedTools));
    }

    [Test]
    public void Render_EveryKey_HasACase()
    {
        Assert.That(Cases.Keys, Is.EquivalentTo(Enum.GetValues<TestInstanceHintKey>()));
    }

    private static TestInstanceHint FactFor(TestInstanceHintKey key) =>
        new(key, key == TestInstanceHintKey.StopWhenDone ? TrackedPid : null);

    private static IReadOnlyList<ResponseHint> Render(TestInstanceHint fact, Func<string, bool> isCallable)
    {
        IFactRenderer renderer = new TestInstanceHintRenderer();

        return renderer.Render(fact, new RenderContext(CallingTool, isCallable));
    }

    private static Dictionary<string, string> ParseArguments(string arguments) =>
        string.IsNullOrEmpty(arguments)
            ? new Dictionary<string, string>()
            : arguments
                .Split(';')
                .Select(pair => pair.Split('=', 2))
                .ToDictionary(pair => pair[0], pair => pair[1]);
}
