// Tool-level checks that analyzer rule enable/disable state is honoured by the tools that report findings.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Data;
using RoslynSentinel.Services.Advanced.Scan;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Support;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Services.Advanced.Analysis;

namespace RoslynSentinel.Tests.Services.Advanced;

[TestFixture]
public class AnalyzerRulesToolLevelTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private IntelligenceService _intelligenceTools;
    private ScanService _scanTools;
    private WorkspaceServiceSet _workspaceTools;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        // One provider for all tools so they share the SentinelConfiguration singleton the test toggles.
        var provider = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.CreateProvider(_workspaceManager);
        _config = provider.GetRequiredService<SentinelConfiguration>();
        _intelligenceTools = ActivatorUtilities.CreateInstance<IntelligenceService>(provider);
        _scanTools = ActivatorUtilities.CreateInstance<ScanService>(provider);
        _workspaceTools = WorkspaceServiceSetFactory.Create(provider, _workspaceManager);

        SetSource("public class C { }", "Test.cs");
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static IssueCategoryCount? FindCategory(ComprehensiveHealthReport report, string category) =>
        report.TotalIssuesByCategory.FirstOrDefault(count => count.Category == category);

    [Test]
    public async Task HealthReport_RuleDisabled_FindingOmittedAndRuleListed()
    {
        SetSource("public class C { void M() { try { } catch { } } }", "Test.cs");

        var enabled = await TestCall.Run(() => _intelligenceTools.GetComprehensiveHealthReportTool(
            reason: "test message",
            engines: new List<HealthEngineType> { HealthEngineType.Safety },
            filePath: "Test.cs"));
        Assert.That(enabled.IsError, Is.False, "enabled: health report call failed");
        var enabledReport = (ComprehensiveHealthReport)enabled.SuccessData!;
        var enabledCategory = FindCategory(enabledReport, "EmptyCatchBlock");
        Assert.That(enabledCategory, Is.Not.Null, "enabled: EmptyCatchBlock finding present");
        Assert.That(enabledCategory!.Count, Is.GreaterThan(0), "enabled: EmptyCatchBlock finding present");
        Assert.That(enabledReport.SkippedRules, Does.Not.Contain("EmptyCatchBlocks"), "enabled: rule not listed as skipped");

        _config.SetRuleStatus("EmptyCatchBlocks", false);

        var disabled = await TestCall.Run(() => _intelligenceTools.GetComprehensiveHealthReportTool(
            reason: "test message",
            engines: new List<HealthEngineType> { HealthEngineType.Safety },
            filePath: "Test.cs"));
        Assert.That(disabled.IsError, Is.False, "rule disabled: health report call failed");
        var disabledReport = (ComprehensiveHealthReport)disabled.SuccessData!;
        Assert.That(FindCategory(disabledReport, "EmptyCatchBlock"), Is.Null,
            "rule disabled: finding omitted (honoured); a finding still present is ignored (defect)");
        Assert.That(disabledReport.SkippedRules, Does.Contain("EmptyCatchBlocks"),
            "rule disabled: rule listed in SkippedRules (honoured)");
    }

    [Test]
    public async Task ScanDetector_RuleDisabled_ReturnsEmptyResult()
    {
        SetSource("public class C { public void M(int a, int b, int c, int d) { } }", "Test.cs");

        var enabled = await TestCall.Run(() => _scanTools.RunScanDetectorTool(
            reason: "test message",
            detector: DetectorId.long_parameter_list,
            scope: ScopeLevel.file,
            filePath: "Test.cs"));
        Assert.That(enabled.IsError, Is.False, "enabled: scan call failed");
        Assert.That(System.Text.Json.JsonSerializer.Serialize(enabled.SuccessData), Does.Contain("LongParameterList"),
            "enabled: LongParameterList finding present");

        _config.SetRuleStatus("LongParameterLists", false);

        var disabled = await TestCall.Run(() => _scanTools.RunScanDetectorTool(
            reason: "test message",
            detector: DetectorId.long_parameter_list,
            scope: ScopeLevel.file,
            filePath: "Test.cs"));
        Assert.That(disabled.IsError, Is.False, "rule disabled: scan call failed");
        Assert.That(((ScanDetectorResult)disabled.SuccessData!).Items, Is.Empty,
            "rule disabled: empty result (honoured); a finding still present is ignored (defect)");
    }

    [Test]
    public async Task AnalyzerRulesList_ReturnsEveryCatalogRule()
    {
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.list));

        Assert.That(result.IsError, Is.False, "honoured: list call failed");
        var rules = (List<AnalyzerRuleStatus>)result.SuccessData!;
        Assert.That(rules.Select(rule => rule.Name).ToList(),
            Is.EqualTo(AnalyzerRuleCatalog.All.Select(rule => rule.Name).ToList()),
            "honoured: list names match the catalog in order");
    }

    [Test]
    public async Task AnalyzerRulesUpdate_UnknownName_IsRejectedAndChangesNothing()
    {
        var updates = new List<KeyValuePair<string, bool>>
        {
            new("EmptyCatchBlocks", false),
            new("NoSuchRule", true),
        };

        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(
            reason: "test message",
            action: AnalyzerRulesAction.update,
            enabled: updates));

        Assert.That(result.IsError, Is.True, "rejected: update with an unknown rule name must fail");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument), "rejected: InvalidArgument");
        Assert.That(_config.IsRuleEnabled("EmptyCatchBlocks"), Is.True,
            "rejected: EmptyCatchBlocks unchanged by the failed batch");
    }
}
