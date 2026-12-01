// Coverage for ServerStartupHelpers.ApplyStartupToolsets with a per-tab toolset file: the saved toolsets
// replace the --toolsets argument at startup, and a later toolset change is written back to the file.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[NonParallelizable]
public class StartupToolsetRestoreTests
{
    private static readonly System.Reflection.Assembly[] ToolAssemblies =
        [typeof(ServerStatusTools).Assembly, typeof(AdvancedRefactoringTools).Assembly];

    private string _dir = string.Empty;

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
    public void StateFile_ReplacesToolsetsArg()
    {
        new TabToolsetStateStore(_dir, null).Save(new[] { "GitRemote" }, Array.Empty<string>());
        var (service, store, provider) = Build();

        ServerStartupHelpers.ApplyStartupToolsets(provider, new[] { "--toolsets=DeclarationTools" });

        Assert.That(service.DynamicToolNames, Does.Contain("GitRemote"));
        Assert.That(service.DynamicToolNames, Does.Not.Contain("Declaration"));
        Assert.That(store.RestoredAtStartup, Is.True);
        Assert.That(store.ConfiguredEnabledTools, Is.EqualTo(new[] { "DeclarationTools" }));
    }

    [Test]
    public void NoStateFile_UsesToolsetsArg()
    {
        var (service, store, provider) = Build();

        ServerStartupHelpers.ApplyStartupToolsets(provider, new[] { "--toolsets=DeclarationTools" });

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

    private (ToolsetService Service, TabToolsetStateStore Store, IServiceProvider Provider) Build(ToolRegistry? registry = null)
    {
        var emptyServices = new ServiceCollection().BuildServiceProvider();
        var toolRegistry = registry ?? new ToolRegistry(emptyServices, [new ToolSurfaceStartupRequest(DeclaredToolCatalog.Instance.ToolClassTypes.ToArray())]);
        var filter = new ToolSurfaceFilter(Array.Empty<string>(), Array.Empty<string>());
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        var options = Options.Create(new McpServerOptions { ToolCollection = collection });
        var service = new ToolsetService(
            new ToolSurfaceController(options, registry: toolRegistry, filter: filter),
            emptyServices,
            ToolClassRegistry.ClaudeLeanOnDemandToolClasses,
            () => ToolAssemblies,
            DeclaredToolCatalog.Instance);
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
