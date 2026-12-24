using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Server.Advanced.Delivery;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// proposal_side_stores_never_inline.md slice 4: a real apply no longer stores its changed content in a Raw large-result file;
/// ValidateAndApplyHelper.RecordChangedFiles records it on the call's OperationContext as ChangedFiles (the "changedFiles" payload) and the
/// result marshaller stores it (asserted end to end in Tests.Server ToolResultMarshallerDetachedTests).
/// </summary>
[TestFixture]
public class ChangedContentOffloadTests
{
    [SetUp]
    [TearDown]
    public void ResetContext() => OperationContext.Set(null);

    private static ToolCallContext NewContext()
    {
        var context = new ToolCallContext("agent-1", "implementer", "Member", "detach changed files", 0);
        OperationContext.Set(context);
        return context;
    }

    [Test]
    public void RecordChangedFiles_RecordsOnePathAndTextRowPerFile()
    {
        var context = NewContext();
        var changes = new Dictionary<FilePathWrapper, string>
        {
            { new FilePathWrapper("path/to/file1.cs", validated: true), "content1" },
            { new FilePathWrapper("path/to/file2.cs", validated: true), "content2" }
        };

        ValidateAndApplyHelper.RecordChangedFiles(changes);

        var rows = context.ChangedFiles;
        Assert.That(context.Detached, Is.Empty, "recorded on the neutral record, not detached by name");
        Assert.That(rows.Select(r => (r.Path, r.Text)), Is.EquivalentTo(new[]
        {
            ((string)new FilePathWrapper("path/to/file1.cs", validated: true), "content1"),
            ((string)new FilePathWrapper("path/to/file2.cs", validated: true), "content2"),
        }), "the path is the same wire form the ChangedContent dictionary key had");
    }

    [Test]
    public void RecordChangedFiles_SecondBatchInTheSameCall_AppendsToTheSameRecord()
    {
        // QualifyCrefs and the test-category apply run ValidateAndApplyAsync once per project in one tool call.
        var context = NewContext();

        ValidateAndApplyHelper.RecordChangedFiles(new Dictionary<FilePathWrapper, string> { { new FilePathWrapper("a/one.cs", validated: true), "one" } });
        Assert.DoesNotThrow(() => ValidateAndApplyHelper.RecordChangedFiles(new Dictionary<FilePathWrapper, string> { { new FilePathWrapper("b/two.cs", validated: true), "two" } }));

        Assert.That(context.ChangedFiles.Select(r => r.Text), Is.EqualTo(new[] { "one", "two" }));
    }

    [Test]
    public void RecordChangedFiles_NoOperationContext_IsANoOp()
    {
        var changes = new Dictionary<FilePathWrapper, string>
        {
            { new FilePathWrapper("path/to/file1.cs", validated: true), "content1" }
        };

        Assert.DoesNotThrow(() => ValidateAndApplyHelper.RecordChangedFiles(changes));
        Assert.That(OperationContext.Current, Is.Null);
    }

    [Test]
    public void RecordChangedFiles_EmptyChanges_RecordsNothing()
    {
        var context = NewContext();

        ValidateAndApplyHelper.RecordChangedFiles(new Dictionary<FilePathWrapper, string>());

        Assert.That(context.ChangedFiles, Is.Empty);
        Assert.That(context.Detached, Is.Empty);
    }
}
