using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Basic.DeclarationEdit;

/// <summary>Edits enum members.</summary>
public class EnumMemberEditEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;

    public EnumMemberEditEngine(IWorkspaceManager workspaceManager, SymbolNavigationEngine symbolNavigationEngine)
    {
        _workspaceManager = workspaceManager;
        _symbolNavigationEngine = symbolNavigationEngine;
    }
}
