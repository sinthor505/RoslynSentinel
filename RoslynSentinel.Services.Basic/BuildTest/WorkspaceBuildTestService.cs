using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Engines.Core.WorkspaceManagement;
using RoslynSentinel.Git;
using RoslynSentinel.Services.Basic.WorkspaceManagement;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Common.Lookup;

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

    private readonly IEditAttributionLedgerProvider? _editAttributionLedgerProvider;

    public WorkspaceBuildTestService(IWorkspaceManager workspaceManager, DiagnosticEngine diagnosticEngine,
        BuildEngine buildEngine, TestRunEngine testRunEngine, ILogger logger, IEditAttributionLedgerProvider? editAttributionLedgerProvider = null)
    {
        _workspaceManager = workspaceManager;
        _diagnosticEngine = diagnosticEngine;
        _buildEngine = buildEngine;
        _testRunEngine = testRunEngine;
        _logger = logger;
        _editAttributionLedgerProvider = editAttributionLedgerProvider;
    }

    public async Task<object> GetDiagnostics(ToolCallReason reason, ScopeLevel scope = ScopeLevel.solution,
        string? scopeName = null, bool summarize = false, int maxDetails = 50, int topN = 20,
        BuildVerifyLevel verify = BuildVerifyLevel.noBuild, CancellationToken cancellationToken = default)
    {
        DiagnosticSummary summary;
        if (scope == ScopeLevel.file)
        {
            if (string.IsNullOrEmpty(scopeName))
            {
                throw new InvalidArgumentException("scopeName (filePath) is required when scope=file.");
            }

            // The engine takes an already-resolved path (see PathCaseLookupRegressionTests); resolve the
            // wire form (solution-root-relative '/' or absolute) here, and reuse it for the quickBuild
            // file scope below so both agree on the file.
            var file = _workspaceManager.ResolveFromWire(scopeName);
            DocumentLookup.RequireUnambiguous(await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken), file, nameof(scopeName));
            scopeName = file.Absolute;
            summary = await _diagnosticEngine.GetFileDiagnosticsAsync(scopeName, cancellationToken: cancellationToken);
        }
        else if (scope == ScopeLevel.project)
        {
            if (string.IsNullOrEmpty(scopeName))
            {
                throw new InvalidArgumentException("scopeName (projectName) is required when scope=project.");
            }

            summary = await _diagnosticEngine.GetProjectDiagnosticsAsync(scopeName, cancellationToken: cancellationToken);
        }
        else if (scope == ScopeLevel.solution)
        {
            summary = await _diagnosticEngine.GetSolutionDiagnosticsAsync(maxDetails, cancellationToken: cancellationToken);
        }
        else
        {
            throw new System.Diagnostics.UnreachableException($"Unhandled scope '{scope}'.");
        }

        BuildResult? buildVerification = null;
        IReadOnlyList<OtherDataItem> buildFindings = [];
        if (verify != BuildVerifyLevel.noBuild)
        {
            var (rawBuild, notRunFinding) = await RunVerificationBuildAsync(() => verify is BuildVerifyLevel.fullBuild or BuildVerifyLevel.fullBuildThrowaway
                ? _buildEngine.RunFullBuildAsync(cancellationToken, level: VerificationBuildLevel(verify))
                : _buildEngine.RunQuickBuildAsync(scope, scopeName, cancellationToken));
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
            return summary with { BuildVerification = buildVerification, OtherData = OtherDataItem.Merge(summary.OtherData, WithForeignWriterFindings(buildFindings, summary)) };
        }

        var relevant = summary.Details.Where(d => d.Severity is "Error" or "Warning").ToList();
        var groups = relevant.GroupBySeverity(topN);
        return new DiagnosticsSummaryResult(TotalIssues: relevant.Count, Errors: summary.Errors, Warnings: summary.Warnings, TopIssues: groups, BuildVerification: buildVerification, OtherData: OtherDataItem.Merge(null, WithForeignWriterFindings(buildFindings, summary)));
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
            && (run.ProjectSummaries?.All(p => TestRunFailedException.CodeFor(p.Outcome) is null) ?? true);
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

    // A run with failed tests (completed or not) names one concrete re-run of its first failing test, so the caller does
    // not have to open the run files to pick one. Only the filter is passed.
    internal static TestRunHint? FirstFailureRerunHint(TestRunResult run)
    {
        var firstFailed = run.Results.FirstInOrderOrDefault(r => r.Outcome == TestOutcome.Failed);
        if (run.FailedCount == 0 || firstFailed is null)
        {
            return null;
        }

        // Test arguments make an invalid filter, so a row with no class name is cut at the first '('.
        var term = TestRerun.Term(firstFailed) ?? $"FullyQualifiedName~{firstFailed.TestName.Split('(')[0]}";
        return new TestRunHint(TestRunHintKey.RerunFirstFailure, term);
    }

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

    // Appends Info otherData items for error files whose latest edit attribution ledger entry was written by another agent.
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
    // The first finding carries the reload fact (one call covers every project).
    internal static IReadOnlyList<OtherDataItem> WithUnrestoredProjectFindings(
        IReadOnlyList<OtherDataItem> existing, IEnumerable<DiagnosticInfo> errors, Func<DiagnosticInfo, string?> resolveCsproj,
        string? solutionPath = null)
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
            foreach (var (name, _, state) in SolutionRestoreAdvisor.AnalyzeRestoreState(csprojPaths))
            {
                // State is "assets missing", or "<csprojTicks>|<propsTicks>|<assetsTicks>|<mismatch reason>" for stale assets.
                var cause = state == "assets missing"
                    ? "obj/project.assets.json is missing (no restore assets)"
                    : $"obj/project.assets.json is older than the project's restore inputs and no longer matches them ({state.Split('|', 4).LastInOrder()})";
                findings.Add(new OtherDataItem(
                    "RestoreState",
                    $"{name}: {cause}, so its package and project references are not resolved; its CS0246/CS0234 errors can follow from that.",
                    FindingSeverity.Info)
                {
                    Fact = findings.Count == 0 ? new WorkspaceReloadHint(solutionPath) : null,
                });
            }

            return findings.Count == 0 ? existing : existing.Concat(findings).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return existing;
        }
    }

    // A red verification build (BuildFailedException) is data here: its BuildResult is returned. A build that did not run
    // (BuildNotRunException: competing build, no project path; BuildGateBusyException) yields no BuildResult and one Caution
    // finding naming the cause. Any other exception, including other SentinelExceptions and OperationCanceledException,
    // propagates to the caller's outer catch.
    internal static async Task<(BuildResult? Result, OtherDataItem? NotRunFinding)> RunVerificationBuildAsync(Func<Task<BuildResult>> run)
    {
        try
        {
            return (await run(), null);
        }
        catch (BuildFailedException ex)
        {
            return (ex.Result, null);
        }
        catch (SentinelException ex) when (ex is BuildNotRunException or BuildGateBusyException)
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
            }, solution.FilePath ?? _workspaceManager.SolutionPath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Build: could not map CS0246/CS0234 errors to projects for the restore-state check");
            return existing;
        }
    }

    /// <summary>
    /// Validates the optional repoPath of Build/RunTest against the loaded solution's repository. Returns the worktree
    /// root, or null when repoPath is omitted; a repoPath that does not resolve throws the InvalidArgument error.
    /// </summary>
    private string? ResolveWorktreeRoot(string? repoPath)
    {
        if (string.IsNullOrWhiteSpace(repoPath))
        {
            return null;
        }

        if (RepoWorktrees.TryResolve(repoPath, _workspaceManager.GetSolutionRoot(), out var root, out var error))
        {
            return root;
        }

        throw new InvalidArgumentException(error) { Facts = [new GitHint(GitHintKey.ListWorktrees)] };
    }

    public async Task<object> Build(ToolCallReason reason, BuildVerifyLevel level = BuildVerifyLevel.fullBuildThrowaway,
        ScopeLevel scope = ScopeLevel.solution, string? scopeName = null, int maxDetails = 20,
        bool useScratchDir = false, bool includeOutput = false, bool includeWarnings = false,
        string? repoPath = null, CancellationToken cancellationToken = default)
    {
        {
            var rateLimitError = _workspaceManager.RateLimiter.CheckRateLimit("Build", 10);
            if (rateLimitError is not null)
            {
                throw new OperationBlockedException(FailureCode.RateLimited, rateLimitError);
            }

            var isFullBuild = level is BuildVerifyLevel.fullBuild or BuildVerifyLevel.fullBuildThrowaway;

            if (!string.IsNullOrWhiteSpace(repoPath) && !isFullBuild)
            {
                throw new InvalidArgumentException($"repoPath applies to full builds only: level={level} compiles the loaded solution in memory and runs no dotnet process. Pass level=fullBuildThrowaway or level=fullBuild with repoPath, or omit repoPath.");
            }

            var worktreeRoot = ResolveWorktreeRoot(repoPath);

            // file scope (quick and full builds): the engine takes an already-resolved path, so resolve the wire form
            // (solution-root-relative '/' or absolute) here. Project scope is a name; full builds map file scope to its containing project.
            if (scope == ScopeLevel.file && !string.IsNullOrEmpty(scopeName))
            {
                var file = _workspaceManager.ResolveFromWire(scopeName);
                if (await _workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken) is { } loaded)
                {
                    DocumentLookup.RequireUnambiguous(loaded, file, nameof(scopeName));
                }

                scopeName = file.Absolute;
            }

            // useScratchDir is obsolete: true with level=fullBuild means the throwaway level.
            var fullBuildLevel = level == BuildVerifyLevel.fullBuild && useScratchDir ? BuildVerifyLevel.fullBuildThrowaway : level;
            BuildResult buildResult;
            try
            {
                buildResult = isFullBuild
                    ? await _buildEngine.RunFullBuildAsync(cancellationToken, level: fullBuildLevel, scope: scope, scopeName: scopeName, repoRoot: worktreeRoot)
                    : await _buildEngine.RunQuickBuildAsync(scope, scopeName, cancellationToken);
            }
            catch (BuildFailedException ex)
            {
                // A red build is enriched below like any other result, then rethrown with the enriched payload.
                buildResult = ex.Result;
            }

            if (worktreeRoot is not null)
            {
                buildResult = buildResult with { WorktreeCommit = RepoWorktrees.ReadHeadCommit(worktreeRoot) };
            }

            var transitiveDependencies = await GetTransitiveDependenciesAsync(_workspaceManager, _logger, cancellationToken);
            var projected = BuildResultProjector.Project(
                buildResult, new BuildProjection(maxDetails, includeOutput, includeWarnings), transitiveDependencies);

            // includeOutput=true asks for the tails even from a clean build, so only strip them otherwise.
            var payload = includeOutput ? projected : WithoutTailsWhenClean(projected);
            if (buildResult.Outcome == BuildOutcome.Failed)
            {
                // Surface external drift: a failed build may be caused by a file changed on disk under us.
                var findings = new List<OtherDataItem>();
                var facts = new List<RoslynSentinel.Common.EngineHints.IEngineHint> { new BuildHint(BuildHintKey.FixBuildErrors) };
                if (DriftMessages.BuildHint(_workspaceManager.Drift.GetExternalFileChanges()) is { } driftHint)
                {
                    findings.Add(new OtherDataItem(OtherDataItem.Sources.Build, driftHint, FindingSeverity.Caution));
                    facts.Add(new DriftHint(DriftHintKey.BuildMayBeStale));
                }

                // CS0246/CS0234 in a project with no current restore assets: name that as the likely cause.
                findings.AddRange(await WithUnrestoredProjectFindingsAsync(WithForeignWriterFindings([], buildResult.Errors), buildResult.Errors, cancellationToken));
                payload = payload with { OtherData = OtherDataItem.Merge(payload.OtherData, findings), Facts = facts };
            }

            // Thrown last: the exception takes its facts from the payload it is built from, so every enrichment comes first.
            if (payload.Outcome == BuildOutcome.Failed)
            {
                throw new BuildFailedException(payload);
            }

            return payload;
        }
    }

    public async Task<object> RunTest(ToolCallReason reason, ScopeLevel scope = ScopeLevel.solution,
        string? scopeName = null, string? filter = null, TestSuite suite = TestSuite.fast, TestResultsFilter resultsType = TestResultsFilter.failed,
        int maxDetails = 50, int timeoutSeconds = 600, bool summary = false, bool useScratchDir = false, bool includeOutput = false,
        Dictionary<string, string>? environment = null, string? repoPath = null, bool sequential = false,
        CancellationToken cancellationToken = default)
    {
        {
            var rateLimitError = _workspaceManager.RateLimiter.CheckRateLimit("RunTest", 10);
            if (rateLimitError is not null)
            {
                throw new OperationBlockedException(FailureCode.RateLimited, rateLimitError);
            }

            var worktreeRoot = ResolveWorktreeRoot(repoPath);

            TestRunResult testRunResult;
            try
            {
                testRunResult = await _testRunEngine.RunAsync(scope, scopeName, filter, resultsType, maxDetails, timeoutSeconds, summary, environment: environment, suite: suite, repoRoot: worktreeRoot, sequential: sequential, cancellationToken: cancellationToken);
            }
            catch (TestRunFailedException ex)
            {
                // A red run is enriched below like any other result, then rethrown with the enriched payload.
                testRunResult = ex.Result;
            }

            testRunResult = testRunResult with { Suite = suite, WorktreeCommit = worktreeRoot is null ? null : RepoWorktrees.ReadHeadCommit(worktreeRoot) };

            var projected = TestRunResultProjector.Project(testRunResult, resultsType, includeOutput: includeOutput);
            if (summary)
            {
                // Summary mode returns the failed rows only, so only failed rows past maxDetails count as omitted.
                projected = projected with { OmittedResultCount = projected.FailedCount - projected.Results.Count };
            }

            var runFacts = new List<RoslynSentinel.Common.EngineHints.IEngineHint>(projected.Facts);
            if (FirstFailureRerunHint(testRunResult) is { } rerunHint)
            {
                runFacts.Add(rerunHint);
            }

            if (testRunResult.Outcome == TestRunOutcome.BuildFailed)
            {
                // No test ran because the build failed: the next step is the same as after a failed Build.
                runFacts.Add(new BuildHint(BuildHintKey.FixBuildErrors));
            }
            else if (!testRunResult.RanToCompletion)
            {
                // A rejected filter is not a compile problem, so it gets its own next call.
                var key = testRunResult.FilterRejected ? TestRunHintKey.RejectedFilter : TestRunHintKey.IncompleteRun;
                runFacts.Add(new TestRunHint(key, filter ?? "", scope, scopeName));
            }
            else
            {
                if (TestSuiteFilter.ZeroMatchFact(suite, filter, testRunResult.TotalCount, scope, scopeName) is { } zeroMatchFact)
                {
                    runFacts.Add(zeroMatchFact);
                }

                if (TestSuiteFilter.AllSkippedFact(suite, filter, testRunResult.PassedCount, testRunResult.FailedCount, testRunResult.SkippedCount, scope, scopeName) is { } allSkippedFact)
                {
                    runFacts.Add(allSkippedFact);
                }
            }

            if (runFacts.Count > projected.Facts.Count)
            {
                projected = projected with { Facts = runFacts };
            }

            // includeOutput=true asks for the tails even from a clean run, so only strip them otherwise.
            var payload = includeOutput ? projected : WithoutTailsWhenClean(projected);

            // Thrown last, after every enrichment. Red includes a RunError from a non-zero exit with a TRX and 0 failed
            // tests (fixture teardown/setup error, host crash).
            if (TestRunFailedException.CodeFor(payload.Outcome) is not null)
            {
                throw new TestRunFailedException(payload);
            }

            return payload;
        }
    }
}
