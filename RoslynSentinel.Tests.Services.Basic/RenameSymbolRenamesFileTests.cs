using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Eval run 113 (Model_AppliesTenChainedRefactors T15): after RenameSymbol renamed class OrderPricingCalculator, the model read the
// new-stem file, which did not exist. RenameSymbol now moves the declaration file along when it renames a top-level type whose file
// stem equals the old type name, in the same apply as the symbol rename. Members, nested types and files with another stem stay put;
// a taken target name leaves the file alone and the response says why. Runs on FakeWorkspaceManager (a "file" is a document there);
// the Harness.OnDisk tests use a real PersistentWorkspaceManager with real files: the disk move itself, the stale-read guard and the
// committed edit effects, which only the real write chokepoint does.
[TestFixture]
// Not parallel: the move-record tests below read FileMoveMemory.Shared, which every LoadSolutionAsync in another fixture clears.
[NonParallelizable]
[Category("RefactoringSignatureTools")]
public class RenameSymbolRenamesFileTests
{
    private const string ProjectName = "RenameFile";

    private sealed class Harness : IDisposable
    {
        public string Dir { get; }

        public IWorkspaceManager Manager { get; }

        // The concrete types' CurrentSolution; the interface's is obsolete.
        private readonly Func<Solution> _currentSolution;

        // Only for a harness made with OnDisk.
        public PersistentWorkspaceManager RealManager => (PersistentWorkspaceManager)Manager;

        public RefactoringSignatureService Tools { get; }

        // In memory (FakeWorkspaceManager): no file is written, so a document's presence stands for the file's.
        public Harness(params (string Name, string Text)[] files)
            : this(false, true, files)
        {
        }

        // projectHasFolder false leaves the project without a .csproj path, so a moved file's new path maps to no project.
        public Harness(bool projectHasFolder, params (string Name, string Text)[] files)
            : this(false, projectHasFolder, files)
        {
        }

        // Real files and a real PersistentWorkspaceManager, for tests about disk moves, the stale-read guard and committed effects.
        public static Harness OnDisk(params (string Name, string Text)[] files) => new(true, true, files);

        private Harness(bool onDisk, bool projectHasFolder, (string Name, string Text)[] files)
        {
            Dir = Path.Combine(Path.GetTempPath(), "RenameFile", Guid.NewGuid().ToString("n"));
            var project = new AdhocWorkspace().AddProject(ProjectInfo.Create(
                ProjectId.CreateNewId(), VersionStamp.Create(), ProjectName, ProjectName, LanguageNames.CSharp,
                filePath: projectHasFolder ? Path.Combine(Dir, ProjectName + ".csproj") : null));
            // A framework reference keeps the candidate compile free of environment errors, as in StaleReadEngineToolsTests.
            var solution = project.WithMetadataReferences([MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]).Solution;
            foreach (var (name, text) in files)
            {
                var path = Path.Combine(Dir, name);
                if (onDisk)
                {
                    WriteDiskCopy(name, text);
                }

                solution = solution.GetProject(project.Id)!.AddDocument(name, SourceText.From(text), filePath: path).Project.Solution;
            }

            if (onDisk)
            {
                var real = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
                real.EolModeOverride = EolMode.Crlf;
                real.SetTestSolution(solution);
                Manager = real;
                _currentSolution = () => real.CurrentSolution!;
            }
            else
            {
                var fake = FakeWorkspaceManager.ReadWrite();
                fake.SetTestSolution(solution);
                Manager = fake;
                _currentSolution = () => fake.CurrentSolution!;
            }

            Tools = TestTools.RefactoringSignatureService(Manager);
        }

        public void WriteDiskCopy(string name, string text)
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(PathOf(name), text);
        }

        public async Task<string> TextOfAsync(string name) =>
            await Manager.ReadCommittedTextAsync(PathOf(name)) ?? throw new AssertionException($"'{name}' is not a document in the workspace.");

        public string PathOf(string name) => Path.Combine(Dir, name);

        public int WorkspaceDocumentCount(string name) =>
            _currentSolution().GetDocumentIdsWithFilePath(new FilePathWrapper(PathOf(name))).Length;

        public Task<SentinelCallToolResult<object>> RenameAsync(string docCommentId, string newName) =>
            TestCall.Run(() => Tools.RenameSymbol(reason: "test message", projectName: ProjectName, docCommentId: docCommentId, newName: newName));

        public void Dispose()
        {
            (Manager as IDisposable)?.Dispose();
            if (Directory.Exists(Dir))
            {
                Directory.Delete(Dir, recursive: true);
            }
        }
    }

    [SetUp]
    public void ResetIdentity() => OperationContext.Set(null);

    [TearDown]
    public void ClearIdentity() => OperationContext.Set(null);

    // The type's file cannot be moved when the validation compile could not place the new path in the project: the rename must still
    // apply and the response must say why the file stayed.
    [Test]
    public async Task RenameSymbol_NewPathMapsToNoProject_RenamesTheSymbolKeepsTheFileAndNotesWhyAsync()
    {
        using var h = new Harness(false, ("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n}\r\n"));

        var result = await h.RenameAsync("T:T.Calc", "StandardCalc");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var json = Json(result);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(h.WorkspaceDocumentCount("Calc.cs"), Is.EqualTo(1));
            Assert.That(h.WorkspaceDocumentCount("StandardCalc.cs"), Is.EqualTo(0));
            Assert.That(await h.TextOfAsync("Calc.cs"), Does.Contain("public class StandardCalc"));
            Assert.That(json.GetProperty("fileRenamed").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(json.GetProperty("fileRenameNote").GetString(), Does.Contain("not renamed").And.Contain("project"));
        }
    }

    // The old file is removed through deletePaths, so the stale-read guard must cover it: a file this agent read and that then changed
    // on disk must not be deleted by the rename.
    [Test]
    public async Task RenameSymbol_ObservedThenChangedFileThatWouldMove_RefusesWithStaleReadAndKeepsBothFilesAsync()
    {
        const string original = "namespace T;\r\npublic class Calc\r\n{\r\n    public int X() => 1;\r\n}\r\n";
        const string external = "namespace T;\r\npublic class Calc\r\n{\r\n    public int X() => 3;\r\n}\r\n";
        using var h = Harness.OnDisk(("Calc.cs", original));
        OperationContext.Set(new OperationContext("agentA", null, "RenameSymbol", null, long.MaxValue));
        h.RealManager.ObservedContent.RecordObserved(new FilePathWrapper(h.PathOf("Calc.cs")), original);
        File.WriteAllText(h.PathOf("Calc.cs"), external);

        var result = await h.RenameAsync("T:T.Calc", "StandardCalc");

        Assert.That(result.IsError, Is.True, "a stale file must not be deleted by the rename");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.StaleRead), result.ErrorData.Message);
            Assert.That(File.ReadAllText(h.PathOf("Calc.cs")), Is.EqualTo(external), "the externally written text survives");
            Assert.That(File.Exists(h.PathOf("StandardCalc.cs")), Is.False);
        }
    }

    private static JsonElement Json(SentinelCallToolResult<object> result) =>
        JsonSerializer.SerializeToElement(result.SuccessData, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Test]
    public async Task RenameSymbol_TypeInSameNamedFile_RenamesTheFileAndUpdatesReferencesAsync()
    {
        using var h = Harness.OnDisk(
            ("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n    public int X() => 1;\r\n}\r\n"),
            ("User.cs", "namespace T;\r\npublic class User\r\n{\r\n    public Calc Make() => new Calc();\r\n}\r\n"));

        var result = await h.RenameAsync("T:T.Calc", "StandardCalc");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message + "\n" + result.ErrorData?.Detail);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.Exists(h.PathOf("Calc.cs")), Is.False, "the old file must be gone on disk");
            Assert.That(File.Exists(h.PathOf("StandardCalc.cs")), Is.True, "the new file must exist on disk");
            Assert.That(File.ReadAllText(h.PathOf("StandardCalc.cs")), Does.Contain("public class StandardCalc"));
            Assert.That(h.WorkspaceDocumentCount("Calc.cs"), Is.EqualTo(0), "the old path must be gone from the workspace");
            Assert.That(h.WorkspaceDocumentCount("StandardCalc.cs"), Is.EqualTo(1), "the new path must be in the workspace");
            Assert.That(File.ReadAllText(h.PathOf("User.cs")), Does.Contain("public StandardCalc Make() => new StandardCalc();"), "references are updated");
            var fileRenamed = Json(result).GetProperty("fileRenamed");
            Assert.That(fileRenamed.GetProperty("from").GetString(), Does.EndWith("Calc.cs"));
            Assert.That(fileRenamed.GetProperty("to").GetString(), Does.EndWith("StandardCalc.cs"));
        }
    }

    [Test]
    public async Task RenameSymbol_TypeInFileWithDifferentStem_LeavesTheFileAloneAsync()
    {
        using var h = new Harness(("Misc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n    public int X() => 1;\r\n}\r\n"));

        var result = await h.RenameAsync("T:T.Calc", "StandardCalc");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(h.WorkspaceDocumentCount("Misc.cs"), Is.EqualTo(1));
            Assert.That(h.WorkspaceDocumentCount("StandardCalc.cs"), Is.EqualTo(0));
            Assert.That(await h.TextOfAsync("Misc.cs"), Does.Contain("public class StandardCalc"));
            Assert.That(Json(result).GetProperty("fileRenamed").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }
    }

    [Test]
    public async Task RenameSymbol_Member_LeavesTheFileAloneAsync()
    {
        using var h = new Harness(("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n    public int X() => 1;\r\n}\r\n"));

        var result = await h.RenameAsync("M:T.Calc.X", "Calc2");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(h.WorkspaceDocumentCount("Calc.cs"), Is.EqualTo(1));
            Assert.That(h.WorkspaceDocumentCount("Calc2.cs"), Is.EqualTo(0));
            Assert.That(await h.TextOfAsync("Calc.cs"), Does.Contain("public int Calc2()"));
            Assert.That(Json(result).GetProperty("fileRenamed").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }
    }

    // A mixed-EOL file on disk: the EOL pre-pass at the write chokepoint records a WriteChokepoint item (same recipe as
    // DeclarationModifierTests.ChokepointAndOwnItems_BothKept). The item must survive the RenameSymbol result onto OtherData.
    [Test]
    public async Task Rename_KeepsWriteItems()
    {
        using var h = Harness.OnDisk(("Calc.cs", "namespace T;\r\npublic class Calc\n{\r\n    public int X() => 1;\r\n}\r\n"));

        var result = await h.RenameAsync("M:T.Calc.X", "Calc2");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var sources = ((RenameSymbolView)result.SuccessData!).OtherData?.Select(item => item.Source).ToList() ?? [];
        Assert.That(sources, Does.Contain("WriteChokepoint"));
    }

    [Test]
    public async Task RenameSymbol_NestedTypeWithFileNamedAfterIt_LeavesTheFileAloneAsync()
    {
        using var h = new Harness(("Inner.cs", "namespace T;\r\npublic class Outer\r\n{\r\n    public class Inner\r\n    {\r\n    }\r\n}\r\n"));

        var result = await h.RenameAsync("T:T.Outer.Inner", "Core");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(h.WorkspaceDocumentCount("Inner.cs"), Is.EqualTo(1));
            Assert.That(h.WorkspaceDocumentCount("Core.cs"), Is.EqualTo(0));
            Assert.That(await h.TextOfAsync("Inner.cs"), Does.Contain("public class Core"));
        }
    }

    [Test]
    public async Task RenameSymbol_TargetFileAlreadyExists_RenamesTheSymbolKeepsTheFileAndNotesWhyAsync()
    {
        using var h = new Harness(
            ("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n}\r\n"),
            ("StandardCalc.cs", "namespace T;\r\npublic class Other\r\n{\r\n}\r\n"));
        // The taken-name check looks at the disk, so the target needs a real file there.
        h.WriteDiskCopy("StandardCalc.cs", "namespace T;\r\npublic class Other\r\n{\r\n}\r\n");

        var result = await h.RenameAsync("T:T.Calc", "StandardCalc");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var json = Json(result);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(h.WorkspaceDocumentCount("Calc.cs"), Is.EqualTo(1), "the file stays");
            Assert.That(await h.TextOfAsync("Calc.cs"), Does.Contain("public class StandardCalc"), "the symbol rename still applies");
            Assert.That(await h.TextOfAsync("StandardCalc.cs"), Does.Contain("public class Other"), "the existing file is not overwritten");
            Assert.That(json.GetProperty("fileRenamed").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(json.GetProperty("fileRenameNote").GetString(), Does.Contain("already exists").And.Contain("Calc.cs"));
            var sync = ((RenameSymbolView)result.SuccessData!).OtherData?.Select(item => item.Fact).OfType<TypeFileSyncHint>().ToList();
            Assert.That(sync, Is.EqualTo(new[] { new TypeFileSyncHint(new FilePathWrapper(h.PathOf("Calc.cs")).Absolute, "StandardCalc") }));
        }
    }

    [Test]
    public async Task RenameSymbol_GenericTypeInStemNamedFile_RenamesTheFileAsync()
    {
        using var h = new Harness(("Box.cs", "namespace T;\r\npublic class Box<TItem>\r\n{\r\n    public TItem? Value { get; set; }\r\n}\r\n"));

        var result = await h.RenameAsync("T:T.Box`1", "Crate");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(h.WorkspaceDocumentCount("Box.cs"), Is.EqualTo(0));
            Assert.That(h.WorkspaceDocumentCount("Crate.cs"), Is.EqualTo(1), "the new file name carries no arity suffix");
            Assert.That(await h.TextOfAsync("Crate.cs"), Does.Contain("public class Crate<TItem>"));
        }
    }

    [Test]
    public async Task RenameSymbol_PartialType_RenamesOnlyTheMatchingStemFileAsync()
    {
        using var h = new Harness(
            ("Foo.cs", "namespace T;\r\npublic partial class Foo\r\n{\r\n    public int A { get; set; }\r\n}\r\n"),
            ("Foo.Extra.cs", "namespace T;\r\npublic partial class Foo\r\n{\r\n    public int B { get; set; }\r\n}\r\n"));

        var result = await h.RenameAsync("T:T.Foo", "Bar");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(h.WorkspaceDocumentCount("Foo.cs"), Is.EqualTo(0));
            Assert.That(h.WorkspaceDocumentCount("Bar.cs"), Is.EqualTo(1));
            Assert.That(h.WorkspaceDocumentCount("Foo.Extra.cs"), Is.EqualTo(1), "a file whose stem differs stays");
            Assert.That(await h.TextOfAsync("Foo.Extra.cs"), Does.Contain("partial class Bar"));
        }
    }

    [Test]
    public async Task RenameSymbol_DryRun_ReportsTheFileRenameButWritesNothingAsync()
    {
        using var h = new Harness(("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n}\r\n"));

        var result = await TestCall.Run(() => h.Tools.RenameSymbol(reason: "test message", projectName: ProjectName, docCommentId: "T:T.Calc", newName: "StandardCalc", dryRun: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(h.WorkspaceDocumentCount("Calc.cs"), Is.EqualTo(1));
            Assert.That(h.WorkspaceDocumentCount("StandardCalc.cs"), Is.EqualTo(0));
            Assert.That(await h.TextOfAsync("Calc.cs"), Does.Contain("public class Calc"), "a dry run leaves the text alone");
            Assert.That(h.Manager.WorkspaceVersion, Is.EqualTo(0), "a dry run applies nothing");
            Assert.That(Json(result).GetProperty("fileRenamed").GetProperty("to").GetString(), Does.EndWith("StandardCalc.cs"));
        }
    }

    // Eval run 20261112-151531-550 T8-T12: after RenameSymbol moved the file the model read the OLD path and got the hedged text ("an earlier rename
    // or move has changed its name"), then needed two more calls to find the new path. The server remembers its own moves (FileMoveMemory) and names the new path.
    [Test]
    public async Task RenameSymbol_FileMoved_ReadFileOfTheOldPathNamesTheNewPathAndToolAsync()
    {
        using var h = new Harness(
            ("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n    public int X() => 1;\r\n}\r\n"),
            ("User.cs", "namespace T;\r\npublic class User\r\n{\r\n    public Calc Make() => new Calc();\r\n}\r\n"));
        var rename = await h.RenameAsync("T:T.Calc", "StandardCalc");
        Assert.That(rename.IsError, Is.False, rename.ErrorData?.Message);

        var read = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(h.Manager).WorkspaceFileEdit.ReadFile(reason: "test message", filePath: h.PathOf("Calc.cs")));

        Assert.That(read.IsError, Is.True);
        var message = read.ErrorData!.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("was moved to '").And.Contain("StandardCalc.cs' by an earlier RenameSymbol call in this session"));
            Assert.That(message, Does.Contain("(a rename of the type it declares). The file is now at '"));
            Assert.That(message, Does.Not.Contain("Use the new path"));
            Assert.That(read.ErrorData!.Facts, Does.Contain(new FileNotFoundHint(FileNotFoundHintKey.MovedByServer, h.PathOf("StandardCalc.cs"))), "the moved-to path travels as a MovedByServer fact");
            Assert.That(message, Does.Not.Contain("find its current path"), "the hedged wording must not appear when the new path is known");
            Assert.That(message, Does.Not.Contain("Did you mean"));
        }
    }

    [Test]
    public async Task RenameSymbol_FileMoved_CallSitesNameThePostMoveFileAsync()
    {
        using var h = new Harness(
            ("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n    public int X() => 1;\r\n}\r\n"),
            ("User.cs", "namespace T;\r\npublic class User\r\n{\r\n    public Calc Make() => new Calc();\r\n}\r\n"));

        var rename = await h.RenameAsync("T:T.Calc", "StandardCalc");

        Assert.That(rename.IsError, Is.False, rename.ErrorData?.Message);
        var files = Json(rename).GetProperty("callSites").EnumerateArray()
            .Select(group => Path.GetFileName(group.GetProperty("file").GetString()!))
            .ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(files, Does.Contain("StandardCalc.cs"), "the moved file is named by its new name");
            Assert.That(files, Does.Not.Contain("Calc.cs"), "the pre-move file name must not appear");
            Assert.That(files, Does.Contain("User.cs"), "an unmoved file keeps its name");
            Assert.That(rename.Hints?.Select(hint => hint.Kind), Does.Contain(ResponseHintKind.DoNotRepeat));
        }
    }

    // A later edit names the moved file by its new path, so the rewritten-line memory must be keyed by that path.
    [Test]
    public async Task RenameSymbol_FileMoved_RemembersRewrittenLinesUnderTheNewPathAsync()
    {
        using var h = new Harness(("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n}\r\n"));

        var rename = await h.RenameAsync("T:T.Calc", "StandardCalc");

        Assert.That(rename.IsError, Is.False, rename.ErrorData?.Message);
        var newText = await h.TextOfAsync("StandardCalc.cs");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(RewrittenLineMemory.Shared.Explain(h.PathOf("StandardCalc.cs"), "public class Calc", newText), Is.Not.Null);
            Assert.That(RewrittenLineMemory.Shared.Explain(h.PathOf("Calc.cs"), "public class Calc", newText), Is.Null);
        }
    }

    [Test]
    public async Task RenameSymbol_FileMoved_RecordsAFileMovedEffectAsync()
    {
        using var h = Harness.OnDisk(
            ("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n    public int X() => 1;\r\n}\r\n"),
            ("User.cs", "namespace T;\r\npublic class User\r\n{\r\n    public Calc Make() => new Calc();\r\n}\r\n"));
        OperationContext.Set(new OperationContext("agentA", null, "RenameSymbol", null, long.MaxValue));

        var rename = await h.RenameAsync("T:T.Calc", "StandardCalc");

        Assert.That(rename.IsError, Is.False, rename.ErrorData?.Message);
        var moved = h.RealManager.EditAttribution.EditEffects.Find("Calc").Where(e => e.Kind == EditEffectKind.FileMoved).ToList();
        Assert.That(moved, Has.Count.EqualTo(1), "one FileMoved effect for the one moved file");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(moved[0].SymbolDisplay, Does.EndWith("Calc.cs"), "the old file path");
            Assert.That(moved[0].NewFilePath, Does.EndWith("StandardCalc.cs"), "the new file path");
        }
    }

    [Test]
    public async Task RenameSymbol_DryRun_RecordsNoFileMovedEffectAsync()
    {
        // Real manager: the fake never commits edit effects, so "none recorded" could not fail there.
        using var h = Harness.OnDisk(("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n}\r\n"));
        OperationContext.Set(new OperationContext("agentA", null, "RenameSymbol", null, long.MaxValue));

        var result = await TestCall.Run(() => h.Tools.RenameSymbol(reason: "test message", projectName: ProjectName, docCommentId: "T:T.Calc", newName: "StandardCalc", dryRun: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(h.RealManager.EditAttribution.EditEffects.Find("Calc").Where(e => e.Kind == EditEffectKind.FileMoved), Is.Empty, "a dry run moves nothing, so it records no move");
    }

    [Test]
    public async Task RenameSymbol_DryRun_DoesNotRecordTheMoveAsync()
    {
        using var h = new Harness(("Calc.cs", "namespace T;\r\npublic class Calc\r\n{\r\n}\r\n"));

        var result = await TestCall.Run(() => h.Tools.RenameSymbol(reason: "test message", projectName: ProjectName, docCommentId: "T:T.Calc", newName: "StandardCalc", dryRun: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(FileMoveMemory.Shared.TryGetCurrentPath(h.PathOf("Calc.cs"), out _, out _), Is.False, "nothing was moved, so nothing is remembered");
    }
}
