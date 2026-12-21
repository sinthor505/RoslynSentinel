// The diff writers (ApplyDiffTool changesetFormat=diff, ApplyUnifiedDiffTool) apply a large removal and report it as a
// Caution, unlike the files-format size guard (ApplyDiffSizeGuardTests), which refuses.

using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WholeFileWriteTools")] // sentinel:auto-category
public class ApplyDiffLargeRemovalCautionTests
{
    private const string TargetRelativePath = "ContosoOrders.Core/Order.cs";
    private const int PropertyCount = 12;

    private static readonly string TargetContent =
        "namespace ContosoOrders.Core;\r\n\r\npublic class Order\r\n{\r\n"
        + string.Concat(Enumerable.Range(1, PropertyCount).Select(i => Property(i) + "\r\n"))
        + "}\r\n";

    private static string Property(int i) => $"    public int P{i:D2} {{ get; set; }}";

    // Removes the first 'removed' properties; the hunk starts at the class's opening brace (line 4).
    private static string Diff(int removed) =>
        "--- a/Order.cs\n+++ b/Order.cs\n"
        + $"@@ -4,{removed + 2} +4,2 @@\n {{\n"
        + string.Concat(Enumerable.Range(1, removed).Select(i => "-" + Property(i) + "\n"))
        + " " + (removed == PropertyCount ? "}" : Property(removed + 1)) + "\n";

    private static async Task<List<OtherDataItem>> ApplyAndGetLargeRemovalItemsAsync(IWorkspaceManager workspaceManager, string targetFile, bool unified, string diff)
    {
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(workspaceManager);
        var result = unified
            ? await TestCall.Run(() => tools.ApplyUnifiedDiffTool(reason: "test message", action: ProposedChangeAction.apply, filePath: targetFile, unifiedDiff: diff))
            : await TestCall.Run(() => tools.ApplyDiffTool(reason: "test message", changesetFormat: ChangesetFormat.diff, action: ProposedChangeAction.apply, filePath: targetFile, unifiedDiff: diff));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var payload = (ApplyChangesResult)result.SuccessData!;
        return (payload.OtherData ?? []).Where(item => item.Source == OtherDataItem.Sources.LargeRemoval).ToList();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DiffApply_RemovesMostOfTheFile_WritesAndReportsCautionAsync(bool unified)
    {
        using var workspace = InMemoryWorkspace.Create((TargetRelativePath, TargetContent));

        var items = await ApplyAndGetLargeRemovalItemsAsync(workspace.Manager, workspace.PathOf(TargetRelativePath), unified, Diff(PropertyCount));

        Assert.That(items.Select(item => item.Severity), Is.EqualTo(new[] { FindingSeverity.Caution }));
        Assert.That(workspace.ReadText(TargetRelativePath), Does.Not.Contain("P01"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DiffApply_SmallRemoval_WritesWithoutCautionAsync(bool unified)
    {
        using var workspace = InMemoryWorkspace.Create((TargetRelativePath, TargetContent));

        var items = await ApplyAndGetLargeRemovalItemsAsync(workspace.Manager, workspace.PathOf(TargetRelativePath), unified, Diff(1));

        Assert.That(items, Is.Empty);
        Assert.That(workspace.ReadText(TargetRelativePath), Does.Not.Contain("P01"));
    }
}
