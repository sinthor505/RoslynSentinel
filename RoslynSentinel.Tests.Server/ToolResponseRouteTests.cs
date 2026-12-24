using System.IO.Pipelines;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Plan tool_response_route Step 3: a thrown error and a returned result take one route, and a tool may return its plain
/// value. Each test runs an in-process server built like <c>WireGoldenRig</c>, with the probe tools of
/// <see cref="RouteProbeTools"/> registered through the replicated factory.
/// </summary>
[TestFixture]
[Category("SentinelToolFactory")]
[NonParallelizable] // writes ROSLYNSENTINEL_RESULT_MARSHALLER (ResultMarshallerOptions.Mode): MarshallerOff test body, SetUp and TearDown
public sealed class ToolResponseRouteTests
{
    private const string ProjectName = "Contoso.Core";

    private string? _previousMarshallerMode;

    [SetUp]
    public void SetUp()
    {
        _previousMarshallerMode = Environment.GetEnvironmentVariable(ResultMarshallerOptions.EnvVarName);
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, "on");
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, _previousMarshallerMode);
    }

    // ---- thrown errors take the same route as returned results ----

    // The message wording is the behaviour under test here: the path must be shortened and the message must name Foo.cs.
    [Category("MessageTextSubject")]
    [Test]
    public async Task Thrown_AbsolutePathInError_IsRelativized()
    {
        // A carried error keeps its message verbatim, so only the relativize stage can shorten the path (the mapper's own
        // sanitizer of unexpected exceptions would shorten it on either route).
        await using var rig = await RouteRig.StartAsync();

        CallToolResult thrown = await rig.CallAsync("RouteThrowPath");
        CallToolResult returned = await rig.CallAsync("RouteReturnPath");

        Assert.That(thrown.IsError, Is.True);
        Assert.That(ErrorCodeOf(thrown), Is.EqualTo(FailureCode.TargetIneligible));
        // Only the message is checked: the top-level solutionRoot stamp stays absolute by design.
        string message = MessageOf(thrown);
        Assert.That(message, Does.Not.Contain(rig.SolutionDir));
        Assert.That(message, Does.Contain("Foo.cs"));
        Assert.That(JsonNode.DeepEquals(EnvelopeOf(thrown), EnvelopeOf(returned)), Is.True);
    }

    [Test]
    public async Task Thrown_OversizedError_IsOffloaded()
    {
        await using var rig = await RouteRig.StartAsync();

        CallToolResult thrown = await rig.CallAsync("RouteThrowOversized");
        CallToolResult returned = await rig.CallAsync("RouteReturnOversized");

        Assert.That(ErrorCodeOf(thrown), Is.EqualTo(FailureCode.Exception));
        // An error-only body is offloaded by LargeResultOffloadFilter: the response is an OffloadPointerResult, not an envelope.
        Assert.That(EnvelopeOf(thrown)["offloaded"]!.GetValue<bool>(), Is.True);
        Assert.That(EnvelopeOf(thrown)["resultId"], Is.Not.Null);
        // An error-only result gets the Whole budget class.
        Assert.That(TextOf(thrown).Length, Is.LessThanOrEqualTo(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole)));
        Assert.That(JsonNode.DeepEquals(WithoutResultId(thrown), WithoutResultId(returned)), Is.True);
    }

    [Test]
    public async Task Thrown_LiveTokenCancel_ReturnsCancelled()
    {
        // The request token is live, so the cancellation is internal and becomes the structured Cancelled error.
        await using var rig = await RouteRig.StartAsync();

        CallToolResult result = await rig.CallAsync("RouteThrowCancelled");

        Assert.That(result.IsError, Is.True);
        Assert.That(ErrorCodeOf(result), Is.EqualTo(FailureCode.Cancelled));
    }

    [Test]
    public async Task Thrown_JsonException_ReturnsInvalidArgument()
    {
        await using var rig = await RouteRig.StartAsync();

        CallToolResult result = await rig.CallAsync("RouteThrowJson");

        Assert.That(result.IsError, Is.True);
        Assert.That(ErrorCodeOf(result), Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task Thrown_NotFound_CarriesSolutionRoot()
    {
        // Listed wire difference: a thrown NotFound gains the top-level solutionRoot a returned NotFound has. The stamp is
        // added when a path under the root is shortened, so the message names one.
        await using var rig = await RouteRig.StartAsync();

        CallToolResult thrown = await rig.CallAsync("RouteThrowNotFound");
        CallToolResult returned = await rig.CallAsync("RouteReturnNotFound");

        Assert.That(ErrorCodeOf(thrown), Is.EqualTo(FailureCode.NotFound));
        Assert.That(EnvelopeOf(thrown)["solutionRoot"]?.GetValue<string>(), Is.EqualTo(rig.SolutionDir));
        Assert.That(JsonNode.DeepEquals(EnvelopeOf(thrown), EnvelopeOf(returned)), Is.True);
    }

    [Test]
    public async Task Thrown_ResultErrorException_PassesCarriedErrorUnchanged()
    {
        // The carried error must reach the wire exactly as a tool that returns it does (keeps converted tools wire-neutral).
        await using var rig = await RouteRig.StartAsync();

        CallToolResult thrown = await rig.CallAsync("RouteThrowCarried");
        CallToolResult returned = await rig.CallAsync("RouteReturnCarried");

        JsonNode thrownError = EnvelopeOf(thrown)["errorData"]!;
        Assert.That(ErrorCodeOf(thrown), Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(thrownError["structuredDetail"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(JsonNode.DeepEquals(thrownError, EnvelopeOf(returned)["errorData"]), Is.True);
    }

    [Test]
    public async Task Thrown_MapperNotRegistered_Rethrows()
    {
        // Without IToolFailureMapper the wrapper steps aside, so the exception reaches CallToolFailureHandler. That route has no
        // path-relativize stage, so the absolute path of the message is still in the body: this is the evidence the wrapper did not act.
        await using var rig = await RouteRig.StartAsync(removeMapper: true);

        CallToolResult result = await rig.CallAsync("RouteThrowPath");

        Assert.That(result.IsError, Is.True);
        Assert.That(ErrorCodeOf(result), Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(MessageOf(result), Does.Contain(rig.SolutionDir));
    }

    // ---- plain return values ----

    [Test]
    public async Task PlainReturn_WireEqualsEnvelopeTwin()
    {
        await using var rig = await RouteRig.StartAsync();

        CallToolResult plain = await rig.CallAsync("RoutePlainDto");
        CallToolResult twin = await rig.CallAsync("RouteTwinDto");

        Assert.That(plain.IsError, Is.EqualTo(twin.IsError));
        Assert.That(EnvelopeOf(plain)["successData"]!["text"]!.GetValue<string>(), Is.EqualTo("route plain"));
        Assert.That(JsonNode.DeepEquals(EnvelopeOf(plain), EnvelopeOf(twin)), Is.True);
    }

    [Test]
    public async Task PlainReturn_HintsLifted()
    {
        await using var rig = await RouteRig.StartAsync();

        CallToolResult plain = await rig.CallAsync("RoutePlainHinted");
        CallToolResult twin = await rig.CallAsync("RouteTwinHinted");

        JsonNode? hints = EnvelopeOf(plain)["hints"];
        Assert.That(hints, Is.Not.Null);
        Assert.That(hints!.AsArray(), Has.Count.EqualTo(1));
        Assert.That(JsonNode.DeepEquals(hints, EnvelopeOf(twin)["hints"]), Is.True);
    }

    [Test]
    public async Task PlainReturn_Oversized_PagesLikeEnvelope()
    {
        await using var rig = await RouteRig.StartAsync();

        CallToolResult plain = await rig.CallAsync("RoutePlainOversize");
        CallToolResult twin = await rig.CallAsync("RouteTwinOversize");

        Assert.That(EnvelopeOf(plain)["largeResult"]?["resultId"], Is.Not.Null);
        // Each call stores its own file, so only the result id may differ.
        Assert.That(JsonNode.DeepEquals(WithoutResultId(plain), WithoutResultId(twin)), Is.True);
        // The budget and paging apply: the response is smaller than the uncut payload.
        Assert.That(TextOf(plain).Length, Is.LessThan(JsonSerializer.Serialize(RouteProbeTools.OversizeFiles()).Length));
    }

    [Test]
    public async Task ObjectDeclared_WrapsByValue()
    {
        await using var rig = await RouteRig.StartAsync();

        CallToolResult result = await rig.CallAsync("RouteObjectDeclared");

        Assert.That(EnvelopeOf(result)["successData"]!["text"]!.GetValue<string>(), Is.EqualTo("route object"));
    }

    [Test]
    public async Task EnvelopeAndCallToolResult_PassThrough()
    {
        await using var rig = await RouteRig.StartAsync();

        CallToolResult envelope = await rig.CallAsync("RouteObjectEnvelope");
        CallToolResult raw = await rig.CallAsync("RouteCallToolResult");

        // An envelope declared as object is not wrapped again: successData is the string itself, not a nested envelope.
        Assert.That(EnvelopeOf(envelope)["successData"]!.GetValue<string>(), Is.EqualTo("route envelope"));
        Assert.That(raw.IsError, Is.True);
        Assert.That(TextOf(raw), Is.EqualTo("route raw"));
    }

    [Test]
    public async Task PlainReturn_Null_PassesThrough()
    {
        await using var replica = await RouteRig.StartAsync(replicated: true);
        await using var sdk = await RouteRig.StartAsync(replicated: false);

        CallToolResult fromReplica = await replica.CallAsync("RouteNull");
        CallToolResult fromSdk = await sdk.CallAsync("RouteNull");

        Assert.That(
            JsonSerializer.Serialize(fromReplica, McpJsonUtilities.DefaultOptions),
            Is.EqualTo(JsonSerializer.Serialize(fromSdk, McpJsonUtilities.DefaultOptions)));
    }

    // ---- mode switch and tool surface ----

    [Test]
    public async Task MarshallerOff_PlainWrapped_ErrorEscapes()
    {
        // The marshaller is not registered with the mode off. Plain values are still wrapped; the exception escapes to
        // CallToolFailureHandler (the wrapper rethrows because it cannot resolve IToolResultMarshaller).
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, "off");
        await using var rig = await RouteRig.StartAsync();

        CallToolResult success = await rig.CallAsync("RoutePlainDto");
        CallToolResult error = await rig.CallAsync("RouteThrowPath");

        Assert.That(EnvelopeOf(success)["successData"]!["text"]!.GetValue<string>(), Is.EqualTo("route plain"));
        Assert.That(error.IsError, Is.True);
        Assert.That(ErrorCodeOf(error), Is.EqualTo(FailureCode.TargetIneligible));
        // The escaped route has no relativize stage: the absolute path shows the wrapper did not act.
        Assert.That(MessageOf(error), Does.Contain(rig.SolutionDir));
    }

    [Test]
    public async Task ToolsList_PlainReturnTool_SameSchemaNoOutputSchema()
    {
        await using var rig = await RouteRig.StartAsync();

        IList<McpClientTool> tools = await rig.ListToolsAsync();

        Tool plain = tools.Single(t => t.Name == "RoutePlainDto").ProtocolTool;
        Tool twin = tools.Single(t => t.Name == "RouteTwinDto").ProtocolTool;
        Assert.That(plain.OutputSchema, Is.Null);
        Assert.That(twin.OutputSchema, Is.Null);
        Assert.That(
            JsonNode.DeepEquals(JsonNode.Parse(plain.InputSchema.GetRawText()), JsonNode.Parse(twin.InputSchema.GetRawText())),
            Is.True);
    }

    // ---- helpers ----

    private static string TextOf(CallToolResult result) => result.Content.OfType<TextContentBlock>().Single().Text;

    private static JsonNode EnvelopeOf(CallToolResult result) => JsonNode.Parse(TextOf(result))!;

    private static string ErrorCodeOf(CallToolResult result) => EnvelopeOf(result)["errorData"]!["errorCode"]!.GetValue<string>();

    private static string MessageOf(CallToolResult result) => EnvelopeOf(result)["errorData"]!["message"]!.GetValue<string>();

    private static JsonNode WithoutResultId(CallToolResult result)
    {
        // A marshaller envelope keeps the id under largeResult; an offload pointer keeps it at the top level. The text
        // replace also neutralizes the id quoted in the pointer's message.
        JsonNode envelope = EnvelopeOf(result);
        string resultId = (envelope["largeResult"]?["resultId"] ?? envelope["resultId"])!.GetValue<string>();
        return JsonNode.Parse(TextOf(result).Replace(resultId, "result-id"))!;
    }

    /// <summary>
    /// In-process server on paired pipes over a fake workspace whose solution lives in a fresh temp directory, built the way
    /// <c>WireGoldenRig.StartAsync</c> builds it, with the probe tools of <see cref="RouteProbeTools"/> added.
    /// </summary>
    private sealed class RouteRig : IAsyncDisposable
    {
        private readonly IHost _host;
        private readonly McpClient _client;

        private RouteRig(string solutionDir, IHost host, McpClient client)
        {
            SolutionDir = solutionDir;
            _host = host;
            _client = client;
        }

        public string SolutionDir { get; }

        public static async Task<RouteRig> StartAsync(bool replicated = true, bool removeMapper = false)
        {
            string solutionDir = Path.Combine(Path.GetTempPath(), "roslynsentinel-route-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(solutionDir, ProjectName));
            RouteProbeTools.SolutionDir = solutionDir;

            var fake = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite, null);
            fake.SolutionPath = Path.Combine(solutionDir, "Route.sln");
            var documents = new[]
            {
                ("Foo.cs", "namespace Contoso.Core; public class Foo { }", Path.Combine(solutionDir, ProjectName, "Foo.cs")),
            };
            fake.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
                ProjectName, Path.Combine(solutionDir, ProjectName, ProjectName + ".csproj"), documents));

            var clientToServer = new Pipe();
            var serverToClient = new Pipe();
            var services = new ServiceCollection();
            services.AddRoslynSentinelEnginesBasic();
            var mcp = services.AddMcpServer();
            mcp.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
            // The obsolete mode overload, as WireGoldenRig calls it (CS0618 is expected).
            mcp.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Workspace" }));
            services.AddWorkspaceRoles(fake);
            if (removeMapper)
            {
                services.RemoveAll<IToolFailureMapper>();
            }

            // The probes carry ProbeToolAttribute, not McpServerToolAttribute: McpServerStatus lists every [McpServerTool] method of the
            // loaded RoslynSentinel assemblies, and these probes would push ListingAndSettingsFitWholeThreshold over its size limit.
            // The tool is created under its derived name and renamed to the attribute's name before the server lists it.
            foreach (MethodInfo method in typeof(RouteProbeTools).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (method.GetCustomAttribute<ProbeToolAttribute>() is not { } probe)
                {
                    continue;
                }

                MethodInfo captured = method;
                services.AddSingleton<McpServerTool>(sp =>
                {
                    // replicated: the real 4-arg patcher path (pins that mode off still uses the replicated factory); else the SDK baseline.
                    McpServerTool tool = replicated
                        ? McpToolSchemaPatcher.CreateSentinelTool(captured, typeof(RouteProbeTools), sp)
                        : McpToolSchemaPatcher.CreateSentinelTool(captured, typeof(RouteProbeTools), sp, null, useReplicatedFactory: false);
                    tool.ProtocolTool.Name = probe.Name;
                    return tool;
                });
            }

            var hostBuilder = Host.CreateApplicationBuilder();
            foreach (var descriptor in services)
            {
                hostBuilder.Services.Add(descriptor);
            }

            var host = hostBuilder.Build();
            _ = host.RunAsync();

            var transport = new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream(), loggerFactory: NullLoggerFactory.Instance);
            var client = await McpClient.CreateAsync(transport, cancellationToken: TestContext.CurrentContext.CancellationToken);
            return new RouteRig(solutionDir, host, client);
        }

        public async Task<CallToolResult> CallAsync(string tool) =>
            await _client.CallToolAsync(
                tool,
                new Dictionary<string, object?> { ["reason"] = "route test call" },
                cancellationToken: TestContext.CurrentContext.CancellationToken);

        public async Task<IList<McpClientTool>> ListToolsAsync() =>
            await _client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);

        public async ValueTask DisposeAsync()
        {
            await _client.DisposeAsync();
            await _host.StopAsync();
            _host.Dispose();
            RouteProbeTools.SolutionDir = null;
            Directory.Delete(SolutionDir, recursive: true);
        }
    }

    /// <summary>
    /// Marks a probe tool method and gives its tool name. Deliberately not <see cref="McpServerToolAttribute"/>: McpServerStatus lists every
    /// <c>[McpServerTool]</c> method of the loaded RoslynSentinel assemblies, and these probes would count toward its listing size.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class ProbeToolAttribute(string name) : Attribute
    {
        public string Name { get; } = name;
    }

    /// <summary>Probe tools for the route tests. Every tool takes <c>reason</c> as its only parameter.</summary>
    public static class RouteProbeTools
    {
        /// <summary>The solution directory of the rig that is running; set by <c>RouteRig.StartAsync</c>.</summary>
        public static string? SolutionDir { get; set; }

        [ProbeTool("RouteThrowPath")]
        public static Task<SentinelCallToolResult<object>> ThrowPath(string reason) =>
            throw new ResultErrorException(PathError(FailureCode.TargetIneligible));

        [ProbeTool("RouteReturnPath")]
        public static Task<SentinelCallToolResult<object>> ReturnPath(string reason) =>
            Returned(PathError(FailureCode.TargetIneligible));

        [ProbeTool("RouteThrowOversized")]
        public static Task<SentinelCallToolResult<object>> ThrowOversized(string reason) =>
            throw new ResultErrorException(OversizedError());

        [ProbeTool("RouteReturnOversized")]
        public static Task<SentinelCallToolResult<object>> ReturnOversized(string reason) =>
            Returned(OversizedError());

        [ProbeTool("RouteThrowCancelled")]
        public static Task<SentinelCallToolResult<object>> ThrowCancelled(string reason) =>
            throw new OperationCanceledException();

        [ProbeTool("RouteThrowJson")]
        public static Task<SentinelCallToolResult<object>> ThrowJson(string reason) =>
            throw new JsonException("route probe bad json");

        [ProbeTool("RouteThrowNotFound")]
        public static Task<SentinelCallToolResult<object>> ThrowNotFound(string reason) =>
            throw new ResultErrorException(PathError(FailureCode.NotFound));

        [ProbeTool("RouteReturnNotFound")]
        public static Task<SentinelCallToolResult<object>> ReturnNotFound(string reason) =>
            Returned(PathError(FailureCode.NotFound));

        [ProbeTool("RouteThrowCarried")]
        public static Task<SentinelCallToolResult<object>> ThrowCarried(string reason) =>
            throw new ResultErrorException(CarriedError());

        [ProbeTool("RouteReturnCarried")]
        public static Task<SentinelCallToolResult<object>> ReturnCarried(string reason) =>
            Returned(CarriedError());

        [ProbeTool("RouteThrowGeneric")]
        public static Task<SentinelCallToolResult<object>> ThrowGeneric(string reason) =>
            throw new InvalidOperationException("route probe generic failure");

        [ProbeTool("RoutePlainDto")]
        public static RouteDto PlainDto(string reason) => new() { Text = "route plain" };

        [ProbeTool("RouteTwinDto")]
        public static Task<SentinelCallToolResult<object>> TwinDto(string reason) =>
            Task.FromResult(SentinelCallToolResult<object>.Ok(new RouteDto { Text = "route plain" }));

        [ProbeTool("RoutePlainHinted")]
        public static RouteHintedDto PlainHinted(string reason) => new() { Text = "route hinted" };

        [ProbeTool("RouteTwinHinted")]
        public static Task<SentinelCallToolResult<object>> TwinHinted(string reason) =>
            Task.FromResult(new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = new RouteDto { Text = "route hinted" },
                Hints = RouteHints(),
            });

        [ProbeTool("RoutePlainOversize")]
        public static Dictionary<string, string> PlainOversize(string reason) => OversizeFiles();

        [ProbeTool("RouteTwinOversize")]
        public static Task<SentinelCallToolResult<object>> TwinOversize(string reason) =>
            Task.FromResult(SentinelCallToolResult<object>.Ok(OversizeFiles()));

        [ProbeTool("RouteObjectDeclared")]
        public static object ObjectDeclared(string reason) => new RouteDto { Text = "route object" };

        [ProbeTool("RouteObjectEnvelope")]
        public static object ObjectEnvelope(string reason) =>
            new SentinelCallToolResult<object> { IsError = false, SuccessData = "route envelope" };

        [ProbeTool("RouteCallToolResult")]
        public static CallToolResult RawCallToolResult(string reason) =>
            new() { Content = [new TextContentBlock { Text = "route raw" }], IsError = true };

        [ProbeTool("RouteNull")]
        public static object? NullReturn(string reason) => null;

        private static Task<SentinelCallToolResult<object>> Returned(ResultError error) =>
            Task.FromResult(new SentinelCallToolResult<object> { IsError = true, ErrorData = error });

        private static ResultError PathError(string code) =>
            new(code, "route probe failed reading " + Path.Combine(SolutionDir!, ProjectName, "Foo.cs"));

        private static ResultError OversizedError() => new(FailureCode.Exception, new string('x', 200_000));

        public static ResultError CarriedError() =>
            new(FailureCode.Ambiguous, "route probe two windows match", "pick one", ["window one", "window two"]);

        public static IReadOnlyList<ResponseHint> RouteHints() =>
            [new ResponseHint(ResponseHintKind.Caveat, "route hint")];

        public static Dictionary<string, string> OversizeFiles() =>
            Enumerable.Range(1, 30).ToDictionary(i => $"File{i}", i => new string((char)('g' + (i % 20)), 1_000));

        public sealed class RouteDto
        {
            public string Text { get; init; } = string.Empty;
        }

        public sealed class RouteHintedDto : IHasResponseHints
        {
            public string Text { get; init; } = string.Empty;

            public IReadOnlyList<ResponseHint>? ResponseHints => RouteHints();
        }
    }
}
