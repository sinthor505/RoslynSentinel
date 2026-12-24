using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

// Coverage for plan_toolset_legacy_flag_removal.md Step 1: the tab store is registered from the resolved surface
// (it serves McpToolsetControl) and a tab state dir, not from the toolset name or the mode table. Tests call
// AddTabToolsetState directly and assert on the service descriptors; no host is built.
[TestFixture]
public class TabToolsetRegistrationTests
{
    [Test]
    public void InlineSurfaceServingToolsetControl_RegistersTabStore()
    {
        var services = new ServiceCollection();
        var surface = ResolveInline("McpToolsetControl,Search");

        RoslynSentinelServiceExtensionsBasic.AddTabToolsetState(services, surface, Path.GetTempPath());

        Assert.That(TabStoreRegistrationCount(services), Is.EqualTo(1));
    }

    [Test]
    public void FileSurfaceExtendingClaudeLean_RegistersTabStore()
    {
        var services = new ServiceCollection();
        var definition = new ToolsetDefinition("lean-nowrite", null, new[] { "claude-lean", "subagenteval" },
            Array.Empty<string>(), new[] { "WriteFile" });
        var surface = ToolsetResolver.Resolve(definition, ToolSurfaceSource.File,
            ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance);

        RoslynSentinelServiceExtensionsBasic.AddTabToolsetState(services, surface, Path.GetTempPath());

        Assert.That(TabStoreRegistrationCount(services), Is.EqualTo(1));
        Assert.That(surface.EnabledToolNames, Does.Not.Contain("WriteFile"));
    }

    [Test]
    public void SurfaceWithoutToolsetControl_RegistersNoStore()
    {
        var services = new ServiceCollection();
        var surface = ResolveInline("Search");

        RoslynSentinelServiceExtensionsBasic.AddTabToolsetState(services, surface, Path.GetTempPath());

        Assert.That(TabStoreRegistrationCount(services), Is.EqualTo(0));
    }

    [Test]
    public void NoTabStateDir_RegistersNoStore()
    {
        var services = new ServiceCollection();
        var surface = ResolveInline("McpToolsetControl");

        RoslynSentinelServiceExtensionsBasic.AddTabToolsetState(services, surface, null);

        Assert.That(TabStoreRegistrationCount(services), Is.EqualTo(0));
    }

    private static ToolsetResolveResult ResolveInline(string commaSeparatedNames) =>
        ToolsetResolver.Resolve(ToolsetFileLoader.FromInlineList(commaSeparatedNames), ToolSurfaceSource.Inline,
            ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance);

    private static int TabStoreRegistrationCount(IServiceCollection services) =>
        services.Count(descriptor => descriptor.ServiceType == typeof(TabToolsetStateStore));
}
