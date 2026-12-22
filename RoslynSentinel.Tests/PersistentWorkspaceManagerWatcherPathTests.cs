using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests;

[TestFixture]
[Category("PersistentWorkspaceManagerWatcherPath")]
public class PersistentWorkspaceManagerWatcherPathTests
{
    [TestCase(@"C:\repo\Proj\obj\Debug\x.cs")]
    [TestCase(@"C:\repo\Proj\bin\Debug\x.cs")]
    [TestCase(@"C:\repo\Proj\.git\HEAD")]
    [TestCase(@"C:\repo\Proj\.vs\slnx.v17\x.cs")]
    [TestCase(@"C:\repo\Proj\node_modules\pkg\x.js")]
    [TestCase(@"C:\repo\Worktree\clone\A.cs")]
    [TestCase(@"C:/repo/Proj/obj/Debug/x.cs")]
    [TestCase(@"C:/repo/BIN/x.cs")]
    [TestCase(@"C:\repo\OBJ\x.cs")]
    [TestCase(@"C:\repo\worktree\clone\A.cs")]
    [TestCase(@"C:/repo/.GIT/x.cs")]
    [TestCase(@"C:/repo/Node_Modules/x.js")]
    public void IsIgnoredWatcherPath_DirectorySegmentIsIgnoredName_ReturnsTrue(string fullPath)
    {
        Assert.That(WatcherPathFilters.IsIgnoredWatcherPath(fullPath), Is.True);
    }

    [TestCase(@"C:\repo\Proj\Foo.cs")]
    [TestCase(@"C:\repo\Proj\obj.cs")]
    [TestCase(@"C:\repo\Proj\Worktree.cs")]
    [TestCase(@"C:\repo\binary\x.cs")]
    [TestCase(@"C:\repo\objects\x.cs")]
    [TestCase(@"C:\repo\MyWorktree\x.cs")]
    public void IsIgnoredWatcherPath_NotIgnoredPath_ReturnsFalse(string fullPath)
    {
        Assert.That(WatcherPathFilters.IsIgnoredWatcherPath(fullPath), Is.False);
    }

    [Test]
    public void ComputeOutOfTreeRoots_DedupesToShortestAncestor_SkipsInTree()
    {
        var roots = WatcherPathFilters.ComputeOutOfTreeRoots(
            @"C:\sol\App",
            new[]
            {
            @"C:\sol\App\A",         // in the solution tree: skipped
            @"C:\shared\Lib\",       // trailing separator is trimmed
            @"C:\shared\Lib\Sub",    // nested in Lib: dropped
            @"C:\other\X",
            @"C:\SHARED\LIB",        // case-only duplicate of Lib: dropped
            @"C:\shared\Lib2",       // shares a name prefix with Lib but is not under it: kept
            });

        Assert.That(roots, Is.EqualTo(new[] { @"C:\shared\Lib", @"C:\other\X", @"C:\shared\Lib2" }));
    }
}
