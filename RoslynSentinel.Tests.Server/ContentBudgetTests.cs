using System.Text.Json;

using RoslynSentinel.Common.Paging;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// <see cref="ContentBudget"/> tests: wire length of escaped text and the leading-line fit. Budget and threshold are
/// read from <see cref="LargeResultHelper"/> at run time, so no expectation hard-codes a budget number.
/// </summary>
[TestFixture]
[Category("ContentBudget")]
public class ContentBudgetTests
{
    private const int DefaultReserved = 1024;
    private const int LineContentLength = 48;

    private static int Threshold => LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default);

    private static int Budget => LargeResultHelper.BudgetChars(InlineBudgetClass.Default);

    // ---- helpers ----

    /// <summary>A line of LineContentLength characters plus a newline; its wire length is measured, not assumed.</summary>
    private static string Line() => new string('x', LineContentLength) + "\n";

    private static List<string> Lines(int count)
    {
        var lines = new List<string>();
        for (int i = 0; i < count; i++)
        {
            lines.Add(Line());
        }

        return lines;
    }

    private static long PrefixWire(IReadOnlyList<string> lines, int count)
    {
        long total = 0;
        for (int i = 0; i < count && i < lines.Count; i++)
        {
            total += ContentBudget.WireLength(lines[i]);
        }

        return total;
    }

    private static long TotalWire(IReadOnlyList<string> lines) => PrefixWire(lines, lines.Count);

    // ---- WireLength ----

    [Test]
    public void WireLength_EscapedQuotesAndCrLf_CountsEscapedForm()
    {
        const string content = "say \"hi\"\r\n";
        int expected = JsonSerializer.Serialize(content, SentinelToolFactory.WireSerializerOptions).Length - 2;

        Assert.That(ContentBudget.WireLength(content), Is.GreaterThan(content.Length));
        Assert.That(ContentBudget.WireLength(content), Is.EqualTo(expected));
        Assert.That(ContentBudget.WireLength(content, SentinelToolFactory.WireSerializerOptions), Is.EqualTo(expected));
    }

    [Test]
    public void WireLengthDefaultMatchesSdkOptions()
    {
        string[] samples =
        {
            "plain ascii",
            "caf\u00e9 <b> & \u4e2d\u6587 \u0027",
            "say \"hi\"\r\n",
            "\u20ac\U0001F600 tab\there",
            string.Empty,
        };

        foreach (string sample in samples)
        {
            int expected = JsonSerializer.Serialize(sample, SentinelToolFactory.WireSerializerOptions).Length - 2;

            Assert.That(ContentBudget.WireLength(sample), Is.EqualTo(ContentBudget.WireLength(sample, SentinelToolFactory.WireSerializerOptions)));
            Assert.That(ContentBudget.WireLength(sample), Is.EqualTo(expected));
        }
    }

    // ---- FitLineCount ----

    [Test]
    public void FitLineCount_AllLinesWithinThreshold_ReturnsLineCount()
    {
        int count = Math.Max(1, (Threshold - DefaultReserved) / 2 / ContentBudget.WireLength(Line()));
        var lines = Lines(count);

        Assert.That(TotalWire(lines) + DefaultReserved, Is.LessThanOrEqualTo(Threshold));
        Assert.That(ContentBudget.FitLineCount(lines), Is.EqualTo(lines.Count));
    }

    [Test]
    public void FitLineCount_TotalOverThreshold_CutsBelowLineCountWithinCap()
    {
        int lineWire = ContentBudget.WireLength(Line());
        var lines = Lines(Threshold / lineWire + 10);
        long cap = Math.Min(Budget, (long)Threshold - DefaultReserved);

        Assert.That(TotalWire(lines) + DefaultReserved, Is.GreaterThan(Threshold));

        int count = ContentBudget.FitLineCount(lines);

        Assert.That(count, Is.GreaterThan(0));
        Assert.That(count, Is.LessThan(lines.Count));
        Assert.That(PrefixWire(lines, count), Is.LessThanOrEqualTo(cap));
        Assert.That(PrefixWire(lines, count + 1), Is.GreaterThan(cap));
    }

    [Test]
    public void FitLineCount_FirstLineAloneTooLong_ReturnsOneAndFlagsIt()
    {
        var lines = new List<string> { new string('x', Threshold + 10) + "\n", Line(), Line() };

        int count = ContentBudget.FitLineCount(lines, DefaultReserved, out bool longLine);

        Assert.That(count, Is.EqualTo(1));
        Assert.That(longLine, Is.True);
    }

    [Test]
    public void FitLineCount_ReservedCharsOverThreshold_StillAdvancesByOneLine()
    {
        var lines = Lines(3);

        int count = ContentBudget.FitLineCount(lines, Threshold + 100, out bool longLine);

        Assert.That(count, Is.EqualTo(1));
        Assert.That(longLine, Is.True);
        Assert.That(ContentBudget.FitLineCount([], Threshold + 100, out _), Is.EqualTo(0));
    }

    [Test]
    public void FitLineCount_LongLaterLine_CutsBeforeItWithoutFlag()
    {
        var lines = new List<string> { Line(), new string('x', Threshold + 10) + "\n", Line() };

        int count = ContentBudget.FitLineCount(lines, DefaultReserved, out bool longLine);

        Assert.That(count, Is.EqualTo(1));
        Assert.That(longLine, Is.False);
    }

    [Test]
    public void FitLineCount_LargeReservedChars_CutsToThresholdMinusReserved()
    {
        int reserved = Threshold - 200;
        var lines = Lines(10);
        long cap = Math.Min(Budget, (long)Threshold - reserved);

        Assert.That(TotalWire(lines) + reserved, Is.GreaterThan(Threshold));

        int count = ContentBudget.FitLineCount(lines, reserved);

        Assert.That(count, Is.GreaterThan(0));
        Assert.That(count, Is.LessThan(lines.Count));
        Assert.That(PrefixWire(lines, count), Is.LessThanOrEqualTo(cap));
        Assert.That(PrefixWire(lines, count + 1), Is.GreaterThan(cap));
    }
}
