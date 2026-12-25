using System.IO.Pipelines;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Docs;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.Telemetry;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Seam tests for the render points (plan_render_hints_at_top_layer Step 8, D31 and D33): each path (returned result,
/// thrown exception, caught exception) shows its hint once, shows nothing in mode off, and reaches the guidance collector
/// once. Wording is built with <see cref="CallBuilder.Format"/> from the renderer's own output, never a literal.
/// </summary>
[TestFixture]
[NonParallelizable] // the mode switch is a process-wide environment variable, set by the off-mode cases
public sealed class RenderSeamTests
{
    private const string ModeVariable = "ROSLYNSENTINEL_RESULT_MARSHALLER";
    private const string ProbeToolName = "RenderFactProbe";
    private const string ProbeMessage = "the method has no block body";

    private static readonly MethodInfo ProjectDocMethod = typeof(DocumentationTools).GetMethod(nameof(DocumentationTools.ProjectDocTool))!;
    private static readonly ThreadSafetyHint MethodFact = new(ThreadSafetyHintKey.MethodHasNoBlockBody, "Order.cs", "Total");

    [Test]
    public async Task ReturnedResult_NextCallHintOnce()
    {
        using var host = BuildHost(Modes("Workspace"));
        using var wire = await MarshalAsync(NewMarshaller(null), SuccessEnvelope());

        var nextCalls = wire.RootElement.GetProperty("hints").EnumerateArray()
            .Where(hint => hint.GetProperty("kind").GetString() == "NextCall")
            .ToList();
        Assert.That(nextCalls, Has.Count.EqualTo(1));
        Assert.That(nextCalls[0].GetProperty("tool").GetString(), Is.EqualTo("ProjectDoc"));
        Assert.That(nextCalls[0].GetProperty("text").GetString(), Is.EqualTo(DocHintRenderer.TrailersPurpose));
        var successData = wire.RootElement.GetProperty("successData");
        var message = successData.TryGetProperty("message", out var text) ? text.GetString() ?? string.Empty : string.Empty;
        Assert.That(message, Does.Not.Contain(DocHintRenderer.TrailersPurpose));
    }

    [Test]
    public async Task ThrownError_FactsInHints_MessageUnchanged()
    {
        var result = await CallProbeThroughServerAsync();

        Assert.That(result.IsError, Is.True);
        var envelope = EnvelopeOf(result);
        Assert.That(envelope["errorData"]!["message"]!.GetValue<string>(), Is.EqualTo(UnrenderedMessage()), "the thrown message is not rewritten");
        var hints = envelope["hints"]!.AsArray();
        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0]!["kind"]!.GetValue<string>(), Is.EqualTo("NextCall"));
        Assert.That(hints[0]!["tool"]!.GetValue<string>(), Is.EqualTo("GetMethodSource"));
        Assert.That(hints[0]!["arguments"]!["filePath"]!.GetValue<string>(), Is.EqualTo("Order.cs"));
        Assert.That(hints[0]!["arguments"]!["methodName"]!.GetValue<string>(), Is.EqualTo("Total"));
    }

    [Test]
    public void OffMode_NoSentence_ResultPath_NoMarshallerRegistered()
    {
        using var _ = new MarshallerModeScope("off");
        using var host = BuildHost(Modes("Workspace"));

        Assert.That(host.Services.GetService<IToolResultMarshaller>(), Is.Null);
    }

    [Test]
    public async Task OffMode_NoSentence_ThrownPath()
    {
        using var _ = new MarshallerModeScope("off");

        var result = await CallProbeThroughServerAsync();

        Assert.That(result.IsError, Is.True);
        var envelope = EnvelopeOf(result);
        Assert.That(envelope["errorData"]!["message"]!.GetValue<string>(), Is.EqualTo(UnrenderedMessage()), "the error itself is still returned, unchanged");
        Assert.That(envelope["hints"], Is.Null, "no hints in mode off");
    }

    [Test]
    public void OffMode_NoSentence_CaughtPath()
    {
        using var _ = new MarshallerModeScope("off");
        using var host = BuildHost(Modes("Workspace"));

        var caught = new InvalidArgumentException(ProbeMessage) { Facts = [MethodFact] };
        var error = ToolErrorMapper.ToResultError(caught, null!, ProbeToolName);

        Assert.That(error.Message, Is.EqualTo(UnrenderedMessage()), "facts do not change the caught message");
        Assert.That(host.Services.GetService<IToolResultMarshaller>(), Is.Null);
    }

    [Test]
    public async Task UncallableTool_NoHint()
    {
        using var host = BuildHost(Modes("claude-lean"));
        var surface = host.Services.GetRequiredService<ActiveToolSurface>();
        host.Services.GetRequiredService<ToolSurfaceController>().Refresh("test");
        Assert.That(surface.IsCallable("ProjectDoc"), Is.False, "precondition: ProjectDoc is not on the claude-lean surface");
        var marshaller = NewMarshaller(surface);

        using var success = await MarshalAsync(marshaller, SuccessEnvelope());
        Assert.That(success.RootElement.TryGetProperty("hints", out _), Is.False, "no hint for an uncallable tool");

        var failure = new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = new ResultError(FailureCode.InvalidArgument, "bad id") { Facts = [new DocHint(DocHintKey.InvalidDocId)] },
        };
        using var error = await MarshalAsync(marshaller, failure);
        var message = error.RootElement.GetProperty("errorData").GetProperty("message").GetString();
        Assert.That(message, Is.EqualTo("bad id"));
    }

    [Test]
    public async Task RenderedTool_ReachesGuidanceCollector_ResultPath()
    {
        using var collector = ToolGuidanceCollector.Open();

        using var wire = await MarshalAsync(NewMarshaller(null), SuccessEnvelope());

        Assert.That(collector.Suggestions.Count(suggestion => suggestion.ToolName == "ProjectDoc"), Is.EqualTo(1));
    }

    [Test]
    public async Task ReturnedError_FactsInHints_MessageUnchanged()
    {
        var failure = new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = new ResultError(FailureCode.InvalidArgument, ProbeMessage) { Facts = [MethodFact] },
        };

        var rendered = await RenderedReturnedAsync(failure);

        Assert.That(rendered.ErrorData?.Message, Is.EqualTo(ProbeMessage), "the returned message is not rewritten");
        Assert.That(rendered.Hints, Has.Count.EqualTo(1));
        Assert.That(rendered.Hints![0].Tool, Is.EqualTo("GetMethodSource"));
        Assert.That(rendered.Hints[0].Arguments!["filePath"], Is.EqualTo("Order.cs"));
        Assert.That(rendered.Hints[0].Arguments!["methodName"], Is.EqualTo("Total"));
    }

    [Test]
    public async Task RenderedTool_ReachesGuidanceCollector_ReturnedErrorPath()
    {
        using var collector = ToolGuidanceCollector.Open();
        var failure = new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = new ResultError(FailureCode.InvalidArgument, ProbeMessage) { Facts = [MethodFact] },
        };

        var rendered = await RenderedReturnedAsync(failure);

        Assert.That(rendered.Hints, Has.Count.EqualTo(1));
        Assert.That(collector.Suggestions.Count(suggestion => suggestion.ToolName == "GetMethodSource"), Is.EqualTo(1), "one collector record per hint");
    }

    [Test]
    public async Task RenderedTool_ReachesGuidanceCollector_ThrownPath()
    {
        ToolTelemetrySnapshot? snapshot = null;

        var result = await CallProbeThroughServerAsync(services =>
        {
            snapshot = services.GetRequiredService<ToolTelemetry>().Snapshot();
        });

        Assert.That(result.IsError, Is.True);
        Assert.That(snapshot, Is.Not.Null, "the snapshot is read while the host is still up");
        // The ToolTelemetry filter opened the collector for the probe call and issued its suggestion once. The snapshot
        // counts issued suggestions per originating tool but does not name them; the name is in the rendered sentence.
        var origin = snapshot!.Tools.SingleOrDefault(tool => tool.ToolName == ProbeToolName);
        Assert.That(origin?.GuidanceIssued, Is.EqualTo(1L), "the probe's one suggestion (GetMethodSource) is recorded once by the server's telemetry");
    }

    private static SentinelCallToolResult<object> SuccessEnvelope() => new()
    {
        IsError = false,
        SuccessData = new DocTrailerIdResult { Id = "order-pricing-plan", Facts = [new DocHint(DocHintKey.IdNotFound)] },
    };

    private static RenderingResultMarshaller NewMarshaller(ActiveToolSurface? surface) => new(
        new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance),
        new FactRenderDispatcher(new IFactRenderer[] { new DocHintRenderer(), new ThreadSafetyHintRenderer() }),
        surface);

    // Marshals through the given marshaller and parses the wire text it returns.
    private static async Task<JsonDocument> MarshalAsync(IToolResultMarshaller marshaller, SentinelCallToolResult<object> result)
    {
        var marshalled = await marshaller.MarshalAsync(
            "ProjectDoc",
            ProjectDocMethod,
            result,
            typeof(SentinelCallToolResult<object>),
            SentinelToolFactory.WireSerializerOptions,
            CancellationToken.None);

        Assert.That(marshalled, Is.InstanceOf<string>());
        return JsonDocument.Parse((string)marshalled!);
    }

    private static JsonNode EnvelopeOf(CallToolResult result) =>
    JsonNode.Parse(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)))!;

    // The message the failure path gives the probe exception when it carries no facts: the engine message that facts must not change.
    private static string UnrenderedMessage() =>
        ToolErrorMapper.ToResultError(new InvalidArgumentException(ProbeMessage), null!, ProbeToolName).Message;

    // Routes a returned result through the rendering marshaller over a pass-through inner marshaller, so the typed envelope comes back unserialized.
    private static async Task<SentinelCallToolResult<object>> RenderedReturnedAsync(SentinelCallToolResult<object> result)
    {
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(),
            new FactRenderDispatcher(new IFactRenderer[] { new DocHintRenderer(), new ThreadSafetyHintRenderer() }),
            null);
        var rendered = await marshaller.MarshalAsync(
            ProbeToolName, null!, result, typeof(SentinelCallToolResult<object>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<object>)rendered!;
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }

    private static HashSet<string> Modes(params string[] modes) => new(modes, StringComparer.OrdinalIgnoreCase);

    // Builds the server registration in-process (never started), so the render points are wired as they are in the server.
    private static IHost BuildHost(HashSet<string> activeModes)
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddMcpServer().AddRoslynSentinelToolsBasic(services, ShippedToolsets.Resolve(activeModes));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        return hostBuilder.Build();
    }

    // The in-process server pipeline (the CallToolFailureFilterTests harness): the real filter, marshaller and registration,
    // with the probe tool beside the Workspace toolset. The mode is read while the registration is built, so set it first.
    // beforeDispose runs while the host is still up, so a caller can read host services (for example ToolTelemetry).
    private static async Task<CallToolResult> CallProbeThroughServerAsync(Action<IServiceProvider>? beforeDispose = null)
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, ShippedToolsets.Resolve(Modes("Workspace")));
        mcpBuilder.WithTools<RenderFactProbeTool>();

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        using var host = hostBuilder.Build();
        _ = host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);
        await using var client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);

        var result = await client.CallToolAsync(
            ProbeToolName,
            new Dictionary<string, object?>(),
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        beforeDispose?.Invoke(host.Services);
        await host.StopAsync();
        return result;
    }

    // Sets the mode switch for one test and restores the caller's value on dispose.
    private sealed class MarshallerModeScope : IDisposable
    {
        private readonly string? _saved;

        public MarshallerModeScope(string value)
        {
            _saved = Environment.GetEnvironmentVariable(ModeVariable);
            Environment.SetEnvironmentVariable(ModeVariable, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(ModeVariable, _saved);
    }
}

/// <summary>Test-only tool that throws a ToolException carrying a thread-safety fact (the thrown render point).</summary>
[McpServerToolType]
public class RenderFactProbeTool
{
    [McpServerTool(Name = "RenderFactProbe")]
    [System.ComponentModel.Description("Test-only probe that always throws a ToolInvalidArgumentException carrying a thread-safety fact.")]
    public static string RenderFactProbe() => throw new InvalidArgumentException("the method has no block body")
    {
        Facts = [new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "Order.cs", "Total")],
    };
}
