using Microsoft.Extensions.Logging;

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

    // The resolved path of the last load request, kept whether or not the load succeeds; offered again as a candidate (PWM.GetSolutionCandidates reads it).
#pragma warning disable CS0649 // TODO: remove with the Step 5 body move, which assigns the field
    private string? _lastRequestedSolutionPath;
#pragma warning restore CS0649

    internal string? LastRequestedSolutionPath => Volatile.Read(ref _lastRequestedSolutionPath);

    internal List<string> GetWorkspaceLoadErrors()
    {
        throw new NotImplementedException(); // TODO: implement (Step 5)
    }

    internal Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, TimeSpan timeout, WorkspaceReloadTriggerKind trigger, Task? startAfter, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO: implement (Step 5)
    }

    internal void SetupWatcher(string directory)
    {
        throw new NotImplementedException(); // TODO: implement (Step 5)
    }

    internal void SetupOutOfTreeWatchers(string solutionDirectory)
    {
        throw new NotImplementedException(); // TODO: implement (Step 5)
    }
}
