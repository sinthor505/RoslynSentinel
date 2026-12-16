using System.Threading;
using System.Threading.Tasks;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pins the IWorkspaceReader.TryGetSolutionAsync default member: null only for SolutionNotLoadedException, the loaded
// solution unchanged, and every other failure (SolutionLoadTimeoutException) escapes to the caller.
[TestFixture]
public class TryGetSolutionTests
{
    [Test]
    public async Task NoSolution_ReturnsNull()
    {
        // A fresh FakeWorkspaceManager has no CurrentSolution, so GetSolutionAsync throws SolutionNotLoadedException.
        using var manager = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        IWorkspaceReader reader = manager;

        var result = await reader.TryGetSolutionAsync(ReadSource.Committed, CancellationToken.None);

        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task Loaded_ReturnsTheSolution()
    {
        using var workspace = InMemoryWorkspace.Create(("Shapes.cs", "namespace Shapes; public class R { }"));
        IWorkspaceReader reader = workspace.Manager;
        var expected = await reader.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);

        var result = await reader.TryGetSolutionAsync(ReadSource.Committed, CancellationToken.None);

        Assert.That(result, Is.SameAs(expected));
    }

    [Test]
    public async Task LoadTimeout_StillThrows()
    {
        // The read hook runs before the solution check, so a timeout is raised from GetSolutionAsync without any solution loaded.
        using var manager = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        manager.OnSolutionRead = () => throw new SolutionLoadTimeoutException("simulated load timeout");
        IWorkspaceReader reader = manager;

        await Assert.ThrowsAsync<SolutionLoadTimeoutException>(
            async () => await reader.TryGetSolutionAsync(ReadSource.Committed, CancellationToken.None));
    }
}
