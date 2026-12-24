// Battery #18 -> MsToolAugmentEngine
// The SentinelAugmentTools MCP wrappers were removed in the Basic/Advanced server split;
// these tests now exercise MsToolAugmentEngine directly, which is where the behaviour lives.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("MsToolAugmentEngine")] // sentinel:auto-category
public class BatteryEighteenTests
{
    private IWorkspaceManager _workspaceManager;
    private MsToolAugmentEngine _msEngine;

    private static readonly string RichSource = Sources.RichOrderService;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _msEngine = TestEngines.MsToolAugmentEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- ExtractMethodTool ---

    [Test]
    public async Task ExtractMethod_WithMethodBody_ReturnsResult()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _msEngine.ExtractMethodSafeAsync("Test.cs", "DoProcess", @"var result = string.Format");
        Assert.That(result.IsError, Is.False); Assert.That(result.UpdatedContent, Does.Contain("DoProcess("));
    }

    [Test]
    public async Task ExtractMethod_NonExistentFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _msEngine.ExtractMethodSafeAsync("NonExistent.cs", "NewMethod", "some code"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }
}
