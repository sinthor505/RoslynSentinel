using System.Text.Json;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Basic.Navigation;

namespace RoslynSentinel.Tests.Server;

// Asserts only the typed fields of the rendered hint: Tool, Arguments and the hint count, plus the pending reason constant.
[TestFixture]
public class RetryInputsHintRendererTests
{
    private static Dictionary<string, JsonElement> Args(string json)
        => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static IReadOnlyList<ResponseHint> Render(RetryInputsHint fact, RenderContext context)
        => ((IFactRenderer)new RetryInputsHintRenderer()).Render(fact, context);

    [Test]
    public void SetAndRemove_ChangeTheCallersCall()
    {
        var original = Args("""{"query":"Foo","fileGlob":"**/*.cs","mode":"text"}""");
        var context = new RenderContext("Search", _ => true, null, original);
        var fact = new RetryInputsHint(new Dictionary<string, string> { ["exactMatch"] = "false" }, ["fileGlob"]);

        var hints = Render(fact, context);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo("Search"));
        Assert.That(
            hints[0].Arguments,
            Is.EqualTo(new Dictionary<string, string> { ["query"] = "Foo", ["mode"] = "text", ["exactMatch"] = "false" }));
    }

    [Test]
    public void NoCall_IsPending()
    {
        var reasons = new List<string>();
        var context = new RenderContext(null, _ => true, reasons.Add);
        var fact = new RetryInputsHint(new Dictionary<string, string> { ["exactMatch"] = "false" }, ["fileGlob"]);

        var hints = Render(fact, context);

        Assert.Multiple(() =>
        {
            Assert.That(hints, Is.Empty);
            Assert.That(reasons, Does.Contain(RetryInputsHintRenderer.NoCallPendingReason));
        });
    }
}
