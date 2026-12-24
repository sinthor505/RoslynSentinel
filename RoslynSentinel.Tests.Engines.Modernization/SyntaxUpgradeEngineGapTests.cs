// Battery #25 -> Gap Coverage: 40 untested engine methods across 14 engines
// Each group covers the specific methods that had zero test references.
// All tests use in-memory AdhocWorkspace via TestSolutionBuilder (no MSBuild/project loading).
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Modernization;

[TestFixture]
[Category("SyntaxUpgradeEngine")] // sentinel:auto-category
public class SyntaxUpgradeEngineGapTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private SyntaxUpgradeEngine _engine = null!;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<SyntaxUpgradeEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    [Test]
    public async Task ConvertSwitchExpressionToStatementAsync_FileWithSwitchExpr_ThrowsNotImplemented()
    {
        var source = @"
public class Router {
    public string Route(int x) => x switch {
        1 => ""a"",
        2 => ""b"",
        _ => ""c""
    };
}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Router.cs", source)]);
        _workspaceManager.SetTestSolution(solution);
        var ex = await Assert.ThrowsAsync<OperationNotImplementedException>(async () => await _engine.ConvertSwitchExpressionToStatementAsync("Router.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotImplemented));
    }

    [Test]
    public async Task ConvertSwitchExpressionToStatementAsync_UnknownFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class X {}")]);
        _workspaceManager.SetTestSolution(solution);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.ConvertSwitchExpressionToStatementAsync("NoFile.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task UseFieldBackedPropertiesAsync_AutoProperty_ThrowsNotFound()
    {
        var source = "public class Entity { public string Name { get; set; } = \"\"; }";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Entity.cs", source)]);
        _workspaceManager.SetTestSolution(solution);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.UseFieldBackedPropertiesAsync("Entity.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task UseFieldBackedProperties_MissingFile_ThrowsNotFound()
    {
        // File not in workspace must surface as a typed NotFound, not a result string.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class X {}")]);
        _workspaceManager.SetTestSolution(solution);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.UseFieldBackedPropertiesAsync("NoFile.cs"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }
}
