// Tests that ScanTools failure returns carry their failure in ErrorData with ToolErrorCode.InvalidArgument, not in SuccessData.
using RoslynSentinel.Common;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Advanced.Scan;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Advanced;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Tests.Tools.Advanced;

[TestFixture]
public class ScanToolsFailureTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ScanTools _scanTools = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", "public class C { public void M() { } }")]));
        _scanTools = TestToolsAdvanced.ScanTools(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task DuplicateBlocksWithoutScopeName_ReturnsInvalidArgumentError()
    {
        var result = await _scanTools.RunScanDetectorTool(reason: "test message", detector: DetectorId.duplicate_blocks_in_hierarchy, scope: ToolScope.solution);

        Assert.That(result.IsError, Is.True);
        Assert.That(((ResultError)result.ErrorData!).ErrorCode, Is.EqualTo(ToolErrorCode.InvalidArgument));
    }

    [Test]
    public async Task UnknownDetectorId_ReturnsInvalidArgumentError()
    {
        var result = await _scanTools.RunScanDetectorTool(reason: "test message", detector: (DetectorId)999, scope: ToolScope.file, filePath: "Test.cs");

        Assert.That(result.IsError, Is.True);
        Assert.That(((ResultError)result.ErrorData!).ErrorCode, Is.EqualTo(ToolErrorCode.InvalidArgument));
    }

    [Test]
    public async Task DescribeUnknownDetector_ReturnsInvalidArgumentError()
    {
        var result = await _scanTools.DescribeScanDetectorsTool(reason: "test message", detector: "not_a_detector");

        Assert.That(result.IsError, Is.True);
        Assert.That(((ResultError)result.ErrorData!).ErrorCode, Is.EqualTo(ToolErrorCode.InvalidArgument));
    }

    [Test]
    public async Task UnknownMethodAspect_ReturnsInvalidArgumentError()
    {
        var result = await _scanTools.AnalyzeMethodTool(reason: "test message", filePath: "Test.cs", methodName: "M", aspect: "notAnAspect");

        Assert.That(result.IsError, Is.True);
        Assert.That(((ResultError)result.ErrorData!).ErrorCode, Is.EqualTo(ToolErrorCode.InvalidArgument));
    }
}
