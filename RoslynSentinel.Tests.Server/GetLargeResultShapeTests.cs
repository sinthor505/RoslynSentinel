using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol;

using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The GetLargeResult path read under the single-data wire shape: a data.&lt;x&gt; path is mapped back to successData.&lt;x&gt;
/// before the stored result is read, so the page holds the same items as the default-shape call.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")]
// Writes WireShapeOptions through Configure (a static startup setting); not parallel-safe with other shape fixtures.
[NonParallelizable]
public class GetLargeResultShapeTests : LargeResultPagingFixtureBase
{
    protected override string TempDirPrefix => "GetLargeResultShape_";

    private sealed record Records(List<string> Items);

    [TearDown]
    public void RestoreWireShape() => WireShapeOptions.Configure([]);

    // One fixed-width record per index so the page size is predictable.
    private static string Record(int index) => $"record-{index:D4}-" + new string('x', 160);

    // Record count that needs at least three pages at the configured default budget.
    private static Records BigRecords()
    {
        int count = 3 * LargeResultHelper.DefaultBudgetChars / Record(0).Length * 11 / 10;
        return new Records(Enumerable.Range(0, count).Select(Record).ToList());
    }

    // Stores an oversize result the way the paging fixture does for a file without a sequence and returns its resultId.
    private async Task<string> StoreAsync(Records source)
    {
        string text = JsonSerializer.Serialize(new SentinelCallToolResult<Records> { IsError = false, SuccessData = source }, Wire);
        var (_, omitted) = ResultPager.Fit(JsonNode.Parse(text)!, PageBudget, Wire, successDataType: null);
        var (offloaded, _, storedId) = await LargeResultHelper.StoreEnvelopeAsync(text, _tempDir, CancellationToken.None, omitted);
        Assert.That(offloaded, Is.True);
        return storedId!;
    }

    private async Task<SentinelCallToolResult<object>> PageAsync(string resultId, int offset, int? limit, string path) =>
        await _largeResults.GetLargeResultTool(reason: "test message", resultId: resultId, limit: limit, offset: offset, path: path);

    private static EnvelopePageResult PageOf(SentinelCallToolResult<object> result)
    {
        Assert.That(result.IsError, Is.False);
        return (EnvelopePageResult)result.SuccessData!;
    }

    [Test]
    public async Task DataPath_PagesStoredResult()
    {
        string resultId = await StoreAsync(BigRecords());

        EnvelopePageResult defaultPage = PageOf(await PageAsync(resultId, offset: 0, limit: 20, path: "successData.items"));

        WireShapeOptions.Configure(["--wire-shape=single-data"]);
        EnvelopePageResult shapedPage = PageOf(await PageAsync(resultId, offset: 0, limit: 20, path: "data.items"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(defaultPage.Items!.Count, Is.EqualTo(20));
            Assert.That(shapedPage.Items!.ToJsonString(), Is.EqualTo(defaultPage.Items.ToJsonString()), "the data.items page carries the same items as successData.items");
            Assert.That(shapedPage.Offset, Is.EqualTo(defaultPage.Offset));
            Assert.That(shapedPage.Returned, Is.EqualTo(defaultPage.Returned));
            Assert.That(shapedPage.NextOffset, Is.EqualTo(defaultPage.NextOffset));
            Assert.That(shapedPage.HasMoreData, Is.EqualTo(defaultPage.HasMoreData));
        }
    }
}
