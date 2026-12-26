using System.Text.Json;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class AmbiguousPathHintRendererTests
{
    private static readonly AmbiguousPathHint Fact = new("Dup.cs", [@"C:\repo\A\Dup.cs", @"C:\repo\B\Dup.cs"]);

    private static IReadOnlyList<ResponseHint> Render(string toolName, Dictionary<string, object> arguments, List<string>? pending = null)
        => ((IFactRenderer)new AmbiguousPathHintRenderer()).Render(
            Fact,
            new RenderContext(
                toolName,
                _ => true,
                reason => pending?.Add(reason),
                arguments.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value))));

    [TestCase("ReadFile", "filePath")]
    [TestCase("GetFileOutline", "filePath")]
    public void EachCandidate_FillsTheArgumentThatHeldTheName(string toolName, string argument)
    {
        var hints = Render(toolName, new() { ["reason"] = "test message", [argument] = "Dup.cs" });

        Assert.That(hints.Select(hint => hint.Tool), Is.All.EqualTo(toolName));
        Assert.That(hints.Select(hint => hint.Arguments![argument]), Is.EqualTo(Fact.CandidatePaths));
    }

    [Test]
    public void FullPathThatDoesNotExist_IsReplacedByFileName()
    {
        var hints = Render("ReadFile", new() { ["filePath"] = @"C:\repo\Dup.cs" });

        Assert.That(hints.Select(hint => hint.Arguments!["filePath"]), Is.EqualTo(Fact.CandidatePaths));
    }

    [Test]
    public void NameInsideABatchArgument_IsReplacedThere()
    {
        var hints = Render("ReplaceSnippet", new()
        {
            ["action"] = "apply",
            ["batchEdits"] = new[] { new Dictionary<string, string> { ["filePath"] = "Dup.cs", ["oldContent"] = "a", ["newContent"] = "b" } },
        });

        var paths = hints.Select(hint => JsonDocument.Parse(hint.Arguments!["batchEdits"]).RootElement[0].GetProperty("filePath").GetString());
        Assert.That(paths, Is.EqualTo(Fact.CandidatePaths));
    }

    [Test]
    public void NoArgumentHoldingTheName_IsPending()
    {
        var pending = new List<string>();

        var hints = Render("ReadFile", new() { ["filePath"] = "Other.cs" }, pending);

        Assert.That(hints, Is.Empty);
        Assert.That(pending, Does.Contain(AmbiguousPathHintRenderer.NoArgumentPendingReason));
    }
}
