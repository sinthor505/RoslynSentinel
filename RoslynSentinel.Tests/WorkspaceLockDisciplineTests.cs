using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests;

// Pinning tests for the lock discipline of the workspace load and reload paths (plan_pwm_p6_loader_and_reload_coordinator, Step 1, D4).
// They use the REAL PersistentWorkspaceManager: the kernel-scope discipline of each open is the behaviour under test, and a fake
// manager would skip it. The open is parked on a TaskCompletionSource through the OpenSolutionOverride seam, so each test decides
// when the open returns. No test asserts elapsed time. The fixture-based tests load a real solution, so the real file watcher is
// live: the class is NonParallelizable so the watcher cannot race another fixture's writes.
[TestFixture]
[NonParallelizable]
public class WorkspaceLockDisciplineTests
{
    private const string OriginalCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>";
    private const string UpdatedCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";
    private const string CommentLine = "\n// lock discipline pin\n";
    private static readonly TimeSpan WaitBound = TimeSpan.FromSeconds(30);

    // Bound for the negative check only: a writer that is not blocked by the parked open completes far inside this window.
    private static readonly TimeSpan ShortDelay = TimeSpan.FromMilliseconds(250);

    private TestSolutionFixture _fixture = null!;
    private PersistentWorkspaceManager _manager = null!;
    private string _projectDir = null!;
    private string _csprojPath = null!;
    private TaskCompletionSource _gate = null!;
    private TaskCompletionSource _entered = null!;

    [SetUp]
    public void Setup()
    {
        _fixture = new TestSolutionFixture();
        _manager = (PersistentWorkspaceManager)Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        _projectDir = Path.Combine(Path.GetTempPath(), $"WsLockDiscipline_{Guid.NewGuid()}");
        Directory.CreateDirectory(_projectDir);
        _csprojPath = Path.Combine(_projectDir, "TestProj.csproj");
        _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Keeps the cross-process write lock file inside this test's temp directory, never the repo root.
        _manager.SetTestSolutionRoot(_projectDir);
    }

    [TearDown]
    public void TearDown()
    {
        // Open the gate first so an open that is still parked cannot outlive the fixture.
        _gate.TrySetResult();
        _manager.Dispose();
        _fixture.Dispose();
        if (Directory.Exists(_projectDir))
        {
            Directory.Delete(_projectDir, true);
        }
    }

    [Test]
    public async Task ExplicitLoad_OpenGated_SecondWriterWaitsUntilOpenReturns()
    {
        // The fixture is loaded first so the document path is known; the explicit load under test is the second load.
        await LoadFixtureSolutionAsync();
        var csPath = FindFixtureCsFile(_manager, _fixture);
        var original = await File.ReadAllTextAsync(csPath);
        ArmGatedOpen();
        try
        {
            var loadTask = _manager.LoadSolutionAsync(_fixture.SolutionPath, CancellationToken.None);
            await _entered.Task.WaitAsync(WaitBound);

            var writeTask = _manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [csPath] = original + CommentLine });

            // Negative check: one bounded wait. The writer must not complete while the explicit load holds the kernel scope.
            var finished = await Task.WhenAny(writeTask, Task.Delay(ShortDelay));
            Assert.That(finished, Is.Not.SameAs(writeTask), "the second writer completed while the explicit load's open was parked");
            Assert.That(writeTask.IsCompleted, Is.False);

            _gate.TrySetResult();
            await loadTask.WaitAsync(WaitBound);
            await writeTask.WaitAsync(WaitBound);

            Assert.That(writeTask.IsCompleted, Is.True, "the second writer must complete once the open returns");
        }
        finally
        {
            _gate.TrySetResult();
        }
    }

    [Test]
    public async Task DebounceFullReload_OpenGated_SecondWriterWaitsUntilOpenReturns()
    {
        // A real load first, so CurrentSolution.FilePath is the fixture solution and the debounce handler takes the open path.
        await LoadFixtureSolutionAsync();
        var projectFile = FindFixtureProjectFile(_manager, _fixture);
        var csPath = FindFixtureCsFile(_manager, _fixture);
        var original = await File.ReadAllTextAsync(csPath);
        ArmGatedOpen();
        try
        {
            // The project file is queued, not written: the real watcher would race a disk write here.
            _manager.AddPendingChangeForTest(projectFile);
            var reloadTask = _manager.RunDebounceElapsedForTestAsync();
            await _entered.Task.WaitAsync(WaitBound);

            var writeTask = _manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [csPath] = original + CommentLine });

            // Negative check: one bounded wait. The writer must not complete while the debounce full reload holds the kernel scope.
            var finished = await Task.WhenAny(writeTask, Task.Delay(ShortDelay));
            Assert.That(finished, Is.Not.SameAs(writeTask), "the second writer completed while the debounce full reload's open was parked");
            Assert.That(writeTask.IsCompleted, Is.False);

            _gate.TrySetResult();
            await reloadTask.WaitAsync(WaitBound);
            await writeTask.WaitAsync(WaitBound);

            Assert.That(writeTask.IsCompleted, Is.True, "the second writer must complete once the debounce reload's open returns");
        }
        finally
        {
            _gate.TrySetResult();
        }
    }

    [Test]
    public async Task BackgroundReload_OpenGated_SecondWriterCompletesWhileOpenIsParked()
    {
        // A temp project with one document, as WorkspaceReloadTrackingTests does, so the .cs write is a real document write.
        const string originalCs = "public class Foo { }";
        var csPath = Path.Combine(_projectDir, "Foo.cs");
        await File.WriteAllTextAsync(csPath, originalCs);
        File.WriteAllText(_csprojPath, OriginalCsproj);
        _manager.OpenSolutionOverride = (_, _, _) => Task.FromResult(BuildSolutionWithFoo(csPath, originalCs));
        await _manager.LoadSolutionAsync(_csprojPath, CancellationToken.None);

        // The reload's open announces itself, then waits for the gate.
        _manager.OpenSolutionOverride = async (_, _, _) =>
        {
            _entered.TrySetResult();
            await _gate.Task;
            return BuildSolutionWithFoo(csPath, originalCs);
        };
        try
        {
            // The .csproj write queues the background reload; the writing call itself does not wait for it.
            var csprojWrite = await _manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [_csprojPath] = UpdatedCsproj });
            Assert.That(csprojWrite.NeedsFullReload, Is.True, "a .csproj in the write set must queue a full reload");
            await _entered.Task.WaitAsync(WaitBound);

            // The second writer is a .cs write, so it queues no reload; it must complete while the background open is parked.
            var csWrite = _manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [csPath] = originalCs + CommentLine });

            // Negative check: one bounded wait, against a gate that is still closed. The writer must complete inside the bound.
            var finished = await Task.WhenAny(csWrite, Task.Delay(ShortDelay));
            Assert.That(finished, Is.SameAs(csWrite), "the second writer waited for the background reload's open, which holds no OS lock");
            Assert.That(csWrite.IsCompleted, Is.True);

            _gate.TrySetResult();
            var status = await _manager.WaitForLoadAsync(WaitBound, CancellationToken.None);
            Assert.That(status, Is.EqualTo(SolutionLoadStatus.Loaded));
        }
        finally
        {
            _gate.TrySetResult();
        }
    }

    [Test]
    public async Task FirstLoad_OpenThrowsAfterPartialOpen_KeepsPartialSolutionAndRecordsError()
    {
        // Opens the real fixture solution through the workspace it is given, then throws: the first load must keep the partial solution.
        var defaultOpen = _manager.OpenSolutionOverride;
        _manager.OpenSolutionOverride = async (ws, path, ct) =>
        {
            await defaultOpen(ws, path, ct);
            throw new InvalidOperationException("first-load open failed after a partial open");
        };

        await Assert.DoesNotThrowAsync(async () => await _manager.LoadSolutionAsync(_fixture.SolutionPath, CancellationToken.None));

        Assert.That(_manager.ProjectCount, Is.GreaterThan(0), "the partial solution must be kept after a first-load throw");
        Assert.That(_manager.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.Loaded));
        Assert.That(_manager.LoadTracking.ReloadFailure, Is.Not.Null, "the first-load failure must be recorded");
        Assert.That(_manager.LoadTracking.ReloadFailure!.OldWorkspaceKept, Is.False, "there was no old workspace to keep on a first load");
        Assert.That(_manager.Status.GetWorkspaceLoadErrors(), Is.Not.Empty);
    }

    private async Task LoadFixtureSolutionAsync() => await _manager.LoadSolutionAsync(_fixture.SolutionPath);

    // Parks the open on the gate, then runs the real open, so the swapped-in solution is the fixture solution.
    private void ArmGatedOpen()
    {
        var defaultOpen = _manager.OpenSolutionOverride;
        _manager.OpenSolutionOverride = async (ws, path, ct) =>
        {
            _entered.TrySetResult();
            await _gate.Task;
            return await defaultOpen(ws, path, ct);
        };
    }

    private Solution BuildSolutionWithFoo(string csPath, string originalCs) =>
        TestSolutionBuilder.CreateSolutionWithProject("TestProj", _csprojPath, [("Foo.cs", originalCs, csPath)]);

    private static string FindFixtureProjectFile(PersistentWorkspaceManager manager, TestSolutionFixture fixture)
        => manager.CurrentSolution!.Projects
            .Select(p => p.FilePath)
            .First(f => f is not null && File.Exists(f) && f.StartsWith(fixture.SolutionDirectory, StringComparison.OrdinalIgnoreCase))!;

    private static string FindFixtureCsFile(PersistentWorkspaceManager manager, TestSolutionFixture fixture)
        => manager.CurrentSolution!.Projects
            .SelectMany(p => p.Documents)
            .Select(d => d.FilePath)
            .First(f => f is not null && f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && File.Exists(f) && f.StartsWith(fixture.SolutionDirectory, StringComparison.OrdinalIgnoreCase))!;
}
