// T7 of plan_sdk_free_below_tools.md: server composition installs the tool-surface hook.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Hints;

using RoslynSentinel.Tests.Fakes;

using System.Text.Json;

namespace RoslynSentinel.Tests.Server;

// The hook is a process-wide static, so this fixture must not run beside tests that read it.
[TestFixture]
[NonParallelizable]
public class ServerStartupHooksTests
{
    private static IHost BuildHost()
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var activeModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "claude-lean" };
        var include = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mcpBuilder = services.AddMcpServer();
        services.AddSingleton(new ParameterSurface(ToolParameterSurfaceOptions.From(SchemaProfile.Full, [])));
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(activeModes, include));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        return hostBuilder.Build();
    }

    [Test]
    public void InstallsToolSurfaceHooks()
    {
        ToolCallHint.FallbackCatalogFactory = null;

        using var host = BuildHost();

        Assert.That(ActiveToolSurface.DeclaringClassByTool(), Is.Not.Empty);
        Assert.That(ToolCallHint.FallbackCatalogFactory, Is.Not.Null);
        Assert.That(ToolCallHint.FallbackCatalogFactory!().ToolNames, Is.Not.Empty);
    }

    [Test]
    public void PassthroughReturnsSdkContentAsSameInstance()
    {
        var content = new CallToolResult();

        Assert.That(ToolResultMarshaller.Passthrough(content, new JsonSerializerOptions()), Is.SameAs(content));
    }

    [Test]
    public void InstallIsIdempotent()
    {
        ToolSurfaceHooks.Install();
        var factory = ToolCallHint.FallbackCatalogFactory;
        ToolSurfaceHooks.Install();

        // Cast: NUnit would otherwise invoke the parameterless delegate and compare its result.
        Assert.That((object?)ToolCallHint.FallbackCatalogFactory, Is.Not.Null);
        Assert.That((object?)ToolCallHint.FallbackCatalogFactory, Is.EqualTo(factory));
    }
}
