// The McpServerStatus half of Tests.Tools.Basic's RoleInjectionTests: built from the production registration, every
// role-typed field of ServerStatusTools must be the container's PersistentWorkspaceManager, and it must have one.

using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Support.Basic;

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
        typeof(IWorkspaceDrift),
        typeof(IWorkspaceStatusReporter),
        typeof(ISolutionCandidateSource),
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

        var roleFields = typeof(ServerStatusTools)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(field => RoleTypes.Contains(field.FieldType))
            .ToList();

        Assert.That(roleFields, Is.Not.Empty, "ServerStatusTools has no role-typed field");
        foreach (var field in roleFields)
        {
            var value = field.GetValue(tools);
            Assert.That(value, Is.Not.Null, $"role field of type {field.FieldType.Name} is null");
            Assert.That(value, Is.SameAs(RoleHolder.For(field.FieldType, manager)),
                $"role field of type {field.FieldType.Name} is not wired to the manager's role holder");
        }
    }
}
