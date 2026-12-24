using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

// About ModifyModifierTool's code-correctness, so it runs on an InMemoryWorkspace (no temp directory, MSBuild load or disk
// write). See ModifyAttributeBatchTests for the pattern.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("RefactoringStructuralTools")] // sentinel:auto-category
public class ModifyModifierBatchTests
{
    private const string FixtureRelativePath = "ContosoOrders.Core/ModifierBatchFixture.cs";

    private const string FixtureSource = """
    namespace ContosoOrders.Core;

    public class ModifierBatchTargetA
    {
        void MethodOne() { }
    }

    public class ModifierBatchTargetB
    {
        void MethodTwo() { }
    }
    """;

    private static RefactoringStructuralService BuildTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspaceManager);
    }

    [Test]
    public async Task ModifyModifier_BatchTwoEditsSameFile_BothApplyAgainstOriginalSnapshotAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var path = workspace.PathOf(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.ModifyModifier(
            reason: "batch test same file two batchEdits",
            batchEdits:
            [
                new ModifierEdit { FilePath = path, TargetName = "MethodOne", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add },
                new ModifierEdit { FilePath = path, TargetName = "MethodTwo", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add },
            ],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);

        var newContent = workspace.ReadText(FixtureRelativePath);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(newContent, Does.Contain("static void MethodOne"));
            Assert.That(newContent, Does.Contain("static void MethodTwo"));
        }
    }

    [Test]
    public async Task ModifyModifier_BatchAcrossTwoFiles_AppliesBothInOneCallAsync()
    {
        const string secondRelativePath = "ContosoOrders.Core/ModifierBatchFixtureSecond.cs";
        const string secondSource = """
        namespace ContosoOrders.Core;

        public class ModifierBatchTargetC
        {
            void MethodThree() { }
        }
        """;
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource), (secondRelativePath, secondSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.ModifyModifier(
            reason: "batch test across two files",
            batchEdits:
            [
                new ModifierEdit { FilePath = workspace.PathOf(FixtureRelativePath), TargetName = "MethodOne", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add },
                new ModifierEdit { FilePath = workspace.PathOf(secondRelativePath), TargetName = "MethodThree", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add },
            ],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(FixtureRelativePath), Does.Contain("static void MethodOne"));
            Assert.That(workspace.ReadText(secondRelativePath), Does.Contain("static void MethodThree"));
        }
    }

    [Test]
    public async Task ModifyModifier_BatchSameNodeTwice_RejectsWithoutWritingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var path = workspace.PathOf(FixtureRelativePath);
        var originalContent = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.ModifyModifier(
            reason: "batch test same node collision",
            batchEdits:
            [
                new ModifierEdit { FilePath = path, TargetName = "MethodOne", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add },
                new ModifierEdit { FilePath = path, TargetName = "MethodOne", Modifier = NonAccessibilityModifier.@virtual, Action = AddRemoveAction.add },
            ],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(!result.IsError, Is.False);

        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(originalContent), "a same-node collision must not write anything");
    }

    [Test]
    public async Task ModifyModifier_BatchOneEditTargetNotFound_RejectsWholeBatchWithoutWritingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var path = workspace.PathOf(FixtureRelativePath);
        var originalContent = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.ModifyModifier(
            reason: "batch test one edit not found",
            batchEdits:
            [
                new ModifierEdit { FilePath = path, TargetName = "MethodOne", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add },
                new ModifierEdit { FilePath = path, TargetName = "MethodDoesNotExist", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add },
            ],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(!result.IsError, Is.False);

        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(originalContent),
            "one unresolvable edit in a batch must roll back the whole batch, not partially apply it");
    }

    [Test]
    public async Task ModifyModifier_BothEditsAndSingularParamsSupplied_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var path = workspace.PathOf(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.ModifyModifier(
            reason: "batch test both supplied",
            filePath: path,
            targetName: "MethodOne",
            modifier: NonAccessibilityModifier.@static,
            action: AddRemoveAction.add,
            batchEdits: [new ModifierEdit { FilePath = path, TargetName = "MethodTwo", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add }],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.Message, Does.Contain("not both"));
    }

    [Test]
    public async Task ModifyModifier_NeitherEditsNorSingularParamsSupplied_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.ModifyModifier(reason: "batch test neither supplied", dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.Message, Does.Contain("required"));
    }

    [Test]
    public async Task ModifyModifier_EmptyEditsArray_RejectsAsInvalidArgumentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.ModifyModifier(reason: "batch test empty batchEdits", batchEdits: [], dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.Message, Does.Contain("empty"));
    }

    [Test]
    public async Task ModifyModifier_BatchExceedsMaxEditsCap_RejectsBeforeResolvingTargetsAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var path = workspace.PathOf(FixtureRelativePath);

        var edits = Enumerable.Range(0, 21)
            .Select(i => new ModifierEdit { FilePath = path, TargetName = $"NonexistentMethod{i}", Modifier = NonAccessibilityModifier.@static, Action = AddRemoveAction.add })
            .ToList();

        var result = await TestCall.Run(() => tools.ModifyModifier(reason: "batch test over cap", batchEdits: edits, dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.Message, Does.Contain("20"));
    }

    // An omitted enum field would otherwise take the enum's first value and apply an edit nobody asked for.
    [Test]
    public async Task ModifyModifier_BatchEntryOmittingModifierOrAction_RejectsWithoutWritingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var path = workspace.PathOf(FixtureRelativePath);
        var originalContent = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.ModifyModifier(
            reason: "batch test omitted modifier and action",
            batchEdits:
            [
                new ModifierEdit { FilePath = path, TargetName = "MethodOne", Action = AddRemoveAction.add },
                new ModifierEdit { FilePath = path, TargetName = "MethodTwo", Modifier = NonAccessibilityModifier.@static },
            ],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(originalContent));
        }
    }

    [Test]
    public async Task ModifyModifier_BatchOneEditTargetNotFound_KeepsFacts()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var path = workspace.PathOf(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.ModifyModifier(
            reason: "batch test one edit not found keeps facts",
            batchEdits:
            [
                // Not 'static': an add-static edit is a conversion that claims the file, and the batch would then refuse the
                // file before the missing target is looked up. A name with nothing similar in the file gives the NoSimilarName fact.
                new ModifierEdit { FilePath = path, TargetName = "MethodOne", Modifier = NonAccessibilityModifier.@virtual, Action = AddRemoveAction.add },
                new ModifierEdit { FilePath = path, TargetName = "QuuxWidget", Modifier = NonAccessibilityModifier.@virtual, Action = AddRemoveAction.add },
            ],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(result.IsError, Is.True);
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, path);
    }
}
