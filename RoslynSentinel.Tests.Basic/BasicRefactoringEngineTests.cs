#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Support;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Battery.Advanced;

/// <summary>
/// Battery #7 -> Tests for four engines at 6-mention coverage:
///   A. BasicRefactoringEngine (4 tests) -> InvertBoolean, InvertBoolean (stub), InvertBoolean (stub), InvertBoolean (stub)
///   B. SemanticSearchEngine      (4 tests) -> FindMethodsByReturnType, FindTypesByAttribute
///   C. AdvancedTypeEngine        (5 tests) -> ConvertTupleToClass, ChangePropertyType, ConvertAnonymousToNamed
///   D. MemberRefactoringEngine (5 tests) -> ConvertMethodToProperty, MakeMethodStatic, ExtractMethod, AddRemoveParams, SortMembers
///
/// Total: 16 tests. All workspace-based (SetSource / SetMultipleFiles).
/// </summary>
/// 
[TestFixture]
[Category("BasicRefactoringEngine")] // sentinel:auto-category
public class BasicRefactoringEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private BasicRefactoringEngine _basicRefactoringEngine;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _basicRefactoringEngine = new BasicRefactoringEngine(_workspaceManager);
        var navEngine = Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance);
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(_workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance);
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
    public async Task InvertBoolean_AnyInput_ThrowsNotImplemented()
    {
        // InvertBoolean is a documented stub -> requires solution-wide reference tracking
        SetSource("public class C { public bool IsEnabled { get; set; } }");
        var ex = await Assert.ThrowsAsync<ToolNotImplementedException>(async () =>
        {
            await _basicRefactoringEngine.InvertBooleanAsync("Test.cs", "IsEnabled");
        });
        Assert.That(ex!.Message, Does.Contain("not implemented"), "InvertBoolean stub should throw ToolNotImplementedException");
    }
}
