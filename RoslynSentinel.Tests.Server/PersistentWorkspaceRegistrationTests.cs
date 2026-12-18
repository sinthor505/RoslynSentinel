using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class PersistentWorkspaceRegistrationTests
{
    // Interfaces that PersistentWorkspaceManager implements but that are not forwarded as manager-typed roles.
    private static readonly HashSet<Type> ExcludedFromRoleForwarding = new()
    {
        typeof(IDisposable),            // lifetime, not a role
        typeof(IScopedOperationLedger), // deliberately unregistered: PWM's ctor takes it, a forward would be circular (D7)
        typeof(ICircuitBreaker),        // inherited by the three breaker roles; PWM's implementation throws "Ambiguous"
        typeof(IEolResolver),           // inherited through IWorkspaceMutator/IWorkspaceReader, not a role
        typeof(IManualCircuitBreaker),  // served from an accessor object, not the manager (Step 4)
        typeof(IAutomaticCircuitBreaker), // served from an accessor object, not the manager (Step 4)
        typeof(IUnrecoverableBreaker),  // served from an accessor object, not the manager (Step 4)
        typeof(IRateLimiter),           // served from an accessor object, not the manager (Step 4)
        typeof(IObservedContentLedger), // served from an accessor object, not the manager (Step 4)
    };

    // Roles that FakeWorkspaceManager does not implement, so AddWorkspaceRoles(fake) registers them as null.
    private static readonly Type[] RolesTheFakeLacks =
    {
        typeof(IEditAttributionLedgerProvider),
        typeof(IEditEffectIndexProvider),
        typeof(IEdgeGateLeaseSource),
        typeof(IBackgroundReloadSource),
    };

    [Test]
    public void EveryRoleInterface_ResolvesToManagerSingleton()
    {
        var provider = TestServiceProviderBuilder.BuildWithRealWorkspace();
        var manager = provider.GetRequiredService<PersistentWorkspaceManager>();

        var roles = typeof(PersistentWorkspaceManager).GetInterfaces()
            .Where(type => !ExcludedFromRoleForwarding.Contains(type))
            .ToList();

        Assert.That(roles, Is.Not.Empty);
        foreach (var type in roles)
        {
            Assert.That(provider.GetService(type), Is.SameAs(manager), type.Name);
        }
    }

    [Test]
    public void ScopedOperationLedger_IsNotRegistered()
    {
        var provider = TestServiceProviderBuilder.BuildWithRealWorkspace();

        Assert.That(provider.GetService<IScopedOperationLedger>(), Is.Null);
    }

    [Test]
    public void FakeContainer_RolesTheFakeLacks_ResolveNull()
    {
        var fake = FakeWorkspaceManager.ReadOnly();
        var provider = new ServiceCollection().AddWorkspaceRoles(fake).BuildServiceProvider();

        AssertFakeLacksRolesResolveNull(provider);
        Assert.That(provider.GetService<IWorkspaceManager>(), Is.SameAs(fake));
    }

    [Test]
    public void FakeBuilderContainer_RolesTheFakeLacks_ResolveNull()
    {
        var provider = TestServiceProviderBuilder.Build();

        AssertFakeLacksRolesResolveNull(provider);
        Assert.That(provider.GetService<IWorkspaceManager>(), Is.InstanceOf<FakeWorkspaceManager>());
    }

    private static void AssertFakeLacksRolesResolveNull(IServiceProvider provider)
    {
        foreach (var type in RolesTheFakeLacks)
        {
            Assert.That(provider.GetService(type), Is.Null, type.Name);
        }
    }
}
