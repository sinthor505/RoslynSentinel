using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Workspace health regression tests (the engine regressions live in Tests.Engines.Basic).
/// </summary>
[TestFixture]
public class RegressionTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private WorkspaceHealthMiscService _workspaceHealthMisc = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceHealthMisc = Support.Basic.TestTools.Create<WorkspaceHealthMiscService>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ── GetWorkspaceHealthAsync ────────────────────────────────────────────────────

    [Test]
    [Category("WorkspaceHealthMiscImpl")] // sentinel:auto-category
    public async Task GetWorkspaceHealth_NoSolutionLoaded_IsOperationalTrue_HasLoadedSolutionFalse()
    {
        // Create a fresh workspace manager with NO solution loaded
        using var freshManager = FakeWorkspaceManager.ReadWrite();
        var engine = Support.Basic.TestTools.WorkspaceHealthMiscService(freshManager);

        var report = await engine.GetWorkspaceHealthAsync();

        Assert.That(report.IsOperational, Is.True,
            "Workspace without a loaded solution is still operational");
        Assert.That(report.HasLoadedSolution, Is.False,
            "No solution has been loaded in this workspace");
        Assert.That(report.ProjectCount, Is.Zero);
        Assert.That(report.Facts, Does.Contain(new RoslynSentinel.Common.NotFound.SolutionNotLoadedHint(RoslynSentinel.Common.NotFound.SolutionNotLoadedHintKey.NotLoaded)));
        Assert.That(report.DocumentCount, Is.Zero);
        Assert.That(report.Summary, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    [Category("WorkspaceHealthMiscImpl")] // sentinel:auto-category
    public async Task GetWorkspaceHealth_WithLoadedSolution_ReportsCorrectCounts()
    {
        SetSource("""
            public class Alpha { }
            """);

        var report = await _workspaceHealthMisc.GetWorkspaceHealthAsync();

        Assert.That(report.IsOperational, Is.True);
        Assert.That(report.HasLoadedSolution, Is.True);
        Assert.That(report.ProjectCount, Is.GreaterThanOrEqualTo(1));
        Assert.That(report.DocumentCount, Is.GreaterThanOrEqualTo(1));
        Assert.That(report.LoadErrors, Is.Not.Null);
    }
}
