using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>Opens a fresh MSBuild workspace beside the live one and swaps it into the kernel; shared by the reload variants (and the swap by the explicit load).</summary>
internal sealed class WorkspaceOpenAndSwap(WorkspaceKernel kernel, WorkspaceLoadTracker loadTracker, FileBaseline fileBaseline, IWorkspaceWarmup? warmup, StructuralBaselineRecorder structuralBaseline, ILogger logger)
{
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

    // Step order matters: hashes are recorded before anything is swapped,
    // so a throw leaves the old state intact; the old workspace is disposed last.
    internal void SwapInFreshWorkspaceLocked(WorkspaceWriteScope scope, MSBuildWorkspace newWorkspace, Solution newSolution, bool pruneInternalChanges, bool clearReloadFailure = true)
    {
        // TODO: hypothesis (INBOX 2026-12-22 03:00 swap-time hashes): hashes are recorded at swap time, after the MSBuild open, so a project file edited between open and swap is baselined with the newer content and its change is never seen as drift.
        _structuralBaseline.RecordStructuralFileHashes(scope, newSolution);

        var old = _kernel.Workspace;
        _kernel.SetWorkspace(scope, newWorkspace);
        _kernel.Publish(scope, newSolution);

        _warmup?.OnWorkspaceSwapped();

        _kernel.MarkLoadedAt(scope, DateTime.UtcNow);
        _kernel.BumpVersion(scope);

        if (pruneInternalChanges)
        {
            _fileBaseline.PruneExpired();
        }

        if (clearReloadFailure)
        {
            // A successful reload swap is a successful full load; LoadSolutionAsync passes clearReloadFailure: false
            // and sets the field itself on full success.
            _kernel.MarkSuccessfulLoad(scope, DateTime.UtcNow);
            _loadTracker.ClearReloadFailure();
        }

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
    }
}
