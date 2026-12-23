using System.Text.Json;

using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("McpServerStatusResult")] // sentinel:auto-category
public class McpServerStatusFieldTests
{
    private FakeWorkspaceManager _manager = null!;

    [SetUp]
    public void SetUp() =>
        _manager = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _manager.Dispose();

    private McpServerStatusResult Call(ActiveToolSurface? surface = null, ToolSurfaceController? controller = null)
    {
        var tools = new ServerStatusTools(
            _manager,
            surface ?? Surface(),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            surface: controller,
            reloadFailureProvider: _manager.LoadTracking);

        var result = (SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason");
        return result.SuccessData!;
    }

    private static ActiveToolSurface Surface(params string[] activeClasses)
    {
        var none = new HashSet<string>();
        return new ActiveToolSurface("test", none, none, none, new HashSet<string>(activeClasses));
    }

    [Test]
    public void Status_ReportsDeclaredAndInactiveToolCounts()
    {
        var status = Call(Surface("WorkspaceTools"));

        Assert.That(status.DeclaredToolCount, Is.GreaterThan(0));
        Assert.That(status.InactiveToolCount, Is.GreaterThan(0).And.LessThan(status.DeclaredToolCount));
    }

    [Test]
    public void Status_ReportsServerBuildIdentity_WithAbsoluteBinaryPath()
    {
        var status = Call();

        Assert.That(status.ServerVersion, Is.EqualTo(ServerBuildInfo.Version));
        Assert.That(status.ServerBuildTimeUtc, Is.EqualTo(ServerBuildInfo.BuildTimeUtc));
        Assert.That(status.ServerBinaryPath, Is.EqualTo(ServerBuildInfo.BinaryPath));
        Assert.That(status.ServerPid, Is.EqualTo(Environment.ProcessId));
    }

    [Test]
    public void McpServerStatus_ReportsSolutionLoadStatusAsString()
    {
        var status = Call();

        Assert.That(status.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.NotLoaded));

        var json = JsonSerializer.Serialize(status, SharedJsonOptions.Default);
        using var doc = JsonDocument.Parse(json);
        // SharedJsonOptions.Default has no naming policy (PascalCase on the wire from this serializer),
        // so match the name case-insensitively; the assertion is that the enum is a string, not a number.
        var property = doc.RootElement.EnumerateObject()
            .Single(p => string.Equals(p.Name, "solutionLoadStatus", StringComparison.OrdinalIgnoreCase))
            .Value;

        Assert.That(property.ValueKind, Is.EqualTo(JsonValueKind.String));
        Assert.That(property.GetString(), Is.EqualTo("NotLoaded"));
    }

    [Test]
    public void ResponseEnvelope_DoesNotCarryPerResponseServerInfo()
    {
        // BuildTool identity lives in McpServerStatusTool only, to keep every other response small.
        var envelope = typeof(SentinelCallToolResult<>);
        Assert.That(envelope.GetProperty("ServerInfo"), Is.Null);
    }

    [Test]
    public void Status_ToolsetLaunch_ReportsNameAndSource()
    {
        var none = new HashSet<string>();
        var surface = new ActiveToolSurface(string.Empty, none, none, none, none,
            toolsetName: ToolSurfaceNames.SubAgentChild, source: ToolSurfaceSource.Shipped);

        var status = Call(surface);

        Assert.That(status.ToolSurface.Toolset, Is.EqualTo(ToolSurfaceNames.SubAgentChild));
        Assert.That(status.ToolSurface.Source, Is.EqualTo(ToolSurfaceSource.Shipped));
    }

    [Test]
    public void Status_WithController_ReportsSurfaceVersionAndTrigger()
    {
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var name in new[] { "McpServerStatus", "Git" })
        {
            collection.TryAdd(McpServerTool.Create((string reason) => reason, new McpServerToolCreateOptions { Name = name }));
        }

        var controller = new ToolSurfaceController(Options.Create(new McpServerOptions { ToolCollection = collection }));
        controller.Refresh("test");

        var status = Call(controller: controller);

        Assert.That(status.ToolSurface.SurfaceVersion, Is.EqualTo(1));
        Assert.That(status.ToolSurface.SurfaceTrigger, Is.EqualTo("test"));
        Assert.That(status.ToolSurface.SchemaPatches, Is.Not.Empty);
    }

    [Test]
    public void Status_WithoutController_ReportsNoSurfaceSnapshot()
    {
        var status = Call(Surface("WorkspaceTools"));

        Assert.That(status.ToolSurface.SurfaceVersion, Is.Null);
        Assert.That(status.ToolSurface.SurfaceTrigger, Is.Null);
    }
}
