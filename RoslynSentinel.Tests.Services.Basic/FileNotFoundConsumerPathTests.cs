using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Consumer-path proof for plan_not_found_error_orientation Step 3c. Each file-consuming tool, called with a misspelt
/// file (NEAR: OrderPricingCalculater.cs, one edit from a loaded file) or a file that does not exist (NONE:
/// ShippingLabelPrinter.cs), must return the FileNotFoundMessage text and its facts: a Candidate fact (the file NEAR meant),
/// and a NoSimilarName fact for NONE, which Rendering turns into hints. Every test
/// calls the real tool entry point; none calls the builder directly.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class FileNotFoundConsumerPathTests
{
    private const string NearPath = "OrderPricingCalculater.cs";
    private const string NonePath = "ShippingLabelPrinter.cs";

    private const string OrderLineSource = """
        namespace Fixture;

        public class OrderLine
        {
            public decimal Price { get; set; }
        }
        """;

    private const string CustomerRepositorySource = """
        namespace Fixture;

        public class CustomerRepository
        {
            public string Find(int id) => "customer" + id;
        }
        """;

    private FakeWorkspaceManager _workspaceManager = null!;
    private WorkspaceServiceSet _tools = null!;
    private RefactoringStructuralService _structuralTools = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [
            (OrderPricingFixture.FileName, OrderPricingFixture.Source),
            ("OrderLine.cs", OrderLineSource),
            ("CustomerRepository.cs", CustomerRepositorySource),
        ]));
        _tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(_workspaceManager);
        _structuralTools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    // The NEAR text: one Candidate fact names the file the misspelling meant, and the message still names its path.
    private static void AssertCandidateText(ResultError error, string code)
    {
        var message = error.Message;
        var candidates = error.Facts.OfType<FileNotFoundHint>().Where(hint => hint.Key == FileNotFoundHintKey.Candidate).Select(hint => hint.Path).ToArray();
        Assert.That(message, Does.Contain(OrderPricingFixture.FileName), "the real path of the file the misspelling meant is named");
        Assert.That(candidates, Does.Contain(OrderPricingFixture.FileName), "a Candidate fact names the file the misspelling meant");
        Assert.That(error.ErrorCode, Is.EqualTo(code));
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
    }

    // The NONE text: a NoSimilarName fact says no similar name exists, the message does not offer to create the file, and no Candidate fact is set.
    private static void AssertNoCandidateText(ResultError error, string code)
    {
        var message = error.Message;
        var candidates = error.Facts.OfType<FileNotFoundHint>().Where(hint => hint.Key == FileNotFoundHintKey.Candidate).Select(hint => hint.Path).ToArray();
        Assert.That(message, Does.Contain("No file in the solution has a similar name"));
        Assert.That(error.Facts, Does.Contain(new FileNotFoundHint(FileNotFoundHintKey.NoSimilarName)), "the listing is a NoSimilarName fact");
        Assert.That(candidates, Is.Empty, "no Candidate fact when nothing is similar");
        Assert.That(error.ErrorCode, Is.EqualTo(code));
        Assert.That(message, Does.Contain("may since have been renamed or moved"));
        Assert.That(message, Does.Not.Contain("CreateFile"), "the no-candidate text does not offer to create the file");
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("If your task is to create this file"));
        Assert.That(message, Does.Not.Contain("You MUST"));
    }

    // ---- ReadFile (WorkspaceFileEditService.BuildFileNotFoundError) ----

    [Test]
    public async Task ReadFile_MisspeltFile_ReturnsCandidateText()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: NearPath));

        Assert.That(result.IsError, Is.True);
        AssertCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }

    [Test]
    public async Task ReadFile_NonExistentFile_ReturnsNoCandidateText()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: NonePath));

        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }

    // ReadFile of a missing absolute path in a folder of the solution, with the workspace current (plan_error_policy_pointer Step 11g arm I: the folder list is always on). The symbol switch is forced per async flow to prove it does not matter; the ambient context is cleared in the finally.
    private static async Task<string?> ReadMissingInFolderAsync(bool symbolInventorySwitch)
    {
        var root = Path.Combine(Path.GetTempPath(), "nfinv_" + Guid.NewGuid().ToString("N"));
        using var manager = FakeWorkspaceManager.ReadOnly();
        manager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", Path.Combine(root, "TestProj.csproj"),
        [
            ("B.cs", "class B { }", Path.Combine(root, "Helpers", "B.cs")),
            ("A.cs", "class A { }", Path.Combine(root, "Helpers", "A.cs")),
        ]));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
        try
        {
            OperationContext.Set(new OperationContext(null, null, "ReadFile", null, 0) { WorkspaceCurrent = true, SolutionRoot = root });
            using var scope = NotFoundInventoryOptions.OverrideForCurrentContext(symbolInventorySwitch);

            var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: Path.Combine(root, "Helpers", "Missing.cs")));

            Assert.That(result.IsError, Is.True);
            return result.ErrorData?.Message;
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ReadFile_FileMissInFolder_ListsTheFolderWhateverTheSymbolSwitch(bool symbolInventorySwitch)
    {
        var message = await ReadMissingInFolderAsync(symbolInventorySwitch);

        Assert.That(message, Does.StartWith("Your tool call and file path were well-formed, but file `"));
        Assert.That(message, Does.EndWith($" `Helpers{Path.DirectorySeparatorChar}` contains 2 files: A.cs, B.cs"));
    }

    // ---- GetFileOutline (WorkspaceReadNavigationService.BuildFileNotFoundError) ----

    [Test]
    public async Task GetFileOutline_MisspeltFile_ReturnsCandidateText()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetFileOutline(reason: "test message", filePath: NearPath, containingType: null, kind: RoslynSentinel.Common.ListAllKind.all));

        Assert.That(result.IsError, Is.True);
        AssertCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }

    [Test]
    public async Task GetFileOutline_NonExistentFile_ReturnsNoCandidateText()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetFileOutline(reason: "test message", filePath: NonePath, containingType: null, kind: RoslynSentinel.Common.ListAllKind.all));

        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }

    // ---- ReplaceSnippet single edit (DocumentLookup route in WorkspaceFileEditService.ReplaceSnippet) ----
    // Action is validate, so nothing is written even if the lookup were to succeed.

    [Test]
    public async Task ReplaceSnippetSingle_MisspeltFile_ReturnsCandidateText()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test message",
            action: ProposedChangeAction.validate,
            filePath: NearPath,
            oldContent: "CalcDisc",
            newContent: "CalcDiscount"));

        Assert.That(result.IsError, Is.True);
        AssertCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }

    [Test]
    public async Task ReplaceSnippetSingle_NonExistentFile_ReturnsNoCandidateText()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test message",
            action: ProposedChangeAction.validate,
            filePath: NonePath,
            oldContent: "Price",
            newContent: "Cost"));

        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }

    // ---- ReplaceSnippet batch (batchEdits path in WorkspaceFileEditService.ReplaceSnippetBatch) ----

    [Test]
    public async Task ReplaceSnippetBatch_MisspeltFile_ReturnsCandidateText()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test message",
            action: ProposedChangeAction.validate,
            batchEdits: [new SnippetEdit { FilePath = NearPath, OldContent = "CalcDisc", NewContent = "CalcDiscount" }]));

        Assert.That(result.IsError, Is.True);
        AssertCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }

    [Test]
    public async Task ReplaceSnippetBatch_NonExistentFile_ReturnsNoCandidateText()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "test message",
            action: ProposedChangeAction.validate,
            batchEdits: [new SnippetEdit { FilePath = NonePath, OldContent = "Price", NewContent = "Cost" }]));

        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }

    // ---- Member (MemberRefactoringEngine.AddMemberAsync, DocumentLookup.RequireDocument at MemberRefactoringEngine.cs:2434) ----

    [Test]
    public async Task MemberAddMember_MisspeltFile_ReturnsCandidateText()
    {
        var result = await TestCall.Run(() => _structuralTools.Member(
            reason: "test message",
            operation: MemberAction.addMember,
            filePath: NearPath,
            containerName: "OrderPricingCalculator",
            newMemberSource: "public void Noop() { }", autoStage: true));

        Assert.That(result.IsError, Is.True);
        AssertCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }

    [Test]
    public async Task MemberAddMember_NonExistentFile_ReturnsNoCandidateText()
    {
        var result = await TestCall.Run(() => _structuralTools.Member(
            reason: "test message",
            operation: MemberAction.addMember,
            filePath: NonePath,
            containerName: "OrderPricingCalculator",
            newMemberSource: "public void Noop() { }", autoStage: true));

        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!, nameof(FailureCode.NotFound));
    }
}
