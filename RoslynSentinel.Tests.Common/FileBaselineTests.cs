using System;
using NUnit.Framework;

using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// FileBaseline contract: the hash map and the BOM map are independent; RemoveHash keeps the BOM; Clear empties both maps.
// Keys go through PathKeys, so separator and case variants of one path are one key. Expected writes are fresh while their
// age is below EchoWindow (strict) and are pruned once their timestamp is older than now - EchoWindow (strict). The clock
// is the injected TimeProvider, moved by setting MovingClock.Now; no real time or sleeps are involved.
[TestFixture]
public class FileBaselineTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void RecordHash_AndRecordBom_AreIndependent()
    {
        var baseline = new FileBaseline(new MovingClock(Start));
        var hashPath = PathKeys.Of(@"C:\x\a.cs");
        var bomPath = PathKeys.Of(@"C:\x\b.cs");

        baseline.RecordHash(hashPath, "hash-a");
        baseline.RecordBom(bomPath, true);

        Assert.That(baseline.TryGetHash(hashPath, out var hash), Is.True);
        Assert.That(hash, Is.EqualTo("hash-a"));
        Assert.That(baseline.TryGetBom(hashPath, out _), Is.False);
        Assert.That(baseline.TryGetBom(bomPath, out var hasBom), Is.True);
        Assert.That(hasBom, Is.True);
        Assert.That(baseline.TryGetHash(bomPath, out _), Is.False);
    }

    [Test]
    public void RemoveHash_KeepsBom()
    {
        var baseline = new FileBaseline(new MovingClock(Start));
        var path = PathKeys.Of(@"C:\x\a.cs");

        baseline.RecordHash(path, "hash-a");
        baseline.RecordBom(path, true);

        baseline.RemoveHash(path);

        Assert.That(baseline.TryGetHash(path, out _), Is.False);
        Assert.That(baseline.TryGetBom(path, out var hasBom), Is.True);
        Assert.That(hasBom, Is.True);
    }

    [Test]
    public void Clear_RemovesBothMaps()
    {
        var baseline = new FileBaseline(new MovingClock(Start));
        var path = PathKeys.Of(@"C:\x\a.cs");

        baseline.RecordHash(path, "hash-a");
        baseline.RecordBom(path, true);

        baseline.Clear();

        Assert.That(baseline.TryGetHash(path, out _), Is.False);
        Assert.That(baseline.TryGetBom(path, out _), Is.False);
    }

    [Test]
    public void Keys_AreSeparatorAndCaseInsensitive()
    {
        var baseline = new FileBaseline(new MovingClock(Start));

        baseline.RecordHash(PathKeys.Of("C:/x/Foo.cs"), "hash-foo");

        Assert.That(baseline.TryGetHash(PathKeys.Of(@"C:\X\FOO.CS"), out var hash), Is.True);
        Assert.That(hash, Is.EqualTo("hash-foo"));
    }

    [Test]
    public void ExpectedWrite_FreshInsideWindow_NotFreshAtOrAfterWindow()
    {
        var clock = new MovingClock(Start);
        var baseline = new FileBaseline(clock);
        var path = PathKeys.Of(@"C:\x\a.cs");

        baseline.ExpectWrite(path, "x");

        clock.Now = Start + FileBaseline.EchoWindow - TimeSpan.FromTicks(1);
        Assert.That(baseline.TryGetFreshExpectedWrite(path, out var fresh), Is.True);
        Assert.That(fresh?.Content, Is.EqualTo("x"));

        clock.Now = Start + FileBaseline.EchoWindow;
        Assert.That(baseline.TryGetFreshExpectedWrite(path, out _), Is.False);

        clock.Now = Start + FileBaseline.EchoWindow + TimeSpan.FromTicks(1);
        Assert.That(baseline.TryGetFreshExpectedWrite(path, out _), Is.False);
    }

    [Test]
    public void PruneExpired_RemovesOnlyEntriesOlderThanWindow()
    {
        var clock = new MovingClock(Start);
        var baseline = new FileBaseline(clock);
        var oldPath = PathKeys.Of(@"C:\x\old.cs");
        var youngPath = PathKeys.Of(@"C:\x\young.cs");

        // Old entry recorded at Start, young entry at Start + 3s.
        baseline.ExpectWrite(oldPath, "old");
        clock.Now = Start + TimeSpan.FromSeconds(3);
        baseline.ExpectWrite(youngPath, "young");

        // Old entry's age is exactly the window: neither fresh nor pruned, so it survives.
        clock.Now = Start + FileBaseline.EchoWindow;
        baseline.PruneExpired();

        // Back at Start + 1s: old entry age is 1s (fresh); young entry is timestamped in the future, age is negative (fresh).
        clock.Now = Start + TimeSpan.FromSeconds(1);
        Assert.That(baseline.TryGetFreshExpectedWrite(oldPath, out _), Is.True);
        Assert.That(baseline.TryGetFreshExpectedWrite(youngPath, out _), Is.True);

        // One tick past the window: old entry (Start < cutoff) is pruned; young entry (Start + 3s) is kept.
        clock.Now = Start + FileBaseline.EchoWindow + TimeSpan.FromTicks(1);
        baseline.PruneExpired();

        clock.Now = Start + TimeSpan.FromSeconds(1);
        Assert.That(baseline.TryGetFreshExpectedWrite(oldPath, out _), Is.False);
        Assert.That(baseline.TryGetFreshExpectedWrite(youngPath, out _), Is.True);
    }

    // Hand-written TimeProvider: the test moves Now to advance the clock.
    private sealed class MovingClock : TimeProvider
    {
        public MovingClock(DateTimeOffset start) => Now = start;

        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
