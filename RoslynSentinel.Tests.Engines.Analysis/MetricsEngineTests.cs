using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Analysis;

// ════════════════════════════════════════════════════════════════════════════════
// B. MetricsEngine
// ════════════════════════════════════════════════════════════════════════════════
[TestFixture]
[Category("MetricsEngine")] // sentinel:auto-category
[Category("SolutionMetrics")] // sentinel:auto-category
public class MetricsEngineTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private MetricsEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = TestEngines.MetricsEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    [Test]
    public async Task GetSolutionMetrics_SingleProjectWithClassAndTwoMethods_ReturnsCorrectCounts()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Core",
            [("Service.cs", "public class Service { public void Run() {} public void Stop() {} }")]);
        _workspaceManager.SetTestSolution(solution);

        var metrics = await _engine.GetSolutionMetricsAsync();

        Assert.That(metrics.ProjectCount, Is.EqualTo(1), "One project");
        Assert.That(metrics.TotalFiles, Is.EqualTo(1), "One document");
        Assert.That(metrics.TotalTypes, Is.EqualTo(1), "One class declaration");
        Assert.That(metrics.TotalMethods, Is.EqualTo(2), "Two methods: Run + Stop");
    }

    [Test]
    public async Task AnalyzeTypeCohesion_UnknownFile_ReturnsEmptyList()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Core", [("Foo.cs", "public class Foo {}")]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.AnalyzeTypeCohesionAsync("DoesNotExist.cs");

        Assert.That(result, Is.Empty, "Unknown file path should return empty cohesion list");
    }

    [Test]
    public async Task GetSolutionMetrics_FilterByProjectName_MatchesCorrectProject()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("Core",
            [("X.cs", "public class X {}"), ("Y.cs", "public class Y {}")]);
        _workspaceManager.SetTestSolution(solution);

        var metrics = await _engine.GetSolutionMetricsAsync(projectName: "Core");

        Assert.That(metrics.Projects, Has.Count.EqualTo(1), "Filter must match exactly one project");
        Assert.That(metrics.TotalTypes, Is.EqualTo(2), "Both X and Y should count");
    }
}
