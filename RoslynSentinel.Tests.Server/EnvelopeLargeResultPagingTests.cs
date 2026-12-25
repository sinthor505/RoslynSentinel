using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// plan_wire_result_marshaller.md Step 5: GetLargeResult pages a stored <see cref="ResultWrapperType.Envelope"/> file by
/// <c>path</c>. The Step 3 goldens (shared with Tests.Server as embedded resources) are stored through
/// <see cref="LargeResultHelper.StoreEnvelopeAsync"/> into a temp solution root and paged to the end.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
[NonParallelizable]
public class EnvelopeLargeResultPagingTests
{
    private static readonly JsonSerializerOptions Wire = SentinelToolFactory.NullOmittingSdkOptions;
    private static readonly MethodInfo AnyMethod = typeof(EnvelopeLargeResultPagingTests).GetMethod(nameof(AnyMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    // The configured default page budget minus the page safety margin: a page must never exceed it.
    private static readonly int PageBudget = LargeResultHelper.DefaultBudgetChars - LargeResultHelper.PageSafetyMarginChars;

    private IWorkspaceManager _workspaceManager = null!;
    private LargeResultTools _tools = null!;
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tempDir = Path.Combine(Path.GetTempPath(), "EnvelopePaging_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", []));
        _tools = TestLargeResultTools.Create(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        InlineBudgetOptions.Configure([]);
        _workspaceManager.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static void AnyMethodTarget()
    {
    }

    private static JsonNode LoadGolden(string fileName)
    {
        var assembly = typeof(EnvelopeLargeResultPagingTests).Assembly;
        using var stream = assembly.GetManifestResourceStream("Golden." + fileName)!;
        return JsonNode.Parse(stream)!;
    }

    private async Task<string> StoreAsync(JsonNode envelope, IReadOnlyList<OmittedPart>? omitted)
    {
        var (offloaded, _, resultId) = await LargeResultHelper.StoreEnvelopeAsync(envelope.ToJsonString(), _tempDir, CancellationToken.None, omitted);
        Assert.That(offloaded, Is.True);
        Assert.That(resultId, Is.Not.Null.And.Not.Empty);
        return resultId!;
    }

    private async Task<(string ResultId, IReadOnlyList<OmittedPart> Omitted)> StoreGoldenAsync(string fileName, int budget)
    {
        JsonNode original = LoadGolden(fileName);
        var (_, omitted) = ResultPager.Fit(original, budget, Wire, successDataType: null);
        return (await StoreAsync(original, omitted), omitted);
    }

    private static int WireLength(object result) =>
        JsonSerializer.Serialize(result, Wire.GetTypeInfo(typeof(object))).Length;

    private async Task<SentinelCallToolResult<object>> PageAsync(string resultId, string? path, int offset = 0, int limit = 50) =>
        await _tools.GetLargeResultTool(reason: "test message", resultId: resultId, limit: limit, offset: offset, path: path);

    private static EnvelopePageResult PageOf(SentinelCallToolResult<object> result)
    {
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        return (EnvelopePageResult)result.SuccessData!;
    }

    private async Task<List<EnvelopePageResult>> PageToEndAsync(string resultId, string? path, int limit = 50, int startOffset = 0)
    {
        var pages = new List<EnvelopePageResult>();
        int offset = startOffset;
        for (int guard = 0; guard < 5000; guard++)
        {
            var result = await PageAsync(resultId, path, offset, limit);
            var page = PageOf(result);
            Assert.That(WireLength(result), Is.LessThanOrEqualTo(PageBudget), "a page must fit the marshaller budget");
            Assert.That(page.Returned, Is.GreaterThan(0), "no element of a golden is larger than a page");
            pages.Add(page);
            if (!page.HasMoreData)
            {
                return pages;
            }

            offset = page.NextOffset!.Value;
        }

        Assert.Fail("paging did not terminate");
        return pages;
    }

    private static void AssertPagesEqualNode(List<EnvelopePageResult> pages, JsonNode node, string path)
    {
        Assert.That(pages.Select(p => p.Path).Distinct(), Is.EqualTo(new[] { path }));
        Assert.That(pages.Select(p => p.Total).Distinct().Single(), Is.EqualTo(node is JsonArray a ? a.Count : ResultPager.SplitLines(node.GetValue<string>()).Count), "total equals the stored count");
        Assert.That(pages.Sum(p => p.Returned), Is.EqualTo(pages[0].Total), "pages cover the node exactly once");

        if (node is JsonArray stored)
        {
            Assert.That(pages.All(p => p.Unit == "items" && p.Text is null && p.Items is not null), Is.True);
            var joined = new JsonArray(pages.SelectMany(p => p.Items!).Select(n => n?.DeepClone()).ToArray());
            Assert.That(JsonNode.DeepEquals(joined, stored), Is.True, "concatenated items equal the stored array");
        }
        else
        {
            Assert.That(pages.All(p => p.Unit == "lines" && p.Items is null && p.Text is not null), Is.True);
            Assert.That(string.Concat(pages.Select(p => p.Text)), Is.EqualTo(node.GetValue<string>()), "concatenated lines equal the stored string");
        }
    }

    [TestCase("build_2000_errors.json", 20_000)]
    [TestCase("search_300_hits.json", 20_000)]
    [TestCase("git_diff_44kb.json", 12_000)]
    [TestCase("semantic_find_replace_preview_122_sites.json", 15_000)]
    [TestCase("big_error.json", 12_000)]
    public async Task Golden_PagedByEveryOmittedPath_ToTheEnd_EqualsTheStoredNode(string golden, int budget)
    {
        var (resultId, omitted) = await StoreGoldenAsync(golden, budget);
        JsonNode original = LoadGolden(golden);
        Assert.That(omitted, Is.Not.Empty);

        foreach (var part in omitted)
        {
            var pages = await PageToEndAsync(resultId, part.Path);
            var node = ResultPager.SelectNode(original, part.Path)!;
            AssertPagesEqualNode(pages, node, part.Path);
            Assert.That(pages[0].Total, Is.EqualTo(part.Total), "total equals the count the marshaller recorded");
        }
    }

    [Test]
    public async Task DefaultPath_IsTheFirstOmittedPath()
    {
        var (resultId, omitted) = await StoreGoldenAsync("big_error.json", 12_000);

        var page = PageOf(await PageAsync(resultId, path: null));

        Assert.That(omitted.Count, Is.GreaterThan(1));
        Assert.That(page.Path, Is.EqualTo(omitted[0].Path));
        Assert.That(page.Offset, Is.EqualTo(0));
    }

    [Test]
    public async Task DefaultPath_WithoutRecordedOmitted_FallsBackToTheLargestPageableNode()
    {
        string resultId = await StoreAsync(LoadGolden("search_300_hits.json"), omitted: null);

        var page = PageOf(await PageAsync(resultId, path: null));

        Assert.That(page.Path, Is.EqualTo("successData.matches"));
        Assert.That(page.Total, Is.EqualTo(300));
    }

    [Test]
    public async Task BadPath_ReturnsNotFound_ListingThePageablePaths_WithoutInternalPaths()
    {
        var (resultId, omitted) = await StoreGoldenAsync("big_error.json", 12_000);

        var result = await PageAsync(resultId, "successData.nope");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData.Message, Does.Contain("successData.nope"));
        foreach (var part in omitted)
        {
            Assert.That(result.ErrorData.Message, Does.Contain(part.Path));
        }

        Assert.That(result.ErrorData.Message, Does.Not.Contain(_tempDir));
        Assert.That(result.ErrorData.Message, Does.Not.Contain(".roslynsentinel"));
        Assert.That(result.ErrorData.Message, Does.Contain(resultId), "the suggested retry names the result");
    }

    [Test]
    public async Task NonPageableNode_ReturnsInvalidArgument_WithTheAvailablePaths()
    {
        var (resultId, _) = await StoreGoldenAsync("search_300_hits.json", 20_000);

        foreach (string path in new[] { "successData", "successData.summary" })
        {
            var result = await PageAsync(resultId, path);

            Assert.That(result.IsError, Is.True, path);
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument), path);
            Assert.That(result.ErrorData.Message, Does.Contain("successData.matches"), path);
        }
    }

    [Test]
    public async Task OversizedLimit_ShrinksThePage_AndNextOffsetContinuesWithoutGaps()
    {
        var (resultId, _) = await StoreGoldenAsync("search_300_hits.json", 20_000);

        var first = await PageAsync(resultId, "successData.matches", limit: 1000);
        var page = PageOf(first);

        Assert.That(page.Returned, Is.InRange(1, 299));
        Assert.That(page.HasMoreData, Is.True);
        Assert.That(page.NextOffset, Is.EqualTo(page.Returned));
        Assert.That(page.OtherData, Has.Some.Matches<OtherDataItem>(i => i.Source == OtherDataItem.Sources.GetLargeResult && i.Severity == FindingSeverity.Caution));
        var shrunk = (RetryInputsHint)page.Facts.Single();
        Assert.That(shrunk.Set, Is.EqualTo(new Dictionary<string, string> { ["offset"] = page.NextOffset!.Value.ToString() }));
        Assert.That(shrunk.Remove, Is.Empty);
        Assert.That(WireLength(first), Is.LessThanOrEqualTo(PageBudget));

        var rest = await PageToEndAsync(resultId, "successData.matches", startOffset: page.NextOffset!.Value);
        Assert.That(page.Returned + rest.Sum(p => p.Returned), Is.EqualTo(300), "no element is lost or repeated across the shrink");
    }

    [Test]
    public async Task OversizedElement_IsSkippedWithAWarning_AndTheListContinues()
    {
        var envelope = new JsonObject
        {
            ["toolCall"] = new JsonObject { ["toolCallId"] = "abc123", ["name"] = "Probe" },
            ["isError"] = false,
            ["successData"] = new JsonObject
            {
                ["items"] = new JsonArray("small0", new string('x', 30_000), "small2"),
            },
        };
        string resultId = await StoreAsync(envelope, omitted: null);

        var first = PageOf(await PageAsync(resultId, "successData.items"));
        Assert.That(first.Returned, Is.EqualTo(1));
        Assert.That(first.NextOffset, Is.EqualTo(1));

        var second = await PageAsync(resultId, "successData.items", offset: 1);
        var skipped = PageOf(second);
        Assert.That(skipped.Returned, Is.EqualTo(0));
        Assert.That(skipped.NextOffset, Is.EqualTo(2));
        Assert.That(skipped.OtherData, Has.Some.Matches<OtherDataItem>(i => i.Source == OtherDataItem.Sources.GetLargeResult && i.Severity == FindingSeverity.Caution));
        var onward = (RetryInputsHint)skipped.Facts.Single();
        Assert.That(onward.Set, Is.EqualTo(new Dictionary<string, string> { ["offset"] = "2" }), "a one-line string element has nothing to page inside");
        Assert.That(WireLength(second), Is.LessThanOrEqualTo(PageBudget));

        var third = PageOf(await PageAsync(resultId, "successData.items", offset: 2));
        Assert.That(third.Items!.Single()!.GetValue<string>(), Is.EqualTo("small2"));
        Assert.That(third.HasMoreData, Is.False);
    }

    [TestCase(false, "successData.items[0]")]
    [TestCase(true, "successData.items[0].list")]
    public async Task OversizedElement_WithAListInside_OffersAPathRetryThatPages(bool elementIsObject, string expectedPath)
    {
        var inner = new JsonArray(Enumerable.Range(0, 300).Select(i => (JsonNode?)JsonValue.Create(Item(i))).ToArray());
        var envelope = new JsonObject
        {
            ["isError"] = false,
            ["successData"] = new JsonObject
            {
                ["items"] = new JsonArray(elementIsObject ? new JsonObject { ["list"] = inner } : inner, "small1"),
            },
        };
        string resultId = await StoreAsync(envelope, omitted: null);

        var skipped = PageOf(await PageAsync(resultId, "successData.items"));

        Assert.That(skipped.Returned, Is.EqualTo(0));
        var retries = skipped.Facts.Cast<RetryInputsHint>().ToList();
        Assert.That(retries, Has.Count.EqualTo(2));
        Assert.That(retries[0].Set, Is.EqualTo(new Dictionary<string, string> { ["path"] = expectedPath }));
        Assert.That(retries[0].Remove, Is.EqualTo(new[] { "offset" }));
        Assert.That(retries[1].Set, Is.EqualTo(new Dictionary<string, string> { ["offset"] = "1" }));
        Assert.That(PageOf(await PageAsync(resultId, retries[0].Set["path"])).Returned, Is.GreaterThan(0), "the path retry pages inside the element");
    }

    [Test]
    public async Task Page_SurvivesTheMarshallerInModeOn_Unchanged()
    {
        var (resultId, _) = await StoreGoldenAsync("search_300_hits.json", 20_000);
        var marshaller = new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance, () => _tempDir, () => ResultMarshallerMode.On);

        foreach (int offset in new[] { 0, 60, 120 })
        {
            var result = await PageAsync(resultId, "successData.matches", offset, limit: 1000);
            string expected = JsonSerializer.Serialize(result, Wire.GetTypeInfo(typeof(object)));

            object? marshalled = await marshaller.MarshalAsync("GetLargeResult", AnyMethod, result, typeof(object), Wire, CancellationToken.None);

            Assert.That(marshalled, Is.EqualTo(expected), "the marshaller must not re-cut a page");
        }

        // Only the seeded Envelope file exists: paging stored nothing new.
        var files = Directory.GetFiles(Path.Combine(_tempDir, ".roslynsentinel", "largeresults"), "largeresult_*.json");
        Assert.That(files, Has.Length.EqualTo(1));
    }

    private static string Item(int i) => $"item-{i:D4}-" + new string('e', 100);

    // Item count that needs at least three pages at the configured default budget.
    private static int ItemCount() => 3 * LargeResultHelper.DefaultBudgetChars / Item(0).Length * 11 / 10;

    [Test]
    public async Task PageFillsConfiguredDefault()
    {
        InlineBudgetOptions.Configure([$"{InlineBudgetOptions.BudgetCharsSetting.Flag}={2 * InlineBudgetOptions.StockBudgetChars}"]);
        Assert.That(LargeResultHelper.DefaultBudgetChars, Is.EqualTo(2 * InlineBudgetOptions.StockBudgetChars), "fixture sanity: the setting took effect");

        // Sized after the configure call, so the stored data is more than twice the configured budget.
        int itemCount = ItemCount();
        var envelope = new JsonObject
        {
            ["toolCall"] = new JsonObject { ["toolCallId"] = "abc123", ["name"] = "Probe" },
            ["isError"] = false,
            ["successData"] = new JsonObject
            {
                ["items"] = new JsonArray(Enumerable.Range(0, itemCount).Select(i => (JsonNode?)JsonValue.Create(Item(i))).ToArray()),
            },
        };
        string resultId = await StoreAsync(envelope, omitted: null);

        var result = await PageAsync(resultId, "successData.items", limit: itemCount);

        Assert.That(PageOf(result).Returned, Is.GreaterThan(0));
        Assert.That(WireLength(result), Is.GreaterThan(InlineBudgetOptions.StockBudgetChars), "the page fills the configured default, not the stock one");
        Assert.That(WireLength(result), Is.LessThanOrEqualTo(LargeResultHelper.DefaultBudgetChars), "the page never exceeds the configured default");
    }
}
