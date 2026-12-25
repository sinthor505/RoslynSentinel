using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// proposal_sequence_pager.md slice 6 (Decided 10), end to end: a big result is marshalled by <see cref="ToolResultMarshaller"/>
/// into a temp solution root (mode On), then GetLargeResult pages the stored sequence by unit offset. Also pins that a file
/// stored without a sequence keeps the path flow, and that a sequence page passes back through the marshaller unchanged.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
[NonParallelizable]
public class SequenceLargeResultPagingTests : LargeResultPagingFixtureBase
{
    protected override string TempDirPrefix => "SequencePaging_";

    // Test-only payload shapes (DTO-EXEMPT: fixture data, never on the wire in production). Declared order alpha, beta = the interleave order.
    private sealed record TwoLists(
        List<string> Alpha,
        List<string> Beta,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null);

    private static string? FirstItemSource(JsonNode? envelope) => envelope?["successData"]?["otherData"]?[0]?["source"]?.GetValue<string>();

    private sealed record SourceText(string Source, int StartLine);

    // Runs before the base TearDown; one test reconfigures the process-wide budget.
    [TearDown]
    public void ResetInlineBudget() => InlineBudgetOptions.Configure([]);

    private ToolResultMarshaller Marshaller() =>
        new(NullLogger<ToolResultMarshaller>.Instance, () => _tempDir, () => ResultMarshallerMode.On);

    // One fixed-width record per index so every record is the same size and a page holds a predictable count.
    private static string Record(string prefix, int index) => $"{prefix}-{index:D4}-" + new string('x', 160);

    // Record count that needs at least three pages at the configured default budget.
    private static int RecordCount() => 3 * LargeResultHelper.DefaultBudgetChars / Record("a", 0).Length * 11 / 10;

    private static TwoLists BigTwoLists()
    {
        int total = RecordCount();
        int alpha = total * 3 / 5;
        return new(Enumerable.Range(0, alpha).Select(i => Record("a", i)).ToList(), Enumerable.Range(0, total - alpha).Select(i => Record("b", i)).ToList());
    }

    private static string Line(int i) => $"line {i:D4} " + new string('y', 40) + "\n";

    // Line count that needs at least three pages at the configured default budget.
    private static int LineCount() => 3 * LargeResultHelper.DefaultBudgetChars / Line(0).Length * 11 / 10;

    // Marshals a result in mode On and returns the first response with its resultId.
    private async Task<(string ResultId, JsonObject First)> MarshalAsync(object result)
    {
        object? marshalled = await Marshaller().MarshalAsync("Test", AnyMethod, result, typeof(object), Wire, CancellationToken.None);
        var first = (JsonObject)JsonNode.Parse((string)marshalled!)!;
        string resultId = first["largeResult"]!["resultId"]!.GetValue<string>();
        return (resultId, first);
    }

    private async Task<SentinelCallToolResult<object>> PageAsync(string resultId, int offset, int? limit = null, string? path = null) =>
        await _largeResults.GetLargeResultTool(reason: "test message", resultId: resultId, limit: limit, offset: offset, path: path);

    private static EnvelopePageResult PageOf(SentinelCallToolResult<object> result)
    {
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        return (EnvelopePageResult)result.SuccessData!;
    }

    // The page message (sequence position and next-call hint) is the Info item on the page's OtherData.
    private static OtherDataItem PageInfo(EnvelopePageResult page) =>
        page.OtherData!.Single(i => i.Source == OtherDataItem.Sources.GetLargeResult && i.Severity == FindingSeverity.Info);

    private static List<string> Strings(JsonNode? array) => array is JsonArray a ? a.Select(n => n!.GetValue<string>()).ToList() : [];

    [Test]
    public async Task TwoLists_ChainedToTheEnd_ReturnEveryRecordOnce_Interleaved_WithANextOffsetChain()
    {
        TwoLists source = BigTwoLists();
        var (resultId, first) = await MarshalAsync(new SentinelCallToolResult<TwoLists> { IsError = false, SuccessData = source });
        JsonNode pointer = first["largeResult"]!;
        int total = source.Alpha.Count + source.Beta.Count;
        List<string> alpha = Strings(first["successData"]!["alpha"]);
        List<string> beta = Strings(first["successData"]!["beta"]);
        int nextOffset = pointer["nextOffset"]!.GetValue<int>();
        Assert.That(pointer["returned"]!.GetValue<int>(), Is.EqualTo(alpha.Count + beta.Count));
        Assert.That(nextOffset, Is.EqualTo(alpha.Count + beta.Count), "the first page ends where the cursor starts");

        int pages = 1;
        for (int guard = 0; guard < 100; guard++)
        {
            var result = await PageAsync(resultId, nextOffset);
            EnvelopePageResult page = PageOf(result);
            Assert.That(WireLength(result), Is.LessThanOrEqualTo(PageBudget), "a whole page response must fit the marshaller budget");
            Assert.That(page.Offset, Is.EqualTo(nextOffset));
            Assert.That(page.Total, Is.EqualTo(total));
            Assert.That(page.Unit, Is.EqualTo("records"));
            Assert.That(page.Items, Is.Null);
            Assert.That(page.Text, Is.Null);
            Assert.That(result.NextOffset, Is.Null, "no second cursor at the envelope level");

            JsonNode shape = page.Envelope!["successData"]!;
            List<string> a = Strings(shape["alpha"]);
            List<string> b = Strings(shape["beta"]);
            Assert.That(page.Returned, Is.EqualTo(a.Count + b.Count));
            if (page.Offset + page.Returned <= 2 * source.Beta.Count)
            {
                Assert.That(Math.Abs(a.Count - b.Count), Is.LessThanOrEqualTo(1), "while both lists last, a page alternates between them");
            }

            alpha.AddRange(a);
            beta.AddRange(b);
            pages++;
            if (!page.HasMoreData)
            {
                Assert.That(page.NextOffset, Is.Null, "the last page has no nextOffset");
                Assert.That(result.HasMoreData, Is.False);
                Assert.That(page.OtherData, Has.Some.Matches<OtherDataItem>(i => i.Source == OtherDataItem.Sources.GetLargeResult && i.Severity == FindingSeverity.Info));
                break;
            }

            Assert.That(page.NextOffset, Is.EqualTo(page.Offset + page.Returned));
            Assert.That(result.HasMoreData, Is.True);
            Assert.That(page.OtherData, Has.Some.Matches<OtherDataItem>(i => i.Source == OtherDataItem.Sources.GetLargeResult && i.Severity == FindingSeverity.Info));
            var retry = (RetryInputsHint)page.Facts.Single();
            Assert.That(retry.Set["offset"], Is.EqualTo(page.NextOffset!.Value.ToString()));
            Assert.That(retry.Remove, Is.Empty);
            nextOffset = page.NextOffset!.Value;
        }

        Assert.That(pages, Is.GreaterThan(2), "the fixture must need several pages");
        Assert.That(alpha, Is.EqualTo(source.Alpha), "every alpha record exactly once, in order");
        Assert.That(beta, Is.EqualTo(source.Beta), "every beta record exactly once, in order");
    }

    [Test]
    public async Task NextPage_IsRenderedAsHint()
    {
        var (resultId, first) = await MarshalAsync(new SentinelCallToolResult<TwoLists> { IsError = false, SuccessData = BigTwoLists() });
        int offset = first["largeResult"]!["nextOffset"]!.GetValue<int>();
        var rendering = new RenderingResultMarshaller(Marshaller(), new FactRenderDispatcher(new IFactRenderer[] { new RetryInputsHintRenderer() }), null);

        OperationContext.Set(new ToolCallContext(null, null, "GetLargeResult", null, 0)
        {
            Arguments = new Dictionary<string, JsonElement>
            {
                ["reason"] = JsonSerializer.SerializeToElement("test message"),
                ["resultId"] = JsonSerializer.SerializeToElement(resultId),
                ["offset"] = JsonSerializer.SerializeToElement(offset),
            },
        });
        try
        {
            var result = await PageAsync(resultId, offset);
            string text = (string)(await rendering.MarshalAsync("GetLargeResult", AnyMethod, result, typeof(object), Wire, CancellationToken.None))!;

            var hint = JsonNode.Parse(text)!["hints"]!.AsArray().Single()!;
            Assert.That(hint["tool"]!.GetValue<string>(), Is.EqualTo("GetLargeResult"));
            Assert.That(hint["arguments"]!["offset"]!.GetValue<string>(), Is.EqualTo(PageOf(result).NextOffset!.Value.ToString()));
            Assert.That(hint["arguments"]!["resultId"]!.GetValue<string>(), Is.EqualTo(resultId));
            Assert.That(text.Length, Is.LessThanOrEqualTo(LargeResultHelper.DefaultBudgetChars), "the page budget reserves the hint's size");
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [Test]
    public async Task TextSearch_SummaryOnEveryPage()
    {
        var matches = Enumerable.Range(0, RecordCount())
            .Select(i => new RoslynSentinel.Services.Core.Data.TextSearchMatch(
                new RoslynSentinel.Common.Paths.FilePathWrapper(Path.Combine(_tempDir, $"File{i % 3}.cs"), _tempDir), i + 1, 1, Record("m", i), MatchKind.Literal))
            .ToList();
        var payload = new RoslynSentinel.Services.Core.Data.TextSearchResult(SummarizeListResult.Build(matches, m => m.FilePath.Absolute), matches, RegexPatternValid: null);
        JsonNode fullSummary = JsonSerializer.SerializeToNode(payload.Summary, Wire)!;

        var (resultId, first) = await MarshalAsync(new SentinelCallToolResult<object> { IsError = false, SuccessData = payload });
        var second = PageOf(await PageAsync(resultId, first["largeResult"]!["nextOffset"]!.GetValue<int>()));

        JsonNode firstData = first["successData"]!;
        JsonNode secondData = second.Envelope!["successData"]!;
        Assert.That(JsonNode.DeepEquals(firstData["summary"], fullSummary), Is.True, "page 1 holds the full summary");
        Assert.That(JsonNode.DeepEquals(secondData["summary"], fullSummary), Is.True, "page 2 holds the full summary");
        Assert.That(second.Total, Is.EqualTo(matches.Count), "only the matches are sequence units");
        Assert.That(second.Returned, Is.InRange(1, matches.Count - 1));
        Assert.That(secondData["matches"]!.AsArray(), Has.Count.EqualTo(second.Returned));
        Assert.That(secondData["matches"]![0]!["line"]!.GetValue<int>(), Is.EqualTo(firstData["matches"]!.AsArray().Count + 1), "page 2 continues where page 1 ended");
    }

    [Test]
    public async Task Lines_ChainedToTheEnd_ConcatenateToTheOriginalText()
    {
        string text = string.Concat(Enumerable.Range(0, LineCount()).Select(i => Line(i)));
        var (resultId, first) = await MarshalAsync(new SentinelCallToolResult<SourceText> { IsError = false, SuccessData = new SourceText(text, StartLine: 100) });
        JsonNode pointer = first["largeResult"]!;
        Assert.That(pointer["message"]!.GetValue<string>(), Does.Contain("file lines 100-"));

        var collected = new System.Text.StringBuilder(first["successData"]!["source"]!.GetValue<string>());
        int nextOffset = pointer["nextOffset"]!.GetValue<int>();
        int pages = 1;
        for (int guard = 0; guard < 100; guard++)
        {
            var result = await PageAsync(resultId, nextOffset);
            EnvelopePageResult page = PageOf(result);
            Assert.That(WireLength(result), Is.LessThanOrEqualTo(PageBudget));
            Assert.That(page.Unit, Is.EqualTo("lines"));
            Assert.That(page.Total, Is.EqualTo(LineCount()));
            Assert.That(page.Offset, Is.EqualTo(nextOffset));
            // SIGNAL-GAP: no typed file-line range on EnvelopePageResult for Unit "lines"; the range is only in the page item message
            Assert.That(PageInfo(page).Message, Does.Contain($"(file lines {100 + page.Offset}-{100 + page.Offset + page.Returned - 1})"));
            string chunk = page.Envelope!["successData"]!["source"]!.GetValue<string>();
            Assert.That(chunk.Count(c => c == '\n'), Is.EqualTo(page.Returned), "each unit is one whole line");
            collected.Append(chunk);
            pages++;
            if (!page.HasMoreData)
            {
                Assert.That(page.NextOffset, Is.Null);
                Assert.That(page.OtherData, Has.Some.Matches<OtherDataItem>(i => i.Source == OtherDataItem.Sources.GetLargeResult && i.Severity == FindingSeverity.Info));
                break;
            }

            nextOffset = page.NextOffset!.Value;
        }

        Assert.That(pages, Is.GreaterThan(2));
        Assert.That(collected.ToString(), Is.EqualTo(text), "the pages concatenate to the original text");
    }

    [Test]
    public async Task ReadLikeResult_SecondPage_DescribesItsOwnLines_NotTheWholeResult()
    {
        int count = LineCount();
        string text = string.Concat(Enumerable.Range(0, count).Select(i => Line(i)));
        var data = new
        {
            readScope = new
            {
                lineCount = count,
                isComplete = true,
                returnedFromLine = 100,
                returnedToLine = 99 + count
            },
            startLine = 100,
            endLine = 99 + count,
            source = text,
        };
        var (resultId, first) = await MarshalAsync(new SentinelCallToolResult<object> { IsError = false, SuccessData = data });
        int nextOffset = first["largeResult"]!["nextOffset"]!.GetValue<int>();

        EnvelopePageResult page = PageOf(await PageAsync(resultId, nextOffset));

        JsonNode shape = page.Envelope!["successData"]!;
        JsonNode read = shape["readScope"]!;
        int from = 100 + page.Offset;
        int to = from + page.Returned - 1;
        Assert.That(read["isComplete"]!.GetValue<bool>(), Is.False);
        Assert.That(read["returnedFromLine"]!.GetValue<int>(), Is.EqualTo(from));
        Assert.That(read["returnedToLine"]!.GetValue<int>(), Is.EqualTo(to));
        Assert.That(read["lineCount"]!.GetValue<int>(), Is.EqualTo(count));
        Assert.That(shape["startLine"]!.GetValue<int>(), Is.EqualTo(from));
        Assert.That(shape["endLine"]!.GetValue<int>(), Is.EqualTo(to));
    }

    [Test]
    public async Task ReadLikeResult_WithAChunkedLine_CarriesNoLineNumberItCannotDerive()
    {
        string text = new string('z', 3 * LargeResultHelper.DefaultBudgetChars) + "\n";
        var data = new { readScope = new { isComplete = true, returnedFromLine = 100, returnedToLine = 100 }, startLine = 100, endLine = 100, source = text };
        var (resultId, first) = await MarshalAsync(new SentinelCallToolResult<object> { IsError = false, SuccessData = data });
        int nextOffset = first["largeResult"]!["nextOffset"]!.GetValue<int>();

        EnvelopePageResult page = PageOf(await PageAsync(resultId, nextOffset));

        var firstShape = first["successData"]!.AsObject();
        Assert.That(firstShape["startLine"]!.GetValue<int>(), Is.EqualTo(100), "the first page starts where the result starts");
        Assert.That(firstShape.ContainsKey("endLine"), Is.False);
        var shape = page.Envelope!["successData"]!.AsObject();
        var read = shape["readScope"]!.AsObject();
        Assert.That(read["isComplete"]!.GetValue<bool>(), Is.False);
        Assert.That(read.ContainsKey("returnedFromLine"), Is.False);
        Assert.That(read.ContainsKey("returnedToLine"), Is.False);
        Assert.That(shape.ContainsKey("startLine"), Is.False);
        Assert.That(shape.ContainsKey("endLine"), Is.False);
    }

    [Test]
    public async Task OffsetBeyondTotal_ReturnsAnEmptyCompletePage_NotAnError()
    {
        TwoLists source = BigTwoLists();
        int total = source.Alpha.Count + source.Beta.Count;
        var (resultId, _) = await MarshalAsync(new SentinelCallToolResult<TwoLists> { IsError = false, SuccessData = source });

        var result = await PageAsync(resultId, offset: total + 25);
        EnvelopePageResult page = PageOf(result);

        Assert.That(page.Returned, Is.EqualTo(0));
        Assert.That(page.Total, Is.EqualTo(total));
        Assert.That(page.Offset, Is.EqualTo(total), "the offset is clamped to the end");
        Assert.That(page.HasMoreData, Is.False);
        Assert.That(page.NextOffset, Is.Null);
        Assert.That(result.HasMoreData, Is.False);
        Assert.That(page.OtherData, Has.Some.Matches<OtherDataItem>(i => i.Source == OtherDataItem.Sources.GetLargeResult && i.Severity == FindingSeverity.Info));
        JsonNode shape = page.Envelope!["successData"]!;
        Assert.That(Strings(shape["alpha"]), Is.Empty);
        Assert.That(Strings(shape["beta"]), Is.Empty);
    }

    [Test]
    public async Task LimitSmallerThanAPage_ReturnsExactlyThatManyUnits_AndTheChainStillCoversEverythingOnce()
    {
        TwoLists source = BigTwoLists();
        var (resultId, _) = await MarshalAsync(new SentinelCallToolResult<TwoLists> { IsError = false, SuccessData = source });
        int total = source.Alpha.Count + source.Beta.Count;

        var alpha = new List<string>();
        var beta = new List<string>();
        int offset = 0;
        int pages = 0;
        for (int guard = 0; guard < 100; guard++)
        {
            var result = await PageAsync(resultId, offset, limit: 7);
            EnvelopePageResult page = PageOf(result);
            Assert.That(WireLength(result), Is.LessThanOrEqualTo(PageBudget));
            Assert.That(page.Returned, Is.EqualTo(Math.Min(7, total - offset)), "limit caps the page below what would fit");
            Assert.That(page.Offset, Is.EqualTo(offset));
            JsonNode shape = page.Envelope!["successData"]!;
            alpha.AddRange(Strings(shape["alpha"]));
            beta.AddRange(Strings(shape["beta"]));
            pages++;
            if (!page.HasMoreData)
            {
                break;
            }

            offset = page.NextOffset!.Value;
        }

        Assert.That(pages, Is.EqualTo((total + 6) / 7));
        Assert.That(alpha, Is.EqualTo(source.Alpha));
        Assert.That(beta, Is.EqualTo(source.Beta));
    }

    [Test]
    public async Task PathOnASequenceResult_IsIgnored_WithANoteThatOffsetCountsSequenceUnits()
    {
        TwoLists source = BigTwoLists();
        var (resultId, first) = await MarshalAsync(new SentinelCallToolResult<TwoLists> { IsError = false, SuccessData = source });
        int nextOffset = first["largeResult"]!["nextOffset"]!.GetValue<int>();

        var result = await PageAsync(resultId, nextOffset, path: "successData.alpha");
        EnvelopePageResult page = PageOf(result);

        Assert.That(page.Envelope, Is.Not.Null, "still paged by sequence");
        Assert.That(page.Offset, Is.EqualTo(nextOffset));
        // SIGNAL-GAP: no typed field says the requested path was ignored; the note is only in the page item message
        Assert.That(PageInfo(page).Message, Does.Contain("path 'successData.alpha' was ignored").And.Contain("offset counts records"));
    }

    [Test]
    public async Task FileWithoutASequence_KeepsThePathFlow_IncludingTheEnvelopeLevelCursor()
    {
        // A file written the old way: ResultPager.Fit cuts, StoreEnvelopeAsync records omitted but no Sequence.
        TwoLists source = BigTwoLists();
        string text = JsonSerializer.Serialize(new SentinelCallToolResult<TwoLists> { IsError = false, SuccessData = source }, Wire);
        var (_, omitted) = ResultPager.Fit(JsonNode.Parse(text)!, PageBudget, Wire, successDataType: null);
        var (offloaded, _, storedId) = await LargeResultHelper.StoreEnvelopeAsync(text, _tempDir, CancellationToken.None, omitted);
        Assert.That(offloaded, Is.True);
        string path = omitted[0].Path;

        var result = await PageAsync(storedId!, offset: 0, limit: 20, path: path);
        EnvelopePageResult page = PageOf(result);

        Assert.That(page.Envelope, Is.Null, "path pages are not envelope-shaped");
        Assert.That(page.Path, Is.EqualTo(path));
        Assert.That(page.Unit, Is.EqualTo("items"));
        Assert.That(page.Returned, Is.EqualTo(20));
        Assert.That(page.Items!.Count, Is.EqualTo(20));
        Assert.That(page.NextOffset, Is.EqualTo(20));
        Assert.That(result.NextOffset, Is.EqualTo(20), "path-based pages keep the envelope-level cursor");
        Assert.That(result.HasMoreData, Is.True);
        Assert.That(page.Total, Is.EqualTo(omitted[0].Total));
        Assert.That(WireLength(result), Is.LessThanOrEqualTo(PageBudget));
    }

    [Test]
    public async Task SequencePages_PassBackThroughTheMarshaller_Unchanged_WithoutANewResultId()
    {
        TwoLists source = BigTwoLists();
        var (resultId, first) = await MarshalAsync(new SentinelCallToolResult<TwoLists> { IsError = false, SuccessData = source });
        int total = source.Alpha.Count + source.Beta.Count;
        int firstReturned = first["largeResult"]!["returned"]!.GetValue<int>();

        // Page sizes the budget allows, plus a full-width limit that BuildPage must still shrink to fit the wrapper.
        foreach (int offset in new[] { firstReturned, 0, 37, total - 3 })
        {
            foreach (int? limit in new int?[] { null, 1000 })
            {
                var result = await PageAsync(resultId, offset, limit);
                string expected = JsonSerializer.Serialize(result, Wire.GetTypeInfo(typeof(object)));

                object? marshalled = await Marshaller().MarshalAsync("GetLargeResult", AnyMethod, result, typeof(object), Wire, CancellationToken.None);

                Assert.That(marshalled, Is.EqualTo(expected), $"offset {offset}, limit {limit}: the marshaller must not re-cut a page");
            }
        }

        // The seeded sequence file is the only one: paging stored nothing new.
        var files = Directory.GetFiles(Path.Combine(_tempDir, ".roslynsentinel", "largeresults"), "largeresult_*.json");
        Assert.That(files, Has.Length.EqualTo(1));
    }

    // G1: one unit larger than a page on a GetLargeResult page used to be re-cut by the marshaller (omitted, NEW resultId) and the
    // result fed back into GetLargeResult forever. Now the page is returned as is, under the same resultId, and paging goes on.
    [Test]
    public async Task OversizeRecord_OnAGetLargeResultPage_KeepsTheResultId_AndPagingAdvancesPastIt()
    {
        const int hugeIndex = 5;
        List<string> alphaSource = Enumerable.Range(0, 40).Select(i => i == hugeIndex ? "HUGE-" + new string('h', 20_000) : Record("a", i)).ToList();
        List<string> betaSource = Enumerable.Range(0, 40).Select(i => Record("b", i)).ToList();
        var (resultId, first) = await MarshalAsync(new SentinelCallToolResult<TwoLists> { IsError = false, SuccessData = new TwoLists(alphaSource, betaSource) });
        JsonNode pointer = first["largeResult"]!;
        var alpha = Strings(first["successData"]!["alpha"]);
        var beta = Strings(first["successData"]!["beta"]);
        int nextOffset = pointer["nextOffset"]!.GetValue<int>();
        Assert.That(nextOffset, Is.EqualTo(2 * hugeIndex), "the first page stops before the oversize unit (interleaved: alpha5 is unit 10)");

        bool sawOversizePage = false;
        for (int guard = 0; guard < 100; guard++)
        {
            var result = await PageAsync(resultId, nextOffset);
            EnvelopePageResult page = PageOf(result);
            string expected = JsonSerializer.Serialize(result, Wire.GetTypeInfo(typeof(object)));
            object? marshalled = await Marshaller().MarshalAsync("GetLargeResult", AnyMethod, result, typeof(object), Wire, CancellationToken.None);

            Assert.That(marshalled, Is.EqualTo(expected), $"offset {nextOffset}: the marshaller must return a GetLargeResult page unchanged");
            if (expected.Length > PageBudget)
            {
                sawOversizePage = true;
                Assert.That(page.Returned, Is.EqualTo(1), "an oversize unit goes alone");
                Assert.That(page.NextOffset, Is.EqualTo(nextOffset + 1), "paging advances past it");
                Assert.That(page.OtherData, Has.Some.Matches<OtherDataItem>(i => i.Source == OtherDataItem.Sources.GetLargeResult && i.Severity == FindingSeverity.Caution));
            }

            JsonNode shape = page.Envelope!["successData"]!;
            alpha.AddRange(Strings(shape["alpha"]));
            beta.AddRange(Strings(shape["beta"]));
            if (!page.HasMoreData)
            {
                break;
            }

            nextOffset = page.NextOffset!.Value;
        }

        Assert.That(sawOversizePage, Is.True, "fixture sanity: the chain met the oversize unit");
        Assert.That(alpha, Is.EqualTo(alphaSource));
        Assert.That(beta, Is.EqualTo(betaSource));
        var files = Directory.GetFiles(Path.Combine(_tempDir, ".roslynsentinel", "largeresults"), "largeresult_*.json");
        Assert.That(files, Has.Length.EqualTo(1), "no second resultId was minted while paging past the oversize unit");
    }

    // G12 + G6: GetMethodSource over budget pages by lines (the empty attributes list no longer wins), and the message names the file
    // lines of the text actually returned, which starts at the method's leading comments, not at the method token.
    [Test]
    public async Task GetMethodSource_OverBudget_CutsItsOwnSource_WithCorrectFileLinesWhenTheMethodHasLeadingComments()
    {
        string body = string.Concat(Enumerable.Range(0, 1200).Select(i => $"        x += {i} * factor;\n"));
        string fileText = "namespace N;\npublic class Big\n{\n    // leading comment one\n    // leading comment two\n    /// <summary>docs</summary>\n"
            + "    public int Huge(int x, int factor)\n    {\n" + body + "        return x;\n    }\n}\n";
        string docPath = Path.Combine(_tempDir, "Big.cs");
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(_tempDir, "TestProj.csproj"),
            new[] { ("Big.cs", fileText, docPath) }));

        var read = await ToolCall.RunAsync("test", NullLogger.Instance, () => _tools.GetMethodSourceTool(reason: "test message", docPath, "Huge"));

        Assert.That(read.IsError, Is.False, read.ErrorData?.Message);
        var data = (MethodSourceResult)read.SuccessData!;
        Assert.That(data.Source, Does.StartWith("    // leading comment one"), "Source begins at the leading comments");
        Assert.That(data.ReadScope.ReturnedFromLine, Is.EqualTo(4), "the reported range starts where Source starts, not at line 7");
        Assert.That(data.ReadScope.ContinuationOffset, Is.EqualTo(data.ReadScope.ReturnedToLine + 1));
        Assert.That(data.Source.Count(c => c == '\n') + (data.Source.EndsWith('\n') ? 0 : 1), Is.EqualTo(data.ReadScope.ReturnedToLine - 3));

        object? marshalled = await Marshaller().MarshalAsync("Test", AnyMethod, read, typeof(object), Wire, CancellationToken.None);
        Assert.That(((JsonObject)JsonNode.Parse((string)marshalled!)!).ContainsKey("largeResult"), Is.False);
    }

    // A line over the budget is returned alone by the tool and then paged by the marshaller; the continuation field must
    // still name the line after it.
    [Test]
    public async Task LongFirstLine_StoredAndPagedByTheMarshaller_KeepsTheContinuationLine()
    {
        string longComment = new('x', 2 * LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default));
        string fileText = "namespace N;\npublic class Big\n{\n"
            + $"    public int Huge(int x) // {longComment}\n    {{\n        return x;\n    }}\n}}\n";
        string docPath = Path.Combine(_tempDir, "Big.cs");
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(_tempDir, "TestProj.csproj"),
            new[] { ("Big.cs", fileText, docPath) }));

        var method = await ToolCall.RunAsync("test", NullLogger.Instance, () => _tools.GetMethodSourceTool(reason: "test message", docPath, "Huge"));
        var range = await ToolCall.RunAsync("test", NullLogger.Instance, () => TestTools.WorkspaceTools(_workspaceManager).ReadFileTool(reason: "test message", docPath, startLine: 4));

        var (_, methodWire) = await MarshalAsync(method);
        var (_, rangeWire) = await MarshalAsync(range);

        Assert.That(methodWire["successData"]!["notice"]!.GetValue<string>(), Is.EqualTo(nameof(ReadNotice.LineExceedsBudget)));
        Assert.That(methodWire["successData"]!["readScope"]!["continuationOffset"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(rangeWire["successData"]!["notice"]!.GetValue<string>(), Is.EqualTo(nameof(ReadNotice.LineExceedsBudget)));
        Assert.That(rangeWire["successData"]!["nextStartLine"]!.GetValue<int>(), Is.EqualTo(5));
    }

    // Every value of every property called name, anywhere in the tree.
    private static List<JsonNode?> Occurrences(JsonNode? node, string name)
    {
        var found = new List<JsonNode?>();
        void Walk(JsonNode? current)
        {
            switch (current)
            {
                case JsonObject obj:
                    foreach (var (key, value) in obj)
                    {
                        if (key == name)
                        {
                            found.Add(value);
                        }

                        Walk(value);
                    }

                    break;
                case JsonArray array:
                    foreach (var item in array)
                    {
                        Walk(item);
                    }

                    break;
            }
        }

        Walk(node);
        return found;
    }

    [Test]
    public async Task SequencePage_CarriesOneConsistentCursor_AndNoPagingFieldsFromTheStoredTool()
    {
        var original = new SentinelCallToolResult<TwoLists>
        {
            IsError = false,
            SuccessData = BigTwoLists() with { OtherData = [new("KeptWarning", "keep this warning", FindingSeverity.Caution)] },
            HasMoreData = false,
            NextOffset = 999,
        };
        var (resultId, first) = await MarshalAsync(original);

        // First response: the tool's own paging fields are gone, its item stays, and the one hasMoreData agrees with largeResult.nextOffset.
        Assert.That(first["nextOffset"], Is.Null);
        Assert.That(FirstItemSource(first), Is.EqualTo("KeptWarning"));
        Assert.That(Occurrences(first, "hasMoreData").Select(n => n!.GetValue<bool>()), Is.All.True);
        Assert.That(first["largeResult"]!["nextOffset"], Is.Not.Null);

        // A middle page: every hasMoreData in the whole response is equal, exactly one nextOffset, nothing of the tool's own paging inside.
        int nextOffset = first["largeResult"]!["nextOffset"]!.GetValue<int>();
        var result = await PageAsync(resultId, nextOffset);
        EnvelopePageResult page = PageOf(result);
        Assert.That(page.HasMoreData, Is.True, "the fixture needs a middle page");
        JsonNode wire = JsonSerializer.SerializeToNode(result, Wire.GetTypeInfo(typeof(object)))!;
        var flags = Occurrences(wire, "hasMoreData").Select(n => n!.GetValue<bool>()).ToList();
        Assert.That(flags, Has.Count.EqualTo(2), "the wrapper and the page record, nothing inside the envelope");
        Assert.That(flags.Distinct().Count(), Is.EqualTo(1), "all hasMoreData flags agree");
        Assert.That(Occurrences(wire, "nextOffset"), Has.Count.EqualTo(1), "exactly one nextOffset");
        JsonObject inner = page.Envelope!;
        Assert.That(FirstItemSource(inner), Is.EqualTo("KeptWarning"));

        // The last page: still consistent (all false, no nextOffset at all).
        // The final record is the last page: its offset is the stored count minus one.
        var last = await PageAsync(resultId, offset: RecordCount() - 1);
        JsonNode lastWire = JsonSerializer.SerializeToNode(last, Wire.GetTypeInfo(typeof(object)))!;
        Assert.That(Occurrences(lastWire, "hasMoreData").Select(n => n!.GetValue<bool>()), Is.All.False);
        Assert.That(Occurrences(lastWire, "nextOffset").Where(n => n is not null), Is.Empty);
    }

    [Test]
    public async Task OtherDataItems_AreKeptOnTheCutPages()
    {
        var original = new SentinelCallToolResult<TwoLists>
        {
            IsError = false,
            SuccessData = BigTwoLists() with { OtherData = [new(OtherDataItem.Sources.Search, "3 hidden test hits were not counted.", FindingSeverity.Info)] },
        };
        var (resultId, first) = await MarshalAsync(original);
        Assert.That(FirstItemSource(first), Is.EqualTo(OtherDataItem.Sources.Search));

        var page = PageOf(await PageAsync(resultId, first["largeResult"]!["nextOffset"]!.GetValue<int>()));
        Assert.That(FirstItemSource(page.Envelope), Is.EqualTo(OtherDataItem.Sources.Search));
    }

    [Test]
    public async Task PageFillsConfiguredDefault()
    {
        InlineBudgetOptions.Configure([$"{InlineBudgetOptions.BudgetCharsSetting.Flag}={2 * InlineBudgetOptions.StockBudgetChars}"]);
        Assert.That(LargeResultHelper.DefaultBudgetChars, Is.EqualTo(2 * InlineBudgetOptions.StockBudgetChars), "fixture sanity: the setting took effect");

        // Sized after the configure call, so the data is more than twice the configured budget.
        TwoLists source = BigTwoLists();
        var (resultId, _) = await MarshalAsync(new SentinelCallToolResult<TwoLists> { IsError = false, SuccessData = source });

        var result = await PageAsync(resultId, 0);

        Assert.That(PageOf(result).Returned, Is.GreaterThan(0));
        Assert.That(WireLength(result), Is.GreaterThan(InlineBudgetOptions.StockBudgetChars), "the first page fills the configured default, not the stock one");
        Assert.That(WireLength(result), Is.LessThanOrEqualTo(LargeResultHelper.DefaultBudgetChars), "the first page never exceeds the configured default");
    }
}
