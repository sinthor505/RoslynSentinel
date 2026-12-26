// DTO-EXEMPT: test fixture class, not a DTO.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

[TestFixture]
// Q-7b (2026-11-22): the fixture runs in parallel with other fixtures; only the debounce/watcher tests below keep a method-level [NonParallelizable] (timing-sensitive real debounce, no shared static or path).
public class WorkspaceDebounceReloadTests
{
    // The tests drive the debounce-driven full-solution reload (OnDebounceTimerElapsed, 2A path) through a
    // real PersistentWorkspaceManager, so they cannot run in parallel.
    [Test]
    [NonParallelizable]
    public async Task DebounceReload_OpenThrows_RecordsFailureAndKeepsOldSolution()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var projectFile = FindFixtureProjectFile(manager, fixture);
        var before = manager.CurrentSolution;
        manager.OpenSolutionOverride = (ws, path, ct) => throw new IOException("boom");

        // A trailing XML comment after the root element keeps the project file well-formed.
        var originalContent = await File.ReadAllTextAsync(projectFile);
        await File.WriteAllTextAsync(projectFile, originalContent + "\n<!-- debounce reload failure -->\n");

        await WaitUntilAsync(() => manager.LoadTracking.ReloadFailure is not null, TimeSpan.FromSeconds(30));

        var failure = manager.LoadTracking.ReloadFailure;
        Assert.That(failure, Is.Not.Null, "the debounce reload did not record a failure within 30 s");
        Assert.That(failure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.ProjectFileChange));
        Assert.That(failure.OldWorkspaceKept, Is.True);
        Assert.That(failure.Attempts, Is.EqualTo(1));
        Assert.That(failure.Cause, Does.Contain("IOException"));
        Assert.That(failure.Cause, Does.Not.Contain(fixture.SolutionDirectory));
        Assert.That(manager.CurrentSolution, Is.SameAs(before));
    }

    [Test]
    [NonParallelizable]
    public async Task DebounceReload_SucceedsAfterFailure_ClearsFailureAndBumpsVersion()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var projectFile = FindFixtureProjectFile(manager, fixture);
        var projectCountBefore = manager.CurrentSolution!.Projects.Count();
        var before = manager.CurrentSolution;
        // Capture the default open seam so it can be restored exactly after the failing override.
        var defaultOpen = manager.OpenSolutionOverride;

        // First edit: the open fails, so a failure is recorded and the old solution is kept.
        manager.OpenSolutionOverride = (ws, path, ct) => throw new IOException("boom");
        var originalContent = await File.ReadAllTextAsync(projectFile);
        await File.WriteAllTextAsync(projectFile, originalContent + "\n<!-- debounce reload failure -->\n");
        await WaitUntilAsync(() => manager.LoadTracking.ReloadFailure is not null, TimeSpan.FromSeconds(30));
        Assert.That(manager.LoadTracking.ReloadFailure, Is.Not.Null, "the debounce reload did not record a failure within 30 s");

        // Restore the default open, then edit again: the next debounce reload must succeed and clear the failure.
        var versionBeforeRetry = manager.WorkspaceVersion;
        manager.OpenSolutionOverride = defaultOpen;
        var failedContent = await File.ReadAllTextAsync(projectFile);
        await File.WriteAllTextAsync(projectFile, failedContent + "\n<!-- debounce reload success -->\n");
        await WaitUntilAsync(() => manager.LoadTracking.ReloadFailure is null, TimeSpan.FromSeconds(30));

        Assert.That(manager.LoadTracking.ReloadFailure, Is.Null, "the successful debounce reload did not clear the failure within 30 s");
        Assert.That(manager.CurrentSolution, Is.Not.SameAs(before));
        Assert.That(manager.CurrentSolution!.Projects.Count(), Is.EqualTo(projectCountBefore));
        Assert.That(manager.WorkspaceVersion, Is.GreaterThan(versionBeforeRetry));
    }

    [Test]
    // Parallel since 2026-11-22 (plan_shorten_verification_loop Q-7b): no debounce wait, static, path or env var; restore [NonParallelizable] if it flakes only in full/parallel runs.
    public async Task ReloadFromDisk_OpenThrows_RecordsPostWriteReloadAndKeepsOldSolution()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var before = manager.CurrentSolution;
        var versionBefore = manager.WorkspaceVersion;
        manager.OpenSolutionOverride = (ws, path, ct) => throw new IOException("boom");

        // The private post-write reload is invoked directly; it is not reachable through a public mutation seam.
        await InvokeReloadFromDiskAsync(manager);

        var failure = manager.LoadTracking.ReloadFailure;
        Assert.That(failure, Is.Not.Null, "the post-write reload did not record a failure");
        Assert.That(failure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.PostWriteReload));
        Assert.That(failure.OldWorkspaceKept, Is.True);
        Assert.That(failure.Attempts, Is.EqualTo(1));
        Assert.That(failure.Cause, Does.Contain("IOException"));
        Assert.That(manager.CurrentSolution, Is.SameAs(before));
        Assert.That(manager.WorkspaceVersion, Is.EqualTo(versionBefore));
    }

    [Test]
    // Parallel since 2026-11-22 (plan_shorten_verification_loop Q-7b): no debounce wait, static, path or env var; restore [NonParallelizable] if it flakes only in full/parallel runs.
    public async Task ReloadFromDisk_SucceedsAfterFailure_ClearsFailureAndBumpsVersion()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var before = manager.CurrentSolution;
        var projectCountBefore = before!.Projects.Count();
        // Capture the default open seam so it can be restored exactly after the failing override.
        var defaultOpen = manager.OpenSolutionOverride;

        manager.OpenSolutionOverride = (ws, path, ct) => throw new IOException("boom");
        await InvokeReloadFromDiskAsync(manager);
        Assert.That(manager.LoadTracking.ReloadFailure, Is.Not.Null, "the first post-write reload did not record a failure");

        var versionBeforeRetry = manager.WorkspaceVersion;
        manager.OpenSolutionOverride = defaultOpen;
        await InvokeReloadFromDiskAsync(manager);

        Assert.That(manager.LoadTracking.ReloadFailure, Is.Null, "the successful post-write reload did not clear the failure");
        Assert.That(manager.CurrentSolution, Is.Not.SameAs(before));
        Assert.That(manager.CurrentSolution!.Projects.Count(), Is.EqualTo(projectCountBefore));
        Assert.That(manager.WorkspaceVersion, Is.GreaterThan(versionBeforeRetry));
    }

    [Test]
    [NonParallelizable]
    public async Task ReloadFromDisk_ProjectLoadFails_RevertingTheProjectFileIsSeenAsAChange()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var projectFile = FindFixtureProjectFile(manager, fixture);
        var original = await File.ReadAllTextAsync(projectFile);
        // Long retry delay: only the post-write reload below may re-baseline, not the debounce handler's final failure.
        manager.DebounceRetryDelayMs = 600_000;
        manager.OpenSolutionOverride = (ws, path, ct) => throw new ProjectLoadFailedException("boom");
        await File.WriteAllTextAsync(projectFile, original + "\n<!-- broken -->\n");

        await InvokeReloadFromDiskAsync(manager);
        manager.Drift.ClearExternalFileChanges();
        await File.WriteAllTextAsync(projectFile, original);
        manager.RaiseFileSystemEventForTest(new FileSystemEventArgs(WatcherChangeTypes.Changed, Path.GetDirectoryName(projectFile)!, Path.GetFileName(projectFile)));

        Assert.That(manager.Drift.GetExternalFileChanges(), Does.Contain(projectFile).IgnoreCase);
    }

    [Test]
    [NonParallelizable]
    public async Task PostWriteFoldFails_QueuesReload_NextWriteSucceedsWithoutLoadSolution()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var path = FindFixtureCsFile(manager, fixture);
        var original = await File.ReadAllTextAsync(path);
        var foldCalls = 0;
        manager.PostWriteFoldOverride = (scope, files, ct) =>
        {
            if (Interlocked.Increment(ref foldCalls) == 1)
            {
                throw new IOException("fold boom");
            }
            return manager.ApplyInMemoryDocumentUpdatesAsync(scope, files, ct);
        };

        var firstText = original + "\n// fold failure test\n";
        var first = await manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(path)] = firstText });
        Assert.That(first.WorkspaceInSync, Is.False, "a failed post-write fold must leave the workspace out of sync");

        // The queued reload swaps in a fresh workspace from disk, which clears the PostWriteSync latch without LoadSolution.
        await WaitUntilAsync(() => manager.LoadTracking.ReloadFailure is null, TimeSpan.FromSeconds(60));
        Assert.That(manager.LoadTracking.ReloadFailure, Is.Null, "the queued post-write reload did not clear the fold-failure latch");

        var second = await manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(path)] = firstText + "// second\n" });
        Assert.That(second.Summary, Does.Not.StartWith("Refused"), second.Summary);
        Assert.That(second.WorkspaceInSync, Is.True);
        Assert.That(foldCalls, Is.EqualTo(2));
    }

    [Test]
    [NonParallelizable]
    public async Task PostWriteFoldFails_ReloadAlsoFails_LatchStaysAndNextWriteIsRefused()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var path = FindFixtureCsFile(manager, fixture);
        var original = await File.ReadAllTextAsync(path);
        var foldCalls = 0;
        manager.PostWriteFoldOverride = (scope, files, ct) =>
        {
            if (Interlocked.Increment(ref foldCalls) == 1)
            {
                throw new IOException("fold boom");
            }
            return manager.ApplyInMemoryDocumentUpdatesAsync(scope, files, ct);
        };
        manager.OpenSolutionOverride = (ws, p, ct) => throw new IOException("boom");

        var first = await manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(path)] = original + "\n// fold failure test\n" });
        Assert.That(first.WorkspaceInSync, Is.False, "a failed post-write fold must leave the workspace out of sync");

        // The queued reload also fails: the latch moves to PostWriteReload, the old workspace is kept, and it stays set.
        await WaitUntilAsync(() => manager.LoadTracking.ReloadFailure is { Trigger: WorkspaceReloadTriggerKind.PostWriteReload }, TimeSpan.FromSeconds(60));
        Assert.That(manager.LoadTracking.ReloadFailure, Is.Not.Null, "the failed queued reload did not record a failure");
        Assert.That(manager.LoadTracking.ReloadFailure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.PostWriteReload));
        Assert.That(manager.LoadTracking.ReloadFailure.OldWorkspaceKept, Is.True);

        var second = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(path)] = original + "\n// fold failure test\n// second\n" }));
        Assert.That(second.ErrorCode, Is.EqualTo(FailureCode.WorkspaceStale));
        Assert.That(second.Failure.RefusalCode, Is.EqualTo(FailureCode.WorkspaceStale));
        Assert.That(foldCalls, Is.EqualTo(1));
    }

    [Test]
    [NonParallelizable]
    public async Task DebounceReload_FailsOnceThenSucceeds_RetriesWithoutRecordingFailure()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var projectFile = FindFixtureProjectFile(manager, fixture);
        var projectCountBefore = manager.CurrentSolution!.Projects.Count();
        var before = manager.CurrentSolution;
        // Capture the default open seam so the retry can delegate to the real open path.
        var defaultOpen = manager.OpenSolutionOverride;
        var openCalls = 0;
        manager.DebounceRetryDelayMs = 200;
        manager.OpenSolutionOverride = (ws, path, ct) =>
        {
            if (Interlocked.Increment(ref openCalls) == 1)
            {
                throw new IOException("boom");
            }
            return defaultOpen!(ws, path, ct);
        };

        var originalContent = await File.ReadAllTextAsync(projectFile);
        await File.WriteAllTextAsync(projectFile, originalContent + "\n<!-- debounce reload retry -->\n");

        // Sample ReloadFailure on every poll: a failure must never be visible while the retry is pending.
        var failureSeen = false;
        await WaitUntilAsync(() =>
        {
            failureSeen |= manager.LoadTracking.ReloadFailure is not null;
            return !ReferenceEquals(manager.CurrentSolution, before);
        }, TimeSpan.FromSeconds(20));

        Assert.That(manager.CurrentSolution, Is.Not.SameAs(before), "the retried debounce reload did not swap in a new solution within 20 s");
        Assert.That(failureSeen, Is.False, "ReloadFailure was recorded even though the retry succeeded");
        Assert.That(manager.LoadTracking.ReloadFailure, Is.Null);
        Assert.That(Volatile.Read(ref openCalls), Is.GreaterThanOrEqualTo(2));
        Assert.That(manager.CurrentSolution!.Projects.Count(), Is.EqualTo(projectCountBefore));
    }

    [Test]
    [NonParallelizable]
    public async Task DebounceReload_FailsTwice_RecordsFailureOnlyAfterRetry()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var projectFile = FindFixtureProjectFile(manager, fixture);
        var before = manager.CurrentSolution;
        var openCalls = 0;
        manager.DebounceRetryDelayMs = 200;
        manager.OpenSolutionOverride = (ws, path, ct) =>
        {
            Interlocked.Increment(ref openCalls);
            throw new IOException("boom");
        };

        var originalContent = await File.ReadAllTextAsync(projectFile);
        await File.WriteAllTextAsync(projectFile, originalContent + "\n<!-- debounce reload double failure -->\n");
        await WaitUntilAsync(() => manager.LoadTracking.ReloadFailure is not null, TimeSpan.FromSeconds(20));

        var failure = manager.LoadTracking.ReloadFailure;
        Assert.That(failure, Is.Not.Null, "the retried debounce reload did not record a failure within 20 s");
        // >= because file-watcher events can add an extra debounce run.
        Assert.That(Volatile.Read(ref openCalls), Is.GreaterThanOrEqualTo(2));
        Assert.That(failure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.ProjectFileChange));
        Assert.That(failure.Attempts, Is.EqualTo(1));
        Assert.That(failure.OldWorkspaceKept, Is.True);
        Assert.That(manager.CurrentSolution, Is.SameAs(before));
    }

    [Test]
    [NonParallelizable]
    public async Task WatcherError_NextDebounce_RecordsWatcherErrorTrigger()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var before = manager.CurrentSolution;
        var openCalls = 0;
        manager.DebounceRetryDelayMs = 200;
        manager.OpenSolutionOverride = (ws, path, ct) =>
        {
            Interlocked.Increment(ref openCalls);
            throw new IOException("boom");
        };

        // The watcher error arms the real 500 ms debounce timer; the retry keeps the errored flag, so the failure is a WatcherError.
        manager.RaiseWatcherErrorForTest(new IOException("watcher fault"));
        await WaitUntilAsync(() => manager.LoadTracking.ReloadFailure is not null, TimeSpan.FromSeconds(20));

        var failure = manager.LoadTracking.ReloadFailure;
        Assert.That(failure, Is.Not.Null, "the watcher-error debounce did not record a failure within 20 s");
        Assert.That(failure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.WatcherError));
        Assert.That(Volatile.Read(ref openCalls), Is.GreaterThanOrEqualTo(2));
        Assert.That(manager.CurrentSolution, Is.SameAs(before));
    }

    private static Task InvokeReloadFromDiskAsync(PersistentWorkspaceManager manager)
        => manager.ReloadCoordinatorForTest.ReloadWorkspaceFromDiskAsync(CancellationToken.None);

    private static string FindFixtureProjectFile(PersistentWorkspaceManager manager, TestSolutionFixture fixture)
        => manager.CurrentSolution!.Projects
            .Select(p => p.FilePath)
            .First(f => f is not null && File.Exists(f) && f.StartsWith(fixture.SolutionDirectory, StringComparison.OrdinalIgnoreCase))!;

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }
    }

    private static string FindFixtureCsFile(PersistentWorkspaceManager manager, TestSolutionFixture fixture)
    => manager.CurrentSolution!.Projects
        .SelectMany(p => p.Documents)
        .Select(d => d.FilePath)
        .First(f => f is not null && f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && File.Exists(f) && f.StartsWith(fixture.SolutionDirectory, StringComparison.OrdinalIgnoreCase))!;

    [Test]
    // Parallel since 2026-11-22 (plan_shorten_verification_loop Q-7b): no debounce wait, static, path or env var; restore [NonParallelizable] if it flakes only in full/parallel runs.
    public async Task ApplyProposedChanges_PathInBothChangesAndDeletePaths_RefusedAsInvalidArgumentAndNothingWritten()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var path = FindFixtureCsFile(manager, fixture);
        var original = await File.ReadAllTextAsync(path);
        var target = new FilePathWrapper(path);

        var refused = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
            new Dictionary<FilePathWrapper, string> { [target] = original + "\n// overlap test\n" },
            deletePaths: [target]));

        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(refused.Failure.RefusalCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(await File.ReadAllTextAsync(path), Is.EqualTo(original));
    }

    [Test]
    [NonParallelizable]
    public async Task DebounceReload_AddsOutOfTreeProject_WatchesAndBaselinesIt()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);
        var projectFile = FindFixtureProjectFile(manager, fixture);

        await AssertReloadCoversOutOfTreeProjectAsync(manager, async () =>
        {
            // Queued by hand: nothing is written, so no real watcher event can start a second reload.
            manager.AddPendingChangeForTest(projectFile);
            await manager.RunDebounceElapsedForTestAsync();
        });
    }

    [Test]
    [NonParallelizable]
    public async Task ReloadFromDisk_AddsOutOfTreeProject_WatchesAndBaselinesIt()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        await AssertReloadCoversOutOfTreeProjectAsync(manager, () => InvokeReloadFromDiskAsync(manager));
    }

    [Test]
    [NonParallelizable]
    public async Task ReloadFromDisk_ProjectFileEditedAfterOpen_BaselineKeepsTheOpenedContent()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        var projectFile = FindFixtureProjectFile(manager, fixture);
        var opened = await File.ReadAllTextAsync(projectFile);
        var defaultOpen = manager.OpenSolutionOverride;
        var openCalls = 0;
        // A debounce run started by the real watcher event must not reload (and re-baseline) behind the assert.
        manager.DebounceRetryDelayMs = 600_000;
        manager.OpenSolutionOverride = async (ws, path, ct) =>
        {
            if (Interlocked.Increment(ref openCalls) > 1)
            {
                throw new IOException("only the first open succeeds");
            }

            var solution = await defaultOpen(ws, path, ct);
            // The edit lands after MSBuild read the project and before the swap records the hashes.
            await File.WriteAllTextAsync(projectFile, opened + "\n<!-- edited during reload -->\n", ct);
            return solution;
        };

        await InvokeReloadFromDiskAsync(manager);

        Assert.That(manager.FileBaselineForTest.TryGetHash(new FilePathWrapper(projectFile), out var baseline), Is.True);
        Assert.That(baseline, Is.EqualTo(WorkspaceFileContent.ComputeContentHash(opened)),
            "the baseline must describe the content the loaded solution was built from, or the newer edit is never seen as drift");
    }

    // Makes the next open return the real solution plus one project outside the solution directory, runs the reload, and
    // asserts that project is covered like one found by an explicit load.
    private static async Task AssertReloadCoversOutOfTreeProjectAsync(PersistentWorkspaceManager manager, Func<Task> reload)
    {
        var outside = Path.Combine(Path.GetTempPath(), $"WsOutOfTree_{Guid.NewGuid()}");
        Directory.CreateDirectory(outside);
        try
        {
            var outsideProject = Path.Combine(outside, "Outside.csproj");
            var outsideFile = Path.Combine(outside, "Outside.cs");
            const string source = "public class Outside { }";
            await File.WriteAllTextAsync(outsideProject, "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
            await File.WriteAllTextAsync(outsideFile, source);

            var defaultOpen = manager.OpenSolutionOverride;
            manager.OpenSolutionOverride = async (ws, path, ct) =>
            {
                var solution = await defaultOpen(ws, path, ct);
                var projectId = ProjectId.CreateNewId();
                return solution
                    .AddProject(ProjectInfo.Create(projectId, VersionStamp.Default, "Outside", "Outside", LanguageNames.CSharp)
                        .WithFilePath(outsideProject))
                    .AddDocument(DocumentId.CreateNewId(projectId), "Outside.cs", SourceText.From(source), filePath: outsideFile);
            };

            await reload();

            Assert.That(manager.CurrentSolution!.Projects.Select(p => p.Name), Does.Contain("Outside"), "precondition: the reload swapped in the new project");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(manager.WatchedRootsForTest, Does.Contain(outside).IgnoreCase);
                Assert.That(manager.FileBaselineForTest.TryGetHash(new FilePathWrapper(outsideFile), out _), Is.True, "the new document has no content baseline");
            }

            manager.OpenSolutionOverride = defaultOpen;
            await reload();

            Assert.That(manager.WatchedRootsForTest, Does.Not.Contain(outside).IgnoreCase, "a reload without the project stops watching its directory");
        }
        finally
        {
            manager.Dispose();
            Directory.Delete(outside, true);
        }
    }
}
