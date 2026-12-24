// DTO-EXEMPT: test fixture class, not a DTO.
using System.Reflection;
using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

// Fold-on-read through the tools (plan_stale_read_guard_followups 9e/9f-2). ReadFile and GetMethodSource fold queued or
// differing disk text BEFORE they read, so the returned text and the hash recorded for the next write both match disk.
// Text-mode SearchSolutionText is covered in Tests.Services.Basic. Each test uses a real PersistentWorkspaceManager rooted
// in its own temp directory.
[TestFixture]
public class FoldOnReadServiceForwardingTests
{
    private const string Original = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
    private const string AgentId = "agent-fold-reader";

    private string _root;

    [SetUp]
    public void Setup()
    {
        OperationContext.Set(new OperationContext(AgentId, null, "ReadFile", null, 0));
        _root = Path.Combine(Path.GetTempPath(), "FoldOnReadTool_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static string Variant(int n) => Original.Replace("=> 1", $"=> {n}");

    private string FileIn(string name) => Path.Combine(_root, name);

    private static Solution SolutionWith(string file, string text)
    {
        var project = new AdhocWorkspace().AddProject("FoldOnReadTool", LanguageNames.CSharp);
        return project.AddDocument(Path.GetFileName(file), SourceText.From(text), filePath: file).Project.Solution;
    }

    // The document holds `documentText` in memory; the test writes whatever disk should hold before calling the tool.
    private PersistentWorkspaceManager NewManager(string file, string documentText)
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(SolutionWith(file, documentText));
        manager.SetTestSolutionRoot(_root);
        return manager;
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ReadFile_WholeFile_ChangedOnDiskInsideWindow_ReturnsNewTextRecordsItsHashAndFollowingWriteIsNotRefused()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Variant(3));
        using var manager = NewManager(file, Original);
        var tools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

        var read = await TestCall.Run(() => tools.WorkspaceFileEdit.ReadFile(reason: "test fold whole file read", filePath: file));

        Assert.That(read.IsError, Is.False, read.ErrorData?.Message);
        Assert.That(((FileSourceResult)read.SuccessData!).Source, Is.EqualTo(Variant(3)));
        Assert.That(manager.TryGetObservedHash(new FilePathWrapper(file), out var hash), Is.True);
        Assert.That(hash, Is.EqualTo(ContentFingerprint.Compute(Variant(3))));

        var changes = new Dictionary<FilePathWrapper, string> { [new FilePathWrapper(file)] = Variant(9) };
        var write = await manager.ApplyProposedChangesAsync(changes, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

        Assert.That(write.IsError, Is.False, write.Code);
        Assert.That(write.RefusalCode, Is.Not.EqualTo(FailureCode.StaleRead));
        Assert.That(write.RefusalCode, Is.Not.EqualTo(FailureCode.FoldPending));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ReadFile_LineRange_ChangedOnDisk_ReturnsNewTextFolded()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Variant(3));
        using var manager = NewManager(file, Original);
        var tools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

        var read = await TestCall.Run(() => tools.WorkspaceFileEdit.ReadFile(reason: "test fold line range read", filePath: file, startLine: 4, endLine: 4));

        Assert.That(read.IsError, Is.False, read.ErrorData?.Message);
        Assert.That(((FileSourceResult)read.SuccessData!).Source, Does.Contain("=> 3"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ReadFile_MemberRead_ChangedOnDisk_ReturnsNewMemberSource()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Variant(3));
        using var manager = NewManager(file, Original);
        var tools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

        var read = await TestCall.Run(() => tools.WorkspaceFileEdit.ReadFile(reason: "test fold member read", filePath: file, memberName: "X"));

        Assert.That(read.IsError, Is.False, read.ErrorData?.Message);
        Assert.That(((MemberSourceViewResult)read.SuccessData!).Member.Source, Does.Contain("=> 3"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task GetMethodSource_ChangedOnDisk_ReturnsNewSource_AndRecordsMatchingHash()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Variant(3));
        using var manager = NewManager(file, Original);
        var tools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

        var result = await TestCall.Run(() => tools.WorkspaceReadNavigation.GetMethodSource(reason: "test fold method source", filePath: file, methodName: "X"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(((MethodSourceResult)result.SuccessData!).Source, Does.Contain("=> 3"));
        Assert.That(manager.TryGetObservedHash(new FilePathWrapper(file), out var hash), Is.True);
        Assert.That(hash, Is.EqualTo(ContentFingerprint.Compute(Variant(3))));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ReadFile_UnchangedOnDisk_DoesNotBumpWorkspaceVersion()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Original);
        using var manager = NewManager(file, Original);
        var tools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
        var versionBefore = manager.WorkspaceVersion;

        var read = await TestCall.Run(() => tools.WorkspaceFileEdit.ReadFile(reason: "test fold unchanged read", filePath: file));

        Assert.That(read.IsError, Is.False, read.ErrorData?.Message);
        Assert.That(manager.WorkspaceVersion, Is.EqualTo(versionBefore));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ReadFile_QueuedPendingChange_IsFlushedBeforeReading()
    {
        var file = FileIn("A.cs");
        File.WriteAllText(file, Variant(3));
        using var manager = NewManager(file, Original);
        manager.AddPendingChangeForTest(file);
        Assert.That(manager.IsPendingChangeForTest(file), Is.True, "Test setup: the change must be queued.");
        var tools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);

        var read = await TestCall.Run(() => tools.WorkspaceFileEdit.ReadFile(reason: "test fold queued pending read", filePath: file));

        Assert.That(read.IsError, Is.False, read.ErrorData?.Message);
        Assert.That(((FileSourceResult)read.SuccessData!).Source, Is.EqualTo(Variant(3)));
        Assert.That(manager.IsPendingChangeForTest(file), Is.False);
    }
}
