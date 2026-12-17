using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("HealthOrchestrationEngine")]
public class HealthReportSkippedRulesTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private SolutionStructureEngine _structureEngine;
    private HealthOrchestrationEngine _healthEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        var provider = Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        _config = provider.GetRequiredService<SentinelConfiguration>();
        _structureEngine = provider.GetRequiredService<SolutionStructureEngine>();
        _healthEngine = provider.GetRequiredService<HealthOrchestrationEngine>();
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", source) });
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task SkippedRules_AllEnabled_IsEmpty()
    {
        SetSource("public class C { }");

        var report = await _healthEngine.GenerateComprehensiveHealthReportAsync();

        Assert.That(report.SkippedRules, Is.Not.Null);
        Assert.That(report.SkippedRules, Is.Empty);
    }

    [Test]
    public async Task SkippedRules_ListsDisabledRulesInCatalogOrder()
    {
        SetSource("public class C { }");
        _config.SetRuleStatus("EmptyCatchBlocks", false);
        _config.SetRuleStatus("BoxingAllocation", false);
        var expected = AnalyzerRuleCatalog.All.Where(rule => rule.Name is "EmptyCatchBlocks" or "BoxingAllocation").Select(rule => rule.Name).ToList();

        var report = await _healthEngine.GenerateComprehensiveHealthReportAsync();

        Assert.That(report.SkippedRules, Is.EqualTo(expected));
    }

    [Test]
    public async Task EmptyCatchBlocks_Disabled_FindingOmittedAndRuleListed()
    {
        SetSource("public class C { void M() { try { } catch { } } }");
        var engines = new List<HealthEngineType> { HealthEngineType.Safety };

        var enabledReport = await _healthEngine.GenerateComprehensiveHealthReportAsync(engines: engines, filePath: "Test.cs");

        Assert.That(enabledReport.TotalIssuesByCategory.Any(c => c.Category == "EmptyCatchBlock" && c.Count > 0), Is.True);
        Assert.That(enabledReport.SkippedRules, Does.Not.Contain("EmptyCatchBlocks"));

        _config.SetRuleStatus("EmptyCatchBlocks", false);

        var disabledReport = await _healthEngine.GenerateComprehensiveHealthReportAsync(engines: engines, filePath: "Test.cs");

        Assert.That(disabledReport.TotalIssuesByCategory.Any(c => c.Category == "EmptyCatchBlock"), Is.False);
        Assert.That(disabledReport.SkippedRules, Does.Contain("EmptyCatchBlocks"));
    }
}
