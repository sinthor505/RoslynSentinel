using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Locking;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>The debounce handler and the background reloads (debounce full reload, post-write fold-failure and full reloads) with their retry and one-shot guard state.</summary>
internal sealed class ReloadCoordinator(
    WorkspaceKernel kernel,
    WorkspaceLoadTracker loadTracker,
    StructuralBaselineRecorder structuralBaseline,
    WorkspaceOpenAndSwap openAndSwap,
    PendingFoldQueue pendingFolds,
    DocumentFolder folder,
    Func<DebouncedFileWatcher> watcher,
    Func<bool> isDisposed,
    Func<Action?> afterPendingSnapshot,
    IWorkspaceWarmup? warmup,
    ILogger logger)
{
    private readonly WorkspaceKernel _kernel = kernel;
    private readonly WorkspaceLoadTracker _loadTracker = loadTracker;
    private readonly StructuralBaselineRecorder _structuralBaseline = structuralBaseline;
    private readonly WorkspaceOpenAndSwap _openAndSwap = openAndSwap;
    private readonly PendingFoldQueue _pendingFolds = pendingFolds;
    private readonly DocumentFolder _folder = folder;
    // A lambda over the watcher field: the watcher is built after the coordinator and takes OnDebounceElapsedAsync as its handler.
    private readonly Func<DebouncedFileWatcher> _watcher = watcher;
    private readonly Func<bool> _isDisposed = isDisposed;
    // Read at each call (PWM.AfterPendingSnapshotForTest is set after construction).
    private readonly Func<Action?> _afterPendingSnapshot = afterPendingSnapshot;
    private readonly IWorkspaceWarmup? _warmup = warmup;
    private readonly ILogger _logger = logger;

    // Bounded automatic retry of a failed debounce reload; every attempt holds the workspace write lock for a full MSBuild load, so keep it bounded.
    private int _debounceRetryCount;
    // 0/1 guard: at most one reload queued after a failed post-write fold (see RunPostWriteReloads).
    private int _foldFailureReloadQueued;
    internal const int MaxDebounceRetries = 1;
    // Delay before the automatic debounce retry (test seam).
    internal int DebounceRetryDelayMs { get; set; } = 3000;

    // The debounce handler the file watcher calls once its trailing-edge timer elapses (on a pool thread). The watcher
    // logs any exception that escapes it.
    internal async Task OnDebounceElapsedAsync()
    {
        if (_isDisposed())
        {
            return;
        }

        IReadOnlyList<FilePathWrapper> snapshot = [];
        List<string> changes = [];
        bool overflowed = false;
        bool watcherErrored = false;
        WorkspaceWriteScope? scope = null;
        try
        {
            scope = await _kernel.EnterWriteAsync(CancellationToken.None);
            snapshot = _pendingFolds.Snapshot();
            changes = snapshot.Select(p => p.Absolute).ToList();
            _afterPendingSnapshot()?.Invoke();
            // Remove only what was snapshotted: an event added meanwhile stays queued and has re-armed the timer.
            _pendingFolds.Remove(snapshot);
            var faults = _watcher().TakeFaults();
            overflowed = faults.Overflowed;
            watcherErrored = faults.Errored;

            if (_kernel.Workspace == null || _kernel.Solution == null)
            {
                return;
            }

            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Processing {Count} file system changes and reloading solution if necessary...", changes.Count);
            }

            bool solutionNeedsReload = overflowed || ReloadTriggerClassifier.RequiresFullReload(changes);

            if (solutionNeedsReload)
            {
                _logger.LogInformation(overflowed ? "Reloading entire solution (watcher overflow - change set unknown)..." : "Reloading entire solution...");
                var slnPath = _kernel.Workspace.CurrentSolution.FilePath;
                if (!string.IsNullOrEmpty(slnPath))
                {
                    // Reload into a fresh MSBuildWorkspace rather than reusing the kernel's workspace: if
                    // OpenSolutionAsync throws partway through (e.g. the .sln transiently
                    // disappears mid-write during a concurrent git checkout), a reused workspace
                    // is left in a half-reloaded state whose projects resolve with broken
                    // references -> every subsequent build/diagnostic call then reports mass
                    // CS0234/CS0246 errors until the next explicit LoadSolution. Building a new
                    // instance and only swapping it in on success keeps the existing workspace
                    // (and CurrentSolution) untouched and valid on failure.
                    var (newWorkspace, newSolution) = await _openAndSwap.OpenFreshWorkspaceAsync(slnPath, CancellationToken.None);
                    try
                    {
                        // pruneInternalChanges: false keeps this path's existing behaviour (it never pruned).
                        // TODO: hypothesis (INBOX 2026-12-22 03:00 out-of-tree watchers): a reload runs neither SetupOutOfTreeWatchers nor PopulateKnownFileHashes, so a newly added out-of-tree project root stays unwatched and unbaselined until the next explicit load.
                        _openAndSwap.SwapInFreshWorkspaceLocked(scope, newWorkspace, newSolution, pruneInternalChanges: false);
                        _warmup?.OnSolutionReloaded(newSolution, _kernel.Version);
                        _structuralBaseline.RecordBuildConfigFileHashes(scope, changes);
                    }
                    catch
                    {
                        // The swap throws only before it assigns the kernel's workspace (RecordStructuralFileHashes runs first);
                        // dispose the unused new instance, but never one that has already become the kernel's workspace.
                        if (!ReferenceEquals(_kernel.Workspace, newWorkspace))
                        {
                            newWorkspace.Dispose();
                        }
                        throw;
                    }
                }
                else
                {
                    var emptyPathTrigger = ReloadTriggerClassifier.ClassifyReloadTrigger(changes, watcherErrored, overflowed, out var emptyPathFile);
                    _loadTracker.RecordReloadFailure(emptyPathTrigger, emptyPathFile, new InvalidOperationException("The loaded solution has no file path, so it cannot be reloaded."), oldWorkspaceKept: true);
                }
            }
            else
            {
                // No .csproj/.sln involved -> resetting to the workspace's own CurrentSolution
                // here would discard every edit accumulated in-memory since the last full
                // load/reload (WithDocumentText/AddDocument only ever update this manager's
                // in-memory CurrentSolution property, never the underlying MSBuildWorkspace). Fold just
                // the changed .cs files into the existing CurrentSolution instead.
                // Lock rules (same as the write chokepoint): (a) the workspace write lock is already held here, so the OS write
                // lock is taken inside it, never the reverse; (b) the FileStream lock is NOT re-entrant, so it is taken
                // only at this entry point - ApplyInMemoryDocumentUpdatesAsync must never take it; (c) it is released
                // before the reload handling below and is never held across a full MSBuild reload.
                var foldLockRoot = _kernel.WriteLockRoot();
                if (foldLockRoot is not null)
                {
                    var foldHolder = new WriteLockHolder(null, "server-debounce", "DebounceFold", "folding external file changes into the workspace", DateTime.UtcNow);
                    // NOTE: the debounce busy path waits up to DebounceWait while holding the workspace write lock (accepted for v1, plan_stale_read_guard_followups Step 9c)
                    var foldAcquired = await scope.AcquireOsLockAsync(foldHolder, _kernel.WriteLockOptions.DebounceWait, CancellationToken.None);
                    if (!foldAcquired.Acquired)
                    {
                        // Busy: re-queue the changes and retry later. No disk read, no latch, no reload-failure record.
                        _pendingFolds.Requeue(snapshot);
                        if (watcherErrored)
                        {
                            _watcher().RestoreFaults(new WatcherFaults(false, true));
                        }
                        _watcher().Arm(TimeSpan.FromMilliseconds(DebounceRetryDelayMs));
                        return;
                    }
                }

                bool needsReloadAfterAll;
                try
                {
                    needsReloadAfterAll = await _folder.ApplyInMemoryDocumentUpdatesAsync(scope, changes, CancellationToken.None);
                }
                finally
                {
                    await scope.ReleaseOsLockAsync();
                }
                if (needsReloadAfterAll)
                {
                    var slnPath = _kernel.Workspace.CurrentSolution.FilePath;
                    if (!string.IsNullOrEmpty(slnPath))
                    {
                        // Unreachable in practice: a .sln/.slnx/.csproj change already took the full reload above.
                        // Re-queue through the fresh-workspace reload path (which retries) instead of reusing the kernel's workspace.
                        _watcher().RestoreFaults(new WatcherFaults(true, false));
                        _watcher().Arm(TimeSpan.Zero);
                    }
                    else
                    {
                        var emptyPathTrigger = ReloadTriggerClassifier.ClassifyReloadTrigger(changes, watcherErrored, overflowed, out var emptyPathFile);
                        _loadTracker.RecordReloadFailure(emptyPathTrigger, emptyPathFile, new InvalidOperationException("The loaded solution has no file path, so it cannot be reloaded."), oldWorkspaceKept: true);
                    }
                }
                else
                {
                    _kernel.BumpVersion(scope);
                }
            }
            _debounceRetryCount = 0;
        }
        catch (ObjectDisposedException)
        {
            // Timer fired after Dispose() -> semaphore or workspace already gone, safe to ignore.
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
            {
                _logger.LogError(ex, "ErrorData refreshing workspace.");
            }

            if (_debounceRetryCount < MaxDebounceRetries && !_isDisposed())
            {
                _debounceRetryCount++;
                _pendingFolds.Requeue(snapshot);
                // Restore exactly the fault bits this run took.
                _watcher().RestoreFaults(new WatcherFaults(overflowed, watcherErrored));
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning("Debounced workspace reload failed; one automatic retry is queued.");
                }
                _watcher().Arm(TimeSpan.FromMilliseconds(DebounceRetryDelayMs));
            }
            else
            {
                _debounceRetryCount = 0;
                var trigger = ReloadTriggerClassifier.ClassifyReloadTrigger(changes, watcherErrored, overflowed, out var triggerFile);
                _loadTracker.RecordReloadFailure(trigger, triggerFile, ex, oldWorkspaceKept: true);
                if (ex is ProjectLoadFailedException)
                {
                    _structuralBaseline.RebaselineStructuralFileHashesAfterProjectLoadFailure(scope!);
                }
            }
        }
        finally
        {
            if (scope is not null)
            {
                // DisposeAsync tolerates Dispose() racing us between EnterWriteAsync returning and the release:
                // the lock object is gone, nothing left to release into.
                await scope.DisposeAsync();
            }
        }
    }

    // Full MSBuild reload -> runs outside the lock, re-acquires it only to swap CurrentSolution.
    // Callers fire this on a background Task.Run after releasing the main lock.
    internal async Task ReloadWorkspaceFromDiskAsync(CancellationToken cancellationToken)
    {
        if (_isDisposed())
        {
            return;
        }

        var slnPath = _kernel.SolutionPath;
        if (string.IsNullOrEmpty(slnPath))
        {
            return;
        }

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Background MSBuild reload: {SlnPath}", slnPath);
        }

        // Open outside the lock (slow MSBuild load); OpenFreshWorkspaceAsync disposes the new instance itself if the open throws.
        MSBuildWorkspace newWorkspace;
        Solution newSolution;
        try
        {
            (newWorkspace, newSolution) = await _openAndSwap.OpenFreshWorkspaceAsync(slnPath, cancellationToken);
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
            {
                _logger.LogError(ex, "Background MSBuild reload failed for {SlnPath}", slnPath);
            }
            _loadTracker.RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteReload, slnPath, ex, oldWorkspaceKept: true);
            // Same as the debounce path: re-baseline under the lock, so reverting a broken project file is seen as a change.
            if (ex is ProjectLoadFailedException && !_isDisposed())
            {
                var rebaselineScope = await _kernel.EnterWriteAsync(CancellationToken.None);
                try
                {
                    _structuralBaseline.RebaselineStructuralFileHashesAfterProjectLoadFailure(rebaselineScope);
                }
                finally
                {
                    await rebaselineScope.DisposeAsync();
                }
            }
            return;
        }

        // Brief re-acquisition of the lock only to swap the workspace and solution.
        WorkspaceWriteScope scope;
        try
        {
            scope = await _kernel.EnterWriteAsync(cancellationToken);
        }
        catch
        {
            newWorkspace.Dispose();
            throw;
        }

        try
        {
            // TODO: hypothesis (INBOX 2026-12-22 03:00 out-of-tree watchers): a reload runs neither SetupOutOfTreeWatchers nor PopulateKnownFileHashes, so a newly added out-of-tree project root stays unwatched and unbaselined until the next explicit load.
            _openAndSwap.SwapInFreshWorkspaceLocked(scope, newWorkspace, newSolution, pruneInternalChanges: true);
            _warmup?.OnSolutionReloaded(newSolution, _kernel.Version);
        }
        catch
        {
            // The swap throws only before it assigns the kernel's workspace; never dispose an instance that already became it.
            if (!ReferenceEquals(_kernel.Workspace, newWorkspace))
            {
                newWorkspace.Dispose();
            }
            throw;
        }
        finally
        {
            await scope.DisposeAsync();
        }
    }

    // The two post-write background-reload blocks of the write chokepoint, order and guards unchanged.
    internal void RunPostWriteReloads(bool foldFailed, bool needsFullReload)
    {
        // The watcher suppresses the echo of our own write, so a failed post-write fold is not repaired by it.
        // Without this reload only a manual LoadSolution(forceReload: true) clears the PostWriteSync latch.
        // The reload is one-shot per failing write and never stacked (the guard). A successful swap clears the
        // latch (SwapInFreshWorkspaceLocked); a failure leaves the PostWriteReload latch.
        if (foldFailed && !needsFullReload && _kernel.Workspace != null && !string.IsNullOrEmpty(_kernel.SolutionPath)
            && Interlocked.CompareExchange(ref _foldFailureReloadQueued, 1, 0) == 0)
        {
            // Tracked as a load (D12): the status is Loading from here until the reload ends.
            _loadTracker.RunTrackedBackgroundReload(async () =>
            {
                try
                {
                    await ReloadWorkspaceFromDiskAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    if (_logger.IsEnabled(LogLevel.Error))
                    {
                        _logger.LogError(ex, "Background workspace reload after a failed post-write fold failed.");
                    }
                    _loadTracker.RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteReload, null, ex, oldWorkspaceKept: true);
                }
                finally
                {
                    Volatile.Write(ref _foldFailureReloadQueued, 0);
                }
            });
        }

        if (needsFullReload && _kernel.Workspace != null && !string.IsNullOrEmpty(_kernel.SolutionPath))
        {
            // TODO: hypothesis (INBOX 2026-12-22 03:00 unguarded second reload): unlike the fold-failure block this one has no _foldFailureReloadQueued-style guard, so two background reloads can run concurrently after back-to-back writes.
            // Tracked as a load (D12): the status is Loading when this call returns, so the next call's read entry waits for the reload.
            _loadTracker.RunTrackedBackgroundReload(async () =>
            {
                try
                {
                    await ReloadWorkspaceFromDiskAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    if (_logger.IsEnabled(LogLevel.Error))
                    {
                        _logger.LogError(ex, "Background workspace reload failed.");
                    }
                    _loadTracker.RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteReload, null, ex, oldWorkspaceKept: true);
                }
            });
        }
    }
}
