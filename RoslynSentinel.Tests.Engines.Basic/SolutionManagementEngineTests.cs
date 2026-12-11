#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Engines.Basic;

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
        // AdhocWorkspace has no FilePathWrapper; SolutionPath is also null -> "Solution path not found."
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var ex = await Assert.ThrowsAsync<ToolPreconditionException>(async () =>
            await provider.GetRequiredService<SolutionStructureEngine>().CreateProjectAsync("NewProject", "classlib"));

        Assert.That(ex!.Message, Does.Contain("Solution path not found"),
            "Should fail when no solution file path is available.");
    }

    [Test]
    public async Task SplitProjectByFolder_IsNotImplemented_RefusesBeforeCreatingTheTarget()
    {
        // The move is a declared stub: once the source project resolves it throws NotImplemented, before CreateProjectAsync runs
        // (so the missing solution path of this fixture is never reached).
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var ex = await Assert.ThrowsAsync<ToolNotImplementedException>(async () =>
            await provider.GetRequiredService<SolutionStructureEngine>().SplitProjectByFolderAsync("Source", "Services", "Source.Services"));

        Assert.That(ex!.Message, Does.Contain("Nothing was created or moved"));
    }
}
