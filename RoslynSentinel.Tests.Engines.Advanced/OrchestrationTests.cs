using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("HealthOrchestrationEngine")] // sentinel:auto-category
public class OrchestrationTests
{
    private IWorkspaceManager _workspaceManager;
    private HealthOrchestrationEngine _healthEngine;
    private SolutionStructureEngine _structureEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        var config = Support.Basic.TestEngines.SentinelConfiguration();
        _structureEngine = Support.Basic.TestEngines.SolutionStructureEngine(_workspaceManager, config);
        _healthEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.HealthOrchestrationEngine(_workspaceManager, _structureEngine, config, RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.PerformanceEngine(_workspaceManager), RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager, config));
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private Solution CreateLargeSolution(int projectCount)
    {
        var workspace = new AdhocWorkspace();
        var solution = workspace.CurrentSolution;
        for (int i = 0; i < projectCount; i++)
        {
            var pid = ProjectId.CreateNewId();
            solution = solution.AddProject(pid, $"Proj{i:D3}", $"Proj{i:D3}", LanguageNames.CSharp);
            var did = DocumentId.CreateNewId(pid);
            solution = solution.AddDocument(did, "File.cs", SourceText.From("public class C {}"));
        }
        return solution;
    }

    [Test]
    public async Task HealthReport_Paging_ShouldWork()
    {
        _workspaceManager.SetTestSolution(CreateLargeSolution(20));
        var report = await _healthEngine.GenerateComprehensiveHealthReportAsync(offset: 0, limit: 5);
        Assert.That(report.ProjectSummaries.Count, Is.LessThanOrEqualTo(5));
        Assert.That(report.HasMoreData, Is.True);
        Assert.That(report.NextProjectOffset, Is.EqualTo(5));
    }

    [Test]
    public async Task HealthReport_Offset_ShouldSkipProjects()
    {
        _workspaceManager.SetTestSolution(CreateLargeSolution(10));
        var report = await _healthEngine.GenerateComprehensiveHealthReportAsync(offset: 5, limit: 5);
        Assert.That(report.HasMoreData, Is.False);
    }

    [Test]
    public async Task HealthReport_Filtering_ShouldLimitResults()
    {
        _workspaceManager.SetTestSolution(CreateLargeSolution(10));
        var report = await _healthEngine.GenerateComprehensiveHealthReportAsync(projectName: "Proj001");
        Assert.That(report.ProjectSummaries.All(p => p.ProjectName.Contains("Proj001")), Is.True);
    }

    [Test]
    public async Task HealthReport_Timeout_ShouldReturnPartialResults()
    {
        _workspaceManager.SetTestSolution(CreateLargeSolution(50));
        // Use a 0-second timeout to force immediate partial return
        var report = await _healthEngine.GenerateComprehensiveHealthReportAsync(timeoutSeconds: 0);
        var item = report.OtherData!.Single();
        Assert.That(item.Source, Is.EqualTo(OtherDataItem.Sources.ComprehensiveHealth));
        // TODO SIGNAL-GAP: ComprehensiveHealthReport has no typed field that tells a timed-out report from a completed one.
        Assert.That(item.Message, Contains.Substring("timed out"));
    }
}
