// ReplaceSnippetTool's batch path (the 'batchEdits' parameter). Per the design doc
// (docs/current/proposals/closed/proposal_batch_replacesnippet.md) every edit in a batch is anchored against its
// file's ORIGINAL content, never a prior edit's output, so these tests specifically cover: multiple
// batchEdits to one file, batchEdits spanning multiple files, overlap rejection, and the either/or validation
// against the singular filepath/oldContent/newContent parameters.
//
// About the tool's code-correctness, so it runs on an InMemoryWorkspace (no temp directory, MSBuild load or disk
// write). See ModifyAttributeBatchTests for the pattern. Disk-level fidelity (BOM, EOL) lives in DiskWriteRoundTripTests.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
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
public class ReplaceSnippetBatchTests
{
    private const string StatusRelativePath = "ContosoOrders.Core/OrderStatus.cs";
    private const string LineRelativePath = "ContosoOrders.Core/OrderLine.cs";

    private const string StatusSource = """
    namespace ContosoOrders.Core;

    public enum OrderStatus
    {
        Pending,
        Shipped,
    }
    """;

    private const string LineSource = """
    namespace ContosoOrders.Core;

    public record OrderLine(string Sku, int Quantity);
    """;

    private static InMemoryWorkspace CreateWorkspace() =>
        InMemoryWorkspace.Create((StatusRelativePath, StatusSource), (LineRelativePath, LineSource));

    private static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    private static string LastNonEmptyLine(string text) =>
        text.Split('\n').Reverse().First(l => !string.IsNullOrWhiteSpace(l)).TrimEnd('\r');

    private static WorkspaceServiceSet BuildTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);

    [Test]
    public async Task ReplaceSnippet_BatchTwoEditsSameFile_BothApplyAgainstOriginalSnapshotAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var originalContent = workspace.ReadText(StatusRelativePath);
        // Two distinct, non-adjacent anchor lines in the same file -> both resolved against the
        // one original snapshot, not against each other's output.
        var firstAnchor = FirstLine(originalContent);
        var lastNonEmptyLine = LastNonEmptyLine(originalContent);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch same file",
            action: ProposedChangeAction.validate,
            batchEdits:
            [
                new SnippetEdit { FilePath = targetFile, OldContent = firstAnchor, NewContent = firstAnchor + " // edit-a" },
                new SnippetEdit { FilePath = targetFile, OldContent = lastNonEmptyLine, NewContent = lastNonEmptyLine + " // edit-b" },
            ]));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
    }

    [Test]
    public async Task ReplaceSnippet_BatchAcrossTwoFiles_AppliesBothInOneCallAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var fileA = workspace.PathOf(LineRelativePath);
        var fileB = workspace.PathOf(StatusRelativePath);
        var anchorA = FirstLine(workspace.ReadText(LineRelativePath));
        var anchorB = FirstLine(workspace.ReadText(StatusRelativePath));

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch across files",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = fileA, OldContent = anchorA, NewContent = anchorA + " // touched-a" },
                new SnippetEdit { FilePath = fileB, OldContent = anchorB, NewContent = anchorB + " // touched-b" },
            ]));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);

        var newContentA = workspace.ReadText(LineRelativePath);
        var newContentB = workspace.ReadText(StatusRelativePath);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(newContentA, Does.Contain("// touched-a"));
            Assert.That(newContentB, Does.Contain("// touched-b"));
        }
    }

    [Test]
    public async Task ReplaceSnippet_BatchOverlappingMatchesSameFile_RejectsWithoutWritingAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var originalContent = workspace.ReadText(StatusRelativePath);
        var firstLine = FirstLine(originalContent);
        // Second edit's oldContent is a substring of the first edit's oldContent, in the same file
        // -> the two matched spans necessarily overlap.
        var overlappingFragment = firstLine.Length > 4 ? firstLine[..^2] : firstLine;

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch overlap rejection",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = targetFile, OldContent = firstLine, NewContent = "// replaced-whole-line" },
                new SnippetEdit { FilePath = targetFile, OldContent = overlappingFragment, NewContent = "// replaced-fragment" },
            ]));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.Message, Does.Contain("overlap"));

        var unchangedContent = workspace.ReadText(StatusRelativePath);
        Assert.That(unchangedContent, Is.EqualTo(originalContent), "an overlap rejection must not write anything");
    }

    [Test]
    public async Task ReplaceSnippet_BatchOneEditNotFound_RejectsWholeBatchWithoutWritingAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var fileA = workspace.PathOf(LineRelativePath);
        var originalContentA = workspace.ReadText(LineRelativePath);
        var anchorA = FirstLine(originalContentA);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch partial failure",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = fileA, OldContent = anchorA, NewContent = anchorA + " // should-not-land" },
                new SnippetEdit { FilePath = fileA, OldContent = "this text does not exist anywhere in the file", NewContent = "irrelevant" },
            ]));

        Assert.That(!result.IsError, Is.False);

        var unchangedContentA = workspace.ReadText(LineRelativePath);
        Assert.That(unchangedContentA, Is.EqualTo(originalContentA),
            "one unmatched edit in a batch must roll back the whole batch, not partially apply it");
    }

    [Test]
    public async Task ReplaceSnippet_TopLevelOldNewWithBatchEdits_AppliesAsExtraItemAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var fileA = workspace.PathOf(LineRelativePath);
        var fileB = workspace.PathOf(StatusRelativePath);
        var anchorA = FirstLine(workspace.ReadText(LineRelativePath));
        var anchorB = FirstLine(workspace.ReadText(StatusRelativePath));

        // The top-level oldContent/newContent is appended to the batch as one more item and uses the top-level filePath.
        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test top-level edit beside batch",
            action: ProposedChangeAction.apply,
            filePath: fileA,
            oldContent: anchorA,
            newContent: anchorA + " // top-level-item",
            batchEdits: [new SnippetEdit { FilePath = fileB, OldContent = anchorB, NewContent = anchorB + " // batch-item" }]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(LineRelativePath), Does.Contain("// top-level-item"));
            Assert.That(workspace.ReadText(StatusRelativePath), Does.Contain("// batch-item"));
        }
    }

    [Test]
    public async Task ReplaceSnippet_TopLevelFilePathWithBatchEdits_DefaultsItemFilePathAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var anchor = FirstLine(workspace.ReadText(StatusRelativePath));

        // A top-level filePath beside batchEdits is tolerated when nothing else singular is set;
        // the batch item with no filePath of its own is applied to that top-level file.
        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test top-level filePath default",
            action: ProposedChangeAction.apply,
            filePath: targetFile,
            batchEdits: [new SnippetEdit { OldContent = anchor, NewContent = anchor + " // default-file" }]));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(workspace.ReadText(StatusRelativePath), Does.Contain("// default-file"));
    }

    [Test]
    public async Task ReplaceSnippet_BatchItemWithoutFilePath_ErrorNamesBothFixOptionsAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var anchor = FirstLine(workspace.ReadText(StatusRelativePath));

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test missing item filePath",
            action: ProposedChangeAction.validate,
            batchEdits: [new SnippetEdit { OldContent = anchor, NewContent = anchor + " // x" }]));

        Assert.That(result.IsError, Is.True);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData.Message, Does.Contain("batchEdits[0] has no filePath"));
            Assert.That(result.ErrorData.Message, Does.Contain("set filePath on batchEdits[0]"));
            Assert.That(result.ErrorData.Message, Does.Contain("top-level filePath"));
        }
    }

    [Test]
    public async Task ReplaceSnippet_TopLevelOldContentWithoutNewContentBesideBatch_ErrorNamesFixAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var original = workspace.ReadText(StatusRelativePath);
        var anchor = FirstLine(original);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test top-level oldContent only",
            action: ProposedChangeAction.apply,
            filePath: targetFile,
            oldContent: anchor,
            batchEdits: [new SnippetEdit { FilePath = targetFile, OldContent = anchor, NewContent = anchor + " // y" }]));

        Assert.That(result.IsError, Is.True);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData.Message, Does.Contain("top-level oldContent"));
            Assert.That(result.ErrorData.Message, Does.Contain("newContent is not set"));
            Assert.That(result.ErrorData.Message, Does.Contain("move the edit into batchEdits"));
            Assert.That(workspace.ReadText(StatusRelativePath), Is.EqualTo(original), "a rejected call must not write anything");
        }
    }

    [Test]
    public async Task ReplaceSnippet_BatchItemWithoutNewContent_RefusedWithoutWritingAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var original = workspace.ReadText(StatusRelativePath);
        var anchor = FirstLine(original);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch item with newContent key absent",
            action: ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = targetFile, OldContent = anchor }]));

        Assert.That(result.IsError, Is.True);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData.Message, Does.Contain("batchEdits[0] has no newContent"));
            Assert.That(result.ErrorData.Message, Does.Contain("valid pure deletion"));
            Assert.That(result.ErrorData.Message, Does.Not.Contain("appears to contain the start of the next key"));
            Assert.That(workspace.ReadText(StatusRelativePath), Is.EqualTo(original), "a refused item must not write anything");
        }
    }

    [Test]
    public async Task ReplaceSnippet_BatchExplicitEmptyNewContent_AppliesPureDeletionAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch item with explicit empty newContent",
            action: ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = targetFile, OldContent = "Pending,", NewContent = "" }]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText(StatusRelativePath), Does.Not.Contain("Pending,"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReplaceSnippet_DeleteLineByUnindentedTextWithLineBreak_LeavesNextLineIndentAsync(bool batch)
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var original = workspace.ReadText(StatusRelativePath);
        var eol = original.Contains("\r\n") ? "\r\n" : "\n";

        var result = await TestCall.Run(() => batch
            ? tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test batch line deletion without leading indentation",
                action: ProposedChangeAction.apply,
                batchEdits: [new SnippetEdit { FilePath = targetFile, OldContent = "Pending,\n", NewContent = "" }])
            : tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test line deletion without leading indentation",
                action: ProposedChangeAction.apply,
                filePath: targetFile,
                oldContent: "Pending,\n",
                newContent: ""));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText(StatusRelativePath), Is.EqualTo(original.Replace("    Pending," + eol, "")));
    }

    [Test]
    public async Task ReplaceSnippet_BatchItemWithoutNewContentHoldingNextKey_NamesSwallowedKeyAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var original = workspace.ReadText(StatusRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch item whose oldContent swallowed the newContent key",
            action: ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = targetFile, OldContent = "Pending, \"newContent\": \"Shipped," }]));

        Assert.That(result.IsError, Is.True);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData.Message, Does.Contain("batchEdits[0] has no newContent"));
            Assert.That(result.ErrorData.Message, Does.Contain("start of the next key"));
            Assert.That(result.ErrorData.Message, Does.Contain("escape every quote"));
            Assert.That(workspace.ReadText(StatusRelativePath), Is.EqualTo(original), "a refused item must not write anything");
        }
    }

    [Test]
    public async Task ReplaceSnippet_TopLevelOldNewWithoutAnyFilePathBesideBatch_ErrorNamesItemIndexAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var fileB = workspace.PathOf(StatusRelativePath);
        var anchorA = FirstLine(workspace.ReadText(LineRelativePath));
        var anchorB = FirstLine(workspace.ReadText(StatusRelativePath));

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test top-level edit without filePath",
            action: ProposedChangeAction.validate,
            oldContent: anchorA,
            newContent: anchorA + " // z",
            batchEdits: [new SnippetEdit { FilePath = fileB, OldContent = anchorB, NewContent = anchorB + " // w" }]));

        Assert.That(result.IsError, Is.True);
        // The top-level edit is appended after the one supplied item, so it is batchEdits[1].
        Assert.That(result.ErrorData!.Message, Does.Contain("batchEdits[1] has no filePath"));
    }

    [Test]
    public async Task ReplaceSnippet_EmptyEditsArray_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test empty batchEdits",
            action: ProposedChangeAction.validate,
            batchEdits: []));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.Message, Does.Contain("empty"));
    }

    [Test]
    public async Task ReplaceSnippet_BatchExceedsMaxEditsCap_RejectsBeforeAnchoringAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var edits = Enumerable.Range(0, 21)
            .Select(i => new SnippetEdit { FilePath = targetFile, OldContent = $"nonexistent-{i}", NewContent = "x" })
            .ToList();

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test over cap",
            action: ProposedChangeAction.validate,
            batchEdits: edits));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.Message, Does.Contain("20"));
    }

    [Test]
    public async Task ReplaceSnippet_BatchOversizeEdit_AppendsEscapeHatchAdviceOnceAsync()
    {
        // The single-edit path always carried escape-hatch advice on a size rejection; the batch
        // path used to list the per-edit bounds with no way forward. Two oversized edits must still
        // yield exactly one oversized-edit fact, beside the per-edit bounds in the message.
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var anchor = FirstLine(workspace.ReadText(StatusRelativePath));

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch oversize advice",
            action: ProposedChangeAction.validate,
            batchEdits:
            [
                new SnippetEdit { FilePath = targetFile, OldContent = anchor, NewContent = new string('x', 2500) },
                new SnippetEdit { FilePath = targetFile, OldContent = anchor, NewContent = new string('y', 2500) },
            ]));

        Assert.That(!result.IsError, Is.False);
        var message = result.ErrorData!.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("newContent is 2500 chars"));
            Assert.That(result.ErrorData.Facts.OfType<RoslynSentinel.Services.Basic.FileEdits.OversizedEditHint>().Count(), Is.EqualTo(1),
                "the fact is carried once per batch, not once per edit");
        }
    }

    [Test]
    public async Task ReplaceSnippet_BatchNonSizeError_DoesNotAppendEscapeHatchAdviceAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var anchor = FirstLine(workspace.ReadText(StatusRelativePath));

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch missing newContent",
            action: ProposedChangeAction.validate,
            batchEdits: [new SnippetEdit { FilePath = targetFile, OldContent = anchor, NewContent = null! }]));

        Assert.That(!result.IsError, Is.False);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.Message, Does.Contain("newContent is required"));
            Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Services.Basic.FileEdits.OversizedEditHint>(), Is.Empty,
                "size advice is noise for a non-size rejection");
        }
    }

    [Test]
    public async Task ReplaceSnippet_FifteenNonMatchingBatchEdits_MessageIsBoundedAndNamesEveryIndexAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var targetFile = workspace.PathOf(StatusRelativePath);
        var originalContent = workspace.ReadText(StatusRelativePath);

        var edits = new List<SnippetEdit>();
        for (int i = 0; i < 15; i++)
        {
            // Each oldContent is about 600 chars of distinct, deeply indented lines that never occur in the file,
            // so every batch item fails with its own large error and the combined message is what must stay bounded.
            var oldContent = string.Concat(Enumerable.Repeat(
                $"placeholder block {i} that never occurs in the file\n" + new string(' ', 60) + $"continuation line for item {i}\n", 6));
            edits.Add(new SnippetEdit { FilePath = targetFile, OldContent = oldContent.TrimEnd('\n'), NewContent = "// unused" });
        }

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test bounded batch rejection message",
            action: ProposedChangeAction.apply,
            batchEdits: [.. edits]));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        Assert.That(message.Length, Is.LessThan(12800), "the combined rejection must stay bounded");
        for (int i = 0; i < 15; i++)
        {
            Assert.That(message, Does.Contain($"batchEdits[{i}]"));
        }

        Assert.That(workspace.ReadText(StatusRelativePath), Is.EqualTo(originalContent), "a rejected batch must not write anything");
    }

    private const string CalcRelativePath = "ContosoOrders.Core/Calculator.cs";

    private const string CallerRelativePath = "ContosoOrders.Core/Caller.cs";

    private const string CalcSource = """
    namespace ContosoOrders.Core;

    public class Calculator
    {
        public int Add(int a, int b) => a + b;
        public int Twice(int a) => a * 2;
        public int Negate(int a) => -a;
    }
    """;

    private const string CallerSource = """
    namespace ContosoOrders.Core;

    public class Caller
    {
        public int Run(Calculator c) => c.Add(1, 2);
        public int Run2(Calculator c) => c.Twice(1);
    }
    """;

    private static InMemoryWorkspace CreateCalculatorWorkspace() =>
        InMemoryWorkspace.Create((CalcRelativePath, CalcSource), (CallerRelativePath, CallerSource));

    // Batch item attribution of compile errors (INBOX 2026-11-23 08:20): batchEdits[0] edits a LATER line than batchEdits[1], so the original
    // index differs from the position order. Only the faulty item is named.
    [Test]
    public async Task ReplaceSnippet_BatchRejectedByCompileGate_NamesTheFaultyItemByOriginalIndexAsync()
    {
        using var workspace = CreateCalculatorWorkspace();
        var tools = BuildTools(workspace.Manager);
        var calc = workspace.PathOf(CalcRelativePath);
        var before = workspace.ReadText(CalcRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch item attribution",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = calc, OldContent = "public int Negate(int a) => -a;", NewContent = "public int Negate(int a) => -a - 1;" },
                new SnippetEdit { FilePath = calc, OldContent = "public int Twice(int a) => a * 2;", NewContent = "public int Twice(int a) => a * UnknownSymbolQ;" },
            ]));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("New errors by batch item: batchEdits[1]: CS0103"));
            Assert.That(message, Does.Not.Contain("batchEdits[0]"));
            Assert.That(message, Does.Not.Contain("outside every edited span"));
            Assert.That(message, Does.Contain("a batch without them is an option"));
            Assert.That(workspace.ReadText(CalcRelativePath), Is.EqualTo(before), "a rejected batch must not write");
        }
    }

    // The diagnostics are reported against the NEW text, so an earlier item that lengthens the file must shift the later item's span.
    [Test]
    public async Task ReplaceSnippet_BatchEarlierItemLengthensText_StillNamesTheLaterFaultyItemAsync()
    {
        using var workspace = CreateCalculatorWorkspace();
        var tools = BuildTools(workspace.Manager);
        var calc = workspace.PathOf(CalcRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch item attribution after a length change",
            action: ProposedChangeAction.validate,
            batchEdits:
            [
                new SnippetEdit
                {
                    FilePath = calc,
                    OldContent = "public int Add(int a, int b) => a + b;",
                    NewContent = "public int Add(int a, int b)\n    {\n        var first = a;\n        var second = b;\n        var sum = first + second;\n        return sum;\n    }",
                },
                new SnippetEdit { FilePath = calc, OldContent = "public int Negate(int a) => -a;", NewContent = "public int Negate(int a) => -UnknownSymbolQ;" },
            ]));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("batchEdits[1]: CS0103"));
            Assert.That(message, Does.Not.Contain("batchEdits[0]"));
            Assert.That(message, Does.Not.Contain("outside every edited span"));
        }
    }

    [Test]
    public async Task ReplaceSnippet_BatchBreaksCallerOutsideEveryEditedSpan_ReportsItAsOutsideAsync()
    {
        using var workspace = CreateCalculatorWorkspace();
        var tools = BuildTools(workspace.Manager);
        var calc = workspace.PathOf(CalcRelativePath);

        // The declaration gains a parameter; Caller.cs (not in the batch) still calls Add(1, 2).
        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch error outside every edited span",
            action: ProposedChangeAction.validate,
            batchEdits:
            [
                new SnippetEdit { FilePath = calc, OldContent = "public int Add(int a, int b) => a + b;", NewContent = "public int Add(int a, int b, int c) => a + b + c;" },
                new SnippetEdit { FilePath = calc, OldContent = "public int Negate(int a) => -a;", NewContent = "public int Negate(int a) => 0 - a;" },
            ]));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("outside every edited span: CS7036").Or.Contain("outside every edited span: CS1501"));
            Assert.That(message, Does.Contain("in Caller.cs"));
            Assert.That(message, Does.Not.Contain("batchEdits[0]:"));
            Assert.That(message, Does.Not.Contain("batchEdits[1]:"));
        }
    }

    [Test]
    public async Task ReplaceSnippet_BatchAcrossTwoFiles_AttributesNewErrorsPerFileWithOriginalIndicesAsync()
    {
        using var workspace = CreateCalculatorWorkspace();
        var tools = BuildTools(workspace.Manager);
        var calc = workspace.PathOf(CalcRelativePath);
        var caller = workspace.PathOf(CallerRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch attribution across two files",
            action: ProposedChangeAction.validate,
            batchEdits:
            [
                new SnippetEdit { FilePath = calc, OldContent = "public int Twice(int a) => a * 2;", NewContent = "public int Twice(int a) => a * UnknownSymbolQ;" },
                new SnippetEdit { FilePath = caller, OldContent = "public int Run(Calculator c) => c.Add(1, 2);", NewContent = "public int Run(Calculator c) => c.Add(3, 4);" },
                new SnippetEdit { FilePath = caller, OldContent = "public int Run2(Calculator c) => c.Twice(1);", NewContent = "public int Run2(Calculator c) => c.Twice(\"x\");" },
            ]));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("batchEdits[0] (Calculator.cs): CS0103"));
            Assert.That(message, Does.Contain("batchEdits[2] (Caller.cs): CS1503"));
            Assert.That(message, Does.Not.Contain("batchEdits[1]"));
        }
    }

    [Test]
    public async Task ReplaceSnippet_SingleEditRejectedByCompileGate_HasNoBatchNoteAsync()
    {
        using var workspace = CreateCalculatorWorkspace();
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test single edit has no batch note",
            action: ProposedChangeAction.validate,
            filePath: workspace.PathOf(CalcRelativePath),
            oldContent: "public int Twice(int a) => a * 2;",
            newContent: "public int Twice(int a) => a * UnknownSymbolQ;"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("CS0103"));
            Assert.That(message, Does.Not.Contain("New errors by batch item"));
            Assert.That(message, Does.Not.Contain("outside every edited span"));
        }
    }

    [Test]
    public async Task ReplaceSnippet_BatchOneEditNotFound_KeepsFacts()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var fileA = workspace.PathOf(LineRelativePath);
        var originalContentA = workspace.ReadText(LineRelativePath);
        var anchorA = FirstLine(originalContentA);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch snippet miss keeps facts",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = fileA, OldContent = anchorA, NewContent = anchorA + " // should-not-land" },
                new SnippetEdit { FilePath = fileA, OldContent = "this text does not exist anywhere in the file", NewContent = "irrelevant" },
            ]));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Engines.Core.SnippetMatching.SnippetHint>().Select(hint => hint.Key),
            Does.Contain(RoslynSentinel.Engines.Core.SnippetMatching.SnippetHintKey.EditContentNoMatch));
        Assert.That(workspace.ReadText(LineRelativePath), Is.EqualTo(originalContentA), "a refused batch must not write");
    }

    [Test]
    public async Task ReplaceSnippet_BatchItemFileMissing_KeepsFacts()
    {
        using var workspace = CreateWorkspace();
        var tools = BuildTools(workspace.Manager);

        var fileA = workspace.PathOf(LineRelativePath);
        var originalContentA = workspace.ReadText(LineRelativePath);
        var anchorA = FirstLine(originalContentA);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test batch missing file keeps facts",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = fileA, OldContent = anchorA, NewContent = anchorA + " // should-not-land" },
                new SnippetEdit { FilePath = workspace.PathOf("ContosoOrders.Core/Zzzqqq.cs"), OldContent = "x", NewContent = "y" },
            ]));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.FileNotFoundHint>().Select(hint => hint.Key),
            Does.Contain(RoslynSentinel.Common.NotFound.FileNotFoundHintKey.NoSimilarName));
        Assert.That(workspace.ReadText(LineRelativePath), Is.EqualTo(originalContentA), "a refused batch must not write");
    }
}
