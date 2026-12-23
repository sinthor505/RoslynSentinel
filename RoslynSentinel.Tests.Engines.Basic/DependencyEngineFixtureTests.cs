using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Tests.Fakes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Fixture-based tests for the dependency queries (ProjectSetupEngine) using in-memory workspaces with seeded data
/// instead of real solutions. Replaces vacuous integration smoke tests.
/// </summary>
[TestFixture]
[Category("DependencyEngine")] // sentinel:auto-category
[Category("FixtureBased")] // sentinel:auto-category
public class DependencyEngineFixtureTests
{
    [Test]
    public async Task GetProjectDependencies_WithProjectReferences_ReturnsExactReferences()
    {
        // Arrange: Create a two-project solution where Downstream references Upstream
        var solution = TestSolutionBuilder.CreateTwoProjectSolution(
            "UpstreamLib",
            [("Helper.cs", "public class Helper { public void DoWork() { } }")],
            "DownstreamApp",
            [("Consumer.cs", "public class Consumer { public Helper h; }")]);

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);

        var downstreamProject = solution.Projects.FirstOrDefault(p => p.Name == "DownstreamApp");
        Assert.That(downstreamProject, Is.Not.Null, "Downstream project must exist in solution.");

        // Act
        var result = await Support.Basic.TestTools.Create<RoslynSentinel.Engines.Core.ProjectStructure.ProjectStructureReader>(fake).GetProjectDependenciesAsync(downstreamProject!.Name, CancellationToken.None);

        // Assert: Verify exact references
        Assert.That(result, Is.Not.Null, "ProjectDependencyReport must not be null.");
        Assert.That(result.ProjectReferences, Is.Not.Null, "ProjectReferences list must not be null.");
        Assert.That(result.ProjectReferences, Is.EquivalentTo(new[] { "UpstreamLib" }), "ProjectReferences must be exactly UpstreamLib.");
        Assert.That(result.PackageReferences, Is.Empty, "DownstreamApp declares no PackageReference items.");
    }
}
