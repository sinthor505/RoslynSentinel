// Exception shapes of WorkspaceFileEditService (commit a3ba79d0a), part 1: the ReadFile refusals (inverted range, showLineEndings
// with memberName), the CreateFile refusals (existing file, .cs without typeKind) and the UndoChange refusals (unknown changeId,
// no pre-image). Each refusal is a typed SentinelException carrying its ErrorCode and typed facts. One test per shape, asserting
// only the exception type, the ErrorCode and the typed fields (Facts, MissingTargetKind) and the files left unchanged; no message
// text. The service is called directly, so the exception is not turned into ErrorData. ReplaceSnippet and ReplaceRange (part 2) are at the end of the class.

using System.IO;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class WorkspaceFileEditExceptionShapeTests
{
    private const string OrderPath = "ContosoOrders.Core/Order.cs";

    private const string ValidSource = "namespace ContosoOrders.Core;\r\n\r\npublic class Order\r\n{\r\n    public int Id { get; set; }\r\n}\r\n";

    private const string FreshSource = "namespace ContosoOrders.Core;\r\n\r\npublic class Fresh\r\n{\r\n}\r\n";

    private const string RepeatedLineSource = "namespace ContosoOrders.Core;\r\n\r\npublic class Order\r\n{\r\n    public void First()\r\n    {\r\n        Helper();\r\n    }\r\n\r\n    public void Second()\r\n    {\r\n        Helper();\r\n    }\r\n}\r\n";

    private FakeWorkspaceManager _workspaceManager = null!;
    private ValidationEngine _validationEngine = null!;
    private string _dir = "";
    private string _orderFile = "";

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.Files.ReadThroughToDisk = true;
        _validationEngine = Support.Basic.TestEngines.ValidationEngine(_workspaceManager);
        _dir = Path.Combine(Path.GetTempPath(), "WorkspaceFileEditExceptionShape", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _workspaceManager.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    // A fake solution holding one real file (ContosoOrders.Core/Order.cs) in the temp directory. GetSolutionRoot falls back to
    // SolutionPath's directory, so the operation blobs written under _dir are the ones UndoChange looks for.
    private void LoadSolutionWithOrder(string source = ValidSource)
    {
        _orderFile = Path.GetFullPath(Path.Combine(_dir, OrderPath));
        Directory.CreateDirectory(Path.GetDirectoryName(_orderFile)!);
        File.WriteAllText(_orderFile, source);
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "WorkspaceFileEditExceptionShape",
            Path.Combine(Path.GetDirectoryName(_orderFile)!, "ContosoOrders.Core.csproj"),
            [(Path.GetFileName(_orderFile), source, _orderFile)]);
        _workspaceManager.SetTestSolution(solution);
        _workspaceManager.SolutionPath = Path.Combine(_dir, "WorkspaceFileEditExceptionShape.sln");
    }

    // The fake never writes to disk: an applied edit shows only in its solution, so "nothing was written" has to check both.
    private async Task AssertOrderUnchangedAsync(string expected, string because)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var documents = solution.Projects.SelectMany(p => p.Documents).ToList();

        Assert.That(documents.Select(d => d.FilePath), Is.EqualTo(new[] { _orderFile }), because);
        Assert.That((await documents[0].GetTextAsync()).ToString(), Is.EqualTo(expected), because);
        Assert.That(_workspaceManager.ReadStoredText(_orderFile), Is.EqualTo(expected), because);
    }

    // The fake implements neither IEditEffectIndexProvider nor IEditAttributionLedgerProvider. Every refusal in this file throws
    // before either provider is read (ReadFile, CreateFile, and UndoChange's blob checks), so both stay null.
    private WorkspaceFileEditService NewService(IServiceProvider provider) =>
        new(
            _workspaceManager,
            provider.GetRequiredService<WorkspaceReadNavigationService>(),
            NullLogger.Instance,
            _validationEngine,
            provider.GetRequiredService<SymbolNavigationEngine>());

    [Test]
    public async Task ReadFile_InvertedRangeWithLoadedSolution_ThrowsInvalidArgument()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await service.ReadFile(reason: "test message", filePath: _orderFile, startLine: 5, endLine: 2));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task ReadFile_InvertedRangeWithNoSolutionLoaded_ThrowsInvalidArgument()
    {
        var file = Path.Combine(_dir, "Order.cs");
        File.WriteAllText(file, ValidSource);
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await service.ReadFile(reason: "test message", filePath: file, startLine: 5, endLine: 2));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task ReadFile_ShowLineEndingsWithMemberName_ThrowsInvalidArgument()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await service.ReadFile(reason: "test message", filePath: _orderFile, memberName: "Id", showLineEndings: LineEndingDisplay.Summary));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task CreateFile_ExistingFile_ThrowsInvalidArgumentWithTheExistingFileEditHintAndWritesNothing()
    {
        LoadSolutionWithOrder();
        var existing = Path.GetFullPath(_orderFile);
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await service.CreateFile(reason: "test message", filePath: _orderFile, content: FreshSource));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Facts, Does.Contain(new ExistingFileEditHint(existing)));
        await AssertOrderUnchangedAsync(ValidSource, "A refused CreateFile must not overwrite the existing file.");
    }

    [Test]
    public async Task CreateFile_CsFileWithoutTypeKindOrContent_ThrowsInvalidArgumentAndWritesNothing()
    {
        LoadSolutionWithOrder();
        var target = Path.GetFullPath(Path.Combine(_dir, "ContosoOrders.Core", "Seedless.cs"));
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await service.CreateFile(reason: "test message", filePath: target));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(_workspaceManager.Files.FileExists(target), Is.False, "A refused CreateFile must create nothing.");
        await AssertOrderUnchangedAsync(ValidSource, "A refused CreateFile must create nothing.");
    }

    [Test]
    public async Task UndoChange_UnknownChangeId_ThrowsNotFoundOfKindOperation()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await service.UndoChange(reason: "test message", changeId: "deadbeef"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Operation));
    }

    [Test]
    public async Task UndoChange_BlobWithNoPreImage_ThrowsTargetIneligibleWithTheOperationDetailHint()
    {
        LoadSolutionWithOrder();
        const string changeId = "nopre001";
        var target = Path.GetFullPath(_orderFile);
        var blob = await OperationBlobWriter.WriteAsync(
            "ReplaceSnippet", changeId, [new OperationItemRecord { FilePath = target, Outcome = ItemRecordOutcome.Succeeded }], _dir);
        Assert.That(blob.Written, Is.True);
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await service.UndoChange(reason: "test message", changeId: changeId));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(ex.Facts, Does.Contain(new OperationDetailHint(changeId)));
        await AssertOrderUnchangedAsync(ValidSource, "A refused UndoChange must write nothing.");
    }

    // Part 2: the ReplaceSnippet batch aggregate, the ReplaceRange refusals and a compile-rejected single ReplaceSnippet. The batch
    // aggregate's code is derived from the per-item codes in ReplaceSnippetBatch: one code shared by every item stays, a mix of
    // NotFound and Ambiguous reports Ambiguous, and any item without a code makes it InvalidArgument.
    [Test]
    public async Task ReplaceSnippetBatch_EveryItemMissesItsSnippet_ThrowsNotFoundAndKeepsEachMissRow()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);
        var batch = new List<SnippetEdit>
        {
            new() { FilePath = _orderFile, OldContent = "NoSuchMemberOne", NewContent = "public int A;" },
            new() { FilePath = _orderFile, OldContent = "NoSuchMemberTwo", NewContent = "public int B;" },
        };

        var ex = await Assert.ThrowsAsync<EditRefusedException>(async () => await service.ReplaceSnippet(reason: "test message", action: ProposedChangeAction.apply, batchEdits: batch));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.StructuredDetail!.OfType<BatchSnippetMiss>().Select(miss => miss.BatchIndex), Is.EqualTo(new[] { 0, 1 }));
        await AssertOrderUnchangedAsync(ValidSource, "A refused batch must write nothing.");
    }

    [Test]
    public async Task ReplaceSnippetBatch_MissAndAmbiguousItems_ThrowsAmbiguousAndKeepsOnlyTheMissRow()
    {
        LoadSolutionWithOrder(RepeatedLineSource);
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);
        var batch = new List<SnippetEdit>
        {
            new() { FilePath = _orderFile, OldContent = "NoSuchCall();", NewContent = "Other();" },
            new() { FilePath = _orderFile, OldContent = "Helper();", NewContent = "Other();" },
        };

        var ex = await Assert.ThrowsAsync<EditRefusedException>(async () => await service.ReplaceSnippet(reason: "test message", action: ProposedChangeAction.apply, batchEdits: batch));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.StructuredDetail!.OfType<BatchSnippetMiss>().Select(miss => miss.BatchIndex), Is.EqualTo(new[] { 0 }));
        await AssertOrderUnchangedAsync(RepeatedLineSource, "A refused batch must write nothing.");
    }

    // The two items overlap, so the batch refuses with no per-item code: the aggregate's InvalidArgument fallback.
    [Test]
    public async Task ReplaceSnippetBatch_OverlappingItemsWithNoCode_ThrowsInvalidArgumentAndWritesNothing()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);
        var batch = new List<SnippetEdit>
        {
            new() { FilePath = _orderFile, OldContent = "public int Id { get; set; }", NewContent = "public int Id { get; set; } // a" },
            new() { FilePath = _orderFile, OldContent = "int Id", NewContent = "long Id" },
        };

        var ex = await Assert.ThrowsAsync<EditRefusedException>(async () => await service.ReplaceSnippet(reason: "test message", action: ProposedChangeAction.apply, batchEdits: batch));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        await AssertOrderUnchangedAsync(ValidSource, "A refused batch must write nothing.");
    }

    [Test]
    public async Task ReplaceRange_BlankFirstLineText_ThrowsInvalidArgumentAndWritesNothing()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await service.ReplaceRange(reason: "test message", filePath: _orderFile, firstLineText: "   ", lastLineText: "public int Id { get; set; }", newContent: "    public int Y;"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        await AssertOrderUnchangedAsync(ValidSource, "A refused ReplaceRange must write nothing.");
    }

    [Test]
    public async Task ReplaceRange_NullNewContent_ThrowsInvalidArgumentAndWritesNothing()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await service.ReplaceRange(reason: "test message", filePath: _orderFile, firstLineText: "public int Id { get; set; }", lastLineText: "public int Id { get; set; }", newContent: null!));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        await AssertOrderUnchangedAsync(ValidSource, "A refused ReplaceRange must write nothing.");
    }

    // Both anchors match once, but the last one sits above the first: the range would run upwards.
    [Test]
    public async Task ReplaceRange_LastAnchorAboveFirst_ThrowsInvalidArgumentAndWritesNothing()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await service.ReplaceRange(reason: "test message", filePath: _orderFile, firstLineText: "public int Id { get; set; }", lastLineText: "namespace ContosoOrders.Core;", newContent: "    public int Y;"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        await AssertOrderUnchangedAsync(ValidSource, "A refused ReplaceRange must write nothing.");
    }

    [Test]
    public async Task ReplaceRange_FirstAnchorMatchesNothing_ThrowsNotFoundOfKindSnippet()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await service.ReplaceRange(reason: "test message", filePath: _orderFile, firstLineText: "public int NoSuchProperty { get; set; }", lastLineText: "public int Id { get; set; }", newContent: "    public int Y;"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Snippet));
        await AssertOrderUnchangedAsync(ValidSource, "A refused ReplaceRange must write nothing.");
    }

    [Test]
    public async Task ReplaceRange_FirstAnchorMatchesTwice_ThrowsAmbiguousTarget()
    {
        LoadSolutionWithOrder(RepeatedLineSource);
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () => await service.ReplaceRange(reason: "test message", filePath: _orderFile, firstLineText: "Helper();", lastLineText: "Helper();", newContent: "        Other();"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        await AssertOrderUnchangedAsync(RepeatedLineSource, "A refused ReplaceRange must write nothing.");
    }

    // The new text drops the only type: the compile gate rejects it (CS0246 on the new member) and nothing is written.
    [Test]
    public async Task ReplaceSnippet_CompileRejected_ThrowsValidationFailedWithStructuredDetail()
    {
        LoadSolutionWithOrder();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var service = NewService(provider);

        var ex = await Assert.ThrowsAsync<EditRefusedException>(async () => await service.ReplaceSnippet(reason: "test message", action: ProposedChangeAction.apply, filePath: _orderFile, oldContent: "public int Id { get; set; }", newContent: "public int Id { get; set; } public UnknownType Extra { get; set; }"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        var detail = ex.StructuredDetail!.OfType<EditImpactDetail>().Single();
        Assert.That(detail.Diagnostics.Concat(detail.Verdicts.SelectMany(v => v.BrokenUses)).Select(d => d.Id).Distinct(), Is.EqualTo(new[] { "CS0246" }));
        await AssertOrderUnchangedAsync(ValidSource, "A compile-rejected ReplaceSnippet must write nothing.");
    }
}
