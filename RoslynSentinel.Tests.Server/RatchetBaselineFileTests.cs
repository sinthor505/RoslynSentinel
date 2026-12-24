using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("Ratchet")]
public sealed class RatchetBaselineFileTests
{
    private static readonly BaselineWording Wording = new(
        "NEW: ",
        "STALE: ",
        "FIX ADVICE",
        "STALE ADVICE",
        "REWRITE ADVICE");

    private string _dir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "RatchetBaselineFileTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Test]
    public void Entries_SkipsCommentsAndBlankLines_KeepsDuplicates()
    {
        var lines = new[] { "# header", "", "  b  ", "   # indented comment", "a", "b" };

        var entries = RatchetBaselineFile.Entries(lines);

        Assert.That(entries, Is.EqualTo(new[] { "b", "a", "b" }));
    }

    [Test]
    public void Load_AbsentFile_IsEmpty()
    {
        var path = Path.Combine(_dir, "absent.txt");

        var entries = RatchetBaselineFile.Load(path);

        Assert.That(entries, Is.Empty);
    }

    [Test]
    public void Compare_NewEntry_IsReportedAsNew()
    {
        var drift = RatchetBaselineFile.Compare(new[] { "x", "y" }, new[] { "x" });

        Assert.That(drift.NewEntries, Is.EqualTo(new[] { "y" }));
        Assert.That(drift.StaleEntries, Is.Empty);
    }

    [Test]
    public void Compare_StaleEntry_IsReportedAsStale()
    {
        var drift = RatchetBaselineFile.Compare(new[] { "x" }, new[] { "x", "z" });

        Assert.That(drift.NewEntries, Is.Empty);
        Assert.That(drift.StaleEntries, Is.EqualTo(new[] { "z" }));
    }

    [Test]
    public void Compare_RepeatedLine_CountsEachOccurrence()
    {
        var added = RatchetBaselineFile.Compare(new[] { "a", "a", "a" }, new[] { "a", "a" });
        var removed = RatchetBaselineFile.Compare(new[] { "a" }, new[] { "a", "a" });

        Assert.That(added.NewEntries, Is.EqualTo(new[] { "a" }));
        Assert.That(added.StaleEntries, Is.Empty);
        Assert.That(removed.NewEntries, Is.Empty);
        Assert.That(removed.StaleEntries, Is.EqualTo(new[] { "a" }));
    }

    [Test]
    public void Compare_IdenticalLists_IsEmpty()
    {
        var drift = RatchetBaselineFile.Compare(new[] { "a", "b" }, new[] { "b", "a" });

        Assert.That(drift.IsEmpty, Is.True);
    }

    [Test]
    public void Describe_EmptyDrift_ReturnsNull()
    {
        var drift = new BaselineDrift(new List<string>(), new List<string>());

        var text = RatchetBaselineFile.Describe(drift, Wording);

        Assert.That(text, Is.Null);
    }

    [Test]
    public void Describe_NamesEachEntryAndEveryWordingPart()
    {
        var drift = new BaselineDrift(new[] { "A.b | primitive" }, new[] { "C.d | object" });

        var text = RatchetBaselineFile.Describe(drift, Wording);

        Assert.That(text, Is.Not.Null);
        var lines = text!.Split(Environment.NewLine);
        Assert.That(lines, Is.EqualTo(new[]
        {
            Wording.NewEntryPrefix + "A.b | primitive",
            Wording.StaleEntryPrefix + "C.d | object",
            Wording.FixAdvice,
            Wording.StaleAdvice,
            Wording.RewriteAdvice,
        }));
    }

    [Test]
    public void Describe_EmptyStaleAdvice_IsSkipped()
    {
        var wording = new BaselineWording("NEW: ", "STALE: ", "FIX ADVICE", string.Empty, "REWRITE ADVICE");
        var drift = new BaselineDrift(new List<string>(), new[] { "C.d | object" });

        var text = RatchetBaselineFile.Describe(drift, wording);

        Assert.That(text, Is.Not.Null);
        var lines = text!.Split(Environment.NewLine);
        Assert.That(lines, Is.EqualTo(new[]
        {
            wording.StaleEntryPrefix + "C.d | object",
            wording.RewriteAdvice,
        }));
    }

    [Test]
    public void TryRewrite_WhenFileIsAbsent_WritesTheLines()
    {
        var path = Path.Combine(_dir, "baseline.txt");
        var lines = new[] { "# header", "a" };

        var result = RatchetBaselineFile.TryRewrite(path, lines);

        Assert.That(result, Is.Null);
        Assert.That(File.ReadAllLines(path), Is.EqualTo(lines));
    }

    [Test]
    public void TryRewrite_WhenOnlyLinesAreRemoved_Rewrites()
    {
        var path = Path.Combine(_dir, "baseline.txt");
        File.WriteAllLines(path, new[] { "# header", "a", "b" });
        var lines = new[] { "# header", "a" };

        var result = RatchetBaselineFile.TryRewrite(path, lines);

        Assert.That(result, Is.Null);
        Assert.That(File.ReadAllLines(path), Is.EqualTo(lines));
    }

    [Test]
    public void TryRewrite_WhenALineWouldBeAdded_RefusesAndLeavesTheFile()
    {
        var path = Path.Combine(_dir, "baseline.txt");
        var original = new[] { "# header", "a" };
        File.WriteAllLines(path, original);

        var result = RatchetBaselineFile.TryRewrite(path, new[] { "# header", "a", "c" });

        Assert.That(result, Is.EqualTo(RatchetBaselineFile.RewriteRefused(path, new[] { "c" })));
        Assert.That(File.ReadAllLines(path), Is.EqualTo(original));
    }

    [Test]
    public void TryRewrite_WhenOneLineIsSwappedForAnother_Refuses()
    {
        var path = Path.Combine(_dir, "baseline.txt");
        var original = new[] { "a" };
        File.WriteAllLines(path, original);

        var result = RatchetBaselineFile.TryRewrite(path, new[] { "b" });

        Assert.That(result, Is.EqualTo(RatchetBaselineFile.RewriteRefused(path, new[] { "b" })));
        Assert.That(File.ReadAllLines(path), Is.EqualTo(original));
    }
}
