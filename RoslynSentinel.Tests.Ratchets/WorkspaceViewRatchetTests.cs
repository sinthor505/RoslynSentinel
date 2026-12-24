using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Ratchets;

// Every interface PersistentWorkspaceManager declares, apart from IDisposable, must be a view of the workspace
// (marked [WorkspaceView]). Extra work goes to a role object behind an accessor, not to an interface on the manager.
[TestFixture]
[Category("WorkspaceViewRatchet")]
[Category("Ratchet")]
public class WorkspaceViewRatchetTests
{
    [Test]
    public void EveryManagerInterfaceExceptIDisposable_IsMarkedAsView()
    {
        var interfaces = typeof(PersistentWorkspaceManager).GetInterfaces()
            .Where(type => type != typeof(IDisposable))
            .ToArray();

        var unmarked = interfaces
            .Where(type => !type.IsDefined(typeof(WorkspaceViewAttribute), inherit: false))
            .Select(type => type.Name)
            .ToArray();

        Assert.That(interfaces, Is.Not.Empty);
        Assert.That(unmarked, Is.Empty);
    }
}
