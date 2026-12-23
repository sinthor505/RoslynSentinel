using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// ToolsetService.ToolListChangedRaised counts only SetEnabled calls that mutated the tool collection, and
/// McpServerStatus reports it. Without a request context, ClientProtocolVersion is null.
/// </summary>
[TestFixture]
public class McpServerStatusToolsetCountTests
{
    private FakeWorkspaceManager _manager = null!;

    [SetUp]
    public void SetUp() => _manager = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _manager.Dispose();

    private static (ToolsetService Service, McpServerPrimitiveCollection<McpServerTool> Collection) CreateService()
    {
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        var options = Options.Create(new McpServerOptions { ToolCollection = collection });
        var registry = new ToolRegistry(
            new ServiceCollection().BuildServiceProvider(),
            [new ToolSurfaceStartupRequest([typeof(TestCategoryTaggingTools)])]);
        var filter = new ToolSurfaceFilter(Array.Empty<string>(), Array.Empty<string>());
        var controller = new ToolSurfaceController(options, registry: registry, filter: filter);
        var service = new ToolsetService(
            controller,
            new TestDeclaredToolCatalog());
        return (service, collection);
    }

    [Test]
    public void FreshService_CountIsZero()
    {
        var (service, _) = CreateService();

        Assert.That(service.ToolListChangedRaised, Is.EqualTo(0));
    }

    [Test]
    public void EnablingAToolsetThatAddsTools_CountsOne()
    {
        var (service, _) = CreateService();

        var change = service.SetEnabled(["testCategories"], true);

        Assert.That(change.AddedTools, Is.Not.Empty, "testCategories should add TagTestCategories from this assembly");
        Assert.That(service.ToolListChangedRaised, Is.EqualTo(1));
    }

    [Test]
    public void SwitchingTheToolsetOff_CountsTwo()
    {
        var (service, _) = CreateService();
        service.SetEnabled(["testCategories"], true);

        var change = service.SetEnabled(["testCategories"], false);

        Assert.That(change.RemovedTools, Is.Not.Empty);
        Assert.That(service.ToolListChangedRaised, Is.EqualTo(2));
    }

    [Test]
    public void SetEnabledThatChangesNoTools_DoesNotCount()
    {
        var (service, _) = CreateService();
        service.SetEnabled(["testCategories"], true);

        // Enabling a toolset that is already on adds and removes nothing, so it must not count again.
        service.SetEnabled(["testCategories"], true);

        Assert.That(service.ToolListChangedRaised, Is.EqualTo(1));
    }

    [Test]
    public void ResolveNames_ToolClassAndToolsetNames_ResolveToTheSameToolName()
    {
        var (service, _) = CreateService();

        Assert.That(service.ResolveNames(["TagTestCategories"]), Does.Contain("TagTestCategories"));
        Assert.That(service.ResolveNames(["TestCategoryTaggingTools"]), Does.Contain("TagTestCategories"));
        Assert.That(service.ResolveNames(["testCategories"]), Does.Contain("TagTestCategories"));
    }

    [Test]
    public void ResolveNames_UnknownName_ThrowsValidationExceptionWithCandidates()
    {
        var (service, _) = CreateService();

        Assert.That(() => service.ResolveNames(["notASet"]), Throws.TypeOf<ToolsetValidationException>());
    }

    [Test]
    public void GetRuntimeDelta_ReportsToolsSwitchedOnByName()
    {
        var (service, _) = CreateService();
        service.SetEnabled(["testCategories"], true);

        var delta = service.GetRuntimeDelta();

        Assert.That(delta, Is.Not.Null);
        Assert.That(delta!.Value.Enabled, Does.Contain("TagTestCategories"));
        Assert.That(delta.Value.Disabled, Is.Empty);
    }

    [Test]
    public void StopServer_NoTabStateDir_NamesRuntimeEnabledToolsThatAreLost()
    {
        var (service, _) = CreateService();
        var before = ServerControlTools.ApplyStopToolsets(null, service, keepToolsets: true, added: Array.Empty<string>());
        service.SetEnabled(["testCategories"], true);

        var after = ServerControlTools.ApplyStopToolsets(null, service, keepToolsets: true, added: Array.Empty<string>());

        Assert.That(before, Is.Empty);
        Assert.That(after, Does.Contain("TagTestCategories"));
    }

    [Test]
    public void StopServer_KeepToolsets_SavesToolsetNameForToolsetEnabledTool()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rs-stop-toolset-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (service, _) = CreateService();
            var store = new RoslynSentinel.Common.TabToolsetStateStore(dir, sessionId: null);
            service.SetEnabled(["testCategories"], true);

            ServerControlTools.ApplyStopToolsets(store, service, keepToolsets: true, added: Array.Empty<string>());

            var saved = store.Load();
            Assert.That(saved!.ToolSetByTool, Is.Not.Null);
            Assert.That(saved.ToolSetByTool!["TagTestCategories"], Is.EqualTo("testCategories"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Test]
    public void GetRuntimeDelta_WithoutEnabledNameFilter_IsNull()
    {
        var options = Options.Create(new McpServerOptions { ToolCollection = new McpServerPrimitiveCollection<McpServerTool>() });
        var service = new ToolsetService(
            new ToolSurfaceController(options),
            new TestDeclaredToolCatalog());

        Assert.That(service.GetRuntimeDelta(), Is.Null);
    }

    [Test]
    public void FreshService_SubscriptionCountIsZero()
    {
        var (service, _) = CreateService();

        Assert.That(service.ToolListSubscriptionRequests, Is.EqualTo(0));
    }

    [Test]
    public void RecordToolListSubscriptionRequest_CountsEachCall()
    {
        var (service, _) = CreateService();

        service.RecordToolListSubscriptionRequest();
        service.RecordToolListSubscriptionRequest();

        Assert.That(service.ToolListSubscriptionRequests, Is.EqualTo(2));
    }

    [Test]
    public void McpServerStatus_WithoutRequestContext_ReportsNullProtocolVersionAndCount()
    {
        var (service, _) = CreateService();
        service.SetEnabled(["testCategories"], true);
        var none = new HashSet<string>();
        var tools = new ServerStatusTools(
            _manager,
            new ActiveToolSurface("test", none, none, new HashSet<string>(), new HashSet<string>(), null),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            toolsets: service,
            reloadFailureProvider: _manager.LoadTracking);

        var status = ((SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason")).SuccessData!;

        Assert.That(status.ClientProtocolVersion, Is.Null);
        Assert.That(status.ToolListChangedRaised, Is.EqualTo(1));
        Assert.That(status.ToolListSubscriptionRequests, Is.EqualTo(0));
    }
}
