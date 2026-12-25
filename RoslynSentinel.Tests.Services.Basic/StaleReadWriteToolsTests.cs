using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Read-ledger step 5 (plan_read_ledger_stale_read_guard.md, test rows N and O). The three opted-in write tools
// (WriteFile ReplaceFile, DeleteFile, ApplyDiff files format) must refuse a target this agent observed and that changed
// since, with ToolErrorCode.StaleRead naming the file and saying to re-read it. ApplyDiff diff format and
// ApplyUnifiedDiff stay out of scope in v1, so a stale entry must not produce StaleRead there. Runs on a real
// PersistentWorkspaceManager (never FakeWorkspaceManager, which has its own copy of the stale check).
[TestFixture]
[Category("WholeFileWriteTools")]
public class StaleReadWriteToolsTests
{
    private const string Original = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";

    // Reading agent's StartSeq past any competing write, so ConcurrentEditRefused cannot pre-empt StaleRead on one process.
    private const long StartSeqAfterEveryWrite = long.MaxValue;

    private static string External => Original.Replace("=> 1", "=> 3");

    private static string Edited => Original.Replace("=> 1", "=> 2");

    [SetUp]
    public void ResetIdentity() => OperationContext.Set(null);

    [TearDown]
    public void ClearIdentity() => OperationContext.Set(null);

    private static void AsAgent(string agentId) =>
        OperationContext.Set(new OperationContext(agentId, null, "WriteFile", null, StartSeqAfterEveryWrite));

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "StaleReadWriteTools", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // WriteFile, DeleteFile and ApplyDiff keep their findings in the payload OtherData, not the envelope.
    // The payload is an ApplyChangesResult, or the diff branch's anonymous { result, diff, diffHunkFindings }.
    private static List<RoslynSentinel.Common.ResultContract.OtherDataItem> PayloadOtherData(object? successData)
    {
        var applied = successData as RoslynSentinel.Common.EditApplication.ApplyChangesResult
            ?? successData?.GetType().GetProperty("result")?.GetValue(successData) as RoslynSentinel.Common.EditApplication.ApplyChangesResult;
        return (applied?.OtherData ?? []).ToList();
    }

    // A real document whose FilePath is the temp file, so the in-memory branch of the guard and ExistingTextReader both see it.
    private static PersistentWorkspaceManager NewManager(string file, string documentText)
    {
        var project = new AdhocWorkspace().AddProject("StaleReadWriteTools", LanguageNames.CSharp);
        var solution = project.AddDocument(Path.GetFileName(file), SourceText.From(documentText), filePath: file).Project.Solution;
        var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(solution);
        return manager;
    }

    private static WholeFileWriteService BuildWholeFileWriteTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(workspaceManager);

    private static void AssertStaleRead(ResultError error, string fileName)
    {
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.StaleRead), error.Message);
        Assert.That(error.ErrorCode, Is.Not.EqualTo(FailureCode.Exception), "StaleRead must not be flattened to Exception");
        Assert.That(error.Message, Does.Contain(fileName));
        Assert.That(error.Message, Does.Contain("wait a moment"));
        var reread = error.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>().Single();
        Assert.That(Path.GetFileName(reread.FilePath), Is.EqualTo(fileName));
    }

    [Test]
    public async Task WriteFileReplaceFile_ObservedThenChangedOnDisk_RefusesWithStaleReadAndWritesNothingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, External);
            var tools = BuildWholeFileWriteTools(manager);

            var result = await ServiceError.ExpectAsync(() => tools.WriteFileTool(
                reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: file,
                content: Edited, validateOnApply: false));

            AssertStaleRead(result, Path.GetFileName(file));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(External), "the externally written disk text must be left untouched");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task WriteFileReplaceFile_NeverObserved_SucceedsAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            File.WriteAllText(file, External);
            // Fold the external change into memory so disk and the in-memory document agree; otherwise FoldPending refuses.
            await manager.ApplyDocumentUpdatesForTestAsync(new List<string> { file }, CancellationToken.None);
            var tools = BuildWholeFileWriteTools(manager);

            var result = await tools.WriteFileTool(
                reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: file,
                content: Edited, validateOnApply: false);

            Assert.That(ServiceError.IsError(result), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Edited));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DeleteFile_ObservedThenChangedOnDisk_RefusesWithStaleReadAndKeepsFileAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, External);
            var tools = BuildWholeFileWriteTools(manager);

            var result = await ServiceError.ExpectAsync(() => tools.DeleteFileTool(reason: "test message", filePath: file));

            AssertStaleRead(result, Path.GetFileName(file));
            Assert.That(File.Exists(file), Is.True, "a refused delete must leave the file on disk");
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(External), "the externally written disk text must be left untouched");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ApplyDiffFilesFormat_ObservedThenChangedOnDisk_RefusesWithStaleReadAndWritesNothingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, External);
            var tools = BuildWholeFileWriteTools(manager);

            // One line changed, so the size guard (50% line and active-code shrink) does not fire first.
            var result = await ServiceError.ExpectAsync(() => tools.ApplyDiffTool(
                reason: "test message", changesetFormat: ChangesetFormat.files, action: ProposedChangeAction.apply,
                changes: new Dictionary<string, string> { [file] = Edited }, validateOnApply: false));

            AssertStaleRead(result, Path.GetFileName(file));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(External), "the externally written disk text must be left untouched");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Row O: out-of-scope boundary. A stale entry must not turn the anchor/diff-format tools into StaleRead refusals in v1.
    [Test]
    public async Task ApplyDiffDiffFormat_StaleEntry_IsRefusedAsStaleReadAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, External);
            var tools = BuildWholeFileWriteTools(manager);

            var diff = "--- a/A.cs\n+++ b/A.cs\n@@ -2,4 +2,4 @@\n public class A\n {\n-    public int X() => 1;\n+    public int X() => 2;\n }\n";
            var result = await ServiceError.ExpectAsync(() => tools.ApplyDiffTool(
                reason: "test message", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.apply,
                filePath: file, unifiedDiff: diff, validateOnApply: false));

            AssertStaleRead(result, Path.GetFileName(file));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(External), "the externally written disk text must be left untouched");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ApplyUnifiedDiff_StaleEntry_IsRefusedAsStaleReadAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, External);
            var tools = BuildWholeFileWriteTools(manager);

            var diff = "--- a/A.cs\n+++ b/A.cs\n@@ -2,4 +2,4 @@\n public class A\n {\n-    public int X() => 1;\n+    public int X() => 2;\n }\n";
            var result = await ServiceError.ExpectAsync(() => tools.ApplyUnifiedDiffTool(
                reason: "test message", action: ProposedChangeAction.apply, filePath: file,
                unifiedDiff: diff, validateOnApply: false));

            AssertStaleRead(result, Path.GetFileName(file));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(External), "the externally written disk text must be left untouched");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task WriteFileReplaceFile_UnobservedExistingTarget_SucceedsWithUnobservedFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            var tools = BuildWholeFileWriteTools(manager);

            var result = await tools.WriteFileTool(
                reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: file,
                content: Edited, validateOnApply: false);

            Assert.That(ServiceError.IsError(result), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Edited));
            var finding = PayloadOtherData(result).Single(f => f.Fact is RoslynSentinel.Engines.Core.NotFound.ReadTargetHint);
            Assert.That(finding.Source, Is.EqualTo("WriteChokepoint"));
            Assert.That(finding.Fact, Is.EqualTo(new RoslynSentinel.Engines.Core.NotFound.ReadTargetHint(file)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task WriteFileReplaceFile_ObservedUnchangedTarget_HasNoUnobservedFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            var tools = BuildWholeFileWriteTools(manager);

            var result = await tools.WriteFileTool(
                reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: file,
                content: Edited, validateOnApply: false);

            Assert.That(ServiceError.IsError(result), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Edited));
            Assert.That(PayloadOtherData(result).Any(f => f.Message.Contains("read them first")), Is.False,
                "An observed, unchanged target must not be reported as unobserved.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DeleteFile_UnobservedExistingTarget_SucceedsWithUnobservedFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            var tools = BuildWholeFileWriteTools(manager);

            var result = await tools.DeleteFileTool(reason: "test message", filePath: file);

            Assert.That(ServiceError.IsError(result), Is.False);
            Assert.That(File.Exists(file), Is.False);
            var finding = PayloadOtherData(result).Single(f => f.Source == "WriteChokepoint");
            Assert.That(finding.Fact, Is.Null, "no read hint may name the deleted path");
            var applied = (RoslynSentinel.Common.EditApplication.ApplyChangesResult)result;
            Assert.That(applied.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>(), Is.Empty);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DeleteAndRewrite_UnobservedTargets_ReadHintNamesTheRewrittenFileAsync()
    {
        var dir = NewTempDir();
        try
        {
            var doomed = Path.Combine(dir, "A.cs");
            var kept = Path.Combine(dir, "notes.txt");
            File.WriteAllText(doomed, Original);
            File.WriteAllText(kept, "one\r\n");
            using var manager = NewManager(doomed, Original);
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(kept)] = "two\r\n" },
                validateChanges: false, deletePaths: [new FilePathWrapper(doomed)], staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            var finding = PayloadOtherData(result).Single(f => f.Source == "WriteChokepoint" && f.Fact is not null);
            Assert.That(finding.Fact, Is.EqualTo(new RoslynSentinel.Engines.Core.NotFound.ReadTargetHint(kept)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ApplyDiffFilesFormat_UnobservedExistingTarget_SucceedsWithUnobservedFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            var tools = BuildWholeFileWriteTools(manager);

            // One line changed, so the size guard (50% line and active-code shrink) does not fire first.
            var result = await tools.ApplyDiffTool(
                reason: "test message", changesetFormat: ChangesetFormat.files, action: ProposedChangeAction.apply,
                changes: new Dictionary<string, string> { [file] = Edited }, validateOnApply: false);

            Assert.That(ServiceError.IsError(result), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Edited));
            var finding = PayloadOtherData(result).Single(f => f.Fact is RoslynSentinel.Engines.Core.NotFound.ReadTargetHint);
            Assert.That(finding.Source, Is.EqualTo("WriteChokepoint"));
            Assert.That(finding.Fact, Is.EqualTo(new RoslynSentinel.Engines.Core.NotFound.ReadTargetHint(file)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Row F (plan T4, Step 4): the single-snippet anchor tool opts in to the stale-read guard.
    [Test]
    public async Task ReplaceSnippet_ObservedThenChangedOnDisk_RefusesWithStaleReadAndWritesNothingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, External);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

            var result = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply, filePath: file,
                oldContent: "=> 1;", newContent: "=> 2;", validateOnApply: false));

            AssertStaleRead(result, Path.GetFileName(file));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(External), "the externally written disk text must be left untouched");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Row F (plan T4, Step 4): the batch form of ReplaceSnippet goes through the same guarded chokepoint call.
    [Test]
    public async Task ReplaceSnippetBatch_ObservedThenChangedOnDisk_RefusesWithStaleReadAndWritesNothingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, External);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

            var result = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply,
                batchEdits:
                [
                    new SnippetEdit { FilePath = file, OldContent = "=> 1;", NewContent = "=> 2;" }
                ],
                validateOnApply: false));

            AssertStaleRead(result, Path.GetFileName(file));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(External), "the externally written disk text must be left untouched");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Row G (plan T4, Step 4): anchor tools stay non-quiet, so a never-read existing target still gets the finding.
    [Test]
    public async Task ReplaceSnippet_UnobservedExistingTarget_SucceedsWithUnobservedFindingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

            var result = await tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply, filePath: file,
                oldContent: "=> 1;", newContent: "=> 2;", validateOnApply: false);

            Assert.That(ServiceError.IsError(result), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Edited));
            var finding = ((ReplaceSnippetResult)result).ReplacementResult!.OtherData!.Single(f => f.Source == "WriteChokepoint");
            Assert.That(finding.Source, Is.EqualTo("WriteChokepoint"));
            Assert.That(finding.Message, Does.Contain(Path.GetFileName(file)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Row K, anchor path (plan T4, Step 4): ReplaceSnippet's own write refreshes the observed entry for the next ReplaceSnippet.
    [Test]
    public async Task ReplaceSnippet_TwoEditsAfterOneRead_SecondEditWithoutReReadSucceedsAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

            var first = await tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply, filePath: file,
                oldContent: "=> 1;", newContent: "=> 2;", validateOnApply: false);
            Assert.That(ServiceError.IsError(first), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Edited));

            var second = await tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply, filePath: file,
                oldContent: "=> 2;", newContent: "=> 3;", validateOnApply: false);

            Assert.That(ServiceError.IsError(second), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(External));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Row K, unified-diff anchor path (plan T4, Step 4): ApplyUnifiedDiff's own write refreshes the observed entry.
    [Test]
    public async Task ApplyUnifiedDiff_TwoEditsAfterOneRead_SecondEditWithoutReReadSucceedsAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager(file, Original);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            var tools = BuildWholeFileWriteTools(manager);

            var firstDiff = "--- a/A.cs\n+++ b/A.cs\n@@ -2,4 +2,4 @@\n public class A\n {\n-    public int X() => 1;\n+    public int X() => 2;\n }\n";
            var first = await tools.ApplyUnifiedDiffTool(
                reason: "test message", action: ProposedChangeAction.apply, filePath: file,
                unifiedDiff: firstDiff, validateOnApply: false);
            Assert.That(ServiceError.IsError(first), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Edited));

            var secondDiff = "--- a/A.cs\n+++ b/A.cs\n@@ -2,4 +2,4 @@\n public class A\n {\n-    public int X() => 2;\n+    public int X() => 3;\n }\n";
            var second = await tools.ApplyUnifiedDiffTool(
                reason: "test message", action: ProposedChangeAction.apply, filePath: file,
                unifiedDiff: secondDiff, validateOnApply: false);

            Assert.That(ServiceError.IsError(second), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(External));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
