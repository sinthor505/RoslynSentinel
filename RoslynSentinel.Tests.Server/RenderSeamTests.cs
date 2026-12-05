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

using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Telemetry;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;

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

    private static readonly string ThreadSafetySentence = CallBuilder.Format(
        RenderedHint(new ThreadSafetyHintRenderer(), MethodFact, ProbeToolName));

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
    public async Task ThrownException_SentenceAppendedOnce()
    {
        var result = await CallProbeThroughServerAsync();

        Assert.That(result.IsError, Is.True);
        Assert.That(Occurrences(ErrorMessageOf(result), ThreadSafetySentence), Is.EqualTo(1));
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
        Assert.That(ErrorMessageOf(result), Does.Contain(ProbeMessage), "the error itself is still returned");
        Assert.That(Occurrences(ErrorMessageOf(result), ThreadSafetySentence), Is.EqualTo(0));
    }

    [Test]
    public void OffMode_NoSentence_CaughtPath()
    {
        using var _ = new MarshallerModeScope("off");
        using var host = BuildHost(Modes("Workspace"));

        var caught = new ToolInvalidArgumentException(ProbeMessage) { Facts = [MethodFact] };
        var error = ToolErrorMapper.ToResultError(caught, null!, ProbeToolName);

        Assert.That(error.Message, Does.Contain(ProbeMessage));
        Assert.That(Occurrences(error.Message, ThreadSafetySentence), Is.EqualTo(0));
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
            ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "bad id") { Facts = [new DocHint(DocHintKey.InvalidDocId)] },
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

    // The hint a renderer produces for one fact, with every tool callable.
    private static ResponseHint RenderedHint(IFactRenderer renderer, IEngineHint fact, string toolName) =>
        renderer.Render(fact, new RenderContext(toolName, _ => true)) ?? throw new InvalidOperationException("the renderer returned no hint");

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

    private static string ErrorMessageOf(CallToolResult result) =>
        JsonNode.Parse(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)))!["errorData"]!["message"]!.GetValue<string>();

    private static int Occurrences(string text, string value) => text.Split(value, StringSplitOptions.None).Length - 1;

    private static HashSet<string> Modes(params string[] modes) => new(modes, StringComparer.OrdinalIgnoreCase);

    // Builds the server registration in-process (never started), so the render points are wired as they are in the server.
    private static IHost BuildHost(HashSet<string> activeModes)
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddMcpServer().AddRoslynSentinelToolsBasic(services, activeModes);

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
        mcpBuilder.AddRoslynSentinelToolsBasic(services, Modes("Workspace"));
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
    public string RenderFactProbe() => throw new ToolInvalidArgumentException("the method has no block body")
    {
        Facts = [new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "Order.cs", "Total")],
    };
}
