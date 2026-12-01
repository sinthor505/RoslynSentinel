// Coverage for plan_json_toolset_definitions.md Step 9: ToolSurfaceController.ApplyNames is the per-tool runtime
// writer of the live tool collection. Covers enable and disable against a bare McpServerPrimitiveCollection (no host),
// the refusals for the status and control tools and for locked names, one tools/list_changed per call, and the
// serialized shape of ToolSurfaceChange.
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("ToolSurface")]
public class ToolSurfaceFilterTests
{
    private const string StartupName = "SurfaceFilterStartupProbe";
    private const string OptionalName = "SurfaceFilterOptionalProbe";
    private const string LockedName = "SurfaceFilterLockedProbe";

    private static readonly string[] StartupNames = [StartupName, ToolSurfaceNames.StatusTool, ToolSurfaceNames.ControlTool];

    /// <summary>Test-only tool class: a startup tool, an optional tool and a locked tool. Names never collide with real tools.</summary>
    [McpServerToolType]
    public class SurfaceFilterProbeTools
    {
        [McpServerTool(Name = StartupName)]
        [System.ComponentModel.Description("Test-only startup tool for the tool surface filter tests.")]
        public string Startup() => "startup";

        [McpServerTool(Name = OptionalName)]
        [System.ComponentModel.Description("Test-only optional tool for the tool surface filter tests.")]
        public string Optional() => "optional";

        [McpServerTool(Name = LockedName)]
        [System.ComponentModel.Description("Test-only locked tool for the tool surface filter tests.")]
        public string Locked() => "locked";
    }

    private sealed record Fixture(ToolSurfaceController Controller, McpServerPrimitiveCollection<McpServerTool> Collection, ToolSurfaceFilter Filter);

    /// <summary>Builds a stand-in tool by name without an attribute, so attribute scans never see the real status or control name.</summary>
    private static McpServerTool StandInTool(string name)
    {
        Func<string> stub = () => name;
        return McpServerTool.Create(stub, new McpServerToolCreateOptions { Name = name });
    }

    private static Fixture CreateFixture()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var registry = new ToolRegistry(services, new[] { new ToolSurfaceStartupRequest(new[] { typeof(SurfaceFilterProbeTools) }) });
        var filter = new ToolSurfaceFilter(StartupNames, new[] { LockedName });

        // The live collection holds exactly the startup tools, as the options build would leave it.
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var name in StartupNames)
        {
            // Status and control are not probe tools here; stand-ins carry their names for the presence and refusal checks.
            collection.Add(registry.Find(name) ?? StandInTool(name));
        }

        var options = Options.Create(new McpServerOptions { ToolCollection = collection });
        var controller = new ToolSurfaceController(options, registry: registry, filter: filter);
        return new Fixture(controller, collection, filter);
    }

    [Test]
    public void Enable_ServesNames_OneListChanged()
    {
        var fixture = CreateFixture();
        var notifications = 0;
        fixture.Collection.Changed += (_, _) => notifications++;

        var change = fixture.Controller.ApplyNames(new[] { OptionalName }, true);

        Assert.That(change.Changed, Is.True);
        Assert.That(change.AddedTools, Is.EqualTo(new[] { OptionalName }));
        Assert.That(fixture.Collection.PrimitiveNames, Does.Contain(OptionalName));
        Assert.That(fixture.Filter.IsEnabled(OptionalName), Is.True);
        Assert.That(notifications, Is.EqualTo(1));
    }

    [Test]
    public void Disable_StartupTool_Removes()
    {
        var fixture = CreateFixture();

        var change = fixture.Controller.ApplyNames(new[] { StartupName }, false);

        Assert.That(change.Changed, Is.True);
        Assert.That(change.RemovedTools, Is.EqualTo(new[] { StartupName }));
        Assert.That(fixture.Collection.PrimitiveNames, Does.Not.Contain(StartupName));
        Assert.That(fixture.Filter.IsEnabled(StartupName), Is.False);
    }

    [Test]
    public void Disable_StatusTool_Refused()
    {
        var fixture = CreateFixture();

        var change = fixture.Controller.ApplyNames(new[] { ToolSurfaceNames.StatusTool }, false);

        Assert.That(change.Refused, Does.Contain(ToolSurfaceNames.StatusTool));
        Assert.That(change.Changed, Is.False);
        Assert.That(fixture.Collection.PrimitiveNames, Does.Contain(ToolSurfaceNames.StatusTool));
        Assert.That(fixture.Filter.IsEnabled(ToolSurfaceNames.StatusTool), Is.True);
    }

    [Test]
    public void Disable_ControlTool_Refused()
    {
        var fixture = CreateFixture();

        var change = fixture.Controller.ApplyNames(new[] { ToolSurfaceNames.ControlTool }, false);

        Assert.That(change.Refused, Does.Contain(ToolSurfaceNames.ControlTool));
        Assert.That(change.Changed, Is.False);
        Assert.That(fixture.Collection.PrimitiveNames, Does.Contain(ToolSurfaceNames.ControlTool));
        Assert.That(fixture.Filter.IsEnabled(ToolSurfaceNames.ControlTool), Is.True);
    }

    [Test]
    public void Enable_LockedName_Refused()
    {
        var fixture = CreateFixture();

        var change = fixture.Controller.ApplyNames(new[] { LockedName }, true);

        Assert.That(change.Refused, Does.Contain(LockedName));
        Assert.That(change.AddedTools, Is.Empty);
        Assert.That(fixture.Collection.PrimitiveNames, Does.Not.Contain(LockedName));
        Assert.That(fixture.Filter.IsEnabled(LockedName), Is.False);
    }

    [Test]
    public void RepeatedApply_NoOp()
    {
        var fixture = CreateFixture();

        var first = fixture.Controller.ApplyNames(new[] { OptionalName }, true);
        var second = fixture.Controller.ApplyNames(new[] { OptionalName }, true);

        Assert.That(first.Changed, Is.True);
        Assert.That(second.Changed, Is.False);
        Assert.That(second.AddedTools, Is.Empty);
        Assert.That(fixture.Collection.PrimitiveNames, Does.Contain(OptionalName));
    }

    [Test]
    public void ToolSurfaceChange_SerializesWithoutStatusFields()
    {
        var change = new ToolSurfaceChange(new[] { OptionalName }, true, true, new[] { OptionalName },
            Array.Empty<string>(), Array.Empty<string>(), new[] { OptionalName });

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(change));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();

        Assert.That(rootProperties, Does.Contain("Changed"));
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }
}
