using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

// MoveFile (WholeFileWriteTools.MoveFileTool), slice 11-1 (namespaceHandling keep): the move runs through ValidateAndApplyAsync as one
// change {destination: text} + deletePaths [source], so it is compile-gated, undoable and recorded in one operation blob. Refusals are
// facts-only and leave every file as it was (those run on SeededContosoOrders). The moves run on a real PersistentWorkspaceManager over a TestSolutionFixture copy of ContosoOrders
// (two projects: ContosoOrders.Core and ContosoOrders.Tests). Byte identity (BOM, LF-only, mixed EOL) is covered by the *_KeepsTheBytesExact tests (slice 11-3, the chokepoint's verbatim parameter).
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WholeFileWriteTools")]
public sealed class MoveFileTests
{
    private const string CoreFolder = "ContosoOrders.Core";
    private const string TestsFolder = "ContosoOrders.Tests";

    private static async Task<PersistentWorkspaceManager> LoadAsync(TestSolutionFixture fixture, params (string RelativePath, string Content)[] seeds)
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        foreach (var (relativePath, content) in seeds)
        {
            await fixture.AddFileToSolution(manager, relativePath, content, reloadSolution: false);
        }
        await manager.LoadSolutionAsync(fixture.SolutionPath, null, TestSolutionFixture.LoadTimeout);
        await RecordedRestore.ForAsync(fixture.SolutionPath);
        return manager;
    }

    private static WholeFileWriteService BuildTools(IWorkspaceManager manager, WorkspaceServiceSet workspaceTools)
    {
        var diffEngine = Support.Basic.TestEngines.DiffEngine();
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(manager, diffEngine, NullLogger<ValidationEngine>.Instance);
        return Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer(manager), manager, validationEngine, diffEngine, NullLogger<WholeFileWriteService>.Instance, Support.Basic.TestEngines.SymbolNavigationEngine(manager, NullLogger<SymbolNavigationEngine>.Instance));
    }

    private static WholeFileWriteService BuildTools(IWorkspaceManager manager) => BuildTools(manager,RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager));

    private static Task<NamespaceChangeView> MoveAsync(WholeFileWriteService tools, string source, string destination, MoveFileNamespaceHandling handling) =>
        tools.MoveFileTool(reason: "test message", moves: [new FileMovePair { SourcePath = source, DestinationPath = destination }], namespaceHandling: handling);

    private static string PathIn(TestSolutionFixture fixture, params string[] segments) =>
        Path.Combine(new[] { fixture.SolutionDirectory }.Concat(segments).ToArray());

    private static void AssertRefused(ResultError error, string expectedCode, params string[] expectedFragments)
    {
        Assert.That(error.ErrorCode, Is.EqualTo(expectedCode));
        foreach (var fragment in expectedFragments)
        {
            Assert.That(error.Message, Does.Contain(fragment));
        }

        // Facts and options only: no policy words (CLAUDE.md, tool error text).
        Assert.That(error.Message, Does.Not.Contain("MUST"));
        Assert.That(error.Message, Does.Not.Contain("stop").IgnoreCase);
        Assert.That(error.Message, Does.Not.Contain("do not").IgnoreCase);
    }

    [Test]
    public async Task MoveFile_CsFileInProject_MovesTheTextAndPassesTheCompileGateAsync()
    {
        using var fixture = new TestSolutionFixture();
        const string text = "namespace ContosoOrders.Core;\r\n\r\npublic class Movable\r\n{\r\n}\r\n";
        using var manager = await LoadAsync(fixture, (Path.Combine(CoreFolder, "Movable.cs"), text));
        var tools = BuildTools(manager);
        var source = PathIn(fixture, CoreFolder, "Movable.cs");
        var destination = PathIn(fixture, CoreFolder, "Sub", "Movable.cs");

        var result = await MoveAsync(tools, source, destination, MoveFileNamespaceHandling.keep);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(File.Exists(source), Is.False, "The source is gone.");
        Assert.That(File.ReadAllText(destination), Is.EqualTo(text), "The destination holds the same text.");
        var summary = result;
        Assert.That(summary.Status, Is.EqualTo("applied"));
        Assert.That(summary.ChangeId, Is.Not.Null.And.Not.Empty);
        Assert.That(summary.Description, Does.Contain("Moved"));
        Assert.That(summary.Description, Does.Contain(CoreFolder), "The project is named.");
        // The destination folder (Sub) makes the folder-derived namespace ContosoOrders.Core.Sub, which differs from the declared one.
        Assert.That(summary.Description, Does.Contain("The namespace 'ContosoOrders.Core' was kept"));
        Assert.That(summary.Facts, Does.Contain(new UndoChangeHint(summary.ChangeId!)), "The undo hint is carried.");
        Assert.That(summary.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>().Select(h => h.FilePath), Does.Not.Contain(source), "No read hint names the moved-away path.");
        var findingReads = (summary.OtherData ?? []).Select(f => f.Fact).OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>();
        Assert.That(findingReads.Select(h => h.FilePath), Does.Not.Contain(source), "No finding reads the moved-away path.");
    }

    [Test]
    public async Task MoveFile_CsFileWhoseNamespaceMatchesTheDestinationFolder_SaysNothingAboutTheNamespaceAsync()
    {
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/Renamed.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class Renamed\r\n{\r\n}\r\n"));
        var tools = BuildTools(seeded.Manager);

        var result = await MoveAsync(tools, seeded.PathOf("ContosoOrders.Core/Renamed.cs"), seeded.PathOf("ContosoOrders.Core/RenamedAgain.cs"), MoveFileNamespaceHandling.keep);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result.Status, Is.EqualTo("applied"));
        Assert.That(result.Description, Does.Not.Contain("was kept"));
    }

    [Test]
    public async Task MoveFile_CsFileAcrossProjects_MovesItAndNamesBothProjectsAsync()
    {
        // Untested at write time (the slice was built without running tests): the Tests project has no restore assets in this fixture,
        // so the compile gate must tolerate its pre-existing errors.
        using var fixture = new TestSolutionFixture();
        const string text = "namespace ContosoOrders.Core;\r\n\r\npublic class CrossMover\r\n{\r\n}\r\n";
        using var manager = await LoadAsync(fixture, (Path.Combine(CoreFolder, "CrossMover.cs"), text));
        var tools = BuildTools(manager);
        var source = PathIn(fixture, CoreFolder, "CrossMover.cs");
        var destination = PathIn(fixture, TestsFolder, "CrossMover.cs");

        var result = await MoveAsync(tools, source, destination, MoveFileNamespaceHandling.keep);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(File.Exists(source), Is.False);
        Assert.That(File.ReadAllText(destination), Is.EqualTo(text));
        Assert.That(result.Description, Does.Contain($"project '{CoreFolder}'"));
        Assert.That(result.Description, Does.Contain($"project '{TestsFolder}'"));
        Assert.That(result.Description, Does.Contain("was kept"));
    }

    [Test]
    public async Task MoveFile_NonCsFile_MovesItAndCreatesTheDestinationFolderAsync()
    {
        using var fixture = new TestSolutionFixture();
        const string text = "# Note\r\n\r\nSome text.\r\n";
        using var manager = await LoadAsync(fixture, (Path.Combine("docs", "Note.md"), text));
        var tools = BuildTools(manager);
        var source = PathIn(fixture, "docs", "Note.md");
        var destination = PathIn(fixture, "docs", "archive", "Note.md");

        var result = await MoveAsync(tools, source, destination, MoveFileNamespaceHandling.keep);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(File.Exists(source), Is.False);
        Assert.That(File.ReadAllText(destination), Is.EqualTo(text));
        Assert.That(result.Description, Does.Not.Contain("was kept"), "The namespace fact is for .cs files only.");
    }

    // Seeds the file with exactly `text` (a leading U+FEFF is written as the UTF-8 BOM), records its bytes, moves it and asserts the destination bytes
    // are identical and the source is gone: MoveFile writes through the chokepoint with verbatim, so no EOL or BOM normalization applies.
    private static async Task AssertMoveKeepsBytesAsync(string relativeSource, string relativeDestination, string text)
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture, (relativeSource, text));
        var tools = BuildTools(manager);
        var source = Path.Combine(fixture.SolutionDirectory, relativeSource);
        var destination = Path.Combine(fixture.SolutionDirectory, relativeDestination);
        var originalBytes = File.ReadAllBytes(source);

        var result = await MoveAsync(tools, source, destination, MoveFileNamespaceHandling.keep);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(File.Exists(source), Is.False, "The source is gone.");
        Assert.That(File.ReadAllBytes(destination), Is.EqualTo(originalBytes), "The destination holds the original bytes exactly.");
    }

    [Test]
    public async Task MoveFile_CsFileWithBomAndCrlf_KeepsTheBytesExactAsync()
    {
        const string text = "﻿namespace ContosoOrders.Core;\r\n\r\npublic class BomMover\r\n{\r\n}\r\n";

        await AssertMoveKeepsBytesAsync(Path.Combine(CoreFolder, "BomMover.cs"), Path.Combine(CoreFolder, "Sub", "BomMover.cs"), text);
    }

    [Test]
    public async Task MoveFile_CsFileWithLfOnly_KeepsTheBytesExactAsync()
    {
        const string text = "namespace ContosoOrders.Core;\n\npublic class LfMover\n{\n}\n";

        await AssertMoveKeepsBytesAsync(Path.Combine(CoreFolder, "LfMover.cs"), Path.Combine(CoreFolder, "Sub", "LfMover.cs"), text);
    }

    [Test]
    public async Task MoveFile_TextFileWithMixedEol_KeepsTheBytesExactAsync()
    {
        const string text = "first\r\nsecond\nthird\r\nfourth\n";

        await AssertMoveKeepsBytesAsync(Path.Combine("docs", "mixed.txt"), Path.Combine("docs", "archive", "mixed.txt"), text);
    }

    [Test]
    public async Task MoveFile_Apply_WritesOneOperationBlobNamingBothPathsAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture, (Path.Combine(CoreFolder, "BlobFrom.cs"), "namespace ContosoOrders.Core;\r\n\r\npublic class Payload\r\n{\r\n}\r\n"));
        var tools = BuildTools(manager);

        var result = await MoveAsync(tools, PathIn(fixture, CoreFolder, "BlobFrom.cs"), PathIn(fixture, CoreFolder, "Moved", "BlobTo.cs"), MoveFileNamespaceHandling.keep);

        Assert.That(ServiceError.IsError(result), Is.False);
        var changeId = result.ChangeId;
        Assert.That(changeId, Is.Not.Null.And.Not.Empty);
        var blobPath = OperationBlobWriter.FindBlobPath(changeId!, fixture.SolutionDirectory);
        Assert.That(blobPath, Is.Not.Null);
        var blob = File.ReadAllText(blobPath!);
        Assert.That(blob, Does.Contain("BlobFrom.cs"), "The deleted source is in the blob.");
        Assert.That(blob, Does.Contain("BlobTo.cs"), "The written destination is in the blob.");
    }

    [Test]
    public async Task MoveFile_ThenUndoChange_RestoresTheSourceAndRemovesTheDestinationAsync()
    {
        // Untested at write time (the slice was built without running tests): relies on UndoChange deleting a file the change created.
        using var fixture = new TestSolutionFixture();
        const string text = "namespace ContosoOrders.Core;\r\n\r\npublic class Undoable\r\n{\r\n}\r\n";
        using var manager = await LoadAsync(fixture, (Path.Combine(CoreFolder, "UndoFrom.cs"), text));
        var workspaceTools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
        var tools = BuildTools(manager, workspaceTools);
        var source = PathIn(fixture, CoreFolder, "UndoFrom.cs");
        var destination = PathIn(fixture, CoreFolder, "UndoTo.cs");
        var moved = await MoveAsync(tools, source, destination, MoveFileNamespaceHandling.keep);
        Assert.That(ServiceError.IsError(moved), Is.False);

        var undone = await workspaceTools.WorkspaceFileEdit.UndoChange(reason: "test message", changeId: moved.ChangeId!);

        Assert.That(ServiceError.IsError(undone), Is.False);
        Assert.That(File.ReadAllText(source), Is.EqualTo(text));
        Assert.That(File.Exists(destination), Is.False);
    }

    [Test]
    public async Task MoveFile_Keep_StoresTheTextOnceInTheBlob_AndUndoChangeRestoresTheSourceAsync()
    {
        // A keep move's destination carries the source's text by reference: the blob stores the text once
        // (on the deleted source) and the destination names that source in AfterSourceFromFilePath.
        using var fixture = new TestSolutionFixture();
        const string text = "namespace ContosoOrders.Core;\r\n\r\n// STORED_ONCE_MARKER\r\npublic class StoredOnce\r\n{\r\n}\r\n";
        using var manager = await LoadAsync(fixture, (Path.Combine(CoreFolder, "StoredFrom.cs"), text));
        var workspaceTools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
        var tools = BuildTools(manager, workspaceTools);
        var source = PathIn(fixture, CoreFolder, "StoredFrom.cs");
        var destination = PathIn(fixture, CoreFolder, "Moved", "StoredTo.cs");

        var moved = await MoveAsync(tools, source, destination, MoveFileNamespaceHandling.keep);

        Assert.That(ServiceError.IsError(moved), Is.False);
        var changeId = moved.ChangeId!;
        var blobPath = OperationBlobWriter.FindBlobPath(changeId, fixture.SolutionDirectory);
        Assert.That(blobPath, Is.Not.Null);
        var blobText = File.ReadAllText(blobPath!);
        Assert.That(blobText.Split("STORED_ONCE_MARKER").Length - 1, Is.EqualTo(1), "the moved text must be stored exactly once");
        using var doc = System.Text.Json.JsonDocument.Parse(blobText);
        var items = doc.RootElement.GetProperty("items").EnumerateArray()
            .Select(e => System.Text.Json.JsonSerializer.Deserialize<OperationItemRecord>(e.GetRawText())!)
            .ToList();
        var destinationItem = items.Single(i =>
            string.Equals(Path.GetFullPath(i.FilePath!), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase));
        Assert.That(destinationItem.AfterSourceFromFilePath, Is.Not.Null);
        Assert.That(Path.GetFullPath(destinationItem.AfterSourceFromFilePath!), Is.EqualTo(Path.GetFullPath(source)).IgnoreCase);

        var undone = await workspaceTools.WorkspaceFileEdit.UndoChange(reason: "test message", changeId: changeId);

        Assert.That(ServiceError.IsError(undone), Is.False);
        Assert.That(File.ReadAllText(source), Is.EqualTo(text));
        Assert.That(File.Exists(destination), Is.False);
    }

    [Test]
    public async Task MoveFile_MissingSource_FailsWithNotFoundAsync()
    {
        using var seeded = SeededContosoOrders.Create();
        var source = seeded.PathOf("ContosoOrders.Core/Nothing.cs");
        var destination = seeded.PathOf("ContosoOrders.Core/Elsewhere.cs");

        var result = await ServiceError.ExpectAsync(() => MoveAsync(BuildTools(seeded.Manager), source, destination, MoveFileNamespaceHandling.keep));

        AssertRefused(result, FailureCode.NotFound, "does not exist on disk", source);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task MoveFile_DirectorySource_MovesItsContentsWithSubfoldersAsync()
    {
        // D2: a pair may name a folder; its contents land at the destination path with subfolders kept.
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadAsync(fixture, (Path.Combine("docs", "FolderSource", "One.md"), "# One\r\n"), (Path.Combine("docs", "FolderSource", "Nested", "Two.md"), "# Two\r\n"));
        var source = PathIn(fixture, "docs", "FolderSource");
        var destination = PathIn(fixture, "docs", "FolderDest");

        var result = await MoveAsync(BuildTools(manager), source, destination, MoveFileNamespaceHandling.keep);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(destination, "One.md")), Is.EqualTo("# One\r\n"));
        Assert.That(File.ReadAllText(Path.Combine(destination, "Nested", "Two.md")), Is.EqualTo("# Two\r\n"));
        Assert.That(File.Exists(Path.Combine(source, "One.md")), Is.False, "The source files are gone.");
        Assert.That(File.Exists(Path.Combine(source, "Nested", "Two.md")), Is.False, "The source files are gone.");
        Assert.That(result.AffectedFiles, Has.Count.EqualTo(4), "Both paths of each of the two moved files are listed.");
    }

    [Test]
    public async Task MoveFile_BinarySource_FailsAndMovesNothingAsync()
    {
        using var seeded = SeededContosoOrders.Create();
        var source = seeded.PathOf("data.bin");
        var destination = seeded.PathOf("moved.bin");
        File.WriteAllBytes(source, [0x50, 0x4B, 0x00, 0x00, 0x01, 0x02]);

        var result = await ServiceError.ExpectAsync(() => MoveAsync(BuildTools(seeded.Manager), source, destination, MoveFileNamespaceHandling.keep));

        AssertRefused(result, FailureCode.TargetIneligible, "NUL byte", "binary");
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task MoveFile_DestinationExists_FailsAndKeepsBothFilesAsync()
    {
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/Mover.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class Mover\r\n{\r\n}\r\n"), ("ContosoOrders.Core/Occupied.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class Occupied\r\n{\r\n}\r\n"));
        var source = seeded.PathOf("ContosoOrders.Core/Mover.cs");
        var destination = seeded.PathOf("ContosoOrders.Core/Occupied.cs");

        var result = await ServiceError.ExpectAsync(() => MoveAsync(BuildTools(seeded.Manager), source, destination, MoveFileNamespaceHandling.keep));

        AssertRefused(result, FailureCode.InvalidArgument, "already exists as a file", destination);
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task MoveFile_DestinationIsAnExistingDirectory_FailsAsync()
    {
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/Mover.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class Mover\r\n{\r\n}\r\n"));
        var source = seeded.PathOf("ContosoOrders.Core/Mover.cs");
        var destination = seeded.PathOf(TestsFolder);

        var result = await ServiceError.ExpectAsync(() => MoveAsync(BuildTools(seeded.Manager), source, destination, MoveFileNamespaceHandling.keep));

        AssertRefused(result, FailureCode.InvalidArgument, "already exists as a directory");
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [Test]
    public async Task MoveFile_SourceEqualsDestination_FailsAsync()
    {
        using var seeded = SeededContosoOrders.Create(("ContosoOrders.Core/Same.cs", "namespace ContosoOrders.Core;\r\n\r\npublic class Same\r\n{\r\n}\r\n"));
        var source = seeded.PathOf("ContosoOrders.Core/Same.cs");

        var result = await ServiceError.ExpectAsync(() => MoveAsync(BuildTools(seeded.Manager), source, source, MoveFileNamespaceHandling.keep));

        AssertRefused(result, FailureCode.InvalidArgument, "resolve to the same path");
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    [TestCase(MoveFileNamespaceHandling.update)]
    [TestCase(MoveFileNamespaceHandling.copyAndObsolete)]
    public async Task MoveFile_NonCsFileWithANamespaceHandlingOtherThanKeep_FailsAsync(MoveFileNamespaceHandling handling)
    {
        using var seeded = SeededContosoOrders.Create(("docs/Readme.md", "# Readme\r\n"));
        var source = seeded.PathOf("docs/Readme.md");
        var destination = seeded.PathOf("docs/ReadmeMoved.md");

        var result = await ServiceError.ExpectAsync(() => MoveAsync(BuildTools(seeded.Manager), source, destination, handling));

        AssertRefused(result, FailureCode.InvalidArgument, "not a .cs file", "only 'keep'", handling.ToString());
        Assert.That(seeded.Manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
        if (handling == MoveFileNamespaceHandling.copyAndObsolete)
        {
            var retry = result.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
            Assert.That(retry.Set["namespaceHandling"], Is.EqualTo("keep"));
        }
    }
}
