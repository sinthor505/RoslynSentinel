using System.IO.Pipelines;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for the per-host <see cref="ToolCallEchoSettings"/> override read by the tool-call echo filter. The
/// static <see cref="ToolCallEchoOptions"/> stays off, so the echo must come from the host registration alone.
/// Host pattern follows <c>HaltStampFilterTests</c>; this fixture performs no process-wide writes.
/// </summary>
[TestFixture]
public class ToolCallEchoSettingsTests
{
    // Workspace carries GetWorkspaceHealthTool.
    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace", "Admin" };

    [Test]
    public async Task RegisteredOn_StampsEcho_WithStaticOff()
    {
        Assert.That(ToolCallEchoOptions.Enabled, Is.False, "Precondition: the static echo option must be off for this test.");

        var solutionDirectory = Path.Combine(Path.GetTempPath(), "ToolCallEchoSettingsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(solutionDirectory);
        IHost? host = null;
        McpClient? client = null;
        try
        {
            (host, client) = await StartHostAsync(solutionDirectory);

            var result = await client.CallToolAsync(
                "GetWorkspaceHealth",
                new Dictionary<string, object?> { ["reason"] = "test message" },
                cancellationToken: TestContext.CurrentContext.CancellationToken);
            var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));

            var body = JsonNode.Parse(text)!.AsObject();
            Assert.That(body.ContainsKey("toolCall"), Is.True, $"Expected a toolCall echo in: {text}");
        }
        finally
        {
            if (client is not null)
            {
                await client.DisposeAsync();
            }

            if (host is not null)
            {
                await host.StopAsync();
                host.Dispose();
            }

            try
            {
                Directory.Delete(solutionDirectory, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort temp cleanup; a lingering handle must not fail the test.
            }
        }
    }

    private static async Task<(IHost Host, McpClient Client)> StartHostAsync(string solutionDirectory)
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

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        var host = hostBuilder.Build();
        SetInMemorySolution(host.Services.GetRequiredService<IWorkspaceManager>(), solutionDirectory);
        _ = host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        var client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);

        return (host, client);
    }

    // Installs an in-memory ContosoOrders.Core project (no MSBuild load) on the fake workspace manager and points SolutionPath at the temp directory.
    private static void SetInMemorySolution(IWorkspaceManager workspace, string solutionDirectory)
    {
        var projectDirectory = Path.Combine(solutionDirectory, "ContosoOrders.Core");
        var docs = new[]
        {
            ("Probe.cs", "namespace ContosoOrders.Core;" + Environment.NewLine + "public class Probe { }" + Environment.NewLine, Path.Combine(projectDirectory, "Probe.cs")),
        };
        workspace.SolutionPath = Path.Combine(solutionDirectory, "ContosoOrders.sln");
        workspace.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject(
            "ContosoOrders.Core", Path.Combine(projectDirectory, "ContosoOrders.Core.csproj"), docs));
    }
}
