using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.ProjectStructure;

/// <summary>Read-only views of the loaded solution's project structure (dependencies, target frameworks).</summary>
public class ProjectStructureReader
{
    private readonly IWorkspaceManager _workspaceManager;

    public ProjectStructureReader(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }
}
