using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests;

// Wiring tests for the IWorkspaceWarmup hooks inside the REAL PersistentWorkspaceManager (plan_background_compilation_warmup, Step 7).
// The manager is built with the FakeWorkspaceWarmup double and the MSBuild open is replaced through OpenSolutionOverride, the same
// seam WorkspaceReloadTrackingTests uses. The reload's open is gated on a TaskCompletionSource so each test decides when the reload
// finishes. No test sleeps; the only Delay is an upper bound that fails a test which would otherwise hang.
[TestFixture]
public class WorkspaceWarmupWiringTests
{
    private const string OriginalCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>";
    private const string UpdatedCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";
    private static readonly TimeSpan WaitBound = TimeSpan.FromSeconds(30);

    private FakeWorkspaceWarmup _warmup = null!;
    private PersistentWorkspaceManager _manager = null!;
    private string _projectDir = null!;
    private string _csprojPath = null!;
    private TaskCompletionSource _gate = null!;
    private TaskCompletionSource _reloadEntered = null!;

    [SetUp]
    public void Setup()
    {
        _warmup = new FakeWorkspaceWarmup();
        _manager = new PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance, warmup: _warmup);
        _projectDir = Path.Combine(Path.GetTempPath(), $"WsWarmupWiring_{Guid.NewGuid()}");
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
    public async Task Load_CallsOnSolutionLoadedOnce()
    {
        await LoadFixtureSolutionAsync();

        var kinds = _warmup.Calls.Select(call => call.Kind).ToArray();
        Assert.That(kinds, Is.EqualTo(new[] { FakeWarmupCallKind.WorkspaceSwapped, FakeWarmupCallKind.SolutionLoaded }),
            "a load swaps the workspace in and then announces exactly one solution load");

        var loaded = _warmup.Calls.Where(call => call.Kind == FakeWarmupCallKind.SolutionLoaded).ToList();
        Assert.That(loaded, Has.Count.EqualTo(1));
        Assert.That(loaded[0].Solution, Is.SameAs(_manager.CurrentSolution),
            "the announced solution is the one the manager now serves");
        Assert.That(loaded[0].WorkspaceVersion, Is.EqualTo(_manager.WorkspaceVersion));
    }

    [Test]
    public async Task ReloadSwap_CallsSwappedThenReloaded()
    {
        await LoadFixtureSolutionAsync();
        ArmGatedReload(failReload: false);
        try
        {
            await _manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [_csprojPath] = UpdatedCsproj });
            await _reloadEntered.Task.WaitAsync(WaitBound);

            _gate.TrySetResult();
            var status = await _manager.WaitForLoadAsync(WaitBound, CancellationToken.None);

            Assert.That(status, Is.EqualTo(SolutionLoadStatus.Loaded));
            var kinds = _warmup.Calls.Select(call => call.Kind).ToArray();
            Assert.That(kinds, Is.EqualTo(new[]
            {
                FakeWarmupCallKind.WorkspaceSwapped,
                FakeWarmupCallKind.SolutionLoaded,
                FakeWarmupCallKind.WorkspaceSwapped,
                FakeWarmupCallKind.SolutionReloaded,
            }), "the post-write reload swaps the workspace first and then announces the reloaded solution");
        }
        finally
        {
            _gate.TrySetResult();
        }
    }

    [Test]
    public void Dispose_CallsOnManagerDisposed()
    {
        _manager.Dispose();

        var disposed = _warmup.Calls.Count(call => call.Kind == FakeWarmupCallKind.ManagerDisposed);
        Assert.That(disposed, Is.EqualTo(1), "disposing the manager announces exactly one ManagerDisposed call");
    }

    [Test]
    public async Task NoWarmup_LoadStillSucceeds()
    {
        // Replace the warmed manager with one built without the optional warmup parameter.
        _manager.Dispose();
        _manager = new PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        _manager.SetTestSolutionRoot(_projectDir);

        await LoadFixtureSolutionAsync();
        var status = await _manager.WaitForLoadAsync(WaitBound, CancellationToken.None);

        Assert.That(status, Is.EqualTo(SolutionLoadStatus.Loaded),
            "a manager without a warmup must load exactly as before");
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
