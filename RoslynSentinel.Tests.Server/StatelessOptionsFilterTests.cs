// Coverage for the stateless HTTP request shape: each request builds McpServerOptions through IOptionsFactory, so a
// toolset change made through ToolsetService must be visible to the next Create(Options.DefaultName). Models the
// per-request options build of the MCP SDK v2.4.0 StreamableHttpHandler (StreamableHttpHandler.cs:589) in-process.
// Same host shape as ClaudeLeanModeTests.ListToolNamesAsync; no network and no HTTP fixture. Nothing here mutates
// process-wide static state, so the fixture needs no [NonParallelizable].
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Server.Advanced;

using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("ToolSurfaceArgs")]
public class StatelessOptionsFilterTests
{
    [Test]
    public void FilterChange_VisibleInNextOptionsBuild()
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, LegacyModeToolset.ForModes(new HashSet<string>(["claude-lean"], StringComparer.OrdinalIgnoreCase)));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        using var host = hostBuilder.Build();
        var optionsFactory = host.Services.GetRequiredService<IOptionsFactory<McpServerOptions>>();

        var before = ToolNames(optionsFactory.Create(Options.DefaultName));
        Assert.That(before, Does.Not.Contain("GitRemote"));

        var toolsets = host.Services.GetRequiredService<ToolsetService>();
        var change = toolsets.SetEnabled(new[] { "GitRemote" }, true);
        Assert.That(change.Changed, Is.True);

        var after = ToolNames(optionsFactory.Create(Options.DefaultName));
        Assert.That(after, Does.Contain("GitRemote"));
    }

    private static string[] ToolNames(McpServerOptions options)
    {
        var names = options.ToolCollection?.Select(t => t.ProtocolTool.Name) ?? Enumerable.Empty<string>();
        return names.OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }
}
