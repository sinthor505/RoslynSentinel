// Coverage for ServerStartupHelpers.ApplyStartupToolsets with a per-tab toolset file: the saved toolsets
// replace the --additional-tools argument at startup, and a later toolset change is written back to the file.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class StartupToolsetRestoreTests
{
    private static readonly System.Reflection.Assembly[] ToolAssemblies =
        [typeof(WorkspaceTools).Assembly, typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly, typeof(AdvancedRefactoringTools).Assembly, typeof(RoslynSentinel.Tools.SubAgent.SubAgentTools).Assembly, typeof(RoslynSentinel.Server.Advanced.DeclaredToolCatalog).Assembly];

    private string _dir = string.Empty;
    private ToolSurfaceController _controller = null!;
    private ToolRegistry _registry = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "startup-toolset-restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Test]
    public void StateFile_ReplacesAdditionalToolsArg()
    {
        new TabToolsetStateStore(_dir, null).Save(new[] { "GitRemote" }, Array.Empty<string>());
        var (service, store, provider) = Build();

        ServerStartupHelpers.ApplyStartupToolsets(provider, new[] { "--additional-tools=DeclarationTools" });

        Assert.That(service.DynamicToolNames, Does.Contain("GitRemote"));
        Assert.That(service.DynamicToolNames, Does.Not.Contain("Declaration"));
        Assert.That(store.RestoredAtStartup, Is.True);
        Assert.That(store.ConfiguredEnabledTools, Is.EqualTo(new[] { "DeclarationTools" }));
    }

    [Test]
    public void NoStateFile_UsesAdditionalToolsArg()
    {
        var (service, store, provider) = Build();

        ServerStartupHelpers.ApplyStartupToolsets(provider, new[] { "--additional-tools=DeclarationTools" });

        Assert.That(service.DynamicToolNames, Is.EquivalentTo(new[] { "Declaration" }));
        Assert.That(store.RestoredAtStartup, Is.False);
    }

    [Test]
    public void EnableAfterStartup_WritesStateFile()
    {
        var (service, _, provider) = Build();

        ServerStartupHelpers.ApplyStartupToolsets(provider, Array.Empty<string>());
        service.SetEnabled(new[] { "GitRemote" }, enabled: true);

        var loaded = new TabToolsetStateStore(_dir, null).Load();
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.EnabledToolSets, Does.Contain("GitRemote"));
    }

    [Test]
    public void UnknownSavedName_WarnsAndAppliesNothingFromThatList()
    {
        File.WriteAllText(
            Path.Combine(_dir, TabToolsetStateStore.FileName),
            "{\"enabledToolSets\":[\"GitRemote\",\"bogusName\"],\"sessionId\":null,\"savedUtc\":\"2026-11-15T00:00:00Z\"}");
        var (service, _, provider) = Build();

        var warnings = ServerStartupHelpers.ApplyStartupToolsets(provider, Array.Empty<string>());

        Assert.That(string.Join("\n", warnings), Does.Contain("bogusName"));
        Assert.That(service.DynamicToolNames, Does.Not.Contain("GitRemote"));
    }

    [Test]
    public void UnregisteredName_DroppedWithOneWarning()
    {
        // An empty registry has no tool with either saved name, so both are dropped and the whole restore reports one warning.
        new TabToolsetStateStore(_dir, null).Save(new[] { "GitRemote", "Declaration" }, Array.Empty<string>());
        var registry = new ToolRegistry(new ServiceCollection().BuildServiceProvider(), []);
        var (service, _, provider) = Build(registry);

        var warnings = ServerStartupHelpers.ApplyStartupToolsets(provider, Array.Empty<string>());

        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Does.Contain("dropped").And.Contain("GitRemote").And.Contain("Declaration"));
        Assert.That(service.DynamicToolNames, Is.Empty);
    }

    [Test]
    public void ToolsetEnabledTool_SurvivesRestart_ExposedByIsTheToolsetName()
    {
        // First run: a toolset name enables TagTestCategories and the state is saved.
        var (firstService, _, firstProvider) = Build();
        ServerStartupHelpers.ApplyStartupToolsets(firstProvider, Array.Empty<string>());
        firstService.SetEnabled(["testcategories"], enabled: true);
        var saved = new TabToolsetStateStore(_dir, null).Load();
        Assert.That(saved!.ToolSetByTool, Is.EqualTo(new Dictionary<string, string> { ["TagTestCategories"] = "testcategories" }));

        // Second run: a fresh server over the same state file restores the tool with its toolset.
        var (secondService, _, secondProvider) = Build();
        ServerStartupHelpers.ApplyStartupToolsets(secondProvider, Array.Empty<string>());

        var row = ShowListRow(secondService, "TagTestCategories");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(row.ActiveForThisMode, Is.True);
            Assert.That(row.ExposedBy, Is.EqualTo("toolset:testcategories"));
        }
    }

    [Test]
    public void OldStateFileWithoutToolSetField_StillLoads_AndToolRestoresAsRuntime()
    {
        File.WriteAllText(
            Path.Combine(_dir, TabToolsetStateStore.FileName),
            "{\"enabledToolSets\":[\"TagTestCategories\"],\"sessionId\":null,\"savedUtc\":\"2026-11-15T00:00:00Z\",\"disabledTools\":[]}");
        Assert.That(new TabToolsetStateStore(_dir, null).Load()!.ToolSetByTool, Is.Null);
        var (service, _, provider) = Build();

        ServerStartupHelpers.ApplyStartupToolsets(provider, Array.Empty<string>());

        var row = ShowListRow(service, "TagTestCategories");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(row.ActiveForThisMode, Is.True);
            Assert.That(row.ExposedBy, Is.EqualTo("runtime"));
        }
    }

    private McpDeclaredTool ShowListRow(ToolsetService service, string toolName)
    {
        var none = new HashSet<string>();
        var surface = new ActiveToolSurface("test", none, none, new HashSet<string>(), new HashSet<string>(), null);
        var result = new McpToolSearchTools(surface, _registry, service, _controller)
            .McpToolSearchTool("test reason", McpToolSearchMode.showList, null, toolName);
        return result.Tools!.Single(t => t.Name == toolName);
    }

    private (ToolsetService Service, TabToolsetStateStore Store, IServiceProvider Provider) Build(ToolRegistry? registry = null)
    {
        var emptyServices = new ServiceCollection().BuildServiceProvider();
        var toolRegistry = registry ?? new ToolRegistry(emptyServices, [new ToolSurfaceStartupRequest(DeclaredToolCatalog.Instance.ToolClassTypes.ToArray())]);
        var filter = new ToolSurfaceFilter(Array.Empty<string>(), Array.Empty<string>());
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        var options = Options.Create(new McpServerOptions { ToolCollection = collection });
        _registry = toolRegistry;
        _controller = new ToolSurfaceController(options, registry: toolRegistry, filter: filter);
        var service = new ToolsetService(_controller, DeclaredToolCatalog.Instance);
        var store = new TabToolsetStateStore(_dir, null);

        var services = new ServiceCollection();
        services.AddSingleton(service);
        services.AddSingleton(store);
        if (registry is not null)
        {
            services.AddSingleton(registry);
        }

        return (service, store, services.BuildServiceProvider());
    }
}
