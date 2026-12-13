using System.Threading.Channels;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.CompilationWarmup;

namespace RoslynSentinel.Tests;

[TestFixture]
public class CompilationWarmupCoordinatorTests
{
    private static readonly TimeSpan WaitBound = TimeSpan.FromSeconds(5);
    private static readonly string SolutionRoot = Path.Combine(Path.GetTempPath(), "CompilationWarmupCoordinatorTests");
    private static readonly CompilationWarmupResult PassResult = new(3, 6, 120, 340);

    private List<CompilationWarmupCoordinator> _coordinators = null!;

    [SetUp]
    public void Setup()
    {
        _coordinators = new List<CompilationWarmupCoordinator>();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var coordinator in _coordinators)
        {
            coordinator.OnManagerDisposed();
        }
    }

    [Test]
    public async Task Loaded_RunsPassAndReportsCompleted()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, false, 0));

        coordinator.OnSolutionLoaded(NewSolution(), 1);
        var call = await pass.NextCallAsync();
        call.Complete(PassResult);

        var status = await WaitForStateAsync(coordinator, CompilationWarmupState.Completed);
        Assert.That(status.State, Is.EqualTo(CompilationWarmupState.Completed));
        Assert.That(status.Trigger, Is.EqualTo(CompilationWarmupTrigger.Load));
        Assert.That(status.Result, Is.EqualTo(PassResult));
    }

    [Test]
    public void DepthOff_StartsNothing()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Off, true, 0));

        coordinator.OnSolutionLoaded(NewSolution(), 1);
        coordinator.OnSolutionReloaded(NewSolution(), 2);

        Assert.That(pass.CallCount, Is.EqualTo(0));
        Assert.That(coordinator.Status.State, Is.EqualTo(CompilationWarmupState.NotRun));
    }

    [Test]
    public async Task Swapped_CancelsRunningPass()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, false, 0));

        coordinator.OnSolutionLoaded(NewSolution(), 1);
        var call = await pass.NextCallAsync();
        coordinator.OnWorkspaceSwapped();

        var status = await WaitForStateAsync(coordinator, CompilationWarmupState.Cancelled);
        Assert.That(call.Token.IsCancellationRequested, Is.True);
        Assert.That(status.State, Is.EqualTo(CompilationWarmupState.Cancelled));
    }

    [Test]
    public void Reloaded_OnReloadFalse_StartsNothing()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, false, 0));

        coordinator.OnSolutionReloaded(NewSolution(), 2);

        Assert.That(pass.CallCount, Is.EqualTo(0));
    }

    [Test]
    public async Task Reloaded_OnReloadTrue_RunsAfterDebounce()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, true, 50));

        coordinator.OnSolutionReloaded(NewSolution(), 2);
        var call = await pass.NextCallAsync();

        Assert.That(pass.CallCount, Is.EqualTo(1));
        Assert.That(coordinator.Status.Trigger, Is.EqualTo(CompilationWarmupTrigger.Reload));
        call.Complete(PassResult);
    }

    [Test]
    public async Task Reloaded_Twice_WithinDebounce_RunsOnce()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, true, 200));
        var first = NewSolution();
        var second = NewSolution();

        coordinator.OnSolutionReloaded(first, 1);
        coordinator.OnSolutionReloaded(second, 2);
        var call = await pass.NextCallAsync();

        // If the first timer had not been re-armed it would have fired first and started a pass over `first`.
        Assert.That(call.Solution, Is.SameAs(second));
        Assert.That(pass.CallCount, Is.EqualTo(1));
        call.Complete(PassResult);
    }

    [Test]
    public async Task Disposed_CancelsPassAndIgnoresLaterCalls()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, true, 0));

        coordinator.OnSolutionLoaded(NewSolution(), 1);
        var call = await pass.NextCallAsync();
        coordinator.OnManagerDisposed();

        Assert.That(call.Token.IsCancellationRequested, Is.True);
        coordinator.OnSolutionLoaded(NewSolution(), 2);
        coordinator.OnSolutionReloaded(NewSolution(), 3);
        coordinator.OnWorkspaceSwapped();

        Assert.That(pass.CallCount, Is.EqualTo(1));
    }

    [Test]
    public async Task StaleCompletion_DoesNotOverwriteNewerStatus()
    {
        // The stale pass ignores its cancellation token so it still completes after being superseded.
        var pass = new GatedPass(observeCancellation: false);
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, false, 0));

        coordinator.OnSolutionLoaded(NewSolution(), 1);
        var stale = await pass.NextCallAsync();
        coordinator.OnSolutionLoaded(NewSolution(), 2);
        var current = await pass.NextCallAsync();

        stale.Complete(new CompilationWarmupResult(1, 1, 1, 1));
        await stale.Returned.Task.WaitAsync(WaitBound);
        current.Complete(PassResult);

        var status = await WaitForStateAsync(coordinator, CompilationWarmupState.Completed);
        Assert.That(status.WorkspaceVersion, Is.EqualTo(2));
        Assert.That(status.Result, Is.EqualTo(PassResult));
    }

    [Test]
    public async Task Loaded_ReportsStageSequence()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, false, 0));

        coordinator.OnSolutionLoaded(NewSolution(), 1);
        var call = await pass.NextCallAsync();

        call.ReportStage(CompilationWarmupState.RunningCompilations);
        Assert.That(coordinator.Status.State, Is.EqualTo(CompilationWarmupState.RunningCompilations));

        call.ReportStage(CompilationWarmupState.RunningModels);
        Assert.That(coordinator.Status.State, Is.EqualTo(CompilationWarmupState.RunningModels));

        call.Complete(PassResult);
        var status = await WaitForStateAsync(coordinator, CompilationWarmupState.Completed);
        Assert.That(status.State, Is.EqualTo(CompilationWarmupState.Completed));
    }

    [Test]
    public async Task Swapped_CancelsPendingReloadTimer()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, true, 200));

        coordinator.OnSolutionReloaded(NewSolution(), 2);
        coordinator.OnWorkspaceSwapped();

        // Wait out the debounce window (plus margin) to show that the cancelled timer never starts a pass.
        await Task.Delay(TimeSpan.FromMilliseconds(400));
        Assert.That(pass.CallCount, Is.EqualTo(0));
        Assert.That(coordinator.Status.State, Is.EqualTo(CompilationWarmupState.NotRun));
    }

    [Test]
    public async Task PassThrowsException_ReportsFailed()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Models, false, 0));

        coordinator.OnSolutionLoaded(NewSolution(), 1);
        var failing = await pass.NextCallAsync();
        failing.Fail(new InvalidOperationException("simulated pass failure"));

        var status = await WaitForStateAsync(coordinator, CompilationWarmupState.Failed);
        Assert.That(status.State, Is.EqualTo(CompilationWarmupState.Failed));
        Assert.That(status.Result, Is.Null);

        coordinator.OnSolutionLoaded(NewSolution(), 2);
        var next = await pass.NextCallAsync();
        Assert.That(pass.CallCount, Is.EqualTo(2));
        Assert.That(next.Solution, Is.Not.Null);
        next.Complete(PassResult);
    }

    [Test]
    public async Task DepthCompilations_PassesDepthToPass()
    {
        var pass = new GatedPass();
        var coordinator = NewCoordinator(pass, new CompilationWarmupSettings(CompilationWarmupDepth.Compilations, false, 0));

        coordinator.OnSolutionLoaded(NewSolution(), 1);
        var call = await pass.NextCallAsync();

        Assert.That(call.Depth, Is.EqualTo(CompilationWarmupDepth.Compilations));
        call.Complete(PassResult);
    }

    private CompilationWarmupCoordinator NewCoordinator(ICompilationWarmupPass pass, CompilationWarmupSettings settings)
    {
        var coordinator = new CompilationWarmupCoordinator(pass, settings, NullLogger<CompilationWarmupCoordinator>.Instance);
        _coordinators.Add(coordinator);
        return coordinator;
    }

    private static Solution NewSolution() => TestSolutionBuilder.CreateSolution(
        SolutionRoot,
        new TestProjectSpec("Proj", [], [new TestSourceFile("A.cs", "public class A { }")]));

    // Polls the status until it reaches the state or the bound expires; the coordinator exposes no completion signal.
    private static async Task<CompilationWarmupSnapshot> WaitForStateAsync(CompilationWarmupCoordinator coordinator, CompilationWarmupState state)
    {
        var deadline = DateTime.UtcNow + WaitBound;
        while (coordinator.Status.State != state)
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Warm-up status did not reach {state} within {WaitBound}; last state was {coordinator.Status.State}.");
            }

            await Task.Delay(5);
        }

        return coordinator.Status;
    }

    /// <summary>Pass seam whose invocations the test releases, reports stages for, or fails by hand.</summary>
    private sealed class GatedPass : ICompilationWarmupPass
    {
        private readonly Channel<GatedCall> _started = Channel.CreateUnbounded<GatedCall>();
        private readonly bool _observeCancellation;
        private int _callCount;

        public GatedPass(bool observeCancellation = true)
        {
            _observeCancellation = observeCancellation;
        }

        public int CallCount => Volatile.Read(ref _callCount);

        public async Task<GatedCall> NextCallAsync()
        {
            using var timeout = new CancellationTokenSource(WaitBound);
            try
            {
                return await _started.Reader.ReadAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                Assert.Fail($"No warm-up pass started within {WaitBound}.");
                throw;
            }
        }

        public async Task<CompilationWarmupResult> RunAsync(Solution solution, CompilationWarmupDepth depth, Action<CompilationWarmupState> onStageStarted, CancellationToken cancellationToken)
        {
            var call = new GatedCall(solution, depth, onStageStarted, cancellationToken);
            Interlocked.Increment(ref _callCount);
            _started.Writer.TryWrite(call);
            CancellationTokenRegistration registration = _observeCancellation
                ? cancellationToken.Register(() => call.Finish.TrySetCanceled(cancellationToken))
                : default;
            try
            {
                return await call.Finish.Task;
            }
            finally
            {
                registration.Dispose();
                call.MarkReturned();
            }
        }
    }

    /// <summary>One invocation of <see cref="GatedPass"/>; the test decides how it finishes.</summary>
    private sealed class GatedCall
    {
        private readonly Action<CompilationWarmupState> _onStageStarted;

        public GatedCall(Solution solution, CompilationWarmupDepth depth, Action<CompilationWarmupState> onStageStarted, CancellationToken token)
        {
            Solution = solution;
            Depth = depth;
            _onStageStarted = onStageStarted;
            Token = token;
        }

        public Solution Solution { get; }

        public CompilationWarmupDepth Depth { get; }

        public CancellationToken Token { get; }

        public TaskCompletionSource<CompilationWarmupResult> Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Returned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReportStage(CompilationWarmupState state) => _onStageStarted(state);

        public void Complete(CompilationWarmupResult result) => Finish.TrySetResult(result);

        public void Fail(Exception exception) => Finish.TrySetException(exception);

        public void MarkReturned() => Returned.TrySetResult();
    }
}
