using NUnit.Framework;

using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// PendingFoldQueue contract: entries are keyed by FilePathWrapper, so casing and separator variants of one path are one
// entry. Snapshot does not remove; Remove drops only the listed entries and is a no-op for a path already gone; Requeue
// puts entries back. The tests observe the queue only through Snapshot, IsEmpty and Contains.
[TestFixture]
public class PendingFoldQueueTests
{
    [Test]
    public void Enqueue_IsIdempotentAndCaseInsensitive()
    {
        var queue = new PendingFoldQueue();

        queue.Enqueue(PathKeys.Of(@"C:\x\a.cs"));
        queue.Enqueue(PathKeys.Of(@"C:\X\A.CS"));

        Assert.That(queue.Snapshot(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Snapshot_DoesNotRemove()
    {
        var queue = new PendingFoldQueue();
        queue.Enqueue(PathKeys.Of(@"C:\x\a.cs"));

        var first = queue.Snapshot();
        var second = queue.Snapshot();

        Assert.That(first, Has.Count.EqualTo(1));
        Assert.That(second, Has.Count.EqualTo(1));
        Assert.That(queue.Contains(PathKeys.Of(@"C:\x\a.cs")), Is.True);
        Assert.That(queue.IsEmpty, Is.False);
    }

    [Test]
    public void Remove_WhenEntryAlreadyGone_IsANoOp()
    {
        var queue = new PendingFoldQueue();
        queue.Enqueue(PathKeys.Of(@"C:\x\a.cs"));
        queue.Enqueue(PathKeys.Of(@"C:\x\b.cs"));

        queue.Remove(new[] { PathKeys.Of(@"C:\x\never.cs") });
        queue.Remove(new[] { PathKeys.Of(@"C:\x\a.cs") });
        queue.Remove(new[] { PathKeys.Of(@"C:\x\a.cs") });

        Assert.That(queue.Contains(PathKeys.Of(@"C:\x\a.cs")), Is.False);
        Assert.That(queue.Contains(PathKeys.Of(@"C:\x\b.cs")), Is.True);
    }

    [Test]
    public void Remove_OnlySnapshottedEntries_LaterEnqueueStays()
    {
        var queue = new PendingFoldQueue();
        queue.Enqueue(PathKeys.Of(@"C:\x\a.cs"));
        var snapshot = queue.Snapshot();

        queue.Enqueue(PathKeys.Of(@"C:\x\b.cs"));
        queue.Remove(snapshot);

        Assert.That(queue.Contains(PathKeys.Of(@"C:\x\b.cs")), Is.True);
        Assert.That(queue.Contains(PathKeys.Of(@"C:\x\a.cs")), Is.False);
    }

    [Test]
    public void Requeue_RestoresRemovedEntries()
    {
        var queue = new PendingFoldQueue();
        queue.Enqueue(PathKeys.Of(@"C:\x\a.cs"));
        queue.Enqueue(PathKeys.Of(@"C:\x\b.cs"));
        var snapshot = queue.Snapshot();
        queue.Remove(snapshot);

        Assert.That(queue.IsEmpty, Is.True);

        queue.Requeue(snapshot);

        Assert.That(queue.Snapshot(), Has.Count.EqualTo(2));
        Assert.That(queue.Contains(PathKeys.Of(@"C:\x\a.cs")), Is.True);
        Assert.That(queue.Contains(PathKeys.Of(@"C:\x\b.cs")), Is.True);
    }
}
