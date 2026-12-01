using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests;

/// <summary>Tests for WorkspaceRoles.Of, the static role lookup over IWorkspaceManager.</summary>
[TestFixture]
public class WorkspaceRolesTests
{
    [Test]
    public void Of_OnManager_ReturnsSameInstanceForEachOptionalRole()
    {
        using var manager = Battery.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);

        Assert.That(WorkspaceRoles.Of<IWorkspaceReloadFailureProvider>(manager), Is.SameAs(manager));
        Assert.That(WorkspaceRoles.Of<IEditAttributionLedgerProvider>(manager), Is.SameAs(manager));
        Assert.That(WorkspaceRoles.Of<IEditEffectIndexProvider>(manager), Is.SameAs(manager));
        Assert.That(WorkspaceRoles.Of<IEdgeGateLeaseSource>(manager), Is.SameAs(manager));
        Assert.That(WorkspaceRoles.Of<IBackgroundReloadSource>(manager), Is.SameAs(manager));
    }

    [Test]
    public void Of_OnFake_ReturnsNull()
    {
        using var fake = FakeWorkspaceManager.ReadOnly();

        Assert.That(WorkspaceRoles.Of<IWorkspaceReloadFailureProvider>(fake), Is.Null);
        Assert.That(WorkspaceRoles.Of<IEditAttributionLedgerProvider>(fake), Is.Null);
        Assert.That(WorkspaceRoles.Of<IEditEffectIndexProvider>(fake), Is.Null);
        Assert.That(WorkspaceRoles.Of<IEdgeGateLeaseSource>(fake), Is.Null);
        Assert.That(WorkspaceRoles.Of<IBackgroundReloadSource>(fake), Is.Null);
    }

    [Test]
    public void Of_Null_ReturnsNull()
    {
        Assert.That(WorkspaceRoles.Of<IWorkspaceReloadFailureProvider>(null), Is.Null);
        Assert.That(WorkspaceRoles.Of<IEditAttributionLedgerProvider>(null), Is.Null);
        Assert.That(WorkspaceRoles.Of<IEditEffectIndexProvider>(null), Is.Null);
        Assert.That(WorkspaceRoles.Of<IEdgeGateLeaseSource>(null), Is.Null);
        Assert.That(WorkspaceRoles.Of<IBackgroundReloadSource>(null), Is.Null);
    }
}
