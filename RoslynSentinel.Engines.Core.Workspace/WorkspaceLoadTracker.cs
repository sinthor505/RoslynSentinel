using System.Collections.Concurrent;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

// DTO-EXEMPT: behavioural state helper (load counters and the load-wait signal), not a data carrier.
internal sealed class WorkspaceLoadTracker(WorkspaceKernel kernel) : IWorkspaceLoadTracking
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

    public EdgeGateLease Lease { get; } = new();

    public bool BackgroundReloadInProgress => Volatile.Read(ref _backgroundReloadsInProgress) > 0;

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

    // A solution handed to the workspace without a load (see IFileSystem.OnSolutionInjected) counts as loaded.
    internal void MarkInjectedSolutionLoaded()
    {
        lock (_loadStatusSync)
        {
            Volatile.Write(ref _terminalLoadStatus, (int)SolutionLoadStatus.Loaded);
        }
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

    // Sticky record of the last failed load/reload, cleared by the next successful full load or reload. Every write goes through
    // _reloadFailureSync (RecordReloadFailure, ClearReloadFailure, NoteFileFolded's conditional clear); reads are lock-free (Volatile.Read).
    private WorkspaceReloadFailure? _reloadFailure;

    // Guards writes of _reloadFailure so Attempts is an atomic read-modify-write. Never held while calling out, never nested with _loadStatusSync.
    private readonly object _reloadFailureSync = new();

    // Changed .cs files the per-file fold could not read, so CurrentSolution still holds their old text. Non-empty means the
    // workspace is not in sync with disk; a later successful fold of the file, or any successful full load, removes it.
    private readonly ConcurrentDictionary<FilePathWrapper, byte> _unfoldedFiles = new();

    // Paths already refused once with FoldPending since their last fold; a second mismatch for a path in here proceeds with a
    // Finding instead of refusing again. Cleared per path in NoteFileFolded and wholesale in ClearReloadFailure.
    private readonly ConcurrentDictionary<FilePathWrapper, byte> _foldRefusedFiles = new();

    // Per-file UTC time of the last in-memory fold; GetWorkspaceStatus judges a folded file against max(last successful load, this).
    private readonly ConcurrentDictionary<FilePathWrapper, DateTime> _foldedAtUtc = new();

    /// <summary>The last failed workspace reload, or null when none is recorded.</summary>
    public WorkspaceReloadFailure? ReloadFailure => Volatile.Read(ref _reloadFailure);

    /// <summary>True when a changed file could not be read by the per-file fold, so the loaded solution is behind disk for it.</summary>
    internal bool HasUnfoldedFiles => !_unfoldedFiles.IsEmpty;

    internal void RecordReloadFailure(WorkspaceReloadTriggerKind trigger, string? triggerFile, Exception ex, bool oldWorkspaceKept)
    {
        lock (_reloadFailureSync)
        {
            var previous = Volatile.Read(ref _reloadFailure);
            var record = new WorkspaceReloadFailure(
                trigger,
                triggerFile is null ? null : Path.GetFileName(triggerFile),
                DateTime.UtcNow,
                previous is null ? 1 : previous.Attempts + 1,
                oldWorkspaceKept,
                WorkspaceReloadCause.Sanitize(ex));
            Volatile.Write(ref _reloadFailure, record);
        }
    }

    internal void ClearReloadFailure()
    {
        lock (_reloadFailureSync)
        {
            ClearReloadFailureLocked();
        }
    }

    // Test seam: stores the failure (or clears it) under _reloadFailureSync, the lock RecordReloadFailure uses.
    internal void SetReloadFailureForTest(WorkspaceReloadFailure? failure)
    {
        lock (_reloadFailureSync)
        {
            Volatile.Write(ref _reloadFailure, failure);
        }
    }

    // Caller holds _reloadFailureSync.
    private void ClearReloadFailureLocked()
    {
        Volatile.Write(ref _reloadFailure, null);
        _unfoldedFiles.Clear();
        _foldRefusedFiles.Clear();
    }

    // A fold read failed: remember the file and record a sticky SourceFileChange failure naming it (file name only).
    internal void RecordUnfoldedFile(string filePath, Exception ex)
    {
        _unfoldedFiles[PathKeys.Of(filePath)] = 0;
        RecordReloadFailure(
            WorkspaceReloadTriggerKind.SourceFileChange,
            filePath,
            new InvalidOperationException($"the changed file could not be read for the in-memory update ({ex.GetType().Name}: {ex.Message})"),
            oldWorkspaceKept: true);
    }

    // The file was read (or is gone) so it no longer lags disk. Clears the sticky record when this was the last unfolded
    // file and the record is still the one RecordUnfoldedFile wrote (a later reload failure of another kind is left alone).
    internal void NoteFileFolded(string filePath)
    {
        var key = PathKeys.Of(filePath);
        _foldedAtUtc[key] = DateTime.UtcNow;
        _foldRefusedFiles.TryRemove(key, out _);
        if (_unfoldedFiles.TryRemove(key, out _) && _unfoldedFiles.IsEmpty)
        {
            lock (_reloadFailureSync)
            {
                if (Volatile.Read(ref _reloadFailure) is { Trigger: WorkspaceReloadTriggerKind.SourceFileChange })
                {
                    ClearReloadFailureLocked();
                }
            }
        }
    }

    // Marks a path as refused once with FoldPending (see _foldRefusedFiles).
    internal void MarkFoldRefused(FilePathWrapper path) => _foldRefusedFiles[path] = 0;

    internal bool IsFoldRefused(FilePathWrapper path) => _foldRefusedFiles.ContainsKey(path);

    // The UTC time of the last in-memory fold of the path, when there was one.
    internal bool TryGetFoldedAt(FilePathWrapper path, out DateTime foldedAtUtc) => _foldedAtUtc.TryGetValue(path, out foldedAtUtc);
}
