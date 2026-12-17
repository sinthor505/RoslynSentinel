using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

// PersistentWorkspaceManager keeping its in-memory state in step with external changes: BOM state at a chokepoint write,
// the hash baseline after a delete-fold, and the old path of an external rename.
[TestFixture]
public class WorkspaceWatcherFoldTests
{
    private const string Original = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly List<string> _tempDirs = new();

    [SetUp]
    public void ResetIdentity() => ToolCallContext.Set(null);

    [TearDown]
    public void CleanUp()
    {
        ToolCallContext.Set(null);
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
        manager.RegisterOwnWrites([file]);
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
        manager.RegisterOwnWrites([file]);

        File.Delete(file);
        await manager.ApplyInMemoryDocumentUpdatesAsync([file], CancellationToken.None);
        File.WriteAllText(file, Original);
        manager.RaiseFileSystemEventForTest(new FileSystemEventArgs(WatcherChangeTypes.Created, Path.GetDirectoryName(file)!, "A.cs"));

        Assert.That(manager.GetExternalFileChanges(), Does.Contain(file));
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

        Assert.That(manager.GetExternalFileChanges(), Does.Contain(oldPath));
    }
}
