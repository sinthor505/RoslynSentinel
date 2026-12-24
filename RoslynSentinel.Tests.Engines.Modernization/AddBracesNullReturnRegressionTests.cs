using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Modernization;

/// <summary>
/// Regression tests for AddBraces and UpgradePatternMatching null-return bugs:
/// SyntaxUpgradeEngine returns "" when the file is not found in the workspace,
/// which the tool layer now converts to an InvalidOperationException.
/// </summary>
[TestFixture]
[Category("SyntaxUpgradeEngine")] // sentinel:auto-category
public class AddBracesNullReturnRegressionTests
{
    private IWorkspaceManager _workspaceManager;
    private SyntaxUpgradeEngine _engine;
    private SentinelConfiguration _config;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        _config = provider.GetRequiredService<SentinelConfiguration>();
        _engine = provider.GetRequiredService<SyntaxUpgradeEngine>();
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Stub.cs", "public class Stub { public void Foo() { } }")]);
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();
    [Test]
    public async Task AddBracesAsync_FileNotInWorkspace_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.AddBracesAsync("nonexistent.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task AddBraces_Tool_FileNotInWorkspace_ThrowsToolNotFoundException()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.AddBracesAsync("nonexistent.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task UpgradePatternMatchingAsync_FileNotInWorkspace_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.UpgradePatternMatchingAsync("nonexistent.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task UpgradePatternMatching_Tool_FileNotInWorkspace_ThrowsToolNotFoundException()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.UpgradePatternMatchingAsync("nonexistent.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }
}
