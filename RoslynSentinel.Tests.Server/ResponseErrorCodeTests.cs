using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Telemetry;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// <see cref="ResponseErrorCode.Read"/> precedence (errorData.errorCode, then top-level errorCode) and the errorCode that
/// <see cref="OffloadPointerResult"/> carries when the offload filter replaces a failing body.
/// </summary>
// The offload cases call LargeResultOffloadFilter.InvokeAsync, which reads process-wide inline budget state.
[TestFixture]
[NonParallelizable]
public class ResponseErrorCodeTests
{
    private const string ToolName = "SomeTool";

    private string _tempRoot = null!;

    private static int DefaultThreshold => LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);

    private static int WholeThreshold => LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole);

    [SetUp]
    public void SetUp()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "response-error-code-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Test]
    public void Read_NestedErrorDataCode_ReturnsNestedCode()
    {
        var body = new JsonObject
        {
            ["isError"] = true,
            ["errorData"] = new JsonObject { ["errorCode"] = FailureCode.NotFound, ["message"] = "gone" },
        };

        Assert.That(ReadCode(body), Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public void Read_TopLevelErrorCode_ReturnsTopLevelCode()
    {
        var body = new JsonObject
        {
            ["isError"] = true,
            ["errorCode"] = FailureCode.InvalidArgument,
            ["successData"] = new JsonObject(),
        };

        Assert.That(ReadCode(body), Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void Read_NestedAndTopLevelBothPresent_NestedWins()
    {
        var body = new JsonObject
        {
            ["isError"] = true,
            ["errorCode"] = FailureCode.InvalidArgument,
            ["errorData"] = new JsonObject { ["errorCode"] = FailureCode.NotFound },
        };

        Assert.That(ReadCode(body), Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public void Read_BlankNestedCode_FallsBackToTopLevel()
    {
        var body = new JsonObject
        {
            ["isError"] = true,
            ["errorCode"] = FailureCode.InvalidArgument,
            ["errorData"] = new JsonObject { ["errorCode"] = "   " },
        };

        Assert.That(ReadCode(body), Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void Read_NoCodeAnywhere_ReturnsNull()
    {
        var body = new JsonObject
        {
            ["isError"] = false,
            ["successData"] = new JsonObject { ["totalRecords"] = 0 },
        };

        Assert.That(ReadCode(body), Is.Null);
    }

    [Test]
    public void Read_NonObjectBody_ReturnsNull()
    {
        var array = new JsonArray(new JsonObject { ["errorCode"] = FailureCode.NotFound });

        Assert.That(ReadCode(array), Is.Null);
        Assert.That(ReadCode(JsonValue.Create(42)), Is.Null);
    }

    [Test]
    public async Task OffloadPointer_FailureWithTopLevelCodeAndPayload_CarriesCodeAndNoErrorData()
    {
        var body = BodyOfLength(WholeThreshold + 1000, pad => new JsonObject
        {
            ["isError"] = true,
            ["errorCode"] = FailureCode.InvalidArgument,
            ["successData"] = pad,
        });

        var result = await RunFilterAsync(() => ValueTask.FromResult(TextResult(body)));

        var pointer = ParsePointer(result);
        Assert.That(pointer.Offloaded, Is.True);
        Assert.That(pointer.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(pointer.ErrorData, Is.Null);
    }

    [Test]
    public async Task OffloadPointer_FailureWithNestedCodeAndPayload_CarriesNestedCode()
    {
        var body = BodyOfLength(WholeThreshold + 1000, pad => new JsonObject
        {
            ["isError"] = true,
            ["errorData"] = new JsonObject { ["errorCode"] = FailureCode.NotFound, ["message"] = "gone" },
            ["successData"] = pad,
        });

        var result = await RunFilterAsync(() => ValueTask.FromResult(TextResult(body)));

        var pointer = ParsePointer(result);
        Assert.That(pointer.Offloaded, Is.True);
        Assert.That(pointer.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(pointer.ErrorData, Is.Null);
    }

    [Test]
    public async Task OffloadPointer_ErrorOnlyBody_KeepsCodeInErrorDataAndOmitsTopLevelCode()
    {
        var body = BodyOfLength(WholeThreshold + 1000, pad => new JsonObject
        {
            ["isError"] = true,
            ["errorData"] = new JsonObject { ["errorCode"] = FailureCode.NotFound, ["message"] = "gone" },
            ["detail"] = pad,
        });

        var result = await RunFilterAsync(() => ValueTask.FromResult(TextResult(body)));

        var pointer = ParsePointer(result);
        Assert.That(pointer.Offloaded, Is.True);
        Assert.That(pointer.ErrorData, Is.Not.Null);
        Assert.That(pointer.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(pointer.ErrorCode, Is.Null);
    }

    [Test]
    public async Task OffloadPointer_SuccessfulBody_HasNoErrorCode()
    {
        var body = BodyOfLength(DefaultThreshold + 1000, pad => new JsonObject
        {
            ["isError"] = false,
            ["successData"] = pad,
        });

        var result = await RunFilterAsync(() => ValueTask.FromResult(TextResult(body)));

        var pointer = ParsePointer(result);
        Assert.That(pointer.Offloaded, Is.True);
        Assert.That(pointer.ErrorCode, Is.Null);
        Assert.That(pointer.ErrorData, Is.Null);
    }

    private static string? ReadCode(JsonNode body)
    {
        using var document = JsonDocument.Parse(body.ToJsonString());
        return ResponseErrorCode.Read(document.RootElement);
    }

    private ValueTask<CallToolResult> RunFilterAsync(Func<ValueTask<CallToolResult>> next) =>
        LargeResultOffloadFilter.InvokeAsync(ToolName, () => _tempRoot, null, next, CancellationToken.None);

    private static CallToolResult TextResult(string body) =>
        new() { Content = [new TextContentBlock { Text = body }] };

    private static string TextOf(CallToolResult result) =>
        result.Content.OfType<TextContentBlock>().Single().Text;

    private static OffloadPointerResult ParsePointer(CallToolResult result) =>
        JsonSerializer.Deserialize<OffloadPointerResult>(TextOf(result), SentinelToolFactory.WireSerializerOptions)!;

    // Pads the body with filler so its serialized length is exactly chars.
    private static string BodyOfLength(int chars, Func<string, JsonObject> build)
    {
        var emptyLength = build(string.Empty).ToJsonString().Length;
        var body = build(new string('x', chars - emptyLength)).ToJsonString();
        Assert.That(body.Length, Is.EqualTo(chars));
        return body;
    }
}
