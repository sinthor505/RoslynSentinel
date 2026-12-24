// Regression coverage for finding_batch_edit_errors_lose_tool_exception_code.
//
// A ReplaceSnippetTool batch whose oldContent matched several places answered errorCode
// "InvalidArgument" even though the message said "ambiguous": the batch loop caught the
// ToolAmbiguousMatchException and kept only its text. The code must follow the cause.
//
// About the tool's error codes, so it runs on an InMemoryWorkspace (no temp directory, MSBuild load or disk write).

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
public class ReplaceSnippetErrorCodeTests
{
    private const string DupHolderRelativePath = "ContosoOrders.Core/DupHolder.cs";
    private const string DupHolderSource = "class DupHolder { void A() { Run(); } void B() { Run(); } void Run() { } }";

    private const string MemberDupRelativePath = "ContosoOrders.Core/MemberDup.cs";
    private const string MemberDupSource =
        "class MemberDup\n" +
        "{\n" +
        "    void FirstMethod()\n" +
        "    {\n" +
        "        var total = Compute();\n" +
        "        Log(total);\n" +
        "    }\n" +
        "\n" +
        "    void SecondMethod()\n" +
        "    {\n" +
        "        var total = Compute();\n" +
        "        Log(total);\n" +
        "    }\n" +
        "\n" +
        "    int Compute() => 1;\n" +
        "\n" +
        "    void Log(int x) { }\n" +
        "}\n";

    private const string MemberDupRepeatedBlock = "        var total = Compute();\n        Log(total);";

    // The file has "    int Compute() => 1;", a blank line, then "    void Log(int x) { }". This block starts mid-token
    // ("nt" of "int"), so it matches only at a looser tier and its C# tokens never equal a file window: the token
    // step does not accept it. It stays a looser-tier-only candidate, unique and reported as Ambiguous or looser.
    private const string MemberDupLooserBlock = "nt Compute() => 1;\n\nvoid Log(int x) { }";

    private const string MemberDupMissingBlock = "NotInTheFile();";

    private sealed record Harness(InMemoryWorkspace Workspace, WorkspaceServiceSet Tools) : IDisposable
    {
        public string DupHolderPath => Workspace.PathOf(DupHolderRelativePath);

        public string DupHolderText => Workspace.ReadText(DupHolderRelativePath);

        public void Dispose() => Workspace.Dispose();
    }

    private static Harness CreateHarness()
    {
        var workspace = InMemoryWorkspace.Create(
            (DupHolderRelativePath, DupHolderSource),
            (MemberDupRelativePath, MemberDupSource));
        var manager = workspace.Manager;

        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
        return new Harness(workspace, tools);
    }

    [Test]
    public async Task ReplaceSnippet_Batch_AmbiguousOldContent_ReportsAmbiguousCodeAndNamesOldContentAsync()
    {
        using var h = CreateHarness();
        var original = h.DupHolderText;

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "error code regression ambiguous batch",
            action: ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = h.DupHolderPath, OldContent = "Run();", NewContent = "Run(1);" }]));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData.Message, Does.Contain("oldContent is ambiguous").And.Not.Contain("contextSnippet"),
            "the message must name the parameter the caller actually passed");
        Assert.That(h.DupHolderText, Is.EqualTo(original), "a rejected batch must not write anything");
    }

    [Test]
    public async Task ReplaceSnippet_Single_NewContentWithToolCallMarkup_IsRejectedBeforeApplyingAsync()
    {
        using var h = CreateHarness();
        var original = h.DupHolderText;

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "newContent markup single",
            action: ProposedChangeAction.apply,
            filePath: h.DupHolderPath, oldContent: "void Run() { }", newContent: "void Run() { }</parameter>"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("newContent contains tool-call markup '</parameter>' that would be written into the code; remove it"));
        Assert.That(h.DupHolderText, Is.EqualTo(original), "a rejected edit must not write anything");
    }

    [Test]
    public async Task ReplaceSnippet_Batch_NewContentWithToolCallMarkup_RejectsTheWholeBatchNamingTheEditAsync()
    {
        using var h = CreateHarness();
        var original = h.DupHolderText;

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "newContent markup batch",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = h.DupHolderPath, OldContent = "void A()", NewContent = "void A2()" },
                new SnippetEdit { FilePath = h.DupHolderPath, OldContent = "void Run() { }", NewContent = "void Run() { }\n</invoke>" },
            ]));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("batchEdits[1]"));
        Assert.That(result.ErrorData.Message, Does.Contain("newContent contains tool-call markup '</invoke>' that would be written into the code; remove it"));
        Assert.That(h.DupHolderText, Is.EqualTo(original), "the valid first edit must not be applied either");
    }

    [Test]
    public async Task ReplaceSnippet_NewContentMarkupTheFileAlreadyContains_IsNotRejectedAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("ContosoOrders.Core/Mk.cs", "class Mk\n{\n    // closes with </parameter> in prose\n    void M() { }\n}\n"));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "newContent markup already in file",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf("ContosoOrders.Core/Mk.cs"), oldContent: "void M() { }", newContent: "void M() { } // see </parameter> above"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("ContosoOrders.Core/Mk.cs"), Does.Contain("void M() { } // see </parameter> above"));
    }

    [Test]
    public async Task ReplaceSnippet_Batch_MissingOldContent_ReportsNotFoundCodeAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "error code regression missing batch",
            action: ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = h.DupHolderPath, OldContent = "ThisTextIsNotInTheFile();", NewContent = "x" }]));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ReplaceSnippet_Batch_AmbiguousAndMissingTogether_ReportsAmbiguousCodeAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "error code regression mixed batch",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = h.DupHolderPath, OldContent = "Run();", NewContent = "Run(1);" },
                new SnippetEdit { FilePath = h.DupHolderPath, OldContent = "ThisTextIsNotInTheFile();", NewContent = "x" },
            ]));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous),
            "when every rejection is a lookup-style failure the actionable one (disambiguate) wins");
    }

    [Test]
    public async Task ReplaceSnippet_Single_AmbiguousOldContent_ReportsAmbiguousCodeAndNamesOldContentAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "error code regression ambiguous single",
            action: ProposedChangeAction.apply,
            filePath: h.DupHolderPath,
            oldContent: "Run();",
            newContent: "Run(1);"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData.Message, Does.Contain("oldContent is ambiguous").And.Not.Contain("contextSnippet"));
    }

    [Test]
    public async Task ReplaceSnippet_Single_AmbiguousMultiLineOldContent_NamesEnclosingMemberPerMatchAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "member names in ambiguity error single",
            action: ProposedChangeAction.apply,
            filePath: h.Workspace.PathOf(MemberDupRelativePath),
            oldContent: MemberDupRepeatedBlock,
            newContent: "        Log(Compute());"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData.Message, Does.Contain("in FirstMethod").And.Contain("in SecondMethod"));
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(original), "a rejected edit must not write anything");
    }

    [Test]
    public async Task ReplaceSnippet_Batch_AmbiguousMultiLineOldContent_NamesEnclosingMemberPerMatchAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "member names in ambiguity error batch",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit
                {
                    FilePath = h.Workspace.PathOf(MemberDupRelativePath),
                    OldContent = MemberDupRepeatedBlock,
                    NewContent = "        Log(Compute());",
                },
            ]));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData.Message, Does.Contain("in FirstMethod").And.Contain("in SecondMethod"));
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(original), "a rejected batch must not write anything");
    }

    /// <summary>
    /// The offset and the 1-based line of the Nth (0-based) occurrence of <see cref="MemberDupRepeatedBlock"/>,
    /// computed from the real harness text so the tests never hard-code a line number.
    /// </summary>
    private static (int Offset, int Line) LocateRepeatedBlock(string text, int occurrence)
    {
        var offset = -1;
        for (var i = 0; i <= occurrence; i++)
        {
            offset = text.IndexOf(MemberDupRepeatedBlock, offset + 1, StringComparison.Ordinal);
            Assert.That(offset, Is.GreaterThanOrEqualTo(0), "the harness source must contain the repeated block");
        }

        var line = text.Take(offset).Count(c => c == '\n') + 1;
        return (offset, line);
    }

    [Test]
    public async Task ReplaceSnippet_Single_UniqueMatchInFileWithRepeatedBlocks_StillSucceedsAsync()
    {
        using var h = CreateHarness();

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "unique match unchanged",
            action: ProposedChangeAction.apply,
            filePath: h.Workspace.PathOf(MemberDupRelativePath),
            oldContent: "int Compute() => 1;",
            newContent: "int Compute() => 2;"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Does.Contain("int Compute() => 2;"));
    }

    [Test]
    public async Task ReplaceSnippet_Single_WithinMember_SelectsThatMatchAndEditsOnlyThereAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        const string replacement = "        Log(Compute());";
        var (firstOffset, _) = LocateRepeatedBlock(original, 0);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "withinMember selects first match",
            action: ProposedChangeAction.apply,
            filePath: h.Workspace.PathOf(MemberDupRelativePath),
            oldContent: MemberDupRepeatedBlock,
            newContent: replacement,
            withinMember: "FirstMethod"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var expected = original.Remove(firstOffset, MemberDupRepeatedBlock.Length).Insert(firstOffset, replacement);
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(expected), "only the FirstMethod block may change");
    }

    [Test]
    public async Task ReplaceSnippet_Single_MatchLine_SelectsTheMatchStartingThereAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        const string replacement = "        Log(Compute());";
        var (secondOffset, secondLine) = LocateRepeatedBlock(original, 1);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "matchLine selects second match",
            action: ProposedChangeAction.apply,
            filePath: h.Workspace.PathOf(MemberDupRelativePath),
            oldContent: MemberDupRepeatedBlock,
            newContent: replacement,
            matchLine: secondLine));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var expected = original.Remove(secondOffset, MemberDupRepeatedBlock.Length).Insert(secondOffset, replacement);
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(expected), "only the SecondMethod block may change");
    }

    [Test]
    public async Task ReplaceSnippet_Single_StaleMatchLine_ReturnsSelectorMismatchErrorAndWritesNothingAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        var (_, firstLine) = LocateRepeatedBlock(original, 0);
        var staleLine = firstLine - 1;

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "stale matchLine",
            action: ProposedChangeAction.apply,
            filePath: h.Workspace.PathOf(MemberDupRelativePath),
            oldContent: MemberDupRepeatedBlock,
            newContent: "        Log(Compute());",
            matchLine: staleLine));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData.Message, Does.Contain("but not at the matchLine you supplied").And.Match($@"matchLine={firstLine}\b"));
        Assert.That(result.ErrorData.Message, Does.Not.Contain("is ambiguous"), "a stale selector is a distinct error from an ambiguity");
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(original), "a rejected edit must not write anything");
    }

    [Test]
    public async Task ReplaceSnippet_Batch_MatchLineAndWithinMember_ResolveAgainstTheOriginalTextAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        var path = h.Workspace.PathOf(MemberDupRelativePath);
        const string firstReplacement = "        Log(Compute());";
        const string secondReplacement = "        Log(Compute() + 1);";
        var (firstOffset, firstLine) = LocateRepeatedBlock(original, 0);
        var (secondOffset, secondLine) = LocateRepeatedBlock(original, 1);

        // The first edit shrinks two lines to one; the second edit's matchLine is still the line
        // in the ORIGINAL file, which only works if every batch edit is anchored against one snapshot.
        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "batch matchLine against original",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = path, OldContent = MemberDupRepeatedBlock, NewContent = firstReplacement, MatchLine = firstLine },
                new SnippetEdit { FilePath = path, OldContent = MemberDupRepeatedBlock, NewContent = secondReplacement, WithinMember = "SecondMethod", MatchLine = secondLine },
            ]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var expected = original
            .Remove(secondOffset, MemberDupRepeatedBlock.Length).Insert(secondOffset, secondReplacement)
            .Remove(firstOffset, MemberDupRepeatedBlock.Length).Insert(firstOffset, firstReplacement);
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(expected));
    }

    [Test]
    public async Task ReplaceSnippet_Batch_ReturnDiff_EmitsOneHunkPerEditRegionWithCountsThatMatchTheFileAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        var path = h.Workspace.PathOf(MemberDupRelativePath);
        const string firstReplacement = "        Log(Compute());";
        const string secondReplacement = "        Log(Compute() + 1);";
        var (_, firstLine) = LocateRepeatedBlock(original, 0);
        var (_, secondLine) = LocateRepeatedBlock(original, 1);

        // Both edits shrink two lines to one, so the second hunk's new-side start is one line
        // earlier than its old-side start; the second edit's matchLine is an ORIGINAL-file line.
        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "batch returnDiff hunk shape",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = path, OldContent = MemberDupRepeatedBlock, NewContent = firstReplacement, MatchLine = firstLine },
                new SnippetEdit { FilePath = path, OldContent = MemberDupRepeatedBlock, NewContent = secondReplacement, MatchLine = secondLine },
            ],
            returnDiff: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var diff = result.SuccessData!.DiffContent;
        Assert.That(diff, Is.Not.Null.And.Not.Empty);
        Assert.That(diff, Does.Not.Contain("\r"), "diff text must use \\n only");

        var diffLines = diff!.Split('\n');
        var headers = diffLines.Where(l => l.StartsWith("@@ ", StringComparison.Ordinal)).ToList();
        Assert.That(headers, Is.EqualTo(new[]
        {
            $"@@ -{firstLine},2 +{firstLine},1 @@",
            $"@@ -{secondLine},2 +{secondLine - 1},1 @@",
        }), "one hunk per edit region, counts and starts in standard unified-diff form");

        // Each hunk body is one contiguous '-' run followed by one contiguous '+' run.
        var bodySigns = new List<string>();
        foreach (var line in diffLines)
        {
            if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                bodySigns.Add(string.Empty);
            }
            else if (bodySigns.Count > 0 && (line.StartsWith('-') || line.StartsWith('+')))
            {
                bodySigns[^1] += line[0];
            }
        }
        Assert.That(bodySigns, Is.EqualTo(new[] { "--+", "--+" }));

        var originalLines = original.Split('\n');
        var changedLines = h.Workspace.ReadText(MemberDupRelativePath).Split('\n');
        Assert.That(diff, Does.Contain($"-{originalLines[firstLine - 1]}\n-{originalLines[firstLine]}\n+{firstReplacement}\n"));
        Assert.That(diff, Does.Contain($"-{originalLines[secondLine - 1]}\n-{originalLines[secondLine]}\n+{secondReplacement}\n"));
        Assert.That(changedLines[firstLine - 1], Is.EqualTo(firstReplacement), "first hunk's new start must point at its replacement in the real file");
        Assert.That(changedLines[secondLine - 2], Is.EqualTo(secondReplacement), "second hunk's new start must point at its replacement in the real file");
    }

    [Test]
    public async Task ReplaceSnippet_Single_ReturnDiff_EmitsOneHunkWithCountsThatMatchTheFileAsync()
    {
        // Protects the diff step of the apply tail that single-edit ReplaceSnippet shares with ReplaceRange (BuildDiffFromPreImages).
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        const string replacement = "        Log(Compute());";
        var (_, firstLine) = LocateRepeatedBlock(original, 0);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "single returnDiff hunk shape",
            action: ProposedChangeAction.apply,
            filePath: h.Workspace.PathOf(MemberDupRelativePath),
            oldContent: MemberDupRepeatedBlock,
            newContent: replacement,
            matchLine: firstLine,
            returnDiff: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var diff = result.SuccessData!.DiffContent;
        Assert.That(diff, Is.Not.Null.And.Not.Empty);
        Assert.That(diff, Does.Not.Contain("\r"), "diff text must use \\n only");
        var originalLines = original.Split('\n');
        Assert.That(diff!.Split('\n').Where(l => l.StartsWith("@@ ", StringComparison.Ordinal)), Is.EqualTo(new[] { $"@@ -{firstLine},2 +{firstLine},1 @@" }));
        Assert.That(diff, Does.Contain($"-{originalLines[firstLine - 1]}\n-{originalLines[firstLine]}\n+{replacement}\n"));
    }

    [Test]
    public async Task ReplaceSnippet_TopLevelSelectorWithBatchEdits_IsRejectedAsInvalidArgumentAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        var path = h.Workspace.PathOf(MemberDupRelativePath);
        var batch = new List<SnippetEdit>
        {
            new() { FilePath = path, OldContent = "int Compute() => 1;", NewContent = "int Compute() => 2;" },
        };

        var withMember = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "top-level withinMember with batchEdits",
            action: ProposedChangeAction.apply,
            withinMember: "FirstMethod",
            batchEdits: batch));
        var withLine = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "top-level matchLine with batchEdits",
            action: ProposedChangeAction.apply,
            matchLine: 5,
            batchEdits: batch));

        foreach (var result in new[] { withMember, withLine })
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData.Message, Does.Contain("oldContent is not set"));
        }

        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(original), "a rejected call must not write anything");
    }

    [Test]
    public async Task ReplaceSnippet_Single_MatchLineCopiedFromAmbiguityError_EditsExactlyThatMatchAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        var path = h.Workspace.PathOf(MemberDupRelativePath);
        const string replacement = "        Log(Compute());";
        var (secondOffset, secondLine) = LocateRepeatedBlock(original, 1);

        var ambiguous = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "read selectors off the ambiguity error",
            action: ProposedChangeAction.apply,
            filePath: path,
            oldContent: MemberDupRepeatedBlock,
            newContent: replacement));

        Assert.That(ambiguous.IsError, Is.True);
        Assert.That(ambiguous.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var listed = System.Text.RegularExpressions.Regex.Match(
            ambiguous.ErrorData.Message, @"Candidate 2 of 2 \([^)]*\):\s+(?:withinMember=\""[^\""]*\""\s*)?matchLine=(\d+)\b");
        Assert.That(listed.Success, Is.True, ambiguous.ErrorData.Message);
        var copiedLine = int.Parse(listed.Groups[1].Value);
        Assert.That(copiedLine, Is.EqualTo(secondLine));

        var retry = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "retry with the copied matchLine",
            action: ProposedChangeAction.apply,
            filePath: path,
            oldContent: MemberDupRepeatedBlock,
            newContent: replacement,
            matchLine: copiedLine));

        Assert.That(retry.IsError, Is.False, retry.ErrorData?.Message);
        var expected = original.Remove(secondOffset, MemberDupRepeatedBlock.Length).Insert(secondOffset, replacement);
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(expected), "only the second match may change");
    }

    [Test]
    public async Task ReplaceSnippet_Batch_LooserTierAndNotFoundTogether_ReportsAmbiguousCodeAndWritesNothingAsync()
    {
        using var h = CreateHarness();
        var path = h.Workspace.PathOf(MemberDupRelativePath);
        var original = h.Workspace.ReadText(MemberDupRelativePath);

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "mixed looser-tier and missing batch",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = path, OldContent = MemberDupLooserBlock, NewContent = "void Log(int x) { }" },
                new SnippetEdit { FilePath = path, OldContent = MemberDupMissingBlock, NewContent = "x" },
            ]));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous),
            "a mix of MatchedLooserThanRequested and NotFound reports Ambiguous, not InvalidArgument");
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(original),
            "a rejected batch must not write anything");
    }

    [Test]
    public async Task ReplaceSnippet_Single_UniqueMatchWithWrongMatchLine_AppliesWithNoteAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        var actualLine = Array.FindIndex(original.Split('\n'), line => line.Contains("int Compute() => 1;")) + 1;
        var wrongLine = actualLine + 2;

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "unique oldContent with a wrong matchLine",
            action: ProposedChangeAction.apply,
            filePath: h.Workspace.PathOf(MemberDupRelativePath),
            oldContent: "int Compute() => 1;",
            newContent: "int Compute() => 2;",
            matchLine: wrongLine));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Does.Contain("int Compute() => 2;"));
        Assert.That(result.SuccessData!.ReplacementResult!.Summary,
            Does.Contain($"matchLine {wrongLine} ignored: oldContent occurs once, at line {actualLine}."));
    }

    [Test]
    public async Task ReplaceSnippet_Batch_UniqueMatchWithWrongMatchLine_AppliesWithNoteAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        var path = h.Workspace.PathOf(MemberDupRelativePath);
        var actualLine = Array.FindIndex(original.Split('\n'), line => line.Contains("int Compute() => 1;")) + 1;

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "batch unique oldContent with a wrong matchLine",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = path, OldContent = "int Compute() => 1;", NewContent = "int Compute() => 2;", MatchLine = actualLine + 2 },
            ]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Does.Contain("int Compute() => 2;"));
        Assert.That(result.SuccessData!.ReplacementResult!.Summary, Does.Contain("ignored: oldContent occurs once, at line"));
    }

    [Test]
    public async Task ReplaceSnippet_Single_UniqueMatchWithWrongMatchLineAndWrongWithinMember_StillErrorsAsync()
    {
        using var h = CreateHarness();
        var original = h.Workspace.ReadText(MemberDupRelativePath);
        var actualLine = Array.FindIndex(original.Split('\n'), line => line.Contains("int Compute() => 1;")) + 1;

        var result = await TestCall.Run(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "wrong matchLine and a withinMember that does not hold oldContent",
            action: ProposedChangeAction.apply,
            filePath: h.Workspace.PathOf(MemberDupRelativePath),
            oldContent: "int Compute() => 1;",
            newContent: "int Compute() => 2;",
            withinMember: "FirstMethod",
            matchLine: actualLine + 2));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(h.Workspace.ReadText(MemberDupRelativePath), Is.EqualTo(original), "a rejected edit must not write anything");
    }
}
