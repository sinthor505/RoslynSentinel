using System.Linq;
using System.Text.Json.Nodes;

using ModelContextProtocol.Protocol;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Server.Advanced.Response;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Plan step 4 (plan_result_envelope_step8_wire_shapes): the <see cref="WireShapeKind.SingleData"/> transforms run on
/// hand-written JSON bodies through <c>WireShape.Apply</c>. Asserts parsed keys and values, never whole strings.
/// </summary>
[TestFixture]
public class SingleDataShapeTests
{
    private const string PagingTool = "GetLargeResult";

    private static CallToolResult ResultWith(string text) => new()
    {
        Content = [new TextContentBlock { Text = text }],
    };

    private static string TextOf(CallToolResult result) =>
        result.Content.OfType<TextContentBlock>().Single().Text;

    private static JsonObject ShapeSingleData(string body, string? toolName)
    {
        var result = ResultWith(body);
        WireShape.For(WireShapeKind.SingleData).Apply(result, toolName);
        return JsonNode.Parse(TextOf(result))!.AsObject();
    }

    [Test]
    public void FailedResultObject_GoesToData()
    {
        var body = ShapeSingleData("""{"isError":true,"errorCode":"X","successData":{"a":1}}""", "SomeTool");

        Assert.Multiple(() =>
        {
            Assert.That(body["data"]!["a"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(body["errorCode"]!.GetValue<string>(), Is.EqualTo("X"));
            Assert.That(body.ContainsKey("message"), Is.False);
            Assert.That(body.ContainsKey("successData"), Is.False);
        });
    }

    [Test]
    public void ErrorBody_FieldsMoveToTop()
    {
        var body = ShapeSingleData(
            """{"isError":true,"errorData":{"errorCode":"E1","message":"m","detail":"d","structuredDetail":{"k":"v"},"otherData":[{"source":"fromError"}]},"otherData":[{"source":"fromTop"}]}""",
            "SomeTool");

        Assert.Multiple(() =>
        {
            Assert.That(body.ContainsKey("data"), Is.False);
            Assert.That(body.ContainsKey("errorData"), Is.False);
            Assert.That(body["errorCode"]!.GetValue<string>(), Is.EqualTo("E1"));
            Assert.That(body["message"]!.GetValue<string>(), Is.EqualTo("m"));
            Assert.That(body["detail"]!.GetValue<string>(), Is.EqualTo("d"));
            Assert.That(body["structuredDetail"]!["k"]!.GetValue<string>(), Is.EqualTo("v"));

            var otherData = body["otherData"]!.AsArray();
            Assert.That(otherData.Count, Is.EqualTo(2));
            Assert.That(otherData[0]!["source"]!.GetValue<string>(), Is.EqualTo("fromTop"));
            Assert.That(otherData[1]!["source"]!.GetValue<string>(), Is.EqualTo("fromError"));
        });
    }

    [Test]
    public void SequencePage_IsFlattened()
    {
        var body = ShapeSingleData(
            """{"isError":false,"nextOffset":3,"hasMoreData":true,"successData":{"path":"successData.a, successData.b","offset":2,"returned":2,"total":4,"unit":"records","hasMoreData":false,"envelope":{"isError":false,"successData":{"a":[1],"b":[2]}}}}""",
            PagingTool);

        Assert.Multiple(() =>
        {
            Assert.That(body.ContainsKey("envelope"), Is.False);
            Assert.That(body.ContainsKey("successData"), Is.False);
            Assert.That(body["data"]!["a"]![0]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(body["data"]!["b"]![0]!.GetValue<int>(), Is.EqualTo(2));
            Assert.That(body["path"]!.GetValue<string>(), Is.EqualTo("data.a, data.b"));
            Assert.That(body["offset"]!.GetValue<int>(), Is.EqualTo(2));
            Assert.That(body["returned"]!.GetValue<int>(), Is.EqualTo(2));
            Assert.That(body["total"]!.GetValue<int>(), Is.EqualTo(4));
            Assert.That(body["unit"]!.GetValue<string>(), Is.EqualTo("records"));
            Assert.That(body["hasMoreData"]!.GetValue<bool>(), Is.False);
            Assert.That(body.ContainsKey("nextOffset"), Is.False);
        });
    }

    [Test]
    public void PathPage_IsFlattened()
    {
        var body = ShapeSingleData(
            """{"isError":false,"successData":{"path":"successData.matches","offset":0,"returned":2,"total":5,"unit":"items","nextOffset":2,"hasMoreData":true,"items":[{"id":1},{"id":2}]}}""",
            PagingTool);

        Assert.Multiple(() =>
        {
            Assert.That(body.ContainsKey("successData"), Is.False);
            Assert.That(body["path"]!.GetValue<string>(), Is.EqualTo("data.matches"));
            Assert.That(body["offset"]!.GetValue<int>(), Is.EqualTo(0));
            Assert.That(body["returned"]!.GetValue<int>(), Is.EqualTo(2));
            Assert.That(body["total"]!.GetValue<int>(), Is.EqualTo(5));
            Assert.That(body["unit"]!.GetValue<string>(), Is.EqualTo("items"));
            Assert.That(body["nextOffset"]!.GetValue<int>(), Is.EqualTo(2));
            Assert.That(body["hasMoreData"]!.GetValue<bool>(), Is.True);

            var data = body["data"]!.AsObject();
            Assert.That(data.Select(p => p.Key).ToArray(), Is.EqualTo(new[] { "items" }));
            Assert.That(data["items"]!.AsArray().Count, Is.EqualTo(2));
            Assert.That(data["items"]![0]!["id"]!.GetValue<int>(), Is.EqualTo(1));
        });
    }

    [Test]
    public void StructuredPaths_UseDataPrefix()
    {
        var body = ShapeSingleData(
            """{"isError":false,"successData":{"ok":true},"largeResult":{"resultType":"Envelope","omitted":[{"path":"successData.matches","returned":0,"total":5,"unit":"items"}]}}""",
            "SomeTool");

        Assert.Multiple(() =>
        {
            Assert.That(body["data"]!["ok"]!.GetValue<bool>(), Is.True);
            Assert.That(body["largeResult"]!["omitted"]![0]!["path"]!.GetValue<string>(), Is.EqualTo("data.matches"));
        });
    }

    [Test]
    public void DefaultShape_LeavesTextUnchanged()
    {
        const string body = """{"isError":false,"successData":{"a":1},"nextOffset":2}""";
        var result = ResultWith(body);

        WireShape.For(WireShapeKind.Default).Apply(result, PagingTool);

        Assert.That(TextOf(result), Is.EqualTo(body));
    }
}
