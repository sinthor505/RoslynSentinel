using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Core;

using static RoslynSentinel.Tests.Support.NotFoundTextAssert;

namespace RoslynSentinel.Tests.Engines.Analysis;

// Flow-summary tests of ControlFlowEngine.AnalyzeControlFlowAsync / AnalyzeDataFlowAsync.
[TestFixture]
[Category("ControlFlowEngine")] // sentinel:auto-category
public class ControlFlowSummaryTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ControlFlowEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = new ControlFlowEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private void SetSource(string source, string fileName)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    [Category("ControlFlowSummary")] // sentinel:auto-category
    public async Task AnalyzeControlFlowAsync_SimpleMethod_ReturnsSummary()
    {
        var source = @"
public class Service {
    public int Compute(int x) {
        if (x > 0) return x;
        return -x;
    }
}";
        SetSource(source, "Service.cs");
        var result = await _engine.AnalyzeControlFlowAsync("Service.cs", "Compute");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.MethodName, Is.EqualTo("Compute"));
    }

    [Test]
    public async Task AnalyzeControlFlowAsync_UnknownFile_ThrowsNotFound()
    {
        SetSource("public class X {}", "Other.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _engine.AnalyzeControlFlowAsync("NoFile.cs", "Foo");
        });
        Assert.That(ex.MissingTargetName, Is.EqualTo("NoFile.cs"));
    }

    [Test]
    public async Task AnalyzeControlFlowAsync_UnknownMethod_ThrowsNotFound()
    {
        SetSource("public class Calc { public int Add(int a, int b) => a + b; }", "Calc.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _engine.AnalyzeControlFlowAsync("Calc.cs", "Missing");
        });
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
    }

    [Test]
    public async Task AnalyzeControlFlowAsync_AbstractMethod_ThrowsTargetIneligible()
    {
        SetSource("public abstract class Shape { public abstract int Area(); }", "Shape.cs");
        await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _engine.AnalyzeControlFlowAsync("Shape.cs", "Area");
        });
    }

    [Test]
    [Category("DataFlowSummary")] // sentinel:auto-category
    public async Task AnalyzeDataFlowAsync_SimpleMethod_ReturnsSummary()
    {
        var source = @"
public class Service {
    public int Sum(int a, int b) {
        int total = a + b;
        return total;
    }
}";
        SetSource(source, "Service.cs");
        var result = await _engine.AnalyzeDataFlowAsync("Service.cs", "Sum");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.MethodName, Is.EqualTo("Sum"));
    }

    [Test]
    public async Task AnalyzeDataFlowAsync_UnknownFile_ThrowsNotFound()
    {
        SetSource("public class X {}", "Other.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _engine.AnalyzeDataFlowAsync("NoFile.cs", "Foo");
        });
        Assert.That(ex.MissingTargetName, Is.EqualTo("NoFile.cs"));
    }

    [Test]
    public async Task AnalyzeDataFlowAsync_UnknownMethod_ThrowsNotFound()
    {
        SetSource("public class Calc { public int Add(int a, int b) => a + b; }", "Calc.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _engine.AnalyzeDataFlowAsync("Calc.cs", "Missing");
        });
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
    }

    [Test]
    public async Task AnalyzeControlFlow_NoCandidateName_EngineThrowsToolNotFound()
    {
        const string calcSource = """
public class OrderPricingCalculator
{
    public decimal CalcDisc(decimal total) { return total * 0.1m; }
    public decimal OrderCheckout(decimal total) { return total - CalcDisc(total); }
    public decimal GetTotal(decimal total) { return total; }
}
""";
        SetSource(calcSource, "Calc.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.AnalyzeControlFlowAsync("Calc.cs", "ApplyLoyaltyBonus"));
        AssertNoCandidateText(ex!.Message);
    }

    [Test]
    public async Task AnalyzeControlFlow_ValidMethod_ReturnsSummary()
    {
        SetSource(Sources.Order, "Order.cs");
        var result = await _engine.AnalyzeControlFlowAsync("Order.cs", "GetStatus");
        Assert.That(result.MethodName, Is.EqualTo("GetStatus"));
        Assert.That(result.AlwaysReturns, Is.True);
        Assert.That(result.NeverReturns, Is.False);
        Assert.That(result.ReturnPoints, Has.Count.EqualTo(3));
        Assert.That(result.ThrowPoints, Is.Empty);
    }

    [Test]
    public async Task AnalyzeDataFlow_ValidMethod_ReturnsSummary()
    {
        var source = "namespace TestProj;\n\npublic class Order\n{\n    public int Sum(int a)\n    {\n        var total = a;\n        total += 1;\n        return total;\n    }\n}\n";
        SetSource(source, "Order.cs");
        var result = await _engine.AnalyzeDataFlowAsync("Order.cs", "Sum");
        Assert.That(result.MethodName, Is.EqualTo("Sum"));
        Assert.That(result.WrittenInside, Does.Contain("total"));
        Assert.That(result.ReadInside, Does.Contain("total"));
        Assert.That(result.WrittenInside, Does.Not.Contain("a"));
    }
}
