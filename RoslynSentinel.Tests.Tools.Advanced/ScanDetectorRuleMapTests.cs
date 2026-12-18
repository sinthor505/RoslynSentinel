// Tests for the detector-to-analyzer-rule map and for how RunScanDetector / DescribeScanDetectors report it.
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Advanced.Scan;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tests.Support;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Tools.Advanced;

[TestFixture]
public class ScanDetectorRuleMapTests
{
    // Expected table, written out on purpose: a change to the map or to a gate site must change this table too.
    // Gate sites: AntiPatternEngine, DeadCodeEngine, PerformanceEngine, ResourceSafetyEngine (one rule each, called by
    // the detector named here) and ProjectStructureEngine.FindStructuralSmellsAsync (structural_smells runs it with the All filter).
    private static readonly Dictionary<string, string[]> ExpectedRules = new()
    {
        ["long_parameter_list"] = ["LongParameterLists"],
        ["large_types"] = ["LargeTypes"],
        ["large_methods"] = ["LargeMethods"],
        ["duplicate_methods"] = ["DuplicateMethods"],
        ["interface_extraction_candidates"] = ["InterfaceExtractionCandidates"],
        ["semaphore_usage"] = ["SemaphoreLeaks"],
        ["mismatched_await"] = ["MismatchedAwait"],
        ["empty_catch_blocks"] = ["EmptyCatchBlocks"],
        ["large_switch_statements"] = ["LargeSwitchStatements"],
        ["redundant_cast"] = ["RedundantCasts"],
        ["reflection_usage"] = ["ReflectionUsage"],
        ["possible_deadlocks"] = ["Deadlocks"],
        ["uninstantiated_types"] = ["UninstantiatedTypes"],
        ["unused_interfaces"] = ["UnusedInterfaces"],
        ["resource_disposal"] = ["ResourceDisposal"],
        ["inefficient_string_comparisons"] = ["InefficientStringComparison"],
        ["boxing_allocations"] = ["BoxingAllocation"],
        ["memory_leaks"] = ["MemoryLeaks"],
        ["structural_smells"] =
        [
            "MultiTypeFile",
            "NameMismatch",
            "UnboundNameof",
            "ModernGuardClauses",
            "RedundantTypeSpecification",
            "VerbositySmells",
            "ThreadSafety",
            "TimeAbstraction",
        ],
    };

    [Test]
    public void EveryMappedRuleNameExistsInTheCatalog()
    {
        var unknown = ScanDetectorRuleMap.MappedDetectors
            .SelectMany(detector => ScanDetectorRuleMap.RulesFor(detector).Where(rule => !AnalyzerRuleCatalog.IsKnown(rule)).Select(rule => $"{detector} -> {rule}"))
            .ToList();

        Assert.That(unknown, Is.Empty, "map: every rule name must be an AnalyzerRuleCatalog name");
    }

    [Test]
    public void MapMatchesTheExpectedTable()
    {
        var actual = ScanDetectorRuleMap.MappedDetectors.ToDictionary(detector => detector.ToString(), detector => ScanDetectorRuleMap.RulesFor(detector).ToArray());

        Assert.That(actual.Keys, Is.EquivalentTo(ExpectedRules.Keys), "map: the set of gated detectors");
        foreach (var (detector, rules) in ExpectedRules)
        {
            Assert.That(actual[detector], Is.EqualTo(rules), $"map: rules for {detector}");
        }
    }

    [Test]
    public void UngatedDetector_HasNoRules()
    {
        Assert.That(ScanDetectorRuleMap.RulesFor(DetectorId.todo_fixme_comments), Is.Empty, "unmapped detector has no rules");
    }
}

[TestFixture]
public class ScanDetectorRuleNoteToolLevelTests
{
    private const string LongParameterSource = "public class C { public void M(int a, int b, int c, int d) { } }";

    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private ScanTools _scanTools;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        // One provider so the tool and the engines share the SentinelConfiguration singleton the test toggles.
        var provider = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.CreateProvider(_workspaceManager);
        _config = provider.GetRequiredService<SentinelConfiguration>();
        _scanTools = ActivatorUtilities.CreateInstance<ScanTools>(provider);

        SetSource(LongParameterSource, "Test.cs");
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static string ReEnableCall(params string[] rules)
    {
        var updates = "[" + string.Join(", ", rules.Select(rule => "{\"Key\": \"" + rule + "\", \"Value\": true}")) + "]";
        return ToolCallHint.Call("AnalyzerRules", ("action", "update"), ("enabled", updates));
    }

    private Task<SentinelCallToolResult<object>> RunFileScan(DetectorId detector) =>
        TestCall.Run(() => _scanTools.RunScanDetectorTool(reason: "test message", detector: detector, scope: ToolScope.file, filePath: "Test.cs"));

    [Test]
    public async Task DisabledSingleRuleDetector_ReturnsEmptyResultWithNoteNamingTheRule()
    {
        _config.SetRuleStatus("LongParameterLists", false);

        var result = await RunFileScan(DetectorId.long_parameter_list);

        Assert.That(result.IsError, Is.False, "rule disabled: scan call failed");
        var payload = (ScanDetectorResult)result.SuccessData!;
        Assert.That(payload.Items, Is.Empty, "rule disabled: empty result (honoured); a finding still present is ignored (defect)");
        var note = payload.OtherData!.Single();
        Assert.That(note.Source, Is.EqualTo(OtherDataItem.Sources.RunScanDetector));
        Assert.That(note.Severity, Is.EqualTo(FindingSeverity.Caution));
        // TODO SIGNAL-GAP: no typed field lists the disabled rules or carries the re-enable call; only the note text does.
        Assert.That(note.Message, Is.EqualTo(
            "Disabled analyzer rule: LongParameterLists. Its findings are absent from this result. Re-enable with " + ReEnableCall("LongParameterLists") + "."),
            "rule disabled: note names the rule, says findings are absent and carries the re-enable call (honoured)");
    }

    [Test]
    public async Task EnabledRule_ReturnsFindingsAndNoNote()
    {
        var result = await RunFileScan(DetectorId.long_parameter_list);

        Assert.That(result.IsError, Is.False, "enabled: scan call failed");
        var payload = (ScanDetectorResult)result.SuccessData!;
        Assert.That(JsonSerializer.Serialize(payload.Items), Does.Contain("LongParameterList"), "enabled: finding present");
        Assert.That(payload.OtherData, Is.Null, "enabled: no note");
    }

    [Test]
    public async Task MultiRuleDetector_NoteNamesOnlyTheDisabledRules()
    {
        _config.SetRuleStatus("MultiTypeFile", false);
        _config.SetRuleStatus("TimeAbstraction", false);

        var result = await RunFileScan(DetectorId.structural_smells);

        Assert.That(result.IsError, Is.False, "rules disabled: scan call failed");
        var note = ((ScanDetectorResult)result.SuccessData!).OtherData!.Single();
        Assert.That(note.Source, Is.EqualTo(OtherDataItem.Sources.RunScanDetector));
        // TODO SIGNAL-GAP: no typed field lists the disabled rules; only the note text does.
        Assert.That(note.Message, Does.StartWith("Disabled analyzer rules: MultiTypeFile, TimeAbstraction. Their findings are absent from this result. Re-enable with "),
            "two of the eight structural_smells rules disabled: only those two are named");
        Assert.That(note.Message, Does.Not.Contain("NameMismatch"), "enabled rule is not named");
    }

    [Test]
    public async Task UngatedDetector_NeverCarriesANote()
    {
        _config.SetRuleStatus("LongParameterLists", false);

        var result = await RunFileScan(DetectorId.todo_fixme_comments);

        Assert.That(result.IsError, Is.False, "ungated detector: scan call failed");
        Assert.That(((ScanDetectorResult)result.SuccessData!).OtherData, Is.Null, "ungated detector: unrelated disabled rule adds no note");
    }

    private async Task<List<JsonElement>> DescribeRows(string? domain = null, string? detector = null)
    {
        var result = await TestCall.Run(() => _scanTools.DescribeScanDetectorsTool(reason: "test message", domain: domain, detector: detector));
        Assert.That(result.IsError, Is.False, "describe call failed");
        var json = JsonSerializer.Serialize(result.SuccessData, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return JsonDocument.Parse(json).RootElement.EnumerateArray().Select(row => row.Clone()).ToList();
    }

    [Test]
    public async Task Describe_MappedDetector_ListsRuleAndCurrentState()
    {
        var enabledRows = await DescribeRows(detector: "long_parameter_list");
        Assert.That(enabledRows, Has.Count.EqualTo(1), "describe: one row for one detector");
        var enabledRule = enabledRows[0].GetProperty("rules").EnumerateArray().Single();
        Assert.That(enabledRule.GetProperty("name").GetString(), Is.EqualTo("LongParameterLists"), "describe: rule name");
        Assert.That(enabledRule.GetProperty("enabled").GetBoolean(), Is.True, "describe: rule enabled");

        _config.SetRuleStatus("LongParameterLists", false);

        var disabledRows = await DescribeRows(detector: "long_parameter_list");
        var disabledRule = disabledRows[0].GetProperty("rules").EnumerateArray().Single();
        Assert.That(disabledRule.GetProperty("enabled").GetBoolean(), Is.False, "describe: rule shown disabled after update");
    }

    [Test]
    public async Task Describe_MultiRuleDetector_ListsEveryRule()
    {
        _config.SetRuleStatus("NameMismatch", false);

        var rows = await DescribeRows(detector: "structural_smells");
        var rules = rows.Single().GetProperty("rules").EnumerateArray().ToList();

        Assert.That(rules.Select(rule => rule.GetProperty("name").GetString()), Is.EquivalentTo(ScanDetectorRuleMap.RulesFor(DetectorId.structural_smells)),
            "describe: structural_smells lists all its rules (catalog order)");
        Assert.That(rules.Single(rule => rule.GetProperty("name").GetString() == "NameMismatch").GetProperty("enabled").GetBoolean(), Is.False,
            "describe: the disabled rule shows disabled");
        Assert.That(rules.Count(rule => rule.GetProperty("enabled").GetBoolean()), Is.EqualTo(7), "describe: the other seven show enabled");
    }

    [Test]
    public async Task Describe_UnmappedDetector_HasNoRulesProperty()
    {
        var rows = await DescribeRows(detector: "todo_fixme_comments");

        Assert.That(rows, Has.Count.EqualTo(1), "describe: one row for one detector");
        Assert.That(rows[0].TryGetProperty("rules", out _), Is.False, "describe: ungated detector has no rules entry");
    }

    [Test]
    public async Task Describe_DomainFilter_StillFiltersAndKeepsRuleStates()
    {
        var rows = await DescribeRows(domain: "dead-code");

        Assert.That(rows, Is.Not.Empty, "describe: dead-code domain has detectors");
        Assert.That(rows.Select(row => row.GetProperty("domain").GetString()), Is.All.EqualTo("dead-code"), "describe: domain filter kept");
        var uninstantiated = rows.Single(row => row.GetProperty("id").GetString() == "uninstantiated_types");
        Assert.That(uninstantiated.GetProperty("rules").EnumerateArray().Single().GetProperty("name").GetString(), Is.EqualTo("UninstantiatedTypes"),
            "describe: mapped detector in the filtered domain lists its rule");
    }
}
