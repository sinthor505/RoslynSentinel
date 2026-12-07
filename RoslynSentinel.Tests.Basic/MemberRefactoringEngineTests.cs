#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

namespace RoslynSentinel.Tests.Battery.Advanced;

[TestFixture]
[Category("MemberRefactoringEngine")] // sentinel:auto-category
public class MemberRefactoringEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private MemberEditEngine _memberEditEngine;
    private SignatureEditEngine _signatureEditEngine;
    private StaticConversionEngine _staticConversionEngine;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var navEngine = Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance);
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(_workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance);
        _memberEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.MemberEditEngine(_workspaceManager);
        _signatureEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.SignatureEditEngine(_workspaceManager);
        _staticConversionEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.StaticConversionEngine(_workspaceManager);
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

    [Test]
    public async Task ConvertMethodToProperty_SingleReturnNoParams_ConvertsToExpressionProperty()
    {
        SetSource(@"
public class Counter
{
    private int _count;
    public int GetCount() { return _count; }
}");
        var result = await _memberEditEngine.ConvertMethodToPropertyAsync("Test.cs", "GetCount");
        // Method becomes an expression-bodied property -> no parameter list
        Assert.That(result.UpdatedText, Does.Contain("GetCount"), "Property name should be preserved");
        Assert.That(result.UpdatedText, Does.Contain("=>"), "Should produce expression-bodied property");
        Assert.That(result.UpdatedText, Does.Not.Contain("GetCount()"), "Should not have method parameter parens");
    }

    [Test]
    public async Task ConvertMethodToProperty_MethodWithParameters_ThrowsTargetIneligible()
    {
        const string source = @"
public class Calculator
{
    public int Add(int a, int b) { return a + b; }
}";
        SetSource(source);
        var ex = await Assert.ThrowsAsync<ToolTargetIneligibleException>(async () =>
        {
            await _memberEditEngine.ConvertMethodToPropertyAsync("Test.cs", "Add");
        });
        Assert.That(ex.Message, Does.Contain("methods with parameters cannot become properties"));
    }

    [Test]
    public async Task MakeMethodStatic_MethodWithNoInstanceAccess_AddsStaticKeyword()
    {
        SetSource(@"
public class MathHelper
{
    public int Multiply(int a, int b) { return a * b; }
}");
        var result = await _staticConversionEngine.MakeMethodStaticAsync("Test.cs", "Multiply");
        Assert.That(result.UpdatedText, Does.Contain("static"), "Method with no instance access should receive static keyword");
        Assert.That(result.UpdatedText, Does.Contain("Multiply"), "Method name should be preserved");
    }

    [Test]
    public async Task AddRemoveParamsAsync_MethodWithParams_ReturnsNonNull()
    {
        var source = "public class Service { public void Go(int a, int b) {} }";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Service.cs", source)]);
        _workspaceManager.SetTestSolution(solution);
        var result = await _signatureEditEngine.AddRemoveParamsAsync("Service.cs", "Go");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("Go("));
    }

    [Test]
    public async Task AddRemoveParamsAsync_MissingFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class X {}")]);
        _workspaceManager.SetTestSolution(solution);
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await _signatureEditEngine.AddRemoveParamsAsync("NoFile.cs", "Foo"));
        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    private static readonly string SimpleSource = Sources.Order;

    // --- SortMembers ---
    [Test]
    public async Task SortMembers_AutoStageTrue_ReturnsNotNull()
    {
        SetSource(SimpleSource, "Order.cs");
        var result = await _memberEditEngine.SortMembersAsync("Order.cs", "Order");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditOutcome.Modified));
        // Sort key: member kind category, then static first, then name.
        var positions = new[] { "public Order(", "public string CustomerName", "public int OrderId", "GetLabel()", "GetStatus()" }
            .Select(member => result.UpdatedText!.IndexOf(member, StringComparison.Ordinal))
            .ToArray();
        Assert.That(positions, Has.All.GreaterThanOrEqualTo(0));
        Assert.That(positions, Is.Ordered.Ascending);
    }
}
