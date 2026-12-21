// Battery #20 -> WorkspaceTools
// Tests all 26 public methods of WorkspaceTools in-memory via TestSolutionBuilder.

using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Basic.Data;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class BatteryTwentyTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private ValidationEngine _validationEngine;
    private DiffEngine _diffEngine;
    private DiagnosticEngine _diagnosticEngine;
    private StructuralRefinementEngine _structuralRefinementEngine;
    private WorkspaceServiceSet _workspaceTools;
    private WholeFileWriteService _wholeFileWriteTools;

    private const string SimpleSource = "namespace TestProj; public class Order { public int Id { get; set; } }";

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        Wire();
    }

    private void Wire()
    {
        _config = TestEngines.SentinelConfiguration();
        _diffEngine = TestEngines.DiffEngine();
        _validationEngine = TestEngines.ValidationEngine(_workspaceManager, _diffEngine, NullLogger<ValidationEngine>.Instance);
        _diagnosticEngine = TestEngines.DiagnosticEngine(_workspaceManager);
        _structuralRefinementEngine = TestEngines.StructuralRefinementEngine(_workspaceManager, _config);
        _workspaceTools = WorkspaceServiceSetFactory.Create(
            _workspaceManager, _validationEngine, _diffEngine, _diagnosticEngine, _structuralRefinementEngine, _config, NullLogger<WorkspaceTools>.Instance, TestEngines.BuildEngine(_workspaceManager, _diagnosticEngine), TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance), TestEngines.TestRunEngine(_workspaceManager), TestTools.WorkspaceReadNavigationService(_workspaceManager, NullLogger<WorkspaceReadNavigationService>.Instance));
        _wholeFileWriteTools = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer(_workspaceManager), _workspaceManager, _validationEngine, _diffEngine, NullLogger<WholeFileWriteService>.Instance, TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance));
    }

    // For tests whose behaviour the fake does not implement (RetryFailedChangesAsync, the real apply summary text).
    private void UseRealManager()
    {
        _workspaceManager.Dispose();
        _workspaceManager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        Wire();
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

    // Same wiring as Setup, but on a caller-supplied manager (InMemoryWorkspace.Manager) for tests that need no fixture state.
    private static WorkspaceServiceSet BuildInMemoryTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);


    private void SetSources(params (string fileName, string source)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    // Search notes are in the payload's OtherData (Source Search, or EditAttribution etc.).
    private static IEnumerable<OtherDataItem> OtherItemsOf(SentinelCallToolResult<object> result) =>
        result.SuccessData switch
        {
            RoslynSentinel.Services.Basic.Data.TextSearchResult text => text.OtherData,
            RoslynSentinel.Services.Basic.Data.SymbolListResult list => list.OtherData,
            _ => null,
        } ?? Enumerable.Empty<OtherDataItem>();

    // TODO: SIGNAL-GAP: no typed field separates a no-match note, a glob-matched-nothing note or a cap-truncation note from one another; only the note text does, so the text checks stay.
    private static string SearchNotesText(SentinelCallToolResult<object> result) =>
        string.Join(" ", OtherItemsOf(result).Select(i => i.Message));

    // --- AnalyzerRulesTool (consolidated: list, update, get) ---

    [Test]
    public async Task AnalyzerRules_List_ReturnsList()
    {
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.list));
        Assert.That(result.IsError, Is.False); Assert.That(result.SuccessData, Is.Not.Null); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Does.Contain("LargeTypes"));
    }

    [Test]
    public async Task AnalyzerRules_UpdateEmpty_ReturnsEmptyList()
    {
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.update, enabled: new List<KeyValuePair<string, bool>>()));
        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Is.EqualTo("[]"));
    }

    [Test]
    public async Task AnalyzerRules_GetEmptyNames_ReturnsInvalidArgument()
    {
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.get, names: new List<string>()));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Is.EqualTo("AnalyzerRules: 'names' is required for action=get (the rule names to look up). Use action=list to return every rule."));
    }

    [Test]
    public async Task AnalyzerRules_GetWithNames_ReturnsOnlyThoseRules()
    {
        var listed = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.list));
        var flags = (List<AnalyzerRuleStatus>)listed.SuccessData!;
        Assert.That(flags.Count, Is.GreaterThanOrEqualTo(2));
        var first = flags[0].Name;
        var other = flags[1].Name;

        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.get, names: new List<string> { first }));
        Assert.That(result.IsError, Is.False);
        var json = System.Text.Json.JsonSerializer.Serialize(result.SuccessData);
        Assert.That(json, Does.Contain("\"" + first + "\""));
        Assert.That(json, Does.Not.Contain("\"" + other + "\""));
    }

    [Test]
    public async Task AnalyzerRules_GetUnknownName_ReturnsInvalidArgumentNamingTheName()
    {
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.get, names: new List<string> { "NoSuchRule" }));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("'NoSuchRule'"));
        Assert.That(result.ErrorData.Facts.OfType<RetryInputsHint>().Single().Set["action"], Is.EqualTo("list"));
        Assert.That(result.ErrorData.Message, Does.Not.Contain("must"));
        Assert.That(result.ErrorData.Message, Does.Not.Contain("do not"));
    }

    [Test]
    public async Task AnalyzerRules_UpdateUnknownName_AppliesNothing()
    {
        var updates = new List<KeyValuePair<string, bool>> { new("LargeTypes", false), new("NoSuchRule", true) };
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.update, enabled: updates));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("'NoSuchRule'"));
        Assert.That(result.ErrorData.Facts.OfType<RetryInputsHint>().Single().Set["action"], Is.EqualTo("list"));

        var after = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.get, names: new List<string> { "LargeTypes" }));
        var rows = (List<AnalyzerRuleStatus>)after.SuccessData!;
        Assert.That(rows.Single().Enabled, Is.True);
    }

    [Test]
    public async Task AnalyzerRules_UpdateKnownName_ReturnsUpdatedRow()
    {
        var updates = new List<KeyValuePair<string, bool>> { new("LargeTypes", false) };
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.update, enabled: updates));
        Assert.That(result.IsError, Is.False);
        var rows = (List<AnalyzerRuleStatus>)result.SuccessData!;
        Assert.That(rows.Count, Is.EqualTo(1));
        Assert.That(rows[0].Name, Is.EqualTo("LargeTypes"));
        Assert.That(rows[0].Enabled, Is.False);
    }

    [Test]
    public async Task AnalyzerRules_List_ReturnsRowsIncludingLargeTypes()
    {
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.AnalyzerRules(reason: "test message", action: AnalyzerRulesAction.list));
        var features = result.SuccessData as System.Collections.IEnumerable;
        Assert.That(features, Is.Not.Null);
        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Does.Contain("LargeTypes"));
    }

    // --- List (consolidated: projects, files, dependencies) ---

    [Test]
    public async Task List_Projects_WithLoadedSolution_ReturnsList()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.projects));
        Assert.That(result.IsError, Is.False); Assert.That(result.SuccessData, Is.Not.Null); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Does.Contain("\"Name\":\"TestProj\""));
    }

    [Test]
    public async Task List_Projects_NoSolution_ReturnsStructuredError()
    {
        // Tools no longer throw: they return SentinelCallToolResult with IsSuccess=false and a ResultError.
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.projects));

        Assert.That(result.IsError, Is.True); Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded)); // NOTE: engine: message embeds the server start time, so only the code is pinned
        Assert.That(result.ErrorData, Is.Not.Null);
    }

    [Test]
    public async Task List_Files_KnownProject_ReturnsFileList()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.files, projectName: "TestProj"));
        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Is.EqualTo("[\"Test.cs\"]"));
    }

    [Test]
    public async Task List_Files_UnknownProject_ReturnsStructuredError()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.files, projectName: "NoSuchProject"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.Message, Does.Contain("NoSuchProject"));
    }

    [Test]
    public async Task List_Dependencies_KnownProject_ReturnsReport()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.dependencies, projectName: "TestProj"));
        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Is.EqualTo("{\"ProjectReferences\":[],\"PackageReferences\":[]}"));
    }

    [Test]
    public async Task List_SolutionItems_NoSolutionLoaded_ReturnsStructuredError()
    {
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.solutionItems));

        Assert.That(result.IsError, Is.True); Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded)); // NOTE: engine: message embeds the server start time, so only the code is pinned
        Assert.That(result.ErrorData, Is.Not.Null);
    }

    [Test]
    public async Task List_SolutionItems_ParsesSolutionFolderFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var slnPath = Path.Combine(tempDir, "Test.sln");
        await File.WriteAllTextAsync(slnPath, "Microsoft Visual Studio Solution File, Format Version 12.00\n" +
            "Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"Solution Items\", \"Solution Items\", \"{856FAB21-F17B-44B2-8638-072C8D796F07}\"\n" +
            "\tProjectSection(SolutionItems) = preProject\n" +
            "\t\tdocs\\plans\\PLAN.md = docs\\plans\\PLAN.md\n" +
            "\tEndProjectSection\n" +
            "EndProject\n" +
            "Global\n" +
            "EndGlobal\n");

        try
        {
            _workspaceManager.SolutionPath = slnPath;

            var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListSolutionItems(reason: "test message", kind: SolutionItemsKind.solutionItems));

            Assert.That(!result.IsError, Is.True);
            var items = result.SuccessData as List<SolutionItemFile>;
            Assert.That(items, Is.Not.Null);
            Assert.That(items!.Count, Is.EqualTo(1));
            Assert.That(items[0].FilePath.Relative.Replace('/', '\\'), Is.EqualTo(@"docs\plans\PLAN.md"));
            Assert.That(items[0].SolutionFolder, Is.EqualTo("Solution Items"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void GetSolutionFolderItems_InMemorySolution_ReturnsEmpty()
    {
        SetSource(SimpleSource, "Test.cs");
        var items = _workspaceManager.GetSolutionFolderItems();
        Assert.That(items, Is.Empty);
    }

    // --- SearchSolutionTextTool ---

    [Test]
    public async Task SearchSolutionText_LiteralPattern_ReturnsNoWarning()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Order", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        Assert.That(OtherItemsOf(result).Where(i => i.Severity == FindingSeverity.Caution), Is.Empty, "no warning note");
    }

    [Test]
    public async Task SearchSolutionText_RegexLikePattern_ReturnsRegexOnlyMatches()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: @"^namespace TestProj", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True, "a pattern with regex metacharacters must be searched as a regex too");
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Matches.Select(m => m.MatchedAs), Is.EqualTo(new[] { MatchKind.Regex }));
        Assert.That(payload.Summary.TotalCount, Is.EqualTo(1));
    }

    [Test]
    public async Task SearchSolutionText_LineMatchedAsLiteralAndRegex_IsOneRow()
    {
        SetSource(SimpleSource, "Test.cs");
        // "Order" contains no regex metacharacters, so the line is matched both ways at one position.
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Order", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Matches.Select(m => (m.Line, m.MatchedAs)), Is.EqualTo(new[] { (1, MatchKind.Literal) }));
        Assert.That(payload.Summary.TotalCount, Is.EqualTo(1));
        Assert.That(payload.RegexPatternValid, Is.Null);
    }

    [Test]
    public async Task SearchSolutionText_NoMatches_ReturnsEmptySuccess()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "ThisPatternDoesNotAppearAnywhere", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.False, "zero matches is a valid empty answer, not a failure");
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Summary.TotalCount, Is.EqualTo(0));
        Assert.That(payload.Matches, Is.Empty);
        Assert.That(OtherItemsOf(result).Where(i => i.Source == OtherDataItem.Sources.Search && i.Severity == FindingSeverity.Info), Is.Not.Empty, "the zero-match explanation is a Search note at Info");
        // The pattern is an identifier: the miss names the target and offers the whole-solution symbol list (T13).
        var missing = payload.Facts.OfType<RoslynSentinel.Common.NotFound.TargetNotFoundHint>().Single();
        Assert.That(missing.MissingTargetName, Is.EqualTo("ThisPatternDoesNotAppearAnywhere"));
        var list = payload.Facts.OfType<RoslynSentinel.Common.NotFound.SymbolListHint>().Single();
        Assert.That(list.Kind, Is.EqualTo("all"));
        Assert.That(list.ProjectName, Is.Null);
    }

    [Test]
    public async Task SearchSolutionText_NoMatches_WarningDescribesMatchingSemantics()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "ThisPatternDoesNotAppearAnywhere", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.False, "zero matches is a valid empty answer, not a failure");
        Assert.That(SearchNotesText(result), Does.Contain("case-insensitive and per line"));
    }

    [Test]
    public async Task SearchSolutionText_MaxResults_CountsDistinctLinesWhenLiteralAndRegexOverlap()
    {
        const string widgetSource = "public class WidgetHolder\n{\n    public int A() { return 1; } // Widget\n    public int B() { return 2; } // Widget\n    public int C() { return 3; } // Widget\n}\n";
        SetSource(widgetSource, "Test.cs");
        // Literal and regex both match each line, which is one row: 2 requested -> 2 distinct lines.
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Widget", maxResults: 2, fileGlob: null, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Matches.Count, Is.EqualTo(2));
        Assert.That(payload.Matches.Select(r => r.Line).Distinct().Count(), Is.EqualTo(2), "maxResults must count distinct matched lines");
        Assert.That(payload.Summary.TotalCount, Is.GreaterThan(payload.Matches.Count));
        Assert.That(payload.Summary.TruncatedFileCount, Is.EqualTo(0));
        Assert.That(payload.Summary.ByFile.Sum(f => f.Count), Is.EqualTo(payload.Summary.TotalCount));
    }

    [Test]
    public async Task SearchSolutionText_InvalidRegexPattern_StillReturnsLiteralResults()
    {
        // Comment text containing an unclosed '[' -> unambiguously invalid regex in .NET -> but a
        // perfectly normal literal substring to search for. Must not throw a parse error, and
        // literal search must still work.
        SetSource("namespace TestProj; // array like foo[bar\npublic class Order { }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "foo[bar", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True, "an unclosed '[' is not valid regex, but the literal substring search must still work");
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.RegexPatternValid, Is.False);
        Assert.That(payload.Matches.Select(m => m.MatchedAs), Is.EqualTo(new[] { MatchKind.Literal }));
    }

    [Test]
    public async Task SearchSolutionText_WireRow_OmitsColumnAndKind()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Order", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        var payload = (TextSearchResult)result.SuccessData!;
        var wire = System.Text.Json.JsonSerializer.SerializeToNode(payload, RoslynSentinel.Common.SentinelToolFactory.WireSerializerOptions)!;
        var row = wire["matches"]![0]!.AsObject();

        Assert.That(row.ContainsKey("line"), Is.True);
        Assert.That(row.ContainsKey("column"), Is.False);
        Assert.That(row.ContainsKey("matchedAs"), Is.False);
        Assert.That(wire.AsObject().ContainsKey("regexPatternValid"), Is.False, "sent only when the pattern does not compile");
    }



    // --- Search declaration-kind modes ---

    [Test]
    public async Task SearchKindMode_ClassWithExactQuery_ReturnsOnlyThatClassAsync()
    {
        SetSource("namespace TestProj; public class Order { } public class Customer { }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.@class, query: "order", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var entries = ((SymbolListResult)result.SuccessData!).Symbols;
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(entries[0].Name, Is.EqualTo("Order"));
    }


    [Test]
    public async Task SearchKindMode_MethodWithSubstringQuery_ReturnsOnlyMatchingMethodsAsync()
    {
        SetSource("namespace TestProj; public class Order { public void GetOrder() { } public void SetOrder() { } public void Delete() { } }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.method, query: "Order", exactMatch: false, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var entries = ((SymbolListResult)result.SuccessData!).Symbols;
        Assert.That(entries, Has.Count.EqualTo(2));
        Assert.That(entries, Has.All.Property("Name").Contains("Order"));

        // exact match with default (exactMatch=true) finds nothing for "Order": a valid empty answer, not an error
        var resultExact = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.method, query: "Order", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));
        Assert.That(!resultExact.IsError, Is.True);
        Assert.That(((SymbolListResult)resultExact.SuccessData!).Symbols, Is.Empty);
        Assert.That(SearchNotesText(resultExact), Does.Contain("Order"));
    }


    [Test]
    public async Task SearchKindMode_QueryMatchesNothing_ReturnsEmptySuccessNamingTheKindAsync()
    {
        SetSource("namespace TestProj; public class Order { }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.@class, query: "Nope", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.False);
        Assert.That(((SymbolListResult)result.SuccessData!).Symbols, Is.Empty);
        Assert.That(SearchNotesText(result), Does.Contain("class"));
        Assert.That(SearchNotesText(result), Does.Contain("Nope"));
        Assert.That(SearchNotesText(result), Does.Contain("mode: symbol"));
    }


    [Test]
    public async Task SearchKindMode_NoQuery_StillListsEveryDeclarationOfTheKindAsync()
    {
        SetSource("namespace TestProj; public class Order { } public class Customer { }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.@class, query: "", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var entries = ((SymbolListResult)result.SuccessData!).Symbols;
        Assert.That(entries, Has.Count.EqualTo(2));
    }


    [Test]
    public async Task SearchKindMode_MoreMatchesThanCap_TruncatesAndSaysSoAsync()
    {
        // BuildTool source with KindListingMaxItems + 5 classes (105 total)
        var sb = new StringBuilder("namespace TestProj;\r\n");
        for (int i = 0; i < WorkspaceReadNavigationTools.KindListingMaxItems + 5; i++)
        {
            sb.AppendLine($"public class C{i} {{ }}");
        }
        SetSource(sb.ToString(), "Test.cs");

        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.@class, query: "", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);

        // Returned row count: the tool returns the capped list itself (offloading is the result marshaller's job).
        var list = result.SuccessData as SymbolListResult;
        Assert.That(list, Is.Not.Null, "the tool returns its rows inline");
        Assert.That(list!.Symbols.Count, Is.EqualTo(WorkspaceReadNavigationTools.KindListingMaxItems));

        // Truncated results carry a summary over ALL matches, not just the returned rows.
        var summary = list.Summary;
        Assert.That(summary, Is.Not.Null);
        Assert.That(summary!.TotalCount, Is.EqualTo(WorkspaceReadNavigationTools.KindListingMaxItems + 5));
        Assert.That(summary.FileCount, Is.EqualTo(1));
        Assert.That(summary.ByFile, Has.Count.EqualTo(1));
        Assert.That(summary.ByFile[0].Count, Is.EqualTo(WorkspaceReadNavigationTools.KindListingMaxItems + 5));
        Assert.That(summary.TruncatedFileCount, Is.EqualTo(0));
        Assert.That(summary.ByProject, Is.Not.Null);
        Assert.That(summary.ByProject, Has.Count.EqualTo(1));
        Assert.That(summary.ByProject![0].ProjectName, Is.EqualTo("TestProj"));
        Assert.That(summary.ByProject[0].Count, Is.EqualTo(WorkspaceReadNavigationTools.KindListingMaxItems + 5));
    }


    [Test]
    public async Task SearchKindMode_TruncatedAcrossManyFiles_ListsTopTenFilesAndCountsTheRestAsync()
    {
        // 12 files x 3 classes = 36 classes, above the cap.
        var files = new List<(string fileName, string source)>();
        for (int f = 0; f < 12; f++)
        {
            var sb = new StringBuilder("namespace TestProj;\r\n");
            for (int c = 0; c < 3; c++)
            {
                sb.AppendLine($"public class F{f}C{c} {{ }}");
            }
            files.Add(($"F{f}.cs", sb.ToString()));
        }
        SetSources(files.ToArray());

        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.@class, query: "", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var list = (SymbolListResult)result.SuccessData!;
        var summary = list.Summary;
        Assert.That(summary, Is.Not.Null);
        Assert.That(summary!.TotalCount, Is.GreaterThan(list.Symbols.Count));
        Assert.That(summary.TotalCount, Is.EqualTo(36));
        Assert.That(summary.FileCount, Is.EqualTo(12));
        Assert.That(summary.ByFile, Has.Count.EqualTo(10));
        Assert.That(summary.TruncatedFileCount, Is.EqualTo(2));
    }


    [Test]
    public async Task SearchKindMode_NotTruncated_HasNoListSummaryAsync()
    {
        SetSource("namespace TestProj; public class Order { } public class Customer { }", "Test.cs");

        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.@class, query: "", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        Assert.That(((SymbolListResult)result.SuccessData!).Summary, Is.Null);
    }

    [Test]
    public async Task SearchCallersMode_ContainingType_NarrowsAmbiguousMemberName()
    {
        SetSource("namespace TestProj; public class Alpha { public void Run() { } } public class Beta { public void Run() { } } public class Caller { public void Use(Beta b) { b.Run(); } }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.callers, query: "Run", containerName: "Beta", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var callers = (CallersSearchResult)result.SuccessData!;
        Assert.That(callers.Callers, Is.Not.Empty);
    }

    [Test]
    public async Task SearchCallersMode_ContainingType_IsNotRejectedAsMisplaced()
    {
        SetSource("namespace TestProj; public class Alpha { public void Run() { } }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.callers, query: "Run", containerName: "Nope", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.ErrorData?.Message ?? string.Empty, Does.Not.Contain("ignores:"));
        Assert.That(result.ErrorData?.ErrorCode, Is.Not.EqualTo(FailureCode.Exception));
    }


    [Test]
    public async Task ListAllTool_MoreDeclarationsThanSearchCap_IsNotCappedAsync()
    {
        // BuildTool source with KindListingMaxItems + 5 classes (105 total)
        var sb = new StringBuilder("namespace TestProj;\r\n");
        for (int i = 0; i < WorkspaceReadNavigationTools.KindListingMaxItems + 5; i++)
        {
            sb.AppendLine($"public class C{i} {{ }}");
        }
        SetSource(sb.ToString(), "Test.cs");

        var result = await TestCall.Run(() => _workspaceTools.WorkspaceReadNavigation.ListAll(reason: "test message", kind: ListAllKind.@class, includeTests: false));

        var list = (SymbolListResult)result.SuccessData!;
        Assert.That(list.Symbols, Has.Count.EqualTo(WorkspaceReadNavigationTools.KindListingMaxItems + 5));
        Assert.That(list.Summary, Is.Null);
    }


    [Test]
    public void SearchTool_DescriptionStatesTheKindListingCap()
    {
        // Verify that the cap number is hard-coded in the description strings.
        // This test will fail if someone changes the constant without updating the description text.

        // Get the SearchSolutionTool method from WorkspaceReadNavigationTools (it carries the [McpServerTool]; WorkspaceTools only delegates)
        var searchMethod = typeof(WorkspaceReadNavigationTools).GetMethods()
            .First(m => m.Name == "SearchSolutionTool");

        // Get the method-level [Description] attribute
        var methodDesc = searchMethod.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), inherit: false)
            .OfType<System.ComponentModel.DescriptionAttribute>()
            .First();

        var capValue = WorkspaceReadNavigationTools.KindListingMaxItems.ToString();
        Assert.That(methodDesc.Description, Does.Contain(capValue), "Method [Description] must contain the cap value");
        Assert.That(methodDesc.Description, Does.Contain("narrow with query"), "Method [Description] must mention 'name filter'");

        // Get the 'query' parameter's [Description] attribute
        var queryParam = searchMethod.GetParameters().First(p => p.Name == "query");
        var queryDesc = queryParam.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), inherit: false)
            .OfType<System.ComponentModel.DescriptionAttribute>()
            .First();

        Assert.That(queryDesc.Description, Does.Contain("name filter"), "query parameter [Description] must mention 'name filter'");
    }

    [Test]
    public async Task SearchSolutionText_MatchInsideMethod_ReturnsEnclosingMemberName()
    {
        SetSource("""
        using System;

        namespace TestProj;

        public class Calculator
        {
            public int Add(int a, int b)
            {
                return a + b;
            }
        }
        """, "Test.cs");

        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "return a + b", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var payload = (TextSearchResult)result.SuccessData!;
        var match = payload.Matches.Single();
        Assert.That(match.EnclosingMember, Is.EqualTo("Add"));
    }

    [Test]
    public async Task SearchSolutionText_MatchOutsideAnyMember_ReturnsNullEnclosingMember()
    {
        SetSource("""
        using System;

        namespace TestProj;

        public class Calculator
        {
            public int Add(int a, int b) => a + b;
        }
        """, "Test.cs");

        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "using System", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var payload = (TextSearchResult)result.SuccessData!;
        var match = payload.Matches.Single();
        Assert.That(match.EnclosingMember, Is.Null);
    }


    [Test]
    [Description("blocking_error_search_fileglob_brace_pattern_silently_matches_nothing.md fix 1: " +
             "'{a,b}' brace alternation must expand to real alternation, not compile to a literal " +
             "directory name that never exists.")]
    public async Task SearchSolutionText_BraceAlternationGlob_MatchesBothAlternatives()
    {
        SetSources(("OrderService.cs", "namespace TestProj; public class OrderService { public int Marker() => 1; }"),
            ("PaymentTests.cs", "namespace TestProj; public class PaymentTests { public int Marker() => 2; }"));
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Marker",
            fileGlob: "{OrderService.cs,PaymentTests.cs}", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var payload = (TextSearchResult)result.SuccessData!;
        var matchedFiles = payload.Matches.Select(m => m.FilePath.Absolute).Distinct().ToList();
        Assert.That(matchedFiles, Has.Count.EqualTo(2), "both alternatives in the brace group should match");
    }


    [Test]
    [Description("blocking_error_search_fileglob_brace_pattern_silently_matches_nothing.md fix 1: " +
             "'[...]' character classes must translate to a real regex character class.")]
    public async Task SearchSolutionText_CharacterClassGlob_MatchesListedChars()
    {
        SetSources(("Foo1.cs", "namespace TestProj; public class Foo1 { public int Marker() => 1; }"),
            ("Foo9.cs", "namespace TestProj; public class Foo9 { public int Marker() => 2; }"));
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Marker",
            fileGlob: "Foo[19].cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True);
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Matches.Select(m => m.FilePath.Absolute).Distinct().Count(), Is.EqualTo(2));
    }


    [Test]
    [Description("blocking_error_search_fileglob_brace_pattern_silently_matches_nothing.md fix 1: " +
             "an unterminated '{' must be rejected loudly instead of silently matching nothing.")]
    public async Task SearchSolutionText_UnterminatedBraceGlob_ReturnsInvalidArgument()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Order",
            fileGlob: "{Foo,Bar", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("{"));
    }


    [Test]
    [Description("blocking_error_search_fileglob_brace_pattern_silently_matches_nothing.md fix 2+3: " +
             "a glob that matches zero files must name the glob as the cause (not tell the caller " +
             "to adjust the search pattern). It is now a non-error empty result (see " +
             "plan_search_text_scan_all_projects_and_recovery_hints.md Step 1).")]
    public async Task SearchSolutionText_GlobMatchesNoFiles_ReturnsNonErrorWithGlobHint()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Order",
            fileGlob: "NoSuchFile*.cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.False, "a glob matching zero files is an empty answer, not a failure");
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(SearchNotesText(result), Does.Contain("NoSuchFile*.cs"));
        Assert.That(SearchNotesText(result), Does.Contain("Test.cs"), "should name a real file as an example");
        Assert.That(SearchNotesText(result), Does.Not.Contain("adjusting the search pattern"),
            "the query was never at fault - the glob filtered out every document before matching ran");
    }


    // A '/'-containing fileGlob is matched against the solution-relative path, which only exists when
    // the workspace has a solution root. SetSource/SetSources build a root-less in-memory solution, so
    // these tests need real absolute document paths under a solution file path.
    private void SetRootedSources(params (string relativePath, string source)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "GlobRootTest");
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            Path.Combine(root, "TestProj", "TestProj.csproj"),
            files.Select(f => (f.relativePath, f.source, Path.Combine(root, f.relativePath))).ToArray());
        _workspaceManager.SetTestSolution(solution);
        _workspaceManager.SolutionPath = Path.Combine(root, "Test.slnx");
    }


    [TestCase("**/*.cs", 2)]
    [TestCase("ProjA/*.cs", 1)]
    [TestCase("**/ProjB/*.cs", 1)]
    [TestCase("*.cs", 2)]
    [Description("blocking_error_search_fileglob_matches_zero_files_absolute_paths.md: a '/'-containing " +
             "fileGlob must match against the solution-relative path. SearchSolutionText built its " +
             "FilePathWrapper without the solution root, so Relative was empty and every such glob matched 0 files.")]
    public async Task SearchSolutionText_SlashGlobAgainstRootedSolution_MatchesRelativePath(string glob, int expectedFiles)
    {
        SetRootedSources((Path.Combine("ProjA", "Order.cs"), "namespace TestProj; public class Order { public int Marker() => 1; }"),
            (Path.Combine("ProjB", "Payment.cs"), "namespace TestProj; public class Payment { public int Marker() => 2; }"));
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Marker",
            fileGlob: glob, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Matches.Select(m => m.FilePath.Absolute).Distinct().Count(), Is.EqualTo(expectedFiles));
    }


    [Test]
    [Description("blocking_error_search_fileglob_matches_zero_files_absolute_paths.md: when a '/'-containing " +
             "glob really matches nothing, the example paths in the status message must be solution-relative " +
             "(the form the glob is tested against), never absolute.")]
    public async Task SearchSolutionText_SlashGlobMatchesNothing_StatusExamplesAreRelative()
    {
        SetRootedSources((Path.Combine("ProjA", "Order.cs"), "namespace TestProj; public class Order { public int Marker() => 1; }"));
        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Marker",
            fileGlob: "NoSuchProj/*.cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.False, "a glob matching zero files is an empty answer, not a failure");
        Assert.That(((TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(SearchNotesText(result), Does.Contain("NoSuchProj/*.cs"));
        Assert.That(SearchNotesText(result), Does.Contain("ProjA/Order.cs"));
        Assert.That(SearchNotesText(result), Does.Not.Contain("GlobRootTest"),
            "example paths must be solution-relative, not absolute");
    }


    [Test]
    [Description("blocking_error_search_fileglob_brace_pattern_silently_matches_nothing.md fix 5: " +
             "results must come back in a deterministic order across repeated identical searches, " +
             "since the underlying collection is now a ConcurrentBag with no defined enumeration order.")]
    public async Task SearchSolutionText_RepeatedIdenticalSearch_ReturnsSameOrderEachTime()
    {
        SetSources(("Alpha.cs", "namespace TestProj; public class Alpha { public int Marker() => 1; }"),
            ("Beta.cs", "namespace TestProj; public class Beta { public int Marker() => 2; }"),
            ("Gamma.cs", "namespace TestProj; public class Gamma { public int Marker() => 3; }"));

        var firstRun = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Marker", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));
        var secondRun = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "Marker", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        var firstPayload = (TextSearchResult)firstRun.SuccessData!;
        var secondPayload = (TextSearchResult)secondRun.SuccessData!;
        var firstOrder = firstPayload.Matches.Select(m => m.FilePath.Absolute).ToList();
        var secondOrder = secondPayload.Matches.Select(m => m.FilePath.Absolute).ToList();

        Assert.That(firstOrder, Is.EqualTo(secondOrder), "identical repeated searches must return matches in the same order");
        Assert.That(firstOrder, Is.Ordered, "results should be sorted deterministically (by file path)");
    }

    // Six lines: a.b matches literally on lines 2, 4, 6 and only as a regex ("a" any char "b") on lines 3, 5.
    private const string CapMixedSource = "namespace TestProj;\n// a.b\n// axb\n// a.b\n// axb\n// a.b\n";

    [Test]
    [Description("blocking_error_search_text_cap_reports_no_more_data_and_returns_varying_rows.md: exactly maxResults matches is not truncation.")]
    public async Task SearchSolutionText_ExactlyAtCap_ReportsNoMoreDataAndNoWarning()
    {
        SetSource("namespace TestProj;\n// CapMarker one\n// CapMarker two\n// CapMarker three\n", "Test.cs");

        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "CapMarker", maxResults: 3, fileGlob: null, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.False);
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Matches.Count, Is.EqualTo(3));
        Assert.That(payload.Summary.TotalCount, Is.EqualTo(3), "all three matches were returned");
        Assert.That(OtherItemsOf(result).Where(i => i.Severity == FindingSeverity.Caution), Is.Empty, "nothing was cut, so there is nothing to warn about");
        Assert.That(payload.Summary.FileCount, Is.EqualTo(1));
    }

    [Test]
    [Description("blocking_error_search_text_cap_reports_no_more_data_and_returns_varying_rows.md: over the cap reports the true total.")]
    public async Task SearchSolutionText_OverCap_ReportsTrueTotalHasMoreDataAndWarning()
    {
        SetSource("namespace TestProj;\n// CapMarker 1\n// CapMarker 2\n// CapMarker 3\n// CapMarker 4\n// CapMarker 5\n", "Test.cs");

        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "CapMarker", maxResults: 3, fileGlob: null, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.False);
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Matches.Select(r => r.Line), Is.EqualTo(new[] { 2, 3, 4 }), "the first three matches by line are kept");
        Assert.That(payload.Summary.TotalCount, Is.EqualTo(5), "the summary holds the true match count, not the capped count");
        Assert.That(payload.Summary.TruncatedFileCount, Is.EqualTo(0));
        Assert.That(payload.Summary.ByFile.Sum(f => f.Count), Is.EqualTo(5));
        Assert.That(payload.OtherData, Has.Some.Matches<OtherDataItem>(i => i.Source == OtherDataItem.Sources.Search && i.Severity == FindingSeverity.Caution), "the truncation warning is a Search note at Caution");
    }

    [Test]
    [Description("blocking_error_search_text_cap_reports_no_more_data_and_returns_varying_rows.md: the capped rows must not depend on which documents the parallel scan finishes first.")]
    public async Task SearchSolutionText_CappedQueryAcrossManyDocuments_ReturnsIdenticalRowsEachTime()
    {
        var files = Enumerable.Range(0, 40)
            .Select(i => ($"File{i:00}.cs", $"namespace TestProj; public class File{i:00} {{ public int CapMarker() => {i}; }}"))
            .ToArray();
        SetSources(files);

        var expectedFiles = files.Take(5).Select(f => f.Item1).ToList();
        for (var run = 0; run < 10; run++)
        {
            var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "CapMarker", maxResults: 5, fileGlob: null, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

            var payload = (TextSearchResult)result.SuccessData!;
            Assert.That(payload.Matches.Select(r => Path.GetFileName(r.FilePath.Absolute)), Is.EqualTo(expectedFiles), $"run {run}: the cap must keep the first five matches by path");
            Assert.That(payload.Summary.TotalCount, Is.EqualTo(40), $"run {run}");
            Assert.That(payload.Summary.FileCount, Is.EqualTo(40), $"run {run}: the summary counts files the cap cut");
        }
    }

    [Test]
    [Description("blocking_error_search_text_cap_reports_no_more_data_and_returns_varying_rows.md: one maxResults cap spans literal and regex rows together.")]
    public async Task SearchSolutionText_LiteralAndRegexRows_ShareOneCap()
    {
        SetSource(CapMixedSource, "Test.cs");

        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "a.b", maxResults: 3, fileGlob: null, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.False);
        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Matches.Select(r => (r.Line, r.MatchedAs)), Is.EqualTo(new[] { (2, MatchKind.Literal), (3, MatchKind.Regex), (4, MatchKind.Literal) }));
        Assert.That(payload.Summary.TotalCount, Is.EqualTo(5));
        Assert.That(payload.OtherData, Has.Some.Matches<OtherDataItem>(i => i.Source == OtherDataItem.Sources.Search && i.Severity == FindingSeverity.Caution), "the truncation warning is a Search note at Caution");
    }

    [Test]
    public async Task SearchSolutionText_LineMatchedSeveralTimes_IsOneRowAndCountsOnce()
    {
        // Line 2 holds two literal matches; line 3 holds a regex match before its literal match.
        SetSource("namespace TestProj;\n// a.b a.b\n// axb a.b\n", "Test.cs");

        var result = await TestCall.Run(() => _workspaceTools.Search.Search(reason: "test message", mode: SearchMode.text, query: "a.b", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        var payload = (TextSearchResult)result.SuccessData!;
        Assert.That(payload.Matches.Select(r => r.Line), Is.EqualTo(new[] { 2, 3 }));
        Assert.That(payload.Summary.TotalCount, Is.EqualTo(2));
    }

    // --- LoadSolutionTool ---

    [Test]
    public async Task LoadSolution_NonExistentPath_ReturnsErrorString()
    {
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.LoadSolution(reason: "test message", solutionPath: "fake_path.sln"));
        Assert.That(!result.IsError, Is.False, "nonexistent solution path should not succeed");
        Assert.That(result.ErrorData?.Message, Is.Not.Null.And.Not.Empty, "should carry an error message");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- ListWorkspaceSolutionsTool ---

    [Test]
    public void ListWorkspaceSolutions_PathWrappedInQuotes_StillResolvesDirectory()
    {
        // Regression: workspacePath used to go straight to Directory.Exists with no
        // sanitization, so a path wrapped in stray quotes (e.g. copied from a shell example)
        // failed even though the underlying directory existed.
        var tempDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelTests_" + Guid.NewGuid());
        Directory.CreateDirectory(tempDir);
        try
        {
            var wrappedPath = $"  \"{tempDir}\"  ";

            var result = TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListWorkspaceSolutions(reason: "test message", workspacePath: wrappedPath));

            Assert.That(!result.IsError, Is.True,
                "A workspacePath wrapped in quotes/whitespace must still resolve to the real directory.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void ListWorkspaceSolutions_UnknownPath_ReturnsNotFound()
    {
        var result = TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListWorkspaceSolutions(reason: "test message", workspacePath: Path.Combine(Path.GetTempPath(), "RoslynSentinelTests_DoesNotExist_" + Guid.NewGuid())));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public void ListWorkspaceSolutions_DriveRoot_RejectedInsteadOfScanningWholeDrive()
    {
        // Regression: a model passed workspacePath:"/" (a plausible "search from root" guess),
        // which Directory.Exists resolves to the current drive's root on Windows, sending an
        // uncancellable Directory.EnumerateFiles(..., AllDirectories) across the entire C: drive ->
        // observed hanging 30+ minutes while climbing to 4.6GB RAM in a real model-eval run.
        var driveRoot = Path.GetPathRoot(Path.GetTempPath())!;

        var result = TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListWorkspaceSolutions(reason: "test message", workspacePath: driveRoot));

        Assert.That(!result.IsError, Is.False, "scanning an entire drive root must be rejected, not attempted");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo("InvalidArgument"));
    }

    [Test]
    public void ListWorkspaceSolutions_BareSlash_RejectedInsteadOfScanningWholeDrive()
    {
        // "/" is the exact value observed triggering the hang above -> NormalizeWirePath leaves it
        // untouched, and Directory.Exists("/") is true on Windows (resolves to the current drive).
        var result = TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.ListWorkspaceSolutions(reason: "test message", workspacePath: "/"));

        Assert.That(!result.IsError, Is.False, "'/' resolves to a drive root and must be rejected");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo("InvalidArgument"));
    }

    // --- Diagnose ---

    // GetExternalChanges/AcknowledgeSync tests moved to AdminToolsTests.cs ->
    // ListExternalDiskChanges/AcknowledgeExternalFileChanges moved to AdminTools
    // (RoslynSentinel.Tools.Basic/AdminTools.cs), gated behind the "Admin" mode. See
    // docs/current/ideas/closed/idea_external_drift_hard_blocker.md.

    // --- ApplyDiffTool (consolidated: format × action; formerly named ProposedChange) ---

    [Test]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyDiff_Diff_Validate_ReturnsDiagnosticReport()
    {
        using var workspace = InMemoryWorkspace.Create(("Test.cs", SimpleSource));

        var result = await TestCall.Run(() => BuildInMemoryWholeFileWriteTools(workspace.Manager).ApplyDiffTool(reason: "test message", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.validate, filePath: workspace.PathOf("Test.cs"), unifiedDiff: AddNameDiff));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData, Is.TypeOf<DiagnosticReport>());
        Assert.That(((DiagnosticReport)result.SuccessData!).IsError, Is.False);
        Assert.That(workspace.ReadText("Test.cs"), Is.EqualTo(SimpleSource), "validate must not write");
    }

    // The relative-path refusal of a solution with no root directory, one test per diff tool.
    [Test]
    [Category("WholeFileWriteTools")]
    [Category("MessageTextSubject")] // the refusal text names the cause; the code alone is shared by several refusals
    public async Task ApplyDiff_RelativePathWithoutSolutionRoot_ReturnsInvalidArgument()
    {
        SetSource(SimpleSource, "Test.cs");

        var result = await TestCall.Run(() => _wholeFileWriteTools.ApplyDiffTool(reason: "test message", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.validate, filePath: "Test.cs", unifiedDiff: AddNameDiff));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Is.EqualTo("ApplyDiff: 'filePath' ('Test.cs') could not be resolved: the loaded solution has no root directory to resolve a relative path against. Pass an absolute path."));
    }

    [Test]
    [Category("WholeFileWriteTools")]
    [Category("MessageTextSubject")] // the refusal text names the cause; the code alone is shared by several refusals
    public async Task ApplyUnifiedDiff_RelativePathWithoutSolutionRoot_ReturnsInvalidArgument()
    {
        SetSource(SimpleSource, "Test.cs");

        var result = await TestCall.Run(() => _wholeFileWriteTools.ApplyUnifiedDiffTool(reason: "test message", action: ProposedChangeAction.validate, filePath: "Test.cs", unifiedDiff: AddNameDiff));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Is.EqualTo("ApplyUnifiedDiff: 'filePath' ('Test.cs') could not be resolved: the loaded solution has no root directory to resolve a relative path against. Pass an absolute path."));
    }

    // Adds a property to the one-line SimpleSource.
    private const string AddNameDiff = "--- Test.cs\n+++ Test.cs\n@@ -1,1 +1,1 @@\n-namespace TestProj; public class Order { public int Id { get; set; } }\n+namespace TestProj; public class Order { public int Id { get; set; } public string Name { get; set; } }";

    private static WholeFileWriteService BuildInMemoryWholeFileWriteTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(workspaceManager);

    [Test]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyDiff_Files_Validate_ReturnsDiagnosticReport()
    {
        SetSource(SimpleSource, "Test.cs");
        var changes = new Dictionary<string, string>
        {
            ["Test.cs"] = SimpleSource + " // changed"
        };
        var result = await TestCall.Run(() => _wholeFileWriteTools.ApplyDiffTool(reason: "test message", changesetFormat: ChangesetFormat.files, action: ProposedChangeAction.validate, changes: changes));
        Assert.That(result.IsError, Is.False); Assert.That(result.ErrorData, Is.Null);
    }

    [Test]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyDiff_Diff_Apply_NonExistentFile_ReturnsStructuredError()
    {
        using var workspace = InMemoryWorkspace.Create(("Test.cs", SimpleSource));

        var result = await TestCall.Run(() => BuildInMemoryWholeFileWriteTools(workspace.Manager).ApplyDiffTool(reason: "test message", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.apply, filePath: workspace.PathOf("NonExistent.cs"), unifiedDiff: "--- a\n+++ b\n@@ -1 +1 @@\n-old\n+new"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData.Message);
        Assert.That(workspace.ReadText("Test.cs"), Is.EqualTo(SimpleSource));
    }

    // --- ApplyUnifiedDiffTool (diff-only sibling of ApplyDiffTool; filepath+unifiedDiff always required) ---

    [Test]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyUnifiedDiff_Validate_ReturnsDiagnosticReport()
    {
        using var workspace = InMemoryWorkspace.Create(("Test.cs", SimpleSource));

        var result = await TestCall.Run(() => BuildInMemoryWholeFileWriteTools(workspace.Manager).ApplyUnifiedDiffTool(reason: "test message", action: ProposedChangeAction.validate, filePath: workspace.PathOf("Test.cs"), unifiedDiff: AddNameDiff));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData, Is.TypeOf<DiagnosticReport>());
        Assert.That(((DiagnosticReport)result.SuccessData!).IsError, Is.False);
        Assert.That(workspace.ReadText("Test.cs"), Is.EqualTo(SimpleSource), "validate must not write");
    }

    [Test]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyUnifiedDiff_MissingFilepath_ReturnsInvalidArgument()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _wholeFileWriteTools.ApplyUnifiedDiffTool(reason: "test message", action: ProposedChangeAction.apply, filePath: "", unifiedDiff: "--- a\n+++ b\n@@ -1 +1 @@\n-old\n+new"));

        Assert.That(result.IsError, Is.True); Assert.That(result.ErrorData!.Message, Is.EqualTo("ApplyUnifiedDiff: 'filePath' is required (it names the single file the unifiedDiff applies to)."));
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyUnifiedDiff_MissingUnifiedDiff_ReturnsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create(("Test.cs", SimpleSource));

        var result = await TestCall.Run(() => BuildInMemoryWholeFileWriteTools(workspace.Manager).ApplyUnifiedDiffTool(reason: "test message", action: ProposedChangeAction.apply, filePath: workspace.PathOf("Test.cs"), unifiedDiff: ""));

        Assert.That(result.IsError, Is.True); Assert.That(result.ErrorData!.Message, Is.EqualTo("ApplyUnifiedDiff: 'unifiedDiff' is required."));
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyUnifiedDiff_Apply_NonExistentFile_ReturnsStructuredError()
    {
        using var workspace = InMemoryWorkspace.Create(("Test.cs", SimpleSource));

        var result = await TestCall.Run(() => BuildInMemoryWholeFileWriteTools(workspace.Manager).ApplyUnifiedDiffTool(reason: "test message", action: ProposedChangeAction.apply, filePath: workspace.PathOf("NonExistent.cs"), unifiedDiff: "--- a\n+++ b\n@@ -1 +1 @@\n-old\n+new"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData.Message);
        Assert.That(workspace.ReadText("Test.cs"), Is.EqualTo(SimpleSource));
    }

    [Test]
    [Category("WholeFileWriteTools")] // sentinel:auto-category
    public async Task ApplyDiff_Files_Apply_EmptyChanges_ReturnsResult()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _wholeFileWriteTools.ApplyDiffTool(reason: "test message", changesetFormat: ChangesetFormat.files, action: ProposedChangeAction.apply, changes: new Dictionary<string, string>()));
        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Does.Contain("\"Summary\":\"Applied changes to 0 file(s) successfully (0 delete(s)). 0 failures.\""));
    }

    // --- RetryFailedChangesTool ---

    [Test]
    public async Task RetryFailedChanges_NoFailedChanges_IsNotFound()
    {
        UseRealManager();
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- GetDiagnosticsTool (consolidated: file, project, solution) ---

    [Test]
    public async Task GetDiagnostics_File_ValidFile_ReturnsSummary()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.GetDiagnostics(reason: "test message", scope: ToolScope.file, scopeName: "Test.cs"));
        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Is.EqualTo("{\"Errors\":0,\"Warnings\":0,\"Details\":[],\"BuildVerification\":null}"));
    }

    // --- SafeDelete ---

    [Test]
    public async Task SafeDelete_NonSymbolPosition_ReturnsNotFound()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: "Test.cs", projectName: "", docCommentId: "", line: 1, column: 1));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    private const string DeadMethodSource = @"
namespace TestProj;
public class Order
{
    public int Id { get; set; }

    private string BuildInternalDebugLabel()
    {
        return ""debug"";
    }
}";

    [Test]
    [Description("Regression (ContosoOrders live agent run, attempt 5): the contextSnippet/lineBefore/"
                 + "lineAfter fallback path was documented on DeleteUnusedSymbol's own [Description] "
                 + "but never wired to any resolution logic, leaving an agent with only a raw line/column "
                 + "pair to identify a target - and no other tool exposes a column, only a line, making "
                 + "that pair effectively unobtainable too. A live agent hit exactly this: it had a line "
                 + "number from SearchSolutionText but no column, called the tool with line-only, and got "
                 + "a generic 'requires either (sessionId, projectName, docCommentId) or (line, column)' "
                 + "error before falling back to RemoveMember(skipPrecheck: true) instead.")]
    public async Task DeleteUnusedSymbol_SymbolNameOnly_DeletesZeroUsageMethod()
    {
        using var workspace = InMemoryWorkspace.Create(("TestProj/Test.cs", DeadMethodSource));
        var tools = BuildInMemoryTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("TestProj/Test.cs"), symbolName: "BuildInternalDebugLabel"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("TestProj/Test.cs"), Does.Not.Contain("BuildInternalDebugLabel"));
    }

    [Test]
    public async Task DeleteUnusedSymbol_SymbolNameWithContextSnippet_DisambiguatesAndDeletes()
    {
        using var workspace = InMemoryWorkspace.Create(("TestProj/Test.cs", DeadMethodSource));
        var tools = BuildInMemoryTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("TestProj/Test.cs"), symbolName: "BuildInternalDebugLabel",
            contextSnippet: "private string BuildInternalDebugLabel()"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("TestProj/Test.cs"), Does.Not.Contain("BuildInternalDebugLabel"));
    }

    [Test]
    public async Task DeleteUnusedSymbol_SymbolNameNotFound_ReturnsActionableError()
    {
        using var workspace = InMemoryWorkspace.Create(("TestProj/Test.cs", DeadMethodSource));
        var tools = BuildInMemoryTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("TestProj/Test.cs"), symbolName: "NoSuchMethod"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.Message, Does.Contain("NoSuchMethod"));
        Assert.That(workspace.ReadText("TestProj/Test.cs"), Does.Contain("BuildInternalDebugLabel"));
    }

    [Test]
    [Description("sessionId is no longer an exposed parameter: docCommentId + projectName alone "
                 + "(as returned by Search, mode: symbol or references) must be sufficient, since no tool "
                 + "ever surfaces a sessionId for a caller to pass back in.")]
    public async Task DeleteUnusedSymbol_DocCommentIdAndProjectNameOnly_NoLongerRequiresSessionId()
    {
        using var workspace = InMemoryWorkspace.Create(("TestProj/Test.cs", DeadMethodSource));
        var tools = BuildInMemoryTools(workspace.Manager);

        var docCommentId = "M:TestProj.Order.BuildInternalDebugLabel";
        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("TestProj/Test.cs"), projectName: "InMemoryProject", docCommentId: docCommentId));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("TestProj/Test.cs"), Does.Not.Contain("BuildInternalDebugLabel"));
    }

    [Test]
    public async Task DeleteUnusedSymbol_DocCommentIdWithoutProjectName_NamesTheRequiredProjectAndDeclaringProject()
    {
        using var workspace = InMemoryWorkspace.Create(("TestProj/Test.cs", DeadMethodSource));
        var tools = BuildInMemoryTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("TestProj/Test.cs"), docCommentId: "M:TestProj.Order.BuildInternalDebugLabel"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("projectName is required with docCommentId").And.Contain("InMemoryProject"));
        Assert.That(workspace.ReadText("TestProj/Test.cs"), Does.Contain("BuildInternalDebugLabel"));
    }

    [Test]
    public async Task DeleteUnusedSymbol_ProjectNameWithoutDocCommentId_SaysDocCommentIdIsRequired()
    {
        using var workspace = InMemoryWorkspace.Create(("TestProj/Test.cs", DeadMethodSource));
        var tools = BuildInMemoryTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("TestProj/Test.cs"), projectName: "InMemoryProject"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("docCommentId is required with projectName"));
    }

    [Test]
    public async Task DeleteUnusedSymbol_LineWithoutColumn_SaysColumnIsRequired()
    {
        using var workspace = InMemoryWorkspace.Create(("TestProj/Test.cs", DeadMethodSource));
        var tools = BuildInMemoryTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("TestProj/Test.cs"), line: 5));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("column is required with line"));
    }

    [Test]
    public async Task DeleteUnusedSymbol_ColumnWithoutLine_SaysLineIsRequired()
    {
        using var workspace = InMemoryWorkspace.Create(("TestProj/Test.cs", DeadMethodSource));
        var tools = BuildInMemoryTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("TestProj/Test.cs"), column: 5));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("line is required with column"));
    }

    [Test]
    public async Task DeleteUnusedSymbol_NoIdentifyingParameters_KeepsGenericRequiresOneOfMessage()
    {
        using var workspace = InMemoryWorkspace.Create(("TestProj/Test.cs", DeadMethodSource));
        var tools = BuildInMemoryTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceProjectManagement.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("TestProj/Test.cs")));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("requires one of"));
    }

    // --- CreateProjectTool ---

    [Test]
    public async Task CreateProject_NewProjectName_ReturnsStructuredError()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.CreateProject(reason: "test message", projectName: "NewTestProject"));

        Assert.That(result.IsError, Is.True); Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet)); Assert.That(result.ErrorData!.Message, Does.StartWith("Solution path not found: no solution file path is known"));
        Assert.That(result.ErrorData, Is.Not.Null);
    }

    [Test]
    public async Task GetDiagnostics_Project_KnownProject_ReturnsSummary()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.GetDiagnostics(reason: "test message", scope: ToolScope.project, scopeName: "TestProj"));
        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Is.EqualTo("{\"Errors\":0,\"Warnings\":0,\"Details\":[],\"BuildVerification\":null}"));
    }

    [Test]
    public async Task GetDiagnostics_Solution_ReturnsSummary()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.GetDiagnostics(reason: "test message", scope: ToolScope.solution));
        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Is.EqualTo("{\"Errors\":0,\"Warnings\":0,\"Details\":[],\"BuildVerification\":null}"));
    }

    // --- BuildTool ---

    [Test]
    public async Task Build_QuickBuild_CleanSource_ReturnsSuccess()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        Assert.That(!result.IsError, Is.True);
        var data = (BuildResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Succeeded));
        Assert.That(data.ErrorCount, Is.Zero);
        Assert.That(data.ExitCode, Is.Null, "quickBuild does not run a subprocess.");
    }

    [Test]
    public async Task Build_QuickBuild_SourceWithCompileError_ReturnsBuildFailure()
    {
        SetSource("namespace TestProj; public class Order { this is not valid C# }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        Assert.That(result.IsError, Is.True, "A failed build is reported as isError:true; the BuildResult is still carried in SuccessData.");
        var data = (BuildResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Failed));
        Assert.That(data.ErrorCount, Is.GreaterThan(0));
    }

    [Test]
    public async Task Build_QuickBuild_RepeatedDiagnosticAcrossFiles_ErrorSummaryGroupsByIdAsync()
    {
        static string MissingUsingSource(string className) => $"namespace TestProj; public class {className} {{ public UndeclaredType Field; }}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj",
        [
            ("A.cs", MissingUsingSource("A")),
            ("B.cs", MissingUsingSource("B")),
            ("C.cs", MissingUsingSource("C")),
        ]);
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        Assert.That(result.IsError, Is.True);
        var data = (BuildResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Failed));
        Assert.That(data.ErrorCount, Is.EqualTo(3), "one CS0246 (undeclared type) per file.");
        Assert.That(data.ErrorSummary, Is.Not.Empty);
        var group = data.ErrorSummary.Single(g => g.DiagnosticId == "CS0246");
        Assert.That(group.Count, Is.EqualTo(3));
        Assert.That(group.Locations, Has.Count.EqualTo(3));
        Assert.That(data.WarningSummary, Is.Empty);
    }

    [Test]
    [Category("DiagnosticSummary")] // sentinel:auto-category
    public async Task GetDiagnostics_VerifyQuickBuild_AttachesBuildVerification()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.GetDiagnostics(reason: "test message", scope: ToolScope.solution, verify: BuildVerifyLevel.quickBuild));

        Assert.That(!result.IsError, Is.True);
        var data = (DiagnosticSummary)result.SuccessData!;
        Assert.That(data.BuildVerification, Is.Not.Null);
        Assert.That(data.BuildVerification!.Outcome, Is.EqualTo(BuildOutcome.Succeeded));
    }

    [Test]
    public async Task GetWorkspaceHealth_VerifyQuickBuild_AttachesBuildVerification()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceHealthMisc.GetWorkspaceHealth(reason: "test message", verify: BuildVerifyLevel.quickBuild));

        Assert.That(!result.IsError, Is.True);
        var data = (WorkspaceHealthReport)result.SuccessData!;
        Assert.That(data.BuildVerification, Is.Not.Null);
    }
    [Test]
    public async Task Build_QuickBuild_ZeroProjectScope_ReturnsStructuredErrorWithScopeResolvedNothingFact()
    {
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NoProjects));
        Assert.That(result.ErrorData!.Facts, Has.Count.EqualTo(1));
        Assert.That(((RoslynSentinel.Engines.BuildTest.BuildHint)result.ErrorData!.Facts[0]).Key,
            Is.EqualTo(RoslynSentinel.Engines.BuildTest.BuildHintKey.ScopeResolvedNothing));
    }

    [Test]
    public async Task Build_QuickBuild_CleanSolution_ReturnsSucceededWithProjectsCompiled()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        Assert.That(!result.IsError, Is.True);
        var data = (BuildResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Succeeded));
        Assert.That(data.ProjectsCompiled, Is.Not.Empty);
        Assert.That(data.ExitCode, Is.Null);
    }

    [Test]
    public async Task Build_QuickBuild_CleanSolution_ReturnsSucceededOutcomeAndHasNoTails()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        Assert.That(!result.IsError, Is.True);
        var data = (BuildResult)result.SuccessData!;
        Assert.That(data.StdoutTail, Is.Null);
        Assert.That(data.StderrTail, Is.Null);
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Succeeded));
        Assert.That(data.ErrorCount, Is.Zero);
    }

    [Test]
    public async Task Build_QuickBuild_CompileError_ReturnsBuildFailedCode()
    {
        SetSource("namespace TestProj; public class Order { this is not valid C# }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.BuildFailed));
    }

    [Test]
    public async Task Build_QuickBuild_GenuineCompileError_ProjectsCompiledStillNonEmpty()
    {
        SetSource("namespace TestProj; public class Order { this is not valid C# }", "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        Assert.That(result.IsError, Is.True);
        var data = (BuildResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Failed));
        Assert.That(data.ErrorCount, Is.GreaterThan(0));
        Assert.That(data.ProjectsCompiled, Is.Not.Empty, "it compiled and had errors -- must not collapse into NotRun.");
    }

    [Test]
    public async Task Build_FullBuild_NoRealSolutionOnDisk_ReturnsStructuredErrorNotCrashAsync()
    {
        // TestSolutionBuilder's in-memory solution has no on-disk FilePath, so RunFullBuildAsync
        // (which always shells out to "dotnet build" against a real path) cannot run here. This
        // guards that the fixture-only case fails cleanly rather than crashing -- a real ExitCode/
        // Outcome regression check needs an on-disk solution and belongs in an integration test.
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.fullBuild));

        Assert.That(result.IsError, Is.True); Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded)); // NOTE: engine: message embeds the server start time, so only the code is pinned
        Assert.That(result.ErrorData, Is.Not.Null);
    }
    // --- SplitProjectByFolderTool ---

    [Test]
    public async Task SplitProjectByFolder_NonExistentFolder_ReturnsStructuredError()
    {
        SetSource(SimpleSource, "Test.cs");
        var result = await TestCall.Run(() => _workspaceTools.WorkspaceProjectManagement.SplitProjectByFolder(reason: "test message", sourceProjectName: "TestProj", folderName: "NonExistentFolder", targetProjectName: "NewProject"));

        // The tool is a declared stub: it refuses before creating the target project instead of reporting a simulated move.
        Assert.That(result.IsError, Is.True);
        RoslynSentinel.Tests.Support.ErrorAssert.Is(result.ErrorData, FailureCode.NotImplemented, "is not implemented");
        Assert.That(result.ErrorData, Is.Not.Null);
    }
}
