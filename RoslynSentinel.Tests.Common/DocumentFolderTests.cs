using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// DocumentFolder.FlushPendingFoldsAsync contract: when the watcher has overflowed or no solution is loaded, the flush
// leaves every queued path in the queue for the debounce handler. The paths need not exist; nothing is written to disk.
[TestFixture]
public class DocumentFolderTests
{
    private static string SourcePathUnder(string name) =>
        Path.Combine(Path.GetTempPath(), "DocumentFolderTests", name, "Sample.cs");

    private static DocumentFolder NewFolder(WorkspaceKernel kernel, PendingFoldQueue queue, Func<bool> isWatcherOverflowed) =>
        new(kernel, queue, new WorkspaceLoadTracker(kernel), new FileBaseline(), isWatcherOverflowed, NullLogger<IWorkspaceManager>.Instance);

    [Test]
    public async Task FlushPendingFoldsAsync_WatcherOverflowed_LeavesQueueUntouched()
    {
        using var kernel = new WorkspaceKernel(NullLogger.Instance);
        var queue = new PendingFoldQueue();
        using var workspace = new AdhocWorkspace();
        var solutionPath = Path.Combine(Path.GetTempPath(), "DocumentFolderTests", "overflow", "Sample.sln");
        kernel.PublishForTest(workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), filePath: solutionPath)));
        var folder = NewFolder(kernel, queue, () => true);
        var path = SourcePathUnder("overflow");
        queue.Enqueue(PathKeys.Of(path));

        await folder.FlushPendingFoldsAsync(CancellationToken.None);

        Assert.That(queue.Snapshot().Count, Is.EqualTo(1));
        Assert.That(queue.Contains(PathKeys.Of(path)), Is.True);
    }

    [Test]
    public async Task FlushPendingFoldsAsync_NoSolution_LeavesQueueUntouched()
    {
        using var kernel = new WorkspaceKernel(NullLogger.Instance);
        var queue = new PendingFoldQueue();
        var folder = NewFolder(kernel, queue, () => false);
        var path = SourcePathUnder("no-solution");
        queue.Enqueue(PathKeys.Of(path));

        await folder.FlushPendingFoldsAsync(CancellationToken.None);

        Assert.That(queue.Snapshot().Count, Is.EqualTo(1));
        Assert.That(queue.Contains(PathKeys.Of(path)), Is.True);
    }
}
