#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("SolutionManagementEngine")] // sentinel:auto-category
public class SolutionManagementEngineTests
{
    private IWorkspaceManager _workspaceManager;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Source", [("Foo.cs", "public class Foo { }")]);
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    [Test]
    public async Task CreateProject_NullSolutionPath_ThrowsMissingSolutionPath()
    {
        // AdhocWorkspace has no FilePathWrapper; SolutionPath is also null, so no solution file path is known.
        var ex = await Assert.ThrowsAsync<PreconditionNotMetException>(async () =>
            await Support.Basic.TestTools.Create<SolutionStructureEngine>(_workspaceManager).CreateProjectAsync("NewProject", "classlib"));

        var hints = ex!.Facts.OfType<SolutionNotLoadedHint>().ToList();
        Assert.That(hints, Has.Count.EqualTo(1), "Should carry the solution-not-loaded fact when no solution file path is available.");
        Assert.That(hints[0].Key, Is.EqualTo(SolutionNotLoadedHintKey.NotLoaded));
    }

    [Test]
    public async Task SplitProjectByFolder_IsNotImplemented_RefusesBeforeCreatingTheTarget()
    {
        // The move is a declared stub: once the source project resolves it throws NotImplemented, before CreateProjectAsync runs
        // (so the missing solution path of this fixture is never reached).
        var ex = await Assert.ThrowsAsync<OperationNotImplementedException>(async () =>
            await Support.Basic.TestTools.Create<SolutionStructureEngine>(_workspaceManager).SplitProjectByFolderAsync("Source", "Services", "Source.Services"));

        Assert.That(ex!.Message, Does.Contain("Nothing was created or moved"));
    }
}
