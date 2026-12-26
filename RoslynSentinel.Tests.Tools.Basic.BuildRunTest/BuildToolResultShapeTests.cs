using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

/// <summary>
/// Shape of the projected BuildResult returned by the BuildTool tool (quickBuild): green builds carry counts only,
/// failed builds carry a breakdown and every error inline (the result marshaller pages a long list).
/// </summary>
// KNOWN FLAKE on full/parallel runs (spawns child processes through ChildProcessCapture): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// Suspected cause: ChildProcessCapture's pool-backed async pipe reads starved under load. Reference fix to copy if confirmed: GitProcess.TryRun dedicated reader threads (docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class BuildToolResultShapeTests
{
    private IWorkspaceManager _workspaceManager;
    private WorkspaceServiceSet _workspaceTools;
    private string _tempDir;

    [SetUp]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "BuildToolResultShapeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");

        _workspaceTools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static string SimpleSource => "namespace TestProj; public class Order { public int Id { get; set; } }";

    // One CS0246 (undeclared type) per field, so the error count is exactly 'count'.
    private static string ManyErrorsSource(int count) =>
        "namespace TestProj; public class Many { "
        + string.Concat(Enumerable.Range(1, count).Select(i => $"public UndeclaredType F{i}; "))
        + "}";

    // A compiling source with one CS0219 warning (assigned but never used) and no errors.
    private static string WarningOnlySource => "namespace TestProj; public class Warn { public void M() { int unused = 0; } }";

    [Test]
    public async Task Build_QuickBuild_FailedSolution_ReturnsBreakdownByProjectAndAllErrors()
    {
        SetSource(ManyErrorsSource(21), "Many.cs");

        var ex = await Assert.ThrowsAsync<RoslynSentinel.Engines.BuildTest.BuildFailedException>(async () =>
            await _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild, maxDetails: 5));

        var data = ex!.Result;
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Failed));
        Assert.That(data.Errors, Has.Count.EqualTo(21), "maxDetails no longer caps errors: all of them are inline.");
        Assert.That(data.Breakdown, Is.Not.Null);

        var project = data.Breakdown!.ByProject.Single();
        Assert.That(project.Project, Is.EqualTo("TestProj"));
        Assert.That(project.ErrorCount, Is.EqualTo(21), "the breakdown counts every error, not just the listed ones.");
        Assert.That(project.IsRootCause, Is.True);

        var file = data.Breakdown.ByFile.Single();
        Assert.That(file.File, Does.Contain("Many.cs"));
        Assert.That(file.ErrorCount, Is.EqualTo(21));
        Assert.That(data.DownstreamErrorCount, Is.Zero);
    }

    [Test]
    public async Task Build_QuickBuild_FailedProjectScope_BreakdownNamesTheProject()
    {
        SetSource(ManyErrorsSource(3), "Many.cs");

        var ex = await Assert.ThrowsAsync<RoslynSentinel.Engines.BuildTest.BuildFailedException>(async () =>
            await _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild, scope: ScopeLevel.project, scopeName: "TestProj"));

        var data = ex!.Result;
        Assert.That(data.Breakdown, Is.Not.Null);
        Assert.That(data.Breakdown!.ByProject.Single().Project, Is.EqualTo("TestProj"), "project-scope diagnostics must carry the project name, not (unknown).");
    }

    [Test]
    public async Task Build_QuickBuild_FailedFileScope_BreakdownNamesTheProject()
    {
        // File scope resolves scopeName to an absolute path, so the document must carry that absolute FilePath.
        var filePath = Path.Combine(_tempDir, "Many.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [("Many.cs", ManyErrorsSource(3), filePath)]);
        _workspaceManager.SetTestSolution(solution);

        var ex = await Assert.ThrowsAsync<RoslynSentinel.Engines.BuildTest.BuildFailedException>(async () =>
            await _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild, scope: ScopeLevel.file, scopeName: filePath));

        var data = ex!.Result;
        Assert.That(data.Breakdown, Is.Not.Null);
        Assert.That(data.Breakdown!.ByProject.Single().Project, Is.EqualTo("TestProj"), "file-scope diagnostics must carry the owning project name, not (unknown).");
    }

    [Test]
    public async Task Build_QuickBuild_Green_HasNoListsAndNoTails()
    {
        SetSource(SimpleSource, "Test.cs");

        var result = await _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild);

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (BuildResult)result;
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Succeeded));
        Assert.That(data.ProjectsCompiled, Is.Not.Empty);
        Assert.That(data.Errors, Is.Empty);
        Assert.That(data.Warnings, Is.Empty);
        Assert.That(data.ErrorSummary, Is.Empty);
        Assert.That(data.WarningSummary, Is.Empty);
        Assert.That(data.Breakdown, Is.Null);
        Assert.That(data.StdoutTail, Is.Null);
        Assert.That(data.StderrTail, Is.Null);
    }

    [Test]
    public async Task Build_QuickBuild_MoreErrorsThanTheOldCap_ReturnsAllOfThemInline()
    {
        SetSource(ManyErrorsSource(25), "Many.cs");

        var ex = await Assert.ThrowsAsync<RoslynSentinel.Engines.BuildTest.BuildFailedException>(async () =>
            await _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        var data = ex!.Result;
        Assert.That(data.ErrorCount, Is.EqualTo(25));
        Assert.That(data.Errors, Has.Count.EqualTo(25), "the old default cap was 20; every error is inline now and the marshaller pages a long list.");
    }

    [Test]
    public async Task Build_QuickBuild_IncludeWarnings_ReturnsWarningList()
    {
        SetSource(WarningOnlySource, "Warn.cs");

        var result = await _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild, includeWarnings: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (BuildResult)result;
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Succeeded));
        Assert.That(data.WarningCount, Is.GreaterThan(0));
        Assert.That(data.Warnings, Is.Not.Empty, "includeWarnings=true returns the warning list.");
    }

    [Test]
    public async Task RedBuild_PayloadAndErrorData()
    {
        SetSource(ManyErrorsSource(1), "Many.cs");

        var ex = await Assert.ThrowsAsync<RoslynSentinel.Engines.BuildTest.BuildFailedException>(async () =>
            await _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        var error = ServiceError.Expect<object>(() => throw ex!);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.BuildFailed));
        var envelope = await ToolCall.RunAsync<object>("test", Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, () => throw ex!);
        Assert.That(envelope.ErrorCode, Is.Null, "the code is sent once, in errorData.");
        var data = ex!.Result;
        Assert.That(data.Outcome, Is.EqualTo(BuildOutcome.Failed));
        Assert.That(data.ErrorCount, Is.EqualTo(1));
        Assert.That(data.Errors, Has.Count.EqualTo(1));
        Assert.That(data.Breakdown, Is.Not.Null);
        var fact = error.Facts.OfType<RoslynSentinel.Engines.BuildTest.BuildHint>().Single();
        Assert.That(fact.Key, Is.EqualTo(RoslynSentinel.Engines.BuildTest.BuildHintKey.FixBuildErrors));
        Assert.That(error.Facts, Is.EqualTo(data.Facts), "the exception is built from the enriched payload.");
    }

    [Test]
    public async Task RedBuild_WithDrift_AddsDriftFact()
    {
        SetSource(ManyErrorsSource(1), "Many.cs");
        ((RoslynSentinel.Tests.Fakes.FakeWorkspaceManager)_workspaceManager).ExternalFileChanges.Add(Path.Combine(_tempDir, "Changed.cs"));

        var ex = await Assert.ThrowsAsync<RoslynSentinel.Engines.BuildTest.BuildFailedException>(async () =>
            await _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild));

        var data = ex!.Result;
        Assert.That(data.Facts, Does.Contain(new RoslynSentinel.Engines.Core.WorkspaceManagement.DriftHint(RoslynSentinel.Engines.Core.WorkspaceManagement.DriftHintKey.BuildMayBeStale)));
    }

    [Test]
    public async Task ProjectCountSerializesNotNames()
    {
        SetSource(SimpleSource, "Test.cs");

        var result = await _workspaceTools.WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild);

        var data = (BuildResult)result;
        var wire = System.Text.Json.JsonSerializer.SerializeToElement(data, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.That(wire.GetProperty("projectCount").GetInt32(), Is.EqualTo(1));
        Assert.That(wire.TryGetProperty("projectsCompiled", out _), Is.False);
        Assert.That(wire.TryGetProperty("downstreamErrorCount", out _), Is.True);
        Assert.That(data.ProjectsCompiled, Is.EqualTo(new[] { "TestProj" }), "the names stay available in process.");
    }
}
