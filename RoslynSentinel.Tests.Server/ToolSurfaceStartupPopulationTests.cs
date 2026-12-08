using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Server;

using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Pins the startup tool population that the options system applies to every McpServerOptions
/// (stateless HTTP builds one per request): registry order (class, then tool name), filter-driven enablement,
/// schema parity with CreateSentinelTool, shared tool instances across options, an existing
/// collection kept with its entries first, an empty collection created when there are no tools,
/// and building without a ToolSurfaceController registered.
/// </summary>
[TestFixture]
public class ToolSurfaceStartupPopulationTests
{
    private const BindingFlags AllMethods = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static ToolSurfaceStartupRequest[] StartupRequests() =>
    [
        new(new[] { typeof(ServerStatusTools), typeof(SymbolRelationshipTools) }),
        new(new[] { typeof(WorkspaceTools) }),
    ];

    private static ToolSurfaceStartupPopulation NewPopulation(IServiceProvider services, IEnumerable<ToolSurfaceStartupRequest> requests)
    {
        var registry = new RoslynSentinel.Common.ToolSurface.ToolRegistry(services, requests);
        var names = registry.Tools.Select(t => t.ProtocolTool.Name);
        return new ToolSurfaceStartupPopulation(registry, new RoslynSentinel.Common.ToolSurface.ToolSurfaceFilter(names, Array.Empty<string>()));
    }

    // Reflection mirror of the registry order: every [McpServerTool] method of every request type, named by the
    // attribute Name or the method name, ordered ordinal by declaring type name, then tool name.
    private static List<(MethodInfo Method, Type ToolType, string Name)> ExpectedMethods(IEnumerable<ToolSurfaceStartupRequest> requests)
    {
        var expected = new List<(MethodInfo Method, Type ToolType, string Name)>();
        foreach (var request in requests)
        {
            foreach (var toolType in request.ToolTypes)
            {
                foreach (var method in toolType.GetMethods(AllMethods))
                {
                    var attribute = method.GetCustomAttribute<McpServerToolAttribute>();
                    if (attribute is null)
                    {
                        continue;
                    }

                    expected.Add((method, toolType, attribute.Name ?? method.Name));
                }
            }
        }

        return expected.OrderBy(e => e.ToolType.Name, StringComparer.Ordinal).ThenBy(e => e.Name, StringComparer.Ordinal).ToList();
    }

    [Test]
    public void Tools_OrderedByClassThenToolNameOrdinal()
    {
        var requests = StartupRequests();
        var expected = ExpectedMethods(requests);
        var services = new ServiceCollection().BuildServiceProvider();

        var population = NewPopulation(services, requests);
        var tools = population.Tools;

        Assert.That(tools.Select(t => t.ProtocolTool.Name).ToList(), Is.EqualTo(expected.Select(e => e.Name).ToList()));
        for (var i = 0; i < expected.Count; i++)
        {
            var sentinel = McpToolSchemaPatcher.CreateSentinelTool(expected[i].Method, expected[i].ToolType, services);
            Assert.That(
                JsonSerializer.Serialize(tools[i].ProtocolTool, ModelContextProtocol.McpJsonUtilities.DefaultOptions),
                Is.EqualTo(JsonSerializer.Serialize(sentinel.ProtocolTool, ModelContextProtocol.McpJsonUtilities.DefaultOptions)),
                $"canonical JSON of tool {expected[i].Name} differs from CreateSentinelTool");
        }

        // Keep every other name: the filter decides what is enabled, and the surviving tools keep the registry order.
        var allowed = expected.Select(e => e.Name).Where((_, k) => k % 2 == 0).ToHashSet(StringComparer.Ordinal);
        var expectedFiltered = expected.Select(e => e.Name).Where(allowed.Contains).ToList();
        Assert.That(expectedFiltered.Count, Is.LessThan(expected.Count));

        var filtered = new ToolSurfaceStartupPopulation(
            new RoslynSentinel.Common.ToolSurface.ToolRegistry(services, requests),
            new RoslynSentinel.Common.ToolSurface.ToolSurfaceFilter(allowed, Array.Empty<string>()));

        Assert.That(filtered.Tools.Select(t => t.ProtocolTool.Name).ToList(), Is.EqualTo(expectedFiltered));
    }

    [Test]
    public void PostConfigure_BuildsOnlyEnabledTools_AndTheRestOnFirstUse()
    {
        // Building a tool's schema is the slow part of startup, so a disabled tool must not be built until it is asked for.
        var patch = new CountingPatch();
        var services = new ServiceCollection().AddSingleton<IToolSchemaPatch>(patch).BuildServiceProvider();
        var names = ExpectedMethods(StartupRequests()).Select(e => e.Name).ToList();
        var registry = new RoslynSentinel.Common.ToolSurface.ToolRegistry(services, StartupRequests());
        var population = new ToolSurfaceStartupPopulation(
            registry, new RoslynSentinel.Common.ToolSurface.ToolSurfaceFilter([names[0]], Array.Empty<string>()));

        population.PostConfigure(null, new McpServerOptions());
        Assert.That(registry.IsRegistered(names[1]), Is.True);
        Assert.That(patch.Built, Is.EqualTo(new[] { names[0] }), "only the enabled tool is built; a name check builds nothing");

        var found = registry.Find(names[1]);
        Assert.That(ReferenceEquals(registry.Find(names[1]), found), Is.True, "a tool is built once");
        Assert.That(patch.Built, Is.EqualTo(new[] { names[0], names[1] }));
    }

    private sealed class CountingPatch : IToolSchemaPatch
    {
        public List<string> Built { get; } = [];

        public string Name => "Counting";

        public int Order => 0;

        public void Apply(McpServerTool tool, MethodInfo toolMethod) => Built.Add(tool.ProtocolTool.Name);
    }

    [Test]
    public void PostConfigure_TwoOptionsInstances_GetTheSameToolInstances()
    {
        var population = NewPopulation(new ServiceCollection().BuildServiceProvider(), StartupRequests());
        var first = new McpServerOptions();
        var second = new McpServerOptions();

        population.PostConfigure(null, first);
        population.PostConfigure(null, second);

        var firstTools = first.ToolCollection!.ToList();
        var secondTools = second.ToolCollection!.ToList();
        var built = population.Tools;
        Assert.That(firstTools.Count, Is.EqualTo(built.Count));
        Assert.That(secondTools.Count, Is.EqualTo(built.Count));
        for (var k = 0; k < built.Count; k++)
        {
            Assert.That(ReferenceEquals(firstTools[k], built[k]), Is.True, $"first options entry {k} is not the population tool");
            Assert.That(ReferenceEquals(secondTools[k], built[k]), Is.True, $"second options entry {k} is not the population tool");
        }

        Assert.That(
            population.Tools.Select(t => t.ProtocolTool.Name).ToList(),
            Is.EqualTo(built.Select(t => t.ProtocolTool.Name).ToList()),
            "Tools is recomputed on every read, so two reads hold equal contents");
    }

    [Test]
    public void PostConfigure_KeepsAnExistingCollection_AndItsEntriesFirst()
    {
        var population = NewPopulation(new ServiceCollection().BuildServiceProvider(), StartupRequests());
        var builtNames = population.Tools.Select(t => t.ProtocolTool.Name).ToList();
        var duplicateName = builtNames[0];
        const string uniqueName = "ToolSurfaceStartupPopulationProbe";

        var probeFirst = McpServerTool.Create((string x) => x, new McpServerToolCreateOptions { Name = duplicateName });
        var probeUnique = McpServerTool.Create((string x) => x, new McpServerToolCreateOptions { Name = uniqueName });
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        collection.TryAdd(probeFirst);
        collection.TryAdd(probeUnique);
        var options = new McpServerOptions { ToolCollection = collection };

        population.PostConfigure(null, options);

        Assert.That(ReferenceEquals(options.ToolCollection, collection), Is.True, "PostConfigure must keep the existing collection instance");
        var entries = options.ToolCollection!.ToList();
        Assert.That(ReferenceEquals(entries[0], probeFirst), Is.True, "the pre-added probe must stay first");
        Assert.That(ReferenceEquals(entries[1], probeUnique), Is.True, "the second pre-added probe must stay second");
        Assert.That(entries.Count(t => t.ProtocolTool.Name == duplicateName), Is.EqualTo(1));
        Assert.That(ReferenceEquals(entries.Single(t => t.ProtocolTool.Name == duplicateName), probeFirst), Is.True,
            "a duplicate name keeps the probe instance (first wins, as the SDK's TryAdd)");
        Assert.That(
            entries.Skip(2).Select(t => t.ProtocolTool.Name).ToList(),
            Is.EqualTo(builtNames.Where(n => n != duplicateName).Distinct().ToList()));
    }

    [Test]
    public void PostConfigure_NoTools_CreatesAnEmptyCollection()
    {
        // With no tools the population still creates an empty tool collection.
        var services = new ServiceCollection().BuildServiceProvider();
        var emptyList = NewPopulation(services, Array.Empty<ToolSurfaceStartupRequest>());
        var emptyTypes = NewPopulation(services, new[] { new ToolSurfaceStartupRequest(Array.Empty<Type>()) });

        var fromEmptyList = new McpServerOptions();
        emptyList.PostConfigure(null, fromEmptyList);
        Assert.That(fromEmptyList.ToolCollection, Is.Not.Null);
        Assert.That(fromEmptyList.ToolCollection!.Count, Is.EqualTo(0));

        var fromEmptyTypes = new McpServerOptions();
        emptyTypes.PostConfigure(null, fromEmptyTypes);
        Assert.That(fromEmptyTypes.ToolCollection, Is.Not.Null);
        Assert.That(fromEmptyTypes.ToolCollection!.Count, Is.EqualTo(0));
    }

    [Test]
    public void BuildStartupTools_WithAProviderWithoutAController_Builds()
    {
        // No ToolSurfaceController is registered: the static builder must not resolve one.
        var services = new ServiceCollection().BuildServiceProvider();

        var tools = ToolSurfaceController.BuildStartupTools(StartupRequests(), null, services);

        Assert.That(tools, Is.Not.Empty);
    }
}
