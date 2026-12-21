// Construction factory for the *Service classes the Tools.Advanced classes hold (and, through the same container, the
// Basic ones); counterpart of TestServices in Tests.Support.Basic. No per-service methods.

using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Tests.Support.Advanced;

public static class TestServicesAdvanced
{
    /// <summary>
    /// The registered instance from a fresh <see cref="TestToolsAdvanced.ToolContainer"/>, or, for a type the server does
    /// not register, one built from that container with ActivatorUtilities. The container is not disposed.
    /// CommentingService (through CommentingEngine) needs an ILlmClient, which is host state: pass a fake through
    /// <paramref name="configure"/>, e.g. services.AddSingleton&lt;ILlmClient&gt;(fake).
    /// </summary>
    public static T Create<T>(IWorkspaceManager workspaceManager, Action<IServiceCollection>? configure = null)
        where T : notnull
    {
        ServiceProvider provider = TestToolsAdvanced.ToolContainer(workspaceManager, configure);

        return provider.GetService<T>() ?? ActivatorUtilities.CreateInstance<T>(provider);
    }
}
