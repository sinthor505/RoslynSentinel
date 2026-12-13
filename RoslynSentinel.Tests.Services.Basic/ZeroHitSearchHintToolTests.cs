// DTO-EXEMPT: test fixture class, not a DTO.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

// Zero-hit text Search (ForZeroHitSearch) adds an EditAttribution note when another agent's recent write removed the
// term from disk. Each test uses a FakeWorkspaceManager whose solution lives in its own temp directory.
[TestFixture]
public class ZeroHitSearchHintToolTests
{
    private const string Original = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
    private const string ForeignBefore = "namespace T;\r\npublic class Zorblax\r\n{\r\n}\r\n";

    private string _root;

    [SetUp]
    public void Setup()
    {
        ToolCallContext.Set(new ToolCallContext("me", null, "Search", null, 0) { SessionId = "s1" });
        _root = Path.Combine(Path.GetTempPath(), "ZeroHitSearchHint_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        ToolCallContext.Set(null);
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string FileIn(string name) => Path.Combine(_root, name);

    // The solution carries a file path under _root: GetSolutionRoot() derives the root (and so the operation blob folder
    // the tool searches) from the solution's own FilePath.
    private Solution SolutionWith(string file, string text)
    {
        var workspace = new AdhocWorkspace();
        workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), Path.Combine(_root, "T.slnx")));
        var project = workspace.AddProject("ZeroHitSearchHint", LanguageNames.CSharp);
        return project.AddDocument(Path.GetFileName(file), SourceText.From(text), filePath: file).Project.Solution;
    }

    // The document holds `documentText` in memory; the test writes whatever disk should hold before calling the tool.
    private FakeWorkspaceManager NewManager(string file, string documentText)
    {
        var manager = FakeWorkspaceManager.ReadWrite();
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(SolutionWith(file, documentText));
        return manager;
    }

    // Writes a RenameSymbol blob from another agent whose BeforeSource held `before`, then restores this test's context.
    private async Task WriteForeignBlobAsync(string before)
    {
        var context = new ToolCallContext("other-agent", "implementer", "RenameSymbol", "drop it", 0) { SessionId = "s1" };
        context.MarkWritten(DateTime.UtcNow);
        ToolCallContext.Set(context);
        try
        {
            await OperationBlobWriter.WriteAsync(
                "RenameSymbol",
                Guid.NewGuid().ToString("N")[..8],
                [new OperationItemRecord { FilePath = Path.Combine(_root, "Old.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = before }],
                _root);
        }
        finally
        {
            ToolCallContext.Set(new ToolCallContext("me", null, "Search", null, 0) { SessionId = "s1" });
        }
    }

    private static void SetMe() => ToolCallContext.Set(new ToolCallContext("me", null, "Search", null, 0) { SessionId = "s1" });

    // Evidence notes (EditAttribution, EditEffect) are in the payload's OtherData; this reads them back by Source.
    private static List<OtherDataItem> NotesOf(SentinelCallToolResult<object> result, string source)
    {
        var items = result.SuccessData switch
        {
            RoslynSentinel.Services.Basic.Data.TextSearchResult text => text.OtherData,
            RoslynSentinel.Services.Basic.Data.SymbolListResult list => list.OtherData,
            ReferencesSearchResult refs => refs.OtherData,
            _ => null,
        };
        return items?.Where(i => i.Source == source).ToList() ?? [];
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SearchText_ZeroHits_ForeignRemovalBlob_AddsInfoEditAttributionFinding()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var result = await TestCall.Run(() => readNav.SearchSolutionText(reason: "test zero hit search note for a foreign removal", pattern: "Zorblax"));

        Assert.That(((RoslynSentinel.Services.Basic.Data.TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        var notes = NotesOf(result, "EditAttribution");
        Assert.That(notes, Has.Count.EqualTo(1));
        Assert.That(notes[0].Severity, Is.EqualTo(FindingSeverity.Info));
        Assert.That(notes[0].Message, Does.Contain("Zorblax").And.Contain("other-agent"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SearchText_WithHits_NoEditAttributionFinding()
    {
        var text = Original + "// Zorblax\r\n";
        var file = FileIn("A.cs");
        File.WriteAllText(file, text);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, text);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var result = await TestCall.Run(() => readNav.SearchSolutionText(reason: "test zero hit note is skipped when hits exist", pattern: "Zorblax"));

        Assert.That(((RoslynSentinel.Services.Basic.Data.TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.GreaterThan(0));
        Assert.That(NotesOf(result, "EditAttribution"), Is.Empty);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SearchText_ZeroHits_NoBlobs_NoEditAttributionFinding()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var result = await TestCall.Run(() => readNav.SearchSolutionText(reason: "test zero hit search with no blobs on disk", pattern: "Zorblax"));

        Assert.That(((RoslynSentinel.Services.Basic.Data.TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NotesOf(result, "EditAttribution"), Is.Empty);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AddZeroHitEvidence_SymbolMode_ZeroRecords_ForeignBlob_AddsInfoFinding()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var input = new SentinelCallToolResult<object> { IsError = false, SuccessData = new RoslynSentinel.Services.Basic.Data.SymbolListResult([], null, [new OtherDataItem("X", "pre", FindingSeverity.Info)]) };
        var result = readNav.AddZeroHitEvidence(SearchMode.symbol, "Zorblax", input);

        Assert.That(((RoslynSentinel.Services.Basic.Data.SymbolListResult)result.SuccessData!).OtherData, Has.Count.EqualTo(2));
        Assert.That(NotesOf(result, "X"), Has.Count.EqualTo(1));
        var notes = NotesOf(result, "EditAttribution");
        Assert.That(notes, Has.Count.EqualTo(1));
        Assert.That(notes[0].Severity, Is.EqualTo(FindingSeverity.Info));
        Assert.That(notes[0].Message, Does.Contain("Zorblax").And.Contain("other-agent"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AddZeroHitEvidence_WithRecords_Unchanged()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var input = new SentinelCallToolResult<object> { IsError = false, SuccessData = new RoslynSentinel.Services.Basic.Data.SymbolListResult([new RoslynSentinel.Services.Basic.Data.SolutionSymbolEntry(new RoslynSentinel.Common.Paths.FilePathWrapper(file, _root), "class", "A", null, 1, 4)], null, [new OtherDataItem("X", "pre", FindingSeverity.Info)]) };
        var result = readNav.AddZeroHitEvidence(SearchMode.symbol, "Zorblax", input);

        Assert.That(result, Is.SameAs(input));
        Assert.That(NotesOf(result, "X"), Has.Count.EqualTo(1));
        Assert.That(NotesOf(result, "EditAttribution"), Is.Empty);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AddZeroHitEvidence_TextMode_Unchanged()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var input = new SentinelCallToolResult<object> { IsError = false, SuccessData = new RoslynSentinel.Services.Basic.Data.SymbolListResult([], null) };
        var result = readNav.AddZeroHitEvidence(SearchMode.text, "Zorblax", input);

        Assert.That(result, Is.SameAs(input));
        Assert.That(((RoslynSentinel.Services.Basic.Data.SymbolListResult)result.SuccessData!).OtherData, Is.Null.Or.Empty);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AddZeroHitEvidence_BlankQuery_Unchanged()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var input = new SentinelCallToolResult<object> { IsError = false, SuccessData = new RoslynSentinel.Services.Basic.Data.SymbolListResult([], null) };
        var result = readNav.AddZeroHitEvidence(SearchMode.@class, "", input);

        Assert.That(result, Is.SameAs(input));
        Assert.That(((RoslynSentinel.Services.Basic.Data.SymbolListResult)result.SuccessData!).OtherData, Is.Null.Or.Empty);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AddZeroHitEvidence_IsError_Unchanged()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var input = new SentinelCallToolResult<object> { IsError = true };
        var result = readNav.AddZeroHitEvidence(SearchMode.symbol, "Zorblax", input);

        Assert.That(result, Is.SameAs(input));
        Assert.That(NotesOf(result, "EditAttribution"), Is.Empty);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AddZeroHitEvidence_EmptyDictionary_AddsNoNote()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, Original);
        var readNav = Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var input = new SentinelCallToolResult<object> { IsError = false, SuccessData = new Dictionary<string, string>() };
        var result = readNav.AddZeroHitEvidence(SearchMode.symbol, "Zorblax", input);

        Assert.That(result, Is.SameAs(input));
        Assert.That(NotesOf(result, "EditAttribution"), Is.Empty);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AddZeroHitEvidence_EmptySymbolList_AddsNote()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, Original);
        var readNav = Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        SetMe(); var input = new SentinelCallToolResult<object> { IsError = false, SuccessData = new RoslynSentinel.Services.Basic.Data.SymbolListResult([], null) };
        var result = readNav.AddZeroHitEvidence(SearchMode.@class, "Zorblax", input);

        var notes = NotesOf(result, "EditAttribution");
        Assert.That(notes, Has.Count.EqualTo(1));
        Assert.That(notes[0].Severity, Is.EqualTo(FindingSeverity.Info));
    }

    // TODO: the test name cites NullTotalRecords, a removed envelope field; rename to describe the zero-summary case.
    [Test]
    [CancelAfter(30000)]
    public async Task AddZeroHitEvidence_ReferencesMode_NullTotalRecordsZeroReferences_ForeignBlob_AddsInfoFinding()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync(ForeignBefore);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        // The shape FindReferences returns for a zero-reference success: empty lists and a zero Summary.
        SetMe(); var summary = SummarizeListResult.Build(new List<string>(), p => p);
        var input = new SentinelCallToolResult<object> { IsError = false, SuccessData = new ReferencesSearchResult([], [], summary) };
        var result = readNav.AddZeroHitEvidence(SearchMode.references, "Zorblax", input);

        var notes = NotesOf(result, "EditAttribution");
        Assert.That(notes, Has.Count.EqualTo(1));
        Assert.That(notes[0].Severity, Is.EqualTo(FindingSeverity.Info));
        Assert.That(notes[0].Message, Does.Contain("Zorblax").And.Contain("other-agent"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SearchText_LiteralQueryWithParen_ZeroHits_ForeignRemovalBlob_AddsInfoEditAttributionFinding()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync("public void Foo(int x)\r\n{\r\n}\r\n");
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        // "Foo(" is not a valid regex, so the zero-hit note must match it as a literal substring.
        SetMe(); var result = await TestCall.Run(() => readNav.SearchSolutionText(reason: "test zero hit search note for a literal query containing a paren", pattern: "Foo("));

        Assert.That(((RoslynSentinel.Services.Basic.Data.TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        var notes = NotesOf(result, "EditAttribution");
        Assert.That(notes, Has.Count.EqualTo(1));
        Assert.That(notes[0].Message, Does.Contain("Foo(").And.Contain("other-agent"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SearchText_QueryThatIsBothRegexAndLiteral_ZeroHits_MatchesTheLiteralInTheForeignBlob()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        await WriteForeignBlobAsync("var sum = alpha+beta;\r\n");
        using var manager = NewManager(file, Original);
        var readNav = Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        // As a regex "alpha+beta" does not match its own text, so only the literal match finds the removed line.
        SetMe(); var result = await TestCall.Run(() => readNav.SearchSolutionText(reason: "test zero hit search note for a query that is also a regex", pattern: "alpha+beta"));

        Assert.That(((RoslynSentinel.Services.Basic.Data.TextSearchResult)result.SuccessData!).Summary.TotalCount, Is.EqualTo(0));
        Assert.That(NotesOf(result, "EditAttribution"), Has.Count.EqualTo(1));
    }

    [Test]
    public void SearchSymbol_ZeroHit_AfterARecordedRename_AddsTheEditEffectFinding()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        // A rename of Bar to Baz by an earlier call in the same session, committed to the index the lookup reads.
        var index = new EditEffectIndex();
        var writer = new ToolCallContext("agent-1", null, "RenameSymbol", "rename", 0) { SessionId = "s1" };
        writer.AssignToolCallId("a76e9f1c");
        writer.RecordEffect(EditEffectKind.Renamed, "N.Foo.Bar", "M:N.Foo.Bar", "Bar", "Baz", null, "Foo.cs");
        writer.CommitPendingEffects(index);
        ToolCallContext.Set(new ToolCallContext("me", null, "Search", null, 0) { SessionId = "s1", MissingTerm = "Bar", EditEffects = index });

        var input = new SentinelCallToolResult<object> { IsError = false, SuccessData = new RoslynSentinel.Services.Basic.Data.SymbolListResult([], null) };
        var result = readNav.AddZeroHitEvidence(SearchMode.symbol, "Bar", input);

        Assert.That(((RoslynSentinel.Services.Basic.Data.SymbolListResult)result.SuccessData!).Symbols, Is.Empty);
        var notes = NotesOf(result, "EditEffect");
        Assert.That(notes, Has.Count.EqualTo(1));
        Assert.That(notes[0].Message, Does.Contain("Baz"));
    }

    [Test]
    public void SearchSymbol_ZeroHit_WithNoEffect_AddsNoEditEffectFinding()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        var readNav =Support.Basic.TestTools.WorkspaceReadNavigationService(manager);

        // The index holds no effects, so the lookup for Bar finds nothing and no EditEffect note is added.
        ToolCallContext.Set(new ToolCallContext("me", null, "Search", null, 0) { SessionId = "s1", MissingTerm = "Bar", EditEffects = new EditEffectIndex() });

        var input = new SentinelCallToolResult<object> { IsError = false, SuccessData = new RoslynSentinel.Services.Basic.Data.SymbolListResult([], null) };
        var result = readNav.AddZeroHitEvidence(SearchMode.symbol, "Bar", input);

        Assert.That(((RoslynSentinel.Services.Basic.Data.SymbolListResult)result.SuccessData!).OtherData, Is.Null.Or.Empty);
    }
}
