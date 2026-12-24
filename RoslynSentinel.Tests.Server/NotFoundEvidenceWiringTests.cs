using System.Reflection;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Wiring coverage for the not-found evidence note: a real operation blob on disk, the caller context the call filter
/// sets, and the note reaching both the marshaller (returned errors) and the failure handler (thrown errors).
/// </summary>
[TestFixture]
public class NotFoundEvidenceWiringTests
{
    private static readonly MethodInfo AnyMethod = typeof(NotFoundEvidenceWiringTests).GetMethod(nameof(AnyMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    private string _root = null!;

    private static void AnyMethodTarget()
    {
    }

    [SetUp]
    public async Task SetUp()
    {
        OperationContext.Set(null);
        _root = Path.Combine(Path.GetTempPath(), "rs-notfound-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        OperationContext.Set(new OperationContext("b7", "implementer", "RenameSymbol", "drop Bar", 0) { SessionId = "s1" });
        await OperationBlobWriter.WriteAsync(
            "RenameSymbol",
            Guid.NewGuid().ToString("N")[..8],
            [new OperationItemRecord { FilePath = Path.Combine(_root, "Foo.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = "class Foo { void Bar() { } }" }],
            _root);
        OperationContext.Set(null);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void SetCaller(string? agentId = "main") =>
        OperationContext.Set(new OperationContext(agentId, null, "GetMethodSource", null, 0)
        {
            SessionId = "s1",
            TargetFilePath = "Foo.cs",
            MissingTerm = "Bar",
            SolutionRoot = _root,
        });

    private static JsonObject BodyOf(object? marshalled) => JsonNode.Parse((string)marshalled!)!.AsObject();

    private static string TextOf(CallToolResult result) =>
        string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static JsonNode? OtherDataOf(JsonObject body) => body["errorData"]?["otherData"];

    [Test]
    public async Task Marshaller_ReturnedNotFound_CarriesNote()
    {
        SetCaller();
        var marshaller = new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance);
        var result = new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError("NotFound", "missing") };

        object? marshalled = await marshaller.MarshalAsync(
            "GetMethodSource", AnyMethod, result, typeof(object), McpJsonUtilities.DefaultOptions, TestContext.CurrentContext.CancellationToken);

        JsonObject body = BodyOf(marshalled);
        JsonObject item = body["errorData"]!["otherData"]![0]!.AsObject();
        Assert.That(item["source"]!.GetValue<string>(), Is.EqualTo("EditAttribution"));
        Assert.That(item["message"]!.GetValue<string>(), Does.Contain("`b7`"));
        Assert.That(body.ContainsKey("findings"), Is.False);
        Assert.That(body["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo("NotFound"));
    }

    [Test]
    public async Task Marshaller_OtherError_Unchanged()
    {
        SetCaller();
        var marshaller = new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance);
        var result = new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError("InvalidArgument", "bad") };

        object? marshalled = await marshaller.MarshalAsync(
            "GetMethodSource", AnyMethod, result, typeof(object), McpJsonUtilities.DefaultOptions, TestContext.CurrentContext.CancellationToken);

        Assert.That(BodyOf(marshalled).ContainsKey("findings"), Is.False);
        Assert.That(OtherDataOf(BodyOf(marshalled)), Is.Null);
    }

    [Test]
    public async Task Marshaller_NotFoundWithoutAgentId_Unchanged()
    {
        SetCaller(agentId: null);
        var marshaller = new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance);
        var result = new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError("NotFound", "missing") };

        object? marshalled = await marshaller.MarshalAsync(
            "GetMethodSource", AnyMethod, result, typeof(object), McpJsonUtilities.DefaultOptions, TestContext.CurrentContext.CancellationToken);

        Assert.That(BodyOf(marshalled).ContainsKey("findings"), Is.False);
        Assert.That(OtherDataOf(BodyOf(marshalled)), Is.Null);
    }

    [Test]
    public async Task Marshaller_Success_Unchanged()
    {
        SetCaller();
        var marshaller = new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance);
        var result = new SentinelCallToolResult<object> { IsError = false, SuccessData = "ok" };

        object? marshalled = await marshaller.MarshalAsync(
            "GetMethodSource", AnyMethod, result, typeof(object), McpJsonUtilities.DefaultOptions, TestContext.CurrentContext.CancellationToken);

        Assert.That(BodyOf(marshalled).ContainsKey("findings"), Is.False);
        Assert.That(OtherDataOf(BodyOf(marshalled)), Is.Null);
    }

    [Test]
    public void FailureHandler_ThrownNotFound_CarriesNote()
    {
        SetCaller();

        CallToolResult result = CallToolFailureHandler.ToFailureResult(new NotFoundException("no match"), "ReplaceSnippet");

        JsonObject body = JsonNode.Parse(TextOf(result))!.AsObject();
        JsonObject item = body["errorData"]!["otherData"]![0]!.AsObject();
        Assert.That(item["source"]!.GetValue<string>(), Is.EqualTo("EditAttribution"));
        Assert.That(item["message"]!.GetValue<string>(), Does.Contain("`b7`"));
        Assert.That(body.ContainsKey("findings"), Is.False);
        Assert.That(body["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo("NotFound"));
    }

    [Test]
    public void FailureHandler_OtherError_Unchanged()
    {
        SetCaller();

        CallToolResult result = CallToolFailureHandler.ToFailureResult(new InvalidOperationException("boom"), "ReplaceSnippet");

        JsonObject body = JsonNode.Parse(TextOf(result))!.AsObject();
        Assert.That(body.ContainsKey("findings"), Is.False);
        Assert.That(OtherDataOf(body), Is.Null);
    }

    [Test]
    public void FailureHandler_ExceptionTextWithAbsolutePath_IsSanitised()
    {
        // Exception text reaches the caller, so an absolute path inside it must be reduced to its file name
        // before the result is built. The folder segment is the signal: it must be gone, the file name kept.
        CallToolResult result = CallToolFailureHandler.ToFailureResult(
            new System.Text.Json.JsonException(@"bad value in C:\secret\folder\input.cs"), "ReplaceSnippet");

        string text = TextOf(result);
        JsonObject body = JsonNode.Parse(text)!.AsObject();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(body["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(text, Does.Contain("input.cs"));
            Assert.That(text, Does.Not.Contain("secret"));
        }
    }
}
