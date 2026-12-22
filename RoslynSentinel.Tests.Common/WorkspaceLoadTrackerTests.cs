using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// WorkspaceLoadTracker contract: Begin/EndLoadTracking count pending loads and publish the terminal status (Loading while
// any load is pending, then the last outcome). WaitForLoadAsync completes when the pending count returns to zero. A
// background reload is a tracked load and is flagged while it runs. The reload failure and the fold sets are sticky:
// ClearReloadFailure clears them all; NoteFileFolded clears the failure only when it is the unfolded-file failure. Fold sets
// are keyed by FilePathWrapper, so separator spellings of one path are one entry. The tests observe the tracker only
// through its typed members.
[TestFixture]
public class WorkspaceLoadTrackerTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);
    private const int ParallelAttempts = 200;
    private const int SpinLimit = 100_000;

    private static WorkspaceKernel NewKernel() => new(NullLogger<WorkspaceKernel>.Instance);

    [Test]
    public void BeginEnd_UpdatesLoadStateAndStatus()
    {
        using var kernel = NewKernel();
        var tracker = new WorkspaceLoadTracker(kernel);
        Assert.That(tracker.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.NotLoaded));
        Assert.That(tracker.LoadState.LoadInProgress, Is.False);

        tracker.BeginLoadTracking();
        Assert.That(tracker.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loading));
        Assert.That(tracker.LoadState.LoadInProgress, Is.True);

        tracker.EndLoadTracking(SolutionLoadStatus.Loaded, null);
        Assert.That(tracker.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loaded));
        Assert.That(tracker.LoadState.LoadInProgress, Is.False);
    }

    [Test]
    public async Task WaitForLoad_CompletesWhenTrackingEnds()
    {
        using var kernel = NewKernel();
        var tracker = new WorkspaceLoadTracker(kernel);
        tracker.BeginLoadTracking();

        var wait = tracker.WaitForLoadAsync(WaitLimit, CancellationToken.None);
        Assert.That(wait.IsCompleted, Is.False);

        tracker.EndLoadTracking(SolutionLoadStatus.Loaded, null);

        var finished = await Task.WhenAny(wait, Task.Delay(WaitLimit));
        Assert.That(finished, Is.SameAs(wait));
        Assert.That(await wait, Is.EqualTo(SolutionLoadStatus.Loaded));
    }

    [Test]
    public async Task BackgroundReload_CountsInProgressThenZero()
    {
        using var kernel = NewKernel();
        var tracker = new WorkspaceLoadTracker(kernel);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        tracker.RunTrackedBackgroundReload(async () =>
        {
            entered.TrySetResult();
            await release.Task;
        });

        await entered.Task.WaitAsync(WaitLimit);
        Assert.That(tracker.BackgroundReloadInProgress, Is.True);

        release.TrySetResult();
        await tracker.WaitForLoadAsync(WaitLimit, CancellationToken.None);

        // The load signal completes just before the in-progress count is lowered on the same background thread.
        for (var i = 0; i < SpinLimit && tracker.BackgroundReloadInProgress; i++)
        {
            Thread.Yield();
        }

        Assert.That(tracker.BackgroundReloadInProgress, Is.False);
    }

    [Test]
    public void RecordReloadFailure_ConcurrentCalls_CountsEveryAttempt()
    {
        using var kernel = NewKernel();
        var tracker = new WorkspaceLoadTracker(kernel);

        Parallel.For(0, ParallelAttempts, _ =>
            tracker.RecordReloadFailure(
                WorkspaceReloadTriggerKind.ExplicitLoad,
                @"C:\x\a.cs",
                new InvalidOperationException("boom"),
                oldWorkspaceKept: false));

        Assert.That(tracker.ReloadFailure?.Attempts, Is.EqualTo(ParallelAttempts));
    }

    [Test]
    public void ClearReloadFailure_AlsoClearsUnfoldedAndFoldRefused()
    {
        using var kernel = NewKernel();
        var tracker = new WorkspaceLoadTracker(kernel);
        tracker.MarkFoldRefused(PathKeys.Of(@"C:\x\a.cs"));
        tracker.RecordUnfoldedFile(@"C:\x\b.cs", new InvalidOperationException("read"));
        tracker.RecordReloadFailure(
            WorkspaceReloadTriggerKind.ProjectFileChange,
            @"C:\x\p.csproj",
            new InvalidOperationException("boom"),
            oldWorkspaceKept: true);
        Assert.That(tracker.HasUnfoldedFiles, Is.True);
        Assert.That(tracker.IsFoldRefused(PathKeys.Of(@"C:\x\a.cs")), Is.True);
        Assert.That(tracker.ReloadFailure, Is.Not.Null);

        tracker.ClearReloadFailure();

        Assert.That(tracker.HasUnfoldedFiles, Is.False);
        Assert.That(tracker.IsFoldRefused(PathKeys.Of(@"C:\x\a.cs")), Is.False);
        Assert.That(tracker.ReloadFailure, Is.Null);
    }

    [Test]
    public void NoteFileFolded_ClearsUnfolded_AndFailureOnlyWhenTriggerMatches()
    {
        // Folding the last unfolded file clears the failure that RecordUnfoldedFile wrote (trigger SourceFileChange).
        using (var kernel = NewKernel())
        {
            var tracker = new WorkspaceLoadTracker(kernel);
            tracker.RecordUnfoldedFile(@"C:\x\a.cs", new InvalidOperationException("read"));
            tracker.RecordUnfoldedFile(@"C:\x\b.cs", new InvalidOperationException("read"));

            tracker.NoteFileFolded(@"C:\x\a.cs");
            Assert.That(tracker.HasUnfoldedFiles, Is.True);
            Assert.That(tracker.ReloadFailure?.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.SourceFileChange));

            tracker.NoteFileFolded(@"C:\x\b.cs");
            Assert.That(tracker.HasUnfoldedFiles, Is.False);
            Assert.That(tracker.ReloadFailure, Is.Null);
        }

        // A later failure of another trigger stays when the last unfolded file is folded.
        using (var kernel = NewKernel())
        {
            var tracker = new WorkspaceLoadTracker(kernel);
            tracker.RecordUnfoldedFile(@"C:\x\a.cs", new InvalidOperationException("read"));
            tracker.RecordReloadFailure(
                WorkspaceReloadTriggerKind.ProjectFileChange,
                @"C:\x\p.csproj",
                new InvalidOperationException("boom"),
                oldWorkspaceKept: true);

            tracker.NoteFileFolded(@"C:\x\a.cs");

            Assert.That(tracker.HasUnfoldedFiles, Is.False);
            Assert.That(tracker.ReloadFailure?.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.ProjectFileChange));
        }
    }

    [Test]
    public void UnfoldedFile_RecordsReloadFailure()
    {
        using var kernel = NewKernel();
        var tracker = new WorkspaceLoadTracker(kernel);

        tracker.RecordUnfoldedFile(@"C:\x\a.cs", new InvalidOperationException("read"));

        Assert.That(tracker.HasUnfoldedFiles, Is.True);
        Assert.That(tracker.ReloadFailure?.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.SourceFileChange));
        Assert.That(tracker.ReloadFailure?.OldWorkspaceKept, Is.True);
        Assert.That(tracker.ReloadFailure?.Attempts, Is.EqualTo(1));
    }

    [Test]
    public void FoldSets_AreSeparatorInsensitive()
    {
        using var kernel = NewKernel();
        var tracker = new WorkspaceLoadTracker(kernel);

        tracker.MarkFoldRefused(PathKeys.Of("C:/x/Foo.cs"));

        Assert.That(tracker.IsFoldRefused(PathKeys.Of(@"C:\x\Foo.cs")), Is.True);
    }

    [Test]
    public async Task Tracker_AsLoadTrackingInterface_ExposesLeaseReloadFailureAndBackgroundReload()
    {
        using var kernel = NewKernel();
        var tracker = new WorkspaceLoadTracker(kernel);
        IWorkspaceLoadTracking loadTracking = tracker;

        Assert.That(loadTracking.Lease, Is.Not.Null);
        Assert.That(loadTracking.Lease, Is.SameAs(loadTracking.Lease));

        Assert.That(loadTracking.ReloadFailure, Is.Null);
        tracker.RecordReloadFailure(
            WorkspaceReloadTriggerKind.ExplicitLoad,
            @"C:\x\a.cs",
            new InvalidOperationException("boom"),
            oldWorkspaceKept: false);
        Assert.That(loadTracking.ReloadFailure?.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.ExplicitLoad));

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.That(loadTracking.BackgroundReloadInProgress, Is.False);

        tracker.RunTrackedBackgroundReload(async () =>
        {
            entered.TrySetResult();
            await release.Task;
        });

        await entered.Task.WaitAsync(WaitLimit);
        Assert.That(loadTracking.BackgroundReloadInProgress, Is.True);

        release.TrySetResult();
        await tracker.WaitForLoadAsync(WaitLimit, CancellationToken.None);

        // The load signal completes just before the in-progress count is lowered on the same background thread.
        for (var i = 0; i < SpinLimit && loadTracking.BackgroundReloadInProgress; i++)
        {
            Thread.Yield();
        }

        Assert.That(loadTracking.BackgroundReloadInProgress, Is.False);
    }

    [Test]
    public void SetReloadFailureForTest_RoundTripsAndNullClears()
    {
        using var kernel = NewKernel();
        var tracker = new WorkspaceLoadTracker(kernel);
        var failure = new WorkspaceReloadFailure(
            WorkspaceReloadTriggerKind.ExplicitLoad,
            null,
            DateTime.UtcNow,
            1,
            false,
            "cause");

        tracker.SetReloadFailureForTest(failure);
        Assert.That(tracker.ReloadFailure, Is.SameAs(failure));

        tracker.SetReloadFailureForTest(null);
        Assert.That(tracker.ReloadFailure, Is.Null);
    }
}
