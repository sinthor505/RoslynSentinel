using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;

using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Server.Advanced.Paging;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Tests.Server;

// Miss text of WorkspaceReadNavigationService: a page path that selects nothing in a stored result (PageEnvelope, ranked pageable paths with a
// prefilled fetch call) and a GetLargeResult call that resolves to no stored result file (the resultId asked for, how many results are stored). Plan_not_found_error_orientation, Step 5e slice 5. The golden search_300_hits.json (embedded in this
// assembly) is stored through LargeResultHelper.StoreEnvelopeAsync into a temp solution root, exactly as EnvelopeLargeResultPagingTests does.
[TestFixture]
[Category("WorkspaceTools")]
public sealed class LargeResultMissTests
{
    private static readonly JsonSerializerOptions Wire = McpJsonUtilities.DefaultOptions;

    private IWorkspaceManager _workspaceManager = null!;
    private LargeResultTools _tools = null!;
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tempDir = Path.Combine(Path.GetTempPath(), "LargeResultMiss_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", []));
        _tools = TestLargeResultTools.Create(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("Supply a valid"));
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    private async Task<string> StoreGoldenAsync()
    {
        JsonNode original;
        using (var stream = typeof(LargeResultMissTests).Assembly.GetManifestResourceStream("Golden.search_300_hits.json")!)
        {
            original = JsonNode.Parse(stream)!;
        }

        var (_, omitted) = ResultPager.Fit(original, 20_000, Wire, successDataType: null);
        var (offloaded, _, resultId) = await LargeResultHelper.StoreEnvelopeAsync(original.ToJsonString(), _tempDir, CancellationToken.None, omitted);
        Assert.That(offloaded, Is.True);
        return resultId!;
    }

    private string StoredFileCountText(int count) => $"holds {count} stored result(s).";

    // ---- PageEnvelope: path that selects nothing ----

    [Test]
    public async Task PagedRead_MisspeltPath_OffersTheNearPathWithAPrefilledFetchCallAsync()
    {
        var resultId = await StoreGoldenAsync();

        var result = await _tools.GetLargeResultTool(reason: "test message", resultId: resultId, path: "successData.matche");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)));
        var message = result.ErrorData.Message;
        Assert.That(message, Does.Contain("Path 'successData.matche' was not found in the stored result"));
        Assert.That(message, Does.Contain($"Did you mean 'successData.matches'? Retry with {LargeResultHints.FetchCall(resultId, offset: null, path: "successData.matches")}."));
        Assert.That(message, Does.Contain("Pageable paths: "));
        Assert.That(message, Does.Not.Contain(_tempDir), "No internal path leaks.");
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    public async Task PagedRead_NoSimilarPath_StatesTheNoCandidateFactAndNamesAFetchCallForTheFirstPathAsync()
    {
        var resultId = await StoreGoldenAsync();

        var result = await _tools.GetLargeResultTool(reason: "test message", resultId: resultId, path: "zzz.qqq");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)));
        var message = result.ErrorData.Message;
        Assert.That(message, Does.Contain("No pageable path has a name similar to 'zzz.qqq'."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        Assert.That(message, Does.Contain("pages the first pageable path."));
        Assert.That(message, Does.Contain("Pageable paths: "));
        AssertFactsAndOptionsOnly(message);
    }

    // ---- GetLargeResult: no stored result file ----

    [Test]
    public async Task GetLargeResult_UnknownResultIdWithOneStoredResult_StatesTheIdTheCountAndTheMostRecentIdAsync()
    {
        var storedId = await StoreGoldenAsync();
        var stored = Directory.EnumerateFiles(Path.Combine(_tempDir, ".roslynsentinel", "largeresults")).ToList();

        var result = await _tools.GetLargeResultTool(reason: "test message", resultId: "00000000000000000000000000000000");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)));
        var message = result.ErrorData.Message;
        Assert.That(message, Does.Contain("No stored result matches resultId '00000000000000000000000000000000'."));
        Assert.That(message, Does.Contain(StoredFileCountText(1)));
        Assert.That(message, Does.Contain($"Most recent resultId: '{storedId}'; {LargeResultHints.FetchCall(storedId)} pages it."));
        AssertFactsAndOptionsOnly(message);
        Assert.That(Directory.EnumerateFiles(Path.Combine(_tempDir, ".roslynsentinel", "largeresults")).ToList(), Is.EqualTo(stored), "A refused call must not touch the stored results.");
    }

    [TestCase("*")]
    [TestCase("../x")]
    public async Task GetLargeResult_ResultIdThatIsNotLettersAndDigits_IsNotFoundAsync(string resultId)
    {
        await StoreGoldenAsync();

        var result = await _tools.GetLargeResultTool(reason: "test message", resultId: resultId);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)));
    }

    [Test]
    public async Task GetLargeResult_UnknownResultIdWithNoStoredResults_StatesTheCountAndOffersNoRecentIdAsync()
    {
        var result = await _tools.GetLargeResultTool(reason: "test message", resultId: "00000000000000000000000000000000");

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain("No stored result matches resultId '00000000000000000000000000000000'."));
        Assert.That(message, Does.Contain(StoredFileCountText(0)));
        Assert.That(message, Does.Not.Contain("Most recent resultId"));
        AssertFactsAndOptionsOnly(message);
    }
}
