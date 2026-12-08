using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Git;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.BuildTest;

/// <summary>
/// Plain DI-constructed implementation backing the build/test tools on WorkspaceTools. Method bodies moved
/// verbatim from WorkspaceTools (Decision 7 step 2).
/// </summary>
public class WorkspaceBuildTestService
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly DiagnosticEngine _diagnosticEngine;
    private readonly BuildEngine _buildEngine;
    private readonly TestRunEngine _testRunEngine;
    private readonly ILogger _logger;

    // Which tools this server can serve, for the build zero-project hints; null (unit tests, hosts without a surface) = every tool callable.
    private readonly ActiveToolSurface? _activeToolSurface;
    private readonly IEditAttributionLedgerProvider? _editAttributionLedgerProvider;

    public WorkspaceBuildTestService(IWorkspaceManager workspaceManager, DiagnosticEngine diagnosticEngine,
        BuildEngine buildEngine, TestRunEngine testRunEngine, ILogger logger, ActiveToolSurface? activeToolSurface = null,
        IEditAttributionLedgerProvider? editAttributionLedgerProvider = null)
    {
        _workspaceManager = workspaceManager;
        _diagnosticEngine = diagnosticEngine;
        _buildEngine = buildEngine;
        _testRunEngine = testRunEngine;
        _logger = logger;
        _activeToolSurface = activeToolSurface;
        _editAttributionLedgerProvider = editAttributionLedgerProvider;
    }

    private Func<string, bool>? CallableCheck => _activeToolSurface is null ? null : _activeToolSurface.IsCallable;

    public async Task<SentinelCallToolResult<object>> GetDiagnostics(ToolCallReason reason, ToolScope scope = ToolScope.solution,
        string? scopeName = null, bool summarize = false, int maxDetails = 50, int topN = 20,
        BuildVerifyLevel verify = BuildVerifyLevel.noBuild, CancellationToken cancellationToken = default)
    {
        try
        {
            DiagnosticSummary summary;
            if (scope == ToolScope.file)
            {
                if (string.IsNullOrEmpty(scopeName))
                {
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "scopeName (filePath) is required when scope=file.")
                    };
                }

                // The engine takes an already-resolved path (see PathCaseLookupRegressionTests); resolve the
                // wire form (solution-root-relative '/' or absolute) here, and reuse it for the quickBuild
                // file scope below so both agree on the file.
                scopeName = _workspaceManager.ResolveFromWire(scopeName).Absolute;
                summary = await _diagnosticEngine.GetFileDiagnosticsAsync(scopeName, cancellationToken: cancellationToken);
            }
            else if (scope == ToolScope.project)
            {
                if (string.IsNullOrEmpty(scopeName))
                {
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "scopeName (projectName) is required when scope=project.")
                    };
                }

                summary = await _diagnosticEngine.GetProjectDiagnosticsAsync(scopeName, cancellationToken: cancellationToken);
            }
            else if (scope == ToolScope.solution)
            {
                summary = await _diagnosticEngine.GetSolutionDiagnosticsAsync(maxDetails, cancellationToken: cancellationToken);
            }
            else
            {
                return new SentinelCallToolResult<object>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.Exception, $"Unhandled scope '{scope}'.")
                };
            }

            BuildResult? buildVerification = null;
            IReadOnlyList<OtherDataItem> buildFindings = [];
            if (verify != BuildVerifyLevel.noBuild)
            {
                var (rawBuild, notRunFinding) = await RunVerificationBuildAsync(() => verify is BuildVerifyLevel.fullBuild or BuildVerifyLevel.fullBuildThrowaway
                    ? _buildEngine.RunFullBuildAsync(cancellationToken, level: VerificationBuildLevel(verify), isCallable: CallableCheck)
                    : _buildEngine.RunQuickBuildAsync(scope, scopeName, cancellationToken, isCallable: CallableCheck));
                if (notRunFinding is not null)
                {
                    buildFindings = [notRunFinding];
                }

                if (rawBuild is not null)
                {
                    // Project like Build does (breakdown, root-cause order); every error is inline and the result marshaller pages a long list.
                    buildVerification = BuildResultProjector.Project(
                        rawBuild, new BuildProjection(maxDetails, IncludeOutput: false, IncludeWarnings: false), await GetTransitiveDependenciesAsync(_workspaceManager, _logger, cancellationToken));
                }
            }

            if (!summarize)
            {
                return new SentinelCallToolResult<object>()
                {
                    IsError = false,
                    SuccessData = summary with { BuildVerification = buildVerification },
                    Findings = WithForeignWriterFindings(buildFindings, summary)
                };
            }

            var relevant = summary.Details.Where(d => d.Severity is "Error" or "Warning").ToList();
            var groups = relevant.GroupBySeverity(topN);
            return new SentinelCallToolResult<object>()
            {
                IsError = false,
                SuccessData = new DiagnosticsSummaryResult(TotalIssues: relevant.Count, Errors: summary.Errors, Warnings: summary.Warnings, TopIssues: groups, BuildVerification: buildVerification),
                Findings = WithForeignWriterFindings(buildFindings, summary)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetDiagnostics ({Scope}) failed", scope);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetDiagnostics")
            };
        }
    }

    // Raw stdout/stderr tails are diagnostic material for a run that went wrong. The engines return
    // them for every run on purpose - other consumers of the engine result may want them, and the
    // engine should not need to change for that - so the decision to drop them is made here, at the
    // tool boundary, where response size is what matters. On a clean run they only restate the
    // summary: for a solution-wide RunTestTool they were ~17 KB of dotnet output (40 lines x 10 projects)
    // and alone pushed the response over the inline offload threshold, forcing the
    // caller to page a saved file just to read the totals.
    private static TestRunResult WithoutTailsWhenClean(TestRunResult run)
    {
        var clean = run.Outcome is TestRunOutcome.Passed or TestRunOutcome.NoTestsMatched
            && run.Detail is null
            && (run.ProjectSummaries?.All(p => !p.IsError) ?? true);
        return clean ? run with { StdoutTail = null, StderrTail = null } : run;
    }

    // Same rationale as the TestRunResult overload above: a successful build with no detail has
    // nothing in its tails that the error/warning counts do not already say.
    private static BuildResult WithoutTailsWhenClean(BuildResult build)
    {
        // A throwaway build's detail is only the "output went to ..." note; any problem text comes first (see BuildEngine).
        var clean = build.Outcome == BuildOutcome.Succeeded
            && (build.Detail is null || build.Detail.StartsWith(BuildEngine.ThrowawayDetailPrefix, StringComparison.Ordinal));
        return clean ? build with { StdoutTail = null, StderrTail = null } : build;
    }

    private static string FormatDuration(TimeSpan duration) =>
        $"{(int)duration.TotalMinutes}m{duration.Seconds:00}s";

    // Short inline headline. The generic offload filter relays StatusMessage into its pointer
    // envelope, so even a response too large to inline (hundreds of failures) still carries the
    // totals without a GetLargeResultTool round trip.
    public static string SummarizeTestRun(TestRunResult run, string? filter = null)
    {
        var headline =
            $"{(run.Outcome is TestRunOutcome.Passed or TestRunOutcome.NoTestsMatched ? "Tests passed" : "Tests FAILED")}: {run.TotalCount} tests, {run.PassedCount} passed, " +
            $"{run.FailedCount} failed, {run.SkippedCount} skipped in {FormatDuration(run.Duration)} " +
            $"across {run.ProjectSummaries?.Count ?? 1} project(s).";

        // A filter that matched no test ran nothing, so "Tests passed" would claim a verification that never happened.
        // Wording only: NoTestsMatched stays a non-error as the engine reports it (decision 2026-11-11, wording only).
        if (!string.IsNullOrWhiteSpace(filter) && run.TotalCount == 0 && run.Outcome == TestRunOutcome.NoTestsMatched)
        {
            headline = $"No test matched the filter '{filter}': nothing ran and nothing was verified (0 tests, 0 passed in {FormatDuration(run.Duration)} across {run.ProjectSummaries?.Count ?? 1} project(s)).";
        }

        // A project can exit non-zero (build or adapter error) without any failed test; name it so the
        // caller does not have to open the large result to find out which project broke.
        if (run.Outcome is TestRunOutcome.TimedOut or TestRunOutcome.RunError && run.FailedCount == 0 && run.ProjectSummaries is { } projects)
        {
            headline += " No test failed, but " + string.Join(", ", projects.Where(p => p.Outcome is TestRunOutcome.TimedOut or TestRunOutcome.RunError).Select(p => p.ProjectName)) +
                " exited non-zero (build or adapter error); see StdoutTail.";
        }

        // A failed run ends with one concrete re-run of its first failing test, so the caller does not
        // have to open the large result to pick one. The row carries no project name, so only the filter is passed.
        var firstFailed = run.Results.FirstOrDefault(r => r.Outcome == TestOutcome.Failed);
        if (run.Outcome == TestRunOutcome.TestsFailed && run.FailedCount > 0 && firstFailed is not null)
        {
            headline += " " + ToolCallHint.Next("RunTest", "to re-run only the first failing test.", ("filter", $"FullyQualifiedName~{firstFailed.TestName}"));
        }

        return headline;
    }

    private static string SummarizeBuild(BuildResult build) =>
        $"Build {build.Outcome}: {build.ErrorCount} error(s), {build.WarningCount} warning(s) in {FormatDuration(build.Duration)}.";

    // Transitive project-dependency names per project, so the projector can tell root-cause projects from
    // projects that only failed because an upstream project did. Null (every project with errors then counts
    // as a root cause) when the solution cannot be read.
    internal static async Task<IReadOnlyDictionary<string, IReadOnlySet<string>>?> GetTransitiveDependenciesAsync(IWorkspaceManager workspaceManager, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            var solution = await workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var graph = solution.GetProjectDependencyGraph();
            var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var project in solution.Projects)
            {
                if (!map.TryGetValue(project.Name, out var dependencyNames))
                {
                    dependencyNames = new HashSet<string>(StringComparer.Ordinal);
                    map[project.Name] = dependencyNames;
                }

                foreach (var dependencyId in graph.GetProjectsThatThisProjectTransitivelyDependsOn(project.Id))
                {
                    var dependencyName = solution.GetProject(dependencyId)?.Name;
                    if (dependencyName is not null)
                    {
                        dependencyNames.Add(dependencyName);
                    }
                }
            }

            return map.ToDictionary(entry => entry.Key, entry => (IReadOnlySet<string>)entry.Value, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Build: could not read the project dependency graph; treating every project with errors as a root cause");
            return null;
        }
    }

    // Groups a failed row by its test class: "Namespace.Class.Method(args)" -> "Namespace.Class".
    private static string TestClassOf(TestCaseResult row)
    {
        var name = row.TestName;
        var paren = name.IndexOf('(');
        if (paren >= 0)
        {
            name = name[..paren];
        }

        name = name.Trim();
        var dot = name.LastIndexOf('.');
        return dot >= 0 ? name[..dot] : name;
    }

    // Appends Info findings for error files whose latest edit attribution ledger entry was written by another agent.
    // Returns existing unchanged (same reference) when there are none, so single-agent output stays byte-identical.
    private IReadOnlyList<OtherDataItem> WithForeignWriterFindings(IReadOnlyList<OtherDataItem> existing, IEnumerable<DiagnosticInfo> diagnostics)
    {
        var errorFiles = diagnostics.Where(d => d.Severity == "Error").Select(d => d.FilePath.ToString());
        var attribution = EditAttributionFindings.ForCurrentCaller(_editAttributionLedgerProvider, errorFiles);
        return attribution.Count == 0 ? existing : existing.Concat(attribution).ToList();
    }

    // GetDiagnostics form: solution scope caps Details and relativizes its paths, so it carries the uncapped absolute list instead.
    private IReadOnlyList<OtherDataItem> WithForeignWriterFindings(IReadOnlyList<OtherDataItem> existing, DiagnosticSummary summary)
    {
        if (summary.ErrorFilePaths is null)
        {
            return WithForeignWriterFindings(existing, summary.Details);
        }

        var attribution = EditAttributionFindings.ForCurrentCaller(_editAttributionLedgerProvider, summary.ErrorFilePaths);
        return attribution.Count == 0 ? existing : existing.Concat(attribution).ToList();
    }

    // Appends one Info finding per project that has CS0246/CS0234 errors AND no current restore assets, so the caller
    // learns the missing namespaces follow from the restore state. resolveCsproj maps an error to its project's .csproj
    // path (null = unknown project, skipped). Returns existing unchanged (same reference) when nothing is flagged, and
    // never throws: a project whose files cannot be read is skipped (AnalyzeRestoreState) and any other failure yields existing.
    internal static IReadOnlyList<OtherDataItem> WithUnrestoredProjectFindings(
        IReadOnlyList<OtherDataItem> existing, IEnumerable<DiagnosticInfo> errors, Func<DiagnosticInfo, string?> resolveCsproj)
    {
        try
        {
            var csprojPaths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var error in errors)
            {
                if (error.Severity != "Error" || error.Id is not ("CS0246" or "CS0234"))
                {
                    continue;
                }

                var csproj = resolveCsproj(error);
                if (!string.IsNullOrEmpty(csproj) && seen.Add(csproj))
                {
                    csprojPaths.Add(csproj);
                }
            }

            if (csprojPaths.Count == 0)
            {
                return existing;
            }

            var findings = new List<OtherDataItem>();
            foreach (var (name, _, state) in WorkspaceProjectManagementService.AnalyzeRestoreState(csprojPaths))
            {
                // State is "assets missing", or "<csprojTicks>|<propsTicks>|<assetsTicks>|<mismatch reason>" for stale assets.
                var cause = state == "assets missing"
                    ? "obj/project.assets.json is missing (no restore assets)"
                    : $"obj/project.assets.json is older than the project's restore inputs and no longer matches them ({state.Split('|', 4).Last()})";
                findings.Add(new OtherDataItem(
                    "RestoreState",
                    $"{name}: {cause}, so its package and project references are not resolved; its CS0246/CS0234 errors can follow from that. "
                    + $"Options: {ToolCallHint.Call("LoadSolution", ("forceReload", "true"))} restores and reloads.",
                    FindingSeverity.Info));
            }

            return findings.Count == 0 ? existing : existing.Concat(findings).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return existing;
        }
    }

    // A verification build that did not run (BuildNotRunException: competing build, build gate busy, no project path)
    // yields no BuildResult and one Caution finding naming the cause. Any other exception, including other ToolExceptions
    // and OperationCanceledException, propagates to the caller's outer catch.
    internal static async Task<(BuildResult? Result, OtherDataItem? NotRunFinding)> RunVerificationBuildAsync(Func<Task<BuildResult>> run)
    {
        try
        {
            return (await run(), null);
        }
        catch (BuildNotRunException ex)
        {
            return (null, new OtherDataItem(
                "BuildVerification",
                $"The requested build verification did not run, so this result has no build verdict: {ex.Message}",
                FindingSeverity.Caution));
        }
    }

    // Read-only tools must not write the solution's own bin/obj; the Build tool is the way to write them.
    internal static BuildVerifyLevel VerificationBuildLevel(BuildVerifyLevel verify) => verify == BuildVerifyLevel.fullBuild ? BuildVerifyLevel.fullBuildThrowaway : verify;

    // Loads the solution only when a CS0246/CS0234 error exists; maps an error to its .csproj by project name, then by
    // the file's owning project (quick builds and multi-targeted names carry no usable Project name).
    private async Task<IReadOnlyList<OtherDataItem>> WithUnrestoredProjectFindingsAsync(
        IReadOnlyList<OtherDataItem> existing, IReadOnlyList<DiagnosticInfo> errors, CancellationToken cancellationToken)
    {
        if (!errors.Any(e => e.Id is "CS0246" or "CS0234"))
        {
            return existing;
        }

        try
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var pathByName = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var project in solution.Projects)
            {
                if (project.FilePath is { } projectPath)
                {
                    pathByName.TryAdd(project.Name, projectPath);
                }
            }

            return WithUnrestoredProjectFindings(existing, errors, error =>
            {
                if (error.Project is { } name && pathByName.TryGetValue(name, out var byName))
                {
                    return byName;
                }

                var documentId = solution.GetDocumentIdsWithFilePath(error.FilePath.ToString()).FirstOrDefault();
                return documentId is null ? null : solution.GetProject(documentId.ProjectId)?.FilePath;
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Build: could not map CS0246/CS0234 errors to projects for the restore-state check");
            return existing;
        }
    }

    /// <summary>
    /// Validates the optional repoPath of Build/RunTest against the loaded solution's repository. Null with
    /// <paramref name="worktreeRoot"/> set (or null when repoPath is omitted) means proceed; otherwise the InvalidArgument result to return.
    /// </summary>
    private SentinelCallToolResult<object>? RepoPathError(string? repoPath, out string? worktreeRoot)
    {
        worktreeRoot = null;
        if (string.IsNullOrWhiteSpace(repoPath))
        {
            return null;
        }

        if (RepoWorktrees.TryResolve(repoPath, _workspaceManager.GetSolutionRoot(), out var root, out var error))
        {
            worktreeRoot = root;
            return null;
        }

        // The worktree listing lives in GitRemote, which a lean surface may not serve; name it only when callable.
        var listing = CallableCheck is null || CallableCheck("GitRemote")
            ? " Worktrees of this repository: " + ToolCallHint.Call("GitRemote", ("operation", "worktree"), ("action", "list")) + "."
            : string.Empty;
        return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ToolErrorCode.InvalidArgument, error + listing) };
    }

    public async Task<SentinelCallToolResult<object>> Build(ToolCallReason reason, BuildVerifyLevel level = BuildVerifyLevel.fullBuildThrowaway,
        ToolScope scope = ToolScope.solution, string? scopeName = null, int maxDetails = 20,
        bool useScratchDir = false, bool includeOutput = false, bool includeWarnings = false,
        string? repoPath = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var rateLimitError = _workspaceManager.CheckRateLimit("Build", 10);
            if (rateLimitError is not null)
            {
                return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ToolErrorCode.RateLimited, rateLimitError) };
            }

            var isFullBuild = level is BuildVerifyLevel.fullBuild or BuildVerifyLevel.fullBuildThrowaway;

            if (!string.IsNullOrWhiteSpace(repoPath) && !isFullBuild)
            {
                return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"repoPath applies to full builds only: level={level} compiles the loaded solution in memory and runs no dotnet process. Pass level=fullBuildThrowaway or level=fullBuild with repoPath, or omit repoPath.") };
            }

            if (RepoPathError(repoPath, out var worktreeRoot) is { } repoPathError)
            {
                return repoPathError;
            }

            // file scope (quick and full builds): the engine takes an already-resolved path, so resolve the wire form
            // (solution-root-relative '/' or absolute) here. Project scope is a name; full builds map file scope to its containing project.
            if (scope == ToolScope.file && !string.IsNullOrEmpty(scopeName))
            {
                scopeName = _workspaceManager.ResolveFromWire(scopeName).Absolute;
            }

            // useScratchDir is obsolete: true with level=fullBuild means the throwaway level.
            var fullBuildLevel = level == BuildVerifyLevel.fullBuild && useScratchDir ? BuildVerifyLevel.fullBuildThrowaway : level;
            var buildResult = isFullBuild
                ? await _buildEngine.RunFullBuildAsync(cancellationToken, level: fullBuildLevel, scope: scope, scopeName: scopeName, isCallable: CallableCheck, repoRoot: worktreeRoot)
                : await _buildEngine.RunQuickBuildAsync(scope, scopeName, cancellationToken, isCallable: CallableCheck);

            if (worktreeRoot is not null)
            {
                buildResult = buildResult with { WorktreeCommit = RepoWorktrees.ReadHeadCommit(worktreeRoot) };
            }

            var transitiveDependencies = await GetTransitiveDependenciesAsync(_workspaceManager, _logger, cancellationToken);
            var projected = BuildResultProjector.Project(
                buildResult, new BuildProjection(maxDetails, includeOutput, includeWarnings), transitiveDependencies);

            // includeOutput=true asks for the tails even from a clean build, so only strip them otherwise.
            var buildToolResult = new SentinelCallToolResult<object> { IsError = false, SuccessData = includeOutput ? projected : WithoutTailsWhenClean(projected) };
            var buildSummary = SummarizeBuild(buildResult);
            if (buildResult.Outcome == BuildOutcome.Failed)
            {
                // Surface external drift: a failed build may be caused by a file changed on disk under us.
                var driftHint = DriftMessages.BuildHint(_workspaceManager.GetExternalFileChanges());
                var failureMessage = (driftHint is not null ? buildSummary + " " + driftHint : buildSummary) + " " + ToolCallHint.Next("Build", "after fixing the errors in this result (root-cause project first).", ("level", "quickBuild"));
                // The build ran and failed: report isError:true like RunTestTool does for an incomplete run, but keep the
                // BuildResult payload (inline or offloaded) so the caller still gets the error details.
                // CS0246/CS0234 in a project with no current restore assets: name that as the likely cause.
                var failureFindings = await WithUnrestoredProjectFindingsAsync(WithForeignWriterFindings([], buildResult.Errors), buildResult.Errors, cancellationToken);
                return buildToolResult with { IsError = true, ErrorData = new ResultError(ToolErrorCode.BuildFailed, failureMessage), Findings = failureFindings, StatusMessage = failureMessage };
            }

            return buildToolResult with { StatusMessage = buildSummary };
        }
        catch (ToolNotFoundException ex)
        {
            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "Build") };
        }
        catch (ToolException ex)
        {
            // The exception names its own cause (BuildNotRun, NoProjects, InvalidArgument, SolutionNotLoaded, TimedOut). No "Build failed: " prefix: it would misdescribe a build that never ran.
            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ex.ErrorCode, ex.Message, StructuredDetail: ex.StructuredDetail) };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Build ({Level}) failed", level);
            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ToolErrorCode.Exception, $"Build failed unexpectedly ({ex.GetType().Name}). Check that the solution is loaded and dotnet is on PATH. Data: {WorkspaceReloadCause.Sanitize(ex.Message)}") };
        }
    }

    // The RunTest message for a run that did not complete. An adapter-rejected filter is not a compile problem, so it names a
    // corrected RunTest filter; any other incomplete run (timeout, no TRX) keeps the quickBuild compile check.
    internal static string IncompleteRunMessage(string? detail)
    {
        var text = detail ?? "Test run did not complete.";
        return TestRunEngine.IsInvalidFilterDetail(detail)
            ? text + " " + ToolCallHint.Next("RunTest", "with a corrected filter expression, for example FullyQualifiedName~ClassName.", ("filter", "FullyQualifiedName~ClassName"))
            : text + " " + ToolCallHint.Next("Build", "to rule out compile errors, then retry the test run.", ("level", "quickBuild"));
    }

    public async Task<SentinelCallToolResult<object>> RunTest(ToolCallReason reason, ToolScope scope = ToolScope.solution,
        string? scopeName = null, string? filter = null, TestSuite suite = TestSuite.fast, TestResultsFilter resultsType = TestResultsFilter.failed,
        int maxDetails = 50, int timeoutSeconds = 600, bool summary = false, bool useScratchDir = false, bool includeOutput = false,
        Dictionary<string, string>? environment = null, string? repoPath = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var rateLimitError = _workspaceManager.CheckRateLimit("RunTest", 10);
            if (rateLimitError is not null)
            {
                return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ToolErrorCode.RateLimited, rateLimitError) };
            }

            if (RepoPathError(repoPath, out var worktreeRoot) is { } repoPathError)
            {
                return repoPathError;
            }

            var testRunResult = await _testRunEngine.RunAsync(scope, scopeName, filter, resultsType, maxDetails, timeoutSeconds, summary, environment: environment, suite: suite, repoRoot: worktreeRoot, cancellationToken: cancellationToken);

            // Marker bookkeeping (completed runs only): a full solution run resets it, a fast run increments it. Never throws.
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            var now = DateTime.UtcNow;
            // A worktree run says nothing about the loaded tree, so it neither records into nor reads the full-suite marker.
            if (testRunResult.RanToCompletion && worktreeRoot is null)
            {
                FullTestMarkerStore.RecordRun(solutionRoot, suite, scope, testRunResult, now, filter);
            }

            // Only a completed fast run carries the staleness object; a full run never does.
            var stale = suite == TestSuite.fast && testRunResult.RanToCompletion && worktreeRoot is null ? FullTestMarkerStore.EvaluateForRoot(solutionRoot, now) : null;
            testRunResult = testRunResult with { Suite = suite, FullSuiteStale = stale, WorktreeCommit = worktreeRoot is null ? null : RepoWorktrees.ReadHeadCommit(worktreeRoot) };

            var projected = TestRunResultProjector.Project(testRunResult, resultsType, includeOutput: includeOutput);
            if (summary)
            {
                projected = projected with { OmittedResultCount = 0 };
            }

            // TimedOut and RunError both return isError true. A RunError from a non-zero exit with a TRX and 0 failed tests
            // (fixture teardown/setup error, host crash) used to return isError false; that change is intended.
            if (!testRunResult.RanToCompletion)
            {
                var incompleteMessage = IncompleteRunMessage(testRunResult.Detail);
                return new SentinelCallToolResult<object>() { IsError = true, SuccessData = projected, ErrorData = new ResultError(ToolErrorCode.TestRunIncomplete, incompleteMessage), StatusMessage = incompleteMessage };
            }

            var failedRows = testRunResult.Results.Where(r => r.Outcome == TestOutcome.Failed).ToList();
            var statusMessage = SummarizeTestRun(testRunResult, filter);
            if (TestSuiteFilter.ZeroMatchHint(suite, filter, testRunResult.TotalCount, scope, scopeName) is { } zeroMatchHint)
            {
                statusMessage += " " + zeroMatchHint;
            }

            if (TestSuiteFilter.AllSkippedNote(suite, filter, testRunResult.PassedCount, testRunResult.FailedCount, testRunResult.SkippedCount, scope, scopeName) is { } allSkippedNote)
            {
                statusMessage += " " + allSkippedNote;
            }

            if (stale is not null)
            {
                statusMessage += " " + FullTestMarkerStore.Describe(stale, now);
            }

            if (failedRows.Count > 0)
            {
                projected = projected with { FailuresByTestClass = SummarizeListResult.Build(failedRows, TestClassOf) };
            }

            var toolResult = new SentinelCallToolResult<object> { IsError = false, SuccessData = WithoutTailsWhenClean(projected), StatusMessage = statusMessage };
            var finalResult = toolResult with { StatusMessage = statusMessage };

            // The unprojected rows (full messages, stack traces, Output) are stored by the marshaller under
            // successData.fullResults, not inline; the response's largeResult.resultId + that path reach them via
            // GetLargeResult. Only the rows are detached: the counts are already inline.
            if (testRunResult.FailedCount > 0 && !summary)
            {
                finalResult.Detach("fullResults", testRunResult.Results.ToList());
            }

            return finalResult;
        }
        catch (ToolNotFoundException ex)
        {
            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "RunTest") };
        }
        catch (ToolException ex)
        {
            // The exception names its own cause (TestRunNotRun, NoProjects, InvalidArgument, SolutionNotLoaded). No "RunTest failed: " prefix: it would misdescribe a run that never started.
            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ex.ErrorCode, ex.Message, StructuredDetail: ex.StructuredDetail) };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RunTest failed");
            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(ToolErrorCode.Exception, $"RunTest failed unexpectedly ({ex.GetType().Name}). Check that the solution is loaded and dotnet is on PATH. Data: {WorkspaceReloadCause.Sanitize(ex.Message)}") };
        }
    }
}
