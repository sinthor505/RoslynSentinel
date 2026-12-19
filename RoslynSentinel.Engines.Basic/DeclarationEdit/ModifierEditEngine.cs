using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Basic.DeclarationEdit;

/// <summary>Edits modifiers.</summary>
public class ModifierEditEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ModifierEditEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }
}
