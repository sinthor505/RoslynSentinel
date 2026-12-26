// Covers the sticky workspace reload failure record and its exposure on McpServerStatus (workspaceStale,
// reloadFailure, lastLoadFailure). Tests of the manager's own load/reload recording use the real manager; the
// pure McpServerStatus projection tests use the fake's settable ReloadFailure (RecordReloadFailure itself is
// covered by RoslynSentinel.Tests/WorkspaceReloadFailureTests).

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Server.Advanced.Lifecycle;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class WorkspaceReloadFailureStatusTests
{
    private const string MissingSolutionFileName = "Missing.sln";

    private TestSolutionFixture _fixture = null!;
    private PersistentWorkspaceManager? _realManager;

    // Built only by the tests that need the real manager; NUnit reuses the fixture instance, so TearDown resets it.
    private PersistentWorkspaceManager Manager =>
        _realManager ??= Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);

    [OneTimeSetUp]
    public void OneTimeSetUp() => _fixture = new TestSolutionFixture();

    [OneTimeTearDown]
    public void OneTimeTearDown() => _fixture.Dispose();

    [TearDown]
    public void TearDown()
    {
        _realManager?.Dispose();
        _realManager = null;
    }

    private static string MissingSolutionPath() =>
        Path.Combine(Path.GetTempPath(), "does-not-exist", MissingSolutionFileName);

    private static McpServerStatusResult StatusFor(IWorkspaceManager manager)
    {
        var tools = new ServerStatusTools(
            manager,
            new ActiveToolSurface(new HashSet<string>()),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            reloadFailureProvider: manager.LoadTracking);

        var result = (SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason");
        return result.SuccessData!;
    }

    [Test]
    public async Task LoadSolutionAsync_MissingAbsolutePath_RecordsExplicitLoadFailureWithoutPaths()
    {
        var thrown = await Assert.CatchAsync(async () => await Manager.LoadSolutionAsync(MissingSolutionPath()));

        Assert.That(thrown, Is.Not.Null, "a missing solution must surface as a load failure");
        var failure = Manager.LoadTracking.ReloadFailure;
        Assert.That(failure, Is.Not.Null, "the failed explicit load must be recorded");
        Assert.That(failure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.ExplicitLoad));
        Assert.That(failure.TriggerFile, Is.EqualTo(MissingSolutionFileName));
        Assert.That(failure.Attempts, Is.EqualTo(1));
        Assert.That(failure.OldWorkspaceKept, Is.False);
        // Bare directory names in .NET messages are not absolute paths; the sanitizer strips rooted paths only.
        Assert.That(failure.Cause, Is.Not.Null.And.Not.Empty);
        Assert.That(failure.Cause, Does.Not.Contain(Path.GetTempPath()), "the cause must not carry the directory path");

        var lastLoadFailure = Manager.LoadState.LastLoadFailure;
        Assert.That(lastLoadFailure, Is.Not.Null.And.Not.Empty);
        Assert.That(lastLoadFailure, Does.Not.Contain(Path.GetTempPath()), "LastLoadFailure must not carry the directory path");
    }

    [Test]
    public async Task LoadSolutionAsync_StartupTriggerMissingPath_RecordsStartupLoadFailure()
    {
        var thrown = await Assert.CatchAsync(async () => await Manager.LoadSolutionAsync(MissingSolutionPath(), null, SolutionLoadWait.DefaultTimeout, WorkspaceReloadTriggerKind.StartupLoad));

        Assert.That(thrown, Is.Not.Null, "a missing solution must surface as a load failure");
        var failure = Manager.LoadTracking.ReloadFailure;
        Assert.That(failure, Is.Not.Null, "the failed startup load must be recorded");
        Assert.That(failure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.StartupLoad));
        Assert.That(failure.TriggerFile, Is.EqualTo(MissingSolutionFileName));
    }

    [Test]
    public async Task LoadSolutionAsync_StartAfterPending_ReportsLoadingAndWaits()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var load = Manager.LoadSolutionAsync(MissingSolutionPath(), null, SolutionLoadWait.DefaultTimeout, WorkspaceReloadTriggerKind.StartupLoad, gate.Task, default);

        Assert.That(Manager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loading), "a pending startup load must register as Loading at once");
        Assert.That(load.IsCompleted, Is.False, "the load must not do its work before startAfter completes");
        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Null, "nothing may be recorded before the load runs");

        gate.SetResult();
        var thrown = await Assert.CatchAsync(async () => await load);

        Assert.That(thrown, Is.Not.Null, "a missing solution must surface as a load failure");
        var failure = Manager.LoadTracking.ReloadFailure;
        Assert.That(failure, Is.Not.Null, "the failed startup load must be recorded");
        Assert.That(failure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.StartupLoad));
        Assert.That(failure.TriggerFile, Is.EqualTo(MissingSolutionFileName));
    }

    [Test]
    public async Task LoadSolutionAsync_GoodLoadAfterFailedLoad_ClearsReloadFailure()
    {
        await Assert.CatchAsync(async () => await Manager.LoadSolutionAsync(MissingSolutionPath()));
        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Not.Null, "precondition: the bad load must record a failure");

        await Manager.LoadSolutionAsync(_fixture.SolutionPath);

        Assert.That(Manager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loaded));
        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Null, "a full successful load clears the sticky failure");
    }

    [Test]
    public void McpServerStatus_NoFailure_ReportsNotStaleAndNoReloadFailure()
    {
        using var manager = FakeWorkspaceManager.ReadWrite();

        var status = StatusFor(manager);

        Assert.That(status.WorkspaceStale, Is.False);
        Assert.That(status.ReloadFailure, Is.Null);
    }

    [Test]
    public void McpServerStatus_AfterRecordedReloadFailure_ReportsStaleAndTheManagerRecord()
    {
        using var manager = FakeWorkspaceManager.ReadWrite();
        manager.ReloadFailure = new WorkspaceReloadFailure(
            WorkspaceReloadTriggerKind.PostWriteReload, "X.sln", DateTime.UtcNow, 1, true, "InvalidOperationException: boom");

        var status = StatusFor(manager);

        Assert.That(status.WorkspaceStale, Is.True);
        Assert.That(status.ReloadFailure, Is.EqualTo(manager.ReloadFailure));
        Assert.That(status.ReloadFailure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.PostWriteReload));
        Assert.That(status.ReloadFailure.TriggerFile, Is.EqualTo("X.sln"));
        Assert.That(status.ReloadFailure.Cause, Is.EqualTo("InvalidOperationException: boom"));
    }

    [Test]
    public async Task McpServerStatus_AfterBadPathLoad_ReportsLastLoadFailureWithoutAbsoluteDirectory()
    {
        await Assert.CatchAsync(async () => await Manager.LoadSolutionAsync(MissingSolutionPath()));

        var status = StatusFor(Manager);

        Assert.That(status.LastLoadFailure, Is.Not.Null.And.Not.Empty);
        Assert.That(status.LastLoadFailure, Does.Not.Contain(Path.GetTempPath()), "the status must not expose the absolute directory");
    }

    [Test]
    public async Task LoadSolutionAsync_ReloadOpenThrows_KeepsPreviousSolutionAndRecordsFailure()
    {
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);
        var before = Manager.CurrentSolution;
        var versionBefore = Manager.WorkspaceVersion;
        Manager.OpenSolutionOverride = (ws, path, ct) => throw new IOException("boom");

        var refused = await Assert.ThrowsAsync<SolutionLoadFailedException>(async () => await Manager.LoadSolutionAsync(_fixture.SolutionPath));
        Assert.That(refused!.ErrorCode, Is.EqualTo(FailureCode.LoadFailed));

        Assert.That(ReferenceEquals(Manager.CurrentSolution, before), Is.True, "a failed reload must keep the previous solution instance");
        Assert.That(Manager.WorkspaceVersion, Is.EqualTo(versionBefore), "a failed reload must not bump the workspace version");
        var failure = Manager.LoadTracking.ReloadFailure;
        Assert.That(failure, Is.Not.Null, "the failed reload must be recorded");
        Assert.That(failure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.ExplicitLoad));
        Assert.That(failure.OldWorkspaceKept, Is.True);
        Assert.That(failure.Cause, Does.Contain("IOException"));
        Assert.That(Manager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loaded), "the previous solution is still loaded");
    }

    [Test]
    public async Task LoadSolutionAsync_ReloadSucceedsAfterFailedReload_ClearsFailureAndSwapsSolution()
    {
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);
        var before = Manager.CurrentSolution;
        var projectCountBefore = before!.Projects.Count();
        // Capture the default open seam so it can be restored exactly after the failing override.
        var defaultOpen = Manager.OpenSolutionOverride;
        Manager.OpenSolutionOverride = (ws, path, ct) => throw new IOException("boom");
        await Assert.ThrowsAsync<SolutionLoadFailedException>(async () => await Manager.LoadSolutionAsync(_fixture.SolutionPath));
        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Not.Null, "precondition: the failed reload must be recorded");

        var versionBeforeRetry = Manager.WorkspaceVersion;
        Manager.OpenSolutionOverride = defaultOpen;
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);

        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Null, "a successful reload clears the sticky failure");
        Assert.That(Manager.CurrentSolution, Is.Not.SameAs(before), "a successful reload swaps in a new solution instance");
        Assert.That(Manager.CurrentSolution!.Projects.Count(), Is.EqualTo(projectCountBefore));
        Assert.That(Manager.WorkspaceVersion, Is.GreaterThan(versionBeforeRetry));
    }

    [Test]
    public async Task GetWorkspaceStatus_FoldOfFileA_DoesNotHideStaleFileB()
    {
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);
        var paths = Manager.CurrentSolution!.Projects.SelectMany(p => p.Documents)
            .Select(d => d.FilePath)
            .Where(p => p != null && p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && File.Exists(p))
            .Distinct()
            .Take(2)
            .ToList();
        Assert.That(paths.Count, Is.EqualTo(2));
        var fileA = paths[0]!;
        var fileB = paths[1]!;

        await Task.Delay(150);
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(fileA, now);
        File.SetLastWriteTimeUtc(fileB, now);
        await Task.Delay(150);

        await Manager.ApplyDocumentUpdatesForTestAsync(new List<string> { fileA }, CancellationToken.None);

        var status = Manager.Status.GetWorkspaceStatus();
        Assert.That(status.StaleDocumentCount, Is.EqualTo(1));
        Assert.That(status.SampleStaleFiles, Does.Contain(fileB));
        Assert.That(status.SampleStaleFiles, Does.Not.Contain(fileA));
        Assert.That(status.RequiresReload, Is.True);
    }

    [Test]
    public async Task GetWorkspaceStatus_AfterSuccessfulReload_ClearsStaleCount()
    {
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);
        var fileB = Manager.CurrentSolution!.Projects.SelectMany(p => p.Documents)
            .Select(d => d.FilePath)
            .First(p => p != null && p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && File.Exists(p))!;

        await Task.Delay(150);
        File.SetLastWriteTimeUtc(fileB, DateTime.UtcNow);
        Assert.That(Manager.Status.GetWorkspaceStatus().StaleDocumentCount, Is.GreaterThanOrEqualTo(1));
        await Task.Delay(150);

        await Manager.LoadSolutionAsync(_fixture.SolutionPath);

        Assert.That(Manager.Status.GetWorkspaceStatus().StaleDocumentCount, Is.EqualTo(0));
    }

    // The startup load's startAfter holds the restore, which may take longer than the load timeout.
    [Test]
    public async Task LoadSolutionAsync_StartAfterOutlastsTheTimeout_StillRunsTheLoad()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromSeconds(2);
        var load = Manager.LoadSolutionAsync(MissingSolutionPath(), null, timeout, WorkspaceReloadTriggerKind.StartupLoad, gate.Task, default);

        await Task.Delay(timeout * 2);
        Assert.That(load.IsCompleted, Is.False, "the wait for startAfter must not count against the load timeout");

        gate.SetResult();
        var thrown = await Assert.CatchAsync(async () => await load);
        Assert.That(thrown, Is.Not.InstanceOf<OperationCanceledException>(), "the load must run and fail on the missing file, not on the timeout");
    }
}
