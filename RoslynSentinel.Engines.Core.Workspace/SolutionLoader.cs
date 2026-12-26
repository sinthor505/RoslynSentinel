using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.RepoQuery;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>The explicit solution load: opens, swaps, wires watchers and baselines, and owns the load-error list and the last requested path.</summary>
internal sealed class SolutionLoader(
    WorkspaceKernel kernel,
    WorkspaceLoadTracker loadTracker,
    StructuralBaselineRecorder structuralBaseline,
    WorkspaceOpenAndSwap openAndSwap,
    Func<DebouncedFileWatcher> watcher,
    Func<string?> baseRepoDirectory,
    DriftList driftList,
    EditAttributionState editAttribution,
    WorkspaceStartupMaintenance startupMaintenance,
    IRepoProbe? repoProbe,
    IWorkspaceWarmup? warmup,
    ILogger logger)
{
    private readonly WorkspaceKernel _kernel = kernel;
    private readonly WorkspaceLoadTracker _loadTracker = loadTracker;
    private readonly StructuralBaselineRecorder _structuralBaseline = structuralBaseline;
    private readonly WorkspaceOpenAndSwap _openAndSwap = openAndSwap;
    // A lambda over the watcher field: the watcher is built after the helpers and takes the coordinator's handler.
    private readonly Func<DebouncedFileWatcher> _watcher = watcher;
    // PWM.BaseRepoDirectory is a mutable public property that stays on PWM; the load only reads it.
    private readonly Func<string?> _baseRepoDirectory = baseRepoDirectory;
    private readonly DriftList _driftList = driftList;
    private readonly EditAttributionState _editAttribution = editAttribution;
    private readonly WorkspaceStartupMaintenance _startupMaintenance = startupMaintenance;
    private readonly IRepoProbe? _repoProbe = repoProbe;
    private readonly IWorkspaceWarmup? _warmup = warmup;
    private readonly ILogger _logger = logger;

    // The load-error messages of the last load; written by the workspace-failed handler, so access is by this type only.
    private readonly List<string> _workspaceLoadErrors = new();

    // The resolved path of the last load request, kept whether or not the load succeeds; offered again as a candidate (SolutionCandidateSource reads it).
    private string? _lastRequestedSolutionPath;

    internal string? LastRequestedSolutionPath => Volatile.Read(ref _lastRequestedSolutionPath);

    internal List<string> GetWorkspaceLoadErrors() => _workspaceLoadErrors.Distinct().ToList();

    /// <param name="startAfter">
    /// When set, the load registers as pending at once (SolutionLoadStatus.Loading, so calls wait for it) but does its work only after this task completes. Pass a task whose continuations run asynchronously, or the load runs on the completing thread.
    /// </param>
    internal async Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, TimeSpan timeout, WorkspaceReloadTriggerKind trigger, Task? startAfter, CancellationToken cancellationToken)
    {
        solutionPath = SolutionPathResolver.ResolveSolutionPath(solutionPath, baseRepoDir, _baseRepoDirectory());
        Volatile.Write(ref _lastRequestedSolutionPath, solutionPath);

        // Created before BeginLoadTracking so a bad timeout value (CancelAfter throws) cannot leave a pending
        // load registered. The token covers BOTH the workspace write lock wait and OpenSolutionAsync.
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        var loadToken = timeoutCts.Token;

        // Register as a pending load BEFORE waiting for the workspace write lock, so a request arriving while this
        // load is still queued already sees SolutionLoadStatus.Loading.
        _loadTracker.BeginLoadTracking();
        var terminal = SolutionLoadStatus.Failed;
        string? failure = null;
        var failureRecorded = false;
        try
        {
            if (startAfter is not null)
            {
                // The wait is not load time: startAfter may hold a restore, which has its own limit. The load timeout starts after it.
                timeoutCts.CancelAfter(Timeout.InfiniteTimeSpan);
                await startAfter.WaitAsync(loadToken);
                timeoutCts.CancelAfter(timeout);
            }

            var scope = await _kernel.EnterWriteAsync(loadToken);
            OpenTicket? ticket = null;
            List<string>? previousLoadErrors = null;
            try
            {
                var loadStopwatch = System.Diagnostics.Stopwatch.StartNew();
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Loading solution: {SolutionPath}", solutionPath);
                }

                // Build the new workspace beside the old one and swap only after the open produced a solution:
                // a failed or cancelled explicit load must not destroy a previously good solution.
                // Same MSBuild properties as before: suppress NuGet audit (NU1901-NU1904), which blocks design-time loads.
                var newWorkspace = MSBuildWorkspace.Create(WorkspaceOpenAndSwap.CreateMsBuildProperties());
                previousLoadErrors = [.. _workspaceLoadErrors];
                _workspaceLoadErrors.Clear();
                var projectFailures = new ProjectLoadFailureCollector();
                newWorkspace.RegisterWorkspaceFailedHandler((d) =>
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        _logger.LogWarning("Workspace error: {Message}", d.Diagnostic.Message);
                    }
                    _workspaceLoadErrors.Add(d.Diagnostic.Message);
                    projectFailures.Observe(d.Diagnostic);
                });

                var hadUsableSolution = _kernel.Solution is { ProjectIds.Count: > 0 };
                // Taken under the write lock, so no swap can happen between here and ours: every reload opened earlier is discarded.
                ticket = _openAndSwap.BeginOpen(solutionPath);
                Solution opened;
                try
                {
                    opened = await _openAndSwap.OpenSolutionOverride(newWorkspace, solutionPath, loadToken);
                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        _logger.LogInformation("Solution loaded with {ProjectCount} projects in {ElapsedMs} ms.", opened.ProjectIds.Count, loadStopwatch.ElapsedMilliseconds);
                    }
                }
                catch (Exception) when (timeoutCts.IsCancellationRequested)
                {
                    // A cancelled load (timeout or caller cancel) must stop here instead of being turned into a
                    // "partial solution" by the catch-all below. The old workspace was never touched.
                    newWorkspace.Dispose();
                    throw;
                }
                catch (Exception ex)
                {
                    if (_logger.IsEnabled(LogLevel.Error))
                    {
                        _logger.LogError(ex, "Failed to open solution '{SolutionPath}'. Some projects might not load correctly.", solutionPath);
                    }
                    _workspaceLoadErrors.Add($"Failed to open solution: {WorkspaceReloadCause.Sanitize(ex.Message)}");
                    if (!KeepsAnotherSolution(solutionPath))
                    {
                        _loadTracker.RecordReloadFailure(trigger, Path.GetFileName(solutionPath), ex, oldWorkspaceKept: hadUsableSolution);
                    }
                    failureRecorded = true;
                    if (hadUsableSolution)
                    {
                        // Keep the previously loaded solution and workspace untouched; report the failure to the caller.
                        newWorkspace.Dispose();
                        throw LoadFailure(solutionPath, $"{DescribeLoadErrors()} The previously loaded solution is still active.");
                    }

                    // First load: even if the solution fails to open, keep the partial solution if any (existing behaviour).
                    opened = newWorkspace.CurrentSolution;
                    if (opened.ProjectIds.Count == 0 && _workspaceLoadErrors.Count == 0)
                    {
                        _workspaceLoadErrors.Add($"Solution '{solutionPath}' opened but no projects were found. This often indicates MSBuild errors. Check server logs for details.");
                    }
                }

                // Another solution that opens with no project at all is a failed load: it must not replace the loaded one.
                // A reload of the same solution still swaps it in below.
                if (opened.ProjectIds.Count == 0 && KeepsAnotherSolution(solutionPath))
                {
                    newWorkspace.Dispose();
                    throw LoadFailure(solutionPath, $"{DescribeLoadErrors()} The previously loaded solution is still active.");
                }

                if (!failureRecorded && projectFailures.HasFailures)
                {
                    // The open returned a solution in which at least one project failed to load (no throw, that project has
                    // no documents). An explicit load still swaps it in, like any partial load, but reports the failure so
                    // the workspace is flagged stale; the next fully clean load clears it. The debounce reload keeps the old
                    // workspace instead (OpenFreshWorkspaceAsync), because there nobody asked to replace a good solution.
                    _loadTracker.RecordReloadFailure(trigger, Path.GetFileName(solutionPath), new ProjectLoadFailedException(projectFailures.Describe()), oldWorkspaceKept: false);
                    failureRecorded = true;
                }

                // SolutionPath must be set before the swap: it names the structural files and the watched directory.
                var previousSolutionPath = _kernel.SolutionPath;
                _kernel.SolutionPath = solutionPath;
                try
                {
                    // explicitLoad: full file-state reset and new watchers. This method clears the failure record itself below, only on a
                    // full success (a partial load keeps its ExplicitLoad failure).
                    _openAndSwap.TrySwapInLocked(scope, newWorkspace, opened, ticket, pruneInternalChanges: false, explicitLoad: true);
                }
                catch
                {
                    if (!ReferenceEquals(_kernel.Workspace, newWorkspace))
                    {
                        // Nothing was swapped, so the loaded solution keeps its own path.
                        _kernel.SolutionPath = previousSolutionPath;
                        newWorkspace.Dispose();
                    }
                    throw;
                }

                // A different solution replaced the loaded one: the held edit effects name the old solution's symbols and files, so they go before the
                // new solution's blobs are seeded (SeedEditEffectsInBackground, below). A reload of the same solution keeps them. After the swap, so a
                // load that failed and kept the old workspace keeps its effects too. No new lock: we already hold the workspace write lock, and the index's own gate
                // is a leaf (the chokepoint appends to it under the workspace write lock the same way), so the order workspace write lock -> index gate is unchanged.
                // NOTE: a seeding task still running from the previous load can add the old solution's effects after this clear (bounded by the seeder's 5 s budget); give the seeder a per-load generation if that shows up.
                if (previousSolutionPath is not null && !SolutionPathResolver.IsSameSolutionFile(previousSolutionPath, solutionPath))
                {
                    // TODO: the EditEffects clear stays with the load (SolutionLoader) until the edit-effects retirement
                    _editAttribution.EditEffects.Clear();
                }

                // NOTE: a reload that succeeds with zero projects still replaces the previously good solution; the load then throws below, so the failure is reported, not silent.
                var solutionDirectory = Path.GetDirectoryName(solutionPath)!;
                // The repo whose commits decide binary staleness is the loaded solution's, not the binary's location.
                ServerBinaryStaleness.LoadedSolutionDirectory = solutionDirectory;

                // A full reload re-derives CurrentSolution from disk, so any drift flagged against the
                // previous in-memory state is stale by construction -> otherwise a flag raised before
                // the reload permanently blocks writes to that file for the rest of the session, since
                // a reload does not drain the drift list by itself; the _driftList.Clear() call
                // just below does.
                _driftList.Clear();

                // The recorded file moves (old path -> new path) describe the previous load's files.
                FileMoveMemory.Shared.Clear();

                // OpenSolutionAsync throwing (e.g. solutionPath doesn't exist on disk) previously left
                // _workspaceLoadErrors populated but returned normally, so a bad path silently reported
                // success with an empty CurrentSolution. Surface it as a real failure instead -> the
                // LoadSolution tool wrapper's catch block already turns a thrown SentinelException into a
                // correct IsError=true SentinelCallToolResult.
                if (_kernel.Solution == null || _kernel.Solution.ProjectIds.Count == 0)
                {
                    throw LoadFailure(solutionPath, DescribeLoadErrors());
                }

                _kernel.MarkSuccessfulLoad(scope, DateTime.UtcNow);
                // A partial load (open threw but projects remain) keeps its failure record; only a full success clears it.
                if (!failureRecorded)
                {
                    _loadTracker.ClearReloadFailure();
                }
                terminal = SolutionLoadStatus.Loaded;
                _startupMaintenance.SweepLargeResultsInBackground(_kernel.SolutionRoot());
                // Runtime state retention for operation and validation blobs; build instances are swept from BuildIsolation.GetArtifactsPath.
                _startupMaintenance.SweepRuntimeStateInBackground(_kernel.SolutionRoot());
                _startupMaintenance.SeedEditEffectsInBackground(_kernel.SolutionRoot());
                if (_kernel.Solution is { } warmSolution) { _warmup?.OnSolutionLoaded(warmSolution, _kernel.Version); }
                _startupMaintenance.AttachAnalyzerRuleStore(_kernel.SolutionRoot());
                // Fire-and-forget: the repo probe is never awaited here and the load response does not depend on it (McpServerStatus is its only waiter).
                // A null probe (no IRepoProbe registered) means no probe.
                _repoProbe?.StartRepoProbe(solutionDirectory);
            }
            catch
            {
                if (KeepsAnotherSolution(solutionPath))
                {
                    // The failed load says nothing about the loaded solution: its load errors come back, and no failed open is
                    // noted, so its own pending reload still counts as a full success.
                    if (previousLoadErrors is not null)
                    {
                        _workspaceLoadErrors.Clear();
                        _workspaceLoadErrors.AddRange(previousLoadErrors);
                    }
                }
                else if (ticket is not null)
                {
                    // Noted while the write lock is still held: an older reload waiting for it must keep this failure recorded.
                    _openAndSwap.NoteOpenFailed(ticket);
                }
                throw;
            }
            finally
            {
                await scope.DisposeAsync();
            }
        }
        catch (Exception) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Our own timeout fired (not the caller's token): report it as a timeout with an actionable message.
            failure = SolutionNotLoadedMessage.LoadCancelledAfterTimeout(timeout);
            // Doubled for the retry, within the 1-3600 range the load accepts.
            var retrySeconds = (int)Math.Min(Math.Ceiling(timeout.TotalSeconds) * 2, 3600);
            var timeoutException = new SolutionLoadTimeoutException(failure)
            {
                Facts = [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.CancelledAfterTimeout, Math.Max(1, retrySeconds), solutionPath)],
            };
            if (!KeepsAnotherSolution(solutionPath))
            {
                _loadTracker.RecordReloadFailure(trigger, Path.GetFileName(solutionPath), timeoutException, oldWorkspaceKept: _kernel.Solution is { ProjectIds.Count: > 0 });
            }
            throw timeoutException;
        }
        catch (Exception ex)
        {
            failure = WorkspaceReloadCause.Sanitize(ex.Message);
            if (!failureRecorded && !KeepsAnotherSolution(solutionPath))
            {
                _loadTracker.RecordReloadFailure(trigger, Path.GetFileName(solutionPath), ex, oldWorkspaceKept: _kernel.Solution is { ProjectIds.Count: > 0 });
            }
            throw;
        }
        finally
        {
            // A reload that fails or is cancelled before assigning a new snapshot leaves the earlier usable
            // solution in place -> keep reporting Loaded for it.
            if (terminal == SolutionLoadStatus.Failed && _kernel.Solution is { ProjectIds.Count: > 0 })
            {
                terminal = SolutionLoadStatus.Loaded;
            }

            _loadTracker.EndLoadTracking(terminal, failure);
        }
    }

    // True while a usable solution other than the requested one is loaded: a failed load of the requested one then says
    // nothing about the loaded one, so it records no reload failure and leaves its load errors.
    private bool KeepsAnotherSolution(string solutionPath)
        => _kernel.Solution is { ProjectIds.Count: > 0 }
           && _kernel.SolutionPath is { } loaded
           && !SolutionPathResolver.IsSameSolutionFile(loaded, solutionPath);

    // A path that does not exist stays a lookup miss; one that exists and will not open is a load failure.
    private static SentinelException LoadFailure(string solutionPath, string detail) => Path.Exists(solutionPath)
        ? new SolutionLoadFailedException($"Solution '{Path.GetFileName(solutionPath)}' failed to load: {detail}")
        : new NotFoundException($"Solution '{solutionPath}' failed to load: {detail}", missingTargetKind: MissingTargetKinds.File, missingTargetName: solutionPath);

    // The block reason shown to the caller: path-free first lines of the load errors. The server log holds them in full.
    private string DescribeLoadErrors()
    {
        const int shown = 3;
        var errors = _workspaceLoadErrors.Select(WorkspaceReloadCause.Sanitize).Distinct().ToList();
        if (errors.Count == 0)
        {
            return "no projects were found.";
        }

        var rest = errors.Count > shown ? $" ({errors.Count - shown} more in the server log.)" : "";
        return string.Join(" ", errors.Take(shown)) + rest;
    }
}
