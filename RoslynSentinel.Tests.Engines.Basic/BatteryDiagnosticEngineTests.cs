// Battery #10 -> ValidationEngine / MetricsEngine / DiagnosticEngine / SecurityEngine
// Adds dedicated XxxEngineTests fixture classes for 4 more engine classes.
// All tests run in-memory via AdhocWorkspace (no MSBuild/project-file loading).

using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("DiagnosticEngine")] // sentinel:auto-category
[Category("DiagnosticSummary")] // sentinel:auto-category
public class BatteryDiagnosticEngineTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private DiagnosticEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestEngines.DiagnosticEngine(_workspaceManager);

        var solution = TestSolutionBuilder.CreateSolutionWithProject("Source",
            [("Clean.cs", "public class Clean { public int Add(int a, int b) => a + b; }")]);
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    [Test]
    public async Task GetFileDiagnostics_CleanFile_ReturnsZeroErrors()
    {
        var summary = await _engine.GetFileDiagnosticsAsync("Clean.cs");

        Assert.That(summary.Errors, Is.Zero, "Clean file should report no errors");
    }

    [Test]
    public async Task GetFileDiagnostics_UnknownFile_ThrowsFileNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(
            () => _engine.GetFileDiagnosticsAsync("DoesNotExist.cs"));
    }

    [Test]
    public async Task GetProjectDiagnostics_KnownProject_ReturnsSummaryWithNonNegativeCounts()
    {
        var summary = await _engine.GetProjectDiagnosticsAsync("Source");

        Assert.That(summary, Is.Not.Null, "Known project should return a summary");
        Assert.That(summary, Is.Not.Null, "Known project should succeed");
        Assert.That(summary.Errors, Is.Zero, "Known project should report no errors");
        Assert.That(summary.Warnings, Is.Zero, "Known project should report no warnings");
    }
}
