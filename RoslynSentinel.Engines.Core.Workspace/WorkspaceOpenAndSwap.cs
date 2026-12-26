using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>Opens a fresh MSBuild workspace beside the live one and swaps it into the kernel; shared by the reload variants (and the swap by the explicit load).</summary>
internal sealed class WorkspaceOpenAndSwap(WorkspaceKernel kernel, WorkspaceLoadTracker loadTracker, FileBaseline fileBaseline, IWorkspaceWarmup? warmup, StructuralBaselineRecorder structuralBaseline, Func<DebouncedFileWatcher> watcher, ILogger logger)
{
    // A lambda over the watcher field: the watcher is built after this helper.
    private readonly Func<DebouncedFileWatcher> _watcher = watcher;

    // Open order. Swaps happen under the write lock; a failure may be noted outside it, hence the interlocked maximum.
    private long _openSequence;
    private long _swappedSequence;
    private long _failedSequence;

    private readonly WorkspaceKernel _kernel = kernel;
    private readonly WorkspaceLoadTracker _loadTracker = loadTracker;
    private readonly FileBaseline _fileBaseline = fileBaseline;
    private readonly IWorkspaceWarmup? _warmup = warmup;
    private readonly StructuralBaselineRecorder _structuralBaseline = structuralBaseline;
    private readonly ILogger _logger = logger;

    // Test seam so tests can make the MSBuild open throw; default is the real open.
    internal Func<MSBuildWorkspace, string, CancellationToken, Task<Solution>> OpenSolutionOverride { get; set; } = static (ws, path, ct) => ws.OpenSolutionAsync(path, null, ct);

    // The MSBuild properties every open uses (suppress NuGet audit NU1901-NU1904, which blocks design-time loads). A new dictionary per call.
    internal static Dictionary<string, string> CreateMsBuildProperties()
    {
        return new Dictionary<string, string>
        {
            { "NuGetAudit", "false" },
            { "NuGetAuditLevel", "critical" }
        };
    }

    // No lock needed; the old workspace is never touched here.
    internal async Task<OpenedWorkspace> OpenFreshWorkspaceAsync(string solutionPath, CancellationToken cancellationToken)
    {
        // Same MSBuild properties as LoadSolutionAsync so NuGet audit (NU1901-NU1904) does not block loading.
        var workspace = MSBuildWorkspace.Create(CreateMsBuildProperties());
        var projectFailures = new ProjectLoadFailureCollector();
        workspace.RegisterWorkspaceFailedHandler(d =>
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning("Refresh error: {Message}", d.Diagnostic.Message);
            }
            projectFailures.Observe(d.Diagnostic);
        });

        try
        {
            var solution = await OpenSolutionOverride(workspace, solutionPath, cancellationToken);
            if (projectFailures.HasFailures)
            {
                // MSBuildWorkspace reports an unparseable or missing project file only through WorkspaceFailed and still
                // returns a solution in which that project has no documents, so the open does not throw. Fail the reload
                // here instead: the callers keep the previous (complete) workspace, record the failure, and the debounce
                // path retries once. A swap would silently drop the project's documents.
                throw new ProjectLoadFailedException(projectFailures.Describe());
            }

            return new OpenedWorkspace(workspace, solution);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    // Call before the MSBuild open starts; extraPaths are the changes that triggered it, when known.
    internal OpenTicket BeginOpen(string solutionPath, IEnumerable<string>? extraPaths = null)
    {
        var sequence = Interlocked.Increment(ref _openSequence);
        return new OpenTicket(sequence, solutionPath, _structuralBaseline.CaptureBeforeOpen(solutionPath, extraPaths ?? []));
    }

    // An open that produced nothing to swap in. An older open that succeeds later keeps the recorded failure.
    internal void NoteOpenFailed(OpenTicket ticket)
    {
        var seen = Volatile.Read(ref _failedSequence);
        while (seen < ticket.Sequence)
        {
            var previous = Interlocked.CompareExchange(ref _failedSequence, ticket.Sequence, seen);
            if (previous == seen)
            {
                return;
            }

            seen = previous;
        }
    }

    // True when the open's outcome is obsolete: a newer open already swapped, or another solution has been loaded since.
    // Stable only under the write lock.
    internal bool IsSuperseded(OpenTicket ticket)
        => ticket.Sequence < Volatile.Read(ref _swappedSequence)
           || (_kernel.SolutionPath is { } current && !SolutionPathResolver.IsSameSolutionFile(ticket.SolutionPath, current));

    // Swaps the opened solution into the kernel, unless it is superseded: then the new workspace is disposed, nothing else
    // changes and false is returned. An explicit load replaces the whole file-state baseline and re-creates the watchers;
    // a reload overlays the baseline and keeps the watchers of unchanged roots. The explicit load records its own
    // success and clears the reload failure itself.
    // Step order matters: hashes are recorded before anything is swapped, the old workspace is disposed last.
    internal bool TrySwapInLocked(WorkspaceWriteScope scope, MSBuildWorkspace newWorkspace, Solution newSolution, OpenTicket ticket, bool pruneInternalChanges, bool explicitLoad)
    {
        if (IsSuperseded(ticket))
        {
            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Discarding a superseded open of {SlnPath}.", ticket.SolutionPath);
            }

            newWorkspace.Dispose();
            return false;
        }

        // A newer open failed: this result is still the newest that works, but the workspace stays flagged.
        var newerOpenFailed = ticket.Sequence < Volatile.Read(ref _failedSequence);
        _structuralBaseline.RecordLoadedFileHashes(scope, newSolution, ticket, replaceAll: explicitLoad, includeStructural: !newerOpenFailed);

        var old = _kernel.Workspace;
        _kernel.SetWorkspace(scope, newWorkspace);
        _kernel.Publish(scope, newSolution);
        Volatile.Write(ref _swappedSequence, ticket.Sequence);

        _warmup?.OnWorkspaceSwapped();

        _kernel.MarkLoadedAt(scope, DateTime.UtcNow);
        _kernel.BumpVersion(scope);

        if (pruneInternalChanges)
        {
            _fileBaseline.PruneExpired();
        }

        if (!explicitLoad && !newerOpenFailed)
        {
            // A successful reload swap is a successful full load.
            _kernel.MarkSuccessfulLoad(scope, DateTime.UtcNow);
            _loadTracker.ClearReloadFailure();
        }

        WatchSolutionRoots(newSolution, recreate: explicitLoad);

        try
        {
            old?.Dispose();
        }
        catch (Exception ex)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Disposing the replaced workspace failed");
            }
        }

        return true;
    }

    // Watches the solution directory and every project directory outside it (a linked or "..\" referenced project), whose edits
    // would otherwise never be seen. recreate disposes every watcher first; without it the watchers of roots that stay run on,
    // so a reload opens no missed-event window.
    private void WatchSolutionRoots(Solution solution, bool recreate)
    {
        var watcher = _watcher();
        if (recreate)
        {
            watcher.ClearRoots();
        }

        var solutionDirectory = Path.GetDirectoryName(_kernel.SolutionPath);
        if (string.IsNullOrEmpty(solutionDirectory) || !_kernel.FileSystem.DirectoryExists(solutionDirectory))
        {
            return;
        }

        var projectDirectories = solution.Projects
            .Select(p => p.FilePath)
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => Path.GetDirectoryName(p!))
            .Where(d => !string.IsNullOrEmpty(d))
            .Select(d => d!);
        var roots = WatcherPathFilters.ComputeOutOfTreeRoots(solutionDirectory, projectDirectories)
            .Where(_kernel.FileSystem.DirectoryExists)
            .Prepend(solutionDirectory)
            .ToList();

        var watched = new HashSet<string>(watcher.WatchedRoots, StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots.Where(r => !watched.Contains(r)))
        {
            try
            {
                watcher.AddRoot(root);
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Watching directory: {Directory}", root);
                }
            }
            catch (Exception ex)
            {
                // The swap already happened, so this cannot fail the load.
                if (_logger.IsEnabled(LogLevel.Error))
                {
                    _logger.LogError(ex, "Failed to set up watcher for directory {Directory}; changes under it are not detected until the next solution load.", root);
                }
            }
        }

        watcher.RemoveRootsExcept(roots);
    }
}
