// Fixture tests (no model) for the duplicate-apply no-op on ReplaceSnippet (Batch H4 R1): an identical edit sent twice in one
// turn (action replace, then apply) must not fail "oldContent was not found" after the first call already landed. Runs on
// InMemoryWorkspace (real compile gate, no disk writes). Each test uses its own file path, because AppliedEditMemory is
// process-wide and keyed by full path.
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

[TestFixture]
[Category("WorkspaceTools")]
public class ReplaceSnippetDuplicateApplyTests
{
    private const string Source = """
    namespace ContosoOrders.Core;

    public class Totals
    {
        public int Total() => 1;
    }
    """;

    [Test]
    public async Task SameEditSentTwice_SecondCallIsANoOpSuccessNamingTheFirstChangeId()
    {
        var relativePath = $"DuplicateApply/Totals_{Guid.NewGuid():n}.cs";
        using var workspace = InMemoryWorkspace.Create((relativePath, Source));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var first = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "change the total from 1 to 2",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(relativePath),
            oldContent: "public int Total() => 1;",
            newContent: "public int Total() => 2;"));
        Assert.That(first.IsError, Is.False, first.ErrorData?.Message);
        var afterFirst = workspace.ReadText(relativePath);

        var second = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "send the same edit again in the same turn",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(relativePath),
            oldContent: "public int Total() => 1;",
            newContent: "public int Total() => 2;"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second.IsError, Is.False, second.ErrorData?.Message);
            Assert.That(second.SuccessData?.ReplacementResult?.Summary ?? string.Empty, Does.Contain("already applied"));
            Assert.That(second.SuccessData?.ReplacementResult?.Summary ?? string.Empty, Does.Contain("changeId " + first.SuccessData?.ChangeId));
            Assert.That(second.SuccessData?.ReplacementResult?.NoOpFiles, Is.EquivalentTo(new[] { workspace.PathOf(relativePath) }));
            Assert.That(workspace.ReadText(relativePath), Is.EqualTo(afterFirst));
        }
    }

    [Test]
    public async Task DifferentEditWhoseOldContentIsMissing_StillFailsNotFound()
    {
        var relativePath = $"DuplicateApply/Totals_{Guid.NewGuid():n}.cs";
        using var workspace = InMemoryWorkspace.Create((relativePath, Source));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var first = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "change the total from 1 to 2",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(relativePath),
            oldContent: "public int Total() => 1;",
            newContent: "public int Total() => 2;"));
        Assert.That(first.IsError, Is.False, first.ErrorData?.Message);

        var other = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "edit a line that was never in the file",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(relativePath),
            oldContent: "public int Total() => 7;",
            newContent: "public int Total() => 3;"));

        Assert.That(other.IsError, Is.True);
        Assert.That(other.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound), other.ErrorData.Message);
    }

    [Test]
    public async Task ReplaceSnippet_SameReindentedEditSentTwice_SecondIsNoOpSuccessAsync()
    {
        var relativePath = $"DuplicateApply/Totals_{Guid.NewGuid():n}.cs";
        using var workspace = InMemoryWorkspace.Create((relativePath, Source));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var first = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "change the total from 1 to 2 with tab-indented newContent",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(relativePath),
            oldContent: "public int Total() => 1;",
            newContent: "\t\t\tpublic int Total() => 2;"));
        Assert.That(first.IsError, Is.False, first.ErrorData?.Message);
        var afterFirst = workspace.ReadText(relativePath);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterFirst, Does.Not.Contain("\t"));
            Assert.That(afterFirst, Does.Contain("    public int Total() => 2;"));
        }

        var second = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "send the same tab-indented edit again in the same turn",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(relativePath),
            oldContent: "public int Total() => 1;",
            newContent: "\t\t\tpublic int Total() => 2;"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second.IsError, Is.False, second.ErrorData?.Message);
            Assert.That(second.SuccessData?.ReplacementResult?.Summary ?? string.Empty, Does.Contain("already applied"));
            Assert.That(second.SuccessData?.ReplacementResult?.Summary ?? string.Empty, Does.Contain("changeId " + first.SuccessData?.ChangeId));
            Assert.That(workspace.ReadText(relativePath), Is.EqualTo(afterFirst));
        }
    }

    // Four items in one file: more than the number of calls the applied-edit memory keeps, so the cap must count calls.
    private const string FourMemberSource = """
    namespace ContosoOrders.Core;

    public class Totals
    {
        public int First() => 1;
        public int Second() => 2;
        public int Third() => 3;
        public int Fourth() => 4;
    }
    """;

    private static List<SnippetEdit> FourEdits(string path) =>
    [
        new SnippetEdit { FilePath = path, OldContent = "public int First() => 1;", NewContent = "public int First() => 10;" },
        new SnippetEdit { FilePath = path, OldContent = "public int Second() => 2;", NewContent = "public int Second() => 20;" },
        new SnippetEdit { FilePath = path, OldContent = "public int Third() => 3;", NewContent = "public int Third() => 30;" },
        new SnippetEdit { FilePath = path, OldContent = "public int Fourth() => 4;", NewContent = "public int Fourth() => 40;" },
    ];

    [Test]
    public async Task ReplaceSnippetBatch_SameBatchSentTwice_SecondIsNoOpSuccessAsync()
    {
        var relativePath = $"DuplicateApply/Totals_{Guid.NewGuid():n}.cs";
        using var workspace = InMemoryWorkspace.Create((relativePath, FourMemberSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var first = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "change all four values",
            action: ProposedChangeAction.apply,
            batchEdits: FourEdits(workspace.PathOf(relativePath))));
        Assert.That(first.IsError, Is.False, first.ErrorData?.Message);
        var afterFirst = workspace.ReadText(relativePath);

        var second = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "send the same batch again in the same turn",
            action: ProposedChangeAction.apply,
            batchEdits: FourEdits(workspace.PathOf(relativePath))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second.IsError, Is.False, second.ErrorData?.Message);
            Assert.That(second.SuccessData?.ChangeId, Is.Null);
            Assert.That(second.SuccessData?.ReplacementResult?.SucceededFiles, Is.Empty);
            Assert.That(second.SuccessData?.ReplacementResult?.NoOpFiles, Is.EquivalentTo(new[] { workspace.PathOf(relativePath) }));
            Assert.That(workspace.ReadText(relativePath), Is.EqualTo(afterFirst));
        }
    }

    [Test]
    public async Task ReplaceSnippetBatch_RepeatPlusNeverAppliedItem_StillFailsAndWritesNothingAsync()
    {
        var relativePath = $"DuplicateApply/Totals_{Guid.NewGuid():n}.cs";
        using var workspace = InMemoryWorkspace.Create((relativePath, FourMemberSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var first = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "change all four values",
            action: ProposedChangeAction.apply,
            batchEdits: FourEdits(workspace.PathOf(relativePath))));
        Assert.That(first.IsError, Is.False, first.ErrorData?.Message);
        var afterFirst = workspace.ReadText(relativePath);

        var edits = FourEdits(workspace.PathOf(relativePath));
        edits.Add(new SnippetEdit { FilePath = workspace.PathOf(relativePath), OldContent = "public int Fifth() => 5;", NewContent = "public int Fifth() => 50;" });
        var second = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "repeat the batch with one item that was never applied",
            action: ProposedChangeAction.apply,
            batchEdits: edits));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second.IsError, Is.True);
            Assert.That(second.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound), second.ErrorData?.Message);
            Assert.That(workspace.ReadText(relativePath), Is.EqualTo(afterFirst));
        }
    }
}
