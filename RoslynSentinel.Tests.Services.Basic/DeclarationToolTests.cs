using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// DeclarationService.Declaration (the DeclarationTool body, slice 4a-1a) merges ModifyModifierTool and ChangeAccessibilityTool behind
// an 'operation' enum and delegates to the same Impl methods, so each operation must behave exactly like its original tool on the
// same input. Parity cases run the original on one InMemoryWorkspace and DeclarationService on a second, identical one, then
// compare outcome and file text.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("DeclarationTools")] // sentinel:auto-category
public class DeclarationToolTests
{
    private const string FixtureRelativePath = "ContosoOrders.Core/DeclarationFixture.cs";

    private const string FixtureSource = """
    namespace ContosoOrders.Core;

    public class DeclarationTarget
    {
        void MethodOne() { }

        void MethodTwo() { }
    }
    """;

    // Source for the attribute and baseType operations: MethodOne carries [Marker], DeclarationTarget implements IMarker.
    private const string RichSource = """
    namespace ContosoOrders.Core;

    public class MarkerAttribute : System.Attribute { }

    public class OtherAttribute : System.Attribute { }

    public interface IMarker { }

    public interface IOther { }

    public class DeclarationTarget : IMarker
    {
        [Marker]
        void MethodOne() { }

        void MethodTwo() { }
    }
    """;

    private sealed record Tools(RefactoringStructuralService Structural, RefactoringSignatureService Signature, DeclarationService Declaration);

    private static Tools BuildTools(IWorkspaceManager workspaceManager)
    {
        var structuralImpl = TestTools.RefactoringStructuralService(workspaceManager);
        var signatureImpl = TestTools.RefactoringSignatureService(workspaceManager);
        return new Tools(structuralImpl, signatureImpl, new DeclarationService(structuralImpl, signatureImpl));
    }

    [TestCase(AddRemoveAction.add, NonAccessibilityModifier.@static, "static void MethodOne")]
    [TestCase(AddRemoveAction.add, NonAccessibilityModifier.@new, "new void MethodOne")]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_Modifier_MatchesModifyModifierAsync(AddRemoveAction action, NonAccessibilityModifier modifier, string expectedText)
    {
        using var original = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        using var merged = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));

        var expected = await TestCall.Run(() => BuildTools(original.Manager).Structural.ModifyModifier(
            reason: "parity original", filePath: original.PathOf(FixtureRelativePath), targetName: "MethodOne", modifier: modifier, action: action,
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));
        var actual = await TestCall.Run(() => BuildTools(merged.Manager).Declaration.Declaration(
            reason: "parity merged", operation: DeclarationOperation.modifier, filePath: merged.PathOf(FixtureRelativePath), targetName: "MethodOne",
            modifier: modifier, action: ToDeclarationAction(action), ct: default, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        AssertSameOutcome(expected, actual, original.ReadText(FixtureRelativePath), merged.ReadText(FixtureRelativePath));
        Assert.That(merged.ReadText(FixtureRelativePath), Does.Contain(expectedText));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_ModifierEditsBatch_MatchesModifyModifierBatchAsync()
    {
        using var original = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        using var merged = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));

        List<ModifierEdit> EditsFor(InMemoryWorkspace ws) =>
        [
            new ModifierEdit { FilePath = ws.PathOf(FixtureRelativePath), TargetName = "MethodOne", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add },
            new ModifierEdit { FilePath = ws.PathOf(FixtureRelativePath), TargetName = "MethodTwo", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add },
        ];

        var expected = await TestCall.Run(() => BuildTools(original.Manager).Structural.ModifyModifier(reason: "parity original", batchEdits: EditsFor(original), dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));
        var actual = await TestCall.Run(() => BuildTools(merged.Manager).Declaration.Declaration(reason: "parity merged", operation: DeclarationOperation.modifier, modifierBatchEdits: EditsFor(merged), ct: default, filePath: null, targetName: null, modifier: null, action: null, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        AssertSameOutcome(expected, actual, original.ReadText(FixtureRelativePath), merged.ReadText(FixtureRelativePath));
        Assert.That(merged.ReadText(FixtureRelativePath), Does.Contain("static void MethodOne").And.Contain("static void MethodTwo"));
    }

    [TestCase(AccessibilityLevel.@public, "public void MethodOne")]
    [TestCase(AccessibilityLevel.@internal, "internal void MethodOne")]
    [TestCase(AccessibilityLevel.protectedInternal, "protected internal void MethodOne")]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task Declaration_Accessibility_MatchesChangeAccessibilityAsync(AccessibilityLevel level, string expectedText)
    {
        using var original = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        using var merged = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));

        var expected = await TestCall.Run(() => BuildTools(original.Manager).Signature.ChangeAccessibility(
            reason: "parity original", filePath: original.PathOf(FixtureRelativePath), targetName: "MethodOne", accessibility: level, cancellationToken: default, autoStage: true));
        var actual = await TestCall.Run(() => BuildTools(merged.Manager).Declaration.Declaration(
            reason: "parity merged", operation: DeclarationOperation.accessibility, filePath: merged.PathOf(FixtureRelativePath), targetName: "MethodOne",
            accessibility: level, ct: default, modifier: null, action: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        AssertSameOutcome(expected, actual, original.ReadText(FixtureRelativePath), merged.ReadText(FixtureRelativePath));
        Assert.That(merged.ReadText(FixtureRelativePath), Does.Contain(expectedText));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task Declaration_Accessibility_TypeTarget_WritesTheTypeAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "type target", operation: DeclarationOperation.accessibility, filePath: workspace.PathOf(FixtureRelativePath), targetName: "DeclarationTarget",
            accessibility: AccessibilityLevel.@internal, ct: default, modifier: null, action: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText(FixtureRelativePath), Does.Contain("internal class DeclarationTarget"));
    }

    [TestCase("class", "public class Holder")]
    [TestCase("constructor", "public Holder()")]
    [Category("RefactoringSignatureTools")]
    public async Task Declaration_Accessibility_TypeAndConstructor_EachCandidateSnippetRetriesAsync(string kind, string expectedText)
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, "internal class Holder\n{\n    private Holder()\n    {\n    }\n}\n"));
        Task<SentinelCallToolResult<AppliedChangeSummary>> Call(string? snippet) => TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "type or constructor", operation: DeclarationOperation.accessibility, filePath: workspace.PathOf(FixtureRelativePath), targetName: "Holder",
            accessibility: AccessibilityLevel.@public, contextSnippet: snippet, ct: default, modifier: null, action: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        var refused = await Call(null);

        Assert.That(refused.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous), refused.ErrorData?.Message);
        var row = refused.ErrorData!.StructuredDetail!.OfType<RoslynSentinel.Common.Lookup.AmbiguousCandidate>().Single(c => c.Kind == kind);
        var retried = await Call(row.Selections!.Select(s => s.ContextSnippet).Single(s => s is not null));

        Assert.That(retried.IsError, Is.False, retried.ErrorData?.Message);
        Assert.That(workspace.ReadText(FixtureRelativePath), Does.Contain(expectedText));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task Declaration_Accessibility_InvalidLevelForTopLevelType_RefusesWithRetryAndDoesNotWriteAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "invalid level", operation: DeclarationOperation.accessibility, filePath: workspace.PathOf(FixtureRelativePath), targetName: "DeclarationTarget",
            accessibility: AccessibilityLevel.@private, ct: default, modifier: null, action: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument), result.ErrorData.Message);
        var retry = result.ErrorData.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
        Assert.That(retry.Set["accessibility"], Is.EqualTo("internal"));
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task Declaration_Accessibility_DryRun_MatchesAndDoesNotWriteAsync()
    {
        using var original = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        using var merged = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));

        var expected = await TestCall.Run(() => BuildTools(original.Manager).Signature.ChangeAccessibility(
            reason: "parity original", filePath: original.PathOf(FixtureRelativePath), targetName: "MethodOne", accessibility: AccessibilityLevel.@public, dryRun: true, cancellationToken: default, autoStage: true));
        var actual = await TestCall.Run(() => BuildTools(merged.Manager).Declaration.Declaration(
            reason: "parity merged", operation: DeclarationOperation.accessibility, filePath: merged.PathOf(FixtureRelativePath), targetName: "MethodOne",
            accessibility: AccessibilityLevel.@public, dryRun: true, ct: default, modifier: null, action: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, returnDiff: false));

        AssertSameOutcome(expected, actual, original.ReadText(FixtureRelativePath), merged.ReadText(FixtureRelativePath));
        Assert.That(merged.ReadText(FixtureRelativePath), Does.Not.Contain("public void MethodOne"));
    }

    [Test]
    public async Task Declaration_Accessibility_MissingTarget_RejectsAsInvalidArgumentNamingTheParamsAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "missing accessibility", operation: DeclarationOperation.accessibility, filePath: workspace.PathOf(FixtureRelativePath), targetName: "MethodOne",
            ct: default, modifier: null, action: null, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("'accessibility'").And.Contain("'filePath'").And.Contain("'targetName'"));
        Assert.That(workspace.ReadText(FixtureRelativePath), Does.Not.Contain("public void MethodOne"));
    }

    [Test]
    public async Task Declaration_Accessibility_WithModifierParams_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "mixed params", operation: DeclarationOperation.accessibility, filePath: workspace.PathOf(FixtureRelativePath), targetName: "MethodOne",
            accessibility: AccessibilityLevel.@public, modifier: NonAccessibilityModifier.@static, ct: default, action: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("does not take 'modifier'"));
    }

    [Test]
    public async Task Declaration_Modifier_WithAccessibilityParam_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "mixed params", operation: DeclarationOperation.modifier, filePath: workspace.PathOf(FixtureRelativePath), targetName: "MethodOne",
            modifier: NonAccessibilityModifier.@static, action: DeclarationAction.add, accessibility: AccessibilityLevel.@public, ct: default, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("does not take 'accessibility'"));
        Assert.That(workspace.ReadText(FixtureRelativePath), Does.Not.Contain("static void MethodOne"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_Modifier_MissingParams_ReturnsTheSameErrorAsModifyModifierAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var expected = await TestCall.Run(() => tools.Structural.ModifyModifier(reason: "missing params", dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));
        var actual = await TestCall.Run(() => tools.Declaration.Declaration(reason: "missing params", operation: DeclarationOperation.modifier, ct: default, filePath: null, targetName: null, modifier: null, action: null, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!actual.IsError, Is.False);
        Assert.That(actual.ErrorData!.ErrorCode, Is.EqualTo(expected.ErrorData!.ErrorCode));
        Assert.That(actual.ErrorData.Message, Is.EqualTo(expected.ErrorData.Message));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_AttributeAdd_MatchesModifyAttributeAsync()
    {
        var text = await AssertParityAsync(
            (t, ws) => TestCall.Run(() => t.Structural.ModifyAttribute(reason: "parity original", filePath: ws.PathOf(FixtureRelativePath), targetName: "MethodTwo", existingAttribute: "Other", action: AttributeModifyAction.add, cancellationToken: default, autoStage: true)),
            (t, ws) => TestCall.Run(() => t.Declaration.Declaration(reason: "parity merged", operation: DeclarationOperation.attribute, filePath: ws.PathOf(FixtureRelativePath), targetName: "MethodTwo", existingAttribute: "Other", action: DeclarationAction.add, ct: default, modifier: null, accessibility: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false)));

        Assert.That(text, Does.Contain("[Other]"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_AttributeReplace_MatchesModifyAttributeAsync()
    {
        var text = await AssertParityAsync(
            (t, ws) => TestCall.Run(() => t.Structural.ModifyAttribute(reason: "parity original", filePath: ws.PathOf(FixtureRelativePath), targetName: "MethodOne", existingAttribute: "Marker", action: AttributeModifyAction.replace, newAttribute: "Other", cancellationToken: default, autoStage: true)),
            (t, ws) => TestCall.Run(() => t.Declaration.Declaration(reason: "parity merged", operation: DeclarationOperation.attribute, filePath: ws.PathOf(FixtureRelativePath), targetName: "MethodOne", existingAttribute: "Marker", action: DeclarationAction.replace, newAttribute: "Other", ct: default, modifier: null, accessibility: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false)));

        Assert.That(text, Does.Contain("[Other]").And.Not.Contain("[Marker]"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_AttributeRemove_MatchesModifyAttributeAsync()
    {
        var text = await AssertParityAsync(
            (t, ws) => TestCall.Run(() => t.Structural.ModifyAttribute(reason: "parity original", filePath: ws.PathOf(FixtureRelativePath), targetName: "MethodOne", existingAttribute: "Marker", action: AttributeModifyAction.remove, cancellationToken: default, autoStage: true)),
            (t, ws) => TestCall.Run(() => t.Declaration.Declaration(reason: "parity merged", operation: DeclarationOperation.attribute, filePath: ws.PathOf(FixtureRelativePath), targetName: "MethodOne", existingAttribute: "Marker", action: DeclarationAction.remove, ct: default, modifier: null, accessibility: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false)));

        Assert.That(text, Does.Not.Contain("[Marker]"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_AttributeBatch_MatchesModifyAttributeBatchAsync()
    {
        List<AttributeEdit> EditsFor(InMemoryWorkspace ws) =>
        [
            new AttributeEdit { FilePath = ws.PathOf(FixtureRelativePath), TargetName = "MethodTwo", ExistingAttribute = "Other", Action = AttributeModifyAction.add },
            new AttributeEdit { FilePath = ws.PathOf(FixtureRelativePath), TargetName = "MethodOne", ExistingAttribute = "Marker", Action = AttributeModifyAction.remove },
        ];

        var text = await AssertParityAsync(
            (t, ws) => TestCall.Run(() => t.Structural.ModifyAttribute(reason: "parity original", batchEdits: EditsFor(ws), cancellationToken: default, autoStage: true)),
            (t, ws) => TestCall.Run(() => t.Declaration.Declaration(reason: "parity merged", operation: DeclarationOperation.attribute, attributeBatchEdits: EditsFor(ws), ct: default, filePath: null, targetName: null, modifier: null, action: null, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false)));

        Assert.That(text, Does.Contain("[Other]").And.Not.Contain("[Marker]"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_BaseTypeAdd_MatchesModifyBaseTypeAsync()
    {
        var text = await AssertParityAsync(
            (t, ws) => TestCall.Run(() => t.Structural.ModifyBaseType(reason: "parity original", filePath: ws.PathOf(FixtureRelativePath), typeName: "DeclarationTarget", baseTypeName: "IOther", action: AddRemoveAction.add, cancellationToken: default, autoStage: true)),
            (t, ws) => TestCall.Run(() => t.Declaration.Declaration(reason: "parity merged", operation: DeclarationOperation.baseType, filePath: ws.PathOf(FixtureRelativePath), typeName: "DeclarationTarget", baseTypeName: "IOther", action: DeclarationAction.add, ct: default, targetName: null, modifier: null, accessibility: null, existingAttribute: null, newAttribute: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false)));

        Assert.That(text, Does.Contain("IMarker, IOther"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_BaseTypeRemove_MatchesModifyBaseTypeAsync()
    {
        var text = await AssertParityAsync(
            (t, ws) => TestCall.Run(() => t.Structural.ModifyBaseType(reason: "parity original", filePath: ws.PathOf(FixtureRelativePath), typeName: "DeclarationTarget", baseTypeName: "IMarker", action: AddRemoveAction.remove, cancellationToken: default, autoStage: true)),
            (t, ws) => TestCall.Run(() => t.Declaration.Declaration(reason: "parity merged", operation: DeclarationOperation.baseType, filePath: ws.PathOf(FixtureRelativePath), typeName: "DeclarationTarget", baseTypeName: "IMarker", action: DeclarationAction.remove, ct: default, targetName: null, modifier: null, accessibility: null, existingAttribute: null, newAttribute: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false)));

        Assert.That(text, Does.Not.Contain("DeclarationTarget : IMarker"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_BaseTypeBatch_MatchesModifyBaseTypeBatchAsync()
    {
        List<BaseTypeEdit> EditsFor(InMemoryWorkspace ws) =>
        [
            new BaseTypeEdit { FilePath = ws.PathOf(FixtureRelativePath), TypeName = "DeclarationTarget", BaseTypeName = "IOther", Action = AddRemoveAction.add },
        ];

        var text = await AssertParityAsync(
            (t, ws) => TestCall.Run(() => t.Structural.ModifyBaseType(reason: "parity original", batchEdits: EditsFor(ws), cancellationToken: default, autoStage: true)),
            (t, ws) => TestCall.Run(() => t.Declaration.Declaration(reason: "parity merged", operation: DeclarationOperation.baseType, baseTypeBatchEdits: EditsFor(ws), ct: default, filePath: null, targetName: null, modifier: null, action: null, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, dryRun: false, returnDiff: false)));

        Assert.That(text, Does.Contain("IMarker, IOther"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task Declaration_AttributeReplaceWithoutNewAttribute_ReturnsTheSameErrorAsModifyAttributeAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));
        var tools = BuildTools(workspace.Manager);

        var expected = await TestCall.Run(() => tools.Structural.ModifyAttribute(reason: "missing newAttribute", filePath: workspace.PathOf(FixtureRelativePath), targetName: "MethodOne", existingAttribute: "Marker", action: AttributeModifyAction.replace, cancellationToken: default, autoStage: true));
        var actual = await TestCall.Run(() => tools.Declaration.Declaration(reason: "missing newAttribute", operation: DeclarationOperation.attribute, filePath: workspace.PathOf(FixtureRelativePath), targetName: "MethodOne", existingAttribute: "Marker", action: DeclarationAction.replace, ct: default, modifier: null, accessibility: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!actual.IsError, Is.False);
        Assert.That(actual.ErrorData!.ErrorCode, Is.EqualTo(expected.ErrorData!.ErrorCode));
        Assert.That(actual.ErrorData.Message, Is.EqualTo(expected.ErrorData.Message));
    }

    [Test]
    public async Task Declaration_Attribute_MissingParams_NamesThemAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "missing params", operation: DeclarationOperation.attribute, filePath: workspace.PathOf(FixtureRelativePath), targetName: "MethodOne", ct: default, modifier: null, action: null, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("'existingAttribute'").And.Contain("'action'").And.Contain("'attributeBatchEdits'"));
    }

    [Test]
    public async Task Declaration_Attribute_WithSingularAndBatch_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "both forms", operation: DeclarationOperation.attribute, filePath: workspace.PathOf(FixtureRelativePath), targetName: "MethodOne",
            existingAttribute: "Marker", action: DeclarationAction.remove, attributeBatchEdits: [new AttributeEdit { FilePath = workspace.PathOf(FixtureRelativePath), TargetName = "MethodOne", ExistingAttribute = "Marker" }],
            ct: default, modifier: null, accessibility: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("not both"));
        Assert.That(workspace.ReadText(FixtureRelativePath), Does.Contain("[Marker]"));
    }

    [Test]
    public async Task Declaration_Attribute_WithModifierParam_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "mixed params", operation: DeclarationOperation.attribute, filePath: workspace.PathOf(FixtureRelativePath), targetName: "MethodOne",
            existingAttribute: "Marker", action: DeclarationAction.remove, modifier: NonAccessibilityModifier.@static, ct: default, accessibility: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("does not take 'modifier'"));
        Assert.That(workspace.ReadText(FixtureRelativePath), Does.Contain("[Marker]"));
    }

    [Test]
    public async Task Declaration_BaseType_MissingParams_NamesThemAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "missing params", operation: DeclarationOperation.baseType, filePath: workspace.PathOf(FixtureRelativePath), ct: default, targetName: null, modifier: null, action: null, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("'typeName'").And.Contain("'baseTypeName'").And.Contain("'baseTypeBatchEdits'"));
    }

    [Test]
    public async Task Declaration_BaseType_WithTargetName_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "wrong name param", operation: DeclarationOperation.baseType, filePath: workspace.PathOf(FixtureRelativePath), targetName: "DeclarationTarget",
            baseTypeName: "IOther", action: DeclarationAction.add, ct: default, modifier: null, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("does not take 'targetName'"));
        Assert.That(workspace.ReadText(FixtureRelativePath), Does.Not.Contain("IOther,"));
    }

    [Test]
    public async Task Declaration_ReplaceAction_OnModifier_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "replace action", operation: DeclarationOperation.modifier, filePath: workspace.PathOf(FixtureRelativePath), targetName: "MethodOne",
            modifier: NonAccessibilityModifier.@static, action: DeclarationAction.replace, ct: default, accessibility: null, existingAttribute: null, newAttribute: null, typeName: null, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("only valid for operation 'attribute'"));
    }

    [Test]
    public async Task Declaration_ReplaceAction_OnBaseType_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));

        var result = await TestCall.Run(() => BuildTools(workspace.Manager).Declaration.Declaration(
            reason: "replace action", operation: DeclarationOperation.baseType, filePath: workspace.PathOf(FixtureRelativePath), typeName: "DeclarationTarget",
            baseTypeName: "IOther", action: DeclarationAction.replace, ct: default, targetName: null, modifier: null, accessibility: null, existingAttribute: null, newAttribute: null, contextSnippet: null, lineBefore: null, lineAfter: null, modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: false, returnDiff: false));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("only valid for operation 'attribute'"));
    }

    // Runs the original tool on one InMemoryWorkspace and DeclarationService on a second identical one, asserts the same outcome
    // and file text, and returns the merged workspace's file text for operation-specific assertions.
    private static async Task<string> AssertParityAsync(
        Func<Tools, InMemoryWorkspace, Task<SentinelCallToolResult<AppliedChangeSummary>>> runOriginal,
        Func<Tools, InMemoryWorkspace, Task<SentinelCallToolResult<AppliedChangeSummary>>> runMerged)
    {
        using var original = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));
        using var merged = InMemoryWorkspace.Create((FixtureRelativePath, RichSource));

        var expected = await runOriginal(BuildTools(original.Manager), original);
        var actual = await runMerged(BuildTools(merged.Manager), merged);

        AssertSameOutcome(expected, actual, original.ReadText(FixtureRelativePath), merged.ReadText(FixtureRelativePath));
        return merged.ReadText(FixtureRelativePath);
    }

    private static DeclarationAction ToDeclarationAction(AddRemoveAction action) =>
        action == AddRemoveAction.add ? DeclarationAction.add : DeclarationAction.remove;

    private static string FileNameOf(FilePathWrapper path) => Path.GetFileName((string)path);

    private static void AssertSameOutcome(
        SentinelCallToolResult<AppliedChangeSummary> expected, SentinelCallToolResult<AppliedChangeSummary> actual, string expectedText, string actualText)
    {
        Assert.That(!expected.IsError, Is.True, expected.ErrorData?.Message);
        Assert.That(!actual.IsError, Is.True, actual.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(actual.SuccessData!.Description, Is.EqualTo(expected.SuccessData!.Description));
            Assert.That(actual.SuccessData.DryRun, Is.EqualTo(expected.SuccessData.DryRun));
            Assert.That(actual.SuccessData.Validated, Is.EqualTo(expected.SuccessData.Validated));
            Assert.That(actual.SuccessData.AffectedFiles.Select(FileNameOf), Is.EqualTo(expected.SuccessData.AffectedFiles.Select(FileNameOf)));
            Assert.That(actualText, Is.EqualTo(expectedText));
        }
    }
}
