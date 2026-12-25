using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

// DeclarationService validates the param subset of the chosen operation before it touches the workspace, so the
// FakeWorkspaceManager (no solution loaded) is enough: a refusal never reaches the composed services. The success
// paths stay covered by DeclarationToolTests (InMemoryWorkspace, internal to this project).
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("DeclarationTools")] // sentinel:auto-category
public class DeclarationServiceTests
{
    private static DeclarationService Build(FakeWorkspaceManager workspaceManager) =>
        new(TestTools.RefactoringStructuralService(workspaceManager), TestTools.RefactoringSignatureService(workspaceManager));

    // Each case supplies one param that belongs to another operation (or leaves a required one out, or asks replace of a
    // non-attribute operation): InvalidArgumentException with the InvalidArgument code, thrown before any workspace access.
    [TestCase(DeclarationOperation.modifier, DeclarationAction.add, AccessibilityLevel.@public, null, null)]
    [TestCase(DeclarationOperation.modifier, DeclarationAction.replace, null, null, null)]
    [TestCase(DeclarationOperation.accessibility, null, AccessibilityLevel.@public, NonAccessibilityModifier.@static, null)]
    [TestCase(DeclarationOperation.accessibility, null, null, null, null)]
    [TestCase(DeclarationOperation.attribute, DeclarationAction.add, null, null, "IFoo")]
    [TestCase(DeclarationOperation.baseType, DeclarationAction.replace, null, null, null)]
    public async Task Declaration_RejectsForeignParams(DeclarationOperation operation, DeclarationAction? action, AccessibilityLevel? accessibility, NonAccessibilityModifier? modifier, string? typeName)
    {
        using var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        var service = Build(workspaceManager);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(() => service.Declaration(
            "foreign params", operation, filePath: "Foo.cs", targetName: "Foo", modifier: modifier, action: action, accessibility: accessibility,
            existingAttribute: null, newAttribute: null, typeName: typeName, baseTypeName: null, contextSnippet: null, lineBefore: null, lineAfter: null,
            modifierBatchEdits: null, attributeBatchEdits: null, baseTypeBatchEdits: null, dryRun: true, returnDiff: false, ct: default));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }
}
