using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Advanced;

// Delegates toSupport.Basic.TestTools (Basic tool classes) and Battery.Advanced.TestToolsAdvanced (Advanced tool classes).
// TODO: no callers since the tool tests moved onto services (plan_tool_tests_codemod_retarget Step 11): CreateAdvancedRefactoringTools, CreateCoreRefactoringTools, CreateRefactoringExtractionDocsTools, CreateTypedMemberTools, CreateRefactoringStructuralTools, CreateRefactoringSignatureTools, CreateQualityTools, CreateIntelligenceTools, CreateSymbolRelationshipTools, CreateSymbolNavigationTools, CreateScanTools.
internal static class BatteryToolFactory
{
    internal static AdvancedRefactoringTools CreateAdvancedRefactoringTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.AdvancedRefactoringTools(workspaceManager);
    }

    internal static CoreRefactoringTools CreateCoreRefactoringTools(IWorkspaceManager workspaceManager)
    {
        return Support.Basic.TestTools.CoreRefactoringTools(workspaceManager);
    }

    internal static GenerationTools CreateGenerationTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.GenerationTools(workspaceManager);
    }

    internal static RefactoringExtractionDocsTools CreateRefactoringExtractionDocsTools(IWorkspaceManager workspaceManager) => Support.Basic.TestTools.RefactoringExtractionDocsTools(workspaceManager);

    internal static TypedMemberTools CreateTypedMemberTools(IWorkspaceManager workspaceManager) => Support.Basic.TestTools.TypedMemberTools(workspaceManager);

    internal static RefactoringStructuralTools CreateRefactoringStructuralTools(IWorkspaceManager workspaceManager) => Support.Basic.TestTools.RefactoringStructuralTools(workspaceManager);

    internal static RefactoringSignatureTools CreateRefactoringSignatureTools(IWorkspaceManager workspaceManager) => Support.Basic.TestTools.RefactoringSignatureTools(workspaceManager);

    internal static QualityTools CreateQualityTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.QualityTools(workspaceManager);
    }

    internal static IntelligenceTools CreateIntelligenceTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.IntelligenceTools(workspaceManager);
    }

    internal static SymbolRelationshipTools CreateSymbolRelationshipTools(IWorkspaceManager workspaceManager) => Support.Basic.TestTools.SymbolRelationshipTools(workspaceManager);

    internal static SymbolNavigationTools CreateSymbolNavigationTools(IWorkspaceManager workspaceManager) => Support.Basic.TestTools.SymbolNavigationTools(workspaceManager);

    internal static ScanTools CreateScanTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ScanTools(workspaceManager);
    }
}
