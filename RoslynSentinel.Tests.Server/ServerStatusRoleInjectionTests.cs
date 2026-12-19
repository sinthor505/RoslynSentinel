// The McpServerStatus half of Tests.Tools.Basic's RoleInjectionTests: built from the production registration, every
// role-typed field of ServerStatusTools must be the container's PersistentWorkspaceManager, and it must have one.

using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Server.Advanced.ServerControl;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("RoleInjection")]
public class ServerStatusRoleInjectionTests
{
    private static readonly Type[] RoleTypes =
    {
        typeof(IWorkspaceReloadFailureProvider),
        typeof(IEditAttributionLedgerProvider),
        typeof(IEditEffectIndexProvider),
        typeof(IEdgeGateLeaseSource),
        typeof(IBackgroundReloadSource),
    };

    [Test]
    public void ProductionContainer_InjectsRolesIntoServerStatusTools()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelToolServicesBasic();
        using var provider = services.BuildServiceProvider();

        var manager = provider.GetRequiredService<PersistentWorkspaceManager>();
        var none = new HashSet<string>();
        var activeSurface = new ActiveToolSurface("test", none, none, new HashSet<string>(), new HashSet<string>(), null);
        var tools = ActivatorUtilities.CreateInstance<ServerStatusTools>(provider, activeSurface, new StoppedByScriptMarker(WasFound: false, Details: null));

        var roleValues = typeof(ServerStatusTools)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(field => RoleTypes.Contains(field.FieldType))
            .Select(field => field.GetValue(tools))
            .ToList();

        Assert.That(roleValues, Is.Not.Empty, "ServerStatusTools has no role-typed field");
        Assert.That(roleValues, Is.All.SameAs(manager), "a role field is not wired to the container's PersistentWorkspaceManager");
    }
}
