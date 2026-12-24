using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using RoslynSentinel.Common.ChildProcess;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Git;
using RoslynSentinel.Common.BuildModel;

namespace RoslynSentinel.Engines.BuildTest;

public record TestCaseResult(
    string TestName,
    TestOutcome Outcome,
    TimeSpan Duration,
    string? ErrorMessage,
    string? ErrorStackTrace,
    string? Output = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ClassName = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ProjectName = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? DetailFile = null
)
{
    /// <summary>The TRX testId that joins a result row to its test definition; never serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? TestId { get; init; }
}

public record ProjectTestSummary(
    string ProjectName,
    TestRunOutcome Outcome,
    int TotalCount,
    int PassedCount,
    int FailedCount,
    int SkippedCount,
    string? Detail
) : IOperationResult
{
    /// <summary>True when the project's run failed a test, timed out or errored; NoTestsMatched is not an error.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Outcome is not (TestRunOutcome.Passed or TestRunOutcome.NoTestsMatched);

    /// <summary>Failed when IsError; otherwise Success.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    /// <summary>FailureCode.TestRunFailed for TestsFailed; FailureCode.TestRunIncomplete for TimedOut and RunError; FailureCode.BuildFailed for BuildFailed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => Outcome switch
    {
        TestRunOutcome.TestsFailed => FailureCode.TestRunFailed,
        TestRunOutcome.TimedOut or TestRunOutcome.RunError => FailureCode.TestRunIncomplete,
        TestRunOutcome.BuildFailed => FailureCode.BuildFailed,
        _ => null,
    };

    /// <summary>The detail, or a fallback text, when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => IsError ? (Detail ?? "Test run failed") : null;
}

public record TestRunResult(
    TestRunOutcome Outcome,
    int ExitCode,
    int TotalCount,
    int PassedCount,
    int FailedCount,
    int SkippedCount,
    List<GroupedCountSummary> FailureSummary,
    List<TestCaseResult> Results,
    string? StdoutTail,
    string? StderrTail,
    TimeSpan Duration,
    string? Detail = null,
    List<ProjectTestSummary>? ProjectSummaries = null,
    int OmittedResultCount = 0,
    // The suite the run used (fast skips the OutOfProcess fixtures); set by the RunTest tool, null for an engine-level run.
    TestSuite? Suite = null,
    // Full sha of the worktree's HEAD; set by the RunTest tool only when repoPath was supplied.
    string? WorktreeCommit = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null
) : IOperationResult, IOtherDataResult, RoslynSentinel.Common.EngineHints.IHasFacts
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Facts the engine reports for the Services layer to render; never serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    /// <summary>True when the test adapter rejected the --filter expression; never serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool FilterRejected { get; init; }

    /// <summary>True when `dotnet test` reported that the test run was aborted, so the TRX may be partial; never serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool TestHostAborted { get; init; }

    /// <summary>The files this run was saved to; null when they were not written. Omitted from JSON when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TestRunFiles? RunFiles { get; init; }

    /// <summary>Tests that failed in the first run and passed when rerun alone; null when none. Omitted from JSON when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<RerunPass>? PassedOnRerun { get; init; }

    /// <summary>How the rerun of failed tests ended; null when nothing failed. Omitted from JSON when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RerunState? RerunState { get; init; }

    /// <summary>Why failed tests were not, or not all, rerun; null otherwise. Omitted from JSON when null.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RerunNote { get; init; }

    /// <summary>The errors of a failed build; null unless the outcome is BuildFailed. Omitted from JSON when null.</summary>
    [ResultRecords]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<DiagnosticInfo>? BuildErrors { get; init; }

    /// <summary>True unless the outcome is Passed or NoTestsMatched (a zero-match run stays a non-error, decision 2026-11-11).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Outcome is not (TestRunOutcome.Passed or TestRunOutcome.NoTestsMatched);

    /// <summary>False when the run timed out, errored or failed to build (no usable result); true for Passed, TestsFailed and NoTestsMatched.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RanToCompletion => Outcome is not (TestRunOutcome.TimedOut or TestRunOutcome.RunError or TestRunOutcome.BuildFailed);

    /// <summary>Failed when IsError; otherwise Success.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    /// <summary>FailureCode.TestRunIncomplete for TimedOut and RunError; FailureCode.TestRunFailed for TestsFailed; FailureCode.BuildFailed for BuildFailed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => Outcome switch
    {
        TestRunOutcome.TimedOut or TestRunOutcome.RunError => FailureCode.TestRunIncomplete,
        TestRunOutcome.TestsFailed => FailureCode.TestRunFailed,
        TestRunOutcome.BuildFailed => FailureCode.BuildFailed,
        _ => null,
    };

    /// <summary>Detail, or a count or incomplete-run text, when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => !IsError ? null : (Detail ?? (Outcome == TestRunOutcome.TestsFailed ? $"{FailedCount} of {TotalCount} tests failed" : "Test run did not complete"));
}

public class TestRunEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public TestRunEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>Prefix of the stderr line `dotnet test` prints when a `[SetUpFixture]` `[OneTimeTearDown]` throws.</summary>
    public const string TearDownFailureSignaturePrefix = "TearDown failed for test fixture ";

    /// <summary>Adapter message fragment that NUnit's test executor writes when a `--filter` expression is malformed.</summary>
    public const string InvalidFilterSignature = "Incorrect format for TestCaseFilter";

    /// <summary>Failed tests are rerun alone only when the first run has at most this many failures.</summary>
    public const int MaxFailuresForRerun = 20;

    /// <summary>Fragment of the line `dotnet test` prints when the test host crashed or was killed during the run.</summary>
    public const string TestRunAbortedSignature = "test run was aborted";

    /// <summary>Builds once, then runs `dotnet test --no-build` per test project (all projects at once, or one at a time when
    /// <paramref name="sequential"/> is true; per-project results stay in project-name order and failed tests are rerun one project
    /// at a time), into this server instance's .roslynsentinel/build/&lt;instance&gt;/
    /// artifacts directory (always; the projects' own bin/obj are not written) while holding the server-wide
    /// <see cref="BuildGate"/> for the whole run. A failed build reports BuildFailed, runs no test and saves no run files. <paramref name="useScratchDir"/> is obsolete and ignored; it stays
    /// so existing callers compile. (No [Obsolete] attribute: it would raise CS0618 at every caller for a no-op.)</summary>
    /// <exception cref="TestRunFailedException">The run did not pass (tests failed, the build failed, it timed out or errored); it carries the result. Run files are already saved.</exception>
    /// <param name="repoRoot">A validated git worktree root (see <see cref="RepoWorktrees.TryResolve"/>) of the loaded solution's repository, or null for the loaded tree. When set, each test project runs from the worktree's copy of its project file (same repository-relative path) and the artifacts directory is the worktree's own .roslynsentinel/build/&lt;instance&gt;/, so the loaded tree's bin/obj and output are untouched. scopeName still names a loaded-solution project.</param>
    public async Task<TestRunResult> RunAsync(
        ScopeLevel scope,
        string? scopeName,
        string? filter,
        TestResultsFilter resultsType,
        int maxDetails,
        int timeoutSeconds,
        bool summary = false,
        bool useScratchDir = false,
        IReadOnlyDictionary<string, string>? environment = null,
        TestSuite suite = TestSuite.fast,
        string? repoRoot = null,
        bool sequential = false,
        CancellationToken cancellationToken = default)
    {
        var start = DateTime.UtcNow;

        if (scope == ScopeLevel.file)
        {
            throw new InvalidArgumentException("scope=file is not supported for a test run - there is no per-file test-execution unit in `dotnet test`. Use scope=project or scope=solution, optionally narrowed with filter.");
        }

        List<(string Name, string Path)> targets;
        if (scope == ScopeLevel.project)
        {
            if (string.IsNullOrEmpty(scopeName))
            {
                throw new InvalidArgumentException("scopeName (projectName) is required when scope=project.");
            }

            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var project = ProjectLookup.FindProject(solution, scopeName);
            if (project is null)
            {
                throw new NotFoundException(ProjectNotFoundDetail.Build(scopeName, solution.Projects.Select(p => p.Name).ToList(), nameof(scopeName)), missingTargetKind: MissingTargetKinds.Project, missingTargetName: scopeName);
            }

            if (project.FilePath is null)
            {
                throw new TestRunNotRunException($"Project '{project.Name}' is loaded but has no project file path (it is an in-memory project), so `dotnet test` has no project file to run.");
            }

            targets = [(project.Name, project.FilePath)];
        }
        else
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);

            targets = solution.Projects
                .Where(p => p.FilePath is not null && TestProjectCheck.IsTestProject(p))
                .Select(p => (p.Name, p.FilePath!))
                .OrderBy(t => t.Name)
                .ToList();

            if (targets.Count == 0)
            {
                throw new NoProjectsException("No test projects (referencing Microsoft.NET.Test.Sdk) were found in the loaded solution.");
            }
        }

        // dotnet test run once per test project rather than once against the whole solution/target
        // list: `dotnet test <solution>` fans out internally into one vstest invocation per test
        // project, and every one of those sub-invocations was writing to the *same* shared
        // `--logger trx;LogFileName=...` path, so only the last project to finish survived in the
        // parsed result -> every other project's counts were silently discarded. Giving each project
        // its own process and TRX file, then aggregating here, is what makes counts trustworthy for
        // scope=solution.
        var solutionPath = _workspaceManager.SolutionPath;
        if (repoRoot is not null)
        {
            // Worktree run: the loaded tree's project files become the worktree's copies, and the artifacts directory follows the
            // worktree's solution directory (when the loaded solution has no counterpart there, the first test project's directory).
            var worktreeTargets = new List<(string Name, string Path)>();
            foreach (var (name, path) in targets)
            {
                if (!RepoWorktrees.TryMapExisting(path, repoRoot, out var worktreeProjectPath, out var mapError))
                {
                    throw new TestRunNotRunException($"Test project '{name}': {mapError}");
                }

                worktreeTargets.Add((name, worktreeProjectPath));
            }

            targets = worktreeTargets;
            var worktreeSolutionPath = string.IsNullOrEmpty(solutionPath) ? null : RepoWorktrees.MapToWorktree(solutionPath, repoRoot);
            solutionPath = worktreeSolutionPath is not null && File.Exists(worktreeSolutionPath) ? worktreeSolutionPath : null;
        }

        // A multi-targeted project is listed once per framework; `dotnet test` runs all of them, so one run per project file.
        targets = targets.DistinctBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToList();

        var artifactsSolutionDirectory = Path.GetDirectoryName(string.IsNullOrEmpty(solutionPath) ? targets[0].Path : solutionPath)!;

        // The gate is taken once for the whole run (not per project); RunOneProjectAsync never acquires it,
        // so there is no nested acquisition. No competing-build probe: the run writes only its own
        // instance directory, and in-server runs are serialised by the gate.
        var gateLease = await BuildGate.Shared.AcquireAsync(BuildGateOperation.RunTest, BuildGate.DefaultMaxWait, cancellationToken);

        // The run folder belongs to the loaded solution root, also for a worktree run.
        var solutionRoot = _workspaceManager.GetSolutionRoot();
        TestRunFileStore store;
        var projectResults = new List<(TestRunResult Result, string ProjectName)>();
        var passedOnRerun = new List<RerunPass>();
        RerunState? rerunState = null;
        string? rerunNote = null;
        using (gateLease)
        {
            var buildFailure = await BuildTargetsAsync(scope, solutionPath, targets, artifactsSolutionDirectory, environment, timeoutSeconds, start, cancellationToken);
            if (buildFailure is not null)
            {
                throw new TestRunFailedException(buildFailure);
            }

            store = await TestRunFileStore.CreateAsync(solutionRoot, start, cancellationToken);
            // The concurrent runs share only the store (safe for this) and read-only inputs; arguments and child environment are built per run.
            projectResults.AddRange(await TestProjectScheduler.RunAllAsync(
                targets,
                sequential,
                async (target, token) =>
                {
                    var (name, path) = target;
                    try
                    {
                        // The fast suite adds the OutOfProcess exclusion only for NUnit projects: another adapter (xunit) rejects the TestCategory property.
                        var effectiveFilter = TestProjectDetector.UsesNUnitAdapter(path) ? TestSuiteFilter.Compose(filter, suite) : filter;
                        var result = await RunOneProjectAsync(name, path, filter, effectiveFilter, store.ResolveTrxPath(name), name, timeoutSeconds, artifactsSolutionDirectory, environment, store, token);
                        return (Result: result, ProjectName: name);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // One project's failure (dotnet did not start, malformed TRX) must not discard the other projects' results.
                        return (Result: ProjectRunError(ex), ProjectName: name);
                    }
                },
                cancellationToken));

            // Still under the lease: the rerun uses the binaries the build above wrote.
            (rerunState, rerunNote) = await RerunFailedTestsAsync(projectResults, targets, filter, suite, timeoutSeconds, artifactsSolutionDirectory, environment, store, passedOnRerun, cancellationToken);
        }

        var totalCount = projectResults.Sum(p => p.Result.TotalCount);
        var passedCount = projectResults.Sum(p => p.Result.PassedCount);
        var failedCount = projectResults.Sum(p => p.Result.FailedCount);
        var skippedCount = projectResults.Sum(p => p.Result.SkippedCount);
        var allRunCompleted = projectResults.All(p => p.Result.RanToCompletion);
        var overallOutcome = AggregateOutcome(projectResults.Select(p => p.Result.Outcome), totalCount);
        var allExitZero = projectResults.All(p => p.Result.ExitCode == 0);

        var allCaseResults = projectResults.SelectMany(p => p.Result.Results).ToList();

        // Saved before resultsType, summary and maxDetails apply, so the files hold every row.
        var commitRoot = repoRoot ?? solutionRoot;
        var commit = string.IsNullOrWhiteSpace(commitRoot) ? null : RepoWorktrees.ReadHeadCommit(commitRoot);
        var record = new TestRunRecord(store.RunId, start, commit, scope, scopeName, suite, filter);
        var rowsWithDetailFiles = store.AssignDetailFiles(allCaseResults);
        var runFiles = await store.WriteAsync(record, rowsWithDetailFiles, cancellationToken);
        if (runFiles is not null)
        {
            allCaseResults = rowsWithDetailFiles;
            var resultsByProject = new Dictionary<string, TestRunResult>(StringComparer.Ordinal);
            foreach (var (result, name) in projectResults)
            {
                resultsByProject[name] = result;
            }

            await store.WriteSummaryAsync(commit, TestSuiteFilter.Compose(filter, suite) ?? "", suite, parallel: !sequential && targets.Count > 1,
                (int)(DateTime.UtcNow - start).TotalSeconds, resultsByProject, passedOnRerun, rerunState, cancellationToken);
        }

        List<OtherDataItem>? otherData = null;
        if (store.FailureCause is not null)
        {
            var lost = runFiles is null ? "Run files were" : "The run summary was";
            otherData = [new OtherDataItem(OtherDataItem.Sources.RunTest, $"{lost} not saved: {store.FailureCause}", FindingSeverity.Caution)];
        }

        if (!string.IsNullOrWhiteSpace(solutionRoot))
        {
            _ = Task.Run(
                () => RuntimeStateRetention.SweepTestRuns(solutionRoot, TimeSpan.FromDays(TestRunRetentionOptions.RetentionDays), TestRunRetentionOptions.MaxTotalMb * 1024L * 1024L),
                CancellationToken.None);
        }

        var failedCaseResults = allCaseResults.Where(r => r.Outcome == TestOutcome.Failed).ToList();

        var testGroups = failedCaseResults
            .GroupBy(r => Signature(r.ErrorMessage))
            .Select(g => new GroupedCountSummary(Signature: g.Key, Count: g.Count(), ExampleRef: g.FirstInOrder().TestName))
            .OrderByDescending(g => g.Count)
            .ToList();
        // Per-project test failures are already counted above from failedCaseResults; the fixture
        // TearDown entries (absent from the TRX) are taken from the per-project summaries and prepended.
        var teardownEntries = projectResults
            .SelectMany(p => p.Result.FailureSummary)
            .Where(s => s.Signature.StartsWith(TearDownFailureSignaturePrefix, StringComparison.Ordinal))
            .ToList();
        var failureSummary = PrependTearDownFailures(testGroups, teardownEntries);

        IEnumerable<TestCaseResult> filtered = resultsType switch
        {
            TestResultsFilter.failed => allCaseResults.Where(r => r.Outcome == TestOutcome.Failed),
            TestResultsFilter.skipped => allCaseResults.Where(r => r.Outcome is TestOutcome.Skipped or TestOutcome.NotExecuted),
            _ => allCaseResults,
        };

        // Summary mode names the failed tests only, whatever resultsType asked for.
        var ordered = summary
            ? allCaseResults
                .Where(r => r.Outcome == TestOutcome.Failed)
                .Take(maxDetails)
                .Select(r => r with { ErrorMessage = null, ErrorStackTrace = null, Output = null })
                .ToList()
            : filtered
                .OrderBy(r => r.Outcome switch { TestOutcome.Failed => 0, TestOutcome.Skipped or TestOutcome.NotExecuted => 1, _ => 2 })
                .Take(maxDetails)
                .ToList();

        var projectSummaries = projectResults
            .Select(p => new ProjectTestSummary(
                ProjectName: p.ProjectName,
                Outcome: p.Result.Outcome,
                TotalCount: p.Result.TotalCount,
                PassedCount: p.Result.PassedCount,
                FailedCount: p.Result.FailedCount,
                SkippedCount: p.Result.SkippedCount,
                Detail: p.Result.Detail))
            .ToList();

        // Tails come from the failed and incomplete projects; from all of them when there is none.
        var troubledResults = projectResults.Where(p => TestRunFailedException.CodeFor(p.Result.Outcome) is not null).ToList();
        var tailResults = troubledResults.Count > 0 ? troubledResults : projectResults;

        var combinedStdoutTail = string.Join(
            Environment.NewLine + Environment.NewLine,
            tailResults.Where(p => p.Result.StdoutTail is not null).Select(p => $"── {p.ProjectName} ──{Environment.NewLine}{p.Result.StdoutTail}"));
        var combinedStderrTail = string.Join(
            Environment.NewLine + Environment.NewLine,
            tailResults.Where(p => p.Result.StderrTail is not null).Select(p => $"── {p.ProjectName} ──{Environment.NewLine}{p.Result.StderrTail}"));

        string? overallDetail = null;
        if (!allRunCompleted)
        {
            // Names only: each project keeps its own reason in ProjectSummaries.
            overallDetail = IncompleteDetailPrefix +
                string.Join(", ", projectResults.Where(p => !p.Result.RanToCompletion).Select(p => p.ProjectName));
        }
        else if (totalCount == 0)
        {
            overallDetail = !string.IsNullOrEmpty(filter)
                ? $"0 tests matched filter '{filter}' across {targets.Count} project(s)."
                : "No test projects found under the resolved scope.";
        }

        var runResult = new TestRunResult(
            Outcome: overallOutcome,
            ExitCode: allExitZero ? 0 : 1,
            TotalCount: totalCount,
            PassedCount: passedCount,
            FailedCount: failedCount,
            SkippedCount: skippedCount,
            FailureSummary: failureSummary,
            Results: ordered,
            StdoutTail: string.IsNullOrEmpty(combinedStdoutTail) ? null : combinedStdoutTail,
            StderrTail: string.IsNullOrEmpty(combinedStderrTail) ? null : combinedStderrTail,
            Duration: DateTime.UtcNow - start,
            Detail: overallDetail,
            ProjectSummaries: OrderProjectSummaries(projectSummaries),
            OtherData: otherData
        )
        {
            FilterRejected = projectResults.Any(p => p.Result.FilterRejected),
            RunFiles = runFiles,
            PassedOnRerun = passedOnRerun.Count > 0 ? passedOnRerun : null,
            RerunState = rerunState,
            RerunNote = rerunNote,
        };

        // Thrown after the run files are saved; the exception carries the whole result.
        if (TestRunFailedException.CodeFor(runResult.Outcome) is not null)
        {
            throw new TestRunFailedException(runResult);
        }

        return runResult;
    }

    // The result of a project whose run threw: RunError, no tests, the exception's type and sanitized message.
    private static TestRunResult ProjectRunError(Exception ex) => new(
        Outcome: TestRunOutcome.RunError,
        ExitCode: -1,
        TotalCount: 0,
        PassedCount: 0,
        FailedCount: 0,
        SkippedCount: 0,
        FailureSummary: [],
        Results: [],
        StdoutTail: null,
        StderrTail: null,
        Duration: TimeSpan.Zero,
        Detail: WorkspaceReloadCause.Sanitize(ex));

    /// <summary>The opening words of an incomplete run's <see cref="TestRunResult.Detail"/>; the project names follow.</summary>
    public const string IncompleteDetailPrefix = "Did not complete: ";

    /// <summary>Incomplete projects (timed out or run error) first, then failed ones, then the rest; otherwise in the given order.</summary>
    public static List<ProjectTestSummary> OrderProjectSummaries(IReadOnlyList<ProjectTestSummary> summaries) =>
        summaries
            .OrderBy(s => s.Outcome switch { TestRunOutcome.TimedOut or TestRunOutcome.RunError => 0, TestRunOutcome.TestsFailed => 1, _ => 2 })
            .ToList();

    /// <summary>Classifies one project's run. Precedence: TimedOut, then RunError (blame hang, no TRX, or a non-zero exit with no failed test),
    /// then TestsFailed (failedCount above 0), then NoTestsMatched (totalCount 0), then Passed.</summary>
    public static TestRunOutcome ClassifyOutcome(int exitCode, int failedCount, int totalCount, bool hung, bool timedOut, bool trxExists)
    {
        if (timedOut)
        {
            return TestRunOutcome.TimedOut;
        }

        if (hung || !trxExists || (exitCode != 0 && failedCount == 0))
        {
            return TestRunOutcome.RunError;
        }

        if (failedCount > 0)
        {
            return TestRunOutcome.TestsFailed;
        }

        return totalCount == 0 ? TestRunOutcome.NoTestsMatched : TestRunOutcome.Passed;
    }

    /// <summary>Combines per-project outcomes: TimedOut if any project timed out, else RunError if any errored, else TestsFailed if any project
    /// failed a test, else NoTestsMatched when no test ran in total, else Passed.</summary>
    public static TestRunOutcome AggregateOutcome(IEnumerable<TestRunOutcome> projectOutcomes, int totalCount)
    {
        var outcomes = projectOutcomes.ToList();
        if (outcomes.Contains(TestRunOutcome.TimedOut))
        {
            return TestRunOutcome.TimedOut;
        }

        if (outcomes.Contains(TestRunOutcome.RunError))
        {
            return TestRunOutcome.RunError;
        }

        if (outcomes.Contains(TestRunOutcome.TestsFailed))
        {
            return TestRunOutcome.TestsFailed;
        }

        return totalCount == 0 ? TestRunOutcome.NoTestsMatched : TestRunOutcome.Passed;
    }

    /// <summary>Detects a build-output file lock (MSB3021/MSB3026/MSB3027) in `dotnet test` output.
    /// Returns an actionable detail message, or null when no lock error is present.</summary>
    public static string? DetectFileLock(string stdout, string stderr)
    {
        foreach (var code in new[] { "MSB3021", "MSB3026", "MSB3027" })
        {
            if (stdout.Contains(code, StringComparison.Ordinal) || stderr.Contains(code, StringComparison.Ordinal))
            {
                return "Build failed to copy the output file - it is likely locked by a running process (e.g. this MCP server or an IDE holding the binary). Close the process holding the file and retry. A running Visual Studio Test Explorer testhost is a common holder.";
            }
        }

        return null;
    }

    /// <summary>Arguments that make `dotnet test` abort a hung test host after a per-test timeout
    /// (`--blame-hang`), so one hung test cannot consume the whole per-project timeout. The per-test
    /// timeout is kept slightly under the per-project <paramref name="timeoutSeconds"/> so the abort
    /// fires first, with a 30s floor. No dump is written (`--blame-hang-dump-type none`).</summary>
    public static IReadOnlyList<string> BlameHangArguments(int timeoutSeconds)
    {
        return
        [
            "--blame-hang",
            "--blame-hang-dump-type",
            "none",
            "--blame-hang-timeout",
            $"{Math.Max(30, timeoutSeconds - 5)}s",
        ];
    }

    /// <summary>Extracts the name of the test that was running when `dotnet test --blame-hang` aborted a
    /// hung test host. The name is taken from the marker line or, when the marker line ends without
    /// one, from the next non-blank line. Returns null when the marker is absent or no name follows.</summary>
    public static string? ParseHungTestName(string stdout)
    {
        const string Marker = "The test running when the crash occurred:";
        var lines = stdout.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var index = lines[i].IndexOf(Marker, StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            var sameLine = lines[i][(index + Marker.Length)..].Trim();
            if (sameLine.Length > 0)
            {
                return sameLine;
            }

            for (var j = i + 1; j < lines.Length; j++)
            {
                var next = lines[j].Trim();
                if (next.Length > 0)
                {
                    return next;
                }
            }

            return null;
        }

        return null;
    }

    /// <summary>Parses `[OneTimeTearDown]` failures of a `[SetUpFixture]` out of `dotnet test` stderr. Those failures
    /// never reach the TRX, so each one becomes a grouped summary entry (merged by fixture and message).</summary>
    public static List<GroupedCountSummary> ParseFixtureTearDownFailures(string stderr)
    {
        var entries = new List<(string Signature, string Fixture)>();
        if (string.IsNullOrEmpty(stderr))
        {
            return [];
        }

        var lines = stderr.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (!line.StartsWith(TearDownFailureSignaturePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var fixture = line[TearDownFailureSignaturePrefix.Length..].Trim();
            var messageLines = new List<string>();
            for (var j = i + 1; j < lines.Length; j++)
            {
                var next = lines[j].Trim();
                if (next.Length == 0 || next.StartsWith("StackTrace:", StringComparison.Ordinal))
                {
                    break;
                }

                messageLines.Add(next);
            }

            var signature = $"{TearDownFailureSignaturePrefix}{fixture}: {string.Join(" ", messageLines)}";
            if (signature.Length > 200)
            {
                signature = signature[..197] + "...";
            }

            entries.Add((signature, fixture));
        }

        return entries
            .GroupBy(e => e.Signature)
            .Select(g => new GroupedCountSummary(Signature: g.Key, Count: g.Count(), ExampleRef: g.FirstInOrder().Fixture))
            .ToList();
    }

    /// <summary>Fixture teardown entries go first so TestRunResultProjector.MaxFailureGroups cannot drop them when there are many failing-test groups.</summary>
    public static List<GroupedCountSummary> PrependTearDownFailures(List<GroupedCountSummary> testFailureGroups, IEnumerable<GroupedCountSummary> tearDownFailures)
    {
        var merged = new List<GroupedCountSummary>(tearDownFailures);
        merged.AddRange(testFailureGroups);
        return merged;
    }

    /// <summary>Returns the detail text for a run whose `--filter` the test adapter rejected (non-zero exit, adapter
    /// signature in stderr or stdout), or null when the filter was not rejected. Names the adapter line only, never
    /// a stack trace.</summary>
    public static string? InvalidFilterDetail(string? filter, int exitCode, string stdout, string stderr)
    {
        if (string.IsNullOrWhiteSpace(filter) || exitCode == 0)
        {
            return null;
        }

        static string? SignatureLine(string text) => text
            .Split('\n')
            .Select(line => line.Trim())
            .FirstInOrderOrDefault(line => line.Contains(InvalidFilterSignature, StringComparison.Ordinal));

        var line = SignatureLine(stderr) ?? SignatureLine(stdout);
        if (line is null)
        {
            return null;
        }

        if (line.Length > 300)
        {
            line = line[..300];
        }

        return $"{InvalidFilterDetailPrefix} '{filter}' (dotnet test exited with code {exitCode}); no test ran. Adapter message: {line} The filter is a `dotnet test --filter` expression such as FullyQualifiedName~ClassName or FullyQualifiedName~Namespace.Class.Method.";
    }

    /// <summary>The opening words of every <see cref="InvalidFilterDetail"/> text.</summary>
    public const string InvalidFilterDetailPrefix = "The test adapter rejected the filter";

    /// <summary>The detail text for a run that exited without writing a TRX (and had no file lock or rejected filter to name): the exit code,
    /// and when stdout and stderr were both empty the known cause of a silent exit plus the ways to confirm it. Facts and options only.</summary>
    public static string NoTrxDetail(int exitCode, string stdout, string stderr)
    {
        var detail = $"No TRX result file was produced - the run failed before any test adapter reported results. dotnet test exited with code {exitCode}.";
        if (string.IsNullOrWhiteSpace(stdout) && string.IsNullOrWhiteSpace(stderr))
        {
            detail += " " + SilentExitDetail;
        }

        return detail;
    }

    // Builds once before any test run: the solution file (scope=solution) when there is one, otherwise each target project in turn.
    // Returns null when everything built; otherwise the whole run's result (BuildFailed, or TimedOut), with no tests.
    private static async Task<TestRunResult?> BuildTargetsAsync(
        ScopeLevel scope,
        string? solutionPath,
        List<(string Name, string Path)> targets,
        string artifactsSolutionDirectory,
        IReadOnlyDictionary<string, string>? environment,
        int timeoutSeconds,
        DateTime start,
        CancellationToken cancellationToken)
    {
        List<string> buildPaths = scope == ScopeLevel.solution && !string.IsNullOrEmpty(solutionPath) && File.Exists(solutionPath)
            ? [solutionPath]
            : targets.Select(t => t.Path).ToList();
        var targetNames = targets.Select(t => t.Name).ToList();

        // No worker node may outlive the build and hold its output files while the test runs start. Caller values win.
        var buildEnvironment = new Dictionary<string, string?> { ["MSBUILDDISABLENODEREUSE"] = "1" };
        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                if (string.IsNullOrEmpty(key)) { continue; }
                buildEnvironment[key] = value;
            }
        }

        foreach (var buildPath in buildPaths)
        {
            BuildResult build;
            try
            {
                build = await BuildEngine.RunDotnetBuildAsync(
                    buildPath,
                    Path.GetDirectoryName(buildPath)!,
                    targetNames,
                    BuildVerifyLevel.fullBuildThrowaway,
                    incremental: true,
                    artifactsSolutionDirectory: artifactsSolutionDirectory,
                    extraArguments: ["-nodeReuse:false", "--disable-build-servers"],
                    extraEnvironment: buildEnvironment,
                    timeout: TimeSpan.FromSeconds(timeoutSeconds),
                    startUtc: start,
                    cancellationToken);
            }
            catch (TimedOutException ex)
            {
                return new TestRunResult(
                    Outcome: TestRunOutcome.TimedOut,
                    ExitCode: -1,
                    TotalCount: 0,
                    PassedCount: 0,
                    FailedCount: 0,
                    SkippedCount: 0,
                    FailureSummary: [],
                    Results: [],
                    StdoutTail: null,
                    StderrTail: null,
                    Duration: DateTime.UtcNow - start,
                    Detail: ex.Message);
            }

            if (build.Outcome == BuildOutcome.Succeeded)
            {
                continue;
            }

            var detail = $"The build failed with {build.ErrorCount} error(s); no test ran.";
            if (DetectFileLock(build.StdoutTail ?? "", build.StderrTail ?? "") is { } lockDetail)
            {
                detail += " " + lockDetail;
            }
            else if (build.ErrorCount == 0)
            {
                detail += $" dotnet build exited with code {build.ExitCode}.";
                if (string.IsNullOrWhiteSpace(build.StdoutTail) && string.IsNullOrWhiteSpace(build.StderrTail))
                {
                    detail += " " + SilentExitDetail;
                }
            }

            return new TestRunResult(
                Outcome: TestRunOutcome.BuildFailed,
                ExitCode: build.ExitCode ?? -1,
                TotalCount: 0,
                PassedCount: 0,
                FailedCount: 0,
                SkippedCount: 0,
                FailureSummary: [],
                Results: [],
                StdoutTail: build.StdoutTail,
                StderrTail: build.StderrTail,
                Duration: DateTime.UtcNow - start,
                Detail: detail)
            {
                BuildErrors = [.. build.Errors],
            };
        }

        return null;
    }

    // What is known about a dotnet child that exits non-zero and prints nothing.
    private const string SilentExitDetail = "It printed nothing to stdout or stderr. One known cause of a silent exit is an MSBuild worker node handshake failure when the SDK dotnet runs differs from the SDK its MSBuild nodes start from"
        + " (for example a worktree without global.json, which runs the newest installed SDK). Options: `dotnet --version` in the project directory shows the SDK dotnet selects, and global.json in the repo or worktree decides it;"
        + " MSBUILDDEBUGCOMM=1 plus MSBUILDDEBUGPATH=<folder> in the environment parameter of this tool writes each node's handshake trace into that folder.";

    // Reruns each project's failed tests alone and replaces that project's entry in projectResults with the merged result.
    // Every case that keeps a first-run failure unverified is named in the note; only cancellation is thrown.
    private static async Task<(RerunState? State, string? Note)> RerunFailedTestsAsync(
        List<(TestRunResult Result, string ProjectName)> projectResults,
        List<(string Name, string Path)> targets,
        string? filter,
        TestSuite suite,
        int timeoutSeconds,
        string artifactsSolutionDirectory,
        IReadOnlyDictionary<string, string>? environment,
        TestRunFileStore store,
        List<RerunPass> passedOnRerun,
        CancellationToken cancellationToken)
    {
        var failedCount = projectResults.Sum(p => p.Result.FailedCount);
        if (failedCount == 0)
        {
            return (null, null);
        }

        if (failedCount > MaxFailuresForRerun)
        {
            return (RerunState.OverLimit, $"Failed tests were not rerun: {failedCount} tests failed, more than the limit of {MaxFailuresForRerun}.");
        }

        var notes = new List<string>();
        for (var i = 0; i < projectResults.Count; i++)
        {
            var (first, name) = projectResults[i];
            if (first.FailedCount == 0)
            {
                continue;
            }

            if (first.Outcome != TestRunOutcome.TestsFailed || first.TestHostAborted)
            {
                notes.Add($"{name}: not rerun, its first run did not complete.");
                continue;
            }

            try
            {
                // Target names are unique: one run per project file, listed by project name.
                var path = targets.FirstInOrder(t => t.Name == name).Path;
                var effectiveFilter = TestProjectDetector.UsesNUnitAdapter(path) ? TestSuiteFilter.Compose(filter, suite) : filter;
                var rerunFilter = TestRerun.ComposeFilter(first.Results.Where(r => r.Outcome == TestOutcome.Failed), effectiveFilter);
                if (rerunFilter is null)
                {
                    notes.Add($"{name}: not rerun, no filter selects its failed tests.");
                    continue;
                }

                // Its own TRX and console log: the first run's files stay as evidence.
                var rerun = await RunOneProjectAsync(name, path, rerunFilter, rerunFilter, store.ResolveTrxPath(name, rerun: true), name + ".rerun", timeoutSeconds, artifactsSolutionDirectory, environment, store, cancellationToken);
                if (!rerun.RanToCompletion || rerun.TestHostAborted)
                {
                    notes.Add($"{name}: the rerun did not complete.");
                    continue;
                }

                var merged = TestRerun.Apply(name, first, rerun.Results, passedOnRerun, out var unmatchedFailures);
                projectResults[i] = (merged, name);
                if (unmatchedFailures > 0)
                {
                    notes.Add($"{name}: {unmatchedFailures} failed test(s) were not run by the rerun.");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                notes.Add($"{name}: the rerun failed: {WorkspaceReloadCause.Sanitize(ex)}");
            }
        }

        return notes.Count == 0 ? (RerunState.Completed, null) : (RerunState.Incomplete, string.Join(" ", notes));
    }

    /// <summary>Runs `dotnet test --no-build` against a single, already built project with its own dedicated TRX file, and
    /// parses the result. The TRX stays at <paramref name="keptTrxPath"/>; when that is null it goes to %TEMP% and is deleted. Never throws -> timeouts, missing TRX, and process failures are all
    /// reported via <see cref="TestRunResult.Outcome"/> and <see cref="TestRunResult.Detail"/>
    /// so a single failing project can't take down the aggregate result for the rest.</summary>
    private static async Task<TestRunResult> RunOneProjectAsync(
        string projectName,
        string projectPath,
        string? filter,
        string? effectiveFilter,
        string? keptTrxPath,
        string consoleLogName,
        int timeoutSeconds,
        string artifactsSolutionDirectory,
        IReadOnlyDictionary<string, string>? environment,
        TestRunFileStore store,
        CancellationToken cancellationToken)
    {
        var start = DateTime.UtcNow;
        var trxPath = keptTrxPath ?? Path.Combine(Path.GetTempPath(), $"roslynsentinel_runtest_{projectName}_{Guid.NewGuid():n}.trx");

        const int TailLines = 40;
        static string Tail(string text) => string.Join(Environment.NewLine, text.Split(Environment.NewLine).TakeLast(TailLines));

        try
        {
            var arguments = new List<string> { "test", projectPath, "--no-build", "--nologo", "-v", "quiet", "--logger", $"trx;LogFileName={trxPath}" };
            foreach (var blameArgument in BlameHangArguments(timeoutSeconds))
            {
                arguments.Add(blameArgument);
            }
            // The server's MSBuildLocator pins (MSBUILD_EXE_PATH and friends) must not reach dotnet test: they send its MSBuild worker
            // nodes to the server's SDK while dotnet runs the SDK global.json selects (the newest installed one in a worktree that
            // lacks global.json), and the node handshake then fails with no output and no TRX.
            var childEnvironment = new Dictionary<string, string?>();
            MsBuildPins.RemoveInheritedMsBuildPins(childEnvironment);
            childEnvironment["MSBUILDDISABLENODEREUSE"] = "1";
            // Caller env is applied after the pin removal (so a caller can set one on purpose) and before ArtifactsPath, which still wins.
            if (environment is not null)
            {
                foreach (var (key, value) in environment)
                {
                    if (string.IsNullOrEmpty(key)) { continue; }
                    childEnvironment[key] = value;
                }
            }
            BuildIsolation.ApplyArtifactsPath(arguments, artifactsSolutionDirectory);
            // `filter` stays the caller's text, which the zero-match messages below quote.
            if (!string.IsNullOrEmpty(effectiveFilter))
            {
                arguments.Add("--filter");
                arguments.Add(effectiveFilter);
            }

            // Waits for process exit, not pipe EOF: a grandchild holding the pipes (a reused MSBuild node, a
            // test host child) must not keep the run alive after dotnet exited. See ChildProcessCapture.
            // The request closes the child's stdin, so it never inherits the server's MCP stdio pipe.
            var capture = await ChildProcessCapture.RunAsync(
                new ChildProcessRequest("dotnet", arguments, TimeSpan.FromSeconds(timeoutSeconds), Path.GetDirectoryName(projectPath), childEnvironment),
                cancellationToken);
            // Written here so that every exit path below has the full streams on disk.
            await store.WriteConsoleLogAsync(consoleLogName, capture.StdOut, capture.StdErr, cancellationToken);
            // Null only when the root never exited (timeout); the timeout branch below returns before this value is read.
            var exitCode = capture.ExitCode ?? -1;

            string? timeoutDetail = null;
            if (capture.TimedOut)
            {
                var exitState = capture.RootExited
                    ? $"the test process had exited, exit code {capture.ExitCode}"
                    : "the test process had not exited";
                timeoutDetail = $"Test run exceeded {timeoutSeconds}s and was terminated ({exitState}).";
            }

            var stdoutText = capture.StdOut;
            var hungTestName = ParseHungTestName(stdoutText);
            string? hungDetail = hungTestName is null ? null : $"Test host stopped before the run finished (a hang timeout or a host crash). The last test the host reported as started: {hungTestName}; it may precede the one that stopped the host. To narrow it down, re-run with a filter on that test or its class, then on the tests after it.";
            var stderrText = capture.StdErr;

            var lockDetail = DetectFileLock(stdoutText, stderrText);

            if (timeoutDetail is not null)
            {
                return new TestRunResult(
                    Outcome: ClassifyOutcome(exitCode: -1, failedCount: 0, totalCount: 0, hung: hungTestName is not null, timedOut: true, trxExists: File.Exists(trxPath)),
                    ExitCode: -1,
                    TotalCount: 0,
                    PassedCount: 0,
                    FailedCount: 0,
                    SkippedCount: 0,
                    FailureSummary: [],
                    Results: [],
                    StdoutTail: Tail(stdoutText),
                    StderrTail: string.IsNullOrWhiteSpace(stderrText) ? null : Tail(stderrText),
                    Duration: DateTime.UtcNow - start,
                    Detail: hungTestName is null ? timeoutDetail : $"{timeoutDetail} The test running when it hung: {hungTestName}."
                );
            }

            if (!File.Exists(trxPath))
            {
                var rejectedFilterDetail = InvalidFilterDetail(filter, exitCode, stdoutText, stderrText);
                var noTrxDetail = lockDetail ?? rejectedFilterDetail ?? NoTrxDetail(exitCode, stdoutText, stderrText);
                return new TestRunResult(
                    Outcome: ClassifyOutcome(exitCode: exitCode, failedCount: 0, totalCount: 0, hung: hungTestName is not null, timedOut: false, trxExists: false),
                    ExitCode: exitCode,
                    TotalCount: 0,
                    PassedCount: 0,
                    FailedCount: 0,
                    SkippedCount: 0,
                    FailureSummary: [],
                    Results: [],
                    StdoutTail: Tail(stdoutText),
                    StderrTail: string.IsNullOrWhiteSpace(stderrText) ? null : Tail(stderrText),
                    Duration: DateTime.UtcNow - start,
                    Detail: hungDetail ?? noTrxDetail
                )
                {
                    FilterRejected = rejectedFilterDetail is not null && (hungDetail ?? noTrxDetail) == rejectedFilterDetail,
                };
            }

            var allResults = ParseTrx(trxPath).Select(r => r with { ProjectName = projectName }).ToList();

            var totalCount = allResults.Count;
            var passedCount = allResults.Count(r => r.Outcome == TestOutcome.Passed);
            var failedResults = allResults.Where(r => r.Outcome == TestOutcome.Failed).ToList();
            var failedCount = failedResults.Count;
            var skippedCount = allResults.Count(r => r.Outcome is TestOutcome.Skipped or TestOutcome.NotExecuted);

            // Driven end to end by RunTestRejectedFilterEndToEndTests (a generated NUnit project: the NUnit adapter rejects a malformed filter with a TRX of 0 tests and exit 1; xunit reports it as 0 matched).
            var invalidFilterDetail = totalCount == 0 ? InvalidFilterDetail(filter, exitCode, stdoutText, stderrText) : null;
            string? detail = lockDetail ?? invalidFilterDetail;
            if (detail is null && totalCount == 0 && string.IsNullOrEmpty(filter))
            {
                detail = "Project produced no test results.";
            }

            var outcome = ClassifyOutcome(exitCode, failedCount, totalCount, hung: hungTestName is not null, timedOut: false, trxExists: true);
            if (outcome == TestRunOutcome.RunError && hungDetail is null && invalidFilterDetail is null)
            {
                // Non-zero exit with no failed test: facts only, appended to any 0-matched or lock text already in detail.
                var exitDetail = $"dotnet test exited with code {exitCode} but no test failed (fixture setup/teardown error or test host crash); see StderrTail/StdoutTail.";
                detail = detail is null ? exitDetail : $"{detail} {exitDetail}";
            }

            var failureSummary = failedResults
                .GroupBy(r => Signature(r.ErrorMessage))
                .Select(g => new GroupedCountSummary(Signature: g.Key, Count: g.Count(), ExampleRef: g.FirstInOrder().TestName))
                .OrderByDescending(g => g.Count)
                .ToList();
            return new TestRunResult(
                Outcome: outcome,
                ExitCode: exitCode,
                TotalCount: totalCount,
                PassedCount: passedCount,
                FailedCount: failedCount,
                SkippedCount: skippedCount,
                FailureSummary: PrependTearDownFailures(failureSummary, ParseFixtureTearDownFailures(stderrText)),
                Results: allResults,
                StdoutTail: Tail(stdoutText),
                StderrTail: string.IsNullOrWhiteSpace(stderrText) ? null : Tail(stderrText),
                Duration: DateTime.UtcNow - start,
                Detail: hungDetail ?? detail
            )
            {
                FilterRejected = invalidFilterDetail is not null && (hungDetail ?? detail) == invalidFilterDetail,
                // The full streams: a long crash stack pushes this line out of the tails.
                TestHostAborted = stdoutText.Contains(TestRunAbortedSignature, StringComparison.Ordinal) || stderrText.Contains(TestRunAbortedSignature, StringComparison.Ordinal),
            };
        }
        finally
        {
            try
            {
                if (keptTrxPath is null && File.Exists(trxPath))
                {
                    File.Delete(trxPath);
                }
            }
            catch
            {
                // Best-effort cleanup -> a leftover temp file is not worth failing the call over.
            }
        }
    }

    /// <summary>Derives a grouping key from a test failure message: uses the message's own
    /// first line as the signature, capped to keep it short.</summary>
    internal static string Signature(string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(errorMessage))
        {
            return "(no message)";
        }

        var firstLine = errorMessage.Split('\n', 2)[0].TrimEnd('\r');
        return firstLine.Length > 120 ? firstLine[..120] : firstLine;
    }

    public static List<TestCaseResult> ParseTrx(string trxPath)
    {
        var doc = XDocument.Load(trxPath);
        XNamespace ns = doc.Root?.Name.Namespace ?? "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

        // The class name is on the test definition; a result row refers to it by testId.
        var classNames = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var unitTest in doc.Descendants(ns + "UnitTest"))
        {
            if (unitTest.Attribute("id")?.Value is { } id)
            {
                classNames[id] = unitTest.Element(ns + "TestMethod")?.Attribute("className")?.Value;
            }
        }

        var results = new List<TestCaseResult>();
        foreach (var unitTestResult in doc.Descendants(ns + "UnitTestResult"))
        {
            var testName = unitTestResult.Attribute("testName")?.Value ?? "(unknown test)";
            var outcomeText = unitTestResult.Attribute("outcome")?.Value ?? "NotExecuted";
            var outcome = outcomeText switch
            {
                "Passed" => TestOutcome.Passed,
                "Failed" => TestOutcome.Failed,
                "NotExecuted" => TestOutcome.NotExecuted,
                _ => TestOutcome.Skipped,
            };

            var durationText = unitTestResult.Attribute("duration")?.Value;
            var duration = TimeSpan.TryParse(durationText, out var d) ? d : TimeSpan.Zero;

            var output = unitTestResult.Element(ns + "Output");
            var errorInfo = output?.Element(ns + "ErrorInfo");
            var message = errorInfo?.Element(ns + "Message")?.Value;
            var stackTrace = errorInfo?.Element(ns + "StackTrace")?.Value;

            var stdOut = output?.Element(ns + "StdOut")?.Value;
            var testOutput = string.IsNullOrWhiteSpace(stdOut) ? null : stdOut.TrimEnd();
            var testId = unitTestResult.Attribute("testId")?.Value;

            results.Add(new TestCaseResult(
                TestName: testName,
                Outcome: outcome,
                Duration: duration,
                ErrorMessage: message,
                ErrorStackTrace: stackTrace,
                Output: testOutput,
                ClassName: testId is null ? null : classNames.GetValueOrDefault(testId)
            )
            {
                TestId = testId,
            });
        }

        return results;
    }
}
