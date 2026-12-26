// Punchlist 22: the text edit tools (ReplaceSnippet single/batch/validate, ReplaceRange) accept an existing plain-text file that lies
// under the solution root and that no project owns, and agree with DeleteFile about which files exist. Disk-backed (real file edits),
// so each test owns a TestSolutionFixture.

using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WorkspaceTools")] // sentinel:auto-category
public class ReplaceSnippetNonProjectFileTests
{
    private sealed record Harness(TestSolutionFixture Fixture, PersistentWorkspaceManager Manager, WorkspaceServiceSet Tools, WholeFileWriteService Writer) : IDisposable
    {
        public string NotesPath => Path.Combine(Fixture.SolutionDirectory, "notes.md");

        public void Dispose()
        {
            Manager.Dispose();
            Fixture.Dispose();
        }
    }

    private const string CodeText = "namespace Loose;\r\n\r\npublic class Orphan\r\n{\r\n    public int Value => 1;\r\n}\r\n";

    private static void WriteUnderRoot(TestSolutionFixture fixture, string relativePath, string content)
    {
        var path = Path.Combine(fixture.SolutionDirectory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static async Task<Harness> CreateHarnessAsync(string notesText, Action<TestSolutionFixture>? beforeLoad = null)
    {
        var fixture = new TestSolutionFixture();
        beforeLoad?.Invoke(fixture);
        var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        // 120 s load timeout: the 30 s default flakes under full/parallel runs (punchlist F1).
        await manager.LoadSolutionAsync(fixture.SolutionPath, null, TestSolutionFixture.LoadTimeout);
        var provider = TestTools.ToolContainer(manager);
        var tools = new RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet(WorkspaceHealthMisc: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceHealthMiscService>(provider), WorkspaceBuildTest: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.BuildTest.WorkspaceBuildTestService>(provider), WorkspaceFileEdit: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService>(provider), WorkspaceManagement: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceManagementService>(provider), WorkspaceReadNavigation: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.Navigation.WorkspaceReadNavigationService>(provider), Search: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.Navigation.SearchService>(provider));
        var writer = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(provider);
        var harness = new Harness(fixture, manager, tools, writer);
        await File.WriteAllTextAsync(harness.NotesPath, notesText);
        return harness;
    }

    [Test]
    public async Task ReplaceSnippet_MarkdownUnderRootOutsideEveryProject_AppliesAndCanBeUndoneAsync()
    {
        using var h = await CreateHarnessAsync("alpha\nbeta\ngamma\n");

        var result = await h.Tools.WorkspaceFileEdit.ReplaceSnippet(reason: "edit a non-project md", action: ProposedChangeAction.apply, filePath: h.NotesPath, oldContent: "beta", newContent: "BETA");

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(await File.ReadAllTextAsync(h.NotesPath), Does.Contain("BETA").And.Not.Contain("beta"));
        Assert.That(result.ChangeId, Is.Not.Null.And.Not.Empty, "the apply must write an operation blob so UndoChange works");

        var undo = await h.Tools.WorkspaceFileEdit.UndoChange(reason: "undo the non-project edit", changeId: result.ChangeId!);

        Assert.That(ServiceError.IsError(undo), Is.False);
        Assert.That(await File.ReadAllTextAsync(h.NotesPath), Does.Contain("beta"));
    }

    [Test]
    public async Task ReplaceSnippet_Validate_OnNonProjectMarkdown_WritesNothingAsync()
    {
        using var seeded = SeededContosoOrders.Create(("notes.md", "alpha\nbeta\ngamma\n"));

        var result = await RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(seeded.Manager).WorkspaceFileEdit.ReplaceSnippet(reason: "validate a non-project md edit", action: ProposedChangeAction.validate, filePath: seeded.PathOf("notes.md"), oldContent: "beta", newContent: "BETA");

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "validate applies nothing");
    }

    [Test]
    public async Task ReplaceSnippet_BatchEdits_OnNonProjectMarkdown_AppliesBothEditsAsync()
    {
        using var h = await CreateHarnessAsync("alpha\nbeta\ngamma\n");

        var result = await h.Tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "batch edit a non-project md",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = h.NotesPath, OldContent = "alpha", NewContent = "ALPHA" },
                new SnippetEdit { FilePath = h.NotesPath, OldContent = "gamma", NewContent = "GAMMA" },
            ]);

        Assert.That(ServiceError.IsError(result), Is.False);
        var text = await File.ReadAllTextAsync(h.NotesPath);
        Assert.That(text, Does.Contain("ALPHA").And.Contain("beta").And.Contain("GAMMA"));
    }

    [Test]
    public async Task ReplaceRange_OnNonProjectMarkdown_ReplacesTheRangeAsync()
    {
        using var h = await CreateHarnessAsync("alpha\nbeta\ngamma\ndelta\n");

        var result = await h.Tools.WorkspaceFileEdit.ReplaceRange(reason: "replace a range in a non-project md", filePath: h.NotesPath, firstLineText: "beta", lastLineText: "gamma", newContent: "MIDDLE");

        Assert.That(ServiceError.IsError(result), Is.False);
        var text = await File.ReadAllTextAsync(h.NotesPath);
        Assert.That(text, Does.Contain("alpha").And.Contain("MIDDLE").And.Contain("delta").And.Not.Contain("beta").And.Not.Contain("gamma"));
    }

    [Test]
    public async Task ReplaceSnippetAndDeleteFile_AgreeOnNonProjectMarkdownUnderRootAsync()
    {
        using var h = await CreateHarnessAsync("alpha\nbeta\n");

        var edit = await h.Tools.WorkspaceFileEdit.ReplaceSnippet(reason: "edit before delete", action: ProposedChangeAction.apply, filePath: h.NotesPath, oldContent: "beta", newContent: "BETA");
        var delete = await h.Writer.DeleteFileTool(reason: "delete the same non-project md", filePath: h.NotesPath);

        Assert.That(ServiceError.IsError(edit), Is.False);
        Assert.That(ServiceError.IsError(delete), Is.False);
        Assert.That(File.Exists(h.NotesPath), Is.False);
    }

    [Test]
    public async Task ReplaceSnippetAndDeleteFile_ExistingFileOutsideSolutionRoot_BothRefuseAsync()
    {
        using var seeded = SeededContosoOrders.Create(("notes.md", "alpha\n"));
        using var provider = TestTools.ToolContainer(seeded.Manager);
        var tools = new RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet(WorkspaceHealthMisc: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceHealthMiscService>(provider), WorkspaceBuildTest: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.BuildTest.WorkspaceBuildTestService>(provider), WorkspaceFileEdit: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService>(provider), WorkspaceManagement: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceManagementService>(provider), WorkspaceReadNavigation: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.Navigation.WorkspaceReadNavigationService>(provider), Search: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.Navigation.SearchService>(provider));
        var writer = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(provider);
        var outsideDir = Directory.CreateTempSubdirectory("rs-outside-root-");
        try
        {
            var outsidePath = Path.Combine(outsideDir.FullName, "outside.md");
            await File.WriteAllTextAsync(outsidePath, "alpha\nbeta\n");

            var edit = await ServiceError.ExpectAsync(() => tools.WorkspaceFileEdit.ReplaceSnippet(reason: "edit a file outside the root", action: ProposedChangeAction.apply, filePath: outsidePath, oldContent: "beta", newContent: "BETA"));

            Assert.That(edit.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(edit.Message, Does.Contain("outside the loaded solution"));
            Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero);

            // Both tools refuse and agree (owner ruling E1): DeleteFile uses the same NonProjectFile.Classify rule as the text edit tools.
            var delete = await ServiceError.ExpectAsync(() => writer.DeleteFileTool(reason: "delete a file outside the root", filePath: outsidePath));
            Assert.That(delete.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(delete.Message, Does.Contain("outside the loaded solution"));
            Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero);
            Assert.That(File.Exists(outsidePath), Is.True);
        }
        finally
        {
            outsideDir.Delete(recursive: true);
        }
    }

    private static bool IsNotCompileCheckedWarning(OtherDataItem item)
        => item.Source == UncheckedPathFindings.UncheckedFindingSource && item.Severity == FindingSeverity.Warning;

    [Test]
    public async Task ReplaceSnippet_CsOutsideEveryProject_AppliesAndWarnsNotCompileCheckedAsync()
    {
        using var h = await CreateHarnessAsync("notes\n", fixture => WriteUnderRoot(fixture, "loose/Orphan.cs", CodeText));
        var orphan = Path.Combine(h.Fixture.SolutionDirectory, "loose", "Orphan.cs");

        var validate = await h.Tools.WorkspaceFileEdit.ReplaceSnippet(reason: "validate an orphan cs edit", action: ProposedChangeAction.validate, filePath: orphan, oldContent: "=> 1", newContent: "=> 2");
        var apply = await h.Tools.WorkspaceFileEdit.ReplaceSnippet(reason: "edit an orphan cs file", action: ProposedChangeAction.apply, filePath: orphan, oldContent: "=> 1", newContent: "=> 2");

        Assert.That(ServiceError.IsError(validate), Is.False);
        Assert.That(validate.OtherData!.Count(IsNotCompileCheckedWarning), Is.EqualTo(1));
        Assert.That(ServiceError.IsError(apply), Is.False);
        Assert.That(apply.ReplacementResult!.OtherData!.Count(IsNotCompileCheckedWarning), Is.EqualTo(1));
        Assert.That(await File.ReadAllTextAsync(orphan), Does.Contain("=> 2"));
    }

    [Test]
    public async Task ReplaceRange_CsOutsideEveryProject_AppliesAndWarnsNotCompileCheckedAsync()
    {
        using var h = await CreateHarnessAsync("notes\n", fixture => WriteUnderRoot(fixture, "loose/Orphan.cs", CodeText));
        var orphan = Path.Combine(h.Fixture.SolutionDirectory, "loose", "Orphan.cs");

        var result = await h.Tools.WorkspaceFileEdit.ReplaceRange(reason: "replace a range in an orphan cs", filePath: orphan, firstLineText: "public int Value => 1;", lastLineText: "public int Value => 1;", newContent: "    public int Value => 2;");

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result.ReplacementResult!.OtherData!.Count(IsNotCompileCheckedWarning), Is.EqualTo(1));
        Assert.That(await File.ReadAllTextAsync(orphan), Does.Contain("=> 2"));
    }

    [Test]
    public async Task ReplaceSnippet_CsRemovedFromCompileInsideProjectFolder_IsRefusedAsync()
    {
        using var h = await CreateHarnessAsync("notes\n", fixture =>
        {
            var project = Path.Combine(fixture.SolutionDirectory, "ContosoOrders.Core", "ContosoOrders.Core.csproj");
            File.WriteAllText(project, File.ReadAllText(project).Replace("</Project>", "<ItemGroup><Compile Remove=\"Legacy/**\" /></ItemGroup></Project>"));
            WriteUnderRoot(fixture, "ContosoOrders.Core/Legacy/Excluded.cs", CodeText);
        });
        var excluded = Path.Combine(h.Fixture.SolutionDirectory, "ContosoOrders.Core", "Legacy", "Excluded.cs");

        var result = await ServiceError.ExpectAsync(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(reason: "edit an excluded cs file", action: ProposedChangeAction.apply, filePath: excluded, oldContent: "=> 1", newContent: "=> 2"));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(await File.ReadAllTextAsync(excluded), Is.EqualTo(CodeText));
    }

    [Test]
    public async Task ReplaceSnippet_CsOfProjectThatFailedToLoad_IsRefusedAsStaleAsync()
    {
        using var h = await CreateHarnessAsync("notes\n", fixture =>
        {
            WriteUnderRoot(fixture, "ContosoOrders.Tests/PartialLoadProbe.cs", CodeText);
            WriteUnderRoot(fixture, "ContosoOrders.Tests/ContosoOrders.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n");
        });
        var probe = Path.Combine(h.Fixture.SolutionDirectory, "ContosoOrders.Tests", "PartialLoadProbe.cs");
        Assert.That(h.Manager.LoadTracking.ReloadFailure, Is.Not.Null, "precondition: the broken project must record a load failure");

        var result = await ServiceError.ExpectAsync(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(reason: "edit a file of a failed project", action: ProposedChangeAction.apply, filePath: probe, oldContent: "=> 1", newContent: "=> 2"));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.WorkspaceStale));
        Assert.That(await File.ReadAllTextAsync(probe), Is.EqualTo(CodeText));
    }

    [Test]
    public async Task ReplaceSnippet_MissingMarkdownUnderRoot_KeepsNotFoundAndCreatesNothingAsync()
    {
        using var seeded = SeededContosoOrders.Create(("notes.md", "alpha\n"));
        var missing = seeded.PathOf("missing.md");

        var result = await ServiceError.ExpectAsync(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(seeded.Manager).WorkspaceFileEdit.ReplaceSnippet(reason: "edit a missing md", action: ProposedChangeAction.apply, filePath: missing, oldContent: "beta", newContent: "BETA"));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "nothing is created");
    }

    private static void AddAdditionalFile(TestSolutionFixture fixture, string fileName, string content)
    {
        var projectFolder = Path.Combine(fixture.SolutionDirectory, "ContosoOrders.Core");
        var project = Path.Combine(projectFolder, "ContosoOrders.Core.csproj");
        File.WriteAllText(project, File.ReadAllText(project).Replace("</Project>", $"<ItemGroup><Compile Remove=\"{fileName}\" /><AdditionalFiles Include=\"{fileName}\" /></ItemGroup></Project>"));
        File.WriteAllText(Path.Combine(projectFolder, fileName), content);
    }

    // The second edit of the same file proves the in-memory item was folded after the first write (else FoldPending).
    [TestCase(".editorconfig")]
    [TestCase("AdditionalFiles")]
    public async Task ReplaceSnippet_ProjectNonSourceItem_AppliesTwiceAsync(string kind)
    {
        var isEditorConfig = kind == ".editorconfig";
        using var h = await CreateHarnessAsync("notes\n", fixture =>
        {
            if (isEditorConfig)
            {
                WriteUnderRoot(fixture, ".editorconfig", "root = true\n# alpha\n");
            }
            else
            {
                AddAdditionalFile(fixture, "banned.txt", "# alpha\n");
            }
        });
        var path = isEditorConfig
            ? Path.Combine(h.Fixture.SolutionDirectory, ".editorconfig")
            : Path.Combine(h.Fixture.SolutionDirectory, "ContosoOrders.Core", "banned.txt");
        var solution = await h.Manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        Assert.That(solution.GetDocumentIdsWithFilePath(path), Is.Not.Empty, "precondition: a project lists the file");

        var first = await h.Tools.WorkspaceFileEdit.ReplaceSnippet(reason: "edit a project item", action: ProposedChangeAction.apply, filePath: path, oldContent: "# alpha", newContent: "# beta");
        var second = await h.Tools.WorkspaceFileEdit.ReplaceSnippet(reason: "edit the project item again", action: ProposedChangeAction.apply, filePath: path, oldContent: "# beta", newContent: "# gamma");

        Assert.That(ServiceError.IsError(first), Is.False);
        Assert.That(ServiceError.IsError(second), Is.False);
        Assert.That(await File.ReadAllTextAsync(path), Does.Contain("# gamma"));
    }

    [Test]
    public async Task ReplaceSnippet_CsListedOnlyAsAdditionalFile_IsRefusedAsync()
    {
        using var h = await CreateHarnessAsync("notes\n", fixture => AddAdditionalFile(fixture, "Template.cs", CodeText));
        var path = Path.Combine(h.Fixture.SolutionDirectory, "ContosoOrders.Core", "Template.cs");

        var result = await ServiceError.ExpectAsync(() => h.Tools.WorkspaceFileEdit.ReplaceSnippet(reason: "edit a cs additional file", action: ProposedChangeAction.apply, filePath: path, oldContent: "=> 1", newContent: "=> 2"));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(await File.ReadAllTextAsync(path), Is.EqualTo(CodeText));
    }
}
