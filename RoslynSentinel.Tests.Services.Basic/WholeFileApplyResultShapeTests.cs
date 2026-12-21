// Pins the success-result shape of the whole-file apply tools: ReplaceSnippet (single and batch), CreateFile, WriteFile,
// DeleteFile and ApplyDiff (files and diff format). None of them goes through ValidateAndApplyHelper (they call
// IWorkspaceManager.ApplyProposedChangesAsync directly), so unlike Member/ModifyModifier/... they carry no changeId, no
// AppliedChangeSummary and NO detached "changedFiles" payload. That omission is intentional: the caller already holds the
// content it just sent (or, for DeleteFile, there is none), so a GetLargeResult pointer to it would be noise. These tests
// keep a refactor of the apply path from adding one by accident, or from silently changing the payload type.
//
// All run on an InMemoryWorkspace. WriteFile, DeleteFile and ApplyDiff look at the disk before applying, so the tests of an
// existing file also write a disk copy; the fake applies in memory only, so the outcome is read from the workspace.

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WholeFileWriteTools")]
[Category("WorkspaceTools")]
public class WholeFileApplyResultShapeTests
{
    private const string ChangedFilesPayloadName = "changedFiles";

    private const string LineRelativePath = "ContosoOrders.Core/OrderLine.cs";
    private const string StatusRelativePath = "ContosoOrders.Core/OrderStatus.cs";

    private const string LineSource = "namespace ContosoOrders.Core;\n\npublic record OrderLine(string Sku, int Quantity);\n";
    private const string StatusSource = "namespace ContosoOrders.Core;\n\npublic enum OrderStatus\n{\n    Pending,\n    Shipped,\n}\n";

    // The anchor document gives a new file's tests a loaded solution to add to.
    private const string AnchorRelativePath = "ShapeAnchor.cs";
    private const string AnchorSource = "namespace MyApp.Shape;\n\npublic class ShapeAnchor\n{\n}\n";

    [TearDown]
    public void ResetContext() => OperationContext.Set(null);

    private static WorkspaceServiceSet BuildTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);

    private static WholeFileWriteService BuildWholeFileWriteTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(workspaceManager);

    // A temp directory holding the solution root, so the tools see the same disk and solution-root shape as a loaded solution.
    private sealed class DiskShape : IDisposable
    {
        private readonly InMemoryWorkspace _workspace;

        private DiskShape(InMemoryWorkspace workspace) => _workspace = workspace;

        public FakeWorkspaceManager Manager => _workspace.Manager;

        public static async Task<DiskShape> CreateAsync(params (string RelativePath, string Content)[] existingFiles)
        {
            var workspace = InMemoryWorkspace.Create(existingFiles.Prepend((AnchorRelativePath, AnchorSource)).ToArray());
            workspace.Manager.SolutionPath = workspace.PathOf("Shape.sln");
            var shape = new DiskShape(workspace);
            Directory.CreateDirectory(shape.Root);
            foreach (var (relativePath, content) in existingFiles)
            {
                await File.WriteAllTextAsync(shape.PathOf(relativePath), content);
            }

            return shape;
        }

        private string Root => Path.GetDirectoryName(_workspace.PathOf(AnchorRelativePath))!;

        public string PathOf(string relativePath) => _workspace.PathOf(relativePath);

        public Task<string?> CommittedTextAsync(string relativePath) => Manager.ReadCommittedTextAsync(PathOf(relativePath));

        public int DocumentCount(string relativePath) =>
            Manager.CurrentSolution!.GetDocumentIdsWithFilePath(PathOf(relativePath)).Length;

        public void Dispose()
        {
            _workspace.Dispose();
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }

    // ToolCallContext.Current is null in tests unless set; without one a stray DetachCurrent would be a silent no-op and the
    // "nothing was detached" assertions below would pass for the wrong reason.
    private static OperationContext StartToolCall(string toolName)
    {
        var context = new OperationContext("agent-1", "implementer", toolName, "result shape test", 0);
        OperationContext.Set(context);
        return context;
    }

    // The omission is intentional (see the header comment): the apply tools hand back ApplyChangesResult.SucceededFiles
    // and the caller already holds the content, so no changedFiles payload is declared on the context or the result.
    private static void AssertNoChangedFilesDetached(OperationContext context, IReadOnlyList<(string Name, object Payload)> resultDetached)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.Detached.Any(d => d.Name == ChangedFilesPayloadName), Is.False, "no changedFiles on the call context (intentional)");
            Assert.That(resultDetached.Any(d => d.Name == ChangedFilesPayloadName), Is.False, "no changedFiles on the result (intentional)");
        }
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private static void AssertSucceededFilesAre(ApplyChangesResult applied, params string[] expectedPaths)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(applied.IsError, Is.False, applied.Summary);
            Assert.That(applied.SucceededFiles, Has.Count.EqualTo(expectedPaths.Length), string.Join(", ", applied.SucceededFiles));
            foreach (var expected in expectedPaths)
            {
                Assert.That(applied.SucceededFiles.Any(f => SamePath(f, expected)), Is.True, $"'{expected}' in [{string.Join(", ", applied.SucceededFiles)}]");
            }

            Assert.That(applied.FailedFiles, Is.Empty);
            Assert.That(applied.PreImages, Is.Null, "PreImages are stripped from the response; they live in the undo blob");
        }
    }

    [Test]
    public async Task ReplaceSnippet_SingleApply_ReturnsReplacementResultAndNoChangedFilesAsync()
    {
        using var workspace = InMemoryWorkspace.Create((LineRelativePath, LineSource));
        var tools = BuildTools(workspace.Manager);
        var context = StartToolCall("ReplaceSnippet");
        var target = workspace.PathOf(LineRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "result shape single",
            action: ProposedChangeAction.apply,
            filePath: target,
            oldContent: "public record OrderLine(string Sku, int Quantity);",
            newContent: "public record OrderLine(string Sku, int Quantity); // shape"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var payload = result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(payload, Is.TypeOf<ReplaceSnippetResult>());
            Assert.That(payload.ValidationReport, Is.Null, "apply sets ReplacementResult, not ValidationReport");
            Assert.That(payload.DiffContent, Is.Null, "no diff unless returnDiff is asked for");
            Assert.That(workspace.ReadText(LineRelativePath), Does.Contain("// shape"), "the edit must have landed");
        }
        AssertSucceededFilesAre(payload.ReplacementResult!, target);
        AssertNoChangedFilesDetached(context, result.Detached);
    }

    [Test]
    public async Task ReplaceSnippet_BatchApply_ReturnsReplacementResultListingEveryFileAndNoChangedFilesAsync()
    {
        using var workspace = InMemoryWorkspace.Create((LineRelativePath, LineSource), (StatusRelativePath, StatusSource));
        var tools = BuildTools(workspace.Manager);
        var context = StartToolCall("ReplaceSnippet");
        var lineFile = workspace.PathOf(LineRelativePath);
        var statusFile = workspace.PathOf(StatusRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "result shape batch",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = lineFile, OldContent = "public record OrderLine(string Sku, int Quantity);", NewContent = "public record OrderLine(string Sku, int Quantity); // batch-a" },
                new SnippetEdit { FilePath = statusFile, OldContent = "    Shipped,", NewContent = "    Shipped, // batch-b" },
            ]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var payload = result.SuccessData!;
        Assert.That(payload, Is.TypeOf<ReplaceSnippetResult>());
        Assert.That(payload.ValidationReport, Is.Null);
        AssertSucceededFilesAre(payload.ReplacementResult!, lineFile, statusFile);
        AssertNoChangedFilesDetached(context, result.Detached);
    }

    [Test]
    public async Task CreateFile_WithContent_ReturnsApplyChangesResultAndNoChangedFilesAsync()
    {
        using var shape = await DiskShape.CreateAsync();
        var tools = BuildTools(shape.Manager);
        var context = StartToolCall("CreateFile");
        var newFile = shape.PathOf("ShapeCreated.cs");

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.CreateFile(reason: "result shape create", filePath: newFile, content: "namespace MyApp.Shape;\n\npublic class ShapeCreated\n{\n}\n"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(await shape.CommittedTextAsync("ShapeCreated.cs"), Does.Contain("public class ShapeCreated"));
        Assert.That(result.SuccessData, Is.TypeOf<ApplyChangesResult>());
        AssertSucceededFilesAre((ApplyChangesResult)result.SuccessData!, newFile);
        AssertNoChangedFilesDetached(context, result.Detached);
    }

    [Test]
    public async Task WriteFile_ReplaceFile_ReturnsApplyChangesResultAndNoChangedFilesAsync()
    {
        using var shape = await DiskShape.CreateAsync(("ShapeReplaced.cs", "namespace MyApp.Shape;\n\npublic class ShapeReplaced\n{\n}\n"));
        var tools = BuildWholeFileWriteTools(shape.Manager);
        var context = StartToolCall("WriteFile");
        var existingFile = shape.PathOf("ShapeReplaced.cs");

        var result = await TestCall.Run(() => tools.WriteFileTool(
            reason: "result shape write", operation: WriteFileOperation.ReplaceFile, filePath: existingFile,
            content: "namespace MyApp.Shape;\n\npublic class ShapeReplaced\n{\n    public int Value { get; set; }\n}\n"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(await shape.CommittedTextAsync("ShapeReplaced.cs"), Does.Contain("public int Value"));
        Assert.That(result.SuccessData, Is.TypeOf<ApplyChangesResult>());
        AssertSucceededFilesAre((ApplyChangesResult)result.SuccessData!, existingFile);
        AssertNoChangedFilesDetached(context, result.Detached);
    }

    [Test]
    public async Task WriteFile_CreateFile_ReturnsApplyChangesResultAndNoChangedFilesAsync()
    {
        using var shape = await DiskShape.CreateAsync();
        var tools = BuildWholeFileWriteTools(shape.Manager);
        var context = StartToolCall("WriteFile");
        var newFile = shape.PathOf("ShapeWritten.cs");

        var result = await TestCall.Run(() => tools.WriteFileTool(
            reason: "result shape write create", operation: WriteFileOperation.CreateFile, filePath: newFile,
            content: "namespace MyApp.Shape;\n\npublic class ShapeWritten\n{\n}\n"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(await shape.CommittedTextAsync("ShapeWritten.cs"), Does.Contain("public class ShapeWritten"));
        Assert.That(result.SuccessData, Is.TypeOf<ApplyChangesResult>());
        AssertSucceededFilesAre((ApplyChangesResult)result.SuccessData!, newFile);
        AssertNoChangedFilesDetached(context, result.Detached);
    }

    [Test]
    public async Task DeleteFile_ExistingFile_ListsTheDeletedPathAndNoChangedFilesAsync()
    {
        using var shape = await DiskShape.CreateAsync(("ShapeDoomed.cs", "namespace MyApp.Shape;\n\npublic class ShapeDoomed\n{\n}\n"));
        var tools = BuildWholeFileWriteTools(shape.Manager);
        var context = StartToolCall("DeleteFile");
        var doomedFile = shape.PathOf("ShapeDoomed.cs");
        Assert.That(shape.DocumentCount("ShapeDoomed.cs"), Is.EqualTo(1), "precondition");

        var result = await TestCall.Run(() => tools.DeleteFileTool(reason: "result shape delete", filePath: doomedFile));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(shape.DocumentCount("ShapeDoomed.cs"), Is.EqualTo(0));
        Assert.That(result.SuccessData, Is.TypeOf<ApplyChangesResult>());
        AssertSucceededFilesAre((ApplyChangesResult)result.SuccessData!, doomedFile);
        AssertNoChangedFilesDetached(context, result.Detached);
    }

    [Test]
    public async Task ApplyDiff_FilesFormat_ReturnsApplyChangesResultAndNoChangedFilesAsync()
    {
        using var shape = await DiskShape.CreateAsync(("ShapeFilesFormat.cs", "namespace MyApp.Shape;\n\npublic class ShapeFilesFormat\n{\n}\n"));
        var tools = BuildWholeFileWriteTools(shape.Manager);
        var context = StartToolCall("ApplyDiff");
        var targetFile = shape.PathOf("ShapeFilesFormat.cs");

        var result = await TestCall.Run(() => tools.ApplyDiffTool(
            reason: "result shape apply diff files", changesetFormat: ChangesetFormat.files, action: ProposedChangeAction.apply,
            changes: new Dictionary<string, string> { [targetFile] = "namespace MyApp.Shape;\n\npublic class ShapeFilesFormat\n{\n    public int Value { get; set; }\n}\n" }));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(await shape.CommittedTextAsync("ShapeFilesFormat.cs"), Does.Contain("public int Value"));
        Assert.That(result.SuccessData, Is.TypeOf<ApplyChangesResult>(), "returnDiff is off, so the bare ApplyChangesResult");
        AssertSucceededFilesAre((ApplyChangesResult)result.SuccessData!, targetFile);
        AssertNoChangedFilesDetached(context, result.Detached);
    }

    [Test]
    public async Task ApplyDiff_DiffFormat_ReturnsApplyChangesResultAndNoChangedFilesAsync()
    {
        using var shape = await DiskShape.CreateAsync(("ShapeDiffFormat.cs", "namespace MyApp.Shape;\npublic class ShapeDiffFormat\n{\n}\n"));
        var tools = BuildWholeFileWriteTools(shape.Manager);
        var context = StartToolCall("ApplyDiff");
        var targetFile = shape.PathOf("ShapeDiffFormat.cs");
        var diff = "--- a/ShapeDiffFormat.cs\n+++ b/ShapeDiffFormat.cs\n@@ -1,4 +1,4 @@\n namespace MyApp.Shape;\n-public class ShapeDiffFormat\n+public class ShapeDiffFormat2\n {\n }\n";

        var result = await TestCall.Run(() => tools.ApplyDiffTool(
            reason: "result shape apply diff diff", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.apply,
            filePath: targetFile, unifiedDiff: diff));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(await shape.CommittedTextAsync("ShapeDiffFormat.cs"), Does.Contain("ShapeDiffFormat2"));
        Assert.That(result.SuccessData, Is.TypeOf<ApplyChangesResult>(), "a clean hunk with returnDiff off is the bare ApplyChangesResult");
        AssertSucceededFilesAre((ApplyChangesResult)result.SuccessData!, targetFile);
        AssertNoChangedFilesDetached(context, result.Detached);
    }
}
