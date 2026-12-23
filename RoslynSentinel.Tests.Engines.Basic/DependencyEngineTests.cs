#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("DependencyEngine")] // sentinel:auto-category
public class DependencyEngineTests
{
    private IWorkspaceManager _workspaceManager;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    [Test]
    public async Task GetProjectDependencies_KnownInMemoryProject_ReturnsEmptyLists()
    {
        // AdhocWorkspace projects have no ProjectReferences and no .csproj file
        var solution = TestSolutionBuilder.CreateSolutionWithProject("OrderService", [("Order.cs", "public class Order { }")]);
        _workspaceManager.SetTestSolution(solution);
        var report = await Support.Basic.TestTools.Create<RoslynSentinel.Engines.Core.ProjectStructure.ProjectStructureReader>(_workspaceManager).GetProjectDependenciesAsync("OrderService", CancellationToken.None);
        Assert.That(report.ProjectReferences, Is.Empty, "In-memory project has no project references");
        Assert.That(report.PackageReferences, Is.Empty, "In-memory project has no .csproj file to parse");
    }

    [Test]
    public async Task GetProjectDependencies_UnknownProject_ThrowsInvalidOperation()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", "public class Foo { }")]);
        _workspaceManager.SetTestSolution(solution);
        await Assert.ThrowsAsync<NotFoundException>(async () => await Support.Basic.TestTools.Create<RoslynSentinel.Engines.Core.ProjectStructure.ProjectStructureReader>(_workspaceManager).GetProjectDependenciesAsync("NonExistent", CancellationToken.None));
    }
}
