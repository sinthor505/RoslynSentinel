#pragma warning disable CS8618
using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class FeatureToggleTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private SolutionStructureEngine _structureEngine;
    private PerformanceEngine _perfEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        _config = provider.GetRequiredService<SentinelConfiguration>();
        _structureEngine = provider.GetRequiredService<SolutionStructureEngine>();
        _perfEngine = new PerformanceEngine(_workspaceManager, _config);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", source) });
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    [Category("SolutionStructureEngine")] // sentinel:auto-category
    public async Task FindStructuralSmells_ShouldRespectDisabledToggle()
    {
        // Arrange - File with MultiType smell
        SetSource("public class A {} public class B {}");

        // Act 1: Enabled (Default)
        var result1 = await _structureEngine.FindStructuralSmellsAsync();
        Assert.That(result1.Any(s => s.Contains("[MULTI_TYPE]")), Is.True);

        // Act 2: Disable
        _config.SetRuleStatus("MultiTypeFile", false);
        var result2 = await _structureEngine.FindStructuralSmellsAsync();

        // Assert
        Assert.That(result2.Any(s => s.Contains("[MULTI_TYPE]")), Is.False, "MultiType should be skipped when disabled.");
    }

    [Test]
    [Category("PerformanceEngine")] // sentinel:auto-category
    public async Task FindBoxingAllocations_ShouldRespectDisabledToggle()
    {
        // Arrange - Boxing allocation
        SetSource("public class C { object o = 1; }");

        // Act 1: Enabled
        var result1 = await _perfEngine.FindBoxingAllocationsAsync("Test.cs");
        Assert.That(result1.Count, Is.GreaterThan(0));

        // Act 2: Disable
        _config.SetRuleStatus("BoxingAllocation", false);
        var result2 = await _perfEngine.FindBoxingAllocationsAsync("Test.cs");

        // Assert
        Assert.That(result2.Count, Is.Zero, "Boxing should be skipped when disabled.");
    }

    [Test]
    public void BatchUpdate_ShouldWork()
    {
        // Arrange
        var updates = new List<KeyValuePair<string, bool>>
        {
            new("MultiTypeFile", false),
            new("BoxingAllocation", false)
        };

        // Act
        _config.BatchUpdateRuleStatus(updates);

        // Assert
        Assert.That(_config.IsRuleEnabled("MultiTypeFile"), Is.False);
        Assert.That(_config.IsRuleEnabled("BoxingAllocation"), Is.False);
    }

    [Test]
    public void EveryCatalogRule_RoundTripsThroughSetAndGet()
    {
        foreach (var rule in AnalyzerRuleCatalog.All)
        {
            Assert.That(_config.IsRuleEnabled(rule.Name), Is.True, rule.Name);
            _config.SetRuleStatus(rule.Name, false);
            Assert.That(_config.IsRuleEnabled(rule.Name), Is.False, rule.Name);
            _config.SetRuleStatus(rule.Name, true);
            Assert.That(_config.IsRuleEnabled(rule.Name), Is.True, rule.Name);
        }

        var statuses = _config.GetRuleStatuses();
        Assert.That(statuses.Count, Is.EqualTo(AnalyzerRuleCatalog.All.Count));
        Assert.That(statuses.Select(s => s.Name).ToList(), Is.EqualTo(AnalyzerRuleCatalog.All.Select(r => r.Name).ToList()));
        for (var i = 0; i < statuses.Count; i++)
        {
            Assert.That(statuses[i].Category, Is.EqualTo(AnalyzerRuleCatalog.All[i].Category));
            Assert.That(statuses[i].Description, Is.EqualTo(AnalyzerRuleCatalog.All[i].Description));
            Assert.That(statuses[i].Enabled, Is.True);
        }
    }

    [Test]
    public void UnknownName_Throws()
    {
        Assert.Throws<ArgumentException>(() => _config.IsRuleEnabled("NoSuchRule"));
        Assert.Throws<ArgumentException>(() => _config.SetRuleStatus("NoSuchRule", false));
        Assert.Throws<ArgumentException>(() => _config.GetRuleStatuses(new List<string> { "NoSuchRule" }));
        Assert.Throws<ArgumentException>(() => _config.IsRuleEnabled("ExtractMethod"));

        var batch = new List<KeyValuePair<string, bool>>
        {
            new("MultiTypeFile", false),
            new("NoSuchRule", false)
        };
        Assert.Throws<ArgumentException>(() => _config.BatchUpdateRuleStatus(batch));
        Assert.That(_config.IsRuleEnabled("MultiTypeFile"), Is.True, "A failed batch must apply nothing.");
    }
}
