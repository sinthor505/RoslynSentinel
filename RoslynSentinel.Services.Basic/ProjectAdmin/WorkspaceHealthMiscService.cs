using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.ProjectAdmin;

/// <summary>
/// Plain DI-constructed implementation backing the health/misc tools on WorkspaceTools. Method bodies moved
/// verbatim from WorkspaceTools (Decision 7 step 2).
/// </summary>
public class WorkspaceHealthMiscService
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SentinelConfiguration _config;
    private readonly BuildEngine _buildEngine;
    private readonly ILogger _logger;

    // Which tools this server can serve, for the zero-project build hints; null (unit tests, hosts without a surface) = every tool callable.
    // TODO: _activeToolSurface unused after Phase 4.2
    private readonly ActiveToolSurface? _activeToolSurface;

    public WorkspaceHealthMiscService(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
        _config = new SentinelConfiguration();
        _buildEngine = new BuildEngine(workspaceManager, new DiagnosticEngine(workspaceManager));
        _logger = NullLogger<WorkspaceHealthMiscService>.Instance;
    }

    public WorkspaceHealthMiscService(IWorkspaceManager workspaceManager, SentinelConfiguration config)
    {
        _workspaceManager = workspaceManager;
        _config = config;
        _buildEngine = new BuildEngine(workspaceManager, new DiagnosticEngine(workspaceManager));
        _logger = NullLogger<WorkspaceHealthMiscService>.Instance;
    }

    public WorkspaceHealthMiscService(IWorkspaceManager workspaceManager, SentinelConfiguration config,
    BuildEngine buildEngine)
    {
        _workspaceManager = workspaceManager;
        _config = config;
        _buildEngine = buildEngine;
        _logger = NullLogger<WorkspaceHealthMiscService>.Instance;
    }

    public WorkspaceHealthMiscService(IWorkspaceManager workspaceManager, SentinelConfiguration config,
        BuildEngine buildEngine, ILogger logger, ActiveToolSurface? activeToolSurface = null)
    {
        _workspaceManager = workspaceManager;
        _config = config;
        _buildEngine = buildEngine;
        _logger = logger;
        _activeToolSurface = activeToolSurface;
    }

    private List<AnalyzerRuleStatus> UpdateRulesInternal(List<KeyValuePair<string, bool>> updates)
    {
        if (updates.Count == 0)
        {
            // GetRuleStatuses with an empty filter returns every rule, so an empty update returns no rows.
            return [];
        }

        _config.BatchUpdateRuleStatus(updates);
        return _config.GetRuleStatuses(updates.Select(update => update.Key).Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>Returns an InvalidArgument error naming the unknown rule names, or null when every name is a known rule.</summary>
    private static SentinelCallToolResult<object>? UnknownRuleNamesError(IEnumerable<string> names)
    {
        var unknown = names.Where(name => !AnalyzerRuleCatalog.IsKnown(name)).Select(name => $"'{name}'").Distinct().ToList();
        if (unknown.Count == 0)
        {
            return null;
        }

        var valid = string.Join(", ", AnalyzerRuleCatalog.All.Select(rule => rule.Name));
        return new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = new ResultError(ToolErrorCode.InvalidArgument,
                $"AnalyzerRules: unknown rule name(s) {string.Join(", ", unknown)}. Valid rule names: {valid}. Rule names are also returned by {ToolCallHint.Call("AnalyzerRules", ("action", "list"))}.")
        };
    }

    public async Task<SentinelCallToolResult<object>> AnalyzerRules(ToolCallReason reason, AnalyzerRulesAction action,
        List<string>? names = null, List<KeyValuePair<string, bool>>? enabled = null,
        int delaySeconds = 0, CancellationToken cancellationToken = default)
    {
        try
        {
            if (delaySeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cancellationToken).ConfigureAwait(false);
            }

            if (action == AnalyzerRulesAction.get && (names is null || names.TrueForAll(string.IsNullOrWhiteSpace)))
            {
                return new SentinelCallToolResult<object>
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.InvalidArgument, "AnalyzerRules: 'names' is required for action=get (the rule names to look up). Use action=list to return every rule.")
                };
            }

            // Validate before touching the config so an unknown name applies nothing.
            if (action == AnalyzerRulesAction.get && UnknownRuleNamesError(names!) is { } unknownGet)
            {
                return unknownGet;
            }

            if (action == AnalyzerRulesAction.update && UnknownRuleNamesError((enabled ?? []).Select(update => update.Key)) is { } unknownUpdate)
            {
                return unknownUpdate;
            }

            return action switch
            {
                AnalyzerRulesAction.list => new SentinelCallToolResult<object> { IsError = false, SuccessData = _config.GetRuleStatuses() },
                AnalyzerRulesAction.get => new SentinelCallToolResult<object> { IsError = false, SuccessData = _config.GetRuleStatuses(names) },
                AnalyzerRulesAction.update => new SentinelCallToolResult<object> { IsError = false, SuccessData = UpdateRulesInternal(enabled ?? []) },
                _ => new SentinelCallToolResult<object>
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"Unknown action '{action}'. Valid values: list, get, update.")
                }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AnalyzerRules ({Action}) failed", action);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "AnalyzerRules")
            };
        }
    }

    /// <summary>
    /// Returns a targeted workspace health report based on actual solution state.
    /// </summary>
    public async Task<WorkspaceHealthReport> GetWorkspaceHealthAsync(CancellationToken cancellationToken = default)
    {
        var loadState = _workspaceManager.LoadState;
        Solution? currentSolution;
        try
        {
            currentSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        }
        catch (SolutionNotLoadedException)
        {
            currentSolution = null;
        }
        catch (Exception ex)
        {
            var cause = ex is ToolException ? ex.Message : WorkspaceReloadCause.Sanitize(ex.Message);
            return new WorkspaceHealthReport(IsOperational: false, HasLoadedSolution: false, LoadedSolutionPath: null, ProjectCount: 0, DocumentCount: 0, LoadErrors: [$"Workspace exception: {cause}"], Summary: $"Workspace is NOT operational: {cause}", IsFreshStartup: loadState.IsFreshStartup, ServerStartedUtc: loadState.ServerStartedUtc);
        }

        var loadErrors = _workspaceManager.GetWorkspaceLoadErrors();
        if (currentSolution == null)
        {
            var msbuildNote = _workspaceManager.GetHealthComponents().MsBuildFound ? "" : " No MSBuild installation was detected - LoadSolution may fail; install Visual Studio, Build Tools, or the .NET SDK.";
            return new WorkspaceHealthReport(IsOperational: true, HasLoadedSolution: false, LoadedSolutionPath: null, ProjectCount: 0, DocumentCount: 0, LoadErrors: loadErrors, Summary: "Workspace is operational. " + SolutionNotLoadedMessage.Build(loadState) + msbuildNote, IsFreshStartup: loadState.IsFreshStartup, ServerStartedUtc: loadState.ServerStartedUtc);
        }

        var projectCount = currentSolution.ProjectIds.Count;
        var documentCount = currentSolution.Projects.SelectMany(p => p.Documents).Count();
        var solutionPath = currentSolution.FilePath ?? _workspaceManager.SolutionPath;
        var status = _workspaceManager.GetWorkspaceStatus();
        return new WorkspaceHealthReport(IsOperational: true, HasLoadedSolution: true, LoadedSolutionPath: solutionPath, ProjectCount: projectCount, DocumentCount: documentCount, LoadErrors: loadErrors, Summary: $"Workspace operational. {projectCount} project(s) loaded, " + $"{documentCount} document(s). " + (loadErrors.Count > 0 ? $"{loadErrors.Count} load warning(s) recorded (non-fatal)." : "No load errors.") + (status.RequiresReload ? $" {status.StaleDocumentCount} file(s) changed on disk since the last load - call {ToolCallHint.Call("LoadSolution")} to refresh." : ""), StaleDocumentCount: status.StaleDocumentCount, RequiresReload: status.RequiresReload, SampleStaleFiles: status.SampleStaleFiles, IsFreshStartup: loadState.IsFreshStartup, ServerStartedUtc: loadState.ServerStartedUtc);
    }

    public async Task<SentinelCallToolResult<WorkspaceHealthReport, ResultError>> GetWorkspaceHealth(ToolCallReason reason, BuildVerifyLevel verify = BuildVerifyLevel.noBuild,
        CancellationToken cancellationToken = default)
    {
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("GetWorkspaceHealth called");
        }

        try
        {
            var result = await GetWorkspaceHealthAsync(cancellationToken: cancellationToken);
            IReadOnlyList<OtherDataItem>? buildFindings = null;

            // Verification needs a loaded solution with projects; without one there is nothing to build and the health report stands alone.
            if (verify != BuildVerifyLevel.noBuild && result.HasLoadedSolution && result.ProjectCount > 0)
            {
                var (data, notRunFinding) = await WorkspaceBuildTestService.RunVerificationBuildAsync(() => verify is BuildVerifyLevel.fullBuild or BuildVerifyLevel.fullBuildThrowaway
                    ? _buildEngine.RunFullBuildAsync(cancellationToken, level: WorkspaceBuildTestService.VerificationBuildLevel(verify))
                    : _buildEngine.RunQuickBuildAsync(ToolScope.solution, null, cancellationToken));
                if (notRunFinding is not null)
                {
                    buildFindings = [notRunFinding];
                }

                if (data is not null)
                {
                    // The projector does not cap errors, so a long list is cut by the marshaller (ResultPager.Fit, nested under buildVerification).
                    var dependencies = await WorkspaceBuildTestService.GetTransitiveDependenciesAsync(_workspaceManager, _logger, cancellationToken);
                    result = result with { BuildVerification = BuildResultProjector.Project(data, new BuildProjection(20, IncludeOutput: false, IncludeWarnings: false), dependencies) };
                }
            }

            return new SentinelCallToolResult<WorkspaceHealthReport, ResultError>
            {
                IsError = false,
                SuccessData = result with { OtherData = OtherDataItem.Merge(result.OtherData, buildFindings) },
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetWorkspaceHealth failed");
            return new SentinelCallToolResult<WorkspaceHealthReport, ResultError>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetWorkspaceHealth")
            };
        }
    }
}
