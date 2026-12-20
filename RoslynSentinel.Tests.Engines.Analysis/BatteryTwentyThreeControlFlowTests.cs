// Battery #23 tests for ControlFlowEngine.
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Analysis;

[TestFixture]
public class BatteryTwentyThreeControlFlowTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ControlFlowEngine _controlFlowEngine = null!;
    private const string QualitySource = @"
using System;
using System.Collections.Generic;

namespace TestProj;

public class QualityClass
{
    public string Status;
    public int Count;
    public string Name { get; set; }

    public void Process()
    {
        if (Status == null) { }
        var x = (string)null;
        try { var r = 1/Count; } catch { }
    }

    public async System.Threading.Tasks.Task DoAsync()
    {
        await System.Threading.Tasks.Task.Delay(1);
    }
}";
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _controlFlowEngine = TestEngines.ControlFlowEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- AnalyzePathCoverage ---
    [Test]
    [Category("ControlFlowEngine")] // sentinel:auto-category
    public async Task AnalyzePathCoverage_ValidMethod_ReturnsReport()
    {
        SetSource(QualitySource, "Quality.cs");
        var result = await _controlFlowEngine.AnalyzePathCoverageAsync("Quality.cs", "Process");
        Assert.That(result.MethodName, Is.EqualTo("Process")); Assert.That(result.BranchesToTest, Is.Not.Empty);
    }

    // --- AnalyzeMethodControlFlow ---
    [Test]
    [Category("ControlFlowEngine")] // sentinel:auto-category
    public async Task AnalyzeMethodControlFlow_ValidMethod_ReturnsResult()
    {
        SetSource("public class F { public int Check(int x) { if (x > 0) { return 1; } return 0; } }", "Flow.cs");
        var result = await _controlFlowEngine.AnalyzeMethodControlFlowAsync("Flow.cs", "Check");
        Assert.That(result.ReturnStatements, Is.EqualTo(new[] { "return 1;", "return 0;" }));
        Assert.That(result.EndPointIsReachable, Is.False);
        Assert.That(result.Error, Is.Null);
        SetSource("public class F { public int Check(int x) { return x; } }", "Clean.cs");
        var missing = await _controlFlowEngine.AnalyzeMethodControlFlowAsync("Clean.cs", "Missing");
        Assert.That(missing.Error, Does.Contain("Method 'Missing' not found"));
    }

    // --- AnalyzeMethodDataFlow ---
    [Test]
    [Category("ControlFlowEngine")] // sentinel:auto-category
    public async Task AnalyzeMethodDataFlow_ValidMethod_ReturnsResult()
    {
        SetSource("public class D { public int Sum(int a) { int b = a + 1; return b; } }", "Calc.cs");
        var result = await _controlFlowEngine.AnalyzeMethodDataFlowAsync("Calc.cs", "Sum");
        Assert.That(result.VariablesDeclared, Is.EqualTo(new[] { "b" }));
        Assert.That(result.ReadInside, Does.Contain("a"));
        Assert.That(result.Error, Is.Null);
        SetSource("public class D { public int Sum(int a) { return a; } }", "Clean.cs");
        var missing = await _controlFlowEngine.AnalyzeMethodDataFlowAsync("Clean.cs", "Missing");
        Assert.That(missing.Error, Does.Contain("Method 'Missing' not found"));
    }
}
