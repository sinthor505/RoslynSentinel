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
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Step 10 of plan_result_envelope_goldens_and_failures_as_success.md. A failed write is an error with its own code and
// typed files (WriteRefusal.TryMap, WriteFailureFile). Runs on a real PersistentWorkspaceManager over a temp directory,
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

    private static void AssertErrorCode<T>(SentinelCallToolResult<T> result, string code)
    {
        Assert.That(result.IsError, Is.True, "a refused or failed write must be an error");
        Assert.That(result.ErrorData, Is.Not.Null, "an error must carry a ResultError");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(code));
    }

    private static List<WriteFailureFile> FailureFiles<T>(SentinelCallToolResult<T> result) =>
        (result.ErrorData!.StructuredDetail ?? Array.Empty<object>()).Cast<WriteFailureFile>().ToList();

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

            var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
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

            var result = await TestCall.Run(() => tools.ApplyDiffTool(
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

            var result = await TestCall.Run(() => tools.ApplyUnifiedDiffTool(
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

            var result = await TestCall.Run(() => tools.WriteFileTool(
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

            var result = await TestCall.Run(() => tools.WorkspaceFileEdit.CreateFile(reason: "test message", filePath: newFile, content: NewFileContent));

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

            var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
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

            var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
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

            var result = await TestCall.Run(() => tools.ApplyDiffTool(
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
                ? await TestCall.Run(() => tools.ApplyUnifiedDiffTool(
                    reason: "test message", action: ProposedChangeAction.apply, filePath: fileA,
                    unifiedDiff: UnifiedDiffA, validateOnApply: false, returnDiff: true))
                : await TestCall.Run(() => tools.ApplyDiffTool(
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

            var write = await TestCall.Run(() => tools.WriteFileTool(
                reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: fileA,
                content: EditedA, validateOnApply: false));
            AssertErrorCode(write, FailureCode.WriteFailed);

            var retry = await TestCall.Run(() => workspaceTools.WorkspaceFileEdit.RetryFailedChanges(reason: "test message"));

            AssertErrorCode(retry, FailureCode.WriteFailed);
            Assert.That(await File.ReadAllTextAsync(fileA), Is.EqualTo(OriginalA));
        }
        finally
        {
            ClearReadOnly(fileA, fileB);
            Directory.Delete(dir, recursive: true);
        }
    }
}
