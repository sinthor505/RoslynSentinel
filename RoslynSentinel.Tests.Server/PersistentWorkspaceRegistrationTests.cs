using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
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
        typeof(IEolResolver),           // inherited through IWorkspaceMutator/IWorkspaceReader, not a role
        typeof(RoslynSentinel.Engines.Core.WorkspaceManagement.IFileSystemSource), // services reach it through IWorkspaceManager, never from DI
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
    public void ScopedOperationLedger_ResolvesToTheManagersAccessorObject()
    {
        var provider = TestServiceProviderBuilder.BuildWithRealWorkspace();
        var manager = provider.GetRequiredService<PersistentWorkspaceManager>();

        Assert.That(provider.GetService<IScopedOperationLedger>(), Is.Not.Null);
        Assert.That(provider.GetService<IScopedOperationLedger>(), Is.SameAs(manager.OperationLedger));

        var fake = FakeWorkspaceManager.ReadOnly();
        var fakeProvider = new ServiceCollection().AddWorkspaceRoles(fake).BuildServiceProvider();

        Assert.That(fakeProvider.GetService<IScopedOperationLedger>(), Is.Not.Null);
        Assert.That(fakeProvider.GetService<IScopedOperationLedger>(), Is.SameAs(fake.OperationLedger));
    }

    [Test]
    public void SymbolResolver_ResolvesToTheManagersAccessorObject()
    {
        var provider = TestServiceProviderBuilder.BuildWithRealWorkspace();
        var manager = provider.GetRequiredService<PersistentWorkspaceManager>();

        Assert.That(provider.GetService<ISymbolResolver>(), Is.Not.Null);
        Assert.That(provider.GetService<ISymbolResolver>(), Is.SameAs(manager.Symbols));

        var fake = FakeWorkspaceManager.ReadOnly();
        var fakeProvider = new ServiceCollection().AddWorkspaceRoles(fake).BuildServiceProvider();

        Assert.That(fakeProvider.GetService<ISymbolResolver>(), Is.Not.Null);
        Assert.That(fakeProvider.GetService<ISymbolResolver>(), Is.SameAs(fake.Symbols));
    }

    [Test]
    public void DriftStatusAndCandidates_ResolveToTheManagersObjects()
    {
        var provider = TestServiceProviderBuilder.BuildWithRealWorkspace();
        var manager = provider.GetRequiredService<PersistentWorkspaceManager>();

        Assert.That(provider.GetService<IWorkspaceDrift>(), Is.Not.Null);
        Assert.That(provider.GetService<IWorkspaceDrift>(), Is.SameAs(manager.Drift));
        Assert.That(provider.GetService<IWorkspaceStatusReporter>(), Is.Not.Null);
        Assert.That(provider.GetService<IWorkspaceStatusReporter>(), Is.SameAs(manager.Status));
        Assert.That(provider.GetService<ISolutionCandidateSource>(), Is.Not.Null);
        Assert.That(provider.GetService<ISolutionCandidateSource>(), Is.SameAs(manager.Candidates));
    }

    [Test]
    public void LoadAndEditRoles_ResolveNonNullForFake()
    {
        var fake = FakeWorkspaceManager.ReadOnly();
        var provider = new ServiceCollection().AddWorkspaceRoles(fake).BuildServiceProvider();

        Assert.That(provider.GetService<IWorkspaceReloadFailureProvider>(), Is.Not.Null);
        Assert.That(provider.GetService<IWorkspaceReloadFailureProvider>(), Is.SameAs(fake.LoadTracking));
        Assert.That(provider.GetService<IBackgroundReloadSource>(), Is.Not.Null);
        Assert.That(provider.GetService<IBackgroundReloadSource>(), Is.SameAs(fake.LoadTracking));
        Assert.That(provider.GetService<IEdgeGateLeaseSource>(), Is.Not.Null);
        Assert.That(provider.GetService<IEdgeGateLeaseSource>(), Is.SameAs(fake.LoadTracking));
        Assert.That(provider.GetService<IEditAttributionLedgerProvider>(), Is.Not.Null);
        Assert.That(provider.GetService<IEditAttributionLedgerProvider>(), Is.SameAs(fake.EditAttribution));
        Assert.That(provider.GetService<IEditEffectIndexProvider>(), Is.Not.Null);
        Assert.That(provider.GetService<IEditEffectIndexProvider>(), Is.SameAs(fake.EditAttribution));
    }

    [Test]
    public void FiveRoles_ResolveToTheManagersAccessorObjects()
    {
        var provider = TestServiceProviderBuilder.BuildWithRealWorkspace();
        var manager = provider.GetRequiredService<PersistentWorkspaceManager>();

        var pwmRoles = new (Type Role, object Accessor)[]
        {
            (typeof(IManualCircuitBreaker), manager.Breakers.Manual),
            (typeof(IAutomaticCircuitBreaker), manager.Breakers.Orientation),
            (typeof(IUnrecoverableBreaker), manager.Breakers.Unrecoverable),
            (typeof(IRateLimiter), manager.RateLimiter),
            (typeof(IObservedContentLedger), manager.ObservedContent),
        };
        foreach (var (type, accessor) in pwmRoles)
        {
            Assert.That(provider.GetService(type), Is.Not.Null, type.Name);
            Assert.That(provider.GetService(type), Is.SameAs(accessor), type.Name);
        }

        var fake = FakeWorkspaceManager.ReadOnly();
        var fakeProvider = new ServiceCollection().AddWorkspaceRoles(fake).BuildServiceProvider();

        var fakeRoles = new (Type Role, object Accessor)[]
        {
            (typeof(IManualCircuitBreaker), fake.Breakers.Manual),
            (typeof(IAutomaticCircuitBreaker), fake.Breakers.Orientation),
            (typeof(IUnrecoverableBreaker), fake.Breakers.Unrecoverable),
            (typeof(IRateLimiter), fake.RateLimiter),
            (typeof(IObservedContentLedger), fake.ObservedContent),
        };
        foreach (var (type, accessor) in fakeRoles)
        {
            Assert.That(fakeProvider.GetService(type), Is.Not.Null, type.Name);
            Assert.That(fakeProvider.GetService(type), Is.SameAs(accessor), type.Name);
        }
    }

    [Test]
    public void LoadAndEditRoles_ResolveToLoadTrackingAndEditAttribution()
    {
        var provider = TestServiceProviderBuilder.BuildWithRealWorkspace();
        var manager = provider.GetRequiredService<PersistentWorkspaceManager>();

        Assert.That(provider.GetService<IWorkspaceReloadFailureProvider>(), Is.Not.Null);
        Assert.That(provider.GetService<IWorkspaceReloadFailureProvider>(), Is.SameAs(manager.LoadTracking));
        Assert.That(provider.GetService<IBackgroundReloadSource>(), Is.Not.Null);
        Assert.That(provider.GetService<IBackgroundReloadSource>(), Is.SameAs(manager.LoadTracking));
        Assert.That(provider.GetService<IEdgeGateLeaseSource>(), Is.Not.Null);
        Assert.That(provider.GetService<IEdgeGateLeaseSource>(), Is.SameAs(manager.LoadTracking));
        Assert.That(provider.GetService<IEditAttributionLedgerProvider>(), Is.Not.Null);
        Assert.That(provider.GetService<IEditAttributionLedgerProvider>(), Is.SameAs(manager.EditAttribution));
        Assert.That(provider.GetService<IEditEffectIndexProvider>(), Is.Not.Null);
        Assert.That(provider.GetService<IEditEffectIndexProvider>(), Is.SameAs(manager.EditAttribution));
    }

    // Pins Q6/Q16/Q17 of plan_pwm_p2_role_interface_removal: no role interface is inherited by IWorkspaceManager or PersistentWorkspaceManager.
    [Test]
    public void IWorkspaceManager_InheritsNoneOfTheFiveRoleInterfaces()
    {
        var roles = new[] { typeof(IManualCircuitBreaker), typeof(IAutomaticCircuitBreaker), typeof(IUnrecoverableBreaker), typeof(IRateLimiter), typeof(IObservedContentLedger) };
        foreach (var role in roles)
        {
            Assert.That(typeof(IWorkspaceManager).GetInterfaces(), Does.Not.Contain(role), "IWorkspaceManager: " + role.Name);
            Assert.That(typeof(PersistentWorkspaceManager).GetInterfaces(), Does.Not.Contain(role), "PersistentWorkspaceManager: " + role.Name);
        }
    }

    // Pins plan_pwm_p2_followup_ledger_and_symbol_resolver Step 8 (T3): the scoped ledger and symbol resolver are reached through accessors, not inherited.
    [Test]
    public void IWorkspaceManager_AndPwm_InheritNeitherLedgerNorResolverInterface()
    {
        var roles = new[] { typeof(IScopedOperationLedger), typeof(ISymbolResolver) };
        foreach (var role in roles)
        {
            Assert.That(typeof(IWorkspaceManager).GetInterfaces(), Does.Not.Contain(role), "IWorkspaceManager: " + role.Name);
            Assert.That(typeof(PersistentWorkspaceManager).GetInterfaces(), Does.Not.Contain(role), "PersistentWorkspaceManager: " + role.Name);
            Assert.That(typeof(FakeWorkspaceManager).GetInterfaces(), Does.Not.Contain(role), "FakeWorkspaceManager: " + role.Name);
        }
    }
}
