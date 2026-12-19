using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Basic.DeclarationEdit;

/// <summary>Edits base types.</summary>
public class BaseTypeEditEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public BaseTypeEditEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }
}
