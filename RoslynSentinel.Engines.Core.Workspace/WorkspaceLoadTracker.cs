using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

// DTO-EXEMPT: behavioural state helper (load counters and the load-wait signal), not a data carrier.
internal sealed class WorkspaceLoadTracker(WorkspaceKernel kernel)
{
    // Counts LoadSolutionAsync calls that are queued for or holding the workspace write lock and backs
    // LoadState.LoadInProgress and SolutionLoadStatus. Mutated only under _loadStatusSync (never
    // the workspace write lock) via BeginLoadTracking/EndLoadTracking; read lock-free with Volatile.Read.
    private int _loadsInProgress;
    private readonly Lock _loadStatusSync = new();
    // Outcome of the last finished load (a SolutionLoadStatus value); written before _loadsInProgress falls to zero.
    private int _terminalLoadStatus;
    // Completed when the pending-load count returns to zero; null while no load is pending.
    private TaskCompletionSource? _loadSignal;
    // Failure text of the last finished load, cleared by the next successful one; backs LoadState.LastLoadFailure.
    private string? _lastLoadFailure;
    // Post-write background reloads currently tracked as loads (a subset of _loadsInProgress); lets the load-wait timeout text
    // say that the wait was for such a reload. Interlocked; read lock-free.
    private int _backgroundReloadsInProgress;

    internal bool BackgroundReloadInProgress => Volatile.Read(ref _backgroundReloadsInProgress) > 0;

    internal SolutionLoadState LoadState => new(SolutionLoadState.ProcessStartedUtc, kernel.LastSuccessfulLoadUtc, Volatile.Read(ref _loadsInProgress) > 0, Volatile.Read(ref _lastLoadFailure));

    internal SolutionLoadStatus SolutionLoadStatus => Volatile.Read(ref _loadsInProgress) > 0 ? SolutionLoadStatus.Loading : (SolutionLoadStatus)Volatile.Read(ref _terminalLoadStatus);

    internal async Task<SolutionLoadStatus> WaitForLoadAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (SolutionLoadStatus == SolutionLoadStatus.Loading)
        {
            TaskCompletionSource? signal;
            lock (_loadStatusSync)
            {
                signal = _loadSignal;
            }

            if (signal is null)
            {
                // The load finished between the status read and taking the lock; re-check the status.
                continue;
            }

            var remaining = timeout == Timeout.InfiniteTimeSpan
                ? Timeout.InfiniteTimeSpan
                : timeout - System.Diagnostics.Stopwatch.GetElapsedTime(started);
            if (remaining < TimeSpan.Zero && remaining != Timeout.InfiniteTimeSpan)
            {
                return SolutionLoadStatus;
            }

            try
            {
                await signal.Task.WaitAsync(remaining, cancellationToken);
            }
            catch (TimeoutException)
            {
                return SolutionLoadStatus;
            }
        }

        return SolutionLoadStatus;
    }

    // Registers a pending load. Called before the workspace write lock wait so a request that arrives while the
    // load is still queued already sees Loading.
    internal void BeginLoadTracking()
    {
        lock (_loadStatusSync)
        {
            if (_loadsInProgress == 0)
            {
                _loadSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            Volatile.Write(ref _loadsInProgress, _loadsInProgress + 1);
        }
    }

    // Records the load outcome, then lowers the pending count; the terminal status is written first so a
    // lock-free reader that sees count 0 never sees a stale terminal status. The signal completes outside
    // the lock, after the caller has released the workspace write lock.
    // keepLastFailure: leave _lastLoadFailure as it is (a background reload that failed with the old workspace kept must not
    // erase the text of the last LoadSolution failure).
    internal void EndLoadTracking(SolutionLoadStatus terminal, string? failure, bool keepLastFailure = false)
    {
        TaskCompletionSource? toComplete = null;
        lock (_loadStatusSync)
        {
            Volatile.Write(ref _terminalLoadStatus, (int)terminal);
            if (!keepLastFailure)
            {
                Volatile.Write(ref _lastLoadFailure, failure);
            }
            var remaining = _loadsInProgress - 1;
            Volatile.Write(ref _loadsInProgress, remaining);
            if (remaining == 0)
            {
                toComplete = _loadSignal;
                _loadSignal = null;
            }
        }

        toComplete?.TrySetResult();
    }

    // Starts a post-write background reload (the work in body) as a tracked load: the status is already Loading when this returns
    // (Begin runs synchronously, before the pool hop), so the writing call's caller and the next call's read entry see it, and the
    // writing call itself never waits. Every Begin is paired with an End: in the task's finally, or here when the task could not be queued.
    // The terminal status follows the LoadSolutionAsync rule: a reload that fails keeps the old workspace, which stays usable, so
    // it ends Loaded; _lastLoadFailure is left alone (the failure is recorded by RecordReloadFailure in body).
    internal void RunTrackedBackgroundReload(Func<Task> body)
    {
        BeginLoadTracking();
        Interlocked.Increment(ref _backgroundReloadsInProgress);
        try
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await body();
                }
                finally
                {
                    EndBackgroundReloadTracking();
                }
            });
        }
        catch
        {
            EndBackgroundReloadTracking();
            throw;
        }
    }

    internal void EndBackgroundReloadTracking()
    {
        var terminal = kernel.Solution is { ProjectIds.Count: > 0 } ? SolutionLoadStatus.Loaded : SolutionLoadStatus.Failed;
        EndLoadTracking(terminal, null, keepLastFailure: true);
        Interlocked.Decrement(ref _backgroundReloadsInProgress);
    }
}
