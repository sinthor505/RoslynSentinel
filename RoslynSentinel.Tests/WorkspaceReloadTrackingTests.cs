using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests;

// Load-tracking tests for the post-write background reload (plan_multi_file_movefile_and_namespace_change_tool, Step 14).
// They use the REAL PersistentWorkspaceManager on purpose: the reload path (RunTrackedBackgroundReload ->
// ReloadWorkspaceFromDiskAsync -> TrySwapInLocked) and its status tracking are the behaviour under test, and a
// fake manager would skip exactly that. Only the MSBuild open is replaced, through the OpenSolutionOverride seam, and the
// reload's open is gated on a TaskCompletionSource so each test decides exactly when the reload finishes. No test sleeps
// and no test asserts elapsed time; the only Delay is an upper bound that fails a test which would otherwise hang.
[TestFixture]
public class WorkspaceReloadTrackingTests
{
    private const string OriginalCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>";
    private const string UpdatedCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";
    private static readonly TimeSpan WaitBound = TimeSpan.FromSeconds(30);

    private PersistentWorkspaceManager _manager = null!;
    private string _projectDir = null!;
    private string _csprojPath = null!;
    private TaskCompletionSource _gate = null!;
    private TaskCompletionSource _reloadEntered = null!;

    [SetUp]
    public void Setup()
    {
        _manager = (PersistentWorkspaceManager)Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        _projectDir = Path.Combine(Path.GetTempPath(), $"WsReloadTracking_{Guid.NewGuid()}");
        Directory.CreateDirectory(_projectDir);
        _csprojPath = Path.Combine(_projectDir, "TestProj.csproj");
        _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _reloadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Keeps the cross-process write lock file inside this test's temp directory, never the repo root.
        _manager.SetTestSolutionRoot(_projectDir);
    }

    [TearDown]
    public void TearDown()
    {
        // Open the gate first so a reload that is still parked cannot outlive the fixture.
        _gate.TrySetResult();
        _manager.Dispose();
        if (Directory.Exists(_projectDir))
        {
            Directory.Delete(_projectDir, true);
        }
    }

    [Test]
    public async Task CsprojWrite_StatusIsLoadingWhenTheApplyReturns_ThenLoaded()
    {
        await LoadFixtureSolutionAsync();
        ArmGatedReload(failReload: false);
        try
        {
            var result = await _manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [_csprojPath] = UpdatedCsproj });
            await _reloadEntered.Task.WaitAsync(WaitBound);

            Assert.That(result.NeedsFullReload, Is.True, "a .csproj in the write set must queue a full reload");
            Assert.That(_manager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loading),
                "the reload is tracked as a load while it is parked on the gate");

            _gate.TrySetResult();
            var status = await _manager.WaitForLoadAsync(WaitBound, CancellationToken.None);

            Assert.That(status, Is.EqualTo(SolutionLoadStatus.Loaded));
            Assert.That(_manager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loaded));
        }
        finally
        {
            _gate.TrySetResult();
        }
    }

    [Test]
    public async Task ReadDuringReload_WaitsAndReturnsTheSwappedSolution()
    {
        await LoadFixtureSolutionAsync();
        var preReload = _manager.CurrentSolution;
        ArmGatedReload(failReload: false);
        try
        {
            await _manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [_csprojPath] = UpdatedCsproj });
            await _reloadEntered.Task.WaitAsync(WaitBound);

            var read = _manager.GetCurrentSolutionAsync(CancellationToken.None);
            Assert.That(read.IsCompleted, Is.False,
                "a read while the reload is gated must wait for the load, not return the pre-reload solution");

            _gate.TrySetResult();
            var solution = await read;

            Assert.That(solution, Is.Not.SameAs(preReload), "the read must return the swapped-in solution");
            Assert.That(solution, Is.SameAs(_manager.CurrentSolution));
        }
        finally
        {
            _gate.TrySetResult();
        }
    }

    [Test]
    public async Task ReloadFailsWithOldWorkspaceKept_TerminalStatusLoaded_LastLoadFailureUnchanged()
    {
        await LoadFixtureSolutionAsync();

        // Prime a non-null LastLoadFailure with an explicit load that fails while the usable solution is kept.
        _manager.OpenSolutionOverride = (_, _, _) =>
            Task.FromException<Solution>(new InvalidOperationException("primed load failure"));
        var primeFailure = await Assert.CatchAsync(() => _manager.LoadSolutionAsync(_csprojPath, CancellationToken.None));
        Assert.That(primeFailure, Is.Not.Null, "the priming load must fail");
        var lastLoadFailureBefore = _manager.LoadState.LastLoadFailure;
        Assert.That(lastLoadFailureBefore, Is.Not.Null, "the priming failure must be recorded as LastLoadFailure");

        ArmGatedReload(failReload: true);
        try
        {
            await _manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [_csprojPath] = UpdatedCsproj });
            await _reloadEntered.Task.WaitAsync(WaitBound);

            _gate.TrySetResult();
            var status = await _manager.WaitForLoadAsync(WaitBound, CancellationToken.None);

            Assert.That(status, Is.EqualTo(SolutionLoadStatus.Loaded),
                "a reload that fails with the old workspace kept ends Loaded, not Failed");
            Assert.That(_manager.LoadTracking.ReloadFailure, Is.Not.Null, "the reload failure must be recorded");
            Assert.That(_manager.LoadTracking.ReloadFailure!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.PostWriteReload));
            Assert.That(_manager.LoadState.LastLoadFailure, Is.EqualTo(lastLoadFailureBefore),
                "a background reload failure must not overwrite the last explicit load failure");
        }
        finally
        {
            _gate.TrySetResult();
        }
    }

    [Test]
    public async Task ApplyOutcomeReloadPending_TrueForCsprojWrite_FalseForCsWrite()
    {
        File.WriteAllText(_csprojPath, OriginalCsproj);
        var csPath = Path.Combine(_projectDir, "Foo.cs");
        const string originalCs = "public class Foo { }";
        await File.WriteAllTextAsync(csPath, originalCs);

        // No SolutionPath is set, so no background reload is fired; only the ReloadPending flag is under test.
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            _csprojPath,
            [("Foo.cs", originalCs, csPath)]);
        _manager.SetTestSolution(solution);
        var validationEngine = new ValidationEngine(_manager);
        var logger = NullLogger<IWorkspaceManager>.Instance;

        var csprojOutcome = await Support.Basic.TestEngines.ValidateAndApplyService(_manager).ValidateAndApplyAsync(
            validationEngine,
            _manager,
            logger,
            new Dictionary<FilePathWrapper, string> { [_csprojPath] = UpdatedCsproj },
            "test csproj write");

        Assert.That(csprojOutcome.ReloadPending, Is.True, "a .csproj write needed a full reload");

        var csOutcome = await Support.Basic.TestEngines.ValidateAndApplyService(_manager).ValidateAndApplyAsync(
            validationEngine,
            _manager,
            logger,
            new Dictionary<FilePathWrapper, string> { [csPath] = "public class Foo { public int X { get; set; } }" },
            "test cs write");

        Assert.That(csOutcome.ReloadPending, Is.False, "an ordinary .cs write takes the per-document fold");
    }

    [Test]
    public async Task WritingCallReturnsWhileReloadIsStillGated()
    {
        await LoadFixtureSolutionAsync();
        ArmGatedReload(failReload: false);
        try
        {
            var applyTask = _manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [_csprojPath] = UpdatedCsproj });

            // The gate is still closed here: an apply that waited for the reload would not finish before the bound.
            var finished = await Task.WhenAny(applyTask, Task.Delay(WaitBound));

            Assert.That(finished, Is.SameAs(applyTask), "the writing call must not wait for the gated reload");
            Assert.That(applyTask.IsCompleted, Is.True);
            var result = await applyTask;
            Assert.That(result.NeedsFullReload, Is.True);

            await _reloadEntered.Task.WaitAsync(WaitBound);
            Assert.That(_manager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loading),
                "the reload that the writing call queued is still in progress");
        }
        finally
        {
            _gate.TrySetResult();
        }
    }

    [Test]
    public async Task SecondProjectWrite_WhileFirstReloadIsOpening_NewestOpenWins()
    {
        await LoadFixtureSolutionAsync();
        var openCalls = 0;
        // Each open names its project after its own order, so the surviving solution tells which open was swapped in last.
        _manager.OpenSolutionOverride = async (_, _, _) =>
        {
            var call = Interlocked.Increment(ref openCalls);
            if (call == 1)
            {
                _reloadEntered.TrySetResult();
                await _gate.Task;
            }

            return TestSolutionBuilder.CreateSolutionWithProject($"Open{call}", _csprojPath, []);
        };

        await _manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_csprojPath] = UpdatedCsproj });
        await _reloadEntered.Task.WaitAsync(WaitBound);
        var second = await _manager.ApplyProposedChangesAsync(
            new Dictionary<FilePathWrapper, string> { [_csprojPath] = UpdatedCsproj + "<!-- second -->" });
        Assert.That(second.NeedsFullReload, Is.True, "precondition: the second write queues its own reload");

        // Unguarded, the second reload swaps while the first is parked. A serialized reload cannot, so the wait is bounded
        // and the gate then opens; the assert below holds for both.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (_manager.CurrentSolution!.Projects.Single().Name != "Open2" && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        _gate.TrySetResult();
        await _manager.WaitForLoadAsync(WaitBound, CancellationToken.None);

        Assert.That(_manager.CurrentSolution!.Projects.Single().Name, Is.EqualTo("Open2"),
            "an older reload must not overwrite the result of a newer one");
    }

    [Test]
    public async Task OlderReloadSucceedsAfterNewerFailed_SwapsInAndKeepsTheFailure()
    {
        await LoadFixtureSolutionAsync();
        var openCalls = 0;
        _manager.OpenSolutionOverride = async (_, _, _) =>
        {
            if (Interlocked.Increment(ref openCalls) == 1)
            {
                _reloadEntered.TrySetResult();
                await _gate.Task;
                return TestSolutionBuilder.CreateSolutionWithProject("Older", _csprojPath, []);
            }

            throw new IOException("newer open fails");
        };

        var older = _manager.ReloadCoordinatorForTest.ReloadWorkspaceFromDiskAsync(CancellationToken.None);
        await _reloadEntered.Task.WaitAsync(WaitBound);
        await _manager.ReloadCoordinatorForTest.ReloadWorkspaceFromDiskAsync(CancellationToken.None);
        _gate.TrySetResult();
        await older.WaitAsync(WaitBound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_manager.CurrentSolution!.Projects.Single().Name, Is.EqualTo("Older"), "the newest open that worked is used");
            Assert.That(_manager.LoadTracking.ReloadFailure?.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.PostWriteReload),
                "the newer failure must stay reported");
        }
    }

    [Test]
    public async Task OlderReloadFailsAfterNewerSwapped_RecordsNoFailure()
    {
        await LoadFixtureSolutionAsync();
        var openCalls = 0;
        _manager.OpenSolutionOverride = async (_, _, _) =>
        {
            if (Interlocked.Increment(ref openCalls) == 1)
            {
                _reloadEntered.TrySetResult();
                await _gate.Task;
                throw new IOException("older open fails");
            }

            return TestSolutionBuilder.CreateSolutionWithProject("Newer", _csprojPath, []);
        };

        var older = _manager.ReloadCoordinatorForTest.ReloadWorkspaceFromDiskAsync(CancellationToken.None);
        await _reloadEntered.Task.WaitAsync(WaitBound);
        await _manager.ReloadCoordinatorForTest.ReloadWorkspaceFromDiskAsync(CancellationToken.None);
        _gate.TrySetResult();
        await older.WaitAsync(WaitBound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_manager.CurrentSolution!.Projects.Single().Name, Is.EqualTo("Newer"));
            Assert.That(_manager.LoadTracking.ReloadFailure, Is.Null);
        }
    }

    [Test]
    public async Task LoadOfAnotherSolution_WhileReloadIsOpening_IsNotOverwritten()
    {
        await LoadFixtureSolutionAsync();
        var otherPath = Path.Combine(_projectDir, "Other.csproj");
        File.WriteAllText(otherPath, OriginalCsproj);
        _manager.OpenSolutionOverride = async (_, path, _) =>
        {
            if (path == otherPath)
            {
                return TestSolutionBuilder.CreateSolutionWithProject("Other", otherPath, []);
            }

            _reloadEntered.TrySetResult();
            await _gate.Task;
            return BuildSolution();
        };

        var reload = _manager.ReloadCoordinatorForTest.ReloadWorkspaceFromDiskAsync(CancellationToken.None);
        await _reloadEntered.Task.WaitAsync(WaitBound);
        await _manager.LoadSolutionAsync(otherPath, CancellationToken.None);
        _gate.TrySetResult();
        await reload.WaitAsync(WaitBound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_manager.CurrentSolution!.Projects.Single().Name, Is.EqualTo("Other"));
            Assert.That(_manager.LoadTracking.ReloadFailure, Is.Null);
        }
    }

    [Test]
    public async Task ReloadStartedWhileAnotherSolutionIsLoading_IsDiscarded()
    {
        await LoadFixtureSolutionAsync();
        var otherPath = Path.Combine(_projectDir, "Other.csproj");
        File.WriteAllText(otherPath, OriginalCsproj);
        _manager.OpenSolutionOverride = async (_, path, _) =>
        {
            if (path != otherPath)
            {
                return BuildSolution();
            }

            _reloadEntered.TrySetResult();
            await _gate.Task;
            return TestSolutionBuilder.CreateSolutionWithProject("Other", otherPath, []);
        };

        var load = _manager.LoadSolutionAsync(otherPath, CancellationToken.None);
        await _reloadEntered.Task.WaitAsync(WaitBound);
        // Opens the old solution now (a later open than the load's), then waits for the lock the load holds.
        var reload = _manager.ReloadCoordinatorForTest.ReloadWorkspaceFromDiskAsync(CancellationToken.None);
        _gate.TrySetResult();
        await load.WaitAsync(WaitBound);
        await reload.WaitAsync(WaitBound);

        Assert.That(_manager.CurrentSolution!.Projects.Single().Name, Is.EqualTo("Other"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Reload_DocumentChangedDuringOpen_DoesNotBaselineContentItMayNotHold(bool baselineUpdatedDuringOpen)
    {
        const string original = "public class Foo { }";
        var csPath = Path.Combine(_projectDir, "Foo.cs");
        File.WriteAllText(csPath, original);
        File.WriteAllText(_csprojPath, OriginalCsproj);
        _manager.OpenSolutionOverride = (_, _, _) => Task.FromResult(
            TestSolutionBuilder.CreateSolutionWithProject("TestProj", _csprojPath, [("Foo.cs", original, csPath)]));
        await _manager.LoadSolutionAsync(_csprojPath, CancellationToken.None);
        var key = new FilePathWrapper(csPath);
        Assert.That(_manager.FileBaselineForTest.TryGetHash(key, out var loadedHash), Is.True);

        var defaultOpen = _manager.OpenSolutionOverride;
        _manager.OpenSolutionOverride = (ws, path, ct) =>
        {
            // An external edit, or (second case) a write or fold that records its own baseline while MSBuild reads.
            File.WriteAllText(csPath, "public class Foo { int _x; }");
            if (baselineUpdatedDuringOpen)
            {
                _manager.FileBaselineForTest.RecordHash(key, "recorded-during-open");
            }

            return defaultOpen(ws, path, ct);
        };

        await _manager.ReloadCoordinatorForTest.ReloadWorkspaceFromDiskAsync(CancellationToken.None);

        Assert.That(_manager.FileBaselineForTest.TryGetHash(key, out var afterReload), Is.True);
        Assert.That(afterReload, Is.EqualTo(baselineUpdatedDuringOpen ? "recorded-during-open" : loadedHash));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FailedLoadOfAnotherSolution_LeavesTheLoadedOneUsable(bool openReturnsNoProjects)
    {
        var csPath = Path.Combine(_projectDir, "Foo.cs");
        const string original = "public class Foo { }";
        const string updated = "public class Foo { public int X { get; set; } }";
        File.WriteAllText(csPath, original);
        File.WriteAllText(_csprojPath, OriginalCsproj);
        _manager.OpenSolutionOverride = (_, _, _) => Task.FromResult(
            TestSolutionBuilder.CreateSolutionWithProject("TestProj", _csprojPath, [("Foo.cs", original, csPath)]));
        await _manager.LoadSolutionAsync(_csprojPath, CancellationToken.None);
        var before = _manager.CurrentSolution;
        var loadErrorsBefore = _manager.Status.GetWorkspaceLoadErrors();
        var otherPath = Path.Combine(_projectDir, "Broken.slnx");
        File.WriteAllText(otherPath, "not a solution");
        _manager.OpenSolutionOverride = openReturnsNoProjects
            ? (ws, _, _) => Task.FromResult(ws.CurrentSolution)
            : (_, _, _) => Task.FromException<Solution>(new InvalidOperationException("broken file"));

        var thrown = await Assert.CatchAsync(() => _manager.LoadSolutionAsync(otherPath, CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(thrown, Is.Not.Null);
            Assert.That(_manager.CurrentSolution, Is.SameAs(before));
            Assert.That(_manager.SolutionPath, Is.EqualTo(_csprojPath));
            Assert.That(_manager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loaded));
            Assert.That(_manager.LoadTracking.ReloadFailure, Is.Null, "the loaded solution must not be flagged stale");
            Assert.That(_manager.Status.GetWorkspaceLoadErrors(), Is.EqualTo(loadErrorsBefore));
        }

        await _manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [csPath] = updated });
        Assert.That(await File.ReadAllTextAsync(csPath), Is.EqualTo(updated));
    }

    [Test]
    public async Task FailedReloadOfTheSameSolution_FlagsItStale()
    {
        await LoadFixtureSolutionAsync();
        _manager.OpenSolutionOverride = (_, _, _) =>
            Task.FromException<Solution>(new InvalidOperationException("broken file"));

        await Assert.CatchAsync(() => _manager.LoadSolutionAsync(_csprojPath, CancellationToken.None));

        Assert.That(_manager.LoadTracking.ReloadFailure?.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.ExplicitLoad));
    }

    // Loads the fixture csproj through the real load path with an ungated open, so the manager has a workspace and a
    // SolutionPath and the post-write reload is armed.
    private async Task LoadFixtureSolutionAsync()
    {
        File.WriteAllText(_csprojPath, OriginalCsproj);
        _manager.OpenSolutionOverride = (_, _, _) => Task.FromResult(BuildSolution());
        await _manager.LoadSolutionAsync(_csprojPath, CancellationToken.None);
    }

    // The reload's open announces itself, then waits for the gate; failReload makes it throw once the gate opens.
    private void ArmGatedReload(bool failReload)
    {
        _manager.OpenSolutionOverride = async (_, _, _) =>
        {
            _reloadEntered.TrySetResult();
            await _gate.Task;
            if (failReload)
            {
                throw new InvalidOperationException("gated reload failure");
            }

            return BuildSolution();
        };
    }

    private Solution BuildSolution() =>
        TestSolutionBuilder.CreateSolutionWithProject("TestProj", _csprojPath, []);
}
