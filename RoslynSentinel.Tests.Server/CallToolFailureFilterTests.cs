using System.IO.Pipelines;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Server.Advanced;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Core.Hints;
using System.Text.Json;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for the central call-tool exception filter (<c>CreateWorkspaceNotLoadedFilter</c>): an exception
/// that escapes a tool becomes a structured failure body (<c>isError</c> + <c>errorData</c>) built by
/// <see cref="ToolErrorMapper"/> instead of plain text. The mapping lives in
/// <see cref="CallToolFailureHandler"/>, which the filter delegates to, so most cases drive that handler
/// directly (no host needed, and a cancelled request token is easy to supply); one case runs the real filter
/// pipeline in position through an in-process client/server pair.
/// </summary>
[TestFixture]
public class CallToolFailureFilterTests
{
    private static async Task<CallToolResult> RunAsync(Exception thrown, CancellationToken requestToken = default) =>
        await CallToolFailureHandler.InvokeAsync(
            () => ValueTask.FromException<CallToolResult>(thrown), "FailureProbe", requestToken);

    private static string TextOf(CallToolResult result) =>
        string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static JsonObject BodyOf(CallToolResult result) => JsonNode.Parse(TextOf(result))!.AsObject();

    private static JsonObject ErrorDataOf(CallToolResult result) => BodyOf(result)["errorData"]!.AsObject();

    private static SnippetFailureDetail SnippetDetail() => new(
        Outcome: "NoMatch",
        RequestedTolerance: "Exact",
        RequestedCaseMode: "Sensitive",
        TiersProbed: ["Exact"],
        ClosestWindows: [],
        ClosestWindowTotalCount: 0,
        NearMatchTotalCount: 0,
        FilterTrail: [],
        CandidatesBeforeSelectors: 0,
        CandidatesAfterSelectors: 0,
        InvalidParameterName: null,
        InvalidParameterValue: null);

    // Builds a claude-lean host (not started), the same way ActiveToolSurfaceLiveTests.BuildHost does.
    private static IHost BuildLeanHost()
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var activeModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "claude-lean" };
        var include = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(activeModes, include));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        return hostBuilder.Build();
    }

    // Builds a claude-lean host from an explicit surface (not started), so the enabled and locked sets are the test's own.
    // GitRemote is registered by claude-lean and left out of enabled, as in BuildLeanHost.
    private static IHost BuildSurfaceHost(IReadOnlySet<string> enabled, IReadOnlySet<string> locked)
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var surface = new ToolsetResolveResult("claude-lean", ToolSurfaceSource.Inline, enabled, locked);
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsBasic(services, surface);

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        return hostBuilder.Build();
    }

    private static async Task<CallToolResult> UnknownToolResultAsync(IHost host, string tool) =>
        await CallToolFailureHandler.InvokeAsync(
            () => ValueTask.FromException<CallToolResult>(
                new ModelContextProtocol.McpProtocolException($"Unknown tool: '{tool}'", ModelContextProtocol.McpErrorCode.InvalidParams)),
            tool, CancellationToken.None, host.Services);

    [Test]
    public async Task ToolNotFoundException_WithSnippet_KeepsNotFoundCodeAndStructuredDetail()
    {
        var thrown = new NotFoundException("snippet not found", "snippet", "Foo()", SnippetDetail());

        var result = await RunAsync(thrown);

        Assert.That(result.IsError, Is.True);
        var body = BodyOf(result);
        Assert.That(body["isError"]!.GetValue<bool>(), Is.True);
        var errorData = body["errorData"]!.AsObject();
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.NotFound));
        var structuredDetail = errorData["structuredDetail"]!.AsArray();
        Assert.That(structuredDetail, Has.Count.EqualTo(1));
        Assert.That(structuredDetail[0]!["outcome"]!.GetValue<string>(), Is.EqualTo("NoMatch"));
    }

    // Subject is the message prefix: a family error keeps its own message without the tool name in front of it (Step 5).
    [Test]
    [Category("MessageTextSubject")]
    public async Task ToolNotFoundException_WithSnippet_MessageIsNotPrefixedWithToolName()
    {
        var thrown = new NotFoundException("snippet not found", "snippet", "Foo()", SnippetDetail());

        var result = await RunAsync(thrown);

        var message = ErrorDataOf(result)["message"]!.GetValue<string>();
        Assert.That(message, Does.Contain("snippet not found"));
        Assert.That(message, Does.Not.Contain("FailureProbe failed"));
    }

    [Test]
    public async Task ToolAmbiguousMatchException_WithCandidates_CarriesThemInStructuredDetail()
    {
        var candidates = new[]
        {
            new AmbiguousCandidate("A.cs", 10, "method", "void Run()", "A", "void Run()", null, true),
            new AmbiguousCandidate("B.cs", 20, "method", "void Run()", "B", "void Run()", null, true),
        };

        var result = await RunAsync(new AmbiguousTargetException("two matches", candidates));

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.Ambiguous));
        var structuredDetail = errorData["structuredDetail"]!.AsArray();
        Assert.That(structuredDetail, Has.Count.EqualTo(2));
        Assert.That(structuredDetail[0]!["location"]!.GetValue<string>(), Is.EqualTo("A.cs:10"));
        Assert.That(structuredDetail[1]!["location"]!.GetValue<string>(), Is.EqualTo("B.cs:20"));
        Assert.That(structuredDetail[0]!.AsObject().ContainsKey("filePath"), Is.False);
        Assert.That(structuredDetail[0]!.AsObject().ContainsKey("line"), Is.False);
    }

    [Test]
    public async Task UnexpectedException_BecomesExceptionCode_AndMessageNamesTheType()
    {
        var result = await RunAsync(new InvalidOperationException("boom"));

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.Exception));
        Assert.That(errorData["message"]!.GetValue<string>(), Does.Contain("InvalidOperationException").And.Contain("boom"));
    }

    [Test]
    public async Task JsonException_BecomesInvalidArgumentCode_WithoutTheTypeName()
    {
        var result = await RunAsync(new System.Text.Json.JsonException("'reason' must be a descriptive string"));

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.InvalidArgument));
        var message = errorData["message"]!.GetValue<string>();
        Assert.That(message, Does.Contain("FailureProbe").And.Contain("invalid arguments")
            .And.Contain("'reason' must be a descriptive string").And.Contain("Fix the argument"));
        Assert.That(message, Does.Not.Contain("JsonException"));
        Assert.That(message, Does.Not.Contain("unexpectedly"));
    }

    [Test]
    public async Task SolutionNotLoadedException_KeepsCode_AndTheCallLoadSolutionSentence()
    {
        var result = await RunAsync(new SolutionNotLoadedException());

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.SolutionNotLoaded));
        Assert.That(errorData["message"]!.GetValue<string>(), Does.Contain(SolutionNotLoadedMessage.Plain));
    }

    [Test]
    public async Task OperationCanceled_WithCancelledRequestToken_IsRethrownUnchanged()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var thrown = new OperationCanceledException(cts.Token);

        var caught = await Assert.ThrowsAsync<OperationCanceledException>(async () => await RunAsync(thrown, cts.Token));

        Assert.That(caught, Is.SameAs(thrown));
    }

    [Test]
    public async Task OperationCanceled_WithLiveRequestToken_BecomesCancelledError()
    {
        var result = await RunAsync(new OperationCanceledException("internal cancel"), CancellationToken.None);

        Assert.That(result.IsError, Is.True);
        Assert.That(ErrorDataOf(result)["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.Cancelled));
    }

    [Test]
    public async Task TimeoutException_BecomesTimedOutError()
    {
        var result = await RunAsync(new TimeoutException("too slow"));

        Assert.That(result.IsError, Is.True);
        Assert.That(ErrorDataOf(result)["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.TimedOut));
    }

    [Test]
    public async Task UnknownTool_InOnDemandToolset_NamesMcpToolsetControl()
    {
        // The hint names McpToolsetControl only when the control tool is served, so the handler needs the live
        // registry and filter from a claude-lean host, where GitRemote is declared but not enabled at startup.
        using var host = BuildLeanHost();
        var thrown = new ModelContextProtocol.McpProtocolException("Unknown tool: 'GitRemote'", ModelContextProtocol.McpErrorCode.InvalidParams);

        var result = await CallToolFailureHandler.InvokeAsync(
            () => ValueTask.FromException<CallToolResult>(thrown), "GitRemote", CancellationToken.None, host.Services);

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.Not.EqualTo(FailureCode.Exception));
        var message = errorData["message"]!.GetValue<string>();
        Assert.That(message, Does.Contain("McpToolsetControl").And.Contain("GitRemote"));
        Assert.That(message, Does.Not.Contain("McpProtocolException"));
    }

    [Test]
    public async Task UnknownTool_DeclaredButInactive_PointsToMcpToolSearch()
    {
        var thrown = new ModelContextProtocol.McpProtocolException("Unknown tool: 'FailureProbe'", ModelContextProtocol.McpErrorCode.InvalidParams);

        var result = await CallToolFailureHandler.InvokeAsync(
            () => ValueTask.FromException<CallToolResult>(thrown), "FailureProbe", CancellationToken.None);

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(errorData["message"]!.GetValue<string>(), Does.Contain("exists but is not enabled").And.Contain(ToolCallHint.Call(ToolSurfaceNames.SearchTool, ("mode", "showList"), ("nameFilter", "FailureProbe"))));
    }

    [TestCase("toolListing", "inactive", "Git")]
    [TestCase("toolNameFilter", null, "Git")]
    [TestCase("toolListing", "all", null)]
    public void RemovedStatusListingParameter_HintsToolSearchCall(string unknown, string? listing, string? filter)
    {
        var arguments = new Dictionary<string, JsonElement>();
        if (listing is not null)
        {
            arguments["toolListing"] = JsonSerializer.SerializeToElement(listing);
        }

        if (filter is not null)
        {
            arguments["toolNameFilter"] = JsonSerializer.SerializeToElement(filter);
        }

        var hint = ToolArgumentValidator.GetUnknownParameterHint(ToolSurfaceNames.StatusTool, unknown, arguments, _ => true);

        var expected = filter is null
            ? ToolCallHint.Call(ToolSurfaceNames.SearchTool, ("mode", "showList"))
            : ToolCallHint.Call(ToolSurfaceNames.SearchTool, ("mode", "showList"), ("nameFilter", filter));
        Assert.That(hint, Is.EqualTo(expected));
    }

    [Test]
    public async Task UnknownTool_NotDeclared_SaysNoSuchTool()
    {
        var thrown = new ModelContextProtocol.McpProtocolException("Unknown tool: 'NoSuchToolXyz'", ModelContextProtocol.McpErrorCode.InvalidParams);

        var result = await CallToolFailureHandler.InvokeAsync(
            () => ValueTask.FromException<CallToolResult>(thrown), "NoSuchToolXyz", CancellationToken.None);

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.NotFound));
        Assert.That(errorData["message"]!.GetValue<string>(), Does.Contain("no tool named"));
    }

    [Test]
    [Category("MessageTextSubject")]
    public async Task OffSurface_NoStatusOrControl_ListsServedNames()
    {
        using var host = BuildSurfaceHost(
            new HashSet<string>(StringComparer.Ordinal) { "Search", "ReadFile", "GetFileOutline" },
            new HashSet<string>(StringComparer.Ordinal));

        var result = await UnknownToolResultAsync(host, "GitRemote");

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.TargetIneligible));
        var served = errorData["structuredDetail"]!.AsArray()[0]!["servedTools"]!.AsArray()
            .Select(n => n!.GetValue<string>()).ToList();
        Assert.That(served, Is.EqualTo(new[] { "GetFileOutline", "ReadFile", "Search" }));
        var message = errorData["message"]!.GetValue<string>();
        Assert.That(message, Does.Not.Contain(ToolSurfaceNames.ControlTool));
        Assert.That(message, Does.Not.Contain(ToolSurfaceNames.SearchTool));
    }

    [Test]
    [Category("MessageTextSubject")]
    public async Task OffSurface_SearchToolServed_HasNoList()
    {
        using var host = BuildSurfaceHost(
            new HashSet<string>(StringComparer.Ordinal) { ToolSurfaceNames.SearchTool, "ReadFile" },
            new HashSet<string>(StringComparer.Ordinal));

        var result = await UnknownToolResultAsync(host, "GitRemote");

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(errorData["structuredDetail"], Is.Null);
        Assert.That(errorData["message"]!.GetValue<string>(), Does.Contain(ToolSurfaceNames.SearchTool));
    }

    [Test]
    [Category("MessageTextSubject")]
    public async Task OffSurface_LockedName_OffersNoEnableCall()
    {
        using var host = BuildSurfaceHost(
            new HashSet<string>(StringComparer.Ordinal) { ToolSurfaceNames.ControlTool, ToolSurfaceNames.SearchTool },
            new HashSet<string>(StringComparer.Ordinal) { "GitRemote" });

        var result = await UnknownToolResultAsync(host, "GitRemote");

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.TargetIneligible));
        var message = errorData["message"]!.GetValue<string>();
        Assert.That(message, Does.Not.Contain(ToolSurfaceNames.ControlTool));
        Assert.That(message, Does.Contain(ToolSurfaceNames.SearchTool));
    }

    [Test]
    public async Task SuccessfulCall_IsReturnedUntouched()
    {
        var expected = new CallToolResult { Content = [new TextContentBlock { Text = "ok" }] };

        var result = await CallToolFailureHandler.InvokeAsync(() => ValueTask.FromResult(expected), "FailureProbe", CancellationToken.None);

        Assert.That(result, Is.SameAs(expected));
    }

    [Test]
    public async Task ThrowingTool_ThroughTheRealFilterPipeline_ReturnsStructuredFailure()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Workspace" }));
        mcpBuilder.WithTools<FailureProbeTool>();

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
            "FailureProbe",
            new Dictionary<string, object?>(),
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(result.IsError, Is.True);
        var errorData = ErrorDataOf(result);
        Assert.That(errorData["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.Exception));
        Assert.That(errorData["message"]!.GetValue<string>(), Does.Contain("InvalidOperationException").And.Contain("probe failure"));

        await host.StopAsync();
    }

    [Test]
    public async Task ExceptionWithResult_PutsResultAndErrorOnTheWire()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Workspace" }));
        // Built through the replica factory with Services set, as SentinelToolFactoryParityTests.BuildProbeTool does:
        // a WithTools<T>() tool has no innermost catch, and without Services that catch rethrows.
        services.AddSingleton<McpServerTool>(sp => SentinelToolFactory.Create(
            typeof(BuildFailureProbeTool).GetMethod(nameof(BuildFailureProbeTool.BuildFailureProbe))!,
            typeof(BuildFailureProbeTool),
            new McpServerToolCreateOptions { Services = sp, Name = "BuildFailureProbe" }));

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
            "BuildFailureProbe",
            new Dictionary<string, object?>(),
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(result.IsError, Is.True);
        var body = BodyOf(result);
        Assert.That(body.ContainsKey("errorCode"), Is.False, "the error code sits in errorData, not at the top level");
        Assert.That(ErrorDataOf(result)["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.BuildFailed));
        Assert.That(body["successData"]!["errors"]!.AsArray(), Has.Count.EqualTo(3));
        Assert.That(body["successData"]!["errorCount"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(body["hints"]!.AsArray(), Is.Not.Empty);

        await host.StopAsync();
    }

    [Test]
    public async Task ExceptionWithResult_ReachingTheLastFilter_KeepsTheResultOnTheWire()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Workspace" }));
        // WithTools<T>() has no innermost catch, so the exception reaches the last filter.
        mcpBuilder.WithTools<BuildFailureProbeTool>();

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
            nameof(BuildFailureProbeTool.BuildFailureProbe),
            new Dictionary<string, object?>(),
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        Assert.That(result.IsError, Is.True);
        var body = BodyOf(result);
        Assert.That(ErrorDataOf(result)["errorCode"]!.GetValue<string>(), Is.EqualTo(FailureCode.BuildFailed));
        Assert.That(body["successData"]!["errors"]!.AsArray(), Has.Count.EqualTo(3));
        Assert.That(body["hints"]!.AsArray(), Is.Not.Empty);

        await host.StopAsync();
    }
}
/// <summary>
/// Test-only tool that throws instead of returning a result, so the central exception filter is
/// exercised in position (every real tool catches its own exceptions).
/// </summary>
[McpServerToolType]
public class FailureProbeTool
{
    [McpServerTool(Name = "FailureProbe")]
    [System.ComponentModel.Description("Test-only probe that always throws an InvalidOperationException.")]
    public string FailureProbe() => throw new InvalidOperationException("probe failure");
}
/// <summary>
/// Test-only tool that throws a <see cref="BuildFailedException"/> carrying a red build with three errors and a
/// build hint, so the failure envelope's carried result is exercised in position.
/// </summary>
[McpServerToolType]
public class BuildFailureProbeTool
{
    [McpServerTool(Name = "BuildFailureProbe")]
    [System.ComponentModel.Description("Test-only probe that always throws a BuildFailedException.")]
    public string BuildFailureProbe()
    {
        var errors = Enumerable.Range(1, 3)
            .Select(i => new DiagnosticInfo(
                "CS0246", "Error", $"The type or namespace name 'Missing{i}' could not be found.",
                $"RoslynSentinel.Core/File{i}.cs", i, 1, i, 2, "Core"))
            .ToList();
        var facts = new List<RoslynSentinel.Common.EngineHints.IEngineHint> { new BuildHint(BuildHintKey.FixBuildErrors) };
        var build = new BuildResult(BuildOutcome.Failed, BuildVerifyLevel.fullBuild, ["Core"], true, errors.Count, 0, errors, [], [], [], null, null, TimeSpan.Zero) { Facts = facts };
        throw new BuildFailedException(build);
    }
}
