using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

// Engine-tool opt-in to the stale-read guard (Member, ModifyModifier, RenameSymbol, plus the ReplaceSnippet anchor
// tool used for own-write refresh). ValidateAndApplyHelper passes StaleReadPolicy.RefuseIfObservedStaleQuiet by default,
// so a target this agent read and that then changed must be refused with ToolErrorCode.StaleRead, naming the file, and
// nothing written; a never-read target must stay quiet (no "read them first" finding); dryRun never reaches the
// chokepoint; a successful write refreshes the writer's own observed entry. Runs on a real PersistentWorkspaceManager.
// The helpers below are copied from StaleReadWriteToolsTests because that file's helpers are private; keep the two in
// step if the harness changes.
[TestFixture]
[Category("RefactoringStructuralTools")]
public class StaleReadEngineToolsTests
{

    // Reading agent's StartSeq past any competing write, so ConcurrentEditRefused cannot pre-empt StaleRead on one process.
    private const long StartSeqAfterEveryWrite = long.MaxValue;

    private const string ProjectName = "StaleReadEngineTools";

    [SetUp]
    public void ResetIdentity() => OperationContext.Set(null);

    [TearDown]
    public void ClearIdentity() => OperationContext.Set(null);

    private static void AsAgent(string agentId) =>
        OperationContext.Set(new OperationContext(agentId, null, "Member", null, StartSeqAfterEveryWrite));

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "StaleReadEngineTools", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // A real document whose FilePath is the temp file, so the in-memory branch of the guard and ExistingTextReader both see it.
    private static PersistentWorkspaceManager NewManager(string file, string documentText)
    {
        var project = new AdhocWorkspace().AddProject(ProjectName, LanguageNames.CSharp);
        var solution = project.AddDocument(Path.GetFileName(file), SourceText.From(documentText), filePath: file).Project.Solution;
        var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(solution);
        return manager;
    }

    [Test]
    public async Task SortAndDeduplicateUsings_ObservedThenChangedFile_ReportsStaleReadNotWrittenAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            const string withDuplicateUsing = "using System;\r\nusing System;\r\n\r\nnamespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
            const string externalText = "using System;\r\nusing System.Linq;\r\n\r\nnamespace T;\r\npublic class A\r\n{\r\n    public int X() => 3;\r\n}\r\n";
            File.WriteAllText(file, withDuplicateUsing);
            using var manager = NewManager(file, withDuplicateUsing);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), withDuplicateUsing);
            File.WriteAllText(file, externalText);
            var engine = Support.Advanced.TestEnginesAdvanced.CodeAugmentEngine(manager);

            var result = await engine.SortAndDeduplicateUsingsAsync(new FilePathWrapper(file), writeToFile: true);

            Assert.That(result.WrittenToDisk, Is.False, "a stale target must not be written");
            Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.StaleRead), result.Error);
            Assert.That(result.Error, Is.Not.Null.And.Not.Empty, "a refusal must carry a message");
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(externalText), "the externally written disk text must be left untouched");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task FormatDocumentSafe_ObservedThenChangedFile_ReportsStaleReadAsync()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            const string withText = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
            // Deliberately unformatted so the formatter's output differs from disk and the write reaches the guard.
            const string externalText = "namespace T;\r\npublic class A{public int X()=>3;}\r\n";
            File.WriteAllText(file, withText);
            using var manager = NewManager(file, withText);
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), withText);
            File.WriteAllText(file, externalText);
            var engine = Support.Advanced.TestEnginesAdvanced.CodeAugmentEngine(manager);

            var result = await engine.FormatDocumentSafeAsync(new FilePathWrapper(file), preview: false);

            Assert.That(result.IsError, Is.True, "a stale target must be refused");
            Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.StaleRead), result.Error);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(externalText), "the externally written disk text must be left untouched");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
