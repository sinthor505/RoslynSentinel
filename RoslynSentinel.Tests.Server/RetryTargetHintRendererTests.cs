using System.Text.Json;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

// Asserts only the typed fields of the rendered hint: Tool, Arguments and the hint count.
[TestFixture]
public class RetryTargetHintRendererTests
{
    private static readonly IReadOnlyDictionary<string, string> SearchFallback =
        new Dictionary<string, string> { ["mode"] = TargetNotFoundHintRenderer.SymbolMode, ["query"] = "Bar" };

    private static Dictionary<string, JsonElement> Args(string json)
        => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static RetryTargetHint ByName(string name, string? failed = null, string? corrected = null)
        => new(new CandidateSelection { Name = name }, failed, corrected);

    private static IReadOnlyList<ResponseHint> Render(RetryTargetHint fact, RenderContext context)
        => ((IFactRenderer)new RetryTargetHintRenderer()).Render(fact, context);

    [Test]
    public void CallersOwnTool_IsRepeatedWithTheTarget()
    {
        var context = new RenderContext("FindReferences", _ => true, null, Args("""{"symbolName":"Foo","kind":"callers","reason":"x"}"""));

        var hints = Render(ByName("Bar"), context);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo("FindReferences"));
        Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string> { ["symbolName"] = "Bar", ["kind"] = "callers" }));
    }

    [Test]
    public void FailedValue_ReplacesTheEqualArgument()
    {
        var context = new RenderContext(
            "FindReferences",
            _ => true,
            null,
            Args("""{"symbolName":"Foo","kind":"callers","includeTests":false,"reason":"x"}"""));

        var hints = Render(ByName("Bar", failed: "Foo", corrected: "Bar"), context);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo("FindReferences"));
        // The semantic-replace case: every other original argument is kept.
        Assert.That(
            hints[0].Arguments,
            Is.EqualTo(new Dictionary<string, string> { ["symbolName"] = "Bar", ["kind"] = "callers", ["includeTests"] = "false" }));
    }

    [Test]
    public void FailedValueInTwoArguments_FallsBackToSearch()
    {
        var context = new RenderContext("FindReferences", _ => true, null, Args("""{"symbolName":"Foo","contextSnippet":"Foo"}"""));

        var hints = Render(ByName("Bar", failed: "Foo", corrected: "Bar"), context);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo("Search"));
        Assert.That(hints[0].Arguments, Is.EqualTo(SearchFallback));
    }

    [Test]
    public void UnknownOrUnchangedCall_FallsBackToSearch()
    {
        var original = Args("""{"symbolName":"Bar","kind":"callers"}""");
        var contexts = new[]
        {
            new RenderContext(null, _ => true, null, original),
            new RenderContext("FindReferences", _ => true),
            new RenderContext("FindReferences", name => name == "Search", null, original),
            // The repeated call would equal the call that failed.
            new RenderContext("FindReferences", _ => true, null, original),
        };

        Assert.Multiple(() =>
        {
            foreach (var context in contexts)
            {
                var hints = Render(ByName("Bar"), context);

                Assert.That(hints, Has.Count.EqualTo(1));
                Assert.That(hints[0].Tool, Is.EqualTo("Search"));
                Assert.That(hints[0].Arguments, Is.EqualTo(SearchFallback));
            }
        });
    }
}
