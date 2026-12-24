// T7 of plan_sdk_free_below_tools.md: server composition installs the three tool-surface hooks.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Hints;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

// The hooks are process-wide statics, so this fixture must not run beside tests that read them.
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
        ActiveToolSurface.DeclaredToolSource = null;
        ToolCallHint.FallbackCatalogFactory = null;
        ToolResultMarshaller.SdkContentPredicate = null;

        using var host = BuildHost();

        Assert.That(ActiveToolSurface.DeclaredToolSource, Is.Not.Null);
        Assert.That(ActiveToolSurface.DeclaringClassByTool(), Is.Not.Empty);
        Assert.That(ToolCallHint.FallbackCatalogFactory, Is.Not.Null);
        Assert.That(ToolCallHint.FallbackCatalogFactory!().ToolNames, Is.Not.Empty);
        Assert.That(ToolResultMarshaller.SdkContentPredicate, Is.Not.Null);
        Assert.That(ToolResultMarshaller.SdkContentPredicate!(new CallToolResult()), Is.True);
        Assert.That(ToolResultMarshaller.SdkContentPredicate!(new object()), Is.False);
    }

    [Test]
    public void InstallIsIdempotent()
    {
        ToolSurfaceHooks.Install();
        var source = ActiveToolSurface.DeclaredToolSource;
        ToolSurfaceHooks.Install();

        Assert.That(ActiveToolSurface.DeclaredToolSource, Is.EqualTo(source));
    }
}
