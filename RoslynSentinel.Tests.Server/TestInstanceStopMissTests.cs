using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Server.Advanced.ServerControl;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The unknown-pid miss of TestInstanceLauncher.Stop, reached through McpServerControl(StopTestInstance) (plan_not_found_error_orientation,
/// Step 5e slice 4): the text states the pid asked for, which pids the server does track (here none: a fresh launcher) and the prefilled
/// ListTestInstances option. A pid is an exact number, so no similarity ranking applies. The case with a tracked instance needs a real server
/// process; it is asserted inside the explicit TestInstanceLauncher_EndToEnd_LaunchListToolsAndStop test.
/// </summary>
[TestFixture]
[Category("TestInstanceLauncher")] // sentinel:auto-category
public class TestInstanceStopMissTests
{
    [Test]
    public async Task StopTestInstance_UnknownPidAndNothingTracked_ReturnsNotFoundWithInstanceNotTrackedFactAsync()
    {
        using var workspace = FakeWorkspaceManager.ReadWrite();
        var tools = new ServerControlTools(workspace);

        var result = await tools.ControlTestInstancesResultAsync(
            McpServerControlOperation.StopTestInstance, build: null, toolset: null, tools: null, pid: 99999991, CancellationToken.None);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData.Facts.OfType<TestInstanceHint>().Select(h => h.Key), Is.EqualTo(new[] { TestInstanceHintKey.InstanceNotTracked }));
    }
}
