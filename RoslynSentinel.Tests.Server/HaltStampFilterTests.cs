using System.IO.Pipelines;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for the halt-stamping call-tool filter (<c>CreateHaltStampFilter</c>): while any breaker is
/// tripped it stamps <c>isSessionHalted</c>, <c>sessionHaltKind</c>, <c>sessionHaltReason</c> and
/// <c>sessionHaltRecovery</c> onto the response - see
/// docs/current/plans/closed/plan_external_file_drift_tool_and_halt_stamping.md (Decision 3, step 7). Runs against
/// a real in-process <see cref="McpClient"/>/<see cref="McpServer"/> pair (same pattern as
/// <see cref="ToolCallEchoFilterTests"/>) so the stamp is exercised in position, with the real breaker
/// filters inside it.
/// </summary>
[TestFixture]
public class HaltStampFilterTests
{
    private IHost _host = null!;
    private McpClient _client = null!;
    // Per-test temp directory standing in for the solution directory; no MSBuild load, no sample copy.
    private string _solutionDirectory = null!;
    private IHost? _probeHost;
    private McpClient? _probeClient;

    // Workspace carries GetWorkspaceHealthTool/FindReferencesTool; Admin carries ExternalFileDriftTool.
    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace", "Admin" };

    [SetUp]
    public async Task SetUp()
    {
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "HaltStampFilterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_solutionDirectory);
        (_host, _client) = await StartHostAsync(registerResetMutationBreakerProbe: false);
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_probeClient is not null)
        {
            await _probeClient.DisposeAsync();
        }

        if (_probeHost is not null)
        {
            await _probeHost.StopAsync();
            _probeHost.Dispose();
        }

        await _client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
        try
        {
            Directory.Delete(_solutionDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup; a lingering handle must not fail the test.
        }
    }

    private async Task<(IHost Host, McpClient Client)> StartHostAsync(bool registerResetMutationBreakerProbe)
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(ActiveModes));
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        services.AddSingleton(new ToolCallEchoSettings(true));
        if (registerResetMutationBreakerProbe)
        {
            mcpBuilder.WithTools<ResetMutationBreakerProbeTool>();

            // Callability follows the declaring class, so the probe and the real tool's class are both made active.
            var none = new HashSet<string>();
            var classes = new HashSet<string> { nameof(ResetMutationBreakerProbeTool), "AsyncifyTools" };
            services.AddSingleton(new ActiveToolSurface("test", ActiveModes, none, none, classes));
        }

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        var host = hostBuilder.Build();
        SetInMemorySolution(host.Services.GetRequiredService<IWorkspaceManager>());
        _ = host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        var client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);

        return (host, client);
    }

    private static async Task<(CallToolResult Result, string Text)> CallAsync(McpClient client, string tool, Dictionary<string, object?> args)
    {
        var result = await client.CallToolAsync(
            tool,
            args!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);
        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        return (result, text);
    }

    private static Task<(CallToolResult Result, string Text)> CallHealthAsync(McpClient client) =>
        CallAsync(client, "GetWorkspaceHealth", new() { ["reason"] = "test message" });

    private static JsonObject ParseBody(string text) => JsonNode.Parse(text)!.AsObject();

    private static FakeWorkspaceManager ManagerOf(IHost host) => (FakeWorkspaceManager)host.Services.GetRequiredService<IWorkspaceManager>();

    // Installs an in-memory ContosoOrders.Core project (no MSBuild load) on the fake workspace manager and points SolutionPath at the temp directory.
    private void SetInMemorySolution(IWorkspaceManager workspace)
    {
        var projectDirectory = Path.Combine(_solutionDirectory, "ContosoOrders.Core");
        var docs = new[]
        {
            ("Probe.cs", "namespace ContosoOrders.Core;" + Environment.NewLine + "public class Probe { }" + Environment.NewLine, Path.Combine(projectDirectory, "Probe.cs")),
        };
        workspace.SolutionPath = Path.Combine(_solutionDirectory, "ContosoOrders.sln");
        workspace.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject(
            "ContosoOrders.Core", Path.Combine(projectDirectory, "ContosoOrders.Core.csproj"), docs));
    }

    private static void AssertStampedAs(JsonObject body, string expectedKind)
    {
        Assert.That(body["isSessionHalted"]?.GetValue<bool>(), Is.True, $"isSessionHalted missing in: {body.ToJsonString()}");
        Assert.That(body["sessionHaltKind"]?.GetValue<string>(), Is.EqualTo(expectedKind));
        Assert.That(body["sessionHaltReason"]?.GetValue<string>(), Is.Not.Null.And.Not.Empty);
        var expectedReasonFragment = expectedKind switch
        {
            "mutation" => "The batch-mutation breaker is tripped",
            "orientation" => "The orientation breaker is tripped",
            _ => null,
        };
        if (expectedReasonFragment is not null)
        {
            Assert.That(body["sessionHaltReason"]?.GetValue<string>(), Does.Contain(expectedReasonFragment));
        }
        Assert.That(body["sessionHaltRecovery"]?.GetValue<string>(), Is.Not.Null.And.Not.Empty);
    }

    private static void TripMutationBreaker(FakeWorkspaceManager manager)
    {
        for (var i = 0; i < 8; i++)
        {
            manager.Breakers.Manual.RecordBatchOutcome(0, 1, 0, 0);
        }

        Assert.That(manager.Breakers.Manual.IsTripped(), Is.True, "Eight zero-success batches should have tripped the mutation breaker.");
    }

    [Test]
    public async Task NothingTripped_ResponseCarriesNoHaltProperties()
    {
        var (health, healthText) = await CallHealthAsync(_client);
        Assert.That(health.IsError, Is.Not.True, $"Got: {healthText}");
        Assert.That(healthText, Does.Not.Contain("isSessionHalted"));
        Assert.That(healthText, Does.Not.Contain("sessionHaltKind"));

        var (_, driftText) = await CallAsync(_client, "ExternalFileDrift", new() { ["reason"] = "test message", ["operation"] = "Status" });
        Assert.That(driftText, Does.Not.Contain("isSessionHalted"));
    }

    [Test]
    public async Task UnrecoverableTripped_AllowedCall_IsStampedWithUnrecoverableKind()
    {
        var manager = ManagerOf(_host);
        // The first echo-stamped response in a process carries an extra key, so consume it here (plan decision D15).
        await CallHealthAsync(_client);
        manager.Breakers.Unrecoverable.Trip("T", "id", "diag");

        var (result, text) = await CallHealthAsync(_client);
        Assert.That(result.IsError, Is.Not.True, $"GetWorkspaceHealth is allowed during an unrecoverable halt. Got: {text}");

        var body = ParseBody(text);
        AssertStampedAs(body, "unrecoverable");
        Assert.That(
            body["sessionHaltReason"]!.GetValue<string>(),
            Is.EqualTo(manager.Breakers.Unrecoverable.StateMessage()));

        // The four properties sit directly after the echo's toolCall, ahead of the original body.
        Assert.That(
            body.Select(p => p.Key).Take(5),
            Is.EqualTo(new[] { "toolCall", "isSessionHalted", "sessionHaltKind", "sessionHaltReason", "sessionHaltRecovery" }));
    }

    [Test]
    public async Task UnrecoverableTripped_RefusedCall_IsStamped_WithOriginalRefusalAsErrorMessage()
    {
        var manager = ManagerOf(_host);
        manager.Breakers.Unrecoverable.Trip("T", "id", "diag");
        var refusal = manager.Breakers.Unrecoverable.StateMessage();

        // FindReferencesTool is not on the unrecoverable allow-list.
        var (result, text) = await CallAsync(_client, "FindReferences", new()
        {
            ["reason"] = "test message",
            ["symbolName"] = "EchoLone",
            ["kind"] = "callers",
        });
        Assert.That(result.IsError, Is.True, $"A non-allowed tool must be refused. Got: {text}");

        var body = ParseBody(text);
        AssertStampedAs(body, "unrecoverable");
        var errorData = body["errorData"]!.AsObject();
        Assert.That(errorData["errorCode"]?.GetValue<string>(), Is.EqualTo(FailureCode.SessionHalted));
        Assert.That(errorData["message"]?.GetValue<string>(), Is.EqualTo(refusal));
    }

    [Test]
    public async Task UnrecoverableTripped_ExternalFileDriftCall_IsStamped()
    {
        var manager = ManagerOf(_host);
        manager.Breakers.Unrecoverable.Trip("T", "id", "diag");

        var (result, text) = await CallAsync(_client, "ExternalFileDrift", new() { ["reason"] = "test message", ["operation"] = "Status" });
        Assert.That(result.IsError, Is.Not.True, $"ExternalFileDrift is allowed during an unrecoverable halt. Got: {text}");

        var body = ParseBody(text);
        AssertStampedAs(body, "unrecoverable");
        Assert.That(body["successData"]?["operation"]?.GetValue<string>(), Is.EqualTo("Status"));
    }

    [Test]
    public async Task MutationBreakerTripped_WithoutResetTool_RecoveryNamesNoResetCall()
    {
        var manager = ManagerOf(_host);
        TripMutationBreaker(manager);

        var (result, text) = await CallHealthAsync(_client);
        Assert.That(result.IsError, Is.Not.True, $"Got: {text}");

        var body = ParseBody(text);
        AssertStampedAs(body, "mutation");
        var recovery = body["sessionHaltRecovery"]!.GetValue<string>();
        Assert.That(recovery, Does.Not.Contain("ResetMutationBreaker"));
    }

    [Test]
    public async Task MutationBreakerTripped_WithResetToolCallable_RecoveryCarriesReasonAndResetCall()
    {
        (_probeHost, _probeClient) = await StartHostAsync(registerResetMutationBreakerProbe: true);
        var manager = ManagerOf(_probeHost);
        TripMutationBreaker(manager);

        var (result, text) = await CallHealthAsync(_probeClient);
        Assert.That(result.IsError, Is.Not.True, $"Got: {text}");

        var body = ParseBody(text);
        AssertStampedAs(body, "mutation");
        Assert.That(body["sessionHaltRecovery"]!.GetValue<string>(), Does.Contain("ResetMutationBreaker"));
    }

    [Test]
    public async Task Status_BreakerFacts_Render()
    {
        (_probeHost, _probeClient) = await StartHostAsync(registerResetMutationBreakerProbe: true);
        TripMutationBreaker(ManagerOf(_probeHost));

        var (result, text) = await CallAsync(_probeClient, "McpServerStatus", new() { ["reason"] = "test message" });
        Assert.That(result.IsError, Is.Not.True, $"Got: {text}");

        var body = ParseBody(text);
        var hintedTools = body["hints"]?.AsArray().Select(hint => hint!["tool"]?.GetValue<string>()).ToArray();
        Assert.That(hintedTools, Does.Contain("ResetMutationBreaker"), $"Got: {text}");
    }

    [Test]
    public async Task OrientationBreakerTripped_RefusedCall_RecoveryCarriesStateMessageAndListingCall()
    {
        var manager = ManagerOf(_host);
        var tripped = false;
        for (var i = 0; i < 50 && !tripped; i++)
        {
            tripped = manager.Breakers.Orientation.RecordSearchOutcome(0);
        }

        Assert.That(tripped, Is.True, "Zero-match searches should have tripped the orientation breaker.");
        var stateMessage = manager.Breakers.Orientation.StateMessage();
        Assert.That(stateMessage, Is.Not.Null.And.Not.Empty);

        // GetWorkspaceHealthTool is not on the orienting allow-list, so the orientation filter refuses it
        // (and, being a refusal, does not reset the breaker before the stamp reads its state).
        var (result, text) = await CallHealthAsync(_client);
        Assert.That(result.IsError, Is.True, $"Got: {text}");

        var body = ParseBody(text);
        AssertStampedAs(body, "orientation");
        var listingTool = body["hints"]!.AsArray()[0]!["tool"]!.GetValue<string>();
        Assert.That(body["sessionHaltRecovery"]!.GetValue<string>(), Does.StartWith(stateMessage!).And.Contain(listingTool));
        var errorData = body["errorData"]!.AsObject();
        Assert.That(errorData["errorCode"]?.GetValue<string>(), Is.EqualTo(FailureCode.OrientationRequired));
        Assert.That(errorData["message"]?.GetValue<string>(), Is.EqualTo(stateMessage));
    }
}

/// <summary>
/// Test-only stand-in for the Advanced <c>ResetAsyncifyMutationBreakerTool</c> tool, so a second host can prove the halt stamp
/// asks the live tool collection (not a static list) whether that recovery call exists.
/// </summary>
[McpServerToolType]
public class ResetMutationBreakerProbeTool
{
    [McpServerTool(Name = "ResetMutationBreaker")]
    [System.ComponentModel.Description("Test-only probe named like the real ResetMutationBreaker tool.")]
    public string ResetMutationBreaker() => "reset";
}
