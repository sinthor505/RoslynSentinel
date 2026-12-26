// Exception shapes of WholeFileWriteService (commit e30ace662): each refusal the service throws is a typed SentinelException
// (or EditRefusedException) carrying its ErrorCode and typed facts. One test per shape, asserting only the exception type,
// the ErrorCode and the typed fields (Facts, Offenders, StructuredDetail); no message text. The service is called directly,
// so the exception is not turned into ErrorData. The in-memory cases use InMemoryWorkspace; the DeleteFile and MoveFile cases
// need real files on disk (candidate filter, solution-loaded checks), so they use a temp directory as DeleteFileMissTests does.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WholeFileWriteTools")]
public class WholeFileWriteExceptionShapeTests
{
    private const string TargetRelativePath = "ContosoOrders.Core/Order.cs";

    private const string ValidSource = "namespace ContosoOrders.Core;\r\n\r\npublic class Order\r\n{\r\n    public int Id { get; set; }\r\n}\r\n";

    private const string DiskSource = "namespace T;\r\npublic class OrderService\r\n{\r\n}\r\n";

    private string _dir = "";

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "WholeFileWriteExceptionShape", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    // A solution whose one document is a real file in the temp directory, so the candidate filter (File.Exists) and the
    // solution-loaded checks both see it.
    private FakeWorkspaceManager NewManagerWithDocument(string file)
    {
        File.WriteAllText(file, DiskSource);
        var project = new AdhocWorkspace().AddProject("WholeFileWriteExceptionShape", LanguageNames.CSharp);
        var solution = project.AddDocument(Path.GetFileName(file), SourceText.From(DiskSource), filePath: file).Project.Solution;
        var manager = FakeWorkspaceManager.ReadWrite();
        manager.SetTestSolution(solution);
        return manager;
    }

    [Test]
    public async Task DeleteFile_MissingPathWithOneSimilarFile_ThrowsNotFoundWithTheCandidateAsRetryHint()
    {
        var file = Path.Combine(_dir, "OrderService.cs");
        using var manager = NewManagerWithDocument(file);
        var service = Support.Basic.TestTools.WholeFileWriteService(manager);
        var requested = Path.Combine(_dir, "OrderServise.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await service.DeleteFileTool(reason: "test message", filePath: requested));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.File));
        var retries = ex.Facts.OfType<RetryInputsHint>().ToList();
        Assert.That(retries, Has.Count.LessThanOrEqualTo(3));
        Assert.That(retries.Select(r => r.Set["filePath"]).ToList(), Is.EqualTo(new[] { file }));
        Assert.That(manager.Files.FileExists(file), Is.True, "A refused DeleteFile must delete nothing.");
    }

    [Test]
    public async Task MoveFile_EmptyMoveList_ThrowsInvalidArgument()
    {
        using var manager = FakeWorkspaceManager.ReadWrite();
        var service = Support.Basic.TestTools.WholeFileWriteService(manager);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await service.MoveFileTool(reason: "test message", moves: [], namespaceHandling: MoveFileNamespaceHandling.keep));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task MoveFile_NoSolutionLoaded_ThrowsSolutionNotLoadedWithTheNotLoadedFact()
    {
        using var manager = FakeWorkspaceManager.ReadWrite();
        var service = Support.Basic.TestTools.WholeFileWriteService(manager);
        var moves = new List<FileMovePair> { new() { SourcePath = "Foo.cs", DestinationPath = "Bar.cs" } };

        var ex = await Assert.ThrowsAsync<SolutionNotLoadedException>(async () => await service.MoveFileTool(reason: "test message", moves: moves, namespaceHandling: MoveFileNamespaceHandling.keep));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
        Assert.That(ex.Facts, Does.Contain(new SolutionNotLoadedHint(SolutionNotLoadedHintKey.NotLoaded)));
    }

    [Test]
    public async Task MoveFile_MissingSource_ThrowsMoveSetRefusedWithTheMissingOffenderAndTargetHint()
    {
        var file = Path.Combine(_dir, "OrderService.cs");
        using var manager = NewManagerWithDocument(file);
        var service = Support.Basic.TestTools.WholeFileWriteService(manager);
        var missing = Path.Combine(_dir, "Missing.cs");
        var destination = Path.Combine(_dir, "Moved.cs");
        var moves = new List<FileMovePair> { new() { SourcePath = missing, DestinationPath = destination } };

        var ex = await Assert.ThrowsAsync<MoveSetRefusedException>(async () => await service.MoveFileTool(reason: "test message", moves: moves, namespaceHandling: MoveFileNamespaceHandling.keep));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Offenders.Select(o => (o.Path, o.Reason)).ToList(), Is.EqualTo(new[] { (missing, MoveOffenderReason.Missing) }));
        var hints = ex.Facts.OfType<TargetNotFoundHint>().ToList();
        Assert.That(hints.Select(h => (h.Key, h.MissingTargetKind, h.MissingTargetName)).ToList(), Is.EqualTo(new[] { (TargetNotFoundHintKey.File, MissingTargetKinds.File, missing) }));
        Assert.That(manager.Files.FileExists(file), Is.True);
        Assert.That(manager.Files.FileExists(destination), Is.False, "A refused MoveFile must move nothing.");
    }

    [Test]
    public async Task ApplyUnifiedDiff_DocumentNotInSolution_ThrowsNotFoundOfKindFile()
    {
        using var workspace = InMemoryWorkspace.Create((TargetRelativePath, ValidSource));
        var service = Support.Basic.TestTools.WholeFileWriteService(workspace.Manager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await service.ApplyUnifiedDiffTool(
            reason: "test message", action: ProposedChangeAction.apply, filePath: workspace.PathOf("ContosoOrders.Core/Missing.cs"), unifiedDiff: "@@ -1 +1 @@\n-a\n+b\n"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.File));
        Assert.That(workspace.ReadText(TargetRelativePath), Is.EqualTo(ValidSource));
    }

    [Test]
    public async Task ApplyUnifiedDiff_DiffRemovesEveryType_ThrowsTargetIneligibleWithNoTypeLeftHint()
    {
        using var workspace = InMemoryWorkspace.Create((TargetRelativePath, ValidSource));
        var service = Support.Basic.TestTools.WholeFileWriteService(workspace.Manager);
        const string removeType = "--- ContosoOrders.Core/Order.cs\n+++ ContosoOrders.Core/Order.cs\n@@ -1,6 +1,2 @@\n namespace ContosoOrders.Core;\n \n-public class Order\n-{\n-    public int Id { get; set; }\n-}\n";

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await service.ApplyUnifiedDiffTool(
            reason: "test message", action: ProposedChangeAction.apply, filePath: workspace.PathOf(TargetRelativePath), unifiedDiff: removeType));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var hints = ex.Facts.OfType<NoTypeLeftHint>().ToList();
        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].TypeNames, Is.EqualTo(new[] { "Order" }));
        Assert.That(workspace.ReadText(TargetRelativePath), Is.EqualTo(ValidSource));
    }

    [Test]
    public async Task ApplyUnifiedDiff_ValidateNonCompilingChange_ThrowsEditRefusedValidationFailedWithDiagnostics()
    {
        using var workspace = InMemoryWorkspace.Create((TargetRelativePath, ValidSource));
        var service = Support.Basic.TestTools.WholeFileWriteService(workspace.Manager);
        const string brokenDiff = "--- ContosoOrders.Core/Order.cs\n+++ ContosoOrders.Core/Order.cs\n@@ -1,6 +1,6 @@\n namespace ContosoOrders.Core;\n \n public class Order\n {\n-    public int Id { get; set; }\n+    public int Broken = ;\n }\n";

        var ex = await Assert.ThrowsAsync<EditRefusedException>(async () => await service.ApplyUnifiedDiffTool(
            reason: "test message", action: ProposedChangeAction.validate, filePath: workspace.PathOf(TargetRelativePath), unifiedDiff: brokenDiff));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(ex.StructuredDetail, Is.Not.Null.And.Not.Empty);
    }
}
