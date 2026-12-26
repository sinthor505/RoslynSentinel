using System.Text.Json;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Core.CallArgs;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
// On the fixture, not the one method that needs it: with ParallelScope.Fixtures a method-level marker does not stop the method
// running beside other fixtures, and they then read the overridden catalog.
[NonParallelizable] // sets the process-wide ToolCallHint.Current
public class CallBuilderTests
{
    private sealed class ProjectDocArgs : IToolCallArgs
    {
        public static string ToolName => "ProjectDoc";
    }

    [Test]
    public void Call_UncallableTool_ReturnsNull()
    {
        var context = new RenderContext("ProjectDoc", _ => false);

        var hint = CallBuilder.Call<ProjectDocArgs>(context, "Read the trailers", new CallArg<ProjectDocArgs>("action", "trailers"));

        Assert.That(hint, Is.Null);
    }

    private static Dictionary<string, JsonElement> Original(string json)
        => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    [Test]
    public void SameCall_ReplacesAndRemoves_OriginalArguments()
    {
        var original = Original("""{"mode":"text","query":"Foo","exactMatch":true,"projectName":"P","maxResults":5,"reason":"x"}""");
        var context = new RenderContext("Search", _ => true, null, original);

        var hint = CallBuilder.SameCall(
            context,
            "Repeat with substring matching",
            new Dictionary<string, string> { ["exactMatch"] = "false" },
            ["projectName"]);

        Assert.That(hint, Is.Not.Null);
        Assert.That(hint!.Tool, Is.EqualTo("Search"));
        Assert.That(
            hint.Arguments,
            Is.EqualTo(new Dictionary<string, string> { ["mode"] = "text", ["query"] = "Foo", ["exactMatch"] = "false", ["maxResults"] = "5" }));
    }

    [Test]
    public void SameCall_UnknownParameterOrCall_ReturnsNull()
    {
        var original = Original("""{"query":"Foo"}""");
        var set = new Dictionary<string, string> { ["exactMatch"] = "false" };
        string[] remove = [];

        Assert.Multiple(() =>
        {
            Assert.That(CallBuilder.SameCall(new RenderContext(null, _ => true, null, original), "p", set, remove), Is.Null);
            Assert.That(CallBuilder.SameCall(new RenderContext("Search", _ => true), "p", set, remove), Is.Null);
            Assert.That(CallBuilder.SameCall(new RenderContext("Search", _ => false, null, original), "p", set, remove), Is.Null);
            Assert.That(
                CallBuilder.SameCall(
                    new RenderContext("Search", _ => true, null, original),
                    "p",
                    new Dictionary<string, string> { ["noSuchParameter"] = "1" },
                    remove),
                Is.Null);
        });
    }

    [Test]
    public void Format_MatchesToolCallHintNext()
    {
        var context = new RenderContext("ProjectDoc", _ => true);

        var hint = CallBuilder.Call<ProjectDocArgs>(context, "Read the trailers", new CallArg<ProjectDocArgs>("action", "trailers"));

        Assert.That(hint, Is.Not.Null);
        var expected = ToolCallHint.Next("ProjectDoc", "Read the trailers", ("action", "trailers"));
        Assert.That(CallBuilder.Format(hint!), Is.EqualTo(expected));
    }

    // The argument validator refuses validateOnApply:false where the parameter is hidden, so no such call is offered there.
    [TestCase(true)]
    [TestCase(false)]
    public void SameCall_ValidateOnApplyFalse_OfferedOnlyWhereTheParameterIsNotHidden(bool hidden)
    {
        using var schema = JsonDocument.Parse(hidden
            ? """{"type":"object","properties":{"filePath":{"type":"string"}}}"""
            : """{"type":"object","properties":{"filePath":{"type":"string"},"validateOnApply":{"type":"boolean"}}}""");
        ToolCallHint.Current = ToolSignatureCatalog.FromSchemas(
            new[] { KeyValuePair.Create("DeleteFile", schema.RootElement.Clone()) },
            hidden ? new Dictionary<string, IReadOnlyCollection<string>> { ["DeleteFile"] = ["validateOnApply"] } : null);
        try
        {
            var context = new RenderContext("DeleteFile", _ => true, null, Original("""{"filePath":"A.cs","reason":"x"}"""));

            var hint = CallBuilder.SameCall(context, "p", new Dictionary<string, string> { ["validateOnApply"] = "false" }, []);

            Assert.That(hint is null, Is.EqualTo(hidden));
        }
        finally
        {
            ToolCallHint.Current = null!;
        }
    }
}
