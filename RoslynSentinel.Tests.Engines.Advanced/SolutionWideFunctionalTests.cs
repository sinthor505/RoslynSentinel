#pragma warning disable CS8618
using Microsoft.CodeAnalysis;

using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("HealthOrchestrationEngine")] // sentinel:auto-category
public class SolutionWideFunctionalTests
{
    private IWorkspaceManager _workspaceManager;
    private HealthOrchestrationEngine _healthEngine;
    private SolutionStructureEngine _solutionStructureEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        var config = Support.Basic.TestEngines.SentinelConfiguration();
        _solutionStructureEngine = Support.Basic.TestEngines.SolutionStructureEngine(_workspaceManager, config);

        _healthEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.HealthOrchestrationEngine(
            _workspaceManager,
            _solutionStructureEngine,
            config,
            RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.PerformanceEngine(_workspaceManager),
            RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager, config));

        // BuildTool a mock solution with 3 projects to test paging
        var solution = TestSolutionBuilder.CreateSolutionWithProject("ProjA", new[] { ("F1.cs", "class A {}") });

        var idB = ProjectId.CreateNewId();
        solution = solution.AddProject(idB, "ProjB", "ProjB", LanguageNames.CSharp);
        solution = solution.AddDocument(DocumentId.CreateNewId(idB), "F2.cs", "class B {}");

        var idC = ProjectId.CreateNewId();
        solution = solution.AddProject(idC, "ProjC", "ProjC", LanguageNames.CSharp);
        solution = solution.AddDocument(DocumentId.CreateNewId(idC), "F3.cs", "class C {}");

        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    [Test]
    public async Task GetComprehensiveHealthReport_Paging_ShouldReturnChunks()
    {
        // Act - Page 1
        var report1 = await _healthEngine.GenerateComprehensiveHealthReportAsync(limit: 2, offset: 0);

        // Assert
        Assert.That(report1.ProjectSummaries.Count, Is.EqualTo(2));
        Assert.That(report1.HasMoreData, Is.True);
        Assert.That(report1.NextProjectOffset, Is.EqualTo(2));

        // Act - Page 2
        var report2 = await _healthEngine.GenerateComprehensiveHealthReportAsync(limit: 2, offset: 2);

        // Assert
        Assert.That(report2.ProjectSummaries.Count, Is.EqualTo(1));
        Assert.That(report2.HasMoreData, Is.False);
        Assert.That(report2.NextProjectOffset, Is.Null);
    }

    [Test]
    public async Task GetComprehensiveHealthReport_Timeout_ShouldReturnPartial()
    {
        // Act - Set a very aggressive timeout (0ms) to force immediate partial return
        var report = await _healthEngine.GenerateComprehensiveHealthReportAsync(timeoutSeconds: 0);

        // Assert
        var item = report.OtherData!.Single();
        Assert.That(item.Source, Is.EqualTo(OtherDataItem.Sources.ComprehensiveHealth));
        // TODO SIGNAL-GAP: ComprehensiveHealthReport has no typed field that tells a timed-out report from a completed one.
        Assert.That(item.Message, Contains.Substring("timed out"));
    }
}
