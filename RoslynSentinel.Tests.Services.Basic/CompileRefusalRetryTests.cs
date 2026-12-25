using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

using WorkspaceServiceSet = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet;

namespace RoslynSentinel.Tests.Services.Basic;

// The next call a text tool's compile refusal offers. Fresh target: the same call with validateOnApply:false, which lands.
// Target changed since the agent read it: that call would be refused with StaleRead, so the refusal offers the re-read
// instead. Runs on a real PersistentWorkspaceManager (the facts come from the write chokepoint).
[TestFixture]
[Category("WholeFileWriteTools")]
public class CompileRefusalRetryTests
{
    public enum TextTool
    {
        WriteFile,
        ApplyDiffFiles,
        ApplyDiffDiff,
        ApplyUnifiedDiff,
        ReplaceSnippet,
        ReplaceSnippetBatch,
        DeleteFile,
    }

    private const string Original = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";

    // The second file uses A.X, so deleting A.cs breaks the build.
    private const string User = "namespace T;\r\npublic class B\r\n{\r\n    public int Y() => new A().X();\r\n}\r\n";

    private const string Diff = "--- a/A.cs\n+++ b/A.cs\n@@ -2,4 +2,4 @@\n public class A\n {\n-    public int X() => 1;\n+    public int X() => \"x\";\n }\n";

    // Reading agent's StartSeq past any competing write, so ConcurrentEditRefused cannot pre-empt on one process.
    private const long StartSeqAfterEveryWrite = long.MaxValue;

    private static string Broken => Original.Replace("=> 1;", "=> \"x\";");

    private string _dir = null!;
    private string _file = null!;
    private PersistentWorkspaceManager _manager = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CompileRefusalRetry", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
        _file = Path.Combine(_dir, "A.cs");
        var userFile = Path.Combine(_dir, "B.cs");
        File.WriteAllText(_file, Original);
        File.WriteAllText(userFile, User);

        var project = new AdhocWorkspace().AddProject("CompileRefusalRetry", LanguageNames.CSharp)
            .AddMetadataReference(MetadataReference.CreateFromFile(typeof(object).Assembly.Location));
        var withTarget = project.AddDocument("A.cs", SourceText.From(Original), filePath: _file).Project;
        var solution = withTarget.AddDocument("B.cs", SourceText.From(User), filePath: userFile).Project.Solution;

        _manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        _manager.EolModeOverride = EolMode.Crlf;
        _manager.SetTestSolution(solution);
        OperationContext.Set(new OperationContext("agentA", null, "WriteFile", null, StartSeqAfterEveryWrite));
        _manager.ObservedContent.RecordObserved(new FilePathWrapper(_file), Original);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _manager.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private Task<object> CallAsync(TextTool tool, bool validateOnApply)
    {
        var whole = TestServices.Create<WholeFileWriteService>(_manager);
        var edits = WorkspaceServiceSet.Create(_manager).WorkspaceFileEdit;
        return tool switch
        {
            TextTool.WriteFile => AsObjectAsync(whole.WriteFileTool(reason: "test message", operation: WriteFileOperation.ReplaceFile, filePath: _file, content: Broken, validateOnApply: validateOnApply)),
            TextTool.ApplyDiffFiles => AsObjectAsync(whole.ApplyDiffTool(reason: "test message", changesetFormat: ChangesetFormat.files, action: ProposedChangeAction.apply, changes: new Dictionary<string, string> { [_file] = Broken }, validateOnApply: validateOnApply)),
            TextTool.ApplyDiffDiff => AsObjectAsync(whole.ApplyDiffTool(reason: "test message", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.apply, filePath: _file, unifiedDiff: Diff, validateOnApply: validateOnApply)),
            TextTool.ApplyUnifiedDiff => AsObjectAsync(whole.ApplyUnifiedDiffTool(reason: "test message", action: ProposedChangeAction.apply, filePath: _file, unifiedDiff: Diff, validateOnApply: validateOnApply)),
            TextTool.ReplaceSnippet => AsObjectAsync(edits.ReplaceSnippet(reason: "test message", action: ProposedChangeAction.apply, filePath: _file, oldContent: "=> 1;", newContent: "=> \"x\";", validateOnApply: validateOnApply)),
            TextTool.ReplaceSnippetBatch => AsObjectAsync(edits.ReplaceSnippet(reason: "test message", action: ProposedChangeAction.apply, batchEdits: [new SnippetEdit { FilePath = _file, OldContent = "=> 1;", NewContent = "=> \"x\";" }], validateOnApply: validateOnApply)),
            TextTool.DeleteFile => AsObjectAsync(whole.DeleteFileTool(reason: "test message", filePath: _file, validateOnApply: validateOnApply)),
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };
    }

    private static async Task<object> AsObjectAsync<T>(Task<T> task) where T : notnull => await task;

    private static bool OffersUngatedRetry(ResultError error) =>
        error.Facts.OfType<RetryInputsHint>().Any(hint => hint.Set.TryGetValue("validateOnApply", out var value) && value == "false");

    private void AssertLanded(TextTool tool)
    {
        if (tool == TextTool.DeleteFile)
        {
            Assert.That(File.Exists(_file), Is.False);
            return;
        }

        Assert.That(File.ReadAllText(_file), Does.Contain("=> \"x\";"));
    }

    [Test]
    public async Task CompileRefusal_OffersTheUngatedRetry_AndThatCallLandsAsync([Values] TextTool tool)
    {
        var refused = await ServiceError.ExpectAsync(() => CallAsync(tool, validateOnApply: true));

        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(OffersUngatedRetry(refused), Is.True);

        var retried = await CallAsync(tool, validateOnApply: false);

        Assert.That(ServiceError.IsError(retried), Is.False);
        AssertLanded(tool);
    }

    [Test]
    public async Task CompileRefusal_TargetChangedSinceRead_OffersTheRereadThenTheRetryLandsAsync([Values] TextTool tool)
    {
        File.WriteAllText(_file, Original + "// changed by another session\r\n");

        var refused = await ServiceError.ExpectAsync(() => CallAsync(tool, validateOnApply: true));

        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(OffersUngatedRetry(refused), Is.False);
        var reread = refused.Facts.OfType<ReadTargetHint>().First(hint => Path.GetFileName(hint.FilePath) == "A.cs");

        await WorkspaceServiceSet.Create(_manager).WorkspaceFileEdit.ReadFile(reason: "test message", filePath: reread.FilePath);
        var again = await ServiceError.ExpectAsync(() => CallAsync(tool, validateOnApply: true));

        Assert.That(again.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(OffersUngatedRetry(again), Is.True);

        var retried = await CallAsync(tool, validateOnApply: false);

        Assert.That(ServiceError.IsError(retried), Is.False);
        AssertLanded(tool);
    }

    // ReplaceRange has no validateOnApply parameter, so there is no ungated call to offer.
    [Test]
    public async Task ReplaceRangeCompileRefusal_OffersNoUngatedRetryAsync()
    {
        var edits = WorkspaceServiceSet.Create(_manager).WorkspaceFileEdit;

        var refused = await ServiceError.ExpectAsync(() => AsObjectAsync(edits.ReplaceRange(
            reason: "test message", filePath: _file, firstLineText: "public int X() => 1;", lastLineText: "public int X() => 1;", newContent: "    public int X() => \"x\";")));

        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(OffersUngatedRetry(refused), Is.False);
    }
}
