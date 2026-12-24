// Fixture tests (no model) for experimental rename lifting (--lift-renames, proposal_semantic_edit_impact_diagnostics.md
// "Second slice", step 1) on ReplaceSnippet: a rejected edit that is one unambiguous rename is re-validated as the
// RenameSymbol output for the files the model did not edit plus the model's own text for the files it did edit.
// Runs on InMemoryWorkspace (real compile gate, no disk writes). The flag is forced per test through an AsyncLocal override,
// so these tests are safe under the assembly's parallel-fixtures setting.
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests;

[TestFixture]
[Category("WorkspaceTools")]
[Category("EditImpactGate")]
public class ReplaceSnippetRenameLiftTests
{
    private const string PricingRelativePath = "ContosoOrders.Core/OrderPricingCalculator.cs";
    private const string CheckoutRelativePath = "ContosoOrders.Core/OrderCheckout.cs";

    private const string PricingSource = """
    namespace ContosoOrders.Core;

    public interface IPriced
    {
    }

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

    private static Task<SentinelCallToolResult<ReplaceSnippetResult>> RenameMethodDeclarationOnly(InMemoryWorkspace workspace) =>
        TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the discount method on its declaration only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "CalcDisc(decimal a)",
            newContent: "CalculateDiscountedTotal(decimal a)"));

    [Test]
    public async Task FlagOn_DeclarationOnlyMethodRename_IsLiftedAndTheCallerIsUpdated()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();

        var result = await RenameMethodDeclarationOnly(workspace);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.Manager.LastRollbackOnPartialFailure, Is.True, "the rename lift's write must roll back a partial failure");
        var summary = result.SuccessData?.ReplacementResult?.Summary ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Contain("CalculateDiscountedTotal(decimal a)"));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("c.CalculateDiscountedTotal(1m)"));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Not.Contain("CalcDisc"));
            Assert.That(summary, Does.Contain("Applied as RenameSymbol"));
            Assert.That(summary, Does.Contain("method CalcDisc -> CalculateDiscountedTotal"));
            Assert.That(summary, Does.Contain("1 call site(s) in 1 other file(s) (OrderCheckout.cs)"));
            Assert.That(summary, Does.Contain("Files changed: "));
            Assert.That(summary, Does.Contain("OrderPricingCalculator.cs"));
        }
    }

    [Test]
    public async Task FlagOff_SameEdit_GetsTheFirstSliceRedirectAndNothingIsWritten()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(false);
        using var workspace = CreateWorkspace();
        var originalPricing = workspace.ReadText(PricingRelativePath);

        var result = await RenameMethodDeclarationOnly(workspace);

        Assert.That(result.IsError, Is.True, "with the flag off the declaration-only rename must still be rejected");
        var message = result.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("renamed CalcDisc -> CalculateDiscountedTotal"));
            Assert.That(result.ErrorData!.Facts.OfType<EditNextStep>().First().Key, Is.EqualTo(EditNextStepKey.RenameBreaksUses));
            Assert.That(message, Does.Not.Contain("Applied as RenameSymbol"));
            Assert.That(workspace.ReadText(PricingRelativePath), Is.EqualTo(originalPricing));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("c.CalcDisc(1m)"));
        }
    }

    // Pattern A of the proposal (a pure class rename), here together with an added base interface in the same edit.
    [Test]
    public async Task FlagOn_ClassRenameWithAddedBaseInterface_IsLifted()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the calculator class and make it implement IPriced",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public class OrderPricingCalculator",
            newContent: "public class DiscountPricingCalculator : IPriced"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = result.SuccessData?.ReplacementResult?.Summary ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Contain("public class DiscountPricingCalculator : IPriced"));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("decimal F(DiscountPricingCalculator c)"));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Not.Contain("OrderPricingCalculator"));
            Assert.That(summary, Does.Contain("Applied as RenameSymbol"));
            Assert.That(summary, Does.Contain("class OrderPricingCalculator -> DiscountPricingCalculator"));
        }
    }

    // The batch path shares the helper; a rename plus a body change in one call is "the rename combined with other edits".
    [Test]
    public async Task FlagOn_BatchWithRenameAndBodyChange_IsLiftedAndKeepsTheModelsBodyChange()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the discount method and change its body in one batch",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = workspace.PathOf(PricingRelativePath), OldContent = "CalcDisc(decimal a)", NewContent = "CalculateDiscountedTotal(decimal a)" },
                new SnippetEdit { FilePath = workspace.PathOf(PricingRelativePath), OldContent = "=> a;", NewContent = "=> a * 0.9m;" },
            ]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = result.SuccessData?.ReplacementResult?.Summary ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Contain("=> a * 0.9m;"), "the model's own text must be kept for the file it edited");
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("c.CalculateDiscountedTotal(1m)"));
            Assert.That(summary, Does.Contain("Applied as RenameSymbol"));
        }
    }

    // A self-call in the same file, outside the edited snippet, is renamed by the lift as well.
    [Test]
    public async Task FlagOn_MethodRenameWithSelfCallOutsideTheSnippet_IsLifted()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        const string pricingWithSelfCall = """
        namespace ContosoOrders.Core;

        public class OrderPricingCalculator
        {
            public decimal CalcDisc(decimal a) => a;

            public decimal Total(decimal a) => CalcDisc(a) + 1m;
        }
        """;
        using var workspace = InMemoryWorkspace.Create((PricingRelativePath, pricingWithSelfCall), (CheckoutRelativePath, CheckoutSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the discount method on its declaration only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "CalcDisc(decimal a)",
            newContent: "CalculateDiscountedTotal(decimal a)"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Contain("CalculateDiscountedTotal(a) + 1m"));
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Not.Contain("CalcDisc"));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("c.CalculateDiscountedTotal(1m)"));
        }
    }

    // The model edits only the class declaration line; the class's own constructor, outside the snippet, still carries the old
    // name. The lift renames it too (renamer changes outside the edited span are applied on top of the model's text).
    [Test]
    public async Task FlagOn_ClassRenameWithOwnConstructorOutsideTheSnippet_IsLiftedAndTheConstructorIsRenamed()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        const string pricingWithConstructor = """
        namespace ContosoOrders.Core;

        public class OrderPricingCalculator
        {
            public OrderPricingCalculator()
            {
            }

            public decimal CalcDisc(decimal a) => a;
        }
        """;
        using var workspace = InMemoryWorkspace.Create((PricingRelativePath, pricingWithConstructor), (CheckoutRelativePath, CheckoutSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the calculator class on its declaration line only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public class OrderPricingCalculator",
            newContent: "public class DiscountPricingCalculator"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = result.SuccessData?.ReplacementResult?.Summary ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Contain("public class DiscountPricingCalculator"));
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Contain("public DiscountPricingCalculator()"));
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Not.Contain("OrderPricingCalculator"));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("decimal F(DiscountPricingCalculator c)"));
            Assert.That(summary, Does.Contain("Applied as RenameSymbol"));
            Assert.That(summary, Does.Contain("more use(s) in the file(s) you edited"));
        }
    }

    // Removing CalcDisc while adding two methods of the same shape leaves no unique pairing, so the diff reports no rename
    // and the lift must refuse: the rejection is the ordinary one and nothing is written.
    [Test]
    public async Task FlagOn_AmbiguousPairing_IsNotLifted()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        var originalPricing = workspace.ReadText(PricingRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "extract a base calculation and rename in one edit",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public decimal CalcDisc(decimal a) => a;",
            newContent: "public decimal CalculateBaseDiscount(decimal a) => a;\n    public decimal CalculateDiscountedTotal(decimal a) => CalculateBaseDiscount(a);"));

        Assert.That(result.IsError, Is.True, "an ambiguous rename must not be lifted");
        var message = result.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("introduces new compiler errors"));
            Assert.That(message, Does.Not.Contain("Applied as RenameSymbol"));
            Assert.That(workspace.ReadText(PricingRelativePath), Is.EqualTo(originalPricing));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("c.CalcDisc(1m)"));
        }
    }

    // An overloaded method name resolves to more than one symbol; the lift stays away from it even though the diff paired one overload by signature.
    [Test]
    public async Task FlagOn_RenameOfAnOverloadedMethodName_IsNotLifted()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        const string overloadedPricing = """
        namespace ContosoOrders.Core;

        public class OrderPricingCalculator
        {
            public decimal CalcDisc(decimal a) => a;
            public decimal CalcDisc(decimal a, decimal b) => a + b;
        }
        """;
        using var workspace = InMemoryWorkspace.Create((PricingRelativePath, overloadedPricing), (CheckoutRelativePath, CheckoutSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename one overload on its declaration only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "CalcDisc(decimal a)",
            newContent: "CalculateDiscountedTotal(decimal a)"));

        Assert.That(result.IsError, Is.True, "an overloaded old name must not be lifted");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData?.Message, Does.Not.Contain("Applied as RenameSymbol"));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("c.CalcDisc(1m)"));
        }
    }

    // Any entry that cannot be resolved to exactly one symbol refuses the whole lift: the class rename alone is not applied.
    [Test]
    public async Task FlagOn_ClassAndOverloadedMethodRenamedInOneEdit_IsNotLiftedAtAll()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        const string overloadedPricing = """
        namespace ContosoOrders.Core;

        public class OrderPricingCalculator
        {
            public decimal CalcDisc(decimal a) => a;
            public decimal CalcDisc(decimal a, decimal b) => a + b;
        }
        """;
        using var workspace = InMemoryWorkspace.Create((PricingRelativePath, overloadedPricing), (CheckoutRelativePath, CheckoutSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        var originalPricing = workspace.ReadText(PricingRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the class and one overload in one edit",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public class OrderPricingCalculator\n{\n    public decimal CalcDisc(decimal a) => a;",
            newContent: "public class DiscountPricingCalculator\n{\n    public decimal CalculateDiscountedTotal(decimal a) => a;"));

        Assert.That(result.IsError, Is.True, "an unresolvable entry must refuse the whole lift");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData?.Message, Does.Not.Contain("Applied as RenameSymbol"));
            Assert.That(workspace.ReadText(PricingRelativePath), Is.EqualTo(originalPricing));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("OrderPricingCalculator c"));
        }
    }

    // H1 R5 T3/T4: one edit renamed a class AND its method, and the lift refused because it wanted exactly one rename. Each rename is now lifted on its own
    // against the baseline and the changes are unioned: the caller's line carries both new names.
    [Test]
    public async Task FlagOn_ClassAndMethodRenamedInOneEdit_BothAreLiftedAndListed()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the calculator class and its discount method in one edit",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public class OrderPricingCalculator\n{\n    public decimal CalcDisc(decimal a) => a;\n}",
            newContent: "public class DiscountPricingCalculator\n{\n    public decimal CalculateDiscountedTotal(decimal a) => a;\n}"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = result.SuccessData?.ReplacementResult?.Summary ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("decimal F(DiscountPricingCalculator c) => c.CalculateDiscountedTotal(1m);"));
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Contain("public class DiscountPricingCalculator"));
            Assert.That(summary, Does.Contain("Applied as RenameSymbol"));
            Assert.That(summary, Does.Contain("class OrderPricingCalculator -> DiscountPricingCalculator"));
            Assert.That(summary, Does.Contain("method CalcDisc -> CalculateDiscountedTotal"));
            Assert.That(summary, Does.Contain("OrderCheckout.cs:5  decimal F(DiscountPricingCalculator c) => c.CalculateDiscountedTotal(1m);"));
        }
    }

    // Batch G R3: a rejected edit of the caller file is remembered; when a lift then rewrites that file, a later not-found oldContent copied from the
    // rejected edit must not be told "the file still has the old text", because the lift rewrote it.
    [Test]
    public async Task FlagOn_AfterALiftWroteTheCaller_NotFoundOldContentGetsNoRejectedOriginNote()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        const string callerLine = "decimal F(OrderPricingCalculator c) => c.CalcDisc(1m);";

        // 1. A caller edit that is rejected (it adds a member with an undeclared name) and so is remembered; it keeps the old call line in its newContent.
        var rejected = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "add a helper beside the caller",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(CheckoutRelativePath),
            oldContent: callerLine,
            newContent: callerLine + "\n    int G() => undeclaredName;"));
        Assert.That(rejected.IsError, Is.True, "the caller edit must be rejected so that it is remembered");

        // 2. The declaration rename is lifted and rewrites the caller file.
        var lifted = await RenameMethodDeclarationOnly(workspace);
        Assert.That(lifted.IsError, Is.False, lifted.ErrorData?.Message);

        // 3. oldContent is the caller's old text, which the lift removed: an ordinary not-found, without the rejected-origin note.
        var notFound = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "edit the caller again using its old text",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(CheckoutRelativePath),
            oldContent: callerLine,
            newContent: "decimal F(OrderPricingCalculator c) => 0m;"));

        Assert.That(notFound.IsError, Is.True);
        Assert.That(notFound.ErrorData?.Message, Does.Not.Contain("comes from your rejected edit's newContent"));
    }

    // Batch G R3 T2: the model blamed the rename for errors that came from the rest of its edit. When the trial rename was clean and the remaining
    // errors sit in the file the model edited, the rejection says so and lists the errors.
    [Test]
    public async Task FlagOn_LiftTriedButOtherTextInTheEditIsBroken_SaysTheRenameWasCleanAndListsTheErrors()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        var originalPricing = workspace.ReadText(PricingRelativePath);
        var originalCheckout = workspace.ReadText(CheckoutRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the discount method and change its body",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public decimal CalcDisc(decimal a) => a;",
            newContent: "public decimal CalculateDiscountedTotal(decimal a) => undeclaredValue;"));

        Assert.That(result.IsError, Is.True, "the rest of the edit is broken, so the lift cannot apply");
        var message = result.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("the rename itself was clean"));
            Assert.That(message, Does.Contain("The trial was rolled back: no file was changed, the rename included"));
            Assert.That(message, Does.Contain("not from the rename"));
            Assert.That(message, Does.Contain("undeclaredValue"));
            Assert.That(message, Does.Not.Contain("errors remain in files the rename rewrote"));
            Assert.That(workspace.ReadText(PricingRelativePath), Is.EqualTo(originalPricing));
            Assert.That(workspace.ReadText(CheckoutRelativePath), Is.EqualTo(originalCheckout));
        }
    }

    // Batch G R3: after a lift rewrote another file the model re-sent its own call-site edit with the old text. The success summary
    // quotes the rewritten line and says the call sites are already updated.
    [Test]
    public async Task FlagOn_LiftSummary_QuotesTheRewrittenCallerLineAndSaysNotToEditItAgain()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();

        var result = await RenameMethodDeclarationOnly(workspace);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var summary = result.SuccessData?.ReplacementResult?.Summary ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary, Does.Contain("Rewritten call sites:"));
            Assert.That(summary, Does.Contain("OrderCheckout.cs:5  decimal F(OrderPricingCalculator c) => c.CalculateDiscountedTotal(1m);"));
            Assert.That(result.Hints, Has.Count.EqualTo(1));
            Assert.That(result.Hints![0].Kind, Is.EqualTo(ResponseHintKind.DoNotRepeat));
            Assert.That(result.Hints[0].Text, Is.EqualTo(RenameLifter.AlreadyUpdatedSentence));
            Assert.That(summary, Does.Not.Contain(RenameLifter.AlreadyUpdatedSentence));
        }
    }

    // Two methods with distinct signatures (so the diff pairs each rename by signature) that the caller uses on one line, so each rename has its own broken use.
    private static InMemoryWorkspace CreateTwoMethodWorkspace() =>
        InMemoryWorkspace.Create(
            (PricingRelativePath, """
                namespace ContosoOrders.Core;

                public class OrderPricingCalculator
                {
                    public decimal CalcDisc(decimal a) => a;
                    public decimal CalcTax(decimal a, decimal rate) => a * rate;
                }
                """),
            (CheckoutRelativePath, """
                namespace ContosoOrders.Core;

                class OrderCheckout
                {
                    decimal F(OrderPricingCalculator c) => c.CalcDisc(1m) + c.CalcTax(1m, 2m);
                }
                """));

    // H2 R1: a refused lift used to be silent, so the model could not tell "the server did not try" from "the server could not". The rejection now
    // opens with why the edit was not applied as a RenameSymbol.
    [Test]
    public async Task FlagOn_RefusedLift_RejectionStatesWhyItWasNotAppliedAsARename()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        const string overloadedPricing = """
            namespace ContosoOrders.Core;

            public class OrderPricingCalculator
            {
                public decimal CalcDisc(decimal a) => a;
                public decimal CalcDisc(decimal a, decimal b) => a + b;
            }
            """;
        using var workspace = InMemoryWorkspace.Create((PricingRelativePath, overloadedPricing), (CheckoutRelativePath, CheckoutSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename one overload on its declaration only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "CalcDisc(decimal a)",
            newContent: "CalculateDiscountedTotal(decimal a)"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("Not auto-applied as RenameSymbol: method CalcDisc does not resolve to exactly one symbol"));
    }

    // H2 R1: the redirect named only the first of two renames and the model looped 10 times. It now carries one copyable RenameSymbol call per rename.
    [Test]
    public async Task FlagOff_TwoMethodsRenamedInOneEdit_RedirectNamesBothRenamesWithOneCallEach()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(false);
        using var workspace = CreateTwoMethodWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename both methods in one edit",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public decimal CalcDisc(decimal a) => a;\n    public decimal CalcTax(decimal a, decimal rate) => a * rate;",
            newContent: "public decimal CalculateDiscountedTotal(decimal a) => a;\n    public decimal ComputeTax(decimal a, decimal rate) => a * rate;"));

        Assert.That(result.IsError, Is.True);
        var facts = result.ErrorData!.Facts.OfType<EditNextStep>().ToList();
        var renames = facts
            .Where(f => f.Key == EditNextStepKey.RenameBreaksUses)
            .SelectMany(f => new[] { (f.OldName, f.NewName!) }
                .Concat((f.AlsoRenamed ?? Array.Empty<EditRename>()).Select(r => (r.OldName, r.NewName))))
            .ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(facts, Is.Not.Empty);
            Assert.That(facts[0].Key, Is.EqualTo(EditNextStepKey.RenameBreaksUses), "the primary rename leads");
            // The rendering layer drops the identical call; EditImpactHintRenderingTests covers the one-call-per-rename rule.
            Assert.That(renames.Distinct(), Is.EquivalentTo(new[] { ("CalcDisc", "CalculateDiscountedTotal"), ("CalcTax", "ComputeTax") }),
                "each rename is named across the facts");
        }
    }

    // H2(c): the lift's wire verdict covers every rename (it used to carry only the first), each with its own rewritten-use count.
    [Test]
    // TODO: SIGNAL-GAP: RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs (WithLiftFinding) the lifted EditImpact verdict is one text line with no typed fields; suggest typed OldName/NewName/BrokenUseCount on the item
    [Category("MessageTextSubject")]
    public async Task FlagOn_TwoMethodsRenamedInOneEdit_BothLiftedWithOneVerdictEach()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateTwoMethodWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename both methods in one edit",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public decimal CalcDisc(decimal a) => a;\n    public decimal CalcTax(decimal a, decimal rate) => a * rate;",
            newContent: "public decimal CalculateDiscountedTotal(decimal a) => a;\n    public decimal ComputeTax(decimal a, decimal rate) => a * rate;"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var items = ((ReplaceSnippetResult)result.SuccessData!).ReplacementResult!.OtherData ?? [];
        var verdicts = items.Where(f => f.Source == "EditImpact").Select(f => f.Message).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(CheckoutRelativePath), Does.Contain("c.CalculateDiscountedTotal(1m) + c.ComputeTax(1m, 2m)"));
            Assert.That(verdicts, Has.Count.EqualTo(2), string.Join("\n", verdicts));
            Assert.That(verdicts.Any(v => v.Contains("old=CalcDisc new=CalculateDiscountedTotal usesRewritten=1")), Is.True, string.Join("\n", verdicts));
            Assert.That(verdicts.Any(v => v.Contains("old=CalcTax new=ComputeTax usesRewritten=1")), Is.True, string.Join("\n", verdicts));
        }
    }

    // H3 R3 T3.1 / H1 R4 T5 / G R3 T8: after a lift rewrote the caller, the model sent an oldContent with the caller's OLD line and got a bare "not found".
    // The error now says which line the lift rewrote and what it reads now. A later successful write of that file drops the memory.
    [Test]
    public async Task FlagOn_StaleOldContentAfterALift_NamesTheRewrittenLineAndWhatItReadsNow()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        Assert.That((await RenameMethodDeclarationOnly(workspace)).IsError, Is.False);
        const string staleOld = "decimal F(OrderPricingCalculator c) => c.CalcDisc(1m);";

        var stale = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "edit the caller line with its old text",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(CheckoutRelativePath),
            oldContent: staleOld,
            newContent: "decimal F(OrderPricingCalculator c) => c.CalculateDiscountedTotal(2m);"));

        Assert.That(stale.IsError, Is.True);
        Assert.That(stale.ErrorData?.Message, Does.Contain("OrderCheckout.cs:5 was rewritten by the rename lift earlier: it now reads 'decimal F(OrderPricingCalculator c) => c.CalculateDiscountedTotal(1m);'. Re-read the file or use the new text."));

        // A later successful write of the file forgets the rows: the same stale text then gets the plain not-found error.
        var write = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "edit the caller line using its current text",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(CheckoutRelativePath),
            oldContent: "c.CalculateDiscountedTotal(1m)",
            newContent: "c.CalculateDiscountedTotal(2m)"));
        Assert.That(write.IsError, Is.False, write.ErrorData?.Message);
        var again = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "send the stale text again",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(CheckoutRelativePath),
            oldContent: staleOld,
            newContent: "decimal F(OrderPricingCalculator c) => c.CalculateDiscountedTotal(3m);"));
        Assert.That(again.IsError, Is.True);
        Assert.That(again.ErrorData?.Message, Does.Not.Contain("was rewritten by"));
    }
}
