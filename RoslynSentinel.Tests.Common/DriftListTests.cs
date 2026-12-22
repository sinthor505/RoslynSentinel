using NUnit.Framework;

using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// DriftList contract: entries are keyed by FilePathWrapper, so separator spelling and casing variants of one path are one
// entry. Snapshot returns canonical (Absolute) strings in unspecified order. Remove drops only the listed paths; Clear
// empties the list. PathKeys.Of builds a validated key without touching the file system.
[TestFixture]
public class DriftListTests
{
    [Test]
    public void Add_IsCaseAndSeparatorInsensitive()
    {
        var drift = new DriftList();

        drift.Add(PathKeys.Of(@"C:\x\a.cs"));
        drift.Add(PathKeys.Of(@"C:\X\A.CS"));

        Assert.That(drift.Snapshot(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Snapshot_ReturnsBackslashSpelling()
    {
        var drift = new DriftList();

        drift.Add(PathKeys.Of("C:/x/Foo.cs"));

        Assert.That(drift.Snapshot(), Is.EquivalentTo(new[] { @"C:\x\Foo.cs" }));
    }

    [Test]
    public void RemovePaths_ForwardSlashSpelling_RemovesBackslashEntry()
    {
        var drift = new DriftList();
        drift.Add(PathKeys.Of(@"C:\x\Foo.cs"));

        drift.Remove(new[] { PathKeys.Of("C:/x/Foo.cs") });

        Assert.That(drift.Snapshot(), Is.Empty);
    }

    [Test]
    public void RemovePaths_KeepsOtherEntries()
    {
        var drift = new DriftList();
        drift.Add(PathKeys.Of(@"C:\x\a.cs"));
        drift.Add(PathKeys.Of(@"C:\x\b.cs"));
        drift.Add(PathKeys.Of(@"C:\x\c.cs"));

        drift.Remove(new[] { PathKeys.Of(@"C:\x\a.cs"), PathKeys.Of(@"C:\x\c.cs") });

        Assert.That(drift.Snapshot(), Is.EquivalentTo(new[] { @"C:\x\b.cs" }));
    }

    [Test]
    public void Clear_EmptiesTheList()
    {
        var drift = new DriftList();
        drift.Add(PathKeys.Of(@"C:\x\a.cs"));
        drift.Add(PathKeys.Of(@"C:\x\b.cs"));

        drift.Clear();

        Assert.That(drift.Snapshot(), Is.Empty);
    }

    [Test]
    public async Task Snapshot_DuringRemovePaths_NeverMissesAKeptEntry()
    {
        const int iterations = 2000;
        var drift = new DriftList();
        var keep = PathKeys.Of(@"C:\x\keep.cs");
        var churn = PathKeys.Of(@"C:\x\churn.cs");
        drift.Add(keep);

        // Probabilistic guard: a lock-guarded set always passes. The writer re-adds and removes a disjoint path while the
        // test thread takes snapshots; the kept entry must be in every one.
        var writer = Task.Run(() =>
        {
            for (var i = 0; i < iterations; i++)
            {
                drift.Add(churn);
                drift.Remove(new[] { churn });
            }
        });

        for (var i = 0; i < iterations; i++)
        {
            Assert.That(drift.Snapshot(), Does.Contain(@"C:\x\keep.cs"));
        }

        await writer;
    }

    [Test]
    public void PathKeys_Of_NonexistentPath_HasValidatedTrue()
    {
        var key = PathKeys.Of(@"C:\definitely\does\not\exist\x.cs");

        Assert.That(key.Validated, Is.True);
    }
}
