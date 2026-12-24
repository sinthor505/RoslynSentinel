using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

// McpServerStatus reports the compilation warm-up snapshot from IWorkspaceWarmup.Status, and omits the
// compilationWarmup field when no warm-up is wired into ServerStatusTools.
[TestFixture]
public class ServerStatusCompilationWarmupTests
{
    private static McpServerStatusResult CallStatus(IWorkspaceWarmup? warmup)
    {
        using var manager = FakeWorkspaceManager.ReadWrite();
        var tools = new ServerStatusTools(
            manager,
            new ActiveToolSurface("test", new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), null),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            warmup: warmup,
            reloadFailureProvider: manager.LoadTracking);

        var result = (SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason");
        Assert.That(result.IsError, Is.False);
        return result.SuccessData!;
    }

    [Test]
    public void StatusReportsSnapshot_FromTheWarmupStatus()
    {
        var fake = new FakeWorkspaceWarmup
        {
            Status = new CompilationWarmupSnapshot(
                CompilationWarmupState.Completed,
                CompilationWarmupTrigger.Load,
                CompilationWarmupDepth.Models,
                DateTime.UtcNow,
                3,
                null),
        };

        var status = CallStatus(fake);

        Assert.That(status.CompilationWarmup, Is.Not.Null);
        Assert.That(status.CompilationWarmup!.State, Is.EqualTo(CompilationWarmupState.Completed));
        Assert.That(status.CompilationWarmup.Trigger, Is.EqualTo(CompilationWarmupTrigger.Load));
    }

    [Test]
    public void StatusWithoutWarmup_OmitsField()
    {
        var status = CallStatus(null);

        Assert.That(status.CompilationWarmup, Is.Null);
    }
}
