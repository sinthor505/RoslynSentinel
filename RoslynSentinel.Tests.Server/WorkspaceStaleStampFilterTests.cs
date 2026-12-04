// DTO-EXEMPT: test fixture class, not a DTO.
using System.IO.Pipelines;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for the stale-workspace call-tool filter (<c>AddWorkspaceStaleStampFilter</c>): while a workspace reload
/// failure is latched it stamps <c>workspaceStale</c>, <c>workspaceStaleReason</c> and <c>workspaceStaleRecovery</c> onto
/// the response, and stamps nothing otherwise. Modelled on <see cref="HaltStampFilterTests"/> (real in-process
/// <see cref="McpClient"/>/<see cref="McpServer"/> pair); the failure is latched through the internal
/// <c>RecordReloadFailure</c> seam (InternalsVisibleTo from Common). See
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
    public async Task SetUp()
    {
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "WorkspaceStaleStampFilterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_solutionDirectory);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, ActiveModes);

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

    // Installs an in-memory ContosoOrders.Core project (no MSBuild load) on the real workspace manager and points SolutionPath at the temp directory.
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
        var manager = _host.Services.GetRequiredService<PersistentWorkspaceManager>();
        var failure = new InvalidOperationException("project file is not well-formed");
        manager.RecordReloadFailure(WorkspaceReloadTriggerKind.ProjectFileChange, "Broken.csproj", failure, oldWorkspaceKept: true);
        var latched = manager.ReloadFailure;
        Assert.That(latched, Is.Not.Null, "precondition: the failure must be latched");

        var (result, text) = await CallHealthAsync();

        Assert.That(result.IsError, Is.Not.True, $"Got: {text}");
        var body = JsonNode.Parse(text)!.AsObject();
        Assert.That(body["workspaceStale"]?.GetValue<bool>(), Is.True, $"workspaceStale missing in: {text}");
        Assert.That(body["workspaceStaleReason"]?.GetValue<string>(), Is.EqualTo(WorkspaceStaleText.Reason(latched!)));
        Assert.That(body["workspaceStaleRecovery"]?.GetValue<string>(), Is.EqualTo(WorkspaceStaleText.Recovery));
    }

    [Test]
    public async Task FailureClearedBeforeTheCall_Response_IsNotStamped()
    {
        var manager = _host.Services.GetRequiredService<PersistentWorkspaceManager>();
        manager.RecordReloadFailure(WorkspaceReloadTriggerKind.ProjectFileChange, "Broken.csproj", new InvalidOperationException("boom"), oldWorkspaceKept: true);
        manager.ClearReloadFailure();

        var (result, text) = await CallHealthAsync();

        Assert.That(result.IsError, Is.Not.True, $"Got: {text}");
        Assert.That(text, Does.Not.Contain("workspaceStale"));
    }
}
