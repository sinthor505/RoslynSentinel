// Coverage for plan_tool_surface_controller.md Step A3: ToolSurfaceController builds snapshots from the live tool
// collection. Covers the exact tool list, the declaring class per tool, version movement on toolset enable/disable
// (through the Changed subscription, with no explicit Refresh), the no-change refresh, the first-read build and the
// hidden-parameter report. Same in-process host shape as ClaudeLeanSchemaBudgetTests; the host is never started.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;

using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("ToolClassRegistry")]
public class ToolSurfaceControllerTests
{
    private const string ClaudeLeanMode = "claude-lean";
    private const string TestCategoriesSet = "testCategories";
    private const string TagTool = "TagTestCategories";

    private sealed class Harness : IDisposable
    {
        public Harness(IHost host, ToolSurfaceController controller, ToolsetService toolsets)
        {
            Host = host;
            Controller = controller;
            Toolsets = toolsets;
        }

        public IHost Host { get; }

        public ToolSurfaceController Controller { get; }

        public ToolsetService Toolsets { get; }

        public void Dispose() => Host.Dispose();
    }

    // Builds a claude-lean host (not started) and a controller over it. Tools are patched at creation, so the
    // host's parameter surface is registered before the tools.
    private static Harness BuildHarness(IReadOnlyCollection<string>? hiddenParameters = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new ParameterSurface(ToolParameterSurfaceOptions.From(SchemaProfile.Full, hiddenParameters ?? [])));
        services.AddRoslynSentinelEnginesBasic();

        var activeModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ClaudeLeanMode };
        var include = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(activeModes, include));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        var host = hostBuilder.Build();
        // The registered controller, not a second instance, so the test sees the live toolset state.
        var controller = host.Services.GetRequiredService<ToolSurfaceController>();
        var toolsets = host.Services.GetRequiredService<ToolsetService>();
        return new Harness(host, controller, toolsets);
    }

    private static List<string> LiveToolNames(IHost host)
    {
        var collection = host.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection!;
        return collection.Select(tool => tool.ProtocolTool.Name).OrderBy(name => name, StringComparer.Ordinal).ToList();
    }

    [Test]
    public void Snapshot_ListsExactlyTheLiveCollection()
    {
        using var harness = BuildHarness();

        var snapshot = harness.Controller.Refresh("test");

        var snapshotNames = snapshot.Tools.Select(tool => tool.Name).OrderBy(name => name, StringComparer.Ordinal).ToList();
        Assert.That(snapshotNames, Is.EqualTo(LiveToolNames(harness.Host)));
        Assert.That(snapshot.Version, Is.EqualTo(1));
        Assert.That(snapshot.Trigger, Is.EqualTo("test"));
    }

    [Test]
    public void Snapshot_ClassNameMatchesDeclaringClass()
    {
        using var harness = BuildHarness();

        var snapshot = harness.Controller.Refresh("test");

        // McpServerStatus is declared in ServerStatusTools; ReplaceSnippet is declared in WorkspaceTools.
        Assert.That(snapshot.Find("McpServerStatus")?.ClassName, Is.EqualTo("ServerStatusTools"));
        Assert.That(snapshot.Find("ReplaceSnippet")?.ClassName, Is.EqualTo("WorkspaceTools"));
    }

    [Test]
    public void ToolsetEnable_BumpsVersion_AndMarksRuntimeOrigin()
    {
        using var harness = BuildHarness();
        var before = harness.Controller.Refresh("test").Version;

        // No explicit Refresh: the controller's Changed subscription must rebuild the snapshot itself.
        harness.Toolsets.SetEnabled([TestCategoriesSet], true);

        var current = harness.Controller.Current;
        Assert.That(current.Version, Is.GreaterThan(before));
        Assert.That(current.Trigger, Is.EqualTo("toolCollectionChanged"));

        var tagTool = current.Find(TagTool);
        Assert.That(tagTool, Is.Not.Null);
        Assert.That(tagTool!.Origin, Is.EqualTo(ToolSurfaceOrigin.RuntimeToolset));
        Assert.That(tagTool.ToolSet, Is.EqualTo(TestCategoriesSet));
    }

    [Test]
    public void ToolsetDisable_DropsSetAndTools()
    {
        using var harness = BuildHarness();
        harness.Controller.Refresh("test");
        harness.Toolsets.SetEnabled([TestCategoriesSet], true);
        var enabledVersion = harness.Controller.Current.Version;

        harness.Toolsets.SetEnabled([TestCategoriesSet], false);

        var current = harness.Controller.Current;
        Assert.That(current.Version, Is.GreaterThan(enabledVersion));
        Assert.That(current.IsExposed(TagTool), Is.False);
    }

    [Test]
    public void RefreshWithoutChange_KeepsVersion()
    {
        using var harness = BuildHarness();

        var first = harness.Controller.Refresh("first");
        var second = harness.Controller.Refresh("second");

        Assert.That(second.Version, Is.EqualTo(first.Version));
        Assert.That(second, Is.SameAs(first));
    }

    [Test]
    public void FirstRead_BuildsWithoutRefresh()
    {
        using var harness = BuildHarness();

        var current = harness.Controller.Current;

        Assert.That(current.Version, Is.EqualTo(1));
        Assert.That(current.Trigger, Is.EqualTo("firstRead"));
        Assert.That(current.Tools, Is.Not.Empty);
    }

    [Test]
    public void HiddenParameters_ReportedPerTool()
    {
        using var harness = BuildHarness(["validateOnApply"]);

        var snapshot = harness.Controller.Refresh("test");

        var replaceSnippet = snapshot.Find("ReplaceSnippet");
        Assert.That(replaceSnippet, Is.Not.Null);
        Assert.That(replaceSnippet!.HiddenParameters, Does.Contain("validateOnApply"));
        Assert.That(replaceSnippet.ListedParameters, Does.Not.Contain("validateOnApply"));
    }

    [Test]
    public void ApplyNames_DisableAlwaysAvailableTool_IsRefused()
    {
        using var harness = BuildHarness();

        foreach (var name in ToolSurfaceNames.AlwaysAvailable)
        {
            var change = harness.Controller.ApplyNames([name], false);

            Assert.That(change.Refused, Does.Contain(name));
            Assert.That(change.RemovedTools, Does.Not.Contain(name));
            Assert.That(LiveToolNames(harness.Host), Does.Contain(name));
        }
    }
}
