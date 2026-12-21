using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Tests.Tools.Advanced;

// Delegates to Support.Advanced.TestToolsAdvanced. Only the factories with callers remain; the other tool tests run on services.
internal static class BatteryToolFactory
{
    internal static GenerationTools CreateGenerationTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.GenerationTools(workspaceManager);
    }
}
