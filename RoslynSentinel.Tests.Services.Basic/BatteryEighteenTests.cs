// Battery #18 workspace health tests (the MsToolAugmentEngine tests live in Tests.Engines.Basic).
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class BatteryEighteenTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private WorkspaceHealthMiscService _workspaceHealthMisc = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceHealthMisc = TestTools.WorkspaceHealthMiscService(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- GetWorkspaceHealthAsync ---

    [Test]
    [Category("WorkspaceHealthMiscImpl")] // sentinel:auto-category
    public async Task GetWorkspaceHealth_WithLoadedSolution_ReturnsReport()
    {
        SetSource("public class C {}", "Test.cs");
        var result = await _workspaceHealthMisc.GetWorkspaceHealthAsync();
        Assert.That(result.IsOperational, Is.True); Assert.That(result.HasLoadedSolution, Is.True); Assert.That(result.ProjectCount, Is.GreaterThan(0));
    }

    [Test]
    [Category("WorkspaceHealthMiscImpl")] // sentinel:auto-category
    public async Task GetWorkspaceHealth_NoSolution_ReturnsReport()
    {
        var result = await _workspaceHealthMisc.GetWorkspaceHealthAsync();
        Assert.That(result.IsOperational, Is.True); Assert.That(result.HasLoadedSolution, Is.False); Assert.That(result.ProjectCount, Is.Zero);
    }
}
