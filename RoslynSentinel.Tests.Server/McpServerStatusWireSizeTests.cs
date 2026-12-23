using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Server;

// McpServerStatus and McpToolSearch are tagged Whole. The settings view and the tool listing must fit the Whole
// threshold, or the marshaller offloads a response that callers need whole.
[TestFixture]
[NonParallelizable]
public class McpServerStatusWireSizeTests
{
    private FakeWorkspaceManager _manager = null!;

    [SetUp]
    public void SetUp()
    {
        _manager = FakeWorkspaceManager.ReadWrite();

        // Same call as the host (ServerHttp.Startup): ConfigureAll(args, <Server.Advanced assembly>, Server).
        // ToolClassRegistry is public and lives in that assembly, so its assembly is ServerHttp's.
        StartupSettings.ConfigureAll([], typeof(ToolClassRegistry).Assembly, SettingScope.Server);
    }

    [TearDown]
    public void TearDown()
    {
        // LastReport has a private setter, so the previous value cannot be written back. An empty ConfigureAll
        // (no settings in scope) installs the same empty report the process starts with, as ServerStatusSettingsTests does.
        StartupSettings.ConfigureAll([], Array.Empty<StartupSetting>(), SettingScope.None, haltOnErrors: false);
        _manager.Dispose();
    }

    [Test]
    public void ToolListingFitsWholeThreshold()
    {
        var registry = new ToolRegistry(
            new ServiceCollection().BuildServiceProvider(),
            [new ToolSurfaceStartupRequest(DeclaredToolCatalog.Instance.ToolClassTypes.ToArray())]);

        var result = new McpToolSearchTools(LeanSurface(), registry).McpToolSearchTool("test reason", McpToolSearchMode.showList);

        int length = JsonSerializer.Serialize(result, SentinelToolFactory.WireSerializerOptions).Length;

        // Sanity first: the listing must be over the default threshold, or the Whole assert below could pass vacuously.
        Assert.That(
            length,
            Is.GreaterThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)),
            $"fixture sanity: McpToolSearch showList is {length} chars, expected over the Default offload threshold");

        Assert.That(
            length,
            Is.LessThanOrEqualTo(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole)),
            $"McpToolSearch showList serialized to {length} chars, over the Whole offload threshold of {LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole)} chars");
    }

    [Test]
    public void SettingsFitWholeThreshold()
    {
        var tools = new ServerStatusTools(
            _manager,
            LeanSurface(),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            reloadFailureProvider: _manager.LoadTracking);

        var result = tools.McpServerStatusTool(
            "test reason",
            view: McpServerStatusView.allSettings);

        // Pin binaryStaleness to the no-stale value so the measured length does not depend on build state.
        var sized = result with { SuccessData = result.SuccessData! with { BinaryStaleness = new ServerBinaryStalenessReport(false, [], null) } };
        string wire = JsonSerializer.Serialize(sized, SentinelToolFactory.WireSerializerOptions);
        int length = wire.Length;

        Assert.That(sized.SuccessData!.Configuration!.SettingGroups, Is.Not.Empty, "fixture sanity: the settings view must be populated");
        Assert.That(
            length,
            Is.LessThanOrEqualTo(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole)),
            $"McpServerStatus settings=all serialized to {length} chars, over the Whole offload threshold of {LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Whole)} chars");
    }

    [Test]
    public void BinaryStalenessCapped_KeepsFirstEntriesAndCountsOmitted()
    {
        var assemblies = Enumerable.Range(1, 8)
            .Select(i => new StaleAssembly($"RoslynSentinel.A{i}", $"C:/bin/A{i}.dll", DateTime.UtcNow, $"C:/new/A{i}.dll", DateTime.UtcNow))
            .ToList();
        var commits = Enumerable.Range(1, 7)
            .Select(i => new StaleCommit($"abc{i:D4}", $"commit {i}"))
            .ToList();
        var report = new ServerBinaryStalenessReport(true, assemblies, "C:/repo", commits);

        var capped = report.Capped(5);

        Assert.That(capped.StaleAssemblies, Has.Count.EqualTo(5));
        Assert.That(capped.StaleCommits, Has.Count.EqualTo(5));
        Assert.That(capped.OmittedStaleAssemblies, Is.EqualTo(3));
        Assert.That(capped.OmittedStaleCommits, Is.EqualTo(2));
        Assert.That(capped.IsStale, Is.True);

        var within = new ServerBinaryStalenessReport(true, assemblies.Take(2).ToList(), "C:/repo", commits.Take(2).ToList()).Capped(5);

        Assert.That(within.OmittedStaleAssemblies, Is.Null);
        Assert.That(within.OmittedStaleCommits, Is.Null);
    }

    [Test]
    public void ToolIsTaggedWhole()
    {
        var method = typeof(ServerStatusTools).GetMethod(nameof(ServerStatusTools.McpServerStatusTool));
        Assert.That(method, Is.Not.Null, "ServerStatusTools.McpServerStatusTool must exist");

        var attribute = method!.GetCustomAttribute<InlineBudgetAttribute>();
        Assert.That(attribute, Is.Not.Null, "McpServerStatus carries [InlineBudget]");
        Assert.That(attribute!.BudgetClass, Is.EqualTo(InlineBudgetClass.Whole));
        Assert.That(LargeResultHelper.ClassFor(method, errorOnly: false), Is.EqualTo(InlineBudgetClass.Whole));
    }

    // Every declared tool class is passed in, so the listing covers the whole registry as in production.
    // The allow-list is the claude-lean set, so the active surface is claude-lean sized.
    private static ActiveToolSurface LeanSurface()
    {
        var allClasses = DeclaredToolCatalog.Instance.ToolClassTypes
            .Select(t => t.Name)
            .ToHashSet();
        var none = new HashSet<string>();

        return new ActiveToolSurface(
            "claude-lean",
            new HashSet<string> { "claude-lean" },
            none,
            none,
            allClasses,
            ToolClassRegistry.BuildClassToModes(),
            allowedToolNames: ToolClassRegistry.ClaudeLeanToolNames.ToHashSet());
    }
}
