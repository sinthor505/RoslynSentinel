using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Analysis;

// ════════════════════════════════════════════════════════════════════════════════
// F. ControlFlowEngine -> 1 untested method
// ════════════════════════════════════════════════════════════════════════════════
[TestFixture]
[Category("ControlFlowEngine")] // sentinel:auto-category
[Category("DataFlowAnalysisResult")] // sentinel:auto-category
public class ControlFlowEngineGapTests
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
    public async Task AnalyzeMethodDataFlowAsync_SimpleMethod_ReturnsResult()
    {
        var source = @"
public class Calculator {
    public int Add(int a, int b) {
        int result = a + b;
        return result;
    }
}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Calculator.cs", source)]);
        _workspaceManager.SetTestSolution(solution);
        var result = await _engine.AnalyzeMethodDataFlowAsync("Calculator.cs", "Add");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.MethodName, Is.EqualTo("Add"));
    }

    [Test]
    public async Task AnalyzeMethodDataFlowAsync_UnknownFile_ReturnsErrorResult()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class X {}")]);
        _workspaceManager.SetTestSolution(solution);
        var result = await _engine.AnalyzeMethodDataFlowAsync("NoFile.cs", "Foo");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Error, Is.Not.Null.And.Not.Empty, "Should report an error for missing file");
    }
}
