// Fixture tests (no model) for proposal_semantic_edit_impact_diagnostics.md "Second slice", step 2: errors in an edited file but outside the
// edited span are attributed like errors in an unedited file, locals and local functions are diffed, and a name that only a rejected sibling
// edit declares (pattern B: parallel calls) is attributed to that unapplied edit. Runs on InMemoryWorkspace (real compile gate, no disk writes).
using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests;

[TestFixture]
[Category("WorkspaceTools")]
[Category("EditImpactGate")]
public class EditImpactSpanAttributionTests
{
    private const string PricingRelativePath = "ContosoOrders.Core/OrderPricingCalculator.cs";
    private const string CheckoutRelativePath = "ContosoOrders.Core/OrderCheckout.cs";

    private const string PricingSource = """
    namespace ContosoOrders.Core;

    public class OrderPricingCalculator
    {
        public decimal CalcDisc(decimal amount, decimal rate)
        {
            var discount = amount * rate;
            return amount - discount;
        }
    }
    """;

    private const string CheckoutSource = """
    namespace ContosoOrders.Core;

    class OrderCheckout
    {
        decimal F(OrderPricingCalculator c) => c.CalcDisc(1m, 2m);
    }
    """;

    private static InMemoryWorkspace CreateWorkspace() =>
        InMemoryWorkspace.Create((PricingRelativePath, PricingSource), (CheckoutRelativePath, CheckoutSource));

    [Test]
    public async Task RenamedLocal_WithAUseOutsideTheSnippet_IsAttributedWithAnOutsideUseCount()
    {
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the local on its declaration only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "var discount = amount * rate;",
            newContent: "var scaled = amount * rate;"));

        Assert.That(result.IsError, Is.True, "the later use of the old local name is outside the snippet and must break");
        var message = result.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.Facts.OfType<EditNextStep>().First().Key, Is.EqualTo(EditNextStepKey.Local));
            Assert.That(message, Does.Contain("renames local discount to scaled"));
            Assert.That(message, Does.Contain("renamed local discount -> scaled"));
            Assert.That(message, Does.Contain("1 use(s) outside your edit"));
            Assert.That(message, Does.Contain("return amount - discount;"), "the offending line outside the snippet is quoted");
            Assert.That(workspace.ReadText(PricingRelativePath), Does.Contain("var discount = amount * rate;"), "nothing is written");
        }
    }

    [Test]
    public async Task RenamedParameter_WithAUseOutsideTheSnippet_IsAttributedWithAnOutsideUseCount()
    {
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the parameter in the signature only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "CalcDisc(decimal amount, decimal rate)",
            newContent: "CalcDisc(decimal amount, decimal discountRate)"));

        Assert.That(result.IsError, Is.True, "the body still uses the old parameter name, outside the snippet");
        var message = result.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.Facts.OfType<EditNextStep>().First().Key, Is.EqualTo(EditNextStepKey.Local));
            Assert.That(message, Does.Contain("renames parameter rate to discountRate"));
            Assert.That(message, Does.Contain("renamed parameter rate -> discountRate"));
            Assert.That(message, Does.Contain("1 use(s) outside your edit"));
            Assert.That(message, Does.Contain("var discount = amount * rate;"));
            Assert.That(message, Does.Not.Contain("likely a typo"), "a name the edit renamed away is not a typo");
            Assert.That(message, Does.Not.Contain("Closest name"), "a name the edit renamed away has no closest-name suggestion");
        }
        var verdicts = result.ErrorData?.StructuredDetail?.OfType<EditImpactDetail>().Single().Verdicts ?? [];
        Assert.That(verdicts, Has.Count.EqualTo(1), string.Join(" | ", verdicts.Select(v => $"{v.Kind} {v.DeclarationKind} {v.OldName}->{v.NewName} {v.Verdict}")));
        Assert.That(verdicts[0], Has.Property("DeclarationKind").EqualTo("parameter").And.Property("Verdict").EqualTo("breaksUses"));
    }

    private const string ValidatorRelativePath = "ContosoOrders.Core/ChangeValidator.cs";

    // Eval WidenToReadOnlyDictionary (Qwen3.5-9B): the one-argument overload forwards to the retyped two-argument sibling in the SAME file.
    private const string ValidatorSource = """
    using System.Collections.Generic;

    namespace ContosoOrders.Core;

    public class ChangeValidator
    {
        public bool Validate(Dictionary<string, int> changes)
        {
            return Validate(changes, 0);
        }

        public bool Validate(Dictionary<string, int> changes, int limit)
        {
            return changes.Count > limit;
        }
    }
    """;

    [Test]
    public async Task RetypedParameter_WithTheBrokenUseInTheEditedFile_NamesTheUseAndOffersEditFirstOrOneBatch_NoSignatureTool()
    {
        using var workspace = InMemoryWorkspace.Create((ValidatorRelativePath, ValidatorSource));

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "retype the parameter of the two-argument overload only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(ValidatorRelativePath),
            oldContent: "public bool Validate(Dictionary<string, int> changes, int limit)",
            newContent: "public bool Validate(SortedDictionary<string, int> changes, int limit)"));

        Assert.That(result.IsError, Is.True, "the forwarding overload still passes a Dictionary");
        var message = result.ErrorData?.Message ?? string.Empty;
        var verdicts = result.ErrorData?.StructuredDetail?.OfType<EditImpactDetail>().Single().Verdicts ?? [];
        var verdict = verdicts.Single(v => v.Kind == "signatureChanged");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("This edit changes the signature of Validate"));
            Assert.That(verdict.NextStep, Does.Contain("ChangeValidator.cs:9 (in the edited file, outside your replaced text)"));
            Assert.That(verdict.NextStep, Does.Contain("Options: edit the declaration").And.Contain("make one call that edits"));
            Assert.That(verdict.NextStep, Does.Not.Contain("ChangeSignature").And.Not.Contain("MethodSignature").And.Not.Contain("ReplaceSnippet"));
            var fact = result.ErrorData!.Facts.OfType<EditNextStep>().First();
            Assert.That((fact.Key, fact.SignatureToolsFit), Is.EqualTo((EditNextStepKey.SignatureRetyped, false)));
            Assert.That(workspace.ReadText(ValidatorRelativePath), Does.Contain("Validate(Dictionary<string, int> changes, int limit)"), "nothing is written");
        }
    }

    // Batch H5 R5: the method, its parameter (signature only) and an added helper with the same parameter types in one edit. The method's key changes with its name, and
    // the helper shares its parameter types, so the parameter rename was skipped as "member is gone or new" until the pairing pass matched them by unchanged body.
    [Test]
    public async Task RenamedParameter_WhileTheMethodIsAlsoRenamed_IsStillAttributed()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(false);
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the method and its parameter in the signature only, and add a helper",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public decimal CalcDisc(decimal amount, decimal rate)",
            newContent: "private static decimal MultiplyAmountAndRate(decimal amount, decimal rate) => amount * rate;\n\n    public decimal CalculateDiscountedTotal(decimal amount, decimal discountRate)"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("renamed parameter rate -> discountRate"), message);
            Assert.That(message, Does.Contain("use(s) outside your edit"), message);
        }
    }

    // Batch H5 R5: with the lift on the merged set (method rename applied to the caller) is rejected for the parameter; the errors sit in the model's own file, outside its
    // edit, and used to be treated as inside it because no edited spans were passed after a lift.
    [Test]
    public async Task RenamedParameter_WhileTheMethodIsAlsoRenamed_WithTheLiftOn_IsStillAttributed()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the method and its parameter in the signature only, and add a helper",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public decimal CalcDisc(decimal amount, decimal rate)",
            // The helper has another parameter list than the method: the lift's symbol diff refuses to pair a rename when two added methods share its shape (test (a) covers that shape).
            newContent: "private static decimal Double(decimal amount) => amount * 2m;\n\n    public decimal CalculateDiscountedTotal(decimal amount, decimal discountRate)"));

        Assert.That(result.IsError, Is.True, "the body still uses the old parameter name");
        var message = result.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("trial was rolled back"), "the lift was tried: " + message);
            Assert.That(message, Does.Contain("renamed parameter rate -> discountRate"), message);
            Assert.That(message, Does.Contain("use(s) outside your edit"), message);
        }
        var verdicts = result.ErrorData?.StructuredDetail?.OfType<EditImpactDetail>().Single().Verdicts ?? [];
        Assert.That(verdicts.Any(v => v.DeclarationKind == "parameter"), Is.True, string.Join(" | ", verdicts.Select(v => $"{v.Kind} {v.DeclarationKind} {v.OldName}->{v.NewName} {v.Verdict}")));
    }

    [Test]
    public async Task RenamedOutVariable_WithAUseOutsideTheSnippet_IsAttributed()
    {
        const string readerPath = "ContosoOrders.Core/QuantityReader.cs";
        using var workspace = InMemoryWorkspace.Create((readerPath, """
            namespace ContosoOrders.Core;

            public class QuantityReader
            {
                public int Read(string text)
                {
                    if (int.TryParse(text, out var parsed))
                    {
                        return parsed * 2;
                    }

                    return 0;
                }
            }
            """));

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the out variable on its declaration only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(readerPath),
            oldContent: "out var parsed))",
            newContent: "out var value))"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("renames local parsed to value"));
            Assert.That(message, Does.Contain("1 use(s) outside your edit"));
            Assert.That(message, Does.Contain("return parsed * 2;"));
        }
    }

    [Test]
    public async Task ATypoInsideTheSnippet_IsNotAttributedToAnything()
    {
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "introduce a typo inside the snippet",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "return amount - discount;",
            newContent: "return amount - missingName;"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.Facts.OfType<EditNextStep>(), Is.Empty, "an error inside the edit with no unapplied sibling stays a plain compiler error");
            Assert.That(message, Does.Not.Contain("Edit impact"));
            Assert.That(message, Does.Contain("missingName"));
        }
    }

    // Pattern B of the proposal: call 1 (a rename that also names a base interface nobody declared) is rejected; call 2 (the caller file, sent in parallel)
    // uses that interface, which only the rejected call 1 mentions. Call 2 used to get a bare CS0246.
    [Test]
    public async Task ParallelCallerEdit_UsingANameOnlyARejectedSiblingMentions_IsNotToldToWait()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var first = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the calculator and give it a base interface",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public class OrderPricingCalculator",
            newContent: "public class StandardPricingCalculator : IPricingPolicyContract"));
        Assert.That(first.IsError, Is.True, "IPricingPolicyContract is declared nowhere, so call 1 is rejected");

        var second = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "point the caller at the interface",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(CheckoutRelativePath),
            oldContent: "decimal F(OrderPricingCalculator c) => c.CalcDisc(1m, 2m);",
            newContent: "decimal F(IPricingPolicyContract c) => 1m;"));

        Assert.That(second.IsError, Is.True);
        var message = second.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Not.Contain("your other edit of"));
            Assert.That(message, Does.Not.Contain("wait for that edit"));
            Assert.That(message, Does.Not.Contain("batchEdits"));
            Assert.That(message, Does.Contain("IPricingPolicyContract"));
        }
    }

    // The other order of pattern B: the caller edit is checked while the sibling edit is still running (no rejection has been recorded yet). Deterministic:
    // the sibling is held inside its apply by FakeWorkspaceManager.BeforeApply, the caller edit runs to completion, then the sibling is released.
    [Test]
    public async Task ParallelCallerEdit_CheckedWhileTheSiblingIsStillInFlight_GetsAnAttributedNextStep()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int applies = 0;
        workspace.Manager.BeforeApply = async () =>
        {
            if (Interlocked.Increment(ref applies) == 1)
            {
                entered.SetResult();
                await release.Task;
            }
        };

        var siblingTask = TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the calculator and give it a base interface",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "public class OrderPricingCalculator",
            newContent: "public interface IPricingPolicyContract { }\n\n    public class OrderPricingCalculator : IPricingPolicyContract"));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.That(siblingTask.IsCompleted, Is.False, "the sibling must still be in flight, with no rejection recorded yet");

        var caller = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "point the caller at the interface",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(CheckoutRelativePath),
            oldContent: "decimal F(OrderPricingCalculator c) => c.CalcDisc(1m, 2m);",
            newContent: "decimal F(IPricingPolicyContract c) => 1m;"));

        release.SetResult();
        var sibling = await siblingTask;

        Assert.That(sibling.IsError, Is.False, "the sibling declares the interface, so it applies");
        Assert.That(caller.IsError, Is.True);
        var message = caller.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(caller.ErrorData!.Facts.OfType<EditNextStep>().First().Key, Is.EqualTo(EditNextStepKey.Unapplied));
            Assert.That(message, Does.Contain("IPricingPolicyContract is declared nowhere in the solution"));
            Assert.That(message, Does.Contain("your other edit of OrderPricingCalculator.cs"));
        }
    }

    // Two parallel calls that both use a name nobody declares: the rejected one (call 1) only mentions it, so neither call may be told to wait.
    [Test]
    public async Task ParallelCallerEdits_BothUsingTheSameUndeclaredName_GetNoWaitAdvice()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var first = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "add a policy field with a misspelled type",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "var discount = amount * rate;",
            newContent: "IPricingPolicyContrct policy = null!;\n            var discount = amount * rate;"));
        Assert.That(first.IsError, Is.True, "IPricingPolicyContrct is declared nowhere, so call 1 is rejected");

        var second = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "point the caller at the same misspelled type",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(CheckoutRelativePath),
            oldContent: "decimal F(OrderPricingCalculator c) => c.CalcDisc(1m, 2m);",
            newContent: "decimal F(IPricingPolicyContrct c) => 1m;"));

        Assert.That(second.IsError, Is.True);
        var message = second.ErrorData?.Message ?? string.Empty;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Not.Contain("your other edit of"));
            Assert.That(message, Does.Not.Contain("wait for that edit"));
            Assert.That(message, Does.Contain("IPricingPolicyContrct"));
        }
    }

    // Step 3: the verdict list reaches the wire in errorData.structuredDetail (not only as message text), so a harness can assert on it.
    [Test]
    public async Task RejectedRename_CarriesTheVerdictListInStructuredDetail_OnTheWire()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(false);
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the discount method on its declaration only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "CalcDisc(decimal amount, decimal rate)",
            newContent: "CalculateTotal(decimal amount, decimal rate)"));

        Assert.That(result.IsError, Is.True);
        var detail = result.ErrorData?.StructuredDetail?.OfType<EditImpactDetail>().Single();
        Assert.That(detail, Is.Not.Null, "structuredDetail is one {verdicts, diagnostics} item");
        Assert.That(detail!.Verdicts, Has.Count.EqualTo(1));
        Assert.That(detail.Diagnostics.Concat(detail.Verdicts.SelectMany(v => v.BrokenUses)).Any(d => d.Id == "CS1061"), Is.True, "the single path carries its compiler diagnostics too, in a verdict's brokenUses or in diagnostics");
        var verdict = detail.Verdicts[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(verdict.Kind, Is.EqualTo("renamed"));
            Assert.That(verdict.DeclarationKind, Is.EqualTo("method"));
            Assert.That(verdict.OldName, Is.EqualTo("CalcDisc"));
            Assert.That(verdict.NewName, Is.EqualTo("CalculateTotal"));
            Assert.That(verdict.Verdict, Is.EqualTo("breaksUses"));
            Assert.That(verdict.BrokenUseCount, Is.EqualTo(1));
            Assert.That(verdict.BrokenUses.Single().FilePath.ToString(), Does.EndWith("OrderCheckout.cs"));
            var fact = result.ErrorData!.Facts.OfType<EditNextStep>().Single();
            Assert.That((fact.Key, fact.OldName, fact.NewName), Is.EqualTo((EditNextStepKey.RenameBreaksUses, "CalcDisc", "CalculateTotal")));
            Assert.That(fact.DocCommentId, Does.StartWith("M:ContosoOrders.Core.OrderPricingCalculator.CalcDisc("));
            Assert.That(fact.DeclarationFile, Is.EqualTo(new Common.Paths.FilePathWrapper(workspace.PathOf(PricingRelativePath)).ToString()));
            Assert.That(verdict.NextStep, Does.Not.Contain("RenameSymbol"));
            Assert.That(verdict.Location, Does.StartWith("OrderPricingCalculator.cs:"));
        }

        // The wire form: camelCase properties, the verdict named in plain text. The compiler diagnostics ride in verdicts[].brokenUses;
        // the top-level diagnostics key is present but may be empty, since no diagnostic is sent twice.
        var json = System.Text.Json.JsonSerializer.Serialize(result.ErrorData, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
        Assert.That(json, Does.Not.Contain("suggestedTool").And.Contain("\"nextStep\":"));
        Assert.That(json, Does.Contain("\"verdicts\":[{").And.Contain("\"diagnostics\":[").And.Contain("\"brokenUses\":[{").And.Contain("\"verdict\":\"breaksUses\"").And.Contain("\"kind\":\"renamed\"").And.Contain("\"brokenUseCount\":1"));
    }

    [Test]
    public async Task RejectedRename_StructuredDetail_SendsNoDiagnosticTwice()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(false);
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the discount method on its declaration only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "CalcDisc(decimal amount, decimal rate)",
            newContent: "CalculateTotal(decimal amount, decimal rate)"));

        Assert.That(result.IsError, Is.True);
        var detail = result.ErrorData?.StructuredDetail?.OfType<EditImpactDetail>().Single();
        Assert.That(detail, Is.Not.Null, "structuredDetail is one {verdicts, diagnostics} item");
        var carried = detail!.Verdicts.SelectMany(v => v.BrokenUses).ToList();
        Assert.That(carried.Any(d => d.Id == "CS1061"), Is.True, "the CS1061 diagnostic rides in the verdict's brokenUses");
        var twice = detail.Diagnostics.Where(d => carried.Any(c => c.Id == d.Id && c.FilePath.Equals(d.FilePath) && c.StartLine == d.StartLine)).ToList();
        Assert.That(twice, Is.Empty, "no diagnostic is sent in both verdicts[].brokenUses and diagnostics");
    }

    [Test]
    public async Task RejectedBatchRename_CarriesVerdictsBeforeTheCompilerDiagnosticsItAlreadyHad()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(false);
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the discount method inside a batch",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = workspace.PathOf(PricingRelativePath), OldContent = "CalcDisc(decimal amount, decimal rate)", NewContent = "CalculateTotal(decimal amount, decimal rate)" },
            ]));

        Assert.That(result.IsError, Is.True);
        var detail = result.ErrorData?.StructuredDetail?.OfType<EditImpactDetail>().Single();
        Assert.That(detail, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(detail!.Verdicts.Single().Verdict, Is.EqualTo("breaksUses"));
            Assert.That(detail.Diagnostics.Concat(detail.Verdicts.SelectMany(v => v.BrokenUses)).Any(d => d.Id == "CS1061"), Is.True, "the batch path's diagnostics are in the same item, in a verdict's brokenUses or in diagnostics");
        }
    }

    [Test]
    // TODO: SIGNAL-GAP: RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs (WithLiftFinding) the lifted EditImpact verdict is one text line with no typed fields; suggest typed Verdict/Kind/OldName/NewName/BrokenUseCount on the item
    [Category("MessageTextSubject")]
    public async Task LiftedRename_ReportsVerdictLiftedInTheFindings()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "rename the discount method on its declaration only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "CalcDisc(decimal amount, decimal rate)",
            newContent: "CalculateTotal(decimal amount, decimal rate)"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var finding = (((ReplaceSnippetResult)result.SuccessData!).ReplacementResult!.OtherData ?? []).SingleOrDefault(f => f.Source == "EditImpact");
        Assert.That(finding, Is.Not.Null, "a lifted write carries its verdict as a finding");
        Assert.That(finding!.Message, Does.Contain("verdict=lifted").And.Contain("kind=renamed").And.Contain("old=CalcDisc").And.Contain("new=CalculateTotal"));
    }

    [Test]
    public async Task EditThatBreaksNothing_HasNoVerdictFinding()
    {
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "change the body only",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(PricingRelativePath),
            oldContent: "var discount = amount * rate;",
            newContent: "var discount = amount * rate * 2m;"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That((((ReplaceSnippetResult)result.SuccessData!).ReplacementResult!.OtherData ?? []).Any(f => f.Source == "EditImpact"), Is.False);
    }
}
