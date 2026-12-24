// McpServerControl test instances through the tool class: the structured results and errors of the three operations.
// The launcher's own helpers are tested in Tests.Tools.Basic.BuildRunTest (TestInstanceLauncherTests).
using System.Text.Json;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("ServerControlTools")]
[Category("OutOfProcess")] // kept from TestInstanceLauncherTests, where these tests lived; run with suite "full"
public class TestInstanceToolTests
{
    private static (ServerControlTools Tools, FakeWorkspaceManager Workspace) NewTools()
    {
        var workspace = FakeWorkspaceManager.ReadWrite();
        return (new ServerControlTools(workspace), workspace);
    }

    [Test]
    public async Task LaunchTestInstance_NoSolutionLoaded_ReturnsStructuredSolutionNotLoadedError()
    {
        var (tools, workspace) = NewTools();
        using var _ = workspace;

        var result = await tools.ControlTestInstancesResultAsync(
            McpServerControlOperation.LaunchTestInstance, build: null, toolset: null, tools: null, pid: null, CancellationToken.None);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
        Assert.That(result.ErrorData.Facts.OfType<SolutionNotLoadedHint>().Select(h => h.Key), Is.EqualTo(new[] { SolutionNotLoadedHintKey.NotLoaded }));
        Assert.That(JsonSerializer.Serialize(result.ErrorData), Does.Not.Contain("   at "), "no stack trace on the wire");
    }

    [Test]
    public async Task StopTestInstance_UnknownPid_ReturnsNotFoundWithInstanceNotTrackedFact()
    {
        var (tools, workspace) = NewTools();
        using var _ = workspace;

        var result = await tools.ControlTestInstancesResultAsync(
            McpServerControlOperation.StopTestInstance, build: null, toolset: null, tools: null, pid: 99999991, CancellationToken.None);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData.Facts.OfType<TestInstanceHint>().Select(h => h.Key), Is.EqualTo(new[] { TestInstanceHintKey.InstanceNotTracked }));
    }

    [Test]
    public async Task StopTestInstance_NoPidAndNothingRunning_ReportsNothingToStop()
    {
        var (tools, workspace) = NewTools();
        using var _ = workspace;

        var result = await tools.ControlTestInstancesResultAsync(
            McpServerControlOperation.StopTestInstance, build: null, toolset: null, tools: null, pid: null, CancellationToken.None);

        Assert.That(result.IsError, Is.False);
        var json = (JsonElement)result.SuccessData!;
        Assert.That(json.GetProperty("stopped").GetArrayLength(), Is.EqualTo(0));
        Assert.That(json.TryGetProperty("note", out var note) && note.ValueKind == JsonValueKind.String, Is.True, "a note is present when nothing was stopped");
    }

    [Test]
    public async Task ListTestInstances_Empty_ReturnsEmptyListAndHowToStart()
    {
        var (tools, workspace) = NewTools();
        using var _ = workspace;

        var result = await tools.ControlTestInstancesResultAsync(
            McpServerControlOperation.ListTestInstances, build: null, toolset: null, tools: null, pid: null, CancellationToken.None);

        Assert.That(result.IsError, Is.False);
        var json = (JsonElement)result.SuccessData!;
        Assert.That(json.GetProperty("instances").GetArrayLength(), Is.EqualTo(0));
        Assert.That(json.TryGetProperty("note", out var note) && note.ValueKind == JsonValueKind.String, Is.True, "an empty list carries the how-to-start note");
    }

    [Test]
    public void McpServerControl_NewOperationsAndParameters_AreInTheToolSignature()
    {
        Assert.That(Enum.GetNames<McpServerControlOperation>(),
            Is.SupersetOf(new[] { "LaunchTestInstance", "StopTestInstance", "ListTestInstances" }));

        var parameters = typeof(ServerControlTools).GetMethod(nameof(ServerControlTools.McpServerControlTool))!.GetParameters().Select(p => p.Name).ToList();
        Assert.That(parameters, Is.SupersetOf(new[] { "build", "toolset", "tools", "additionalTools", "pid" }));
        Assert.That(parameters, Has.None.AnyOf("mode", "includeTools", "toolsets"));
        Assert.That(parameters.Last(), Is.EqualTo("cancellationToken"), "CancellationToken stays last");
    }
}
