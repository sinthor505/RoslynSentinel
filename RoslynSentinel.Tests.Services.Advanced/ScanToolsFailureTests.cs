// Tests that ScanTools failure returns carry their failure in ErrorData with ToolErrorCode.InvalidArgument, not in SuccessData.
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Advanced.Scan;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Advanced;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Advanced;

[TestFixture]
public class ScanToolsFailureTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ScanService _scanTools = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", "public class C { public void M() { } }")]));
        _scanTools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Scan.ScanService>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task DuplicateBlocksWithoutScopeName_ReturnsInvalidArgumentError()
    {
        var result = await ServiceError.ExpectAsync(() => _scanTools.RunScanDetectorTool(reason: "test message", detector: DetectorId.duplicate_blocks_in_hierarchy, scope: ScopeLevel.solution));

        Assert.That(((ResultError)result).ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task UnknownDetectorId_ReturnsInvalidArgumentError()
    {
        var result = await ServiceError.ExpectAsync(() => _scanTools.RunScanDetectorTool(reason: "test message", detector: (DetectorId)999, scope: ScopeLevel.file, filePath: "Test.cs"));

        Assert.That(((ResultError)result).ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task DescribeUnknownDetector_ReturnsInvalidArgumentError()
    {
        var result = await ServiceError.ExpectAsync(() => _scanTools.DescribeScanDetectorsTool(reason: "test message", detector: "not_a_detector"));

        Assert.That(((ResultError)result).ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task UnknownMethodAspect_ReturnsInvalidArgumentError()
    {
        var result = await ServiceError.ExpectAsync(() => _scanTools.AnalyzeMethodTool(reason: "test message", filePath: "Test.cs", methodName: "M", aspect: "notAnAspect"));

        Assert.That(((ResultError)result).ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task RunScanDetector_FileScopeWithNoFile_ReturnsInvalidArgument()
    {
        var result = await ServiceError.ExpectAsync(() => _scanTools.RunScanDetectorTool(reason: "test message", detector: DetectorId.todo_fixme_comments, scope: ScopeLevel.file));

        Assert.That(((ResultError)result).ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task RunScanDetector_FileScopeWithScopeNameOnly_ScansThatFile()
    {
        // Two files, one TODO-style comment each; scopeName alone must limit the scan to Test.cs.
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", "// TODO: first marker\npublic class A { }"), ("Other.cs", "// FIXME: second marker\npublic class B { }")]));

        var result = await _scanTools.RunScanDetectorTool(reason: "test message", detector: DetectorId.todo_fixme_comments, scope: ScopeLevel.file, scopeName: "Test.cs");

        Assert.That(ServiceError.IsError(result), Is.False);
        var findings = ((ScanDetectorResult)result).Items.Cast<RoslynSentinel.Engines.Analysis.TodoCommentFinding>().ToList();
        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings.Select(f => System.IO.Path.GetFileName(f.FilePath.Absolute)).Distinct(), Is.EqualTo(new[] { "Test.cs" }));
    }
}
