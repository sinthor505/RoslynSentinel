// DTO-EXEMPT: test fixture class, not a DTO.
using System.IO.Pipelines;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for the stale-workspace call-tool filter (<c>CreateWorkspaceStaleStampFilter</c>): while a workspace reload
/// failure is latched it stamps <c>workspaceStale</c>, <c>workspaceStaleReason</c> and <c>workspaceStaleRecovery</c> onto
/// the response, and stamps nothing otherwise. Modelled on <see cref="HaltStampFilterTests"/> (real in-process
/// <see cref="McpClient"/>/<see cref="McpServer"/> pair); the failure is latched by setting
/// <see cref="FakeWorkspaceManager.ReloadFailure"/> (the manager's own recording is covered elsewhere). See
/// docs/current/proposals/closed/proposal_workspace_reload_failure_visibility.md (slice 3).
/// </summary>
[TestFixture]
public class WorkspaceStaleStampFilterTests
{
    private IHost _host = null!;
    private McpClient _client = null!;
    // Per-test temp directory standing in for the solution directory; no MSBuild load, no sample copy.
    private string _solutionDirectory = null!;

    // Workspace carries GetWorkspaceHealthTool.
    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace" };

    [SetUp]
    public Task SetUp() => StartAsync(surface: null);

    // A non-null surface replaces the registered ActiveToolSurface, which decides what hint text may name.
    private async Task StartAsync(ActiveToolSurface? surface)
    {
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "WorkspaceStaleStampFilterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_solutionDirectory);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(ActiveModes));
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        if (surface is not null)
        {
            services.AddSingleton(surface);
        }

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        _host = hostBuilder.Build();
        SetInMemorySolution(_host.Services.GetRequiredService<IWorkspaceManager>());
        _ = _host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        _client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
    }

    [TearDown]
    public async Task TearDown()
    {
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

    private FakeWorkspaceManager ManagerOfHost() => (FakeWorkspaceManager)_host.Services.GetRequiredService<IWorkspaceManager>();

    private async Task<(CallToolResult Result, string Text)> CallHealthAsync()
    {
        var result = await _client.CallToolAsync(
            "GetWorkspaceHealth",
            new Dictionary<string, object?> { ["reason"] = "test message" }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);
        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        return (result, text);
    }

    [Test]
    public async Task NoLatchedFailure_ResponseCarriesNoStaleProperties()
    {
        var (result, text) = await CallHealthAsync();

        Assert.That(result.IsError, Is.Not.True, $"Got: {text}");
        Assert.That(text, Does.Not.Contain("workspaceStale"));
    }

    [Test]
    public async Task LatchedReloadFailure_Response_IsStampedWithReasonAndRecovery()
    {
        var latched = new WorkspaceReloadFailure(
            WorkspaceReloadTriggerKind.ProjectFileChange, "Broken.csproj", DateTime.UtcNow, 1, true, "InvalidOperationException: project file is not well-formed");
        ManagerOfHost().ReloadFailure = latched;

        var (result, text) = await CallHealthAsync();

        Assert.That(result.IsError, Is.Not.True, $"Got: {text}");
        var body = JsonNode.Parse(text)!.AsObject();
        Assert.That(body["workspaceStale"]?.GetValue<bool>(), Is.True, $"workspaceStale missing in: {text}");
        Assert.That(body["workspaceStaleReason"]?.GetValue<string>(), Is.EqualTo(WorkspaceStaleText.Reason(latched)));
        var recovery = body["workspaceStaleRecovery"]!.GetValue<string>();
        Assert.That(recovery, Does.StartWith(WorkspaceStaleText.Recovery));
        // The rendered call: its tool and arguments.
        Assert.That(recovery, Does.Contain("LoadSolution(").And.Contain("ContosoOrders.sln").And.Contain("forceReload: true"));
    }

    [Test]
    public async Task LatchedReloadFailure_UnknownSolutionPath_IsStampedWithTheBlockSentenceOnly()
    {
        var manager = ManagerOfHost();
        manager.ReloadFailure = SampleFailure();
        manager.SolutionPath = null;

        var (_, text) = await CallHealthAsync();

        var body = JsonNode.Parse(text)!.AsObject();
        Assert.That(body["workspaceStale"]?.GetValue<bool>(), Is.True, $"workspaceStale missing in: {text}");
        Assert.That(body["workspaceStaleRecovery"]?.GetValue<string>(), Is.EqualTo(WorkspaceStaleText.Recovery));
    }

    [Test]
    public async Task LatchedReloadFailure_ReloadToolNotCallable_IsStampedWithTheBlockSentenceOnly()
    {
        await TearDown();
        var none = new HashSet<string>(StringComparer.Ordinal);
        await StartAsync(new ActiveToolSurface("none", none, none, none, none, allowedToolNames: none));
        ManagerOfHost().ReloadFailure = SampleFailure();

        var (_, text) = await CallHealthAsync();

        var body = JsonNode.Parse(text)!.AsObject();
        Assert.That(body["workspaceStale"]?.GetValue<bool>(), Is.True, $"workspaceStale missing in: {text}");
        Assert.That(body["workspaceStaleRecovery"]?.GetValue<string>(), Is.EqualTo(WorkspaceStaleText.Recovery));
    }

    private static WorkspaceReloadFailure SampleFailure() => new(
        WorkspaceReloadTriggerKind.ProjectFileChange, "Broken.csproj", DateTime.UtcNow, 1, true, "InvalidOperationException: boom");

    [Test]
    public async Task FailureClearedBeforeTheCall_Response_IsNotStamped()
    {
        var manager = ManagerOfHost();
        manager.ReloadFailure = new WorkspaceReloadFailure(
            WorkspaceReloadTriggerKind.ProjectFileChange, "Broken.csproj", DateTime.UtcNow, 1, true, "InvalidOperationException: boom");

        // Precondition: while latched the response is stamped, so the absence asserted below is caused by the clear.
        var (_, latchedText) = await CallHealthAsync();
        Assert.That(latchedText, Does.Contain("workspaceStale"));
        manager.ReloadFailure = null;

        var (result, text) = await CallHealthAsync();

        Assert.That(result.IsError, Is.Not.True, $"Got: {text}");
        Assert.That(text, Does.Not.Contain("workspaceStale"));
    }
}
