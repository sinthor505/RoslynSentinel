using RoslynSentinel.Common;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

// Plan_resolver_write_residue Step 9 (T9): a remove that drops attributes reports one OtherData item per
// (target, attribute name) group, Source "ModifyAttribute". These tests assert counts and Source only, never the text.
// They run on an InMemoryWorkspace, like ModifyAttributeBatchTests.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("RefactoringStructuralTools")] // sentinel:auto-category
public class ModifyAttributeRemovalReportTests
{
    private const string FixtureRelativePath = "ContosoOrders.Core/AttributeReportFixture.cs";

    private const string FixtureSource = """
    using System.Diagnostics;

    namespace ContosoOrders.Core;

    [Obsolete]
    public class AttributeReportTarget
    {
    }

    [Obsolete]
    public class AttributeReportOther
    {
    }

    public class AttributeReportMulti
    {
        [Conditional("DEBUG")]
        [Conditional("TRACE")]
        public void Work()
        {
        }
    }
    """;

    private static RefactoringStructuralService BuildTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspaceManager);
    }

    private static List<OtherDataItem> ModifyAttributeItemsOf(AppliedChangeSummary summary) =>
        (summary.OtherData ?? Enumerable.Empty<OtherDataItem>())
        .Where(item => item.Source == "ModifyAttribute")
        .ToList();

    [Test]
    public async Task ModifyAttribute_SingleRemoveAttributePresentOnce_ReportsOneModifyAttributeItemAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.ModifyAttribute(
            reason: "T9 single remove of an attribute present once reports one removal group",
            filePath: workspace.PathOf(FixtureRelativePath),
            targetName: "AttributeReportTarget",
            existingAttribute: "Obsolete",
            action: AttributeModifyAction.remove,
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var items = ModifyAttributeItemsOf((AppliedChangeSummary)result.SuccessData!);
        Assert.That(items, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ModifyAttribute_SingleRemoveSameNameTwice_RemovesBothAndReportsOneGroupItemAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.ModifyAttribute(
            reason: "T9 single remove of a name carried twice reports one group item for both",
            filePath: workspace.PathOf(FixtureRelativePath),
            targetName: "Work",
            existingAttribute: "Conditional",
            action: AttributeModifyAction.remove,
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var newContent = workspace.ReadText(FixtureRelativePath);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(newContent, Does.Not.Contain("Conditional("));
            Assert.That(newContent, Does.Contain("public void Work()"));
        }

        var items = ModifyAttributeItemsOf((AppliedChangeSummary)result.SuccessData!);
        Assert.That(items, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ModifyAttribute_BatchTwoRemovesOnDifferentTargets_ReportsOneItemPerTargetAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var path = workspace.PathOf(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.ModifyAttribute(
            reason: "T9 batch of two removes on different targets reports one item per target",
            batchEdits:
            [
                new AttributeEdit { FilePath = path, TargetName = "AttributeReportTarget", ExistingAttribute = "Obsolete", Action = AttributeModifyAction.remove },
                new AttributeEdit { FilePath = path, TargetName = "AttributeReportOther", ExistingAttribute = "Obsolete", Action = AttributeModifyAction.remove },
            ],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var items = ModifyAttributeItemsOf((AppliedChangeSummary)result.SuccessData!);
        Assert.That(items, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ModifyAttribute_BatchAddOnly_ReportsNoModifyAttributeItemAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var path = workspace.PathOf(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.ModifyAttribute(
            reason: "T9 batch with an add edit only reports no removal item",
            batchEdits:
            [
                new AttributeEdit { FilePath = path, TargetName = "AttributeReportTarget", Action = AttributeModifyAction.add, ExistingAttribute = "Serializable" },
            ],
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var items = ModifyAttributeItemsOf((AppliedChangeSummary)result.SuccessData!);
        Assert.That(items, Is.Empty);
    }

    [Test]
    public async Task ModifyAttribute_SingleAdd_ReportsNoModifyAttributeItemAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.ModifyAttribute(
            reason: "T9 single add reports no removal item",
            filePath: workspace.PathOf(FixtureRelativePath),
            targetName: "AttributeReportOther",
            existingAttribute: "Serializable",
            action: AttributeModifyAction.add,
            dryRun: false, returnDiff: false, cancellationToken: default, autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var items = ModifyAttributeItemsOf((AppliedChangeSummary)result.SuccessData!);
        Assert.That(items, Is.Empty);
    }
}
