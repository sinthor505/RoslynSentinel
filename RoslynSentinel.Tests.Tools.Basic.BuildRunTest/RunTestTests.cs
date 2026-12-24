// Coverage for the RunTestTool MCP tool (docs/current/plan-runtest-tool-v1.md). Uses TestSolutionFixture
// (the ContosoOrders sample, which ships a real xUnit test project) rather than the in-memory
// TestSolutionBuilder path, since RunTestTool shells out to a real `dotnet test` subprocess against
// files on disk -> same real-process rationale as BuildEngine's fullBuild path.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

// No test here loads a solution through MSBuild: the engine only needs project and solution paths (DiskProjectsWorkspace).
// Treat a timeout failure on a full run as a suspected flake; re-run the class alone first.
// KNOWN FLAKE on full/parallel runs (spawns child processes through ChildProcessCapture): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// Suspected cause: ChildProcessCapture's pool-backed async pipe reads starved under load. Reference fix to copy if confirmed: GitProcess.TryRun dedicated reader threads (docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("TestRunResult")] // sentinel:auto-category
[Category("WorkspaceTools")] // sentinel:auto-category
[Category("OutOfProcess")] // starts git/dotnet/powershell processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class RunTestTests
{
    private static WorkspaceServiceSet BuildTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);

    private const string FailingTestSource = """
        using ContosoOrders.Core;

        using Xunit;

        namespace ContosoOrders.Tests;

        public class FailingTests
        {
            [Fact]
            public void AlwaysFails()
            {
                Assert.Fail("distinct solitary failure");
            }
        }
        """;

    private const string FailingTestWithOutputSource = """
        using Xunit;
        using Xunit.Abstractions;

        namespace ContosoOrders.Tests;

        public class FailingOutputTests
        {
            private readonly ITestOutputHelper _output;

            public FailingOutputTests(ITestOutputHelper output)
            {
                _output = output;
            }

            [Fact]
            public void WritesOutputThenFails()
            {
                _output.WriteLine("RSMARKER-FAILED-OUTPUT-42");
                Assert.Fail("boom");
            }

            [Fact]
            public void Passes()
            {
                _output.WriteLine("RSMARKER-PASSED");
                Assert.True(true);
            }
        }
        """;

    [Test]
    [Category("TestCaseResult")] // sentinel:auto-category
    public async Task RunTest_FailedTestWithCapturedOutput_SurfacesOutputAndNothingForPassedTestsAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingOutputTests.cs"), FailingTestWithOutputSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, resultsType: TestResultsFilter.all, timeoutSeconds: 120, includeOutput: true));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(TestRunOutcome.TestsFailed));
        Assert.That(data.FailedCount, Is.EqualTo(1));

        var failedTest = data.Results.Single(r => r.Outcome == TestOutcome.Failed);
        Assert.That(failedTest.Output, Is.Not.Null.And.Contains("RSMARKER-FAILED-OUTPUT-42"), "Failed test should have captured output with the marker");

        var passedTests = data.Results.Where(r => r.Outcome == TestOutcome.Passed).ToList();
        Assert.That(passedTests, Is.Not.Empty, "Should have at least one passed test");
        foreach (var passed in passedTests)
        {
            Assert.That(passed.Output, Is.Null, "Passed tests should never have Output");
        }
    }

    [Test]
    [Category("TestCaseResult")] // sentinel:auto-category
    public async Task RunTest_MixedPassAndFail_ReportsCountsAndFailureMessageAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingTests.cs"), FailingTestSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, timeoutSeconds: 120, includeOutput: true));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(TestRunOutcome.TestsFailed));
        Assert.That(data.PassedCount, Is.EqualTo(2));
        Assert.That(data.FailedCount, Is.EqualTo(1));
        var failure = data.Results.Single(r => r.Outcome == TestOutcome.Failed);
        Assert.That(failure.ErrorMessage, Is.Not.Null.And.Not.Empty);
        // Tails are diagnostic material for a run that went wrong -> kept when the run is not clean.
        Assert.That(data.StdoutTail, Is.Not.Null.And.Not.Empty);
        Assert.That(data.Facts.OfType<TestRunHint>().Select(hint => hint.Key), Is.EqualTo(new[] { TestRunHintKey.RerunFirstFailure }), "the re-run of the first failing test is a fact on the result");
    }

    // A clean run drops the raw stdout/stderr tails at the tool boundary (the engine still returns
    // them) and keeps the totals in the payload counts, so the response stays small enough to inline.
    [Test]
    public async Task RunTest_CleanRun_DropsTailsAndSetsCountsAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, timeoutSeconds: 120));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(TestRunOutcome.Passed));
        Assert.That(data.StdoutTail, Is.Null);
        Assert.That(data.StderrTail, Is.Null);
        Assert.That(data.PassedCount + data.SkippedCount, Is.EqualTo(data.TotalCount));
        Assert.That(data.FailedCount, Is.Zero);
    }

    [Test]
    public async Task RunTest_ScopeProjectUnresolvedScopeName_ReturnsNotFoundAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());
        workspaceManager.SolutionPath = fixture.SolutionPath;
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.project, scopeName: "DoesNotExist"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.Message, Does.Contain("DoesNotExist"));
    }

    [Test]
    public async Task RunTest_ScopeFile_ReturnsInvalidArgumentExplainingUnsupportedAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.file));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("scope=file"));
    }

    // Known intermittent failure under a full/parallel Battery run (passes isolated and on rerun) ->
    // same TestSolutionFixture.Dispose()/RunTestTool-subprocess file-handle race as the comment on
    // RunTest_FilterMatchesZeroTests_DetailReportsZeroMatchAsync below; not specific to this test.
    [Test]
    public async Task RunTest_FilterNarrowsToOneTest_TotalCountOneAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingTests.cs"), FailingTestSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, filter: "FullyQualifiedName~AlwaysFails", timeoutSeconds: 120));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.TotalCount, Is.EqualTo(1));
        Assert.That(data.FailedCount, Is.EqualTo(1));
    }

    // Known intermittent failure under a full/parallel Battery run (passes isolated and on rerun):
    // TestSolutionFixture.Dispose()'s Directory.Delete can race this test's own RunTestTool subprocess
    // not having fully released its file handles yet, throwing IOException on a .csproj file still
    // "in use by another process." Documented as a known, pre-existing, distinct issue in
    // docs/current/blockers/closed/blocking_error_persistentworkspacemanager_dispose_race_crashes_process.md's
    // "Secondary symptom" section -> not the PersistentWorkspaceManager.Dispose() deadlock fixed in
    // finding_dispose_waithandle_deadlock.md, which this test also exercises but did not cause.
    [Test]
    public async Task RunTest_FilterMatchesZeroTests_DetailReportsZeroMatchAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, filter: "FullyQualifiedName~NoSuchTestNameAnywhere", timeoutSeconds: 120));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.TotalCount, Is.Zero);
        Assert.That(data.Outcome, Is.EqualTo(TestRunOutcome.NoTestsMatched), "a zero-match filter is NoTestsMatched and stays a non-error.");
        Assert.That(data.Detail, Is.Not.Null);
        Assert.That(data.ProjectSummaries, Is.Not.Empty);
        Assert.That(data.ProjectSummaries, Has.All.Property(nameof(ProjectTestSummary.Detail)).Null, "the zero-match sentence is reported once at run level, not per project.");
    }

    // No integration test for a rejected --filter here: the fixture project uses xunit, whose adapter
    // reports a malformed filter as 0 matched tests; the NUnit adapter's rejection text is covered by
    // TestRunOutcomeTests (InvalidFilterDetail).

    // Known intermittent failure under a full/parallel Battery run (passes isolated and on rerun) ->
    // same TestSolutionFixture.Dispose()/RunTestTool-subprocess file-handle race as the comment on
    // RunTest_FilterMatchesZeroTests_DetailReportsZeroMatchAsync below; not specific to this test.
    [Test]
    public async Task RunTest_FailureSummary_GroupsBySignatureDescendingByCountAsync()
    {
        const string sharedFailureSource = """
            using Xunit;

            namespace ContosoOrders.Tests;

            public class SharedFailureTests
            {
                [Fact]
                public void Fails1() => Assert.Fail("shared repeated failure");

                [Fact]
                public void Fails2() => Assert.Fail("shared repeated failure");

                [Fact]
                public void Fails3() => Assert.Fail("shared repeated failure");

                [Fact]
                public void Fails4() => Assert.Fail("shared repeated failure");

                [Fact]
                public void Fails5() => Assert.Fail("shared repeated failure");
            }
            """;

        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingTests.cs"), FailingTestSource, reloadSolution: false);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "SharedFailureTests.cs"), sharedFailureSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, resultsType: TestResultsFilter.skipped, timeoutSeconds: 120));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.FailedCount, Is.EqualTo(6), "FailureSummary/FailedCount reflect the full run regardless of the resultsType filter applied to Results.");
        Assert.That(data.FailureSummary, Is.Not.Empty);
        Assert.That(data.FailureSummary[0].Count, Is.EqualTo(5), "the shared-message group of 5 must sort first (descending by Count).");
        Assert.That(data.FailureSummary.Sum(g => g.Count), Is.EqualTo(6));
    }

    [Test]
    [Category("TestCaseResult")] // sentinel:auto-category
    public async Task RunTest_ResultsTypeFailed_ReturnsOnlyFailedEntriesAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingTests.cs"), FailingTestSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, resultsType: TestResultsFilter.failed, timeoutSeconds: 120));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.Results, Is.Not.Empty);
        Assert.That(data.Results, Has.All.Matches<TestCaseResult>(r => r?.Outcome == TestOutcome.Failed));
    }

    [Test]
    public async Task RunTest_SummaryTrue_OmitsResultsRegardlessOfResultsTypeAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingTests.cs"), FailingTestSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, resultsType: TestResultsFilter.all, summary: true, timeoutSeconds: 120));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        var data = (TestRunResult)result.SuccessData!;
        var named = data.Results.Single();
        Assert.That(named.Outcome, Is.EqualTo(TestOutcome.Failed));
        Assert.That(named.TestName, Does.Contain("AlwaysFails"));
        Assert.That(named.ErrorMessage, Is.Null);
        Assert.That(named.ErrorStackTrace, Is.Null);
        Assert.That(named.Output, Is.Null);
        Assert.That(named.ClassName, Is.EqualTo("ContosoOrders.Tests.FailingTests"));
        Assert.That(named.ProjectName, Is.EqualTo("ContosoOrders.Tests"));
        Assert.That(data.FailedCount, Is.EqualTo(1));
        Assert.That(data.FailureSummary, Is.Not.Empty);
    }

    [Test]
    public async Task RunTest_SummaryTrue_ReportsNoOmittedResultsAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingTests.cs"), FailingTestSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, summary: true, timeoutSeconds: 120));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.FailedCount, Is.EqualTo(1));
        Assert.That(data.OmittedResultCount, Is.Zero, "summary=true names every failed test here, so nothing is counted as omitted.");
    }

    [Test]
    public async Task RunTest_MaxDetailsBelowFailureCount_ReportsOmittedResultCountAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingTests.cs"), FailingTestSource, reloadSolution: false);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingOutputTests.cs"), FailingTestWithOutputSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, maxDetails: 1, timeoutSeconds: 120));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.FailedCount, Is.EqualTo(2));
        Assert.That(data.Results, Has.Count.EqualTo(1), "maxDetails caps the inline Results list.");
        Assert.That(data.OmittedResultCount, Is.EqualTo(1), "the one failed row beyond maxDetails is counted as omitted.");
    }

    [Test]
    public async Task RunTest_IncludeOutputTrue_KeepsStdoutTailOnFailingRunAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingTests.cs"), FailingTestSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, timeoutSeconds: 120, includeOutput: true));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(TestRunOutcome.TestsFailed));
        Assert.That(data.StdoutTail, Is.Not.Null.And.Not.Empty, "includeOutput: true keeps the stdout tail on a completed run with tests.");
    }

    // The inline rows share the projector's message budget; the run files hold the full data, so nothing is detached.
    [Test]
    public async Task FailedRun_HasRunFilesAndNoFullResults()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "FailingTests.cs"), FailingTestSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, timeoutSeconds: 120));

        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.TestRunFailed));
        Assert.That(result.Code, Is.EqualTo(FailureCode.TestRunFailed));
        Assert.That(result.ErrorCode, Is.Null, "the code is sent once, in errorData.");
        Assert.That(result.Detached, Is.Empty, "no full-results payload is stored.");
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(TestRunOutcome.TestsFailed));
        Assert.That(data.FailedCount, Is.EqualTo(1));
        Assert.That(data.TotalCount, Is.EqualTo(data.PassedCount + data.FailedCount + data.SkippedCount));
        Assert.That(data.FailureSummary, Is.Not.Empty);
        Assert.That(data.ProjectSummaries, Is.Not.Empty);
        Assert.That(result.ErrorData.Facts, Is.EqualTo(data.Facts), "the exception is built from the enriched payload.");
        var failed = data.Results.Single(r => r.Outcome == TestOutcome.Failed);
        Assert.That(failed.TestName, Does.Contain("AlwaysFails"), "the failed test name must be listed inline.");
        Assert.That(failed.ErrorMessage?.Length ?? 0, Is.LessThanOrEqualTo(TestRunResultProjector.SharedMessageBudget));
        Assert.That(data.RunFiles, Is.Not.Null);
        Assert.That(failed.DetailFile, Is.Not.Null);
        var detailPath = Path.Combine(workspaceManager.GetSolutionRoot()!, failed.DetailFile!);
        Assert.That(await File.ReadAllTextAsync(detailPath), Does.Contain("distinct solitary failure"));
    }

    [Test]
    public async Task CleanRun_IncludeOutputKeepsTails()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, timeoutSeconds: 120, includeOutput: true));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(TestRunOutcome.Passed));
        Assert.That(data.StdoutTail, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task RunTest_NoSolutionLoaded_ReturnsInvalidArgumentNotExceptionAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.Not.EqualTo("Exception"));
    }

    [Test]
    public async Task RunTest_RateLimitExceeded_ReturnsCleanErrorAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.EnforceRateLimits = true;
        var workspaceTools = BuildTools(workspaceManager);

        string? rateLimitError = null;
        for (var i = 0; i < 15 && rateLimitError is null; i++)
        {
            rateLimitError = workspaceManager.RateLimiter.CheckRateLimit("RunTest", 10);
        }

        Assert.That(rateLimitError, Is.Not.Null, "expected CheckRateLimit to start rejecting within 15 calls at a limit of 10.");

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.RateLimited));
    }

    // Diffs the shared temp dir before/after, so a sibling test's in-flight .trx would read as a
    // leftover: must not overlap the other (parallel) RunTestTool tests in this fixture.
    [Test]
    public async Task RunTest_RunFolder_KeepsTrxAndSummaryAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, timeoutSeconds: 120));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.RunFiles, Is.Not.Null);
        var runDirectory = Path.Combine(workspaceManager.GetSolutionRoot()!, data.RunFiles!.Directory);
        Assert.That(Path.Combine(runDirectory, "ContosoOrders.Tests.trx"), Does.Exist);
        Assert.That(Path.Combine(runDirectory, "summary.json"), Does.Exist);
    }

    // When a test project does not compile, `dotnet test` produces no TRX. The failing project and the
    // cause must be in the payload (ProjectSummaries and Detail), not only in the envelope, so a caller can see what broke without a GetLargeResultTool round trip.
    [TestCase(false)]
    [TestCase(true)]
    public async Task RunTest_ProjectFailsToBuild_ReportsBuildFailedWithErrorsAsync(bool summary)
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "BrokenTests.cs"),
            "namespace ContosoOrders.Tests; public class BrokenTests { this does not compile }", reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.project, scopeName: "ContosoOrders.Tests", summary: summary, timeoutSeconds: 120));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.BuildFailed));
        Assert.That(result.Code, Is.EqualTo(FailureCode.BuildFailed));
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.Outcome, Is.EqualTo(TestRunOutcome.BuildFailed));
        Assert.That(data.BuildErrors, Is.Not.Null.And.Not.Empty);
        Assert.That(data.BuildErrors!.Select(error => error.FilePath.ToString()), Has.Some.EndsWith("BrokenTests.cs"));
        Assert.That(data.Results, Is.Empty);
        Assert.That(data.TotalCount, Is.Zero);
        Assert.That(data.RunFiles, Is.Null, "a failed build saves no run files.");
        Assert.That(data.Facts.OfType<BuildHint>().Select(hint => hint.Key), Is.EqualTo(new[] { BuildHintKey.FixBuildErrors }));
        Assert.That(data.Facts.OfType<TestRunHint>(), Is.Empty);
    }

    // A failed run gets one re-run hint for its first failing test; a passing run gets none.
    [Test]
    public void FirstFailureRerunHint_FailedTests_HintForFailedRunOnly()
    {
        const string testName = "RoslynSentinel.Tests.Battery.Basic.SampleTests.Fails_Here";
        var failed = new TestRunResult(
            Outcome: TestRunOutcome.TestsFailed, ExitCode: 1, TotalCount: 1, PassedCount: 0, FailedCount: 1, SkippedCount: 0,
            FailureSummary: [], Results: [new TestCaseResult(testName, TestOutcome.Failed, TimeSpan.FromSeconds(1), "boom", null)],
            StdoutTail: null, StderrTail: null, Duration: TimeSpan.FromSeconds(1),
            ProjectSummaries: [new ProjectTestSummary("Some.Tests", Outcome: TestRunOutcome.TestsFailed, TotalCount: 1, PassedCount: 0, FailedCount: 1, SkippedCount: 0, Detail: null)]);
        var passed = new TestRunResult(
            Outcome: TestRunOutcome.Passed, ExitCode: 0, TotalCount: 1, PassedCount: 1, FailedCount: 0, SkippedCount: 0,
            FailureSummary: [], Results: [], StdoutTail: null, StderrTail: null, Duration: TimeSpan.FromSeconds(1),
            ProjectSummaries: []);

        Assert.That(WorkspaceBuildTestService.FirstFailureRerunHint(failed), Is.Not.Null);
        Assert.That(WorkspaceBuildTestService.FirstFailureRerunHint(failed with { Outcome = TestRunOutcome.TimedOut }), Is.Not.Null);
        Assert.That(WorkspaceBuildTestService.FirstFailureRerunHint(passed), Is.Null);
    }

    [TestCase("Ns.Cls", "Ns.Cls.Method(\"a b\")", "FullyQualifiedName~Ns.Cls.Method")]
    [TestCase("Ns.Cls", "Method(1,null)", "FullyQualifiedName~Ns.Cls.Method")]
    [TestCase(null, "Ns.Cls.Method(1)", "FullyQualifiedName~Ns.Cls.Method")]
    public void FirstFailureRerunHint_TestWithArguments_FilterHasNoArguments(string? className, string testName, string expectedFilter)
    {
        var row = new TestCaseResult(testName, TestOutcome.Failed, TimeSpan.Zero, "boom", null) { ClassName = className };
        var failed = new TestRunResult(
            Outcome: TestRunOutcome.TestsFailed, ExitCode: 1, TotalCount: 1, PassedCount: 0, FailedCount: 1, SkippedCount: 0,
            FailureSummary: [], Results: [row], StdoutTail: null, StderrTail: null, Duration: TimeSpan.Zero);

        var hint = WorkspaceBuildTestService.FirstFailureRerunHint(failed);

        Assert.That(hint!.Key, Is.EqualTo(TestRunHintKey.RerunFirstFailure));
        Assert.That(hint.Filter, Is.EqualTo(expectedFilter));
    }

    [Test]
    public async Task RunTest_EnvironmentParameter_ReachesTestProcessAsync()
    {
        const string envProbeSource = """
            using System;
            using Xunit;

            namespace ContosoOrders.Tests;

            public class EnvPassthroughTests
            {
                [Fact]
                public void EnvironmentVariableReachesTestProcess()
                {
                    Assert.Equal("passthrough-ok", Environment.GetEnvironmentVariable("ROSLYNSENTINEL_TEST_ENV_PASSTHROUGH"));
                }
            }
            """;
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = DiskProjectsWorkspace.ContosoOrders(fixture.SolutionPath);
        await fixture.AddFileToSolution(workspaceManager, Path.Combine("ContosoOrders.Tests", "EnvPassthroughTests.cs"), envProbeSource, reloadSolution: false);
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceBuildTest.RunTest(reason: "test message", scope: ScopeLevel.solution, filter: "FullyQualifiedName~EnvironmentVariableReachesTestProcess", timeoutSeconds: 120, environment: new Dictionary<string, string> { ["ROSLYNSENTINEL_TEST_ENV_PASSTHROUGH"] = "passthrough-ok" }));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var data = (TestRunResult)result.SuccessData!;
        Assert.That(data.PassedCount, Is.EqualTo(1));
        Assert.That(data.FailedCount, Is.EqualTo(0));
    }
}
