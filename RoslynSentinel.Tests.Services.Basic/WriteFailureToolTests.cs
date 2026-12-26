using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Services.Basic;

// Step 10 of plan_result_envelope_goldens_and_failures_as_success.md. A failed write is an error with its own code and
// typed files (WriteRefusal.Map, WriteFailureFile). Runs on a real PersistentWorkspaceManager over a temp directory,
// because the fake cannot fail a disk write. A read-only file is the failure; every test clears the flag before the
// directory is deleted.
[TestFixture]
[Category("WholeFileWriteTools")]
public class WriteFailureToolTests
{
    private const string OriginalA = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
    private const string OriginalB = "namespace T;\r\npublic class B\r\n{\r\n    public int Y() => 1;\r\n}\r\n";
    private const string EditedA = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 2;\r\n}\r\n";
    private const string EditedB = "namespace T;\r\npublic class B\r\n{\r\n    public int Y() => 2;\r\n}\r\n";
    private const string UnifiedDiffA = "--- a/A.cs\n+++ b/A.cs\n@@ -2,4 +2,4 @@\n public class A\n {\n-    public int X() => 1;\n+    public int X() => 2;\n }\n";
    private const string NewFileContent = "namespace T;\r\npublic class C\r\n{\r\n}\r\n";

    [SetUp]
    public void ResetIdentity() => OperationContext.Set(null);

    [TearDown]
    public void ClearIdentity() => OperationContext.Set(null);

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "WriteFailureTools", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static (string FileA, string FileB) SeedTwoFiles(string dir)
    {
        var fileA = Path.Combine(dir, "A.cs");
        var fileB = Path.Combine(dir, "B.cs");
        File.WriteAllText(fileA, OriginalA);
        File.WriteAllText(fileB, OriginalB);
        return (fileA, fileB);
    }

    // Two real documents, so a batch can name both files and the ledger can track one of them.
    private static PersistentWorkspaceManager NewManager(string fileA, string fileB)
    {
        var project = new AdhocWorkspace().AddProject("WriteFailureTools", LanguageNames.CSharp);
        var withA = project.AddDocument(Path.GetFileName(fileA), SourceText.From(OriginalA), filePath: fileA).Project;
        var solution = withA.AddDocument(Path.GetFileName(fileB), SourceText.From(OriginalB), filePath: fileB).Project.Solution;
        var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(solution);
        return manager;
    }

    private static void SetReadOnly(string file, bool readOnly) =>
        File.SetAttributes(file, readOnly ? FileAttributes.ReadOnly : FileAttributes.Normal);

    // A read-only file cannot be deleted, so the flag is cleared before the directory goes.
    private static void ClearReadOnly(params string[] files)
    {
        foreach (var file in files)
        {
            if (File.Exists(file))
            {
                SetReadOnly(file, readOnly: false);
            }
        }
    }

    // The ledger tracks another file, so a write to any other file is refused with ScopedLedgerBlocked.
    private static void OpenLedgerTrackingOtherFile(PersistentWorkspaceManager manager, string otherFile)
    {
        var opened = manager.OperationLedger.TryOpen(
            "WriteFailure_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = otherFile,
                    Line = 1,
                    BrokenExpression = "classA.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                },
            ],
            out var rejection);
        Assert.That(opened, Is.True, rejection);
    }

    private static void AssertErrorCode(ResultError error, string code) =>
        Assert.That(error.ErrorCode, Is.EqualTo(code));

    private static List<WriteFailureFile> FailureFiles(ResultError error) =>
        (error.StructuredDetail ?? Array.Empty<object>()).Cast<WriteFailureFile>().ToList();

    private static List<string> FileNamesIn(IEnumerable<WriteFailureFile> files, WriteFailureFileState state) =>
        files.Where(f => f.State == state).Select(f => Path.GetFileName(f.FilePath)).ToList();

    [Test]
    public async Task ReplaceSnippet_LedgerTracksAnotherFile_IsScopedLedgerBlockedAndWritesNothingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var (fileA, fileB) = SeedTwoFiles(dir);
            using var manager = NewManager(fileA, fileB);
            OpenLedgerTrackingOtherFile(manager, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

            var result = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply, filePath: fileA,
                oldContent: "=> 1;", newContent: "=> 2;", validateOnApply: false));

            AssertErrorCode(result, FailureCode.ScopedLedgerBlocked);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ApplyDiffDiffFormat_LedgerTracksAnotherFile_IsScopedLedgerBlockedAndWritesNothingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var (fileA, fileB) = SeedTwoFiles(dir);
            using var manager = NewManager(fileA, fileB);
            OpenLedgerTrackingOtherFile(manager, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(manager);

            var result = await ServiceError.ExpectAsync(() => tools.ApplyDiffTool(
                reason: "test message", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.apply,
                filePath: fileA, unifiedDiff: UnifiedDiffA, validateOnApply: false));

            AssertErrorCode(result, FailureCode.ScopedLedgerBlocked);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ApplyUnifiedDiff_LedgerTracksAnotherFile_IsScopedLedgerBlockedAndWritesNothingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var (fileA, fileB) = SeedTwoFiles(dir);
            using var manager = NewManager(fileA, fileB);
            OpenLedgerTrackingOtherFile(manager, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(manager);

            var result = await ServiceError.ExpectAsync(() => tools.ApplyUnifiedDiffTool(
                reason: "test message", action: ProposedChangeAction.apply, filePath: fileA,
                unifiedDiff: UnifiedDiffA, validateOnApply: false));

            AssertErrorCode(result, FailureCode.ScopedLedgerBlocked);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task WriteFile_LedgerTracksAnotherFile_IsScopedLedgerBlockedAndWritesNothingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var (fileA, fileB) = SeedTwoFiles(dir);
            using var manager = NewManager(fileA, fileB);
            OpenLedgerTrackingOtherFile(manager, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(manager);

            var result = await ServiceError.ExpectAsync(() => tools.WriteFileTool(
                reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: fileA,
                content: EditedA, validateOnApply: false));

            AssertErrorCode(result, FailureCode.ScopedLedgerBlocked);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task CreateFile_LedgerTracksAnotherFile_IsScopedLedgerBlockedAndCreatesNothingAsync()
    {
        var dir = NewTempDir();
        try
        {
            var (fileA, fileB) = SeedTwoFiles(dir);
            var newFile = Path.Combine(dir, "C.cs");
            using var manager = NewManager(fileA, fileB);
            OpenLedgerTrackingOtherFile(manager, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

            var result = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.CreateFile(reason: "test message", filePath: newFile, content: NewFileContent));

            AssertErrorCode(result, FailureCode.ScopedLedgerBlocked);
            Assert.That(File.Exists(newFile), Is.False, "a refused create must not leave the new file behind");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ReplaceSnippet_ReadOnlyFile_IsWriteFailedAndWritesNothingAsync(bool validateOnApply)
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            SetReadOnly(fileA, readOnly: true);
            using var manager = NewManager(fileA, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

            var result = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply, filePath: fileA,
                oldContent: "=> 1;", newContent: "=> 2;", validateOnApply: validateOnApply));

            AssertErrorCode(result, FailureCode.WriteFailed);
            var files = FailureFiles(result);
            Assert.That(FileNamesIn(files, WriteFailureFileState.NotWritten), Is.EqualTo(new[] { "A.cs" }));
            Assert.That(files.Where(f => f.State != WriteFailureFileState.NotWritten), Is.Empty);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ReplaceSnippetBatch_SecondFileReadOnly_IsWriteFailedAndFirstFileKeepsItsTextAsync()
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            SetReadOnly(fileB, readOnly: true);
            using var manager = NewManager(fileA, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

            var result = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply,
                batchEdits:
                [
                    new SnippetEdit { FilePath = fileA, OldContent = "=> 1;", NewContent = "=> 2;" },
                    new SnippetEdit { FilePath = fileB, OldContent = "=> 1;", NewContent = "=> 2;" },
                ],
                validateOnApply: false));

            AssertErrorCode(result, FailureCode.WriteFailed);
            var files = FailureFiles(result);
            Assert.That(FileNamesIn(files, WriteFailureFileState.NotWritten), Is.EqualTo(new[] { "B.cs" }));
            Assert.That(files.Where(f => f.State != WriteFailureFileState.NotWritten), Is.Empty, "no file may be reported written or unrestored");
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ApplyDiffFilesFormat_SecondFileReadOnly_IsWriteFailedAndFirstFileKeepsItsTextAsync()
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            SetReadOnly(fileB, readOnly: true);
            using var manager = NewManager(fileA, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(manager);

            var result = await ServiceError.ExpectAsync(() => tools.ApplyDiffTool(
                reason: "test message", changesetFormat: ChangesetFormat.files, action: ProposedChangeAction.apply,
                changes: new Dictionary<string, string> { [fileA] = EditedA, [fileB] = EditedB }, validateOnApply: false));

            AssertErrorCode(result, FailureCode.WriteFailed);
            var files = FailureFiles(result);
            Assert.That(FileNamesIn(files, WriteFailureFileState.NotWritten), Is.EqualTo(new[] { "B.cs" }));
            Assert.That(files.Where(f => f.State != WriteFailureFileState.NotWritten), Is.Empty, "no file may be reported written or unrestored");
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }

    // returnDiff wraps the success payload; a failed write must still be an error and never reach that wrapper.
    [TestCase(true)]
    [TestCase(false)]
    public async Task DiffWriteWithReturnDiff_ReadOnlyFile_IsWriteFailedAsync(bool unifiedDiffTool)
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            SetReadOnly(fileA, readOnly: true);
            using var manager = NewManager(fileA, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(manager);

            var result = unifiedDiffTool
                ? await ServiceError.ExpectAsync(() => tools.ApplyUnifiedDiffTool(
                    reason: "test message", action: ProposedChangeAction.apply, filePath: fileA,
                    unifiedDiff: UnifiedDiffA, validateOnApply: false, returnDiff: true))
                : await ServiceError.ExpectAsync(() => tools.ApplyDiffTool(
                    reason: "test message", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.apply,
                    filePath: fileA, unifiedDiff: UnifiedDiffA, validateOnApply: false, returnDiff: true));

            AssertErrorCode(result, FailureCode.WriteFailed);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RetryFailedChanges_FileStillReadOnly_IsWriteFailedAsync()
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            SetReadOnly(fileA, readOnly: true);
            using var manager = NewManager(fileA, fileB);
            using var provider = TestTools.ToolContainer(manager);
            var workspaceTools = new RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet(WorkspaceHealthMisc: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceHealthMiscService>(provider), WorkspaceBuildTest: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.BuildTest.WorkspaceBuildTestService>(provider), WorkspaceFileEdit: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService>(provider), WorkspaceManagement: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceManagementService>(provider), WorkspaceReadNavigation: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.Navigation.WorkspaceReadNavigationService>(provider), Search: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.Navigation.SearchService>(provider));
            var tools = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(provider);

            var write = await ServiceError.ExpectAsync(() => tools.WriteFileTool(
                reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: fileA,
                content: EditedA, validateOnApply: false));
            AssertErrorCode(write, FailureCode.WriteFailed);

            var retry = await ServiceError.ExpectAsync(() => workspaceTools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message"));

            AssertErrorCode(retry, FailureCode.WriteFailed);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }

    // Fails a write of the given files by making them read-only, then clears the flag so only the retry's own checks can stop it.
    private static async Task FailWriteAsync(PersistentWorkspaceManager manager, params (string File, string Content)[] writes)
    {
        foreach (var (file, _) in writes)
        {
            SetReadOnly(file, readOnly: true);
        }

        var changes = writes.ToDictionary(w => new FilePathWrapper(w.File), w => w.Content);
        await Assert.CatchAsync<WriteRejectedException>(async () =>
            await manager.ApplyProposedChangesAsync(changes, retryCount: 0, validateChanges: false));
        ClearReadOnly([.. writes.Select(w => w.File)]);
    }

    [Test]
    public async Task RetryFailedChanges_FileEditedAfterFailure_IsStaleReadAndLeftAsIsAsync()
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            using var manager = NewManager(fileA, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
            await FailWriteAsync(manager, (fileA, EditedA));
            var newer = OriginalA + "// newer\r\n";
            await File.WriteAllTextAsync(fileA, newer);

            var refused = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message"));

            AssertErrorCode(refused, FailureCode.StaleRead);
            // A StaleRead refusal carries no per-file StructuredDetail for so few files; the refused file is in its re-read fact.
            var reread = refused.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>().Select(h => Path.GetFileName(h.FilePath));
            Assert.That(reread, Is.EqualTo(new[] { "A.cs" }));
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(newer));
            // The cached content is kept: the refusal repeats rather than turning into NotFound.
            var again = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message"));
            AssertErrorCode(again, FailureCode.StaleRead);
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RetryFailedChanges_OneOfTwoFilesEdited_WritesNeither_AndTheOtherCanBeRetriedAloneAsync()
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            using var manager = NewManager(fileA, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
            await FailWriteAsync(manager, (fileA, EditedA), (fileB, EditedB));
            var newer = OriginalA + "// newer\r\n";
            await File.WriteAllTextAsync(fileA, newer);

            var refused = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message"));

            AssertErrorCode(refused, FailureCode.StaleRead);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(newer));
            Assert.That(await File.ReadAllTextAsync(fileB), Is.EqualTo(OriginalB));

            var retried = (ApplyChangesResult)await tools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message", specificFiles: [fileB]);

            Assert.That(retried.SucceededFiles.Select(Path.GetFileName), Is.EqualTo(new[] { "B.cs" }));
            Assert.That(await File.ReadAllTextAsync(fileB), Is.EqualTo(EditedB));
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(newer));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RetryFailedChanges_Success_CanBeUndoneAsync()
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            using var manager = NewManager(fileA, fileB);
            // The undo record is written under the solution root, which an in-memory solution has only through SolutionPath.
            manager.SolutionPath = Path.Combine(dir, "Test.sln");
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
            await FailWriteAsync(manager, (fileA, EditedA));

            var retried = (ApplyChangesResult)await tools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message");

            Assert.That(retried.ChangeId, Is.Not.Null);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(EditedA));

            await tools.WorkspaceFileEdit.UndoChange(reason: "test message", changeId: retried.ChangeId!);

            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RetryFailedChanges_ContentAddsErrors_WritesAndReturnsThemAsync()
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            using var manager = NewManager(fileA, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
            var broken = OriginalA.Replace("public int X() => 1;", "public Nope X() => null;");
            await FailWriteAsync(manager, (fileA, broken));

            var retried = (ApplyChangesResult)await tools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message");

            Assert.That(retried.ValidationResult, Is.Not.Null);
            Assert.That(retried.ValidationResult!.Diagnostics.Select(d => d.Id), Does.Contain("CS0246"));
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(broken));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RetryFailedChanges_OneOfTwoFilesUnreadable_IsWriteGuardFailed_AndOffersTheOtherAsync()
    {
        var dir = NewTempDir();
        var (fileA, fileB) = SeedTwoFiles(dir);
        try
        {
            using var manager = NewManager(fileA, fileB);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
            await FailWriteAsync(manager, (fileA, EditedA), (fileB, EditedB));
            ResultError refused;
            using (new FileStream(fileA, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                refused = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message"));
            }

            AssertErrorCode(refused, FailureCode.WriteGuardFailed);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
            Assert.That(await File.ReadAllTextAsync(fileB), Is.EqualTo(OriginalB));
            var retry = refused.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
            var offered = System.Text.Json.JsonSerializer.Deserialize<List<string>>(retry.Set["specificFiles"])!;
            Assert.That(offered.Select(Path.GetFileName), Is.EqualTo(new[] { "B.cs" }));

            await tools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message", specificFiles: offered);

            Assert.That(await File.ReadAllTextAsync(fileB), Is.EqualTo(EditedB));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }
}
// A validateOnApply:false write on a text tool still writes, compiles, and returns the errors it newly introduced.
// B.cs holds a baseline error (CS0103) that must not be reported. In this file so it shares the real-manager allowance.
[TestFixture]
[Category("WholeFileWriteTools")]
public class ReportModeWriteTests
{
    private const string Original = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";

    private const string BaselineBroken = "namespace T;\r\npublic class B\r\n{\r\n    public int Y() => missing;\r\n}\r\n";

    private const string Diff = "--- a/A.cs\n+++ b/A.cs\n@@ -2,4 +2,4 @@\n public class A\n {\n-    public int X() => 1;\n+    public Nope X() => null;\n }\n";

    private static string Broken => Original.Replace("public int X() => 1;", "public Nope X() => null;");

    private static string Clean => Original.Replace("=> 1", "=> 2");

    [SetUp]
    public void ResetIdentity() => OperationContext.Set(null);

    [TearDown]
    public void ClearIdentity() => OperationContext.Set(null);

    [Test]
    public async Task WriteFile_ErrorsLeft_WritesAndReturnsThemAsync()
    {
        await RunAsync(async (manager, file) =>
        {
            var result = await WholeFile(manager).WriteFileTool(
                reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: file, content: Broken, validateOnApply: false);

            AssertErrorsLeft(Applied(result));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Broken));
        });
    }

    [Test]
    public async Task WriteFile_CleanWrite_ReturnsNoErrorsAsync()
    {
        await RunAsync(async (manager, file) =>
        {
            var result = await WholeFile(manager).WriteFileTool(
                reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: file, content: Clean, validateOnApply: false);

            // A report is present (the compile ran) and the baseline CS0103 in B.cs is not in it.
            var report = Applied(result).ValidationResult;
            Assert.That(report, Is.Not.Null);
            Assert.That(report!.Diagnostics, Is.Empty);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Clean));
        });
    }

    [Test]
    public async Task ReplaceSnippet_ErrorsLeft_WritesAndReturnsThemAsync()
    {
        await RunAsync(async (manager, file) =>
        {
            var result = await Snippets(manager).ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply, filePath: file,
                oldContent: "public int X() => 1;", newContent: "public Nope X() => null;", validateOnApply: false);

            AssertErrorsLeft(result.ReplacementResult!);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Broken));
        });
    }

    [Test]
    public async Task ReplaceSnippetBatch_ErrorsLeft_WritesAndReturnsThemAsync()
    {
        await RunAsync(async (manager, file) =>
        {
            var result = await Snippets(manager).ReplaceSnippet(
                reason: "test message", action: ProposedChangeAction.apply,
                batchEdits: [new SnippetEdit { FilePath = file, OldContent = "public int X() => 1;", NewContent = "public Nope X() => null;" }],
                validateOnApply: false);

            AssertErrorsLeft(result.ReplacementResult!);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Broken));
        });
    }

    [Test]
    public async Task ApplyDiffFilesFormat_ErrorsLeft_WritesAndReturnsThemAsync()
    {
        await RunAsync(async (manager, file) =>
        {
            var result = await WholeFile(manager).ApplyDiffTool(
                reason: "test message", changesetFormat: ChangesetFormat.files, action: ProposedChangeAction.apply,
                changes: new Dictionary<string, string> { [file] = Broken }, validateOnApply: false);

            AssertErrorsLeft(Applied(result));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Broken));
        });
    }

    [Test]
    public async Task ApplyDiffDiffFormat_ErrorsLeft_WritesAndReturnsThemAsync()
    {
        await RunAsync(async (manager, file) =>
        {
            var result = await WholeFile(manager).ApplyDiffTool(
                reason: "test message", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.apply,
                filePath: file, unifiedDiff: Diff, validateOnApply: false);

            AssertErrorsLeft(Applied(result));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Broken));
        });
    }

    [Test]
    public async Task ApplyUnifiedDiff_ErrorsLeft_WritesAndReturnsThemAsync()
    {
        await RunAsync(async (manager, file) =>
        {
            var result = await WholeFile(manager).ApplyUnifiedDiffTool(
                reason: "test message", action: ProposedChangeAction.apply, filePath: file, unifiedDiff: Diff, validateOnApply: false);

            AssertErrorsLeft(Applied(result));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Broken));
        });
    }

    private static void AssertErrorsLeft(ApplyChangesResult applied)
    {
        Assert.That(applied.ValidationResult!.Diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "CS0246" }));
    }

    // The payload is an ApplyChangesResult, or a diff branch's wrapper with a 'result' property.
    private static ApplyChangesResult Applied(object result) =>
        result as ApplyChangesResult ?? (ApplyChangesResult)result.GetType().GetProperty("result")!.GetValue(result)!;

    private static WholeFileWriteService WholeFile(IWorkspaceManager manager) => TestServices.Create<WholeFileWriteService>(manager);

    private static WorkspaceFileEditService Snippets(PersistentWorkspaceManager manager) =>
        RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager).WorkspaceFileEdit;

    private static async Task RunAsync(Func<PersistentWorkspaceManager, string, Task> test)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ReportModeWrite", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "A.cs");
            var baselineFile = Path.Combine(dir, "B.cs");
            await File.WriteAllTextAsync(file, Original);
            await File.WriteAllTextAsync(baselineFile, BaselineBroken);

            // Framework reference, so predefined types resolve and only the intended errors exist.
            var project = new AdhocWorkspace().AddProject("ReportModeWrite", LanguageNames.CSharp)
                .WithCompilationOptions(new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                .WithMetadataReferences([MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);
            project = project.AddDocument("A.cs", SourceText.From(Original), filePath: file).Project;
            var solution = project.AddDocument("B.cs", SourceText.From(BaselineBroken), filePath: baselineFile).Project.Solution;

            var compilation = await solution.GetProject(project.Id)!.GetCompilationAsync();
            Assert.That(
                compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id),
                Is.EqualTo(new[] { "CS0103" }), "the baseline must hold exactly the B.cs error");

            using var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
            manager.EolModeOverride = EolMode.Crlf;
            manager.SetTestSolution(solution);
            await test(manager, file);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
// DeleteFile runs the compile gate. C.cs uses class A, Free.cs is referenced by nothing. In this file so it shares the real-manager allowance.
[TestFixture]
[Category("WholeFileWriteTools")]
public class DeleteFileCompileGateTests
{
    private const string Referenced = "namespace T;\r\npublic class A\r\n{\r\n}\r\n";

    private const string User = "namespace T;\r\npublic class C\r\n{\r\n    public object Y() => new A();\r\n}\r\n";

    private const string Unreferenced = "namespace T;\r\npublic class Free\r\n{\r\n}\r\n";

    [SetUp]
    public void ResetIdentity() => OperationContext.Set(null);

    [TearDown]
    public void ClearIdentity() => OperationContext.Set(null);

    [Test]
    public async Task DeleteFile_ReferencedFile_RefusedWithRetryAndNothingDeletedAsync()
    {
        await RunAsync(async (service, dir) =>
        {
            var file = Path.Combine(dir, "A.cs");

            var result = await ServiceError.ExpectAsync(() => service.DeleteFileTool(reason: "test message", filePath: file));

            Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
            var retry = result.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
            Assert.That(retry.Set, Is.EqualTo(new Dictionary<string, string> { ["validateOnApply"] = "false" }));
            Assert.That(retry.Remove, Is.Empty);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Referenced));
        });
    }

    [Test]
    public async Task DeleteFile_ReferencedFileWithoutValidation_DeletesAndReturnsTheErrorsAsync()
    {
        await RunAsync(async (service, dir) =>
        {
            var file = Path.Combine(dir, "A.cs");

            var result = await service.DeleteFileTool(reason: "test message", filePath: file, validateOnApply: false);

            Assert.That(((ApplyChangesResult)result).ValidationResult!.Diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "CS0246" }));
            Assert.That(File.Exists(file), Is.False);
        });
    }

    [TestCase("Free.cs")]
    [TestCase("Notes.md")]
    public async Task DeleteFile_NothingUsesIt_DeletesAsync(string name)
    {
        await RunAsync(async (service, dir) =>
        {
            var file = Path.Combine(dir, name);

            var result = await service.DeleteFileTool(reason: "test message", filePath: file);

            Assert.That(ServiceError.IsError(result), Is.False);
            Assert.That(File.Exists(file), Is.False);
        });
    }

    private static async Task RunAsync(Func<WholeFileWriteService, string, Task> test)
    {
        var dir = Path.Combine(Path.GetTempPath(), "DeleteFileGate", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            // The solution has a path, so it has a root and the non-project Notes.md lies under it.
            var workspace = new AdhocWorkspace();
            workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), Path.Combine(dir, "Gate.sln")));
            var project = workspace.AddProject("DeleteFileGate", LanguageNames.CSharp)
                .WithCompilationOptions(new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                .WithMetadataReferences([MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);

            var solution = project.Solution;
            foreach (var (name, text) in new[] { ("A.cs", Referenced), ("C.cs", User), ("Free.cs", Unreferenced) })
            {
                var path = Path.Combine(dir, name);
                await File.WriteAllTextAsync(path, text);
                solution = solution.AddDocument(DocumentId.CreateNewId(project.Id), name, SourceText.From(text), filePath: path);
            }

            await File.WriteAllTextAsync(Path.Combine(dir, "Notes.md"), "notes\r\n");

            using var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
            manager.EolModeOverride = EolMode.Crlf;
            manager.SetTestSolution(solution);
            await test(TestServices.Create<WholeFileWriteService>(manager), dir);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
