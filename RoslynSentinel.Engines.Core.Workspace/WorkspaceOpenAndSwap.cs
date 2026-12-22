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
        throw new NotImplementedException(); // TODO: implement (Step 4)
    }

    // No lock needed; the old workspace is never touched here.
    internal Task<OpenedWorkspace> OpenFreshWorkspaceAsync(string solutionPath, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4)
    }

    // Step order matters: hashes are recorded before anything is swapped,
    // so a throw leaves the old state intact; the old workspace is disposed last.
    internal void SwapInFreshWorkspaceLocked(WorkspaceWriteScope scope, MSBuildWorkspace newWorkspace, Solution newSolution, bool pruneInternalChanges, bool clearReloadFailure = true)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4)
    }
}
