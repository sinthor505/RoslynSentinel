using System.Linq;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class BuildHintRendererTests
{
    private const string CallingTool = "Build";

    // Each expected call is "tool|name=value;name=value|purpose". An empty arguments part means no arguments.
    // Purposes are literals on purpose (plan Q28).
    private static readonly Dictionary<BuildHintKey, string[]> Cases = new()
    {
        [BuildHintKey.ScopeResolvedNothing] = ["ListAll|kind=all|to see valid project/file names."],
        [BuildHintKey.SolutionHasNoProjects] =
        [
            "LoadSolution||with a populated .slnx/.sln.",
            "ListAll|kind=all|to inspect the current workspace.",
        ],
        [BuildHintKey.FixBuildErrors] = ["Build|level=quickBuild|after fixing the errors in this result (root-cause project first)."],
    };

    private static IEnumerable<BuildHintKey> CaseKeys() => Cases.Keys;

    [TestCaseSource(nameof(CaseKeys))]
    public void Render_Key_CallsToolsWithArguments(BuildHintKey key)
    {
        var hints = Render(key, _ => true);

        AssertCalls(hints, Cases[key]);
    }

    [TestCase(BuildHintKey.ScopeResolvedNothing)]
    [TestCase(BuildHintKey.SolutionHasNoProjects)]
    public void Render_ListAllNotCallable_FallsBackToListSolutionItems(BuildHintKey key)
    {
        var hints = Render(key, tool => tool != "ListAll");

        AssertCalls(hints, Cases[key].Select(entry => entry.Replace("ListAll|", "ListSolutionItems|")).ToArray());
    }

    [Test]
    public void Render_NothingCallable_OmitsTheListingSentence()
    {
        bool NoListing(string tool) => tool is not ("ListAll" or "ListSolutionItems");

        Assert.That(Render(BuildHintKey.ScopeResolvedNothing, NoListing), Is.Empty);

        var hints = Render(BuildHintKey.SolutionHasNoProjects, NoListing);
        Assert.That(hints.Select(hint => hint.Tool), Is.EqualTo(new[] { "LoadSolution" }));

        var none = Render(BuildHintKey.SolutionHasNoProjects, tool => tool is not ("ListAll" or "ListSolutionItems" or "LoadSolution"));
        Assert.That(none, Is.Empty);
    }

    [Test]
    public void Render_EveryKey_HasACase()
    {
        Assert.That(Cases.Keys, Is.EquivalentTo(Enum.GetValues<BuildHintKey>()));
    }

    private static void AssertCalls(IReadOnlyList<ResponseHint> hints, string[] expected)
    {
        Assert.That(hints, Has.Count.EqualTo(expected.Length));
        for (var i = 0; i < expected.Length; i++)
        {
            var parts = expected[i].Split('|');
            var arguments = parts[1].Length == 0
                ? new Dictionary<string, string>()
                : parts[1]
                    .Split(';')
                    .Select(pair => pair.Split('=', 2))
                    .ToDictionary(pair => pair[0], pair => pair[1]);
            Assert.That(hints[i].Kind, Is.EqualTo(ResponseHintKind.NextCall));
            Assert.That(hints[i].Tool, Is.EqualTo(parts[0]));
            Assert.That(hints[i].Arguments, Is.EquivalentTo(arguments));
            Assert.That(hints[i].Text, Is.EqualTo(parts[2]));
        }
    }

    private static IReadOnlyList<ResponseHint> Render(BuildHintKey key, Func<string, bool> isCallable)
    {
        IFactRenderer renderer = new BuildHintRenderer();

        return renderer.Render(new BuildHint(key), new RenderContext(CallingTool, isCallable));
    }
}
