using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

/// <summary>Observed and predicted hint-gap bookkeeping of <see cref="HintGapRecorder"/>.</summary>
public sealed class HintGapRecorderTests
{
    [Test]
    public void Record_RepeatedGap_IncrementsCountLogsOnce()
    {
        var logger = new CapturingLogger<HintGapRecorder>();
        var sut = new HintGapRecorder(logger);
        var tools = new[] { "ToolA" };

        for (var i = 0; i < 3; i++)
        {
            sut.Record("FactA", "keyA", HintGapKind.SurfaceGap, tools, null);
        }

        var snapshot = sut.Snapshot();
        Assert.That(snapshot, Has.Count.EqualTo(1));
        Assert.That(snapshot[0].FactType, Is.EqualTo("FactA"));
        Assert.That(snapshot[0].Key, Is.EqualTo("keyA"));
        Assert.That(snapshot[0].Kind, Is.EqualTo(HintGapKind.SurfaceGap));
        Assert.That(snapshot[0].Count, Is.EqualTo(3));
        Assert.That(logger.WarningCount, Is.EqualTo(1));

        sut.Record("FactA", "keyB", HintGapKind.SurfaceGap, tools, null);

        snapshot = sut.Snapshot();
        Assert.That(snapshot, Has.Count.EqualTo(2));
        Assert.That(snapshot[0].Key, Is.EqualTo("keyA"));
        Assert.That(snapshot[1].Key, Is.EqualTo("keyB"));
        Assert.That(logger.WarningCount, Is.EqualTo(2));
    }

    [Test]
    public void SetPredicted_ReplacesPreviousPredictions()
    {
        var sut = new HintGapRecorder();
        var gapA = new HintGap("FactA", "keyA", HintGapKind.MissingHint, new[] { "ToolA" }, null, 0);
        var gapB = new HintGap("FactB", "keyB", HintGapKind.MissingHint, new[] { "ToolB" }, null, 0);

        sut.SetPredicted(new[] { gapA });
        sut.SetPredicted(new[] { gapB });

        var snapshot = sut.Snapshot();
        Assert.That(snapshot, Has.Count.EqualTo(1));
        Assert.That(snapshot[0].FactType, Is.EqualTo("FactB"));
        Assert.That(snapshot[0].Key, Is.EqualTo("keyB"));
        Assert.That(snapshot[0].Kind, Is.EqualTo(HintGapKind.MissingHint));
        Assert.That(snapshot[0].Count, Is.EqualTo(0));

        sut.Record("FactB", "keyB", HintGapKind.MissingHint, new[] { "ToolB" }, null);

        snapshot = sut.Snapshot();
        Assert.That(snapshot, Has.Count.EqualTo(1));
        Assert.That(snapshot[0].FactType, Is.EqualTo("FactB"));
        Assert.That(snapshot[0].Key, Is.EqualTo("keyB"));
        Assert.That(snapshot[0].Kind, Is.EqualTo(HintGapKind.MissingHint));
        Assert.That(snapshot[0].Count, Is.EqualTo(1));
    }
}
