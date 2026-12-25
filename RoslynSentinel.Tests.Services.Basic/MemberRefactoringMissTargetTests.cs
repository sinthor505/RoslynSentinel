using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Not-found text of the MemberRefactoringEngine target, attribute, modifier and base-type lookups that moved onto MemberRefactoringNotFound
// (plan_not_found_error_orientation, Step 5c sweep slice B2). Each producer is driven through the tool that reaches it: a near-miss
// name gets the ranked "Did you mean" candidate with its retry, an unrelated name gets the no-similar-name fact, and a refused edit writes nothing. The batch forms name the failing entry as batchEdits[i] in the retry. Facts and options
// only: no policy wording, no bare "not found.".
// Producers covered: ChangeAccessibilityAsync, AddModifierAsync, RemoveModifierAsync, AddAttributeAsync, ReplaceAttributeAsync,
// RemoveAttributeAsync (target lookup), ReplaceAttributeAsync (attribute lookup), ApplyModifierBatchAsync, ApplyAttributeBatchAsync,
// ApplyBaseTypeBatchAsync, RemoveModifierAsync (modifier result message), RemoveBaseTypeAsync (base type result message).
// Engine-direct (no tool reaches the site): the near-miss modifier of RemoveModifierAsync. ModifyModifier's modifier parameter is an enum
// (NonAccessibilityModifier), so a misspelt modifier cannot arrive through the tool.
// Not covered, by design of the factory: ModifierMessage and BaseTypeMessage pass no file path, so those two result messages carry the
// no-similar-name fact and the declared names but no file path. RemoveBaseTypeAsync reaches its message only for a type with no
// base list, so it has no near-miss case.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MemberRefactoringMissTargetTests
{
    private const string FileName = "Calc.cs";

    private const string AlienName = "Zzzqqq";

    private const string Fixture = """
        namespace Billing.Orders;

        public class OrderPricingCalculator : IPriced
        {
            [Obsolete]
            public int ComputeTotal(int rate, int tax) => rate + tax;

            public static int ApplyDiscount(int rate) => rate;
        }

        public interface IPriced
        {
        }

        public class PlainHolder
        {
        }
        """;

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
        Assert.That(message, Does.Not.Contain("Cannot edit"), "The old 'Cannot edit: ...' wording is gone.");
    }

    // Text-only routes: the batch forms (BatchDetail), the attribute lookup and the modifier and base-type result messages carry the near name only in this sentence.
    // NOTE: BatchDetail drops its RetryTargetHint facts deliberately, so the batch forms assert the sentence only.
    private static void AssertCandidate(string message, string candidate, string paramName)
    {
        Assert.That(message, Does.Contain($"Did you mean '{candidate}'? Retry with {paramName}: '{candidate}'."));
        AssertFactsAndOptionsOnly(message);
    }

    // A null facts argument marks a route that sets no DeclarationNotFoundHint on its error (the fact is not reachable at this layer).
    private static void AssertNoCandidate(string message, IReadOnlyList<IEngineHint>? facts, string filePath)
    {
        if (facts is null)
        {
            // SIGNAL-GAP: these routes set no Facts (DeclarationNotFoundHint); pin the shared sentence's head until they do.
            Assert.That(message, Does.Contain("similar name"));
        }
        else
        {
            DeclarationNotFoundAssert.HasHint(facts, DeclarationNotFoundHintKey.NoSimilarName, filePath);
        }

        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    private static RefactoringSignatureService SignatureTools(InMemoryWorkspace workspace) =>
        Support.Basic.TestTools.RefactoringSignatureService(workspace.Manager);

    private static RefactoringStructuralService StructuralTools(InMemoryWorkspace workspace) =>
       RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

    private static ModifierEditEngine CreateModifierEditEngine(InMemoryWorkspace workspace)
    {
        return Support.Basic.TestTools.Create<ModifierEditEngine>(workspace.Manager);
    }

    // Runs one refused call: the result is a NotFound error whose text passes the candidate or no-candidate check, and the file is untouched.
    private static async Task AssertMissAsync(Func<InMemoryWorkspace, Task<ResultError?>> call, string? candidate, string paramName, bool factCarried = true)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var error = await call(workspace);
        Assert.That(error, Is.Not.Null, "the call must be refused");
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.NotFound), error.Message);
        var message = error.Message ?? string.Empty;
        if (candidate is null)
        {
            AssertNoCandidate(message, factCarried ? error.Facts : null, workspace.PathOf(FileName));
        }
        else
        {
            AssertCandidate(message, candidate, paramName);
        }

        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    // The near name of a file-wide Target lookup is a RetryTargetHint fact: FailedValue is the name asked for, CorrectedValue the candidate.
    private static void AssertRetryTarget(string message, IReadOnlyList<IEngineHint>? facts, string wanted, string candidate)
    {
        var retry = facts?.OfType<RetryTargetHint>().SingleOrDefault(hint => hint.CorrectedValue == candidate);
        Assert.That(retry, Is.Not.Null, $"A RetryTargetHint offers '{candidate}'.");
        Assert.That(retry!.FailedValue, Is.EqualTo(wanted));
        Assert.That(retry.Selection.Name, Is.EqualTo(candidate));
        AssertFactsAndOptionsOnly(message);
    }

    // Runs one refused Target-lookup call with a near name: the candidate is a RetryTargetHint fact, and the file is untouched.
    private static async Task AssertTargetMissAsync(Func<InMemoryWorkspace, Task<ResultError?>> call, string wanted, string candidate)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var error = await call(workspace);
        Assert.That(error, Is.Not.Null, "the call must be refused");
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.NotFound), error.Message);
        AssertRetryTarget(error.Message ?? string.Empty, error.Facts, wanted, candidate);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    // ---- ChangeAccessibility: ChangeAccessibilityAsync ----

    [Test]
    [Category("RefactoringSignatureTools")]
    public Task ChangeAccessibility_MisspeltTarget_OffersTheNearTargetAndWritesNothingAsync() =>
        AssertTargetMissAsync(w => ServiceError.CaptureAsync(() => SignatureTools(w).ChangeAccessibility(reason: "test message", filePath: w.PathOf(FileName), targetName: "ComputeTotl", accessibility: AccessibilityLevel.@private, autoStage: true)), "ComputeTotl", "ComputeTotal");

    [Test]
    [Category("RefactoringSignatureTools")]
    public Task ChangeAccessibility_NoSimilarTarget_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => SignatureTools(w).ChangeAccessibility(reason: "test message", filePath: w.PathOf(FileName), targetName: AlienName, accessibility: AccessibilityLevel.@private, autoStage: true)), null, "targetName");

    // ---- ModifyModifier add / remove: AddModifierAsync, RemoveModifierAsync (target lookup) ----

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyModifierAdd_MisspeltTarget_OffersTheNearTargetAndWritesNothingAsync() =>
        AssertTargetMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyModifier(reason: "test message", filePath: w.PathOf(FileName), targetName: "ComputeTotl", modifier: NonAccessibilityModifier.@virtual, action: AddRemoveAction.add, autoStage: true)), "ComputeTotl", "ComputeTotal");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyModifierAdd_NoSimilarTarget_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyModifier(reason: "test message", filePath: w.PathOf(FileName), targetName: AlienName, modifier: NonAccessibilityModifier.@virtual, action: AddRemoveAction.add, autoStage: true)), null, "targetName");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyModifierRemove_MisspeltTarget_OffersTheNearTargetAndWritesNothingAsync() =>
        AssertTargetMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyModifier(reason: "test message", filePath: w.PathOf(FileName), targetName: "ApplyDiscont", modifier: NonAccessibilityModifier.@static, action: AddRemoveAction.remove, autoStage: true)), "ApplyDiscont", "ApplyDiscount");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyModifierRemove_NoSimilarTarget_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyModifier(reason: "test message", filePath: w.PathOf(FileName), targetName: AlienName, modifier: NonAccessibilityModifier.@static, action: AddRemoveAction.remove, autoStage: true)), null, "targetName");

    // ---- ModifyModifier remove: RemoveModifierAsync (modifier the target does not carry) ----

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ModifyModifierRemove_ModifierTheTargetLacks_StatesTheDeclaredModifiersAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await StructuralTools(workspace).ModifyModifier(reason: "test message", filePath: workspace.PathOf(FileName), targetName: "ComputeTotal", modifier: NonAccessibilityModifier.@static, action: AddRemoveAction.remove, autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = result as AppliedChangeSummary;
        Assert.That(summary, Is.Not.Null);
        var message = summary!.Description;
        Assert.That(message, Does.Contain("Modifier 'static' was not found in 'ComputeTotal'."));
        Assert.That(message, Does.Contain("similar name"));
        Assert.That(message, Does.Contain("Declared in 'ComputeTotal': public."));
        AssertFactsAndOptionsOnly(message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A no-op edit must not write the file.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task RemoveModifier_MisspeltModifier_OffersTheNearModifierEngineDirectAsync()
    {
        // Engine-direct: the tool's modifier parameter is an enum, so a misspelt modifier cannot reach this site through it.
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var result = await CreateModifierEditEngine(workspace).RemoveModifierAsync(workspace.PathOf(FileName), "ApplyDiscount", "statik");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.AlreadyInTargetState));
        var message = result.Message ?? string.Empty;
        var retry = (RetryInputsHint)result.Facts.Single();
        Assert.That(retry.Set, Is.EqualTo(new Dictionary<string, string> { ["modifier"] = "static" }));
        Assert.That(message, Does.Contain("Declared in 'ApplyDiscount': public, static."));
    }

    // ---- ModifyAttribute add / replace / remove: AddAttributeAsync, ReplaceAttributeAsync, RemoveAttributeAsync (target lookup) ----

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyAttributeAdd_MisspeltTarget_OffersTheNearTargetAndWritesNothingAsync() =>
        AssertTargetMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", filePath: w.PathOf(FileName), targetName: "ComputeTotl", existingAttribute: "Serializable", action: AttributeModifyAction.add, autoStage: true)), "ComputeTotl", "ComputeTotal");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyAttributeAdd_NoSimilarTarget_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", filePath: w.PathOf(FileName), targetName: AlienName, existingAttribute: "Serializable", action: AttributeModifyAction.add, autoStage: true)), null, "targetName");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyAttributeReplace_MisspeltTarget_OffersTheNearTargetAndWritesNothingAsync() =>
        AssertTargetMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", filePath: w.PathOf(FileName), targetName: "ComputeTotl", existingAttribute: "Obsolete", action: AttributeModifyAction.replace, newAttribute: "Obsolete(\"x\")", autoStage: true)), "ComputeTotl", "ComputeTotal");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyAttributeReplace_NoSimilarTarget_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", filePath: w.PathOf(FileName), targetName: AlienName, existingAttribute: "Obsolete", action: AttributeModifyAction.replace, newAttribute: "Obsolete(\"x\")", autoStage: true)), null, "targetName");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyAttributeRemove_MisspeltTarget_OffersTheNearTargetAndWritesNothingAsync() =>
        AssertTargetMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", filePath: w.PathOf(FileName), targetName: "ComputeTotl", existingAttribute: "Obsolete", action: AttributeModifyAction.remove, autoStage: true)), "ComputeTotl", "ComputeTotal");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyAttributeRemove_NoSimilarTarget_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", filePath: w.PathOf(FileName), targetName: AlienName, existingAttribute: "Obsolete", action: AttributeModifyAction.remove, autoStage: true)), null, "targetName");

    // ---- ModifyAttribute replace: ReplaceAttributeAsync (attribute lookup on a located target) ----

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyAttributeReplace_MisspeltAttribute_OffersTheNearAttributeAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", filePath: w.PathOf(FileName), targetName: "ComputeTotal", existingAttribute: "Obsolet", action: AttributeModifyAction.replace, newAttribute: "Obsolete(\"x\")", autoStage: true)), "Obsolete", "existingAttribute");

    [Test]
    [Category("RefactoringStructuralTools")]
    [Category("MessageTextSubject")]
    public Task ModifyAttributeReplace_NoSimilarAttribute_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", filePath: w.PathOf(FileName), targetName: "ComputeTotal", existingAttribute: "Serializable", action: AttributeModifyAction.replace, newAttribute: "Obsolete(\"x\")", autoStage: true)), null, "existingAttribute", factCarried: false);

    [Test]
    [Category("RefactoringStructuralTools")]
    [Category("MessageTextSubject")]
    public Task ModifyAttributeRemove_AbsentAttribute_StatesTheNoCandidateFactAndWritesNothingAsync() =>
    AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", filePath: w.PathOf(FileName), targetName: "ComputeTotal", existingAttribute: "Serializable", action: AttributeModifyAction.remove, autoStage: true)), null, "existingAttribute", factCarried: false);

    // ---- Batch forms: ApplyModifierBatchAsync, ApplyAttributeBatchAsync, ApplyBaseTypeBatchAsync ----

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyModifierBatch_MisspeltTarget_OffersTheNearTargetForTheFailingEntryAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyModifier(reason: "test message", batchEdits:
        [
            new ModifierEdit { FilePath = w.PathOf(FileName), TargetName = "ApplyDiscount", Modifier = NonAccessibilityModifier.@sealed, Action = AddRemoveAction.add },
            new ModifierEdit { FilePath = w.PathOf(FileName), TargetName = "ComputeTotl", Modifier = NonAccessibilityModifier.@virtual, Action = AddRemoveAction.add },
        ], autoStage: true)), "ComputeTotal", "batchEdits[1].targetName");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyModifierBatch_NoSimilarTarget_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyModifier(reason: "test message", batchEdits:
        [
            new ModifierEdit { FilePath = w.PathOf(FileName), TargetName = AlienName, Modifier = NonAccessibilityModifier.@virtual, Action = AddRemoveAction.add },
        ], autoStage: true)), null, "batchEdits[0].targetName");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyAttributeBatch_MisspeltTarget_OffersTheNearTargetForTheFailingEntryAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", batchEdits:
        [
            new AttributeEdit { FilePath = w.PathOf(FileName), TargetName = "ApplyDiscount", Action = AttributeModifyAction.add, ExistingAttribute = "Serializable" },
            new AttributeEdit { FilePath = w.PathOf(FileName), TargetName = "ComputeTotl", Action = AttributeModifyAction.add, ExistingAttribute = "Serializable" },
        ], autoStage: true)), "ComputeTotal", "batchEdits[1].targetName");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyAttributeBatch_NoSimilarTarget_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyAttribute(reason: "test message", batchEdits:
        [
            new AttributeEdit { FilePath = w.PathOf(FileName), TargetName = AlienName, Action = AttributeModifyAction.add, ExistingAttribute = "Serializable" },
        ], autoStage: true)), null, "batchEdits[0].targetName");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyBaseTypeBatch_MisspeltType_OffersTheNearTypeForTheFailingEntryAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyBaseType(reason: "test message", batchEdits:
        [
            new BaseTypeEdit { FilePath = w.PathOf(FileName), TypeName = "PlainHolder", BaseTypeName = "IDisposable", Action = AddRemoveAction.add },
            new BaseTypeEdit { FilePath = w.PathOf(FileName), TypeName = "OrderPricingCalculater", BaseTypeName = "IDisposable", Action = AddRemoveAction.add },
        ], autoStage: true)), "OrderPricingCalculator", "batchEdits[1].typeName");

    [Test]
    [Category("RefactoringStructuralTools")]
    public Task ModifyBaseTypeBatch_NoSimilarType_StatesTheNoCandidateFactAndWritesNothingAsync() =>
        AssertMissAsync(w => ServiceError.CaptureAsync(() => StructuralTools(w).ModifyBaseType(reason: "test message", batchEdits:
        [
            new BaseTypeEdit { FilePath = w.PathOf(FileName), TypeName = AlienName, BaseTypeName = "IDisposable", Action = AddRemoveAction.add },
        ], autoStage: true)), null, "batchEdits[0].typeName");

    // ---- ModifyBaseType remove: RemoveBaseTypeAsync (type without a base list) ----

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ModifyBaseTypeRemove_TypeWithNoBaseList_StatesThatNoBaseTypesAreDeclaredAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await StructuralTools(workspace).ModifyBaseType(reason: "test message", filePath: workspace.PathOf(FileName), typeName: "PlainHolder", baseTypeName: "IPriced", action: AddRemoveAction.remove, autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = result as AppliedChangeSummary;
        Assert.That(summary, Is.Not.Null);
        var message = summary!.Description;
        Assert.That(message, Does.Contain("Base type 'IPriced' was not found in the base list of 'PlainHolder'."));
        Assert.That(message, Does.Contain("No base types are declared in the base list of 'PlainHolder'."));
        AssertFactsAndOptionsOnly(message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A no-op edit must not write the file.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ModifyBaseTypeRemove_BaseListWithoutTheName_ReportsTheMissAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, "public interface IPriced { }\r\npublic class PricedHolder : IPriced { }\r\n"));
        var before = workspace.ReadText(FileName);
        var result = await StructuralTools(workspace).ModifyBaseType(reason: "test message", filePath: workspace.PathOf(FileName), typeName: "PricedHolder", baseTypeName: "IDisposable", action: AddRemoveAction.remove, autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = result as AppliedChangeSummary;
        Assert.That(summary, Is.Not.Null);
        Assert.That(summary!.Description, Does.Contain("Base type 'IDisposable' was not found in the base list of 'PricedHolder'."));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A no-op edit must not write the file.");
    }
}
