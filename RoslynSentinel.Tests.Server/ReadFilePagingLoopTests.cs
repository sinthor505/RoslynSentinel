using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The deterministic replacement for the retired ModelEval ReadFile-only scenario: ReadFile on the 300-method TierRates.cs
/// fixture is followed by nextStartLine alone until none is left, each response going through the real marshaller (mode On).
/// Pins that the file comes back once and whole and that no response is stored as a large result.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class ReadFilePagingLoopTests : LargeResultPagingFixtureBase
{
    protected override string TempDirPrefix => "ReadFileLoop_";

    // Reproduced from LargeResultPagingAgentTests.BuildTierRatesSource (ModelEval cannot be referenced from here): keep the two in step.
    private const int RateMethodCount = 300;
    private const int NeedleMethodNumber = 137;
    private const string NeedleMethodName = "Rate_PlatinumAnnualContract";
    private const string NeedleLiteral = "0.1375m";

    /// <summary>Deterministic TierRates.cs body: 300 one-expression rate methods, the 137th is the Platinum annual-contract needle.</summary>
    private static string BuildTierRatesSource()
    {
        var sb = new StringBuilder();
        sb.Append("namespace ContosoOrders.Core.FixtureHelpers;\r\n\r\n");
        sb.Append("public static class TierRates\r\n{\r\n");
        for (var i = 1; i <= RateMethodCount; i++)
        {
            var isNeedle = i == NeedleMethodNumber;
            var name = isNeedle ? NeedleMethodName : $"Rate_Tier{i:000}_Sku{i:0000}";
            var literal = isNeedle ? NeedleLiteral : $"0.{(i * 37) % 900 + 100:000}m";
            var summary = isNeedle
                ? "Platinum annual-contract rate: applies the platinum annual-contract percentage to the order amount."
                : $"Tier {i:000} SKU {i:0000} rate: applies a fixed percentage to the order amount.";
            sb.Append($"    /// <summary>{summary}</summary>\r\n");
            sb.Append($"    public static decimal {name}(decimal amount)\r\n");
            sb.Append("    {\r\n");
            sb.Append($"        var rate = {literal};\r\n");
            sb.Append("        return amount * rate;\r\n");
            sb.Append("    }\r\n\r\n");
        }

        sb.Append("}\r\n");
        return sb.ToString();
    }

    private static int CountOf(string text, string needle)
    {
        int count = 0;
        for (int at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    // Reads from line 1, passing each response's nextStartLine back as startLine until none is returned.
    private async Task<List<FileSourceResult>> ReadToTheEndAsync(string path, int? endLine = null)
    {
        var marshaller = new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance, () => _tempDir, () => ResultMarshallerMode.On);
        var pages = new List<FileSourceResult>();
        int? next = 1;
        for (int guard = 0; next is int startLine && guard < 100; guard++)
        {
            var read = await ToolCall.RunAsync("test", NullLogger.Instance, () => _tools.ReadFileTool(reason: "test message", path, startLine: guard == 0 && endLine is null ? null : startLine, endLine: endLine));
            Assert.That(read.IsError, Is.False, read.ErrorData?.Message);
            object? marshalled = await marshaller.MarshalAsync("ReadFile", AnyMethod, read, typeof(object), Wire, CancellationToken.None);
            string wireText = marshalled as string ?? JsonSerializer.Serialize(marshalled, Wire.GetTypeInfo(typeof(object)));
            Assert.That(JsonNode.Parse(wireText)!["largeResult"], Is.Null, $"page {guard} must not be stored as a large result");

            var page = (FileSourceResult)read.SuccessData!;
            Assert.That(page.StartLine, Is.EqualTo(startLine), "each page starts at the line asked for");
            pages.Add(page);
            next = page.NextStartLine;
        }

        Assert.That(next, Is.Null, "the chain ends");
        return pages;
    }

    [Test]
    public async Task WholeFileRead_FollowedByNextStartLine_ReturnsTheFileOnce()
    {
        string source = BuildTierRatesSource();
        string path = Path.Combine(_tempDir, "TierRates.cs");
        await File.WriteAllTextAsync(path, source);

        var pages = await ReadToTheEndAsync(path);

        Assert.That(pages, Has.Count.GreaterThan(1), "fixture sanity: the file is over the inline budget");
        string all = string.Concat(pages.Select(p => p.Source));
        Assert.That(all, Is.EqualTo(source), "the pages concatenate to the original file");
        Assert.That(CountOf(all, NeedleMethodName), Is.EqualTo(1));
        Assert.That(CountOf(all, NeedleLiteral), Is.EqualTo(1));
        Assert.That(pages[^1].EndLine, Is.EqualTo(pages[^1].TotalLines));
        for (int i = 1; i < pages.Count; i++)
        {
            Assert.That(pages[i].StartLine, Is.EqualTo(pages[i - 1].EndLine + 1), $"page {i}: no gap, no overlap");
        }
    }

    [Test]
    public async Task LargeRange_FollowedByNextStartLine_EndsAtTheRequestedEndLine()
    {
        const int requestedEnd = 1500;
        string source = BuildTierRatesSource();
        string path = Path.Combine(_tempDir, "TierRates.cs");
        await File.WriteAllTextAsync(path, source);
        List<string> sourceLines = ResultPager.SplitLines(source);
        Assert.That(sourceLines.Count, Is.GreaterThan(requestedEnd), "fixture sanity: the range ends inside the file");

        var pages = await ReadToTheEndAsync(path, requestedEnd);

        Assert.That(pages, Has.Count.GreaterThan(1), "fixture sanity: the range is over the inline budget");
        Assert.That(string.Concat(pages.Select(p => p.Source)), Is.EqualTo(string.Concat(sourceLines.Take(requestedEnd))), "pages cover lines 1..requestedEnd exactly");
        Assert.That(pages[^1].EndLine, Is.EqualTo(requestedEnd));
    }
}
