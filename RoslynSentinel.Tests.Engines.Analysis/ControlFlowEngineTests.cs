using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Analysis;

// ════════════════════════════════════════════════════════════════════════════════
// C. ControlFlowEngine
// ════════════════════════════════════════════════════════════════════════════════
[TestFixture]
[Category("ControlFlowEngine")] // sentinel:auto-category
public class ControlFlowEngineTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ControlFlowEngine _engine = null!;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = TestEngines.ControlFlowEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    [Test]
    public async Task AnalyzePathCoverage_MethodWithIfElse_ReturnsBothBranchPaths()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Validator.cs", @"
public class Validator {
    public bool Validate(int x) {
        if (x > 0) { return true; }
        else { return false; }
    }
}")]);
        _workspaceManager.SetTestSolution(solution);
        var report = await _engine.AnalyzePathCoverageAsync("Validator.cs", "Validate");
        Assert.That(report.BranchesToTest, Has.Count.GreaterThanOrEqualTo(2), "if/else should produce at least 2 branch paths (True Path + False Path)");
        Assert.That(report.BranchesToTest.Any(b => b.Contains("True Path")), Is.True);
        Assert.That(report.BranchesToTest.Any(b => b.Contains("False Path")), Is.True);
    }

    [Test]
    public async Task AnalyzePathCoverage_MethodWithNoConditionals_ReturnsEmptyBranches()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Simple.cs", @"
public class Simple {
    public int Add(int a, int b) { return a + b; }
}")]);
        _workspaceManager.SetTestSolution(solution);
        var report = await _engine.AnalyzePathCoverageAsync("Simple.cs", "Add");
        Assert.That(report.BranchesToTest, Is.Empty, "Method with no conditionals has no branches to cover");
    }

    [Test]
    [Category("ControlFlowAnalysisResult")] // sentinel:auto-category
    public async Task AnalyzeMethodControlFlow_UnknownFile_ReturnsErrorResult()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Simple.cs", "public class Simple { }")]);
        _workspaceManager.SetTestSolution(solution);
        var result = await _engine.AnalyzeMethodControlFlowAsync("DoesNotExist.cs", "SomeMethod");
        Assert.That(result.Error, Is.Not.Null.And.Not.Empty, "Unknown file should produce an error result");
        Assert.That(result.Error, Does.Contain("not found"), "ErrorDetails should mention file not found");
    }
}
