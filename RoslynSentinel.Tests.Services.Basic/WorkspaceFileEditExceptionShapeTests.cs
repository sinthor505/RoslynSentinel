// Exception shapes of WorkspaceFileEditService (commit a3ba79d0a), part 1: the ReadFile refusals (inverted range, showLineEndings
// with memberName), the CreateFile refusals (existing file, .cs without typeKind) and the UndoChange refusals (unknown changeId,
// no pre-image). Each refusal is a typed SentinelException carrying its ErrorCode and typed facts. One test per shape, asserting
// only the exception type, the ErrorCode and the typed fields (Facts, MissingTargetKind) and the files left unchanged; no message
// text. The service is called directly, so the exception is not turned into ErrorData. ReplaceSnippet and ReplaceRange are part 2.

using System.IO;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Navigation;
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

    private FakeWorkspaceManager _workspaceManager = null!;
    private ValidationEngine _validationEngine = null!;
    private string _dir = "";
    private string _orderFile = "";

    [SetUp]
    public void SetUp()
    {
        ToolCallContext.Set(null);
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _validationEngine = Support.Basic.TestEngines.ValidationEngine(_workspaceManager);
        _dir = Path.Combine(Path.GetTempPath(), "WorkspaceFileEditExceptionShape", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown()
    {
        ToolCallContext.Set(null);
        _workspaceManager.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    // A fake solution holding one real file (ContosoOrders.Core/Order.cs) in the temp directory. GetSolutionRoot falls back to
    // SolutionPath's directory, so the operation blobs written under _dir are the ones UndoChange looks for.
    private void LoadSolutionWithOrder()
    {
        _orderFile = Path.Combine(_dir, OrderPath);
        Directory.CreateDirectory(Path.GetDirectoryName(_orderFile)!);
        File.WriteAllText(_orderFile, ValidSource);
        var project = new AdhocWorkspace().AddProject("WorkspaceFileEditExceptionShape", LanguageNames.CSharp);
        var solution = project.AddDocument(Path.GetFileName(_orderFile), SourceText.From(ValidSource), filePath: _orderFile).Project.Solution;
        _workspaceManager.SetTestSolution(solution);
        _workspaceManager.SolutionPath = Path.Combine(_dir, "WorkspaceFileEditExceptionShape.sln");
    }

    // The fake implements neither IEditEffectIndexProvider nor IEditAttributionLedgerProvider. Every refusal in this file throws
    // before either provider is read (ReadFile, CreateFile, and UndoChange's blob checks), so both stay null.
    private WorkspaceFileEditService NewService(IServiceProvider provider) =>
        new(
            _workspaceManager,
            provider.GetRequiredService<WorkspaceReadNavigationService>(),
            NullLogger.Instance,
            _validationEngine,
            provider.GetRequiredService<SymbolNavigationEngine>(),
            WriteToolAdviceHelper.WithAllToolsExposed());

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
        Assert.That(File.ReadAllText(existing), Is.EqualTo(ValidSource), "A refused CreateFile must not overwrite the existing file.");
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
        Assert.That(File.Exists(target), Is.False, "A refused CreateFile must create nothing.");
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
        Assert.That(File.ReadAllText(target), Is.EqualTo(ValidSource), "A refused UndoChange must write nothing.");
    }
}
