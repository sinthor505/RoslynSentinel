// Slice E2b (proposal_semantic_edit_impact_diagnostics.md): the edit-impact text in the ReplaceSnippet gate rejection, the
// CreateFile already-exists hint naming only callable tools, and the note on a not-found oldContent that was copied from
// the model's own rejected newContent (eval run 20261109-202110-210). Runs on InMemoryWorkspace (real compile gate, no
// disk writes); the CreateFile case puts its existing file into the in-memory file system.
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("EditImpactGate")]
public class RejectedSnippetEditTests
{
    private const string PricingRelativePath = "ContosoOrders.Core/OrderPricingCalculator.cs";
    private const string CheckoutRelativePath = "ContosoOrders.Core/OrderCheckout.cs";

    private const string UntouchedSentence = "this edit did not change";
    private const string RejectedOriginNote = "comes from your rejected edit's newContent";

    private const string OldDeclaration = "public decimal CalcDisc(decimal a) => a;";
    private const string RenamedDeclaration = "public decimal CalculateDiscountedTotal(decimal a) => a;";

    private const string PricingSource = """
    namespace ContosoOrders.Core;

    public class OrderPricingCalculator
    {
        public decimal CalcDisc(decimal a) => a;
    }
    """;

    private const string CheckoutSource = """
    namespace ContosoOrders.Core;

    class OrderCheckout
    {
        decimal F(OrderPricingCalculator c) => c.CalcDisc(1m);
    }
    """;

    private static InMemoryWorkspace CreateWorkspace() =>
        InMemoryWorkspace.Create((PricingRelativePath, PricingSource), (CheckoutRelativePath, CheckoutSource));

    private static WorkspaceFileEditService CreateService(InMemoryWorkspace workspace) =>
        new(
            workspace.Manager,
            TestTools.WorkspaceReadNavigationService(workspace.Manager),
            NullLogger.Instance,
            new ValidationEngine(workspace.Manager),
            TestTools.Create<SymbolNavigationEngine>(workspace.Manager));

    private static Task<ReplaceSnippetResult> ReplaceAsync(
        WorkspaceFileEditService impl, InMemoryWorkspace workspace, string oldContent, string newContent) =>
        impl.ReplaceSnippet(
            new ToolCallReason("replace one snippet in the pricing calculator"),
            ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: oldContent,
            newContent: newContent);

    [Test]
    public async Task ReplaceSnippet_DeclarationOnlyRename_RejectionCarriesTheRenameSymbolLineAndNoUntouchedSentenceAsync()
    {
        using var workspace = CreateWorkspace();
        var originalPricing = workspace.ReadText(PricingRelativePath);

        var result = await ServiceError.ExpectAsync(() => ReplaceAsync(CreateService(workspace), workspace, OldDeclaration, RenamedDeclaration));

        var message = result?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("This edit renames CalcDisc to CalculateDiscountedTotal"), message);
            Assert.That(result.Facts.OfType<EditNextStep>().First().Key, Is.EqualTo(EditNextStepKey.RenameBreaksUses));
            Assert.That(message, Does.Contain("OrderCheckout.cs"));
            Assert.That(message, Does.Not.Contain(UntouchedSentence), "the analyzer text already names the untouched caller");
            Assert.That(workspace.ReadText(PricingRelativePath), Is.EqualTo(originalPricing), "a rejected edit must not write the file");
        }
    }

    [Test]
    public async Task ReplaceSnippetBatch_DeclarationOnlyRename_RejectionCarriesTheRenameSymbolLineAndNoUntouchedSentenceAsync()
    {
        using var workspace = CreateWorkspace();

        var result = await ServiceError.ExpectAsync(() => CreateService(workspace).ReplaceSnippet(
            new ToolCallReason("rename the discount method through a batch edit"),
            ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = workspace.PathOf(PricingRelativePath), OldContent = OldDeclaration, NewContent = RenamedDeclaration },
            ]));

        var message = result?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("This edit renames CalcDisc to CalculateDiscountedTotal"), message);
            Assert.That(result.Facts.OfType<EditNextStep>().First().Key, Is.EqualTo(EditNextStepKey.RenameBreaksUses));
            Assert.That(message, Does.Not.Contain(UntouchedSentence));
        }
    }

    [Test]
    public async Task CreateFile_AlreadyExists_CarriesTheExistingFileFactAsync()
    {
        using var workspace = CreateWorkspace();
        var existing = Path.Combine(Path.GetTempPath(), "RoslynSentinelE2b-" + Guid.NewGuid().ToString("n") + ".txt");
        await workspace.Manager.Files.WriteAllTextAsync(existing, "x", null, CancellationToken.None);

        var result = await ServiceError.ExpectAsync(() => CreateService(workspace).CreateFile(new ToolCallReason("create a file that already exists"), existing, content: "y"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.Facts.OfType<ExistingFileEditHint>().Count(), Is.EqualTo(1));
            Assert.That(workspace.Manager.ReadStoredText(existing), Is.EqualTo("x"), "a refused CreateFile must not overwrite");
        }
    }

    [Test]
    public async Task ReplaceSnippet_OldContentTakenFromRejectedNewContent_NotFoundCarriesTheNoteAsync()
    {
        using var workspace = CreateWorkspace();
        var impl = CreateService(workspace);

        var rejected = await ServiceError.ExpectAsync(() => ReplaceAsync(impl, workspace, OldDeclaration, RenamedDeclaration));

        // The model believes the rename applied and anchors its next edit on the renamed declaration.
        var second = await ServiceError.ExpectAsync(() => ReplaceAsync(impl, workspace, RenamedDeclaration, "public decimal CalculateDiscountedTotal(decimal a) => a + 1;"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second.ErrorCode, Is.EqualTo(FailureCode.NotFound), second.Message);
            Assert.That(second.Message, Does.Contain(RejectedOriginNote));
            Assert.That(second.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>().Count(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task ReplaceSnippetBatch_OldContentTakenFromRejectedNewContent_NotFoundCarriesTheNoteAsync()
    {
        using var workspace = CreateWorkspace();
        var impl = CreateService(workspace);

        var rejected = await ServiceError.ExpectAsync(() => ReplaceAsync(impl, workspace, OldDeclaration, RenamedDeclaration));

        var second = await ServiceError.ExpectAsync(() => impl.ReplaceSnippet(
            new ToolCallReason("anchor a batch edit on the rejected text"),
            ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = workspace.PathOf(PricingRelativePath), OldContent = RenamedDeclaration, NewContent = "public decimal CalculateDiscountedTotal(decimal a) => a + 1;" },
            ]));

        Assert.That(second.Message, Does.Contain(RejectedOriginNote), second.Message);
        Assert.That(second.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>().Count(), Is.EqualTo(1));
    }

    // The MCP pipeline builds a fresh tool-class instance per call, and the WorkspaceTools facade constructs its own
    // WorkspaceFileEditService in its constructor (eval run 20261109-215824-979 T11 -> T12): the rejected-edit memory must
    // not live on the instance. Two separate instances over one workspace stand in for two calls.
    [Test]
    public async Task ReplaceSnippet_RejectedOnOneImplInstance_NoteFiresOnAFreshInstanceAsync()
    {
        using var workspace = CreateWorkspace();

        var rejected = await ServiceError.ExpectAsync(() => ReplaceAsync(CreateService(workspace), workspace, OldDeclaration, RenamedDeclaration));

        var second = await ServiceError.ExpectAsync(() => ReplaceAsync(CreateService(workspace), workspace, RenamedDeclaration, "public decimal CalculateDiscountedTotal(decimal a) => a + 1;"));

        Assert.That(second.Message, Does.Contain(RejectedOriginNote), second.Message);
    }

    [Test]
    public async Task ReplaceSnippetBatch_RejectedOnOneImplInstance_NoteFiresOnAFreshInstanceForSingleAndBatchAsync()
    {
        using var workspace = CreateWorkspace();

        // Rejected through the batch path on instance 1 ...
        var rejected = await ServiceError.ExpectAsync(() => CreateService(workspace).ReplaceSnippet(
            new ToolCallReason("rename the discount method through a batch edit"),
            ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = workspace.PathOf(PricingRelativePath), OldContent = OldDeclaration, NewContent = RenamedDeclaration }]));

        // ... explained on instance 2 (single edit) and instance 3 (batch).
        var single = await ServiceError.ExpectAsync(() => ReplaceAsync(CreateService(workspace), workspace, RenamedDeclaration, "public decimal CalculateDiscountedTotal(decimal a) => a + 1;"));
        var batch = await ServiceError.ExpectAsync(() => CreateService(workspace).ReplaceSnippet(
            new ToolCallReason("anchor a batch edit on the rejected text"),
            ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = workspace.PathOf(PricingRelativePath), OldContent = RenamedDeclaration, NewContent = "public decimal CalculateDiscountedTotal(decimal a) => a + 1;" }]));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(single.Message, Does.Contain(RejectedOriginNote), single.Message);
            Assert.That(batch.Message, Does.Contain(RejectedOriginNote), batch.Message);
        }
    }

    [Test]
    public async Task ReplaceSnippet_OrdinaryTypoInOldContent_NotFoundHasNoRejectedEditNoteAsync()
    {
        using var workspace = CreateWorkspace();
        var impl = CreateService(workspace);

        var rejected = await ServiceError.ExpectAsync(() => ReplaceAsync(impl, workspace, OldDeclaration, RenamedDeclaration));

        var typo = await ServiceError.ExpectAsync(() => ReplaceAsync(impl, workspace, "public decimal CalcDicc(decimal a) => a;", "public decimal CalcDisc(decimal a) => a * 2;"));

        Assert.That(typo.ErrorCode, Is.EqualTo(FailureCode.NotFound), typo.Message);
        Assert.That(typo.Message, Does.Not.Contain(RejectedOriginNote));
    }

    [Test]
    public async Task ReplaceSnippet_NoRejectedEditOnRecord_NotFoundHasNoNoteAsync()
    {
        using var workspace = CreateWorkspace();

        var result = await ServiceError.ExpectAsync(() => ReplaceAsync(CreateService(workspace), workspace, RenamedDeclaration, "public decimal X(decimal a) => a;"));

        Assert.That(result.Message, Does.Not.Contain(RejectedOriginNote));
    }

    [Test]
    public async Task ReplaceSnippet_SuccessfulWriteClearsTheRejectedEditMemoryForTheFileAsync()
    {
        using var workspace = CreateWorkspace();
        var impl = CreateService(workspace);
        var rejected = await ServiceError.ExpectAsync(() => ReplaceAsync(impl, workspace, OldDeclaration, RenamedDeclaration));

        var ok = await ReplaceAsync(impl, workspace, OldDeclaration, "public decimal CalcDisc(decimal a) => a * 2;");
        Assert.That(ServiceError.IsError(ok), Is.False);

        // The rejected newContent is gone from memory, so the same stale anchor now gets the plain not-found text.
        var stale = await ServiceError.ExpectAsync(() => ReplaceAsync(impl, workspace, RenamedDeclaration, "public decimal X(decimal a) => a;"));

        Assert.That(stale.Message, Does.Not.Contain(RejectedOriginNote));
    }
}
