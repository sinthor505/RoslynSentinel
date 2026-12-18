// Regression tests for LoadSolutionTool while a solution load is already running (plan Step A5, after A4).
//
// Timing assumption: a real solution load takes seconds (MSBuild opens the fixture solution). The
// mid-load tests start LoadSolutionAsync unawaited and then call the tool while that load is still
// running, so the tool sees SolutionLoadStatus.Loading and waits for it. This holds in practice
// because the load has not finished by the time the synchronous part of the tool call has run;
// LoadSolutionAsync registers the load (BeginLoadTracking) synchronously, so Loading is already set when
// it returns its task, and each test asserts that before the tool call (a load that finished first fails
// with an explicit message instead of passing as a non-mid-load run).
// The tool's wait is its timeoutSeconds (default 30 s), while the test manager's own load timeout is
// 120 s because full/parallel runs contend on MSBuild; the mid-load calls therefore pass timeoutSeconds
// 120 so a slow load is waited for instead of reported as a wait timeout (the flake cause).
// The timeoutSeconds out-of-range cases are deterministic: validation runs before any load starts.
// No test here uses timeoutSeconds 1 against a real load, because whether that load finishes
// within one second is not deterministic.

using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class LoadSolutionWaitTests
{
    [Test]
    public async Task LoadSolution_WhileSameSolutionLoading_WaitsThenReportsAlreadyLoaded()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        var tool = CreateService(workspaceManager);

        var load = workspaceManager.LoadSolutionAsync(fixture.SolutionPath);
        Assert.That(workspaceManager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loading), "load finished before the mid-load call");
        var toolCall = TestCall.Run(() => tool.LoadSolution(new ToolCallReason("waits for a load already running"), fixture.SolutionPath, timeoutSeconds: 120));
        await load;
        var loadedAt = workspaceManager.LoadState.LastLoadedUtc;
        var result = await toolCall;

        Assert.That(result.IsError, Is.False, "the call must wait for the running load and succeed");
        Assert.That(((LoadSolutionResult)result.SuccessData!).Message, Does.Contain("already loaded"));
        Assert.That(workspaceManager.LoadState.LastLoadedUtc, Is.EqualTo(loadedAt), "the same-path call must not start a second load");
    }

    [Test]
    public async Task LoadSolution_ForceReloadMidLoad_WaitsThenReloads()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        var tool = CreateService(workspaceManager);

        var load = workspaceManager.LoadSolutionAsync(fixture.SolutionPath);
        Assert.That(workspaceManager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loading), "load finished before the mid-load call");
        var toolCall = TestCall.Run(() => tool.LoadSolution(new ToolCallReason("forces a reload after a load already running"), fixture.SolutionPath, forceReload: true, timeoutSeconds: 120));
        await load;
        var firstLoadedAt = workspaceManager.LoadState.LastLoadedUtc;
        var result = await toolCall;

        Assert.That(result.IsError, Is.False, "the forced call must wait for the running load and then reload it");
        Assert.That(((LoadSolutionResult)result.SuccessData!).Message, Does.Contain("reloaded"));
        Assert.That(firstLoadedAt, Is.Not.Null);
        Assert.That(workspaceManager.LoadState.LastLoadedUtc, Is.Not.Null);
        Assert.That(workspaceManager.LoadState.LastLoadedUtc, Is.GreaterThan(firstLoadedAt), "the forced reload must produce a later load timestamp");
    }

    [TestCase(0)]
    [TestCase(3601)]
    public async Task LoadSolution_TimeoutSecondsOutOfRange_ReturnsInvalidArgumentNamingTheRange(int timeoutSeconds)
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var tool = CreateService(workspaceManager);

        var result = await TestCall.Run(() => tool.LoadSolution(new ToolCallReason("checks timeoutSeconds range"), "fake.sln", timeoutSeconds: timeoutSeconds));

        Assert.That(result.IsError, Is.True, "an out-of-range timeoutSeconds must be refused");
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("timeoutSeconds").And.Contain("1 and 3600"));
    }

    private static WorkspaceProjectManagementService CreateService(IWorkspaceManager workspaceManager)
    {
        var provider = Support.Basic.TestTools.ToolContainer(workspaceManager);
        return new WorkspaceProjectManagementService(
            workspaceManager, provider.GetRequiredService<StructuralRefinementEngine>(), NullLogger<WorkspaceProjectManagementService>.Instance, provider.GetRequiredService<SolutionStructureEngine>(), backgroundReloadSource: workspaceManager as IBackgroundReloadSource, editAttributionLedgerProvider: workspaceManager as IEditAttributionLedgerProvider);
    }
}
