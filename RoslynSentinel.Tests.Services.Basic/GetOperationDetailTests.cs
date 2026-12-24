// GetOperationDetailTool -> WorkspaceTools. Zero coverage before this file (GetTestCoverageMap
// flagged branches: blobPath == null, filter present, file: filter true/false, unknown filter).
// Blob schema follows OperationBlobWriter.WriteAsync's on-disk layout, same as UndoChangeTests.cs.
// ItemRecordOutcome now serializes as its string name (JsonStringEnumConverter), matching its
// siblings ItemOutcome/OperationOutcome -> fixtures below construct enum values, not string literals,
// so this is transparent either way. See project_operation_blob_json_gotchas memory for history.

using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core.OperationLedger;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class GetOperationDetailTests
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    private FakeWorkspaceManager _workspaceManager;
    private WorkspaceServiceSet _tools;
    private string _tempDir;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _tempDir = Path.Combine(Path.GetTempPath(), "GetOperationDetailTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");

        _tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private string WriteBlob(string changeId, object items)
    {
        var dir = Path.Combine(_tempDir, ".roslynsentinel", "operations");
        Directory.CreateDirectory(dir);
        var fileName = $"apply_diff_20260101T000000Z_{changeId}.json";
        var payload = new
        {
            toolName = "apply_diff",
            changeId,
            generatedUtc = DateTime.UtcNow.ToString("O"),
            itemCount = ((System.Collections.ICollection)items).Count,
            items,
        };
        File.WriteAllText(Path.Combine(dir, fileName), JsonSerializer.Serialize(payload, PrettyJson));
        return fileName;
    }

    [Test]
    public async Task GetOperationDetail_NoBlobForChangeId_ReturnsInvalidArgumentAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetOperationDetail(reason: "test message", changeId: "nonexistent-change-id"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task GetOperationDetail_NoFilter_ReturnsAllItemsAsync()
    {
        var changeId = "change-all";
        WriteBlob(changeId, new[]
        {
            new { FilePath = Path.Combine(_tempDir, "Foo.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = (string?)null },
            new { FilePath = Path.Combine(_tempDir, "Bar.cs"), Outcome = ItemRecordOutcome.Failed, BeforeSource = (string?)null },
        });

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetOperationDetail(reason: "test message", changeId: changeId));

        Assert.That(!result.IsError, Is.True);
        var data = (OperationDetailResult)result.SuccessData!;
        Assert.That(data.TotalItems, Is.EqualTo(2));
        Assert.That(data.Items, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task GetOperationDetail_OutcomeFilter_ReturnsOnlyMatchingItemsAsync()
    {
        var changeId = "change-filtered";
        WriteBlob(changeId, new[]
        {
            new { FilePath = Path.Combine(_tempDir, "Foo.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = (string?)null },
            new { FilePath = Path.Combine(_tempDir, "Bar.cs"), Outcome = ItemRecordOutcome.Failed, BeforeSource = (string?)null },
        });

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetOperationDetail(reason: "test message", changeId: changeId, filter: "fail"));

        Assert.That(!result.IsError, Is.True);
        var data = (OperationDetailResult)result.SuccessData!;
        Assert.That(data.TotalItems, Is.EqualTo(1));
        Assert.That(data.Items[0].FilePath, Does.Contain("Bar.cs"));
    }

    [Test]
    public async Task GetOperationDetail_FilePathFilter_ReturnsOnlyMatchingPathAsync()
    {
        var changeId = "change-filepath";
        WriteBlob(changeId, new[]
        {
            new { FilePath = Path.Combine(_tempDir, "Foo.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = (string?)null },
            new { FilePath = Path.Combine(_tempDir, "Bar.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = (string?)null },
        });

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetOperationDetail(reason: "test message", changeId: changeId, filter: "file:Foo.cs"));

        Assert.That(!result.IsError, Is.True);
        var data = (OperationDetailResult)result.SuccessData!;
        Assert.That(data.TotalItems, Is.EqualTo(1));
        Assert.That(data.Items[0].FilePath, Does.Contain("Foo.cs"));
    }

    [Test]
    public async Task GetOperationDetail_OffsetBeyondFirstPage_ReturnsRemainingItemsAsync()
    {
        var changeId = "change-paged";
        WriteBlob(changeId, new[]
        {
            new { FilePath = Path.Combine(_tempDir, "A.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = (string?)null },
            new { FilePath = Path.Combine(_tempDir, "B.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = (string?)null },
            new { FilePath = Path.Combine(_tempDir, "C.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = (string?)null },
        });

        var firstPage = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetOperationDetail(reason: "test message", changeId: changeId, maxItems: 2));
        var firstData = (OperationDetailResult)firstPage.SuccessData!;
        Assert.That(firstData.Items, Has.Count.EqualTo(2));
        // Only delivery sets the envelope flag; the tool's own cursor is the payload's NextOffset.
        Assert.That(firstPage.HasMoreData, Is.False);
        Assert.That(firstData.NextOffset, Is.EqualTo(2));

        var secondPage = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetOperationDetail(reason: "test message", changeId: changeId, maxItems: 2, offset: firstData.NextOffset!.Value));
        var secondData = (OperationDetailResult)secondPage.SuccessData!;

        Assert.That(!secondPage.IsError, Is.True);
        Assert.That(secondData.Items, Has.Count.EqualTo(1));
        Assert.That(secondData.Items[0].FilePath, Does.Contain("C.cs"));
        Assert.That(secondData.NextOffset, Is.Null);
    }

    [Test]
    public async Task GetOperationDetail_OffsetPastEnd_ReturnsEmptyPageAsync()
    {
        var changeId = "change-offset-past-end";
        WriteBlob(changeId, new[]
        {
            new { FilePath = Path.Combine(_tempDir, "A.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = (string?)null },
        });

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetOperationDetail(reason: "test message", changeId: changeId, offset: 10));

        Assert.That(!result.IsError, Is.True);
        var data = (OperationDetailResult)result.SuccessData!;
        Assert.That(data.Items, Is.Empty);
        Assert.That(data.NextOffset, Is.Null);
    }

    [Test]
    public async Task GetOperationDetail_UnknownFilter_ReturnsInvalidArgumentAsync()
    {
        var changeId = "change-unknown-filter";
        WriteBlob(changeId, new[]
        {
            new { FilePath = Path.Combine(_tempDir, "Foo.cs"), Outcome = ItemRecordOutcome.Succeeded, BeforeSource = (string?)null },
        });

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetOperationDetail(reason: "test message", changeId: changeId, filter: "bogus"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }
}
