// Slice 4a of the whitespace-tolerance proposal: ReplaceSnippetTool and its batch form resolve oldContent through
// SnippetResolver (tier IgnoreLineEndings, case-sensitive) and report failures through SnippetErrorFormatter.
// An oldContent that differs from the file only in whitespace trivia (indentation, end-of-line) matches the file's
// C# tokens: the token step accepts it and the apply notes it. A looser-tier near-match that is not token-equivalent
// still fails with MatchedLooserThanRequested, shows the file's own lines, and writes nothing.
// Runs on an InMemoryWorkspace (no temp directory, MSBuild load or disk write).

using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WorkspaceTools")] // sentinel:auto-category
public class ReplaceSnippetLooserTierTests
{
    private const string RelativePath = "ContosoOrders.Core/IndentDemo.cs";

    private const string Source =
        "class IndentDemo\n" +
        "{\n" +
        "    void Work()\n" +
        "    {\n" +
        "        var total = Compute();\n" +
        "        Log(total);\n" +
        "    }\n" +
        "\n" +
        "    int Compute() => 1;\n" +
        "\n" +
        "    void Log(int x) { }\n" +
        "}\n";

    // The file's own two lines.
    private const string FileLineOne = "        var total = Compute();";
    private const string FileLineTwo = "        Log(total);";
    private const string FileBlock = FileLineOne + "\n" + FileLineTwo;

    // Same text, second line indented by 4 spaces instead of 8: matches only at IgnoreIndentation.
    private const string WronglyIndentedBlock = "var total = Compute();\n    Log(total);";

    // One character off ("totals"), so it matches at no tier; the file's closest windows must be listed.
    private const string NoMatchBlock = "var total = Compute();\n        Log(totals);";

    private const string Replacement = "        Log(Compute());";

    private const string VerbatimPath = "ContosoOrders.Core/VerbatimDemo.cs";

    private const string VerbatimSource =
        "class VerbatimDemo\n" +
        "{\n" +
        "    string Text() => @\"line one\n" +
        "    line two\";\n" +
        "}\n";

    private sealed record Harness(InMemoryWorkspace Workspace, WorkspaceServiceSet Tools) : IDisposable
    {
        public string Path => Workspace.PathOf(RelativePath);

        public string Text => Workspace.ReadText(RelativePath);

        public void Dispose() => Workspace.Dispose();
    }

    private static Harness CreateHarness()
    {
        var workspace = InMemoryWorkspace.Create((RelativePath, Source));
        var manager = workspace.Manager;

        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
        return new Harness(workspace, tools);
    }

    [Test]
    public async Task ReplaceSnippet_Single_OldContentDiffersOnlyByIndentation_AppliesAndNotesTokenMatchAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "indentation-only difference",
            action: ProposedChangeAction.apply,
            filePath: h.Path,
            oldContent: WronglyIndentedBlock,
            newContent: Replacement));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.ReplacementResult!.Summary, Does.Contain("by its C# tokens"));
        Assert.That(h.Text, Is.EqualTo(Source.Replace(FileBlock, Replacement)));
    }

    [Test]
    public async Task ReplaceSnippet_Single_FileLinesSentBack_SucceedsAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "resend the file's own lines",
            action: ProposedChangeAction.apply,
            filePath: h.Path,
            oldContent: FileBlock,
            newContent: Replacement));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(h.Text, Is.EqualTo(Source.Replace(FileBlock, Replacement)));
    }

    [Test]
    public async Task ReplaceSnippet_Single_NoMatchAtAnyTier_ListsClosestWindowsAndWritesNothingAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "no match anywhere",
            action: ProposedChangeAction.apply,
            filePath: h.Path,
            oldContent: NoMatchBlock,
            newContent: Replacement));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData.Message, Does.Contain("Closest windows in the file"));
        Assert.That(result.ErrorData.Message, Does.Contain(FileLineOne).And.Contain(FileLineTwo),
            "the closest window must be the file's own text");
        Assert.That(h.Text, Is.EqualTo(Source));
    }

    [Test]
    public async Task ReplaceSnippet_Batch_NoMatchAtAnyTier_CarriesTypedClosestWindowScoresOnTheWireAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "batch where the second item matches nothing",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = h.Path, OldContent = FileLineTwo, NewContent = Replacement },
                new SnippetEdit { FilePath = h.Path, OldContent = NoMatchBlock, NewContent = Replacement }
            ]));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData.Message, Does.Contain("Closest windows in the file"));
        Assert.That(h.Text, Is.EqualTo(Source));

        // The typed field is compact: the item's index, then per window only startLine and score (no file lines).
        var wire = JsonNode.Parse(JsonSerializer.Serialize(result.ErrorData, new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
        var miss = wire["structuredDetail"]!.AsArray().Single()!;
        Assert.That((int)miss["batchIndex"]!, Is.EqualTo(1));
        Assert.That((int)miss["closestWindowTotalCount"]!, Is.GreaterThan(0));
        var windows = miss["closestWindows"]!.AsArray();
        Assert.That(windows, Is.Not.Empty);
        Assert.That((double)windows[0]!["score"]!, Is.GreaterThan(0.0).And.LessThan(1.0));
        Assert.That((int)windows[0]!["startLine"]!, Is.GreaterThan(0));
        Assert.That(windows[0]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "startLine", "score" }));
    }

    [Test]
    public async Task ReplaceSnippet_Batch_RejectedBeforeAnchoring_CarriesNoClosestWindowDetailAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "batch whose item has no oldContent",
            action: ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = h.Path, OldContent = "", NewContent = Replacement }]));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.StructuredDetail, Is.Null);
    }

    [Test]
    public async Task ReplaceSnippet_Batch_OldContentDiffersOnlyByIndentation_AppliesAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "batch indentation-only difference",
            action: ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = h.Path, OldContent = WronglyIndentedBlock, NewContent = Replacement }]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(h.Text, Is.EqualTo(Source.Replace(FileBlock, Replacement)));
    }

    [Test]
    public async Task ReplaceSnippet_Batch_FileLinesSentBack_SucceedsAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "batch resend the file's own lines",
            action: ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = h.Path, OldContent = FileBlock, NewContent = Replacement }]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(h.Text, Is.EqualTo(Source.Replace(FileBlock, Replacement)));
    }

    [Test]
    public async Task ReplaceSnippet_Single_OldContentWithTabsWhereFileHasSpaces_AppliesAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "tabs in oldContent where the file has spaces",
            action: ProposedChangeAction.apply,
            filePath: h.Path,
            oldContent: "\t\tvar total = Compute();\n\t\tLog(total);",
            newContent: Replacement));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(h.Text, Is.EqualTo(Source.Replace(FileBlock, Replacement)));
    }

    [Test]
    public async Task ReplaceSnippet_Single_LooserMatchStartingMidToken_StillFailsAsLooserTierAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "looser match that starts mid-token",
            action: ProposedChangeAction.apply,
            filePath: h.Path,
            oldContent: "otal = Compute();\nLog(total);",
            newContent: Replacement));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.MatchedLooserThanRequested));
        Assert.That(h.Text, Is.EqualTo(Source));
    }

    [Test]
    public async Task ReplaceSnippet_Single_IndentDifferenceInsideVerbatimString_StillFailsAsLooserTierAsync()
    {
        using var workspace = InMemoryWorkspace.Create((RelativePath, Source), (VerbatimPath, VerbatimSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "indentation difference inside a verbatim string literal",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(VerbatimPath),
            oldContent: "string Text() => @\"line one\nline two\";",
            newContent: "string Text() => \"changed\";"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.MatchedLooserThanRequested));
        Assert.That(workspace.ReadText(VerbatimPath), Is.EqualTo(VerbatimSource));
    }

    [Test]
    public async Task ReplaceSnippet_Single_TokenMatchWithUnindentedNewContent_WritesFileIndentationAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "unindented newContent re-indented to the file",
            action: ProposedChangeAction.apply,
            filePath: h.Path,
            oldContent: WronglyIndentedBlock,
            newContent: "Log(Compute());\nLog(0);"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(h.Text, Is.EqualTo(Source.Replace(FileBlock, "        Log(Compute());\n        Log(0);")));
    }
}
