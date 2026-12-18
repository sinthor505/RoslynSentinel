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
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Advanced;

[McpServerToolType]
public class AsyncifyTools
{

    private readonly ILogger<AsyncifyTools> _logger;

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
        _workspaceManager = workspaceManager;
        _logger = logger;
        _asyncifyService = new AsyncifyService(antiPatternEngine, asyncOptimizationEngine, asyncBatchEngine, msToolAugmentEngine, workspaceManager, validationEngine, failureRouter, ledger, logger);
    }

    // Score thresholds -> used as parameter defaults and referenced in zero-result Directive messages.
    private const int DefaultMinScore = 50;
    private const int DefaultScoreThreshold = 50;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly AsyncifyService _asyncifyService;

    // ── scan_migration_candidates ─────────────────────────────────────────────

    [McpServerTool(Name = "ScanAsyncMigrationCandidates")]
    [Produces(DataTag.MigrationCandidate)]
    [Description("Step 1 of the bridge workflow: flags qualifying methods with [MigrationCandidate] attributes, then reports the results. Full workflow: ScanAsyncMigrationCandidates(summarize: true) -> BridgeAsyncMethods -> UpliftCallers -> PropagateCancellationToken.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: projectName is required when scope=project; filePath is required when scope=file (and skips the flag phase). Enforced at runtime, not by the schema.
    public Task<SentinelCallToolResult<object>> ScanAsyncMigrationCandidatesTool(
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
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("ScanAsyncMigrationCandidates", _logger, () => _asyncifyService.ScanAsyncMigrationCandidatesTool(reason, scope, projectName, filePath, pattern, summarize, topN, minScore, forceRescan, limit, offset, requestParams, cancellationToken));

    // ── get_async_migration_progress ─────────────────────────────────────────

    [McpServerTool(Name = "GetAsyncMigrationProgress", ReadOnly = true)]
    [Produces(DataTag.AsyncMigrationProgressReport)]
    [Description("Returns async migration progress statistics: CancellationToken coverage, pending Asyncify-bridge call sites, and async void event handlers.")]
    public Task<SentinelCallToolResult<AsyncMigrationProgressReport>> GetAsyncMigrationProgressTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Scopes the report to one project. Omit to report on the entire solution.")]
        [Consumes(DataTag.ProjectName, required: false)] string? projectName = null,
        // RequestContext<CallToolRequestParams> requestParams = null,        
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("GetAsyncMigrationProgress", _logger, () => _asyncifyService.GetAsyncMigrationProgressTool(reason, projectName, cancellationToken));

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
        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        return await ToolCall.RunAsync("FlagAsyncMigrationCandidates", _logger, () => _asyncifyService.FlagAsyncMigrationCandidates(scope, flagTargets, projectName, pattern, minScore, dryRun, forceRescan, requestParams, cancellationToken));
    }

    // ── remove_migration_candidates ──────────────────────────────────────────

    [McpServerTool(Name = "ClearAsyncMigrationCandidateFlags")]
    [Produces(DataTag.BatchResultSummary)]
    [Description("Removes [MigrationCandidate] attributes from methods, optionally filtered by pattern. Does not delete the MigrationCandidateAttribute.cs helper file.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: filePath is required when scope=file; projectName only applies when scope=project (null there means the whole solution). Enforced at runtime, not by the schema.
    public Task<SentinelCallToolResult<BatchResultSummary>> ClearAsyncMigrationCandidateFlagsTool(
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
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("ClearAsyncMigrationCandidateFlags", _logger, () => _asyncifyService.ClearAsyncMigrationCandidateFlagsTool(reason, scope, projectName, filePath, pattern, dryRun, cancellationToken));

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
        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        return await ToolCall.RunAsync("BridgeAsyncMethods", _logger, () => _asyncifyService.BridgeAsyncMethodsTool(reason, targets, dryRun, maxItems, propagateCancellationTokens, requestParams, cancellationToken));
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
        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        return await ToolCall.RunAsync("UpliftCallers", _logger, () => _asyncifyService.UpliftCallersTool(reason, targets, dryRun, maxCallersPerMethod, propagateCancellationTokens, requestParams, cancellationToken));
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
        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        return await ToolCall.RunAsync("PropagateCancellationToken", _logger, () => _asyncifyService.PropagateCancellationTokenTool(reason, targets, dryRun, maxItems, requestParams, cancellationToken));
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
        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        return await ToolCall.RunAsync("AddCancellationToken", _logger, () => _asyncifyService.AddCancellationTokenTool(reason, targets, dryRun, maxItems, requestParams, cancellationToken));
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
        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        return await ToolCall.RunAsync("ExtractEventHandlers", _logger, () => _asyncifyService.ExtractEventHandlersTool(reason, targets, dryRun, requestParams, cancellationToken));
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
        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        return await ToolCall.RunAsync("EventHandlersToAsync", _logger, () => _asyncifyService.EventHandlersToAsyncTool(reason, projectName, dryRun, maxItems, propagateCancellationTokens, requestParams, cancellationToken));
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
        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        return await ToolCall.RunAsync("Asyncify", _logger, () => _asyncifyService.AsyncifyTool(reason, projectName, methodTargets, exclusions, dryRun, propagateCancellationTokens, maxMethods, maxCallersPerMethod, minScore, scoreThreshold, maxRuntimeSeconds, maxIterations, requestParams, cancellationToken));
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
        // Outside RunAsync: an open breaker must reach the caller as an exception, not as an envelope.
        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        return await ToolCall.RunAsync("AsyncifyLoop", _logger, () => _asyncifyService.AsyncifyLoopTool(reason, projectName, methodTargets, exclusions, dryRun, propagateCancellationTokens, maxMethods, maxCallersPerMethod, minScore, scoreThreshold, maxRuntimeSeconds, maxIterations, maxLoops, cancellationToken));
    }

    // ── Async migration state query tools ──────────────────────────────────────────

    [McpServerTool(Name = "GetAsyncMigrationState", ReadOnly = true)]
    [Description("Returns the persisted async migration state: a cross-run record of every method touched by a migration phase and every idempotency/stale-flag skip. Survives server restarts and accumulates across sessions.")]
    public SentinelCallToolResult<LedgerSnapshot> GetAsyncMigrationStateTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Filters to entries with at least one operation for this phase: Bridge, BridgeStaleSkip, Uplift, UpliftIdempotentSkip, or CtPropagated. Omit to return all entries.")]
        string? phase = null,
        [Description("Return only methods touched more than once across all runs.")]
        bool repeatedOnly = false) => SentinelCallToolResult<LedgerSnapshot>.Ok(_asyncifyService.GetAsyncMigrationStateTool(reason, phase, repeatedOnly));

    [McpServerTool(Name = "ResetAsyncMigrationState")]
    [Description("""
        Clears all entries from the async migration state and writes the empty state to disk.
        Use before starting a fresh migration session when prior run history is no longer relevant.
        The run counter is also reset to zero.
        """)]
    public Task<SentinelCallToolResult<LedgerSnapshot>> ResetAsyncMigrationStateTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("ResetAsyncMigrationState", _logger, () => _asyncifyService.ResetAsyncMigrationStateTool(reason, cancellationToken));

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
    public SentinelCallToolResult<object> ResetAsyncifyMutationBreakerTool([Description(ToolParams.Reason)] ToolCallReason reason) => SentinelCallToolResult<object>.Ok(_asyncifyService.ResetAsyncifyMutationBreakerTool(reason));

    [McpServerTool(Name = "GetMutationBreakerStatus", ReadOnly = true)]
    [Produces(DataTag.ResultOnly)]
    [Description("Returns the current batch-mutation circuit breaker state: severity (ok/caution/halt), trip-condition counters, and thresholds. Use to assess failure health before running large batch operations. Unrelated to the SearchSolutionText orientation breaker, which resets itself automatically.")]
    public SentinelCallToolResult<object> GetAsyncifyMutationBreakerStatusTool([Description(ToolParams.Reason)] ToolCallReason reason) => SentinelCallToolResult<object>.Ok(_asyncifyService.GetAsyncifyMutationBreakerStatusTool(reason));
}
