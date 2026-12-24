using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Common;

// PersistentWorkspaceManager keeping its in-memory state in step with external changes: BOM state at a chokepoint write,
// the hash baseline after a delete-fold, the old path of an external rename, and a path queued during the debounce drain.
[TestFixture]
public class WorkspaceWatcherFoldTests
{
    private const string Original = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly List<string> _tempDirs = new();

    [SetUp]
    public void ResetIdentity() => OperationContext.Set(null);

    [TearDown]
    public void CleanUp()
    {
        OperationContext.Set(null);
        foreach (var dir in _tempDirs)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        _tempDirs.Clear();
    }

    private string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "WorkspaceWatcherFold", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private static PersistentWorkspaceManager NewManager(string file, string text)
    {
        var project = new AdhocWorkspace().AddProject("WatcherFold", LanguageNames.CSharp);
        project = project.AddDocument(Path.GetFileName(file), SourceText.From(text), filePath: file).Project;
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(project.Solution);
        return manager;
    }

    private static bool StartsWithBom(string file) => File.ReadAllBytes(file).AsSpan().StartsWith(Bom);

    private static void WriteWithBom(string file, string text, bool bom) =>
        File.WriteAllText(file, text, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: bom));

    [TestCase(false, true, TestName = "ChokepointWrite_BomAddedExternally_KeepsBom")]
    [TestCase(true, false, TestName = "ChokepointWrite_BomRemovedExternally_DoesNotRestoreBom")]
    public async Task ChokepointWrite_KeepsTheBomStateFoundOnDisk(bool bomWhenRecorded, bool bomOnDisk)
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        WriteWithBom(file, Original, bomWhenRecorded);
        using var manager = NewManager(file, Original);
        manager.Drift.RegisterOwnWrites([file]);
        WriteWithBom(file, Original, bomOnDisk);

        var result = await manager.ApplyProposedChangesAsync(
            new() { [file] = Original.Replace("=> 1", "=> 2") }, retryCount: 0, validateChanges: false);

        Assert.That(result.IsError, Is.False, result.Summary);
        Assert.That(StartsWithBom(file), Is.EqualTo(bomOnDisk));
    }

    [Test]
    public async Task DeleteFold_ThenRecreateWithIdenticalContent_EventIsNotDropped()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        manager.Drift.RegisterOwnWrites([file]);

        File.Delete(file);
        await manager.ApplyDocumentUpdatesForTestAsync([file], CancellationToken.None);
        File.WriteAllText(file, Original);
        manager.RaiseFileSystemEventForTest(new FileSystemEventArgs(WatcherChangeTypes.Created, Path.GetDirectoryName(file)!, "A.cs"));

        Assert.That(manager.Drift.GetExternalFileChanges(), Does.Contain(file));
    }

    [TestCase("B.cs", TestName = "Rename_ToAnotherSourceName_QueuesOldPath")]
    [TestCase("A.txt", TestName = "Rename_ToUnwatchedExtension_QueuesOldPath")]
    public void Rename_QueuesTheOldPath(string newName)
    {
        var dir = NewTempDir();
        var oldPath = Path.Combine(dir, "A.cs");
        File.WriteAllText(Path.Combine(dir, newName), Original);
        using var manager = NewManager(oldPath, Original);

        manager.RaiseFileSystemEventForTest(new RenamedEventArgs(WatcherChangeTypes.Renamed, dir, newName, "A.cs"));

        Assert.That(manager.Drift.GetExternalFileChanges(), Does.Contain(oldPath));
    }

    [Test]
    public async Task DebounceHandler_PathQueuedAfterSnapshot_StaysQueued()
    {
        var dir = NewTempDir();
        var file = Path.Combine(dir, "A.cs");
        var snapshotted = Path.Combine(dir, "B.cs");
        var late = Path.Combine(dir, "C.cs");
        using var manager = NewManager(file, Original);
        manager.AddPendingChangeForTest(snapshotted);
        manager.AfterPendingSnapshotForTest = () => manager.AddPendingChangeForTest(late);

        // No workspace is loaded (_workspace is null after SetTestSolution) and the write lock is free, so the
        // handler returns right after the snapshot and removal.
        await manager.RunDebounceElapsedForTestAsync();

        Assert.That(manager.IsPendingChangeForTest(late), Is.True, "An entry queued between the snapshot and the removal must stay queued.");
        Assert.That(manager.IsPendingChangeForTest(snapshotted), Is.False);
    }

    [Test]
    public async Task ChokepointDelete_ThenDeletedEvent_IsNotDrift()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);

        var result = await manager.ApplyProposedChangesAsync(new(), retryCount: 0, validateChanges: false, deletePaths: [file]);

        Assert.That(result.IsError, Is.False, result.Summary);
        manager.RaiseFileSystemEventForTest(new FileSystemEventArgs(WatcherChangeTypes.Deleted, Path.GetDirectoryName(file)!, "A.cs"));

        Assert.That(manager.Drift.GetExternalFileChanges(), Is.Empty);
    }

    [Test]
    public void ExternalDelete_ThenDeletedEvent_IsDrift()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);

        File.Delete(file);
        manager.RaiseFileSystemEventForTest(new FileSystemEventArgs(WatcherChangeTypes.Deleted, Path.GetDirectoryName(file)!, "A.cs"));

        Assert.That(manager.Drift.GetExternalFileChanges(), Does.Contain(file));
    }

    [Test]
    public async Task ChokepointWrite_ThenChangedEvent_IsNotDrift()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);

        var result = await manager.ApplyProposedChangesAsync(
            new()
            {
                [file] = Original.Replace("=> 1", "=> 2")
            }, retryCount: 0, validateChanges: false);

        Assert.That(result.IsError, Is.False, result.Summary);
        manager.RaiseFileSystemEventForTest(new FileSystemEventArgs(WatcherChangeTypes.Changed, Path.GetDirectoryName(file)!, "A.cs"));

        Assert.That(manager.Drift.GetExternalFileChanges(), Is.Empty);
    }

    [Test]
    public void ExternalEdit_ThenChangedEvent_IsDrift()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        manager.Drift.RegisterOwnWrites([file]);
        File.WriteAllText(file, Original.Replace("=> 1", "=> 2"));

        manager.RaiseFileSystemEventForTest(new FileSystemEventArgs(WatcherChangeTypes.Changed, Path.GetDirectoryName(file)!, "A.cs"));

        Assert.That(manager.Drift.GetExternalFileChanges(), Does.Contain(file));
    }

    [Test]
    public async Task ChokepointDelete_ThenCreatedEventWithNewContent_IsDrift()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        var deleteResult = await manager.ApplyProposedChangesAsync(new(), retryCount: 0, validateChanges: false, deletePaths: [file]);
        Assert.That(deleteResult.IsError, Is.False, deleteResult.Summary);

        File.WriteAllText(file, Original.Replace("=> 1", "=> 2"));
        manager.RaiseFileSystemEventForTest(new FileSystemEventArgs(WatcherChangeTypes.Created, Path.GetDirectoryName(file)!, "A.cs"));

        Assert.That(manager.Drift.GetExternalFileChanges(), Does.Contain(file));
    }

    [Test]
    public async Task ChokepointDelete_TwoDeletedEvents_BothSuppressed()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        var deleteResult = await manager.ApplyProposedChangesAsync(new(), retryCount: 0, validateChanges: false, deletePaths: [file]);
        Assert.That(deleteResult.IsError, Is.False, deleteResult.Summary);

        var deleted = new FileSystemEventArgs(WatcherChangeTypes.Deleted, Path.GetDirectoryName(file)!, "A.cs");
        manager.RaiseFileSystemEventForTest(deleted);
        Assert.That(manager.Drift.GetExternalFileChanges(), Is.Empty, "The first Deleted event must be suppressed.");
        manager.RaiseFileSystemEventForTest(deleted);

        Assert.That(manager.Drift.GetExternalFileChanges(), Is.Empty, "The second Deleted event must be suppressed too: entries are never consumed on read.");
    }

    // The drift list matches on the canonical FilePathWrapper form, so a forward-slash spelling in RegisterOwnWrites
    // clears the backslash drift entry (pwm_p4_state_helpers Step 2; before it, the entry survived).
    [Test]
    public void RegisterOwnWrites_ForwardSlashSpelling_ClearsDriftEntry()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        manager.AddExternalChangeForTest(file);
        var forwardSlashSpelling = file.Replace('\\', '/');

        manager.Drift.RegisterOwnWrites([forwardSlashSpelling]);

        Assert.That(manager.Drift.GetExternalFileChanges(), Is.Empty);
    }

    // A watcher thread can still deliver an event while or after the manager is disposed; the file watcher ignores it.
    [Test]
    public void RaiseEvent_AfterDispose_DoesNotThrow()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        var manager = NewManager(file, Original);
        manager.Dispose();

        Assert.DoesNotThrow(() => manager.RaiseFileSystemEventForTest(
            new FileSystemEventArgs(WatcherChangeTypes.Changed, Path.GetDirectoryName(file)!, "A.cs")));
    }

    // Events under an ignored directory (obj) are dropped in the handler, before any hash or drift work.
    [Test]
    public void FileSystemEvent_UnderObjDirectory_IsNotQueued()
    {
        var root = NewTempDir();
        var file = Path.Combine(root, "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        var objFile = Path.Combine(root, "obj", "X.cs");

        manager.RaiseFileSystemEventForTest(new FileSystemEventArgs(WatcherChangeTypes.Changed, Path.Combine(root, "obj"), "X.cs"));

        Assert.That(manager.IsPendingChangeForTest(objFile), Is.False);
        Assert.That(manager.Drift.GetExternalFileChanges(), Is.Empty);
    }

    [Test]
    public async Task ContentDrift_ExternalEdit_ListsOnlyTheEditedFile()
    {
        var file = Path.Combine(NewTempDir(), "A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);

        File.WriteAllText(file, Original.Replace("=> 1", "=> 2"));
        var drift = await manager.Drift.GetContentExternalFileChangesAsync();

        Assert.That(drift, Is.EqualTo(new[] { file }));
    }

    [Test]
    public void ManagerCandidates_SearchItsBaseRepoDirectory()
    {
        var dir = NewTempDir();
        var solution = Path.Combine(dir, "Repo.slnx");
        File.WriteAllText(solution, "<Solution />");
        using var manager = NewManager(Path.Combine(dir, "A.cs"), Original);
        manager.BaseRepoDirectory = dir;

        var candidates = manager.Candidates.GetSolutionCandidates();

        Assert.That(candidates.SearchDirectory, Is.EqualTo(dir));
        Assert.That(candidates.Paths, Is.EqualTo(new[] { solution }));
    }
}
