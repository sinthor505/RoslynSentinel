using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The facts of a write refusal and of a chokepoint finding reach the response <c>hints</c> as ready calls: the thrown
/// refusal through CallToolFailureHandler, the finding on a success payload through RenderingResultMarshaller.
/// Asserts hint tools and argument values only, never wording.
/// </summary>
[TestFixture]
public class WriteRefusalHintWireTests
{
    private const string FileName = "Sample.cs";

    private ServiceProvider _provider = null!;

    [SetUp]
    public void SetUp()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRendering();
        _provider = services.BuildServiceProvider();
    }

    [TearDown]
    public void TearDown() => _provider.Dispose();

    [TestCase(FailureCode.StaleRead)]
    [TestCase(FailureCode.ConcurrentEditRefused)]
    public void ThrownRefusal_GetsAReadFileHint(string code)
    {
        var refused = new ApplyChangesResult(
            IsError: true,
            SucceededFiles: new(),
            FailedFiles: new() { [new FilePathWrapper(FileName)] = "changed" },
            Summary: "refused",
            RefusalCode: code)
        {
            Facts = [new ReadTargetHint(FileName)]
        };
        Assert.That(WriteRefusal.TryMap("WriteFile", refused, out var error), Is.True);

        CallToolResult result = CallToolFailureHandler.ToFailureResult(new ResultErrorException(error), "WriteFile", _provider);

        var body = JsonNode.Parse(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text)))!.AsObject();
        Assert.That(body["errorData"]!["errorCode"]!.GetValue<string>(), Is.EqualTo(code));
        var hints = body["hints"]!.AsArray();
        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0]!["tool"]!.GetValue<string>(), Is.EqualTo("ReadFile"));
        Assert.That(hints[0]!["arguments"]!["filePath"]!.GetValue<string>(), Is.EqualTo(FileName));
    }

    [Test]
    public async Task ReloadFactOnAFinding_GetsAForcedLoadSolutionHint()
    {
        var payload = new ApplyChangesResult(
            IsError: false,
            SucceededFiles: new(),
            FailedFiles: new(),
            Summary: "Applied",
            OtherData: [new OtherDataItem("WriteChokepoint", "m") { Fact = new WorkspaceReloadHint("Sample.slnx") }]);
        var result = new SentinelCallToolResult<ApplyChangesResult> { SuccessData = payload };
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(), _provider.GetRequiredService<FactRenderDispatcher>(), null);

        var rendered = (SentinelCallToolResult<ApplyChangesResult>)(await marshaller.MarshalAsync(
            "WriteFile", null!, result, typeof(SentinelCallToolResult<ApplyChangesResult>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None))!;

        Assert.That(rendered.Hints, Has.Count.EqualTo(1));
        Assert.That(rendered.Hints![0].Tool, Is.EqualTo("LoadSolution"));
        Assert.That(rendered.Hints[0].Arguments!["solutionPath"]?.ToString(), Is.EqualTo("Sample.slnx"));
        Assert.That(rendered.Hints[0].Arguments!["forceReload"]?.ToString(), Is.EqualTo("true").IgnoreCase);
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
