using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Server.Advanced.Delivery;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The changed-files payload is refused in both orders on the call context: a detach after a recorded batch, and a recorded batch
/// after an explicit detach of the same name. Both throw <see cref="ArgumentException"/>.
/// </summary>
[TestFixture]
public class ToolCallContextDetachedTests
{
    private static readonly ChangedFile[] RecordedRows = [new("Demo/Edited.cs", "updated text")];

    [TearDown]
    public void TearDown() => OperationContext.Set(null);

    [Test]
    public void Detach_OfChangedFilesAfterARecordedBatch_Throws()
    {
        var context = new ToolCallContext(null, null, "Probe", "test reason", 0);
        OperationContext.Set(context);
        context.RecordChangedFiles(RecordedRows);

        Assert.Throws<ArgumentException>(() => context.Detach(ChangedFile.PayloadName, new List<ChangedFile> { new("Demo/Other.cs", "other text") }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.ChangedFiles, Is.EqualTo(RecordedRows));
            Assert.That(context.Detached, Is.Empty);
        }
    }

    [Test]
    public void RecordChangedFiles_AfterAnExplicitChangedFilesDetach_Throws()
    {
        var context = new ToolCallContext(null, null, "Probe", "test reason", 0);
        OperationContext.Set(context);
        var payload = new List<ChangedFile> { new("Demo/Explicit.cs", "explicit text") };
        context.Detach(ChangedFile.PayloadName, payload);

        Assert.Throws<ArgumentException>(() => context.RecordChangedFiles(RecordedRows));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.ChangedFiles, Is.Empty);
            Assert.That(context.Detached, Has.Count.EqualTo(1));
            Assert.That(context.Detached[0].Name, Is.EqualTo(ChangedFile.PayloadName));
            Assert.That(context.Detached[0].Payload, Is.SameAs(payload));
        }
    }
}
