using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Workspace health tests of the realistic-pattern battery (the engine tests live in Tests.Engines.Basic).
/// </summary>
[TestFixture]
public class RealProjectPatternTests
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
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // 7. GetWorkspaceHealthAsync -> Workspace health reporting
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Description("Workspace health with solution loaded: must report operational=true and solution path")]
    [Category("WorkspaceHealthMiscImpl")] // sentinel:auto-category
    public async Task GetWorkspaceHealth_WithSolutionLoaded_ReportsOperational()
    {
        const string source = @"
namespace ExpressRecipe.InventoryService;
public class InventoryRepository { }";
        SetSource(source, "InventoryRepository.cs");

        var report = await _workspaceHealthMisc.GetWorkspaceHealthAsync();

        Assert.That(report.IsOperational, Is.True,
            "Workspace with test solution must be reported as operational");
        Assert.That(report.HasLoadedSolution, Is.True,
            "Test solution should be detected as loaded");
        Assert.That(report.ProjectCount, Is.GreaterThan(0),
            "Should report at least 1 project");
    }

    [Test]
    [Description("Workspace health with no solution loaded: operational=true (workspace is up) but HasLoadedSolution=false")]
    [Category("WorkspaceHealthMiscImpl")] // sentinel:auto-category
    public async Task GetWorkspaceHealth_NoSolutionLoaded_ReportsNoSolutionButOperational()
    {
        // Fresh workspace manager with no solution set -> workspace itself is operational,
        // but no solution is loaded yet. The health check correctly distinguishes these.
        using var fresh = FakeWorkspaceManager.ReadWrite();
        var freshEngine = Support.Basic.TestTools.Create<WorkspaceHealthMiscService>(fresh);

        var report = await freshEngine.GetWorkspaceHealthAsync();

        // Workspace is operational (the MSBuild/Roslyn infrastructure is running)
        // but no solution has been loaded via load_solution
        Assert.That(report.IsOperational, Is.True,
            "Workspace infrastructure is operational even before load_solution is called");
        Assert.That(report.HasLoadedSolution, Is.False,
            "No solution has been loaded yet");
        Assert.That(report.ProjectCount, Is.Zero,
            "No projects without a loaded solution");
        Assert.That(report.Summary, Does.Contain("No solution").Or.Contain("no solution").Or.Contain("load_solution"),
            "Summary should guide user to call load_solution");
    }
}
