using System.ComponentModel;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using ModelContextProtocol;

using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Migration;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Migration;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Advanced;

[McpServerToolType]
public class AsyncifyTools
{
    private readonly AntiPatternEngine _antiPatternEngine;
    private readonly AsyncOptimizationEngine _asyncOptimizationEngine;
    private readonly AsyncBatchEngine _asyncBatchEngine;
    private readonly MsToolAugmentEngine _msToolAugmentEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ValidationEngine _validationEngine;
    private readonly FailureRouter _failureRouter;
    private readonly MigrationLedger _ledger;
    private readonly ILogger<AsyncifyTools> _logger;

    private static readonly JsonSerializerOptions _debugDumpOptions = new() { WriteIndented = true };

    public AsyncifyTools(
        AntiPatternEngine antiPatternEngine,
        AsyncOptimizationEngine asyncOptimizationEngine,
        AsyncBatchEngine asyncBatchEngine,
        MsToolAugmentEngine msToolAugmentEngine,
        IWorkspaceManager workspaceManager,
        ValidationEngine validationEngine,
        FailureRouter failureRouter,
        MigrationLedger ledger,
        ILogger<AsyncifyTools> logger)
    {
        _antiPatternEngine = antiPatternEngine;
        _asyncOptimizationEngine = asyncOptimizationEngine;
        _asyncBatchEngine = asyncBatchEngine;
        _msToolAugmentEngine = msToolAugmentEngine;
        _workspaceManager = workspaceManager;
        _validationEngine = validationEngine;
        _failureRouter = failureRouter;
        _ledger = ledger;
        _logger = logger;
    }

    // Score thresholds -> used as parameter defaults and referenced in zero-result Directive messages.
    private const int DefaultMinScore = 50;
    private const int DefaultScoreThreshold = 50;

    // ── scan_migration_candidates ─────────────────────────────────────────────

    [McpServerTool(Name = "ScanAsyncMigrationCandidates")]
    [Produces(DataTag.MigrationCandidate)]
    [Description("Step 1 of the bridge workflow: flags qualifying methods with [MigrationCandidate] attributes, then reports the results. Full workflow: ScanAsyncMigrationCandidates(summarize: true) -> BridgeAsyncMethods -> UpliftCallers -> PropagateCancellationToken.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: projectName is required when scope=project; filePath is required when scope=file (and skips the flag phase). Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<object>> ScanAsyncMigrationCandidatesTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("solution (default) scans everything; project restricts to one project (projectName required); file restricts to one file (filePath required, flag phase skipped).")]
        ToolScope scope = ToolScope.solution,
        [Description("Required when scope=project.")]
        string? projectName = null,
        [Description("Required when scope=file. Also usable as an additional scan-only filter under scope=project/solution.")]
        string? filePath = null,
        [Description("Restricts results to one migration pattern. Omit for all patterns.")]
        AsyncMigrationPattern? pattern = null,
        [Description("true returns a compact MigrationScanSummary dashboard (ByPattern, ByClass, ByScoreBucket, TopCandidates); false returns a full paged list of findings.")]
        bool summarize = false,
        [Description("Only used with summarize=true: caps TopCandidates to this many entries.")]
        int? topN = null,
        [Description("Minimum score to flag and to filter results, in both summarize modes.")]
        int? minScore = null,
        [Description("Re-evaluate already-flagged methods during the flag phase. Set false to skip flagging and just read existing attributes.")]
        bool forceRescan = true,
        [ToolOption(ToolOptionTag.ResultLimit)] int limit = 50,
        [ToolOption(ToolOptionTag.Offset)] int offset = 0,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);

        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ScanAsyncMigrationCandidates")
            };
        }

        // ── auto-flag phase (skipped for file scope or when forceRescan=false) ──
        var scopedProjectName = scope == ToolScope.project ? projectName : null;
        if (scope == ToolScope.file && string.IsNullOrEmpty(filePath))
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.InvalidArgument, "scope=\"file\" requires a filePath.")
            };
        }
        FilePathWrapper scopedFilePath = resolvedFilePath;
        BatchResultSummary? flagPhaseResult = null;
        if (forceRescan && scope != ToolScope.file)
        {
            var flagInput = new FlagCandidatesInput
            {
                Scope = "project",
                ProjectName = scopedProjectName,
                Pattern = pattern?.ToString() ?? "AsyncBridgeCandidate",
                MinScore = minScore ?? DefaultMinScore,
                ForceRescan = true,
                DryRun = false,
            };
            flagPhaseResult = await FlagMigrationCandidatesCore(flagInput, progress.ToEngineProgress(), cancellationToken);
        }

        // ── summarize=true path: always inline, never touches threshold ───
        if (summarize)
        {
            List<MigrationCandidateFinding> summaryFindings;
            try
            {
                summaryFindings = await _asyncOptimizationEngine
                    .FindMigrationCandidatesAsync(filePath, scopedProjectName, pattern?.ToString(), cancellationToken: cancellationToken);
            }
            catch (ToolInvalidArgumentException ex)
            {
                return new SentinelCallToolResult<object>
                {
                    IsError = true,
                    ErrorData = new ResultError(MigrationErrorCode.InvalidArgument, ex.Message)
                };
            }
            catch (Exception ex)
            {
                return new SentinelCallToolResult<object>
                {
                    IsError = true,
                    ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ScanAsyncMigrationCandidates")
                };
            }

            // B7: apply minScore before aggregation -> TotalCandidates reflects post-filter count
            var aggregateFindings = minScore.HasValue
                ? summaryFindings.Where(f => f.Score >= minScore.Value).ToList()
                : summaryFindings;

            var buckets = CandidateScoreAnalyzer.ComputeBuckets(aggregateFindings.Select(f => f.Score));

            var byPattern = aggregateFindings
                .GroupBy(f => f.Pattern)
                .ToDictionary(g => g.Key, g => g.Count());

            // B1: use slim type (no FilePathWrapper) and cap at 10 to keep summary unconditionally inline-safe.
            const int MaxByClass = 10;
            var allByClass = aggregateFindings
                .GroupBy(f => (f.ClassName, f.ProjectName))
                .Select(g => new ClassCandidateSummarySlim(
                    ClassName: g.Key.ClassName,
                    ProjectName: g.Key.ProjectName,
                    Count: g.Count()))
                .OrderByDescending(c => c.Count)
                .ToList();
            bool byClassTruncated = allByClass.Count > MaxByClass;
            var byClass = byClassTruncated ? allByClass.Take(MaxByClass).ToList() : allByClass;

            // B1: TopCandidates -> slim type, capped at 5, only when topN or minScore is set.
            const int MaxTopCandidates = 5;
            List<TopCandidateSummaryEntry>? topCandidates = null;
            if (topN.HasValue || minScore.HasValue)
            {
                var effectiveTopN = Math.Min(topN ?? MaxTopCandidates, MaxTopCandidates);
                topCandidates = aggregateFindings
                    .OrderByDescending(f => f.Score)
                    .Take(effectiveTopN)
                    .Select(f =>
                    {
                        var s = f.Summary;
                        return new TopCandidateSummaryEntry(
                            MethodName: f.MethodName,
                            ClassName: f.ClassName,
                            Pattern: f.Pattern,
                            Score: f.Score,
                            Summary: s[..Math.Min(120, s.Length)]);
                    })
                    .ToList();
            }

            var summary = new MigrationScanSummary(
                TotalCandidates: aggregateFindings.Count,
                ByPattern: byPattern,
                ByClass: byClass,
                ByScoreBucket: buckets,
                TopCandidates: topCandidates,
                ByClassTruncated: byClassTruncated,
                MinScore: CandidateScoreAnalyzer.ComputeMin(aggregateFindings.Select(f => f.Score)),
                FlagPhase: flagPhaseResult);

            // B1 Fix 4: overflow safety net -> should be unreachable with slim types + caps.
            var summaryJson = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(summary, RoslynSentinel.Common.Utilities.SharedJsonOptions.Default);

            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Summary JSON size: {SizeChars} chars", summaryJson.Length);
            }

            if (summaryJson.Length > LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default))
            {
                _logger.LogWarning("Summary JSON size {SizeChars} chars exceeds expected limits. " +
                                   "This may indicate an issue with the summarization logic or unusually large data. " +
                                   "Consider reviewing the summary generation and applying stricter caps if necessary.",
                                   summaryJson.Length);
            }

            return new SentinelCallToolResult<object> { IsError = false, SuccessData = summary };
        }
        else
        {
            // ── candidates path: threshold logic follows ──────────────────────
            List<MigrationCandidateFinding> allFindings;
            try
            {
                allFindings = await _asyncOptimizationEngine
                    .FindMigrationCandidatesAsync(filePath, scopedProjectName, pattern?.ToString(), cancellationToken: cancellationToken);
            }
            catch (ToolInvalidArgumentException ex)
            {
                return new SentinelCallToolResult<object>
                {
                    IsError = true,
                    ErrorData = new ResultError(MigrationErrorCode.InvalidArgument, ex.Message)
                };
            }
            catch (Exception ex)
            {
                return new SentinelCallToolResult<object>
                {
                    IsError = true,
                    ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ScanAsyncMigrationCandidates")
                };
            }

            // ── paginate ──────────────────────────────────────────────────────
            // B7b: apply minScore before pagination -> TotalCandidates reflects post-filter count
            if (minScore.HasValue)
                allFindings = allFindings.Where(f => f.Score >= minScore.Value).ToList();

            int totalCount = allFindings.Count;
            var page = allFindings.Skip(offset).Take(limit).ToList();
            int endOffset = offset + page.Count;

            // ── inline result ─────────────────────────────────────────────────
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = new MigrationCandidatePageResult(page, totalCount, endOffset < totalCount ? endOffset : null),
            };
        }
    }

    // ── get_async_migration_progress ─────────────────────────────────────────

    [McpServerTool(Name = "GetAsyncMigrationProgress", ReadOnly = true)]
    [Produces(DataTag.AsyncMigrationProgressReport)]
    [Description("Returns async migration progress statistics: CancellationToken coverage, pending Asyncify-bridge call sites, and async void event handlers.")]
    public async Task<SentinelCallToolResult<AsyncMigrationProgressReport>> GetAsyncMigrationProgressTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Scopes the report to one project. Omit to report on the entire solution.")]
        [Consumes(DataTag.ProjectName, required: false)] string? projectName = null,
        // RequestContext<CallToolRequestParams> requestParams = null,        
        CancellationToken cancellationToken = default)
    {
        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<AsyncMigrationProgressReport>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<AsyncMigrationProgressReport>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetAsyncMigrationProgress")
            };
        }

        try
        {
            var report = await _antiPatternEngine
                .GetAsyncMigrationProgressAsync(projectName, cancellationToken);
            return new SentinelCallToolResult<AsyncMigrationProgressReport>
            {
                IsError = false,
                SuccessData = report
            };
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<AsyncMigrationProgressReport>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetAsyncMigrationProgress")
            };
        }
    }

    // ── flag_migration_candidates ─────────────────────────────────────────────

    // ── FlagAsyncMigrationCandidates: internal use only (not exposed as MCP tool) ──
    // Flagging is now integrated into ScanAsyncMigrationCandidatesTool (autoFlag=true, default).
    // Use scan_migration_candidates for the standard workflow.
    public async Task<SentinelCallToolResult<BatchResultSummary>> FlagAsyncMigrationCandidates(
        string scope = "project",
        List<FlagCandidateTarget>? flagTargets = null,
        string? projectName = null,
        AsyncMigrationPattern pattern = AsyncMigrationPattern.AsyncBridgeCandidate,
        int minScore = DefaultMinScore,
        bool dryRun = false,
        bool forceRescan = false,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _workspaceManager.ThrowIfOpen();
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "FlagAsyncMigrationCandidates")
            };
        }

        if (scope == "targets" && (flagTargets == null || flagTargets.Count == 0))
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = false,
                SuccessData = new BatchResultSummary
                {
                    Severity = "ok",
                    Directive = $"scope=\"targets\" requires flagTargets to be non-empty - no methods were flagged. " +
                                $"Provide a flagTargets list, or omit scope to use autonomous project-wide discovery (default minScore={DefaultMinScore}).",
                    DirectiveKind = DirectiveKind.ReviewRequired,
                }
            };

        try
        {
            var result = await FlagMigrationCandidatesCore(
                new FlagCandidatesInput
                {
                    Scope = scope,
                    Targets = flagTargets,
                    ProjectName = projectName,
                    Pattern = pattern.ToString(),
                    MinScore = minScore,
                    DryRun = dryRun,
                    ForceRescan = forceRescan,
                },
                progress.ToEngineProgress(),
                cancellationToken);
            return new SentinelCallToolResult<BatchResultSummary> { IsError = false, SuccessData = result };
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "FlagAsyncMigrationCandidates")
            };
        }
    }

    // ── remove_migration_candidates ──────────────────────────────────────────

    [McpServerTool(Name = "ClearAsyncMigrationCandidateFlags")]
    [Produces(DataTag.BatchResultSummary)]
    [Description("Removes [MigrationCandidate] attributes from methods, optionally filtered by pattern. Does not delete the MigrationCandidateAttribute.cs helper file.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: filePath is required when scope=file; projectName only applies when scope=project (null there means the whole solution). Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<BatchResultSummary>> ClearAsyncMigrationCandidateFlagsTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("project (default) restricts by projectName (null = entire solution); file restricts to filePath.")]
        ToolScope scope = ToolScope.project,
        [Description("Restricts removal to one project. Only used when scope=project.")]
        string? projectName = null,
        [Description("Required when scope=file: restricts removal to one file.")]
        string? filePath = null,
        [Description("Remove only attributes with this pattern string (e.g. \"AsyncBridgeCandidate\", \"NeedsManualReview\"). Omit to remove all [MigrationCandidate] attributes.")]
        string? pattern = null,
        [Description(ToolParams.DryRun)]
        bool dryRun = false,
        // RequestContext<CallToolRequestParams> requestParams = null,        
        CancellationToken cancellationToken = default)
    {
        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ClearAsyncMigrationCandidateFlags")
            };
        }

        try
        {
            FilePathWrapper? resolvedFilePath = null;
            if (scope == ToolScope.file)
            {
                if (string.IsNullOrEmpty(filePath))
                    return new SentinelCallToolResult<BatchResultSummary>
                    {
                        IsError = true,
                        ErrorData = new ResultError(MigrationErrorCode.InvalidArgument,
                                      "scope=\"file\" requires a filePath.")
                    };
                resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
            }

            var engineResult = await _asyncOptimizationEngine.RemoveMigrationCandidatesAsync(
                projectName: scope == ToolScope.project ? projectName : null,
                filePath: resolvedFilePath.HasValue ? (string)resolvedFilePath.Value : null,
                pattern: pattern,
                dryRun: dryRun,
                cancellationToken: cancellationToken);

            if (!dryRun && engineResult.Changes.Count > 0)
            {
                var applyResult = await _workspaceManager.ApplyProposedChangesAsync(engineResult.Changes, validateChanges: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                if (applyResult.IsError)
                {
                    return new SentinelCallToolResult<BatchResultSummary>
                    {
                        IsError = true,
                        ErrorData = new ResultError(applyResult.Code!,
                                      $"Flag removal was refused: {applyResult.Summary}")
                    };
                }
            }

            var items = engineResult.Removed.Select(r => new OperationItemRecord
            {
                FilePath = r.FilePath,
                MethodName = r.MethodName,
                Outcome = dryRun ? ItemRecordOutcome.Skipped : ItemRecordOutcome.Succeeded,
                Reason = dryRun ? $"dry_run - would remove [{r.RemovedPattern}]"
                                : $"removed [{r.RemovedPattern}]",
            }).ToList();

            _workspaceManager.RecordBatchOutcome(
                succeeded: dryRun ? 0 : engineResult.TotalRemoved,
                failed: 0, rolledBack: 0, skipped: dryRun ? engineResult.TotalRemoved : 0);

            var changeId = Guid.NewGuid().ToString("N")[..8];
            var blobName = await OperationBlobWriter.WriteBatchBlobOrTripAsync(
                _workspaceManager, "remove_migration_candidates", changeId, items, _workspaceManager.GetSolutionRoot(), _logger, cancellationToken);

            var patternLabel = pattern == null ? "all patterns" : $"pattern={pattern}";
            var directive = engineResult.TotalRemoved == 0
                ? $"No [MigrationCandidate] attributes found for {patternLabel}. Nothing was changed."
                : dryRun
                    ? $"dry_run: {engineResult.TotalRemoved} attribute(s) would be removed from {engineResult.FilesModified} file(s). Re-run with dryRun=false to apply."
                    : $"Removed {engineResult.TotalRemoved} [MigrationCandidate] attribute(s) from {engineResult.FilesModified} file(s). " +
                      $"Run flag_migration_candidates(scope=\"project\", forceRescan=true) to re-score all methods.";

            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = false,
                SuccessData = new BatchResultSummary
                {
                    BlobName = blobName,
                    ChangeId = changeId,
                    Succeeded = dryRun ? 0 : engineResult.TotalRemoved,
                    Skipped = dryRun ? engineResult.TotalRemoved : 0,
                    Failed = 0,
                    Attempted = engineResult.TotalRemoved,
                    Severity = "ok",
                    Directive = directive,
                    DirectiveKind = BatchResultSummary.DeriveDirectiveKind(
                        succeeded: dryRun ? 0 : engineResult.TotalRemoved,
                        failed: 0,
                        skipped: dryRun ? engineResult.TotalRemoved : 0),
                    BreakerOpen = false,
                }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ClearAsyncMigrationCandidateFlags failed");
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ClearAsyncMigrationCandidateFlags")
            };
        }
    }

    // ── bridge_async_methods ──────────────────────────────────────────────────

    [McpServerTool(Name = "BridgeAsyncMethods")]
    [Produces(DataTag.BatchResultSummary)]
    [Description("Step 2 of the bridge workflow: converts each named method to the Asyncify-bridge pattern (a sync wrapper delegating to an async overload). Prefer the Asyncify tool for automatic end-to-end migration; use this only for manual step-by-step control. Full workflow: ScanAsyncMigrationCandidates(summarize: true) -> BridgeAsyncMethods -> UpliftCallers(targets: SuggestedUpliftTargets) -> PropagateCancellationToken.")]
    public async Task<SentinelCallToolResult<BridgeAsyncMethodsResult>> BridgeAsyncMethodsTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("{ FilePathWrapper, MethodNames } entries - MethodNames is required per entry. Must be non-empty; an empty list is a no-op.")]
        List<BatchTarget> targets,
        [Description(ToolParams.DryRun)]
        bool dryRun = false,
        [Description("Maximum (file × method) items to process.")]
        int maxItems = 100,
        [Description("Propagate CancellationToken into the new async overload.")]
        bool propagateCancellationTokens = true,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _workspaceManager.ThrowIfOpen();
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<BridgeAsyncMethodsResult>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<BridgeAsyncMethodsResult>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "BridgeAsyncMethods")
            };
        }

        if (targets == null || targets.Count == 0)
            return new SentinelCallToolResult<BridgeAsyncMethodsResult>
            {
                IsError = false,
                SuccessData = new BridgeAsyncMethodsResult
                {
                    Summary = new BatchResultSummary { Directive = "targets was empty - no methods processed. Call scan_migration_candidates(summarize: true) first to discover and flag candidates.", DirectiveKind = DirectiveKind.ReviewRequired },
                    SuggestedUpliftTargets = new List<UpliftTarget>()
                }
            };

        try
        {
            var (summary, suggestedUpliftTargets) = await BridgeAsyncMethodsCore(
                new BatchTargetInput { Targets = targets, DryRun = dryRun, MaxItems = maxItems },
                propagateCancellationTokens,
                progress.ToEngineProgress(),
                cancellationToken);
            return new SentinelCallToolResult<BridgeAsyncMethodsResult>
            {
                IsError = false,
                SuccessData = new BridgeAsyncMethodsResult
                {
                    Summary = summary,
                    SuggestedUpliftTargets = suggestedUpliftTargets,
                }
            };
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<BridgeAsyncMethodsResult>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "BridgeAsyncMethods")
            };
        }
    }

    // ── uplift_callers ────────────────────────────────────────────────────────

    [McpServerTool(Name = "UpliftCallers")]
    [Produces(DataTag.BatchResultSummary)]
    [Description("Step 3 of the bridge workflow: updates sync callers of each bridge wrapper to call the async overload directly. Pass SuggestedUpliftTargets from BridgeAsyncMethods as targets. Prefer the Asyncify tool for automatic end-to-end migration; use this only for manual step-by-step control.")]
    public async Task<SentinelCallToolResult<UpliftCallersResult>> UpliftCallersTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("{ BridgedMethodName, ProjectName? } entries - pass SuggestedUpliftTargets from BridgeAsyncMethods directly. Must be non-empty; an empty list is a no-op.")]
        List<UpliftTarget> targets,
        [Description(ToolParams.DryRun)]
        bool dryRun = false,
        [Description("Maximum callers processed per bridged method.")]
        int maxCallersPerMethod = 10,
        [Description("Propagate CancellationToken into updated callers.")]
        bool propagateCancellationTokens = true,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _workspaceManager.ThrowIfOpen();
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<UpliftCallersResult>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<UpliftCallersResult>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "UpliftCallers")
            };
        }

        if (targets == null || targets.Count == 0)
            return new SentinelCallToolResult<UpliftCallersResult>
            {
                IsError = false,
                SuccessData = new UpliftCallersResult
                {
                    Summary = new BatchResultSummary { Directive = "targets was empty - no callers uplifted. Pass SuggestedUpliftTargets from BridgeAsyncMethods as targets, or use the asyncify macro.", DirectiveKind = DirectiveKind.ReviewRequired },
                    SuggestedPropagateTargets = new List<BatchTarget>()
                }
            };

        try
        {
            (BatchResultSummary summary, List<BatchTarget> suggestedPropagateTargets, OperationSummary operationSummary) = await UpliftCallersCore(
                new RunUpliftInput
                {
                    Targets = targets,
                    DryRun = dryRun,
                    MaxCallersPerMethod = maxCallersPerMethod,
                    PropagateCancellationTokens = propagateCancellationTokens,
                },
                progress.ToEngineProgress(),
                cancellationToken);
            return new SentinelCallToolResult<UpliftCallersResult>
            {
                IsError = false,
                SuccessData = new UpliftCallersResult
                {
                    Summary = summary,
                    SuggestedPropagateTargets = suggestedPropagateTargets,
                    OperationSummary = operationSummary,
                }
            };
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<UpliftCallersResult>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "UpliftCallers")
            };
        }
    }

    // ── propagate_cancellation_token ──────────────────────────────────────────

    [McpServerTool(Name = "PropagateCancellationToken")]
    [Produces(DataTag.BatchResultSummary)]
    [Description("Step 4 of the bridge workflow: threads CancellationToken through async call chains in the specified files. Pass SuggestedPropagateTargets from UpliftCallers as targets. Also usable standalone to clean up CT forwarding in any set of files.")]
    public async Task<SentinelCallToolResult<BatchResultSummary>> PropagateCancellationTokenTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("{ FilePathWrapper, MethodNames? } entries - null MethodNames means all eligible methods in the file. Pass SuggestedPropagateTargets from UpliftCallers directly. Must be non-empty; an empty list is a no-op.")]
        List<BatchTarget> targets,
        [Description(ToolParams.DryRun)]
        bool dryRun = false,
        [Description("Maximum files to process.")]
        int maxItems = 100,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _workspaceManager.ThrowIfOpen();
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "PropagateCancellationToken")
            };
        }

        if (targets == null || targets.Count == 0)
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = false,
                SuccessData = new BatchResultSummary { Directive = "targets was empty - no files processed. Pass SuggestedPropagateTargets from UpliftCallers as targets, or specify files explicitly. Prefer the asyncify macro.", DirectiveKind = DirectiveKind.ReviewRequired }
            };

        try
        {
            var result = await PropagateCancellationTokenCore(
                new BatchTargetInput { Targets = targets, DryRun = dryRun, MaxItems = maxItems },
                progress.ToEngineProgress(),
                cancellationToken);
            return new SentinelCallToolResult<BatchResultSummary> { IsError = false, SuccessData = result };
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "PropagateCancellationToken")
            };
        }
    }

    // ── add_cancellation_token ────────────────────────────────────────────────

    [McpServerTool(Name = "AddCancellationToken")]
    [Produces(DataTag.BatchResultSummary)]
    [Produces(DataTag.CancellationTokenSlot, Preference = 100)]
    [Description("Adds a CancellationToken parameter to async methods that lack one, in the specified files. Independent of the bridge workflow. Differs from PropagateCancellationToken, which threads an existing CT through call chains rather than adding the parameter itself.")]
    public async Task<SentinelCallToolResult<BatchResultSummary>> AddCancellationTokenTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("{ FilePathWrapper, MethodNames? } entries - null MethodNames means all eligible async methods in the file. Must be non-empty; an empty list is a no-op.")]
        List<BatchTarget> targets,
        [Description(ToolParams.DryRun)]
        bool dryRun = false,
        [Description("Maximum files to process.")]
        int maxItems = 100,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _workspaceManager.ThrowIfOpen();
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "AddCancellationToken")
            };
        }

        if (targets == null || targets.Count == 0)
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = false,
                SuccessData = new BatchResultSummary { Directive = "targets was empty - no files processed. Specify the files (FilePathWrapper) where CancellationToken parameters should be added. Prefer the asyncify macro.", DirectiveKind = DirectiveKind.ReviewRequired }
            };

        try
        {
            var result = await AddCancellationTokenCore(
                new BatchTargetInput { Targets = targets, DryRun = dryRun, MaxItems = maxItems },
                progress.ToEngineProgress(),
                cancellationToken);
            return new SentinelCallToolResult<BatchResultSummary> { IsError = false, SuccessData = result };
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "AddCancellationToken")
            };
        }
    }

    // ── extract_event_handlers ────────────────────────────────────────────────

    [McpServerTool(Name = "ExtractEventHandlers")]
    [Produces(DataTag.BatchResultSummary)]
    [Description("Extracts a nominated code block from inside a method into a new private method, using semantic analysis to produce the correct return type. Manual alternative to Asyncify's automatic Phase 0 extraction - use this for a custom extracted method name, partial-body extraction, or a one-off targeted extraction.")]
    public async Task<SentinelCallToolResult<BatchResultSummary>> ExtractEventHandlersTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("{ FilePathWrapper, NewMethodName, ContextSnippet, LineBefore?, LineAfter? } entries. NewMethodName must be a valid C# identifier; ContextSnippet must uniquely identify the code block to extract. Targets in the same file are processed sequentially. Must be non-empty; an empty list is a no-op.")]
        List<HandlerExtractTarget> targets,
        [Description("Validates that each ContextSnippet is locatable without writing files.")]
        bool dryRun = false,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _workspaceManager.ThrowIfOpen();
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ExtractEventHandlers")
            };
        }

        if (targets == null || targets.Count == 0)
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = false,
                SuccessData = new BatchResultSummary { Directive = "targets was empty - no handlers extracted. Call scan_migration_candidates(pattern: \"HandlerExtractCandidate\") to find candidates, then pass them as targets. Prefer the asyncify macro for auto-extraction.", DirectiveKind = DirectiveKind.ReviewRequired }
            };

        try
        {
            var result = await HandlerExtractCore(targets, dryRun, progress.ToEngineProgress(), cancellationToken);
            return new SentinelCallToolResult<BatchResultSummary> { IsError = false, SuccessData = result };
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ExtractEventHandlers")
            };
        }
    }

    // ── event_handlers_to_async ───────────────────────────────────────────────

    [McpServerTool(Name = "EventHandlersToAsync")]
    [Produces(DataTag.BatchResultSummary)]
    [Description("Converts all [MigrationCandidate(\"HandlerToAsyncCandidate\")]-flagged methods to the Asyncify-bridge pattern (sync wrapper + async overload). Auto-discovers candidates by pattern; follows ExtractEventHandlers in the event handler migration path.")]
    public async Task<SentinelCallToolResult<BatchResultSummary>> EventHandlersToAsyncTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Scopes candidate discovery to one project. Omit to scan the entire solution.")]
        string? projectName = null,
        [Description(ToolParams.DryRun)]
        bool dryRun = false,
        [Description("Maximum methods to process.")]
        int maxItems = 100,
        [Description("Propagate CancellationToken into the new async overload.")]
        bool propagateCancellationTokens = true,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _workspaceManager.ThrowIfOpen();
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "EventHandlersToAsync")
            };
        }

        try
        {
            var result = await HandlerToAsyncCore(
                projectName, dryRun, maxItems, propagateCancellationTokens, progress.ToEngineProgress(), cancellationToken);
            return new SentinelCallToolResult<BatchResultSummary> { IsError = false, SuccessData = result };
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "EventHandlersToAsync")
            };
        }
    }

    // ── asyncify (macro) ──────────────────────────────────────────────────────

    [McpServerTool(Name = "Asyncify")]
    [Produces(DataTag.BatchResultSummary)]
    [Description("""
        Full-workflow macro: runs the complete async-migration bridge path (extract event handler bodies,
        flag candidates, bridge to the Asyncify pattern, uplift callers, convert handlers, propagate
        CancellationToken) in a single call. Use BridgeAsyncMethods/UpliftCallers/PropagateCancellationToken
        individually for step-by-step control instead.
        """)]
    public async Task<SentinelCallToolResult<BatchResultSummary>> AsyncifyTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Scopes the run to one project. Omit to process the entire solution.")]
        string? projectName = null,
        [Description("Explicit (FilePathWrapper, MethodName) list - skips the flag-discovery phase.")]
        List<FlagCandidateTarget>? methodTargets = null,
        [Description("Method names to skip in every phase.")]
        List<string>? exclusions = null,
        [Description(ToolParams.DryRun)]
        bool dryRun = false,
        [Description("Run the CancellationToken-propagation phase after bridge+uplift.")]
        bool propagateCancellationTokens = true,
        [Description("Maximum methods processed in the bridge phase.")]
        int maxMethods = 50,
        [Description("Maximum callers processed per bridged method in the uplift phase.")]
        int maxCallersPerMethod = 10,
        [Description("Minimum discovery score in the flag phase.")]
        int minScore = DefaultMinScore,
        [Description("Minimum score eligible for bridge conversion. Raise to focus on highest-impact candidates; lower to include more. Use MinCandidateScore from a prior run to calibrate.")]
        int scoreThreshold = DefaultScoreThreshold,
        [Description("Wall-clock limit in seconds; the current phase item finishes, then remaining phases are skipped and a partial result is returned. 0 = no limit. Set below the MCP transport timeout to guarantee a timely return.")]
        int maxRuntimeSeconds = 0,
        [Description("Total items cap across all phases (bridged + uplifted + CT-propagated); remaining phases are skipped once reached. 0 = no limit.")]
        int maxIterations = 0,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _workspaceManager.ThrowIfOpen();
        ProgressToken progressToken = requestParams?.Params?.ProgressToken ?? new ProgressToken();
        IProgress<ProgressNotificationValue> progress = new Progress<ProgressNotificationValue>(msg => requestParams?.Server?.NotifyProgressAsync(progressToken, new ProgressNotificationValue() { Progress = msg.Progress, Total = msg.Total, Message = msg.Message }, null, cancellationToken));

        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "Asyncify")
            };
        }

        try
        {
            var result = await AsyncifyCore(
                new AsyncifyInput
                {
                    ProjectName = projectName,
                    MethodTargets = methodTargets,
                    Exclusions = exclusions,
                    DryRun = dryRun,
                    PropagateCancellationTokens = propagateCancellationTokens,
                    MaxMethods = maxMethods,
                    MaxCallersPerMethod = maxCallersPerMethod,
                    MinScore = minScore,
                    ScoreThreshold = scoreThreshold,
                    MaxRuntimeSeconds = maxRuntimeSeconds,
                    MaxIterations = maxIterations,
                },
                progress.ToEngineProgress(), cancellationToken);
            return new SentinelCallToolResult<BatchResultSummary> { IsError = false, SuccessData = result };
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<BatchResultSummary>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "Asyncify")
            };
        }
    }

    // ── AsyncifyLoopTool (debug/test harness) ─────────────────────────────────────

    [McpServerTool(Name = "AsyncifyLoop")]
    [Description("""
        Debug and test harness: runs Asyncify in a loop until the workflow converges (Succeeded=0 and
        Failed=0), the circuit breaker opens, or maxLoops is reached. Takes the same parameters as
        Asyncify. Returns AsyncifyLoopResult with per-iteration BatchResultSummary entries and aggregate totals.
        """)]
    public async Task<SentinelCallToolResult<AsyncifyLoopResult>> AsyncifyLoopTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Scopes the run to one project. Omit to process the entire solution.")]
        string? projectName = null,
        [Description("Explicit (FilePathWrapper, MethodName) list - skips the flag-discovery phase.")]
        List<FlagCandidateTarget>? methodTargets = null,
        [Description("Method names to skip in every phase.")]
        List<string>? exclusions = null,
        [Description(ToolParams.DryRun)]
        bool dryRun = false,
        [Description("Run the CancellationToken-propagation phase after bridge+uplift.")]
        bool propagateCancellationTokens = true,
        [Description("Maximum methods processed in the bridge phase.")]
        int maxMethods = 50,
        [Description("Maximum callers processed per bridged method in the uplift phase.")]
        int maxCallersPerMethod = 10,
        [Description("Minimum discovery score in the flag phase.")]
        int minScore = DefaultMinScore,
        [Description("Minimum score eligible for bridge conversion.")]
        int scoreThreshold = DefaultScoreThreshold,
        [Description("Wall-clock limit in seconds per Asyncify iteration. 0 = no limit.")]
        int maxRuntimeSeconds = 0,
        [Description("Total items cap per Asyncify iteration. 0 = no limit.")]
        int maxIterations = 0,
        [Description("Maximum number of Asyncify iterations to run.")]
        int maxLoops = 5,
        CancellationToken cancellationToken = default)
    {
        _workspaceManager.ThrowIfOpen();
        Microsoft.CodeAnalysis.Solution solution;
        try
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken).ConfigureAwait(false);
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.SolutionNotLoadedException)
        {
            return new SentinelCallToolResult<AsyncifyLoopResult>
            {
                IsError = true,
                ErrorData = new ResultError(MigrationErrorCode.SolutionNotLoaded,
                              SolutionNotLoadedMessage.Plain)
            };
        }
        catch (OperationCanceledException ex)
        {
            return new SentinelCallToolResult<AsyncifyLoopResult>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "AsyncifyLoop")
            };
        }

        var input = new AsyncifyInput
        {
            ProjectName = projectName,
            MethodTargets = methodTargets,
            Exclusions = exclusions,
            DryRun = dryRun,
            PropagateCancellationTokens = propagateCancellationTokens,
            MaxMethods = maxMethods,
            MaxCallersPerMethod = maxCallersPerMethod,
            MinScore = minScore,
            ScoreThreshold = scoreThreshold,
            MaxRuntimeSeconds = maxRuntimeSeconds,
            MaxIterations = maxIterations,
        };

        var iterations = new List<BatchResultSummary>();
        int totalSucceeded = 0, totalFailed = 0;
        bool converged = false;

        var loopRunId = Guid.NewGuid().ToString("N")[..8];
        string? debugDir = null;
        try
        {
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            if (!string.IsNullOrEmpty(solutionRoot))
            {
                debugDir = Path.Combine(solutionRoot, ".roslynsentinel", "debug", $"asyncify_loop_{loopRunId}");
                Directory.CreateDirectory(debugDir);
            }
        }
        catch { /* non-fatal */ }

        try
        {
            for (int i = 0; i < maxLoops; i++)
            {
                var result = await AsyncifyCore(input, progress: null, cancellationToken);
                iterations.Add(result);
                totalSucceeded += result.Succeeded;
                totalFailed += result.Failed;

                if (debugDir != null)
                {
                    try
                    {
                        var dumpPath = Path.Combine(debugDir, $"iteration_{i + 1:D2}.json");
                        var payload = new
                        {
                            loopRunId,
                            iteration = i + 1,
                            succeeded = result.Succeeded,
                            failed = result.Failed,
                            skipped = result.Skipped,
                            attempted = result.Attempted,
                            convergedThisIteration = result.PhaseBreakdown!.Bridge.Succeeded == 0
                                && result.PhaseBreakdown.Uplift.Succeeded == 0
                                && result.PhaseBreakdown.PropagateCt.Succeeded == 0,
                            breakerOpen = result.BreakerOpen,
                            severity = result.Severity,
                            directive = result.Directive,
                            minCandidateScore = result.MinCandidateScore,
                            phaseBreakdown = result.PhaseBreakdown,
                            failures = result.Failures,
                            blobName = result.BlobName,
                        };
                        await File.WriteAllTextAsync(dumpPath, JsonSerializer.Serialize(payload, _debugDumpOptions), cancellationToken);
                    }
                    catch { /* non-fatal */ }
                }

                if (result.BreakerOpen)
                    break;

                var pb = result.PhaseBreakdown!;
                if (pb.Flag.Succeeded == 0 && pb.Bridge.Succeeded == 0 && pb.Uplift.Succeeded == 0 && pb.PropagateCt.Succeeded == 0)
                {
                    converged = true;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            return new SentinelCallToolResult<AsyncifyLoopResult>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"AsyncifyLoop iteration {iterations.Count + 1}")
            };
        }

        if (debugDir != null)
        {
            try
            {
                var summaryPath = Path.Combine(debugDir, "summary.json");
                var summary = new
                {
                    loopRunId,
                    loopsCompleted = iterations.Count,
                    converged,
                    totalSucceeded,
                    totalFailed,
                    perIteration = iterations.Select((r, idx) => new
                    {
                        iteration = idx + 1,
                        succeeded = r.Succeeded,
                        failed = r.Failed,
                        skipped = r.Skipped,
                        phaseBreakdown = r.PhaseBreakdown,
                    }).ToList(),
                };
                await File.WriteAllTextAsync(summaryPath, JsonSerializer.Serialize(summary, _debugDumpOptions), cancellationToken);
            }
            catch { /* non-fatal */ }
        }

        return new SentinelCallToolResult<AsyncifyLoopResult>
        {
            IsError = false,
            SuccessData = new AsyncifyLoopResult
            {
                LoopsCompleted = iterations.Count,
                Converged = converged,
                TotalSucceeded = totalSucceeded,
                TotalFailed = totalFailed,
                Iterations = iterations,
            }
        };
    }

    // ── Async migration state query tools ──────────────────────────────────────────

    [McpServerTool(Name = "GetAsyncMigrationState", ReadOnly = true)]
    [Description("Returns the persisted async migration state: a cross-run record of every method touched by a migration phase and every idempotency/stale-flag skip. Survives server restarts and accumulates across sessions.")]
    public SentinelCallToolResult<LedgerSnapshot> GetAsyncMigrationStateTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Filters to entries with at least one operation for this phase: Bridge, BridgeStaleSkip, Uplift, UpliftIdempotentSkip, or CtPropagated. Omit to return all entries.")]
        string? phase = null,
        [Description("Return only methods touched more than once across all runs.")]
        bool repeatedOnly = false)
    {
        return new SentinelCallToolResult<LedgerSnapshot>
        {
            IsError = false,
            SuccessData = _ledger.GetSnapshot(phase, repeatedOnly),
        };
    }

    [McpServerTool(Name = "ResetAsyncMigrationState")]
    [Description("""
        Clears all entries from the async migration state and writes the empty state to disk.
        Use before starting a fresh migration session when prior run history is no longer relevant.
        The run counter is also reset to zero.
        """)]
    public async Task<SentinelCallToolResult<LedgerSnapshot>> ResetAsyncMigrationStateTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _ledger.ResetAsync();
        return new SentinelCallToolResult<LedgerSnapshot>
        {
            IsError = false,
            SuccessData = _ledger.GetSnapshot(),
        };
    }

    // ── internal core implementations ─────────────────────────────────────────

    private async Task<BatchResultSummary> PropagateCancellationTokenCore(
        BatchTargetInput input,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var halt = _workspaceManager.CheckBreaker();
        if (halt != null)
        {
            return halt;
        }

        var batchInput = new PropagateCtBatchInput
        {
            Targets = input.Targets.Select(t => new PropagateCtFileTarget
            {
                FilePath = t.FilePath,
                MethodNames = t.MethodNames,
            }).ToList(),
            DryRun = input.DryRun,
            MaxFiles = input.MaxItems,
            FlagFailures = true,
        };

        PropagateCtBatchResult result;
        try
        {
            result = await _asyncBatchEngine.PropagateCancellationTokenBatchAsync(batchInput, progress: progress, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not ToolException)
        {
            _logger.LogError(ex, "PropagateCancellationToken batch unexpected exception");
            throw;
        }

        int succeeded = result.Applied.Count;
        int failed = result.Failed.Count;
        int skipped = result.RemainingFiles;

        _workspaceManager.RecordBatchOutcome(succeeded, failed, rolledBack: 0, skipped: skipped);

        var changeId = Guid.NewGuid().ToString("N")[..8];
        var items = new List<OperationItemRecord>();
        foreach (var a in result.Applied)
        {
            items.Add(new OperationItemRecord
            {
                FilePath = a.FilePath,
                Outcome = a.TotalForwarded > 0 ? ItemRecordOutcome.Succeeded : ItemRecordOutcome.Skipped,
                Reason = a.TotalForwarded == 0 ? "no eligible call sites" : null,
            });
        }
        foreach (var f in result.Failed)
        {
            items.Add(new OperationItemRecord { FilePath = f.FilePath, Outcome = ItemRecordOutcome.Failed, Reason = f.Reason, CompilerDiagnostics = f.Diagnostics.Count > 0 ? f.Diagnostics : null });
        }

        var blobName = await OperationBlobWriter.WriteBatchBlobOrTripAsync(
            _workspaceManager, "propagate_cancellation_token", changeId, items, _workspaceManager.GetSolutionRoot(), _logger, cancellationToken: cancellationToken);
        var status = _workspaceManager.GetBreakerStatus();
        var failures = result.Failed
            .Take(15)
            .Select(f => new FailureDetail { FilePath = f.FilePath, Reason = f.Reason, Outcome = ItemRecordOutcome.Failed, CompilerDiagnostics = f.Diagnostics.Count > 0 ? f.Diagnostics : null })
            .ToList();

        return new BatchResultSummary
        {
            ChangeId = changeId,
            BlobName = blobName,
            Succeeded = succeeded,
            Failed = failed,
            Skipped = skipped,
            RolledBack = 0,
            Attempted = succeeded + failed + skipped,
            Failures = failures,
            FailuresTruncated = failed > 10,
            FailuresByReason = failed > 10 ? failures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count()) : null,
            Severity = status.Severity,
            Directive = WriteStatusNote(input.DryRun, succeeded) + status.Directive,
            DirectiveKind = BatchResultSummary.DeriveDirectiveKind(succeeded, failed, skipped),
            BreakerOpen = status.Open,
        };
    }

    private async Task<(BatchResultSummary Summary, List<UpliftTarget> SuggestedUpliftTargets)> BridgeAsyncMethodsCore(
        BatchTargetInput input,
        bool propagateCancellationTokens = true,
        IProgress<EngineProgress>? progress = default,
        CancellationToken cancellationToken = default)
    {
        var halt = _workspaceManager.CheckBreaker();
        if (halt != null)
        {
            return (halt, new List<UpliftTarget>());
        }

        int succeeded = 0;
        int failed = 0;
        int processed = 0;
        var items = new List<OperationItemRecord>();
        var failures = new List<FailureDetail>();

        foreach (var target in input.Targets)
        {
            if (target.MethodNames == null || target.MethodNames.Length == 0)
            {
                var fd = new FailureDetail
                {
                    FilePath = target.FilePath,
                    Reason = "MethodNames must be specified for bridge_async_methods",
                    Outcome = ItemRecordOutcome.Failed,
                };
                items.Add(new OperationItemRecord { FilePath = target.FilePath, Outcome = ItemRecordOutcome.Failed, Reason = fd.Reason });
                if (failures.Count < 10) { failures.Add(fd); }
                failed++;
                continue;
            }

            foreach (var methodName in target.MethodNames)
            {
                if (processed >= input.MaxItems)
                {
                    break;
                }

                processed++;

                if (input.DryRun)
                {
                    items.Add(new OperationItemRecord
                    {
                        FilePath = target.FilePath,
                        MethodName = methodName,
                        Outcome = ItemRecordOutcome.Skipped,
                        Reason = "dry_run",
                    });
                    succeeded++;
                    continue;
                }

                try
                {
                    var convertResult = await _asyncOptimizationEngine.ConvertToAsyncBridgeAsync(
                        target.FilePath, methodName, cancellationToken: cancellationToken);
                    var updatedSource = convertResult.UpdatedText;

                    if (propagateCancellationTokens)
                    {
                        var asyncMethod = methodName + "Async";
                        var (propagatedSource, _) = await _asyncOptimizationEngine.PropagateCancellationTokenInSourceAsync(updatedSource, target.FilePath, asyncMethod, progress, cancellationToken);
                        updatedSource = propagatedSource;
                    }

                    var bridgeValidation = await _validationEngine.ValidateChangesAsync(
                        new DocumentChangeSet { { target.FilePath, updatedSource } },
                        cancellationToken: cancellationToken);
                    if (bridgeValidation.IsError)
                    {
                        var diagMsg = string.Join("; ", bridgeValidation.Diagnostics.Take(3).Select(d => $"[{d.Id}] {d.Message}"));
                        var reason782 = $"Validation: {bridgeValidation.Diagnostics.Count} error(s) - {diagMsg}";
                        items.Add(new OperationItemRecord
                        {
                            FilePath = target.FilePath,
                            MethodName = methodName,
                            Outcome = ItemRecordOutcome.Failed,
                            Reason = reason782,
                            CompilerDiagnostics = bridgeValidation.Diagnostics,
                        });
                        failures.Add(new FailureDetail { FilePath = target.FilePath, MethodName = methodName, Reason = reason782, Outcome = ItemRecordOutcome.Failed, CompilerDiagnostics = bridgeValidation.Diagnostics });
                        failed++;
                        continue;
                    }

                    var applyResult = await _workspaceManager.ApplyProposedChangesAsync(
                        new DocumentChangeSet { { target.FilePath, updatedSource } }, validateChanges: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                    if (applyResult.IsError)
                    {
                        var refusedReason = $"Write refused: {applyResult.Summary}";
                        items.Add(new OperationItemRecord
                        {
                            FilePath = target.FilePath,
                            MethodName = methodName,
                            Outcome = ItemRecordOutcome.Failed,
                            Reason = refusedReason,
                            CompilerDiagnostics = applyResult.ValidationResult?.Diagnostics,
                        });
                        failures.Add(new FailureDetail { FilePath = target.FilePath, MethodName = methodName, Reason = refusedReason, Outcome = ItemRecordOutcome.Failed, CompilerDiagnostics = applyResult.ValidationResult?.Diagnostics });
                        failed++;
                        continue;
                    }

                    string? beforeSource782 = null;
                    applyResult.PreImages?.TryGetValue(target.FilePath, out beforeSource782);

                    items.Add(new OperationItemRecord
                    {
                        FilePath = target.FilePath,
                        MethodName = methodName,
                        Outcome = ItemRecordOutcome.Succeeded,
                        BeforeSource = beforeSource782,
                        AfterSource = applyResult.WrittenTextFor(target.FilePath),
                    });
                    succeeded++;
                }
                catch (Exception ex)
                {
                    string reason = ex.Message;
                    bool handled = false;
                    List<DiagnosticInfo>? compilerDiagnostics = null;

                    if (ex is AsyncBridgePreconditionException { Kind: AsyncBridgePreconditionKind.OverloadExists })
                    {
                        var asyncMethodName = methodName + "Async";
                        try
                        {
                            var ctResult = await _asyncOptimizationEngine.AddCancellationTokenToMethodAsync(
                                target.FilePath, asyncMethodName, cancellationToken: cancellationToken);
                            if (ctResult.Outcome == EditOutcome.Modified)
                            {
                                var ctApplyResult = await _workspaceManager.ApplyProposedChangesAsync(
                                    new DocumentChangeSet { { target.FilePath, ctResult.UpdatedText } },
                                    validateChanges: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                                if (!ctApplyResult.IsError)
                                {
                                    string? beforeSrc = null;
                                    ctApplyResult.PreImages?.TryGetValue(target.FilePath, out beforeSrc);
                                    items.Add(new OperationItemRecord
                                    {
                                        FilePath = target.FilePath,
                                        MethodName = methodName,
                                        Outcome = ItemRecordOutcome.Succeeded,
                                        Reason = $"CT added to existing async overload '{asyncMethodName}'",
                                        BeforeSource = beforeSrc,
                                        AfterSource = ctApplyResult.WrittenTextFor(target.FilePath),
                                    });
                                    succeeded++;
                                    handled = true;
                                }
                                else if (ctApplyResult.ValidationResult != null)
                                {
                                    var diagMsg = string.Join("; ", ctApplyResult.ValidationResult.Diagnostics.Take(3).Select(d => $"[{d.Id}] {d.Message}"));
                                    reason = $"Validation: {ctApplyResult.ValidationResult.Diagnostics.Count} error(s) - {diagMsg}";
                                    compilerDiagnostics = ctApplyResult.ValidationResult.Diagnostics;
                                }
                                else
                                {
                                    reason = $"Write refused while adding CancellationToken to '{asyncMethodName}': {ctApplyResult.Summary}";
                                }
                            }
                            else if (ctResult.Outcome == EditOutcome.AlreadyInTargetState)
                            {
                                items.Add(new OperationItemRecord
                                {
                                    FilePath = target.FilePath,
                                    MethodName = methodName,
                                    Outcome = ItemRecordOutcome.Skipped,
                                    Reason = $"Async overload '{asyncMethodName}' already exists and already has CancellationToken",
                                });
                                handled = true;
                            }
                        }
                        catch (Exception ctEx)
                        {
                            reason = $"{ex.Message}; CT-add fallback failed: {ctEx.Message}";
                        }
                    }

                    if (!handled)
                    {
                        items.Add(new OperationItemRecord
                        {
                            FilePath = target.FilePath,
                            MethodName = methodName,
                            Outcome = ItemRecordOutcome.Failed,
                            Reason = reason,
                            CompilerDiagnostics = compilerDiagnostics,
                        });
                        if (failures.Count < 10)
                        {
                            failures.Add(new FailureDetail
                            {
                                FilePath = target.FilePath,
                                MethodName = methodName,
                                Reason = reason,
                                Outcome = ItemRecordOutcome.Failed,
                                CompilerDiagnostics = compilerDiagnostics,
                            });
                        }
                        failed++;
                        _logger.LogWarning(
                            "BridgeAsyncMethods: {Method} in {File} failed: {Reason}",
                            methodName, target.FilePath, reason);
                    }
                }
            }
        }

        _workspaceManager.RecordBatchOutcome(succeeded, failed, rolledBack: 0, skipped: 0);

        var changeId = Guid.NewGuid().ToString("N")[..8];
        var blobName = await OperationBlobWriter.WriteBatchBlobOrTripAsync(
            _workspaceManager, "bridge_async_methods", changeId, items, _workspaceManager.GetSolutionRoot(), _logger, cancellationToken: cancellationToken);
        var status = _workspaceManager.GetBreakerStatus();

        var summary = new BatchResultSummary
        {
            ChangeId = changeId,
            BlobName = blobName,
            Succeeded = succeeded,
            Failed = failed,
            Skipped = 0,
            RolledBack = 0,
            Attempted = succeeded + failed,
            Failures = failures,
            FailuresTruncated = failed > 10,
            FailuresByReason = failed > 10 ? failures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count()) : null,
            Severity = status.Severity,
            Directive = WriteStatusNote(input.DryRun, succeeded) + status.Directive,
            DirectiveKind = BatchResultSummary.DeriveDirectiveKind(succeeded, failed, skipped: 0),
            BreakerOpen = status.Open,
        };

        var suggestedUpliftTargets = items
            .Where(i => (i.Outcome == ItemRecordOutcome.Succeeded ||
                         (i.Outcome == ItemRecordOutcome.Skipped && i.Reason == "dry_run"))
                        && i.MethodName != null)
            .Select(i => new UpliftTarget { BridgedMethodName = i.MethodName! })
            .DistinctBy(t => t.BridgedMethodName)
            .ToList();

        return (summary, suggestedUpliftTargets);
    }

    private async Task<BatchResultSummary> AddCancellationTokenCore(
        BatchTargetInput input,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var halt = _workspaceManager.CheckBreaker();
        if (halt != null)
        {
            return halt;
        }

        var allChanges = new DocumentChangeSet();
        int succeeded = 0;
        int failed = 0;
        int skipped = 0;
        var items = new List<OperationItemRecord>();
        var failures = new List<FailureDetail>();
        int processed = 0;

        foreach (var target in input.Targets)
        {
            if (processed >= input.MaxItems)
            {
                skipped++;
                continue;
            }

            processed++;

            try
            {
                var (updatedSource, modified, skippedMethods) =
                    await _asyncOptimizationEngine.ApplyCancellationTokenToFileAsync(
                        target.FilePath, target.MethodNames, progress: progress, cancellationToken: cancellationToken);

                if (updatedSource.StartsWith("// ErrorDetails:"))
                {
                    var reason = updatedSource;
                    items.Add(new OperationItemRecord { FilePath = target.FilePath, Outcome = ItemRecordOutcome.Failed, Reason = reason });
                    if (failures.Count < 10)
                    {
                        failures.Add(new FailureDetail { FilePath = target.FilePath, Reason = reason, Outcome = ItemRecordOutcome.Failed });
                    }
                    failed++;
                }
                else if (modified.Count == 0)
                {
                    items.Add(new OperationItemRecord
                    {
                        FilePath = target.FilePath,
                        Outcome = ItemRecordOutcome.Skipped,
                        Reason = "no eligible async methods",
                    });
                    skipped++;
                }
                else
                {
                    if (!input.DryRun)
                    {
                        var ctFileValidation = await _validationEngine.ValidateChangesAsync(
                            new DocumentChangeSet { { target.FilePath, updatedSource } },
                            cancellationToken: cancellationToken);
                        if (ctFileValidation.IsError)
                        {
                            var diagMsg = string.Join("; ", ctFileValidation.Diagnostics.Take(3).Select(d => $"[{d.Id}] {d.Message}"));
                            var valReason = $"Validation: {ctFileValidation.Diagnostics.Count} error(s) - {diagMsg}";
                            items.Add(new OperationItemRecord { FilePath = target.FilePath, Outcome = ItemRecordOutcome.Failed, Reason = valReason, CompilerDiagnostics = ctFileValidation.Diagnostics });
                            if (failures.Count < 10)
                                failures.Add(new FailureDetail { FilePath = target.FilePath, Reason = valReason, Outcome = ItemRecordOutcome.Failed, CompilerDiagnostics = ctFileValidation.Diagnostics });
                            failed++;
                            continue;
                        }
                        allChanges[target.FilePath] = updatedSource;
                    }

                    foreach (var m in modified)
                    {
                        items.Add(new OperationItemRecord
                        {
                            FilePath = target.FilePath,
                            MethodName = m,
                            Outcome = input.DryRun ? ItemRecordOutcome.Skipped : ItemRecordOutcome.Succeeded,
                            Reason = input.DryRun ? "dry_run" : null,
                        });
                    }

                    succeeded++;
                }
            }
            catch (Exception ex)
            {
                var reason = ex.Message;
                items.Add(new OperationItemRecord { FilePath = target.FilePath, Outcome = ItemRecordOutcome.Failed, Reason = reason });
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail { FilePath = target.FilePath, Reason = reason, Outcome = ItemRecordOutcome.Failed });
                }
                failed++;
                _logger.LogWarning("AddCancellationToken: {File} failed: {Reason}", target.FilePath, reason);
            }
        }

        if (allChanges.Count > 0)
        {
            var applyResult941 = await _workspaceManager.ApplyProposedChangesAsync(allChanges, validateChanges: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
            if (applyResult941.IsError)
            {
                var refusedReason = DescribeRefusedApply(applyResult941)!;
                foreach (var item in items)
                {
                    if (item.Outcome == ItemRecordOutcome.Succeeded)
                    {
                        item.Outcome = ItemRecordOutcome.Failed;
                        item.Reason = refusedReason;
                    }
                }
                foreach (var changedPath in allChanges.Keys)
                {
                    if (failures.Count < 10)
                    {
                        failures.Add(new FailureDetail { FilePath = changedPath, Reason = refusedReason, Outcome = ItemRecordOutcome.Failed });
                    }
                }
                succeeded -= allChanges.Count;
                failed += allChanges.Count;
            }
            else if (applyResult941.PreImages != null)
            {
                foreach (var item in items)
                {
                    if (item.Outcome == ItemRecordOutcome.Succeeded && item.BeforeSource == null)
                    {
                        applyResult941.PreImages.TryGetValue(item.FilePath, out var pre);
                        item.BeforeSource = pre;
                    }
                    if (item.Outcome == ItemRecordOutcome.Succeeded && item.AfterSource == null)
                    {
                        item.AfterSource = applyResult941.WrittenTextFor(item.FilePath);
                    }
                }
            }
        }

        _workspaceManager.RecordBatchOutcome(succeeded, failed, rolledBack: 0, skipped: skipped);

        var changeId = Guid.NewGuid().ToString("N")[..8];
        var blobName = await OperationBlobWriter.WriteBatchBlobOrTripAsync(
            _workspaceManager, "add_cancellation_token", changeId, items, _workspaceManager.GetSolutionRoot(), _logger, cancellationToken: cancellationToken);
        var status = _workspaceManager.GetBreakerStatus();

        return new BatchResultSummary
        {
            ChangeId = changeId,
            BlobName = blobName,
            Succeeded = succeeded,
            Failed = failed,
            Skipped = skipped,
            RolledBack = 0,
            Attempted = succeeded + failed + skipped,
            Failures = failures,
            FailuresTruncated = failed > 10,
            FailuresByReason = failed > 10 ? failures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count()) : null,
            Severity = status.Severity,
            Directive = WriteStatusNote(input.DryRun, succeeded) + status.Directive,
            DirectiveKind = BatchResultSummary.DeriveDirectiveKind(succeeded, failed, skipped),
            BreakerOpen = status.Open,
        };
    }

    private async Task<(BatchResultSummary Summary, List<BatchTarget> SuggestedPropagateTargets, OperationSummary OperationSummary)> UpliftCallersCore(
        RunUpliftInput input,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        BatchResultSummary? halt = _workspaceManager.CheckBreaker();
        if (halt != null)
        {
            OperationSummary haltSummary = OperationSummary.FromCounts(
                blobName: "",
                changeId: "",
                succeeded: 0,
                alreadySatisfied: 0,
                skipped: 0,
                failed: 0,
                blocked: 0,
                attempted: 0,
                actionable: Array.Empty<ItemFailure>(),
                actionableTruncated: false,
                directive: halt.Directive,
                breakerOpen: true);
            return (halt, new List<BatchTarget>(), haltSummary);
        }

        UpliftBatchMultiInput multiInput = new UpliftBatchMultiInput
        {
            Targets = input.Targets.Select(t => new UpliftBatchMultiTarget
            {
                BridgedMethodName = t.BridgedMethodName,
                ProjectName = t.ProjectName,
                SymbolId = t.SymbolId,
            }).ToList(),
            MaxCallersPerMethod = input.MaxCallersPerMethod,
            DryRun = input.DryRun,
            PropagateCancellationTokens = input.PropagateCancellationTokens,
        };

        UpliftBatchMultiResult result;
        try
        {
            result = await _asyncBatchEngine.RunUpliftBatchMultiAsync(multiInput, progress: progress, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not ToolException)
        {
            _logger.LogError(ex, "UpliftCallers batch unexpected exception");
            throw;
        }

        // ── Classify each item into ItemOutcome ────────────────────────────────

        string changeId = Guid.NewGuid().ToString("N")[..8];
        List<OperationItemRecord> items = new List<OperationItemRecord>();

        int succeeded = 0;
        int alreadySatisfied = 0;
        int failed = 0;
        int blocked = 0;
        List<ItemFailure> actionable = new List<ItemFailure>();

        foreach (UpliftBatchMultiMethodResult pm in result.PerMethod)
        {
            string projectName = pm.ProjectName ?? "";

            foreach (UpliftCallerInfo u in pm.Result.Uplifted)
            {
                items.Add(new OperationItemRecord
                {
                    FilePath = u.FilePath,
                    MethodName = u.CallerMethod,
                    Outcome = ItemRecordOutcome.Succeeded,
                    BeforeSource = u.BeforeSource,
                    AfterSource = u.AfterSource,
                });
                succeeded++;
            }

            foreach (UpliftSkippedInfo s in pm.Result.Skipped)
            {
                (ItemOutcome itemOutcome, FailureReason failureReason) = ClassifyUpliftSkipReason(s);

                ItemRecordOutcome blobOutcome = itemOutcome == ItemOutcome.AlreadySatisfied
                    ? ItemRecordOutcome.Skipped
                    : ItemRecordOutcome.Failed;

                items.Add(new OperationItemRecord
                {
                    FilePath = s.FilePath,
                    MethodName = s.CallerMethod,
                    Outcome = blobOutcome,
                    Reason = s.Reason,
                    CompilerDiagnostics = s.Diagnostics.Count > 0 ? s.Diagnostics : null,
                    // AfterSource stays null: a skipped caller wrote nothing (AttemptedSource is text that never reached disk).
                });

                if (itemOutcome == ItemOutcome.AlreadySatisfied)
                {
                    alreadySatisfied++;
                }
                else
                {
                    ItemContext ctx = new ItemContext
                    {
                        FilePath = s.FilePath,
                        MethodName = s.CallerMethod,
                        ProjectName = projectName,
                        ChangeId = changeId,
                    };
                    ToolHint? hint = _failureRouter.Route(failureReason, ctx);

                    if (actionable.Count < 15)
                    {
                        actionable.Add(new ItemFailure
                        {
                            FilePath = s.FilePath,
                            MethodName = s.CallerMethod,
                            Outcome = itemOutcome,
                            Reason = failureReason,
                            Detail = s.Reason,
                            SuggestedTool = hint,
                        });
                    }

                    if (itemOutcome == ItemOutcome.Blocked)
                    {
                        blocked++;
                    }
                    else
                    {
                        failed++;
                    }
                }
            }

            if (pm.Error != null)
            {
                items.Add(new OperationItemRecord
                {
                    FilePath = pm.BridgedMethodName,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = pm.Error,
                });
                if (actionable.Count < 15)
                {
                    ItemContext ctx = new ItemContext
                    {
                        FilePath = pm.BridgedMethodName,
                        MethodName = "",
                        ProjectName = pm.ProjectName ?? "",
                        ChangeId = changeId,
                    };
                    actionable.Add(new ItemFailure
                    {
                        FilePath = pm.BridgedMethodName,
                        MethodName = "",
                        Outcome = ItemOutcome.Failed,
                        Reason = FailureReason.SymbolNotResolved,
                        Detail = pm.Error,
                        SuggestedTool = _failureRouter.Route(FailureReason.SymbolNotResolved, ctx),
                    });
                }
                failed++;
            }
        }

        int attempted = succeeded + alreadySatisfied + failed + blocked;
        bool actionableTruncated = (failed + blocked) > actionable.Count;

        // AlreadySatisfied and Skipped are excluded from the failure rate that drives severity/breaker.
        _workspaceManager.RecordBatchOutcome(succeeded, failed + blocked, rolledBack: 0, skipped: alreadySatisfied);

        string blobName = await OperationBlobWriter.WriteBatchBlobOrTripAsync(
            _workspaceManager, "uplift_callers", changeId, items, _workspaceManager.GetSolutionRoot(), _logger, cancellationToken: cancellationToken);

        BreakerStatusReport status = _workspaceManager.GetBreakerStatus();

        // ── Legacy BatchResultSummary (wire shape unchanged) ───────────────────

        List<FailureDetail> legacyFailures = actionable
            .Select(f => new FailureDetail
            {
                FilePath = f.FilePath,
                MethodName = f.MethodName,
                Reason = f.Detail,
                Outcome = ItemRecordOutcome.Failed,
            })
            .Take(15)
            .ToList();

        BatchResultSummary summary = new BatchResultSummary
        {
            ChangeId = changeId,
            BlobName = blobName,
            Succeeded = succeeded,
            Failed = failed + blocked,
            Skipped = alreadySatisfied,
            RolledBack = 0,
            Attempted = attempted,
            Failures = legacyFailures,
            FailuresTruncated = (failed + blocked) > 10,
            FailuresByReason = (failed + blocked) > 10
                ? legacyFailures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count())
                : null,
            Severity = status.Severity,
            Directive = WriteStatusNote(input.DryRun, succeeded) + status.Directive,
            BreakerOpen = status.Open,
        };

        // ── OperationSummary (structured routing) ──────────────────────────────

        OperationOutcome outcome = OperationSummary.DeriveOutcome(succeeded, alreadySatisfied, 0, failed, blocked, attempted);
        string directive = BuildUpliftDirective(outcome, succeeded, alreadySatisfied, failed, blocked, status);

        OperationSummary operationSummary = OperationSummary.FromCounts(
            blobName: blobName,
            changeId: changeId,
            succeeded: succeeded,
            alreadySatisfied: alreadySatisfied,
            skipped: 0,
            failed: failed,
            blocked: blocked,
            attempted: attempted,
            actionable: actionable,
            actionableTruncated: actionableTruncated,
            directive: directive,
            breakerOpen: status.Open);

        List<BatchTarget> suggestedPropagateTargets = result.PerMethod
            .SelectMany(pm => pm.Result.Uplifted.Select(u => u.FilePath))
            .Distinct()
            .Select(fp => new BatchTarget { FilePath = fp })
            .ToList();

        return (summary, suggestedPropagateTargets, operationSummary);
    }

    // Public static (not internal) so tests can call it directly: Tools.Advanced has no InternalsVisibleTo for its tests.
    public static (ItemOutcome Outcome, FailureReason Reason) ClassifyUpliftSkipReason(UpliftSkippedInfo skip)
    {
        string reason = skip.Reason;

        // Typed signal first: the producer that knows the cause (the caller file is missing) says so, no text matching needed.
        if (skip.Classification == FailureReason.SymbolNotResolved)
        {
            return (ItemOutcome.Failed, FailureReason.SymbolNotResolved);
        }

        // Already in target state -> not actionable, excluded from failure rate
        if (reason.Contains("already async", StringComparison.OrdinalIgnoreCase)
         || reason.Contains("already has CancellationToken", StringComparison.OrdinalIgnoreCase))
        {
            return (ItemOutcome.AlreadySatisfied, FailureReason.AlreadyAsync);
        }

        // Async overload exists but lacks CT -> blocked, routable via AddCancellationTokenTool
        if (reason.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            return (ItemOutcome.Blocked, FailureReason.OverloadAlreadyExists);
        }

        // File or symbol not found, from the reason text. TODO the text check is kept only for reasons built from other text: the
        // exception-originated skips in AsyncBatchEngine.TryTransformCallerAsync ("Bridge pre-condition: {ex.Message}", "Unexpected bridge
        // error: ...", "Event handler in-place: ...", "Body rewrite failed: ...", "Semantic body rewrite failed: ...") and "Validation produced
        // ... {DiagSummary}" (embeds diagnostic message text, which could carry the phrase). None of the ToolNotFoundException texts reachable there
        // matches today, so these are not typed (typing them would widen the classification); decide whether they should be, then drop this.
        if (reason.Contains("file not found", StringComparison.OrdinalIgnoreCase)
         || reason.Contains("not found on disk", StringComparison.OrdinalIgnoreCase))
        {
            return (ItemOutcome.Failed, FailureReason.SymbolNotResolved);
        }

        // Transform produced compiler errors
        if (reason.Contains("Validation produced", StringComparison.OrdinalIgnoreCase)
         || reason.Contains("compiler error", StringComparison.OrdinalIgnoreCase))
        {
            return (ItemOutcome.Failed, FailureReason.CompilerErrorAfterTransform);
        }

        return (ItemOutcome.Failed, FailureReason.Unknown);
    }

    // Public static (not internal) so tests can call it directly: Tools.Advanced has no InternalsVisibleTo for its tests.
    public static string BuildUpliftDirective(
        OperationOutcome outcome,
        int succeeded,
        int alreadySatisfied,
        int failed,
        int blocked,
        BreakerStatusReport status)
    {
        if (status.Open)
        {
            return status.Directive;
        }

        string base_ = outcome switch
        {
            OperationOutcome.CompletedFully =>
                $"{succeeded} caller(s) uplifted successfully.",
            OperationOutcome.CompletedWithNoOps =>
                succeeded > 0
                    ? $"{succeeded} caller(s) uplifted; {alreadySatisfied} were already in the target state."
                    : $"All {alreadySatisfied} caller(s) were already in the target state - nothing to do.",
            OperationOutcome.PartialProgress =>
                $"{succeeded} caller(s) uplifted; {failed + blocked} could not be completed. Review Actionable for next steps.",
            OperationOutcome.NoProgress =>
                $"No callers were uplifted; {failed + blocked} failure(s) require attention. Review Actionable for next steps.",
            OperationOutcome.NothingToDo =>
                "No callers found to uplift.",
            _ =>
                ""
        };

        string breakerSuffix = string.IsNullOrEmpty(status.Directive) ? "" : " " + status.Directive;
        return base_ + breakerSuffix;
    }

    /// <summary>
    /// Null when the apply succeeded. Otherwise the Failed-item reason: "Write refused: &lt;Summary&gt;" when the write was refused
    /// by the chokepoint (RefusalCode set) or before validation ran (ValidationResult null), or "Validation: N error(s) - [id] msg" when validation rejected the change.
    /// </summary>
    private static string? DescribeRefusedApply(ApplyChangesResult applyResult)
    {
        if (!applyResult.IsError)
        {
            return null;
        }

        if (applyResult.RefusalCode != null || applyResult.ValidationResult == null)
        {
            return $"Write refused: {applyResult.Summary}";
        }

        var diagMsg = string.Join("; ", applyResult.ValidationResult.Diagnostics.Take(3).Select(d => $"[{d.Id}] {d.Message}"));
        return $"Validation: {applyResult.ValidationResult.Diagnostics.Count} error(s) - {diagMsg}";
    }

    private async Task<BatchResultSummary> FlagMigrationCandidatesCore(
        FlagCandidatesInput input,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var halt = _workspaceManager.CheckBreaker();
        if (halt != null)
        {
            return halt;
        }

        int succeeded = 0;
        int failed = 0;
        int skipped = 0;
        var items = new List<OperationItemRecord>();
        var failures = new List<FailureDetail>();
        var changeId = Guid.NewGuid().ToString("N")[..8];
        int? minCandidateScore = null;

        try
        {
            if (input.Scope == "project")
            {
                var engineResult = await _asyncOptimizationEngine.FlagCandidatesInProjectAsync(
                    input.ProjectName, input.Pattern, input.MinScore, input.DryRun, input.ForceRescan, progress, cancellationToken);

                if (!input.DryRun && engineResult.Changes.Count > 0)
                {
                    var applyResult1126 = await _workspaceManager.ApplyProposedChangesAsync(
                        engineResult.Changes, validateChanges: true, cancellationToken: cancellationToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                    if (applyResult1126.IsError && applyResult1126.ValidationResult != null)
                        _logger.LogWarning("FlagMigrationCandidates: validation found {Count} error(s) in attribute changes - skipping write",
                            applyResult1126.ValidationResult.Diagnostics.Count);
                    var writeFailure1126 = DescribeRefusedApply(applyResult1126);

                    foreach (var f in engineResult.Flagged)
                    {
                        if (writeFailure1126 != null)
                        {
                            // Nothing was written: the flagged method must not be reported as Succeeded.
                            items.Add(new OperationItemRecord
                            {
                                FilePath = f.FilePath,
                                MethodName = f.MethodName,
                                Outcome = ItemRecordOutcome.Failed,
                                Reason = writeFailure1126,
                            });
                            if (failures.Count < 10)
                            {
                                failures.Add(new FailureDetail
                                {
                                    FilePath = f.FilePath,
                                    MethodName = f.MethodName,
                                    Reason = writeFailure1126,
                                    Outcome = ItemRecordOutcome.Failed,
                                });
                            }
                            failed++;
                            continue;
                        }

                        string? beforeSource1135 = null;
                        applyResult1126.PreImages?.TryGetValue(f.FilePath, out beforeSource1135);
                        items.Add(new OperationItemRecord
                        {
                            FilePath = f.FilePath,
                            MethodName = f.MethodName,
                            Outcome = ItemRecordOutcome.Succeeded,
                            Reason = null,
                            BeforeSource = beforeSource1135,
                            AfterSource = applyResult1126.WrittenTextFor(f.FilePath),
                        });
                        succeeded++;
                    }
                }
                else
                {
                    foreach (var f in engineResult.Flagged)
                    {
                        items.Add(new OperationItemRecord
                        {
                            FilePath = f.FilePath,
                            MethodName = f.MethodName,
                            Outcome = input.DryRun ? ItemRecordOutcome.Skipped : ItemRecordOutcome.Succeeded,
                            Reason = input.DryRun ? "dry_run" : null,
                        });
                        succeeded++;
                    }
                }
                foreach (var s in engineResult.Skipped)
                {
                    items.Add(new OperationItemRecord
                    {
                        FilePath = s.FilePath,
                        MethodName = s.MethodName,
                        Outcome = ItemRecordOutcome.Skipped,
                        Reason = $"score {s.Score} below minScore {input.MinScore}",
                    });
                    skipped++;
                }
                foreach (var a in engineResult.AlreadyFlagged)
                {
                    items.Add(new OperationItemRecord
                    {
                        FilePath = a.FilePath,
                        MethodName = a.MethodName,
                        Outcome = ItemRecordOutcome.Skipped,
                        Reason = "already flagged",
                    });
                    skipped++;
                }

                minCandidateScore = CandidateScoreAnalyzer.ComputeMin(engineResult.Flagged.Select(f => f.Score));
            }
            else
            {
                // scope="targets" -> explicit list
                var targets = input.Targets ?? new List<FlagCandidateTarget>();
                var tuples = targets.Select(t =>
                    (FilePath: (FilePathWrapper)t.FilePath, MethodName: t.MethodName,
                     Pattern: t.Pattern, Score: t.Score, Reason: t.Reason))
                    .ToList();

                var (results, errors) = await _asyncOptimizationEngine.FlagMultipleMigrationCandidatesAsync(tuples, cancellationToken: cancellationToken);

                var allChanges = new DocumentChangeSet();
                for (int i = 0; i < results.Count; i++)
                {
                    var r = results[i];
                    var tgt = targets[i];
                    if (r.Line == -1)
                    {
                        continue;
                    }

                    foreach (var kv in r.Changes)
                    {
                        allChanges[kv.Key] = kv.Value;
                    }

                    items.Add(new OperationItemRecord
                    {
                        FilePath = tgt.FilePath,
                        MethodName = tgt.MethodName,
                        Outcome = ItemRecordOutcome.Succeeded,
                    });
                    succeeded++;
                }

                foreach (var (idx, err) in errors)
                {
                    var tgt = targets[idx];
                    items.Add(new OperationItemRecord
                    {
                        FilePath = tgt.FilePath,
                        MethodName = tgt.MethodName,
                        Outcome = ItemRecordOutcome.Failed,
                        Reason = err,
                    });
                    if (failures.Count < 10)
                    {
                        failures.Add(new FailureDetail
                        {
                            FilePath = tgt.FilePath,
                            MethodName = tgt.MethodName,
                            Reason = err,
                            Outcome = ItemRecordOutcome.Failed,
                        });
                    }
                    failed++;
                }

                if (allChanges.Count > 0 && !input.DryRun)
                {
                    var applyResult1223 = await _workspaceManager.ApplyProposedChangesAsync(
                        allChanges, validateChanges: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                    if (applyResult1223.IsError && applyResult1223.ValidationResult != null)
                        _logger.LogWarning("FlagMigrationCandidates: validation found {Count} error(s) in attribute changes - skipping write",
                            applyResult1223.ValidationResult.Diagnostics.Count);
                    var writeFailure1223 = DescribeRefusedApply(applyResult1223);
                    if (writeFailure1223 != null)
                    {
                        // Nothing was written: every item recorded as Succeeded above becomes Failed.
                        foreach (var item in items)
                        {
                            if (item.Outcome != ItemRecordOutcome.Succeeded)
                            {
                                continue;
                            }

                            item.Outcome = ItemRecordOutcome.Failed;
                            item.Reason = writeFailure1223;
                            if (failures.Count < 10)
                            {
                                failures.Add(new FailureDetail
                                {
                                    FilePath = item.FilePath,
                                    MethodName = item.MethodName,
                                    Reason = writeFailure1223,
                                    Outcome = ItemRecordOutcome.Failed,
                                });
                            }
                            succeeded--;
                            failed++;
                        }
                    }
                    else if (applyResult1223.PreImages != null)
                    {
                        foreach (var item in items)
                        {
                            if (item.Outcome == ItemRecordOutcome.Succeeded && item.BeforeSource == null)
                            {
                                applyResult1223.PreImages.TryGetValue(item.FilePath, out var pre);
                                item.BeforeSource = pre;
                            }
                            if (item.Outcome == ItemRecordOutcome.Succeeded && item.AfterSource == null)
                            {
                                item.AfterSource = applyResult1223.WrittenTextFor(item.FilePath);
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not ToolException)
        {
            _logger.LogError(ex, "FlagMigrationCandidates batch unexpected exception");
            throw;
        }

        _workspaceManager.RecordBatchOutcome(succeeded, failed, rolledBack: 0, skipped: skipped);

        var blobName = await OperationBlobWriter.WriteBatchBlobOrTripAsync(
            _workspaceManager, "flag_migration_candidates", changeId, items, _workspaceManager.GetSolutionRoot(), _logger, cancellationToken: cancellationToken);
        var status = _workspaceManager.GetBreakerStatus();

        var flagDirective = status.Open ? status.Directive
            : succeeded > 0 ? WriteStatusNote(input.DryRun, succeeded) + status.Directive
            : skipped > 0
                ? $"No methods were flagged - {skipped} candidate(s) were skipped (scored below minScore={input.MinScore} or already flagged). " +
                  $"Default minScore is {DefaultMinScore}. Lower minScore or use forceRescan=true to re-evaluate existing flags."
                : $"No methods in the solution qualified for flagging at minScore={input.MinScore}. " +
                  $"Try lowering minScore (e.g., minScore=25), or run forceRescan=true to re-evaluate already-flagged methods.";

        return new BatchResultSummary
        {
            ChangeId = changeId,
            BlobName = blobName,
            Succeeded = succeeded,
            Failed = failed,
            Skipped = skipped,
            RolledBack = 0,
            Attempted = succeeded + failed + skipped,
            Failures = failures,
            FailuresTruncated = failed > 10,
            FailuresByReason = failed > 10 ? failures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count()) : null,
            Severity = status.Severity,
            Directive = flagDirective,
            DirectiveKind = BatchResultSummary.DeriveDirectiveKind(succeeded, failed, skipped),
            BreakerOpen = status.Open,
            MinCandidateScore = minCandidateScore,
        };
    }

    // Shared mutable state threaded through AsyncifyCore's phase methods. Each phase mutates this
    // in place (items/failures/counters) rather than closing over ~15 separate locals; the phase
    // methods return bool (true = stop early) in place of the old `goto WriteSummary` jumps.
    private sealed class AsyncifyRunState
    {
        public readonly List<OperationItemRecord> Items = new();
        public readonly List<FailureDetail> Failures = new();
        public int Succeeded, Failed, Skipped;

        // Per-phase shadow counters -> assembled into PhaseBreakdown at the end of AsyncifyCore.
        public int P0Succeeded, P0Failed;                              // Phase 0: handler_extract
        public int P1Succeeded, P1Failed, P1Skipped;                   // Phase 1: flag
        public int P2Succeeded, P2Failed, P2Skipped;                   // Phase 2: bridge
        public int P3Succeeded, P3Failed, P3Skipped;                   // Phase 3: uplift
        public int P3aSucceeded, P3aFailed;                            // Phase 3a: handler_to_async
        public int P3bSucceeded, P3bFailed, P3bSkipped;                // Phase 3b: handler
        public int P4Succeeded, P4Failed;                              // Phase 4: propagate_ct

        public readonly CancellationTokenSource Cts;
        public readonly CancellationToken InnerToken;
        public int IterationsUsed;
        public bool StoppedEarly;
        public string StopReason = "";

        public int? BridgeMinScore;
        public string BridgeStopReason = "";
        public int BridgeSkippedCount;
        public int BridgeRemainingCandidates;
        public int BridgeBodyRewriteFailures;
        public int BridgeStaleFlagSkips;
        public int FlagPhaseScanned;
        public int FlagPhaseNewFlags;
        public readonly List<FilePathWrapper> HandlerConvertedFiles = new();
        public readonly List<FilePathWrapper> HandlerBridgedFiles = new();

        public AsyncifyRunState(CancellationToken cancellationToken, int maxRuntimeSeconds)
        {
            Cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (maxRuntimeSeconds > 0)
                Cts.CancelAfter(TimeSpan.FromSeconds(maxRuntimeSeconds));
            InnerToken = Cts.Token;
        }

        /// <summary>Advances the shared iteration budget; cancels the run if maxIterations is now reached.</summary>
        public void CheckIterations(int phaseItems, int maxIterations)
        {
            IterationsUsed += phaseItems;
            if (maxIterations > 0 && IterationsUsed >= maxIterations && !Cts.IsCancellationRequested)
            {
                Cts.Cancel();
                StopReason = $"maxIterations ({maxIterations}) reached after {IterationsUsed} items";
            }
        }

        /// <summary>Marks the run as stopped early with <paramref name="reason"/>, unless a reason was already recorded.</summary>
        public void MarkStoppedEarly(string reason)
        {
            StoppedEarly = true;
            if (StopReason.Length == 0) StopReason = reason;
        }
    }

    private async Task<BatchResultSummary> AsyncifyCore(
        AsyncifyInput input,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var halt = _workspaceManager.CheckBreaker();
        if (halt != null)
        {
            return halt;
        }

        await _ledger.EnsureLoadedAsync(_workspaceManager.GetSolutionRoot());
        _ledger.BeginRun();

        var changeId = Guid.NewGuid().ToString("N")[..8];
        var state = new AsyncifyRunState(cancellationToken, input.MaxRuntimeSeconds);

        try
        {
            if (await RunHandlerExtractPhaseAsync(input, state)) goto WriteSummary;
            if (await RunFlagPhaseAsync(input, state)) goto WriteSummary;

            var bridgeResult = await RunBridgePhaseAsync(input, state, progress);
            if (state.StoppedEarly) goto WriteSummary;

            if (await RunUpliftPhaseAsync(input, state, bridgeResult, progress)) goto WriteSummary;
            if (await RunHandlerToAsyncBridgePhaseAsync(input, state, progress)) goto WriteSummary;
            if (await RunHandlerConvertPhaseAsync(input, state)) goto WriteSummary;

            await RunPropagateCtPhaseAsync(input, state, bridgeResult, progress);

        WriteSummary:;
        }
        catch (OperationCanceledException) when (state.InnerToken.IsCancellationRequested
                                                  && !cancellationToken.IsCancellationRequested)
        {
            state.StoppedEarly = true;
            if (state.StopReason.Length == 0)
                state.StopReason = "maxRuntimeSeconds exceeded mid-phase";
            _logger.LogInformation("Asyncify stopped early: {Reason}", state.StopReason);
        }
        catch (Exception ex) when (ex is not ToolException)
        {
            _logger.LogError(ex, "Asyncify unexpected exception");
            throw;
        }

        return await BuildAsyncifySummaryAsync(input, changeId, state);
    }

    // ── Phase 0: Extract HandlerExtractCandidate event handler bodies ──────────
    // Event handlers flagged HandlerExtractCandidate have async-eligible business logic inline.
    // Extract the entire body into a new private method (PascalCase name derived from the handler
    // name) so Phase 3a can bridge it. ExtractEntireBody=true means the method name from the scan
    // finding is the only input needed -> no ContextSnippet. Returns true if the run should stop early.
    private async Task<bool> RunHandlerExtractPhaseAsync(AsyncifyInput input, AsyncifyRunState state)
    {
        List<MigrationCandidateFinding> extractCandidates;
        try
        {
            extractCandidates = await _asyncOptimizationEngine.FindMigrationCandidatesAsync(
                filePath: null, projectName: input.ProjectName, pattern: "HandlerExtractCandidate",
                cancellationToken: state.InnerToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AsyncifyCore Phase 0: HandlerExtractCandidate discovery failed - skipping");
            extractCandidates = new List<MigrationCandidateFinding>();
        }

        var extractTargets = extractCandidates
            .Where(h => input.Exclusions?.Contains(h.MethodName) != true)
            .ToList();

        foreach (var candidate in extractTargets)
        {
            state.CheckIterations(1, input.MaxIterations);
            if (state.InnerToken.IsCancellationRequested)
            {
                state.MarkStoppedEarly("maxRuntimeSeconds exceeded during handler-extract phase");
                return true;
            }

            var newMethodName = ToPascalCase(candidate.MethodName);

            if (input.DryRun)
            {
                state.Items.Add(new OperationItemRecord
                {
                    FilePath = candidate.FilePath,
                    MethodName = candidate.MethodName,
                    Outcome = ItemRecordOutcome.Skipped,
                    Reason = $"dry_run phase:handler_extract -> would extract to '{newMethodName}'",
                });
                state.P0Succeeded++; state.Succeeded++;
                continue;
            }

            try
            {
                var extractResult = await _msToolAugmentEngine.ExtractMethodSafeAsync(
                    candidate.FilePath,
                    newMethodName,
                    candidate.MethodName,
                    lineBefore: null,
                    lineAfter: null,
                    extractEntireBody: true,
                    cancellationToken: state.InnerToken);

                if (extractResult.IsError)
                {
                    var reason = extractResult.Error ?? "extraction returned no error message";
                    state.Items.Add(new OperationItemRecord
                    {
                        FilePath = candidate.FilePath,
                        MethodName = candidate.MethodName,
                        Outcome = ItemRecordOutcome.Failed,
                        Reason = reason,
                    });
                    if (state.Failures.Count < 10)
                    {
                        state.Failures.Add(new FailureDetail
                        {
                            FilePath = candidate.FilePath,
                            MethodName = candidate.MethodName,
                            Reason = reason,
                            Outcome = ItemRecordOutcome.Failed,
                        });
                    }
                    state.P0Failed++; state.Failed++;
                    continue;
                }

                var extractValidation = await _validationEngine.ValidateChangesAsync(
                    new DocumentChangeSet { { candidate.FilePath, extractResult.UpdatedContent! } },
                    cancellationToken: state.InnerToken);
                if (extractValidation.IsError)
                {
                    var diagMsg = string.Join("; ", extractValidation.Diagnostics.Take(3).Select(d => $"[{d.Id}] {d.Message}"));
                    var valReason = $"Validation: {extractValidation.Diagnostics.Count} error(s) - {diagMsg}";
                    state.Items.Add(new OperationItemRecord { FilePath = candidate.FilePath, MethodName = candidate.MethodName, Outcome = ItemRecordOutcome.Failed, Reason = valReason, CompilerDiagnostics = extractValidation.Diagnostics });
                    if (state.Failures.Count < 10) state.Failures.Add(new FailureDetail { FilePath = candidate.FilePath, MethodName = candidate.MethodName, Reason = valReason, Outcome = ItemRecordOutcome.Failed, CompilerDiagnostics = extractValidation.Diagnostics });
                    state.P0Failed++; state.Failed++;
                    continue;
                }

                var applyResult = await _workspaceManager.ApplyProposedChangesAsync(
                    new DocumentChangeSet { { candidate.FilePath, extractResult.UpdatedContent! } },
                    validateChanges: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                if (applyResult.IsError)
                {
                    var applyReason = $"apply refused [{applyResult.Code}]: {applyResult.Summary}";
                    state.Items.Add(new OperationItemRecord { FilePath = candidate.FilePath, MethodName = candidate.MethodName, Outcome = ItemRecordOutcome.Failed, Reason = applyReason });
                    if (state.Failures.Count < 10) state.Failures.Add(new FailureDetail { FilePath = candidate.FilePath, MethodName = candidate.MethodName, Reason = applyReason, Outcome = ItemRecordOutcome.Failed });
                    state.P0Failed++; state.Failed++;
                    continue;
                }

                state.Items.Add(new OperationItemRecord
                {
                    FilePath = candidate.FilePath,
                    MethodName = candidate.MethodName,
                    Outcome = ItemRecordOutcome.Succeeded,
                    Reason = $"phase:handler_extract -> '{newMethodName}'",
                });
                state.P0Succeeded++; state.Succeeded++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "AsyncifyCore Phase 0: extraction failed for '{Method}'", candidate.MethodName);
                state.Items.Add(new OperationItemRecord
                {
                    FilePath = candidate.FilePath,
                    MethodName = candidate.MethodName,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = ex.Message,
                });
                if (state.Failures.Count < 10)
                {
                    state.Failures.Add(new FailureDetail
                    {
                        FilePath = candidate.FilePath,
                        MethodName = candidate.MethodName,
                        Reason = ex.Message,
                        Outcome = ItemRecordOutcome.Failed,
                    });
                }
                state.P0Failed++; state.Failed++;
            }
        }

        return false;
    }

    // ── Phase 1: Flag ────────────────────────────────────────────────────────
    private async Task<bool> RunFlagPhaseAsync(AsyncifyInput input, AsyncifyRunState state)
    {
        var items = state.Items;
        var failures = state.Failures;

        if (input.MethodTargets == null || input.MethodTargets.Count == 0)
        {
            var flagResult = await _asyncOptimizationEngine.FlagCandidatesInProjectAsync(
                input.ProjectName, "AsyncBridgeCandidate", input.MinScore,
                input.DryRun, forceRescan: false);

            state.FlagPhaseNewFlags = flagResult.Flagged.Count;
            state.FlagPhaseScanned = flagResult.Flagged.Count + flagResult.Skipped.Count + flagResult.AlreadyFlagged.Count;

            if (!input.DryRun && flagResult.Changes.Count > 0)
            {
                var applyResult1317 = await _workspaceManager.ApplyProposedChangesAsync(
                    flagResult.Changes, validateChanges: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                if (applyResult1317.IsError && applyResult1317.ValidationResult != null)
                    _logger.LogWarning("AsyncifyCore Phase 1: validation found {Count} error(s) in flag attribute changes - skipping write",
                        applyResult1317.ValidationResult.Diagnostics.Count);
                var writeFailure1317 = DescribeRefusedApply(applyResult1317);

                foreach (var f in flagResult.Flagged)
                {
                    if (input.Exclusions?.Contains(f.MethodName) == true)
                    {
                        items.Add(new OperationItemRecord
                        {
                            FilePath = f.FilePath,
                            MethodName = f.MethodName,
                            Outcome = ItemRecordOutcome.Skipped,
                            Reason = "excluded",
                        });
                        state.P1Skipped++; state.Skipped++;
                        continue;
                    }

                    if (writeFailure1317 != null)
                    {
                        // Nothing was written: the flagged method must not be reported as Succeeded.
                        items.Add(new OperationItemRecord
                        {
                            FilePath = f.FilePath,
                            MethodName = f.MethodName,
                            Outcome = ItemRecordOutcome.Failed,
                            Reason = writeFailure1317,
                        });
                        if (failures.Count < 10)
                        {
                            failures.Add(new FailureDetail
                            {
                                FilePath = f.FilePath,
                                MethodName = f.MethodName,
                                Reason = writeFailure1317,
                                Outcome = ItemRecordOutcome.Failed,
                            });
                        }
                        state.P1Failed++; state.Failed++;
                        continue;
                    }

                    string? beforeSource1339 = null;
                    applyResult1317.PreImages?.TryGetValue(f.FilePath, out beforeSource1339);
                    items.Add(new OperationItemRecord
                    {
                        FilePath = f.FilePath,
                        MethodName = f.MethodName,
                        Outcome = ItemRecordOutcome.Succeeded,
                        Reason = "phase:flag",
                        BeforeSource = beforeSource1339,
                        AfterSource = applyResult1317.WrittenTextFor(f.FilePath),
                    });
                    state.P1Succeeded++;
                }
            }
            else
            {
                foreach (var f in flagResult.Flagged)
                {
                    if (input.Exclusions?.Contains(f.MethodName) == true)
                    {
                        items.Add(new OperationItemRecord
                        {
                            FilePath = f.FilePath,
                            MethodName = f.MethodName,
                            Outcome = ItemRecordOutcome.Skipped,
                            Reason = "excluded",
                        });
                        state.P1Skipped++; state.Skipped++;
                        continue;
                    }

                    items.Add(new OperationItemRecord
                    {
                        FilePath = f.FilePath,
                        MethodName = f.MethodName,
                        Outcome = ItemRecordOutcome.Skipped,
                        Reason = "dry_run:flag",
                    });
                    state.P1Skipped++; state.Skipped++;
                }
            }
            foreach (var s in flagResult.Skipped)
            {
                items.Add(new OperationItemRecord
                {
                    FilePath = s.FilePath,
                    MethodName = s.MethodName,
                    Outcome = ItemRecordOutcome.Skipped,
                    Reason = $"phase:flag - score {s.Score} below minScore {input.MinScore}",
                });
                state.P1Skipped++; state.Skipped++;
            }
            foreach (var a in flagResult.AlreadyFlagged)
            {
                items.Add(new OperationItemRecord
                {
                    FilePath = a.FilePath,
                    MethodName = a.MethodName,
                    Outcome = ItemRecordOutcome.Skipped,
                    Reason = "phase:flag - already flagged",
                });
                state.P1Skipped++; state.Skipped++;
            }
        }
        else
        {
            var tuples = input.MethodTargets
                .Where(t => input.Exclusions?.Contains(t.MethodName) != true)
                .Select(t => (FilePath: (FilePathWrapper)t.FilePath, MethodName: t.MethodName,
                              Pattern: t.Pattern, Score: t.Score, Reason: t.Reason))
                .ToList();

            if (tuples.Count > 0)
            {
                var (flagResults, flagErrors) =
                    await _asyncOptimizationEngine.FlagMultipleMigrationCandidatesAsync(tuples);

                var flagItemsStart = items.Count; // items from earlier phases sit before this index
                var allChanges = new DocumentChangeSet();
                for (int i = 0; i < flagResults.Count; i++)
                {
                    var r = flagResults[i];
                    if (r == null || r.Line == -1) { continue; }

                    foreach (var kv in r.Changes) { allChanges[kv.Key] = kv.Value; }
                    items.Add(new OperationItemRecord
                    {
                        FilePath = tuples[i].FilePath,
                        MethodName = tuples[i].MethodName,
                        Outcome = ItemRecordOutcome.Succeeded,
                        Reason = "phase:flag",
                    });
                    state.P1Succeeded++;
                }
                foreach (var (idx, err) in flagErrors)
                {
                    items.Add(new OperationItemRecord
                    {
                        FilePath = tuples[idx].FilePath,
                        MethodName = tuples[idx].MethodName,
                        Outcome = ItemRecordOutcome.Failed,
                        Reason = $"phase:flag - {err}",
                    });
                    if (failures.Count < 10)
                    {
                        failures.Add(new FailureDetail
                        {
                            FilePath = tuples[idx].FilePath,
                            MethodName = tuples[idx].MethodName,
                            Reason = err,
                            Outcome = ItemRecordOutcome.Failed,
                        });
                    }
                    state.P1Failed++; state.Failed++;
                }
                if (!input.DryRun && allChanges.Count > 0)
                {
                    var applyResult1421 = await _workspaceManager.ApplyProposedChangesAsync(
                        allChanges, validateChanges: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                    if (applyResult1421.IsError && applyResult1421.ValidationResult != null)
                        _logger.LogWarning("AsyncifyCore Phase 1: validation found {Count} error(s) in explicit-target flag changes - skipping write",
                            applyResult1421.ValidationResult.Diagnostics.Count);
                    var writeFailure1421 = DescribeRefusedApply(applyResult1421);
                    if (writeFailure1421 != null)
                    {
                        // Nothing was written: every phase-1 item recorded as Succeeded above becomes Failed.
                        for (int itemIdx = flagItemsStart; itemIdx < items.Count; itemIdx++)
                        {
                            var item = items[itemIdx];
                            if (item.Outcome != ItemRecordOutcome.Succeeded)
                            {
                                continue;
                            }

                            item.Outcome = ItemRecordOutcome.Failed;
                            item.Reason = writeFailure1421;
                            if (failures.Count < 10)
                            {
                                failures.Add(new FailureDetail
                                {
                                    FilePath = item.FilePath,
                                    MethodName = item.MethodName,
                                    Reason = writeFailure1421,
                                    Outcome = ItemRecordOutcome.Failed,
                                });
                            }
                            state.P1Succeeded--;
                            state.P1Failed++; state.Failed++;
                        }
                    }
                    else if (applyResult1421.PreImages != null)
                    {
                        foreach (var item in items)
                        {
                            if (item.Outcome == ItemRecordOutcome.Succeeded && item.BeforeSource == null)
                            {
                                applyResult1421.PreImages.TryGetValue(item.FilePath, out var pre);
                                item.BeforeSource = pre;
                            }
                            if (item.Outcome == ItemRecordOutcome.Succeeded && item.AfterSource == null)
                            {
                                item.AfterSource = applyResult1421.WrittenTextFor(item.FilePath);
                            }
                        }
                    }
                }
            }
        }

        return false;
    }

    // ── Phase 2: Bridge ─────────────────────────────────────────────────────
    private async Task<BridgeBatchResult> RunBridgePhaseAsync(
        AsyncifyInput input, AsyncifyRunState state, IProgress<EngineProgress>? progress)
    {
        var items = state.Items;
        var failures = state.Failures;

        var bridgeResult = await _asyncBatchEngine.RunBridgeBatchAsync(
            input.ProjectName,
            input.MaxMethods,
            input.ScoreThreshold,
            input.DryRun,
            input.PropagateCancellationTokens,
            progress: progress,
            cancellationToken: state.InnerToken);

        state.BridgeMinScore = bridgeResult.MinCandidateScore;
        state.BridgeStopReason = bridgeResult.StopReason;
        state.BridgeSkippedCount = bridgeResult.Skipped.Count;
        state.BridgeRemainingCandidates = bridgeResult.RemainingCandidates;
        state.BridgeBodyRewriteFailures = bridgeResult.Skipped
            .Count(s => s.Reason.Contains("Body-rewrite validation failed", StringComparison.OrdinalIgnoreCase));
        state.BridgeStaleFlagSkips = bridgeResult.Skipped
            .Count(s => s.Reason.Contains("already has CancellationToken", StringComparison.OrdinalIgnoreCase));

        foreach (var a in bridgeResult.Applied)
        {
            if (input.Exclusions?.Contains(a.MethodName) == true) { continue; }
            items.Add(new OperationItemRecord
            {
                FilePath = a.FilePath,
                MethodName = a.MethodName,
                Outcome = ItemRecordOutcome.Succeeded,
                Reason = "phase:bridge",
                BeforeSource = a.BeforeSource,
                AfterSource = a.AfterSource,
            });
            state.P2Succeeded++; state.Succeeded++;
        }
        foreach (var s in bridgeResult.Skipped)
        {
            bool alreadyDone = s.Reason.Contains("already has CancellationToken");
            bool requiresManualReview = s.Reason.Contains("NeedsManualReview")
                || s.Reason.Contains("event handler");
            var bridgeDiags = s.Diagnostics.Count > 0 ? s.Diagnostics : null;
            items.Add(new OperationItemRecord
            {
                FilePath = s.FilePath,
                MethodName = s.MethodName,
                Outcome = alreadyDone ? ItemRecordOutcome.Skipped
                        : requiresManualReview ? ItemRecordOutcome.NeedsManualReview
                        : ItemRecordOutcome.Failed,
                Reason = $"phase:bridge - {s.Reason}",
                CompilerDiagnostics = bridgeDiags,
                // AfterSource stays null: a skipped method wrote nothing (AttemptedSource is text that never reached disk).
            });
            if (alreadyDone || requiresManualReview)
            {
                state.P2Skipped++; state.Skipped++;
            }
            else
            {
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail
                    {
                        FilePath = s.FilePath,
                        MethodName = s.MethodName,
                        Reason = s.Reason,
                        Outcome = ItemRecordOutcome.Failed,
                        CompilerDiagnostics = bridgeDiags,
                    });
                }
                state.P2Failed++; state.Failed++;
            }
        }
        if (bridgeResult.RemainingCandidates > 0)
        {
            state.P2Skipped += bridgeResult.RemainingCandidates;
            state.Skipped += bridgeResult.RemainingCandidates;
        }

        state.CheckIterations(bridgeResult.Applied.Count + bridgeResult.Skipped.Count, input.MaxIterations);
        if (state.InnerToken.IsCancellationRequested)
        {
            state.MarkStoppedEarly("maxRuntimeSeconds exceeded after bridge phase");
        }

        return bridgeResult;
    }

    // ── Phase 3: Uplift ─────────────────────────────────────────────────────
    // Uplift targets come from three sources:
    //   1. Methods applied (body-rewritten) this bridge run.
    //   2. Methods with stale AsyncBridgeCandidate flags (already had CT, body correct).
    //   3. ALL [Obsolete("AsyncifyTool-bridge: ...")] wrappers in the project -> covers methods
    //      bridged in prior runs whose flags were stripped and are invisible to the current
    //      batch's scope. The idempotency guard in RunUpliftBatch makes this a no-op for
    //      callers already converted.
    // Returns true if the run should stop early.
    private async Task<bool> RunUpliftPhaseAsync(
        AsyncifyInput input, AsyncifyRunState state, BridgeBatchResult bridgeResult, IProgress<EngineProgress>? progress)
    {
        var items = state.Items;
        var failures = state.Failures;

        var alreadyBridgedSkipped = bridgeResult.Skipped
            .Where(s => s.Reason.Contains("already has CancellationToken", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var allBridgeWrappers = await _asyncBatchEngine.FindAllBridgeWrapperMethodsAsync(
            input.ProjectName, progress);

        var upliftTargets = bridgeResult.Applied
            .Where(a => input.Exclusions?.Contains(a.MethodName) != true)
            .Select(a => new UpliftBatchMultiTarget
            {
                BridgedMethodName = a.MethodName,
                ProjectName = input.ProjectName,
            })
            .Concat(alreadyBridgedSkipped
                .Where(s => input.Exclusions?.Contains(s.MethodName) != true)
                .Select(s => new UpliftBatchMultiTarget
                {
                    BridgedMethodName = s.MethodName,
                    ProjectName = input.ProjectName,
                }))
            .Concat(allBridgeWrappers
                .Where(m => input.Exclusions?.Contains(m) != true)
                .Select(m => new UpliftBatchMultiTarget
                {
                    BridgedMethodName = m,
                    ProjectName = input.ProjectName,
                }))
            .DistinctBy(t => t.BridgedMethodName)
            .ToList();

        if (upliftTargets.Count > 0)
        {
            var upliftResult = await _asyncBatchEngine.RunUpliftBatchMultiAsync(
                    new UpliftBatchMultiInput
                    {
                        Targets = upliftTargets,
                        MaxCallersPerMethod = input.MaxCallersPerMethod,
                        DryRun = input.DryRun,
                        PropagateCancellationTokens = input.PropagateCancellationTokens,
                    },
                    progress: progress, cancellationToken: state.InnerToken);

            foreach (var pm in upliftResult.PerMethod)
            {
                foreach (var u in pm.Result.Uplifted)
                {
                    items.Add(new OperationItemRecord
                    {
                        FilePath = u.FilePath,
                        MethodName = u.CallerMethod,
                        Outcome = ItemRecordOutcome.Succeeded,
                        Reason = "phase:uplift",
                        BeforeSource = u.BeforeSource,
                        AfterSource = u.AfterSource,
                    });
                    state.P3Succeeded++; state.Succeeded++;
                }
                foreach (var s in pm.Result.Skipped)
                {
                    var upliftDiags = s.Diagnostics.Count > 0 ? s.Diagnostics : null;
                    // NeedsManualReview = non-method caller (constructor, accessor, lambda).
                    // Idempotent skips (no diagnostics, not NMR) = already transformed in a prior run.
                    // Compiler-error skips (have diagnostics) = failures.
                    var upliftOutcome = s.NeedsManualReview ? ItemRecordOutcome.NeedsManualReview
                        : (upliftDiags == null ? ItemRecordOutcome.Skipped : ItemRecordOutcome.Failed);
                    items.Add(new OperationItemRecord
                    {
                        FilePath = s.FilePath,
                        MethodName = s.CallerMethod,
                        Outcome = upliftOutcome,
                        Reason = $"phase:uplift - {s.Reason}",
                        CompilerDiagnostics = upliftDiags,
                        // AfterSource stays null: a skipped caller wrote nothing (AttemptedSource is text that never reached disk).
                    });
                    if (upliftOutcome == ItemRecordOutcome.Failed)
                    {
                        if (failures.Count < 10)
                        {
                            failures.Add(new FailureDetail
                            {
                                FilePath = s.FilePath,
                                MethodName = s.CallerMethod,
                                Reason = s.Reason,
                                Outcome = ItemRecordOutcome.Failed,
                                CompilerDiagnostics = upliftDiags,
                            });
                        }
                        state.P3Failed++; state.Failed++;
                    }
                    else
                    {
                        state.P3Skipped++; state.Skipped++;
                    }
                }
            }

            state.CheckIterations(upliftResult.TotalUplifted + upliftResult.TotalSkipped, input.MaxIterations);
            if (state.InnerToken.IsCancellationRequested)
            {
                state.MarkStoppedEarly("maxRuntimeSeconds exceeded after uplift phase");
                return true;
            }
        }

        return false;
    }

    // ── Phase 3a: Bridge HandlerToAsyncCandidate extracted methods ─────────────
    // Extracted event-handler bodies that have been flagged HandlerToAsyncCandidate need the same
    // bridge conversion as AsyncBridgeCandidate -> but they weren't discovered in Phase 1 (which
    // only flags AsyncBridgeCandidate). After bridging, their event-handler callers typically
    // become AsyncHandlerCandidate and are picked up by Phase 3b below. Returns true if the run
    // should stop early.
    private async Task<bool> RunHandlerToAsyncBridgePhaseAsync(
        AsyncifyInput input, AsyncifyRunState state, IProgress<EngineProgress>? progress)
    {
        var items = state.Items;
        var failures = state.Failures;

        List<MigrationCandidateFinding> handlerToAsyncCandidates;
        try
        {
            handlerToAsyncCandidates = await _asyncOptimizationEngine.FindMigrationCandidatesAsync(
                filePath: null, projectName: input.ProjectName, pattern: "HandlerToAsyncCandidate",
                cancellationToken: state.InnerToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AsyncifyCore Phase 3a: HandlerToAsyncCandidate discovery failed - skipping");
            handlerToAsyncCandidates = new List<MigrationCandidateFinding>();
        }

        var handlerToAsyncTargets = handlerToAsyncCandidates
            .Where(h => input.Exclusions?.Contains(h.MethodName) != true)
            .ToList();

        foreach (var candidate in handlerToAsyncTargets)
        {
            state.CheckIterations(1, input.MaxIterations);
            if (state.InnerToken.IsCancellationRequested)
            {
                state.MarkStoppedEarly("maxRuntimeSeconds exceeded during handler-to-async phase");
                return true;
            }

            if (input.DryRun)
            {
                items.Add(new OperationItemRecord
                {
                    FilePath = candidate.FilePath,
                    MethodName = candidate.MethodName,
                    Outcome = ItemRecordOutcome.Skipped,
                    Reason = "dry_run phase:handler_to_async",
                });
                state.P3aSucceeded++; state.Succeeded++;
                continue;
            }

            try
            {
                var convertResult = await _asyncOptimizationEngine.ConvertToAsyncBridgeAsync(
                    candidate.FilePath, candidate.MethodName, progress: progress, cancellationToken: state.InnerToken);
                var updatedSource = convertResult.UpdatedText;

                if (input.PropagateCancellationTokens)
                {
                    var asyncMethod = candidate.MethodName + "Async";
                    var (propagatedSource, _) = await _asyncOptimizationEngine.PropagateCancellationTokenInSourceAsync(updatedSource, candidate.FilePath, asyncMethod, progress, state.InnerToken);
                    updatedSource = propagatedSource;
                }

                var applyResult3a = await _workspaceManager.ApplyProposedChangesAsync(
                    new DocumentChangeSet { { candidate.FilePath, updatedSource } },
                    validateChanges: true, cancellationToken: state.InnerToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                if (applyResult3a.IsError)
                {
                    if (applyResult3a.RefusalCode != null || applyResult3a.ValidationResult == null)
                    {
                        throw new InvalidOperationException($"Write refused: {applyResult3a.Summary}");
                    }
                    var diagMsg = string.Join("; ", applyResult3a.ValidationResult.Diagnostics.Take(3).Select(d => $"[{d.Id}] {d.Message}"));
                    throw new InvalidOperationException($"Validation: {applyResult3a.ValidationResult.Diagnostics.Count} error(s) - {diagMsg}");
                }
                state.HandlerBridgedFiles.Add(candidate.FilePath);

                items.Add(new OperationItemRecord
                {
                    FilePath = candidate.FilePath,
                    MethodName = candidate.MethodName,
                    Outcome = ItemRecordOutcome.Succeeded,
                    Reason = "phase:handler_to_async",
                });
                state.P3aSucceeded++; state.Succeeded++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "AsyncifyCore Phase 3a: bridge conversion failed for '{Method}'", candidate.MethodName);
                items.Add(new OperationItemRecord
                {
                    FilePath = candidate.FilePath,
                    MethodName = candidate.MethodName,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = ex.Message,
                });
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail
                    {
                        FilePath = candidate.FilePath,
                        MethodName = candidate.MethodName,
                        Reason = ex.Message,
                        Outcome = ItemRecordOutcome.Failed,
                    });
                }
                state.P3aFailed++; state.Failed++;
            }
        }

        return false;
    }

    // Returns a note when a cleanup ApplyProposedChangesAsync write was refused, else null.
    private static string? CleanupFailureNote(ApplyChangesResult result) => result.IsError ? "cleanup write refused: " + result.Summary : null;

    // ── Phase 3b: Convert AsyncHandlerCandidate event handlers in-place ────────
    // Event handlers flagged as AsyncHandlerCandidate call obsolete bridge wrappers but cannot be
    // uplifted via the standard caller-bridge path (fixed delegate signatures). Convert each
    // in-place: add async modifier, replace bridge call with await asyncCall(). Returns true if
    // the run should stop early.
    private async Task<bool> RunHandlerConvertPhaseAsync(AsyncifyInput input, AsyncifyRunState state)
    {
        var items = state.Items;
        var failures = state.Failures;

        List<MigrationCandidateFinding> handlerCandidates;
        try
        {
            handlerCandidates = await _asyncOptimizationEngine.FindMigrationCandidatesAsync(
                filePath: null, projectName: input.ProjectName, pattern: "AsyncHandlerCandidate",
                cancellationToken: state.InnerToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AsyncifyCore Phase 3b: candidate discovery failed - skipping handler phase");
            handlerCandidates = new List<MigrationCandidateFinding>();
        }

        var handlerTargets = handlerCandidates
            .Where(h => input.Exclusions?.Contains(h.MethodName) != true)
            .ToList();

        foreach (var handler in handlerTargets)
        {
            state.CheckIterations(1, input.MaxIterations);
            if (state.InnerToken.IsCancellationRequested)
            {
                state.MarkStoppedEarly("maxRuntimeSeconds exceeded during handler phase");
                return true;
            }

            if (input.DryRun)
            {
                items.Add(new OperationItemRecord
                {
                    FilePath = handler.FilePath,
                    MethodName = handler.MethodName,
                    Outcome = ItemRecordOutcome.Skipped,
                    Reason = "dry_run phase:handler",
                });
                state.P3bSucceeded++; state.Succeeded++;
                continue;
            }

            string? cleanupNote = null;
            try
            {
                var handlerResult = await _asyncOptimizationEngine
                    .ConvertEventHandlerCallerToAsyncVoidAsync(
                        handler.FilePath, handler.MethodName, cancellationToken: state.InnerToken);

                var applyResult3b = await _workspaceManager.ApplyProposedChangesAsync(
                    new DocumentChangeSet { { handler.FilePath, handlerResult.UpdatedText } },
                    validateChanges: true, cancellationToken: state.InnerToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                if (applyResult3b.IsError)
                {
                    if (applyResult3b.RefusalCode != null || applyResult3b.ValidationResult == null)
                    {
                        throw new InvalidOperationException($"Write refused: {applyResult3b.Summary}");
                    }
                    var diagMsg = string.Join("; ", applyResult3b.ValidationResult.Diagnostics.Take(3).Select(d => $"[{d.Id}] {d.Message}"));
                    throw new InvalidOperationException($"Validation: {applyResult3b.ValidationResult.Diagnostics.Count} error(s) - {diagMsg}");
                }
                state.HandlerConvertedFiles.Add(handler.FilePath);

                items.Add(new OperationItemRecord
                {
                    FilePath = handler.FilePath,
                    MethodName = handler.MethodName,
                    Outcome = ItemRecordOutcome.Succeeded,
                    Reason = "phase:handler",
                });
                state.P3bSucceeded++; state.Succeeded++;
            }
            catch (Exception ex) when (ex is AsyncBridgePreconditionException { Kind: AsyncBridgePreconditionKind.AlreadyAsync })
            {
                // Already converted in a prior run -> flag is genuinely stale. Strip only.
                _logger.LogInformation(
                    "AsyncifyCore Phase 3b: '{Method}' already async - stripping stale flag", handler.MethodName);
                try
                {
                    var removeResult = await _asyncOptimizationEngine.RemoveMigrationCandidatesAsync(
                        filePath: handler.FilePath.Absolute,
                        pattern: "AsyncHandlerCandidate",
                        cancellationToken: state.InnerToken);
                    if (removeResult.Changes.Count > 0)
                    {
                        var cleanupApply1 = await _workspaceManager.ApplyProposedChangesAsync(removeResult.Changes, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                        cleanupNote ??= CleanupFailureNote(cleanupApply1);
                    }
                }
                catch (Exception removeEx)
                {
                    _logger.LogWarning(removeEx,
                        "Could not strip stale flag for '{Method}'", handler.MethodName);
                }
                items.Add(new OperationItemRecord
                {
                    FilePath = handler.FilePath,
                    MethodName = handler.MethodName,
                    Outcome = ItemRecordOutcome.Skipped,
                    Reason = "stale-flag: already async - stripped" + (cleanupNote is null ? "" : " (" + cleanupNote + ")"),
                });
                state.P3bSkipped++; state.Skipped++;
            }
            catch (Exception ex) when (ex is AsyncBridgePreconditionException { Kind: AsyncBridgePreconditionKind.NoBridgeCalls })
            {
                // Scored by heuristic (blocking-calls) but has no bridge wrappers to replace.
                // Strip AsyncHandlerCandidate and add NeedsManualReview so Phase 1 does not
                // re-flag on subsequent runs -> this method requires manual async conversion.
                _logger.LogInformation(
                    "AsyncifyCore Phase 3b: '{Method}' has no bridge calls - flagging NeedsManualReview", handler.MethodName);
                try
                {
                    var removeResult = await _asyncOptimizationEngine.RemoveMigrationCandidatesAsync(
                        filePath: handler.FilePath.Absolute,
                        pattern: "AsyncHandlerCandidate",
                        cancellationToken: state.InnerToken);
                    if (removeResult.Changes.Count > 0)
                    {
                        var cleanupApply2 = await _workspaceManager.ApplyProposedChangesAsync(removeResult.Changes, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                        cleanupNote ??= CleanupFailureNote(cleanupApply2);
                    }

                    var neeReviewResult = await _asyncOptimizationEngine.FlagMigrationCandidateAsync(
                        handler.FilePath, handler.MethodName, "NeedsManualReview",
                        score: 0,
                        reason: "Handler has blocking calls but no Asyncify-bridge wrappers - manual async conversion required",
                        cancellationToken: state.InnerToken);
                    var cleanupApply3 = await _workspaceManager.ApplyProposedChangesAsync(neeReviewResult.Changes, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                    cleanupNote ??= CleanupFailureNote(cleanupApply3);
                }
                catch (Exception removeEx)
                {
                    _logger.LogWarning(removeEx,
                        "Could not update flags for '{Method}'", handler.MethodName);
                }
                items.Add(new OperationItemRecord
                {
                    FilePath = handler.FilePath,
                    MethodName = handler.MethodName,
                    Outcome = ItemRecordOutcome.Skipped,
                    Reason = "stale-flag: no bridge calls - flagged NeedsManualReview" + (cleanupNote is null ? "" : " (" + cleanupNote + ")"),
                });
                state.P3bSkipped++; state.Skipped++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "AsyncifyCore Phase 3b: handler conversion failed for '{Method}'", handler.MethodName);

                try
                {
                    // Remove AsyncHandlerCandidate first so it doesn't stack with NeedsManualReview.
                    var removeResult = await _asyncOptimizationEngine.RemoveMigrationCandidatesAsync(
                        filePath: handler.FilePath.Absolute,
                        pattern: "AsyncHandlerCandidate",
                        cancellationToken: state.InnerToken);
                    if (removeResult.Changes.Count > 0)
                    {
                        var cleanupApply4 = await _workspaceManager.ApplyProposedChangesAsync(removeResult.Changes, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                        cleanupNote ??= CleanupFailureNote(cleanupApply4);
                    }

                    var flagResult = await _asyncOptimizationEngine.FlagMigrationCandidateAsync(
                        handler.FilePath, handler.MethodName, "NeedsManualReview",
                        score: 0,
                        reason: $"Handler in-place: {ex.Message}",
                        cancellationToken: state.InnerToken);
                    var cleanupApply5 = await _workspaceManager.ApplyProposedChangesAsync(flagResult.Changes, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                    cleanupNote ??= CleanupFailureNote(cleanupApply5);
                }
                catch (Exception flagEx)
                {
                    _logger.LogWarning(flagEx,
                        "Could not flag handler '{Method}' as NeedsManualReview", handler.MethodName);
                }

                items.Add(new OperationItemRecord
                {
                    FilePath = handler.FilePath,
                    MethodName = handler.MethodName,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = ex.Message + (cleanupNote is null ? "" : " (" + cleanupNote + ")"),
                });
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail
                    {
                        FilePath = handler.FilePath.Absolute,
                        MethodName = handler.MethodName,
                        Reason = ex.Message + (cleanupNote is null ? "" : " (" + cleanupNote + ")"),
                        Outcome = ItemRecordOutcome.Failed,
                    });
                }
                state.P3bFailed++; state.Failed++;
            }
        }

        return false;
    }

    // ── Phase 4: Propagate CT ───────────────────────────────────────────────
    private async Task RunPropagateCtPhaseAsync(
        AsyncifyInput input, AsyncifyRunState state, BridgeBatchResult bridgeResult, IProgress<EngineProgress>? progress)
    {
        if (!input.PropagateCancellationTokens || input.DryRun)
        {
            return;
        }

        var bridgedFiles = bridgeResult.Applied
            .Select(a => a.FilePath)
            .Concat(state.HandlerConvertedFiles)
            .Concat(state.HandlerBridgedFiles)
            .Distinct()
            .ToList();

        if (bridgedFiles.Count == 0)
        {
            return;
        }

        var ctResult = await _asyncBatchEngine.PropagateCancellationTokenBatchAsync(
            new PropagateCtBatchInput
            {
                Targets = bridgedFiles.Select(fp => new PropagateCtFileTarget
                {
                    FilePath = fp,
                    MethodNames = null
                }).ToList(),
                DryRun = false,
                MaxFiles = bridgedFiles.Count,
                FlagFailures = false,
            },
            progress: progress, cancellationToken: state.InnerToken);

        foreach (var a in ctResult.Applied)
        {
            state.Items.Add(new OperationItemRecord
            {
                FilePath = a.FilePath,
                Outcome = ItemRecordOutcome.Succeeded,
                Reason = $"phase:propagate_ct - {a.TotalForwarded} call sites forwarded",
            });
            state.P4Succeeded++; state.Succeeded++;
        }
        foreach (var f in ctResult.Failed)
        {
            state.Items.Add(new OperationItemRecord
            {
                FilePath = f.FilePath,
                Outcome = ItemRecordOutcome.Failed,
                Reason = $"phase:propagate_ct - {f.Reason}",
                CompilerDiagnostics = f.Diagnostics.Count > 0 ? f.Diagnostics : null,
            });
            state.P4Failed++; state.Failed++;
        }
    }

    // Builds the final BatchResultSummary from accumulated run state: writes the operation blob,
    // derives the human-readable Directive (which zero-result reason applies, if any), and
    // assembles the per-phase breakdown. Split out of AsyncifyCore so the phase-orchestration and
    // summary-assembly concerns don't share one body.
    private async Task<BatchResultSummary> BuildAsyncifySummaryAsync(
        AsyncifyInput input, string changeId, AsyncifyRunState state)
    {
        _workspaceManager.RecordBatchOutcome(state.Succeeded, state.Failed, rolledBack: 0, skipped: state.Skipped);

        var blobName2 = await OperationBlobWriter.WriteBatchBlobOrTripAsync(
            _workspaceManager, "asyncify", changeId, state.Items, _workspaceManager.GetSolutionRoot(), _logger);
        var status2 = _workspaceManager.GetBreakerStatus();

        string directive;
        if (state.StoppedEarly)
        {
            directive = $"stopped_early - {state.StopReason}. Phases completed are in blob: {blobName2}.";
        }
        else if (state.Succeeded == 0 && !status2.Open && !state.StoppedEarly
                 && state.BridgeStopReason == "no_candidates" && !state.BridgeMinScore.HasValue)
        {
            if (state.FlagPhaseScanned > 0 && state.FlagPhaseNewFlags == 0)
            {
                directive = $"Phase 1 (flag) scanned {state.FlagPhaseScanned} methods but none qualified for async bridging " +
                            $"— all scored below minScore={input.MinScore} or were already marked for manual review. " +
                            $"Re-run {ToolCallHint.Call("Asyncify")} with a lower minScore (e.g., minScore=25), or run " +
                            $"{ToolCallHint.Call("ScanAsyncMigrationCandidates", ("scope", "project"), ("minScore", "25"))} first to review the candidate pool.";
            }
            else
            {
                directive = "No [MigrationCandidate] attributes found in the solution. " +
                            $"Run {ToolCallHint.Call("ScanAsyncMigrationCandidates", ("scope", "project"), ("minScore", DefaultMinScore.ToString()))} first to identify " +
                            $"and tag async migration candidates, then re-run {ToolCallHint.Call("Asyncify")}.";
            }
        }
        else if (state.Succeeded == 0 && !status2.Open && !state.StoppedEarly && state.BridgeMinScore.HasValue)
        {
            directive = $"No candidates scored at or above scoreThreshold={input.ScoreThreshold}; " +
                        $"the highest-scoring candidate found has score={state.BridgeMinScore.Value}. " +
                        $"Re-run with scoreThreshold={state.BridgeMinScore.Value} (or lower) to include it.";
        }
        else if (state.Succeeded == 0 && !status2.Open && !state.StoppedEarly
                 && state.BridgeStopReason == "batch_complete" && state.BridgeSkippedCount > 0)
        {
            if (state.BridgeBodyRewriteFailures > 0)
            {
                directive = $"{state.BridgeBodyRewriteFailures} candidate(s) required manual review - " +
                            $"the async body rewrite produced compiler errors after replacing sync bridge calls with async equivalents. " +
                            $"Call {ToolCallHint.Call("GetOperationDetail", ("changeId", changeId), ("filter", "manual_review"))} to see per-method compiler diagnostics.";
            }
            else
            {
                directive = $"{state.BridgeStaleFlagSkips} candidate(s) skipped - async overloads already exist with CancellationToken " +
                            $"(stale [AsyncBridgeCandidate] flags from a prior Asyncify run). " +
                            $"Run {ToolCallHint.Call("ScanAsyncMigrationCandidates")} to refresh the candidate list, or " +
                            $"call {ToolCallHint.Call("GetOperationDetail", ("changeId", changeId), ("filter", "skipped"))} to inspect skip reasons."; // hint-ok: prose about a prior run, not a call
            }
        }
        else
        {
            var stopDesc = state.BridgeStopReason switch
            {
                "batch_complete" => "All eligible candidates were processed in this run.",
                "budget_exhausted" => $"Stopped after maxMethods={input.MaxMethods} limit - {state.BridgeRemainingCandidates} eligible candidate(s) remain; re-run to continue.",
                "dry_run" => "Dry run complete - no files were written to disk.",
                _ when state.BridgeStopReason.Length > 0 => $"Bridge phase ended: {state.BridgeStopReason}.",
                _ => string.Empty,
            };
            var writeNote = WriteStatusNote(input.DryRun, state.Succeeded);
            directive = stopDesc.Length > 0
                ? $"{writeNote}{stopDesc} {status2.Directive}".TrimEnd()
                : $"{writeNote}{status2.Directive}".TrimEnd();
        }

        var summary = new BatchResultSummary
        {
            ChangeId = changeId,
            BlobName = blobName2,
            Succeeded = state.Succeeded,
            Failed = state.Failed,
            Skipped = state.Skipped,
            RolledBack = 0,
            Attempted = state.Succeeded + state.Failed + state.Skipped,
            Failures = state.Failures,
            FailuresTruncated = state.Failed > 10,
            FailuresByReason = state.Failed > 10 ? state.Failures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count()) : null,
            Severity = status2.Severity,
            Directive = directive,
            DirectiveKind = BatchResultSummary.DeriveDirectiveKind(state.Succeeded, state.Failed, state.Skipped),
            BreakerOpen = status2.Open,
            MinCandidateScore = state.BridgeMinScore,
            Suggestions = AsyncMigrationDiagnostic.Analyse(state.Succeeded, state.Failed, changeId, state.Items),
            PhaseBreakdown = new AsyncifyPhaseBreakdown
            {
                HandlerExtract = new AsyncifyPhaseCount { Succeeded = state.P0Succeeded, Failed = state.P0Failed },
                Flag = new AsyncifyPhaseCount { Succeeded = state.P1Succeeded, Failed = state.P1Failed, Skipped = state.P1Skipped },
                Bridge = new AsyncifyPhaseCount { Succeeded = state.P2Succeeded, Failed = state.P2Failed, Skipped = state.P2Skipped },
                Uplift = new AsyncifyPhaseCount { Succeeded = state.P3Succeeded, Failed = state.P3Failed, Skipped = state.P3Skipped },
                HandlerToAsync = new AsyncifyPhaseCount { Succeeded = state.P3aSucceeded, Failed = state.P3aFailed },
                Handler = new AsyncifyPhaseCount { Succeeded = state.P3bSucceeded, Failed = state.P3bFailed, Skipped = state.P3bSkipped },
                PropagateCt = new AsyncifyPhaseCount { Succeeded = state.P4Succeeded, Failed = state.P4Failed },
            },
        };

        await _ledger.SaveAsync();
        return summary;
    }

    private async Task<BatchResultSummary> HandlerToAsyncCore(
        string? projectName,
        bool dryRun,
        int maxItems,
        bool propagateCancellationTokens,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var halt = _workspaceManager.CheckBreaker();
        if (halt != null)
        {
            return halt;
        }

        List<MigrationCandidateFinding> candidates;
        try
        {
            candidates = await _asyncOptimizationEngine.FindMigrationCandidatesAsync(
                filePath: null, projectName: projectName, pattern: "HandlerToAsyncCandidate",
                cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not ToolException)
        {
            _logger.LogError(ex, "EventHandlersToAsync discovery unexpected exception");
            throw;
        }

        int overLimit = Math.Max(0, candidates.Count - maxItems);
        var toProcess = candidates.Take(maxItems).ToList();

        int succeeded = 0;
        int failed = 0;
        int processed = 0;
        var items = new List<OperationItemRecord>();
        var failures = new List<FailureDetail>();

        foreach (var candidate in toProcess)
        {
            if (processed >= maxItems)
            {
                break;
            }

            processed++;
            var methodName = candidate.MethodName;
            var filePath = candidate.FilePath;

            if (dryRun)
            {
                items.Add(new OperationItemRecord
                {
                    FilePath = filePath,
                    MethodName = methodName,
                    Outcome = ItemRecordOutcome.Skipped,
                    Reason = "dry_run",
                });
                succeeded++;
                continue;
            }

            try
            {
                var convertResult = await _asyncOptimizationEngine.ConvertToAsyncBridgeAsync(
                    filePath, methodName, progress: progress, cancellationToken: cancellationToken);
                var updatedSource = convertResult.UpdatedText;

                if (propagateCancellationTokens)
                {
                    var asyncMethod = methodName + "Async";
                    var (propagatedSource, _) = await _asyncOptimizationEngine.PropagateCancellationTokenInSourceAsync(updatedSource, filePath, asyncMethod, progress, cancellationToken);
                    updatedSource = propagatedSource;
                }

                var handlerToAsyncValidation = await _validationEngine.ValidateChangesAsync(
                    new DocumentChangeSet { { filePath, updatedSource } },
                    cancellationToken: cancellationToken);
                if (handlerToAsyncValidation.IsError)
                {
                    var diagMsg = string.Join("; ", handlerToAsyncValidation.Diagnostics.Take(3).Select(d => $"[{d.Id}] {d.Message}"));
                    throw new InvalidOperationException($"Validation: {handlerToAsyncValidation.Diagnostics.Count} error(s) - {diagMsg}");
                }

                var applyResult = await _workspaceManager.ApplyProposedChangesAsync(
                    new DocumentChangeSet { { filePath, updatedSource } }, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
            var refusedReason = DescribeRefusedApply(applyResult);
                if (refusedReason != null)
                {
                    items.Add(new OperationItemRecord { FilePath = filePath, MethodName = methodName, Outcome = ItemRecordOutcome.Failed, Reason = refusedReason });
                    if (failures.Count < 10)
                    {
                        failures.Add(new FailureDetail { FilePath = filePath, MethodName = methodName, Reason = refusedReason, Outcome = ItemRecordOutcome.Failed });
                    }
                    failed++;
                    _logger.LogWarning("HandlerToAsync: {File} in {Method} refused: {Reason}", filePath, methodName, refusedReason);
                    continue;
                }

                string? beforeSource = null;
                _ = applyResult.PreImages?.TryGetValue(filePath, out beforeSource);

                items.Add(new OperationItemRecord
                {
                    FilePath = filePath,
                    MethodName = methodName,
                    Outcome = ItemRecordOutcome.Succeeded,
                    BeforeSource = beforeSource,
                    AfterSource = applyResult.WrittenTextFor(filePath),
                });
                succeeded++;
            }
            catch (Exception ex)
            {
                var reason = ex.Message;
                items.Add(new OperationItemRecord
                {
                    FilePath = filePath,
                    MethodName = methodName,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = reason,
                });
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail
                    {
                        FilePath = filePath,
                        MethodName = methodName,
                        Reason = reason,
                        Outcome = ItemRecordOutcome.Failed,
                    });
                }
                failed++;
                _logger.LogWarning(
                    "EventHandlersToAsync: {Method} in {File} failed: {Reason}",
                    methodName, filePath, reason);
            }
        }

        _workspaceManager.RecordBatchOutcome(succeeded, failed, rolledBack: 0, skipped: overLimit);

        var changeId = Guid.NewGuid().ToString("N")[..8];
        var blobName = await OperationBlobWriter.WriteBatchBlobOrTripAsync(
            _workspaceManager, "event_handlers_to_async", changeId, items, _workspaceManager.GetSolutionRoot(), _logger, cancellationToken: cancellationToken);
        var status = _workspaceManager.GetBreakerStatus();

        return new BatchResultSummary
        {
            ChangeId = changeId,
            BlobName = blobName,
            Succeeded = succeeded,
            Failed = failed,
            Skipped = overLimit,
            RolledBack = 0,
            Attempted = succeeded + failed + overLimit,
            Failures = failures,
            FailuresTruncated = failed > 10,
            FailuresByReason = failed > 10 ? failures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count()) : null,
            Severity = status.Severity,
            Directive = WriteStatusNote(dryRun, succeeded) + status.Directive,
            DirectiveKind = BatchResultSummary.DeriveDirectiveKind(succeeded, failed, overLimit),
            BreakerOpen = status.Open,
        };
    }

    private async Task<BatchResultSummary> HandlerExtractCore(
        List<HandlerExtractTarget> targets,
        bool dryRun,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var halt = _workspaceManager.CheckBreaker();
        if (halt != null)
        {
            return halt;
        }

        int succeeded = 0;
        int failed = 0;
        var items = new List<OperationItemRecord>();
        var failures = new List<FailureDetail>();

        foreach (var target in targets)
        {
            if (string.IsNullOrWhiteSpace(target.NewMethodName))
            {
                var reason = $"NewMethodName is required for {ToolCallHint.Call("ExtractEventHandlers")} (file: {target.FilePath})";
                items.Add(new OperationItemRecord
                {
                    FilePath = target.FilePath,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = reason,
                });
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail
                    {
                        FilePath = target.FilePath,
                        MethodName = target.NewMethodName,
                        Reason = reason,
                        Outcome = ItemRecordOutcome.Failed,
                    });
                }
                failed++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(target.ContextSnippet) && !target.ExtractEntireBody)
            {
                var reason = $"ContextSnippet is required for {ToolCallHint.Call("ExtractEventHandlers")} (file: {target.FilePath})";
                items.Add(new OperationItemRecord
                {
                    FilePath = target.FilePath,
                    MethodName = target.NewMethodName,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = reason,
                });
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail
                    {
                        FilePath = target.FilePath,
                        MethodName = target.NewMethodName,
                        Reason = reason,
                        Outcome = ItemRecordOutcome.Failed,
                    });
                }
                failed++;
                continue;
            }

            MsAugmentResult extractResult;
            try
            {
                extractResult = await _msToolAugmentEngine.ExtractMethodSafeAsync(
                    target.FilePath,
                    target.NewMethodName,
                    target.ContextSnippet,
                    target.LineBefore,
                    target.LineAfter,
                    target.ExtractEntireBody,
                    cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                var reason = $"{ex.GetType().Name}: {ex.Message}";
                items.Add(new OperationItemRecord
                {
                    FilePath = target.FilePath,
                    MethodName = target.NewMethodName,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = reason,
                });
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail
                    {
                        FilePath = target.FilePath,
                        MethodName = target.NewMethodName,
                        Reason = reason,
                        Outcome = ItemRecordOutcome.Failed,
                    });
                }
                failed++;
                _logger.LogWarning(
                    "ExtractEventHandlers: {Method} in {File} threw: {Reason}",
                    target.NewMethodName, target.FilePath, reason); // hint-ok: logger-only text
                continue;
            }

            if (extractResult.IsError)
            {
                var reason = extractResult.Error ?? "ExtractConstantSafeAsync returned failure with no message";
                items.Add(new OperationItemRecord
                {
                    FilePath = target.FilePath,
                    MethodName = target.NewMethodName,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = reason,
                });
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail
                    {
                        FilePath = target.FilePath,
                        MethodName = target.NewMethodName,
                        Reason = reason,
                        Outcome = ItemRecordOutcome.Failed,
                    });
                }
                failed++;
                _logger.LogWarning(
                    "ExtractEventHandlers: {Method} in {File} failed: {Reason}",
                    target.NewMethodName, target.FilePath, reason); // hint-ok: logger-only text
                continue;
            }

            if (dryRun)
            {
                items.Add(new OperationItemRecord
                {
                    FilePath = target.FilePath,
                    MethodName = target.NewMethodName,
                    Outcome = ItemRecordOutcome.Skipped,
                    Reason = "dry_run",
                });
                succeeded++;
                continue;
            }

            try
            {
                var updatedContent = extractResult.UpdatedContent!;
                var applyResult = await _workspaceManager.ApplyProposedChangesAsync(
                    new DocumentChangeSet { { target.FilePath, updatedContent } }, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                var refusedReason = DescribeRefusedApply(applyResult);
                if (refusedReason != null)
                {
                    items.Add(new OperationItemRecord { FilePath = target.FilePath, MethodName = target.NewMethodName, Outcome = ItemRecordOutcome.Failed, Reason = refusedReason });
                    if (failures.Count < 10)
                    {
                        failures.Add(new FailureDetail { FilePath = target.FilePath, MethodName = target.NewMethodName, Reason = refusedReason, Outcome = ItemRecordOutcome.Failed });
                    }
                    failed++;
                    _logger.LogWarning("HandlerExtract: {File} in {Method} refused: {Reason}", target.FilePath, target.NewMethodName, refusedReason);
                    continue;
                }

                string? beforeSource = null;
                _ = applyResult.PreImages?.TryGetValue(target.FilePath, out beforeSource);

                items.Add(new OperationItemRecord
                {
                    FilePath = target.FilePath,
                    MethodName = target.NewMethodName,
                    Outcome = ItemRecordOutcome.Succeeded,
                    BeforeSource = beforeSource,
                    AfterSource = applyResult.WrittenTextFor(target.FilePath),
                });
                succeeded++;
            }
            catch (Exception ex)
            {
                var reason = ToolErrorMapper.ToErrorMessage(ex, _workspaceManager, "ExtractEventHandlers apply");
                items.Add(new OperationItemRecord
                {
                    FilePath = target.FilePath,
                    MethodName = target.NewMethodName,
                    Outcome = ItemRecordOutcome.Failed,
                    Reason = reason,
                });
                if (failures.Count < 10)
                {
                    failures.Add(new FailureDetail
                    {
                        FilePath = target.FilePath,
                        MethodName = target.NewMethodName,
                        Reason = reason,
                        Outcome = ItemRecordOutcome.Failed,
                    });
                }
                failed++;
                _logger.LogWarning(
                    "ExtractEventHandlers: apply changes for {Method} in {File} failed: {Reason}",
                    target.NewMethodName, target.FilePath, reason); // hint-ok: logger-only text
            }
        }

        _workspaceManager.RecordBatchOutcome(succeeded, failed, rolledBack: 0, skipped: 0);

        var changeId = Guid.NewGuid().ToString("N")[..8];
        var blobName = await OperationBlobWriter.WriteBatchBlobOrTripAsync(
            _workspaceManager, "extract_event_handlers", changeId, items, _workspaceManager.GetSolutionRoot(), _logger, cancellationToken: cancellationToken);
        var status = _workspaceManager.GetBreakerStatus();

        return new BatchResultSummary
        {
            ChangeId = changeId,
            BlobName = blobName,
            Succeeded = succeeded,
            Failed = failed,
            Skipped = 0,
            RolledBack = 0,
            Attempted = succeeded + failed,
            Failures = failures,
            FailuresTruncated = failed > 10,
            FailuresByReason = failed > 10 ? failures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count()) : null,
            Severity = status.Severity,
            Directive = WriteStatusNote(dryRun, succeeded) + status.Directive,
            DirectiveKind = BatchResultSummary.DeriveDirectiveKind(succeeded, failed, skipped: 0),
            BreakerOpen = status.Open,
        };
    }

    // Returns a short prefix for BatchResultSummary.Directive that tells the model whether
    // source files were actually written to disk or only computed (dry run).
    private static string WriteStatusNote(bool dryRun, int succeeded) =>
        dryRun ? "Dry run - no files written to disk. " :
        succeeded > 0 ? $"{succeeded} change(s) written to disk. " :
        "";

    // Converts an event-handler name to PascalCase by splitting on '_' and capitalising each part.
    // Example: "button1_Click" -> "Button1Click", "Form_Load" -> "FormLoad".
    private static string ToPascalCase(string name)
    {
        var parts = name.Split('_', StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(parts.Select(p => char.ToUpper(p[0]) + p[1..]));
    }

    // ── Mutation circuit breaker tools ──────────────────────────────────────
    // Named "Mutation" (not just "Breaker") to distinguish from the separate, auto-resetting
    // orientation breaker (SearchSolutionText thrashing guard) -> a model that trips the
    // orientation breaker previously reached for the identically-named ResetBreaker tool here,
    // which only ever controlled this batch-failure breaker and left the model stuck retrying
    // a tool that could never unblock it. Moved out of the base/Basic toolset into Advanced
    // since this breaker only gates the AsyncifyTool/BulkCommentTool batch-mutation tools that live here.
    [McpServerTool(Name = "ResetMutationBreaker")]
    [Produces(DataTag.ResultOnly)]
    [Description("Resets the batch-mutation circuit breaker and all failure counters, re-enabling Asyncify/BulkComment-style batch mutating tools. Only call after investigating and addressing the root cause of the failures that tripped the breaker. Unrelated to the SearchSolutionText orientation breaker, which resets itself automatically.")]
    public SentinelCallToolResult<object> ResetAsyncifyMutationBreakerTool([Description(ToolParams.Reason)] ToolCallReason reason)
    {
        // Implicit upcast: compiles only while IWorkspaceManager carries the manual breaker role, so moving it off fails at compile time instead of throwing at runtime.
        IManualCircuitBreaker manualBreaker = _workspaceManager;
        manualBreaker.Reset();
        return new SentinelCallToolResult<object>()
        {
            IsError = false,
            SuccessData = "Mutation circuit breaker reset. Failure counters cleared. Batch mutating tools re-enabled."
        };
    }

    [McpServerTool(Name = "GetMutationBreakerStatus", ReadOnly = true)]
    [Produces(DataTag.ResultOnly)]
    [Description("Returns the current batch-mutation circuit breaker state: severity (ok/caution/halt), trip-condition counters, and thresholds. Use to assess failure health before running large batch operations. Unrelated to the SearchSolutionText orientation breaker, which resets itself automatically.")]
    public SentinelCallToolResult<object> GetAsyncifyMutationBreakerStatusTool([Description(ToolParams.Reason)] ToolCallReason reason)
    {
        return new SentinelCallToolResult<object>()
        {
            IsError = false,
            SuccessData = _workspaceManager.GetBreakerStatus()
        };
    }
}
