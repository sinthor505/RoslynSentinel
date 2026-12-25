using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>Status role of the workspace manager: health components, load errors and the workspace status summary.</summary>
internal sealed class WorkspaceStatusReporter(WorkspaceKernel kernel, WorkspaceLoadTracker loadTracker, SolutionLoader loader) : IWorkspaceStatusReporter
{
    private readonly WorkspaceKernel _kernel = kernel;
    private readonly WorkspaceLoadTracker _loadTracker = loadTracker;
    private readonly SolutionLoader _loader = loader;

    public List<string> GetWorkspaceLoadErrors() => _loader.GetWorkspaceLoadErrors();

    public HealthComponents GetHealthComponents()
        => WorkspaceStatusBuilder.BuildHealthComponents();

    public WorkspaceStatus GetWorkspaceStatus()
    {
        // Compute staleness: count workspace documents whose on-disk file is newer than
        // the last successful load (not the kernel's loaded-at time, which in-memory folds bump). A file we folded after that load
        // is judged against its own fold time.
        var sampleStaleFiles = new List<string>();
        int staleCount = 0;
        if (_kernel.Solution != null && _kernel.LastSuccessfulLoadUtc is { } loadedUtc)
        {
            foreach (var doc in _kernel.Solution.Projects.SelectMany(p => p.Documents))
            {
                var path = doc.FilePath;
                if (path == null || !_kernel.FileSystem.FileExists(path))
                {
                    continue;
                }

                var baseline = _loadTracker.TryGetFoldedAt(PathKeys.Of(path), out var foldedAt) && foldedAt > loadedUtc ? foldedAt : loadedUtc;
                if (_kernel.FileSystem.GetLastWriteTimeUtc(path) > baseline)
                {
                    staleCount++;
                    if (sampleStaleFiles.Count < 5)
                    {
                        sampleStaleFiles.Add(path);
                    }
                }
            }
        }

        return new WorkspaceStatus(
            State: _kernel.Solution != null ? 2 : 0,
            SolutionLoaded: _kernel.Solution != null,
            SolutionPath: _kernel.SolutionPath,
            ProjectCount: _kernel.Solution?.ProjectIds.Count ?? 0,
            DocumentCount: _kernel.Solution?.Projects.SelectMany(p => p.Documents).Count() ?? 0,
            LastLoadedAt: _kernel.LastLoadedAt == DateTime.MinValue ? null : _kernel.LastLoadedAt,
            StaleDocumentCount: staleCount,
            RequiresReload: staleCount > 0,
            SampleStaleFiles: sampleStaleFiles.Count > 0 ? sampleStaleFiles : null
        );
    }
}
