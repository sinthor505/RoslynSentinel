using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>
/// Fixture-based tests for the dependency queries (SolutionStructureEngine) using in-memory workspaces with seeded data
/// instead of real solutions.
/// </summary>
[TestFixture]
[Category("DependencyEngine")] // sentinel:auto-category
[Category("FixtureBased")] // sentinel:auto-category
public class DependencyQueryTests
{
    [Test]
    public async Task FindUnusedReferences_WithUnusedProjectReference_IdentifiesUnused()
    {
        // Arrange: Create a solution where DownstreamApp references UpstreamLib but never uses it
        var solution = TestSolutionBuilder.CreateTwoProjectSolution(
            "UpstreamLib",
            [("Unused.cs", "public class UnusedHelper { }")],
            "DownstreamApp",
            [("Consumer.cs", "public class Consumer { public void Work() { System.Console.WriteLine(\"hello\"); } }")]);

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);

        var downstreamProject = solution.Projects.FirstOrDefault(p => p.Name == "DownstreamApp");
        Assert.That(downstreamProject, Is.Not.Null);

        // Act
        var unused = await Support.Advanced.TestToolsAdvanced.Create<SolutionStructureEngine>(fake).FindUnusedReferencesAsync(downstreamProject!.Name);

        // Assert: Verify UpstreamLib appears in unused list
        Assert.That(unused, Is.Not.Null, "Result list must not be null.");
        Assert.That(unused, Is.EquivalentTo(new[] { "UpstreamLib" }), "Unused references must be exactly UpstreamLib, which no consumer uses.");
    }

    [Test]
    public async Task FindUnusedReferences_InMemoryProject_ReturnsEmpty()
    {
        // AdhocWorkspace compilation has no CompilationReference typed references (metadata only)
        // -> FindUnusedReferences returns empty because the cast check for CompilationReference fails
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var solution = TestSolutionBuilder.CreateSolutionWithProject("PriceService", [("Price.cs", "public class Price { public decimal Amount { get; set; } }")]);
        workspaceManager.SetTestSolution(solution);
        var result = await Support.Advanced.TestToolsAdvanced.Create<SolutionStructureEngine>(workspaceManager).FindUnusedReferencesAsync("PriceService");
        Assert.That(result, Is.Empty, "AdhocWorkspace has no CompilationReferences to flag as unused");
    }
}

/// <summary>
/// Fixture-based tests for SolutionStructureEngine using in-memory workspaces.
/// </summary>
[TestFixture]
[Category("SolutionStructureEngine")] // sentinel:auto-category
[Category("FixtureBased")] // sentinel:auto-category
public class SolutionStructureEngineFixtureTests
{
    [Test]
    public async Task FindCircularDependencies_WithTypeCycle_DetectsAndReportsCycle()
    {
        // The engine detects cycles between types (Tarjan SCC over type references), not project references.
        // A project-reference cycle cannot be built in Roslyn without crashing compilation.
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "CycleProject",
            [
                ("A.cs", "public class ClassA { public ClassB B; }"),
                ("B.cs", "public class ClassB { public ClassC C; }"),
                ("C.cs", "public class ClassC { public ClassA A; }"),
                ("D.cs", "public class ClassD { public ClassA A; }")
            ]);

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Advanced.TestToolsAdvanced.Create<SolutionStructureEngine>(fake);

        var cycles = await engine.FindCircularDependenciesAsync();

        Assert.That(cycles, Has.Count.EqualTo(1), "Exactly one cycle (A -> B -> C -> A) must be reported.");
        Assert.That(cycles[0].Cycle, Is.EqualTo(new[] { "ClassA", "ClassB", "ClassC", "ClassA" }));
        Assert.That(cycles[0].Cycle, Does.Not.Contain("ClassD"), "ClassD depends on the cycle but is not part of it.");
    }
}
