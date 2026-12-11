#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Engines.Basic;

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
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var report = await provider.GetRequiredService<SolutionStructureEngine>().GetProjectDependenciesAsync("OrderService", CancellationToken.None);
        Assert.That(report.ProjectReferences, Is.Empty, "In-memory project has no project references");
        Assert.That(report.PackageReferences, Is.Empty, "In-memory project has no .csproj file to parse");
    }

    [Test]
    public async Task GetProjectDependencies_UnknownProject_ThrowsInvalidOperation()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", "public class Foo { }")]);
        _workspaceManager.SetTestSolution(solution);
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        await Assert.ThrowsAsync<ToolNotFoundException>(async () => await provider.GetRequiredService<SolutionStructureEngine>().GetProjectDependenciesAsync("NonExistent", CancellationToken.None));
    }

    [Test]
    public async Task FindUnusedReferences_InMemoryProject_ReturnsEmpty()
    {
        // AdhocWorkspace compilation has no CompilationReference typed references (metadata only)
        // -> FindUnusedReferences returns empty because the cast check for CompilationReference fails
        var solution = TestSolutionBuilder.CreateSolutionWithProject("PriceService", [("Price.cs", "public class Price { public decimal Amount { get; set; } }")]);
        _workspaceManager.SetTestSolution(solution);
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SolutionStructureEngine>().FindUnusedReferencesAsync("PriceService");
        Assert.That(result, Is.Empty, "AdhocWorkspace has no CompilationReferences to flag as unused");
    }
}
