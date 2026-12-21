// Construction factory for the *Service classes the Tools.Basic classes hold; the Advanced counterpart is
// TestServicesAdvanced in Tests.Support.Advanced. No per-service methods: see TestTools.ToolContainer for the registrations.

using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Tests.Support.Basic;

public static class TestServices
{
    /// <summary>
    /// The registered instance from a fresh <see cref="TestTools.ToolContainer"/>, or, for a type the server does not
    /// register, one built from that container with ActivatorUtilities. The container is not disposed (see TestEngines).
    /// </summary>
    public static T Create<T>(IWorkspaceManager workspaceManager, Action<IServiceCollection>? configure = null)
        where T : notnull
    {
        ServiceProvider provider = TestTools.ToolContainer(workspaceManager, configure);

        return provider.GetService<T>() ?? ActivatorUtilities.CreateInstance<T>(provider);
    }
}
