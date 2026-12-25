using System.Reflection;
using System.Text.Json;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

// In-process seam: a typed LaunchedTestInstance carrying the StopWhenDone fact goes through the real rendering marshaller and
// must come out with the stop call in hints[]. Pins the fact-to-hint route only; no sentence is asserted.
[TestFixture]
public class LaunchedTestInstanceRenderSeamTests
{
    [Test]
    public async Task Marshal_LaunchedTestInstanceWithStopFact_AddsTheStopHintToHints()
    {
        var launched = new LaunchedTestInstance(
            Url: "http://127.0.0.1:51234/mcp",
            Pid: 777,
            SolutionPath: @"C:\repo\RoslynSentinel.slnx",
            WorkingDir: @"C:\repo\.roslynsentinel\test-instances\777",
            BuildSource: new TestInstanceBuildSource(@"C:\repo\.roslynsentinel\build\out", DateTime.UtcNow, null, null, false),
            LogPaths: new TestInstanceLogPaths(@"C:\repo\out.txt", @"C:\repo\err.txt", @"C:\repo\logs"),
            HowToCall: new TestInstanceHowToCall("note", "tools/list", "tools/call"))
        {
            Facts = [new TestInstanceHint(TestInstanceHintKey.StopWhenDone, 777)],
        };

        var rendered = await RenderedAsync(new SentinelCallToolResult<object> { IsError = false, SuccessData = launched });

        var stopHints = (rendered.Hints ?? []).Where(h => h.Tool == "McpServerControl").ToList();
        Assert.That(stopHints, Has.Count.EqualTo(1));
        Assert.That(stopHints[0].Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(stopHints[0].Arguments!["operation"], Is.EqualTo("StopTestInstance"));
        Assert.That(stopHints[0].Arguments!["pid"], Is.EqualTo("777"));
    }

    // Routes the result through the rendering decorator over a pass-through inner marshaller, so the envelope comes back unserialized.
    private static async Task<SentinelCallToolResult<object>> RenderedAsync(SentinelCallToolResult<object> result)
    {
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(),
            new FactRenderDispatcher(new IFactRenderer[] { new TestInstanceHintRenderer() }),
            null);
        var rendered = await marshaller.MarshalAsync(
            "McpServerControl", null!, result, typeof(SentinelCallToolResult<object>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<object>)rendered!;
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
