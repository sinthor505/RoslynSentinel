#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("SolutionStructureEngine")] // sentinel:auto-category
public class SolutionStructureEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private SolutionStructureEngine _engine;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Advanced.TestToolsAdvanced.Create<SolutionStructureEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private void SetMultipleFiles(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task FindCircularDependencies_EmptyProject_ReturnsEmpty()
    {
        SetSource("// empty file with no types", "Empty.cs");
        var cycles = await Support.Advanced.TestToolsAdvanced.Create<SolutionStructureEngine>(_workspaceManager).FindCircularDependenciesAsync();
        Assert.That(cycles, Is.Empty, "No types in project - no circular dependencies possible");
    }

    [Test]
    public async Task FindCircularDependencies_TwoMutuallyDependentClasses_FindsDirectCycle()
    {
        // A->B and B->A via field references -> classic direct cycle
        SetMultipleFiles(("NodeA.cs", @"
public class NodeA
{
    private NodeB _dependency;
}"), ("NodeB.cs", @"
public class NodeB
{
    private NodeA _dependency;
}"));
        var cycles = await Support.Advanced.TestToolsAdvanced.Create<SolutionStructureEngine>(_workspaceManager).FindCircularDependenciesAsync();
        Assert.That(cycles, Is.Not.Empty, "Mutually dependent classes should form a detected cycle");
        var cycle = cycles[0];
        Assert.That(cycle.CycleType, Is.EqualTo("Direct"), "Two-node cycle should be classified as Direct");
        Assert.That(cycle.Cycle.Count, Is.EqualTo(3), "Direct cycle path includes start+mid+start: [A,B,A]");
        // Both types should appear in the cycle
        Assert.That(cycle.Cycle.Any(n => n.Contains("NodeA")), Is.True);
        Assert.That(cycle.Cycle.Any(n => n.Contains("NodeB")), Is.True);
    }

    private const string MissingProject = "NoSuchProject";

    private const string MissingFile = "Missing.cs";

    private static IEnumerable<TestCaseData> UnknownProjectScans()
    {
        yield return new TestCaseData((Func<SolutionStructureEngine, Microsoft.CodeAnalysis.Solution, Task>)((engine, solution) => engine.FindStructuralSmellsAsync(projectName: MissingProject)))
            .SetName("FindStructuralSmells");
        yield return new TestCaseData((Func<SolutionStructureEngine, Microsoft.CodeAnalysis.Solution, Task>)((engine, solution) => engine.FindCircularDependenciesAsync(projectName: MissingProject)))
            .SetName("FindCircularDependencies");
        yield return new TestCaseData((Func<SolutionStructureEngine, Microsoft.CodeAnalysis.Solution, Task>)((engine, solution) => engine.FindCircularTypeReferencesAsync(projectName: MissingProject)))
            .SetName("FindCircularTypeReferences");
        yield return new TestCaseData((Func<SolutionStructureEngine, Microsoft.CodeAnalysis.Solution, Task>)((engine, solution) => engine.FindNamespacePathMismatchesAsync(solution, MissingProject)))
            .SetName("FindNamespacePathMismatches");
    }

    private static IEnumerable<TestCaseData> UnknownFileScans()
    {
        yield return new TestCaseData((Func<SolutionStructureEngine, Task>)(engine => engine.GetPublicApiSurfaceAsync(filePath: MissingFile)))
            .SetName("GetPublicApiSurface");
        yield return new TestCaseData((Func<SolutionStructureEngine, Task>)(engine => engine.DetectLayerViolationsAsync(filePath: MissingFile)))
            .SetName("DetectLayerViolations");
    }

    [TestCaseSource(nameof(UnknownProjectScans))]
    public async Task ScanProjectFilter_UnknownProject_ThrowsNotFound(Func<SolutionStructureEngine, Microsoft.CodeAnalysis.Solution, Task> scan)
    {
        SetSource("public class Widget { }", "Widget.cs");
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, default);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await scan(_engine, solution));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
    }

    [TestCaseSource(nameof(UnknownFileScans))]
    public async Task ScanFileFilter_UnknownFile_ThrowsNotFound(Func<SolutionStructureEngine, Task> scan)
    {
        SetSource("public class Widget { }", "Widget.cs");

        await Assert.ThrowsAsync<NotFoundException>(async () =>
            await scan(_engine));
    }

    [Test]
    [Category("MessageTextSubject")]
    public async Task FindStructuralSmells_UnknownProject_MessageNamesScopeName()
    {
        const string nearMiss = "TestPrj";
        SetSource("public class Widget { }", "Widget.cs");
        var expected = RoslynSentinel.Common.NotFound.ProjectNotFoundDetail.Build(nearMiss, new[] { "TestProj" }, "scopeName");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.FindStructuralSmellsAsync(projectName: nearMiss));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
        Assert.That(ex.Message, Does.Contain(expected));
    }
}
