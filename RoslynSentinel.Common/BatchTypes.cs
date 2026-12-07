using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Data;

namespace RoslynSentinel.Common;

/// <summary>Canonical batch input -> used by all batch-first mutation tools.</summary>
public class BatchTargetInput
{
    public List<BatchTarget> Targets { get; set; } = new();
    public bool DryRun { get; set; } = false;
    public int MaxItems { get; set; } = 100;
}

/// <summary>One unit of batch work: a file path plus an optional method-name filter (null = whole file).</summary>
public class BatchTarget
{
    public string FilePath
    {
        get;
        set => field = RoslynSentinel.Common.Paths.FilePathWrapper.NormalizeWirePath(value ?? "");
    } = "";
    public string[]? MethodNames
    {
        get; set;
    }
}

/// <summary>Operation counts for a single Asyncify phase.</summary>
public record AsyncifyPhaseCount
{
    public int Succeeded
    {
        get; init;
    }
    public int Failed
    {
        get; init;
    }
    public int Skipped
    {
        get; init;
    }
}

/// <summary>
/// Per-phase breakdown of an Asyncify run. All phases are present; counts are zero when
/// a phase did not run (e.g. Phase 0 only runs when HandlerExtractCandidate flags exist).
/// Use this to distinguish bridge conversions from uplift call-site updates in the totals.
/// </summary>
public record AsyncifyPhaseBreakdown
{
    /// <summary>Phase 0 -> HandlerExtract: event-handler bodies extracted into new methods.</summary>
    public AsyncifyPhaseCount HandlerExtract { get; init; } = new();
    /// <summary>Phase 1 -> Flag: methods newly annotated [MigrationCandidate("AsyncBridgeCandidate")].</summary>
    public AsyncifyPhaseCount Flag { get; init; } = new();
    /// <summary>Phase 2 -> Bridge: sync methods converted to bridge pattern (sync stub + async overload).</summary>
    public AsyncifyPhaseCount Bridge { get; init; } = new();
    /// <summary>Phase 3 -> Uplift: caller methods updated to use async overloads directly.</summary>
    public AsyncifyPhaseCount Uplift { get; init; } = new();
    /// <summary>Phase 3a -> HandlerToAsync: extracted event-handler bodies bridged.</summary>
    public AsyncifyPhaseCount HandlerToAsync { get; init; } = new();
    /// <summary>Phase 3b -> Handler: AsyncHandlerCandidate event handlers converted in-place to async void.</summary>
    public AsyncifyPhaseCount Handler { get; init; } = new();
    /// <summary>Phase 4 -> PropagateCt: CancellationToken forwarded through bridged-file call sites.</summary>
    public AsyncifyPhaseCount PropagateCt { get; init; } = new();
}

/// <summary>Agent-facing return from every batch-first mutation tool.</summary>
public record BatchResultSummary : IOperationResult
{
    public string ChangeId { get; init; } = string.Empty;
    public string BlobName { get; init; } = "";
    public int Succeeded
    {
        get; init;
    }
    public int Skipped
    {
        get; init;
    }
    public int RolledBack
    {
        get; init;
    }
    public int Failed
    {
        get; init;
    }
    public int Attempted
    {
        get; init;
    }
    /// <summary>Inline failures, capped at 10. When Failed>10, this is a sample; check FailuresByReason for the full breakdown.</summary>
    public List<FailureDetail> Failures { get; init; } = new();
    /// <summary>True when Failed>10 and Failures is a partial sample rather than the full list.</summary>
    public bool FailuresTruncated
    {
        get; init;
    }
    /// <summary>Populated when FailuresTruncated=true. Reason->count over the captured sample (first 10 failures).</summary>
    public Dictionary<string, int>? FailuresByReason
    {
        get; init;
    }
    /// <summary>"ok" | "caution" | "halt" -> keyed field, never infer from prose.</summary>
    public string Severity { get; init; } = "ok";
    public string Directive { get; init; } = "";
    public DirectiveKind DirectiveKind { get; init; } = DirectiveKind.Proceed;

    public bool BreakerOpen
    {
        get; init;
    }
    /// <summary>
    /// Score value to help calibrate <c>scoreThreshold</c> on subsequent Asyncify calls.
    /// From FlagAsyncMigrationCandidates: the lowest score among newly-flagged methods -> set
    /// scoreThreshold at or below this to include all flagged candidates.
    /// From Asyncify when no candidates qualified: the highest score among candidates that fell
    /// below scoreThreshold -> lower scoreThreshold to this value to include the best one.
    /// Null when no candidates were scored or the operation used scope="targets".
    /// </summary>
    public int? MinCandidateScore
    {
        get; init;
    }
    /// <summary>
    /// Actionable diagnostic suggestions, populated automatically when <c>succeeded==0</c> or
    /// <c>failed>0</c>. Each entry is a self-contained sentence describing a detected pattern
    /// and the recommended next step. Null when everything succeeded or no patterns were detected.
    /// </summary>
    public List<string>? Suggestions
    {
        get; init;
    }
    /// <summary>
    /// Per-phase operation counts. Only populated by Asyncify; null for all other tools.
    /// Breaks down the aggregate <see cref="Succeeded"/> total by phase so callers can distinguish
    /// bridge conversions (Phase 2) from uplift call-site updates (Phase 3).
    /// </summary>
    public AsyncifyPhaseBreakdown? PhaseBreakdown
    {
        get; init;
    }
    /// <summary>
    /// Derives <see cref="DirectiveKind"/> from this batch's own outcome counts, mirroring
    /// <see cref="OperationSummary.DeriveOutcome"/>'s reasoning: any real failure, or a run that
    /// did nothing at all (no successes and no skips), needs review before the caller proceeds.
    /// </summary>
    public static DirectiveKind DeriveDirectiveKind(int succeeded, int failed, int skipped) =>
        failed > 0 || (succeeded == 0 && skipped == 0) ? DirectiveKind.ReviewRequired : DirectiveKind.Proceed;

    /// <summary>True when every attempted item failed (see <see cref="Status"/>); a partial or empty batch is not an error.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when nothing failed (also an empty batch), Failed when none succeeded, PartialSuccess when some of each.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(Failed, Succeeded);

    /// <summary>ToolErrorCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ToolErrorCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when items failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(Succeeded, Failed);
}

/// <summary>Return type for <c>AsyncifyLoop</c> -> aggregates per-iteration Asyncify results.</summary>
public record AsyncifyLoopResult : IOperationResult
{
    /// <summary>Number of complete iterations executed.</summary>
    public int LoopsCompleted
    {
        get; init;
    }
    /// <summary>True when the last iteration produced Succeeded=0 and Failed=0 -> nothing left to migrate.</summary>
    public bool Converged
    {
        get; init;
    }
    /// <summary>Total Succeeded across all iterations.</summary>
    public int TotalSucceeded
    {
        get; init;
    }
    /// <summary>Total Failed across all iterations.</summary>
    public int TotalFailed
    {
        get; init;
    }
    /// <summary>One entry per completed iteration, in order.</summary>
    public List<BatchResultSummary> Iterations { get; init; } = new();

    /// <summary>True when every attempted item failed (see <see cref="Status"/>); a partial or empty run is not an error.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when no iteration failed, Failed when none succeeded, PartialSuccess when some of each (TotalFailed, TotalSucceeded).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(TotalFailed, TotalSucceeded);

    /// <summary>ToolErrorCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ToolErrorCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when items failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(TotalSucceeded, TotalFailed);
}

/// <summary>Per-failure detail included inline in BatchResultSummary (capped at 10 when Failed>10).</summary>
public class FailureDetail
{
    public string FilePath { get; set; } = "";
    public string? MethodName
    {
        get; set;
    }
    public string Reason { get; set; } = "";
    /// <summary>"failed" | "rolledback" | "skipped"</summary>
    public ItemRecordOutcome Outcome { get; set; } = ItemRecordOutcome.Unset;
    /// <summary>Structured Roslyn diagnostics that caused the failure. Null when failure is not compiler-error-related.</summary>
    public List<DiagnosticInfo>? CompilerDiagnostics
    {
        get; set;
    }
}

/// <summary>
/// Collapses a failure/skip list down to a reason->count breakdown. Per-item file/method detail
/// isn't actionable to a caller deciding what to do next -> a batch of thousands of members
/// skipped for the same reason (e.g. one validation error, or the same maxMembers cap) is fully
/// described by the reason and how many, not by echoing every row back.
/// </summary>
public static class FailureSummary
{
    public static Dictionary<string, int> ByReason(List<FailureDetail> failures) =>
        failures.GroupBy(f => f.Reason).ToDictionary(g => g.Key, g => g.Count());
}

// ── Phase 4 -> Batch-first input types ─────────────────────────────────────────

/// <summary>One target in a <c>handler_extract</c> call.</summary>
public class HandlerExtractTarget
{
    // Wire type is string, not FilePathWrapper: a FilePathWrapper-typed property on a class used as a
    // List<T> tool parameter makes JsonSchemaExporter emit an unrepresentable `true` schema
    // node for this property (same root cause as ApplyDiff's Dictionary<FilePathWrapper,...> fix),
    // which LM Studio's grammar converter rejects with "Unrecognized schema: true".
    /// <summary>Absolute path of the .cs file containing the code to extract.</summary>
    public string FilePath { get; set; } = "";
    /// <summary>Valid C# identifier for the new extracted method.</summary>
    public string NewMethodName { get; set; } = "";
    /// <summary>A short unique code snippet that identifies the block of statements to extract.</summary>
    public string ContextSnippet { get; set; } = "";
    /// <summary>Optional line immediately before the snippet for disambiguation.</summary>
    public string? LineBefore
    {
        get; set;
    }
    /// <summary>Optional line immediately after the snippet for disambiguation.</summary>
    public string? LineAfter
    {
        get; set;
    }
    /// <summary>
    /// When <c>true</c>, <see cref="ContextSnippet"/> is the name of the source method
    /// whose entire body is extracted. <see cref="LineBefore"/> and <see cref="LineAfter"/>
    /// are ignored. Mutually exclusive with providing a code snippet.
    /// </summary>
    public bool ExtractEntireBody { get; set; } = false;
}

/// <summary>A single bridged-method target for <c>run_uplift</c>.</summary>
public class UpliftTarget
{
    /// <summary>Name of the Asyncify-bridge sync method whose callers should be uplifted.</summary>
    public string BridgedMethodName { get; set; } = "";
    /// <summary>Restrict caller scan to one project. null = entire solution.</summary>
    public string? ProjectName
    {
        get; set;
    }
    /// <summary>
    /// Optional Roslyn documentation-comment ID (e.g. <c>M:Avaal.Service.CommonSearch.search(System.String)</c>)
    /// that uniquely identifies the bridge symbol. When set, only callers of this exact overload are uplifted ->
    /// unrelated methods with the same name on other types are ignored. Copy from <c>ObsoleteCallerFinding.DocCommentId</c>.
    /// </summary>
    public string? SymbolId
    {
        get; set;
    }
}

/// <summary>Canonical input for <c>run_uplift</c>.</summary>
public class RunUpliftInput
{
    public List<UpliftTarget> Targets { get; set; } = new();
    public bool DryRun { get; set; } = false;
    public int MaxCallersPerMethod { get; set; } = 10;
    public bool PropagateCancellationTokens { get; set; } = true;
}

/// <summary>One target in a <c>flag_migration_candidates</c> call (scope="targets").</summary>
public class FlagCandidateTarget
{
    // Wire type is string, not FilePathWrapper -> see comment on HandlerExtractTarget.FilePathWrapper above.
    public string FilePath { get; set; } = "";
    public string MethodName { get; set; } = "";
    public string Pattern { get; set; } = "AsyncBridgeCandidate";
    public int Score { get; set; } = 0;
    public string? Reason
    {
        get; set;
    }
}

/// <summary>Canonical input for <c>flag_migration_candidates</c>.</summary>
public class FlagCandidatesInput
{
    /// <summary>"targets" -> process explicit list; "project" -> autonomous project-level scan.</summary>
    public string Scope { get; set; } = "targets";
    /// <summary>Required when Scope="targets".</summary>
    public List<FlagCandidateTarget>? Targets
    {
        get; set;
    }
    /// <summary>Required when Scope="project". null = entire solution.</summary>
    public string? ProjectName
    {
        get; set;
    }
    /// <summary>Migration pattern. Default "AsyncBridgeCandidate".</summary>
    public string Pattern { get; set; } = "AsyncBridgeCandidate";
    /// <summary>Minimum score to flag a method (Scope="project" only). Default 50.</summary>
    public int MinScore { get; set; } = 50;
    /// <summary>When true, reports what would be flagged without writing files.</summary>
    public bool DryRun { get; set; } = false;
    /// <summary>When true, re-evaluates every method even if already flagged (Scope="project" only).</summary>
    public bool ForceRescan { get; set; } = false;
}

// ── Phase 6 -> asyncify macro input ────────────────────────────────────────────

/// <summary>Canonical input for the <c>asyncify</c> macro-workflow tool.</summary>
public class AsyncifyInput
{
    /// <summary>
    /// Project to asyncify. null = entire solution.
    /// Used for autonomous candidate discovery when no explicit MethodTargets are supplied.
    /// </summary>
    public string? ProjectName
    {
        get; set;
    }

    /// <summary>
    /// Optional explicit list of methods to asyncify. When set, skips the autonomous
    /// flag-scan phase and starts directly at the bridge-conversion phase.
    /// </summary>
    public List<FlagCandidateTarget>? MethodTargets
    {
        get; set;
    }

    /// <summary>Method names to skip in every phase.</summary>
    public List<string>? Exclusions
    {
        get; set;
    }

    /// <summary>When true, reports what would change without writing any files.</summary>
    public bool DryRun { get; set; } = false;

    /// <summary>
    /// When true (default), propagates CancellationToken to inner async callees in
    /// both the bridge and uplift phases, and runs a final CT-propagation sweep.
    /// </summary>
    public bool PropagateCancellationTokens { get; set; } = true;

    /// <summary>Max methods to convert in the bridge phase per run. Default 50.</summary>
    public int MaxMethods { get; set; } = 50;

    /// <summary>Max callers to uplift per bridged method. Default 10.</summary>
    public int MaxCallersPerMethod { get; set; } = 10;

    /// <summary>Minimum score to flag a method in the discovery phase. Default 50.</summary>
    public int MinScore { get; set; } = 50;

    /// <summary>Score threshold for bridge conversion (score ≥ threshold eligible). Default 60. Raise to focus on highest-impact candidates; lower to include more.</summary>
    public int ScoreThreshold { get; set; } = 60;

    /// <summary>
    /// Wall-clock limit in seconds. The current phase completes its in-progress item,
    /// then the macro stops and returns a partial result. 0 = no limit (default).
    /// </summary>
    public int MaxRuntimeSeconds { get; set; } = 0;

    /// <summary>
    /// Total items cap across all phases (methods bridged + callers uplifted + CT files).
    /// Remaining phases are skipped when the cumulative count meets or exceeds this value.
    /// 0 = no limit (default).
    /// </summary>
    public int MaxIterations { get; set; } = 0;
}

// ── Phase 7 -> per-operation result types with next-step chaining fields ───────

/// <summary>
/// Return type for <c>bridge_async_methods</c>. Wraps <see cref="BatchResultSummary"/> and adds
/// <see cref="SuggestedUpliftTargets"/> -> the exact input for the next workflow step
/// (<c>uplift_callers</c>).
/// </summary>
public class BridgeAsyncMethodsResult : IOperationResult
{
    public BatchResultSummary Summary { get; init; } = new();
    /// <summary>
    /// Bridged method names ready to pass as <c>targets</c> to <c>uplift_callers</c>.
    /// Each entry has <c>BridgedMethodName</c> and <c>DocCommentId</c>; <c>ProjectName</c> is null (solution-scoped).
    /// </summary>
    public List<UpliftTarget> SuggestedUpliftTargets { get; init; } = new();

    /// <summary>True when every attempted method failed (see <see cref="Status"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when no method failed, Failed when none succeeded, PartialSuccess when some of each (Summary.Failed, Summary.Succeeded).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(Summary.Failed, Summary.Succeeded);

    /// <summary>ToolErrorCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ToolErrorCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when items failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(Summary.Succeeded, Summary.Failed);
}

/// <summary>
/// Return type for <c>uplift_callers</c>. Wraps <see cref="BatchResultSummary"/> and adds
/// <see cref="SuggestedPropagateTargets"/> -> the exact input for the next workflow step
/// (<c>propagate_cancellation_token</c>).
/// </summary>
public class UpliftCallersResult : IOperationResult
{
    public BatchResultSummary Summary { get; init; } = new();
    /// <summary>
    /// Files touched during uplift, ready to pass as <c>targets</c> to
    /// <c>propagate_cancellation_token</c>. Each entry has <c>FilePathWrapper</c>;
    /// <c>MethodNames</c> is null (process whole file).
    /// </summary>
    public List<BatchTarget> SuggestedPropagateTargets { get; init; } = new();

    /// <summary>True when every attempted caller uplift failed (see <see cref="Status"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when no uplift failed, Failed when none succeeded, PartialSuccess when some of each (Summary.Failed, Summary.Succeeded).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(Summary.Failed, Summary.Succeeded);

    /// <summary>ToolErrorCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ToolErrorCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when items failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(Summary.Succeeded, Summary.Failed);
    /// <summary>
    /// Structured outcome classification with routed failure hints (spec §3.6).
    /// Substrate-derived -> never infer outcome from Summary.Severity or prose scanning.
    /// </summary>
    public OperationSummary? OperationSummary
    {
        get; init;
    }
}

// ── Phase 7 -> async_migrate combined input ────────────────────────────────────

/// <summary>
/// Combined input for <c>async_migrate</c>. Only populate the fields relevant to
/// the chosen <c>operation</c>; all others are ignored.
/// </summary>
public class AsyncMigrateInput
{
    // ── Shared ────────────────────────────────────────────────────────────────

    /// <summary>When true, reports what would change without writing any files.</summary>
    public bool DryRun { get; set; } = false;

    // ── BatchTargetInput ops: propagate_cancellation_token, convert_to_async_bridge, add_cancellation_token ─

    /// <summary>
    /// File/method targets. Each entry has FilePathWrapper and optional MethodNames array.
    /// Used by: propagate_cancellation_token, convert_to_async_bridge, add_cancellation_token.
    /// </summary>
    public List<BatchTarget>? BatchTargets
    {
        get; set;
    }

    /// <summary>Max files/items to process (default 100). propagate_cancellation_token and add_cancellation_token.</summary>
    public int MaxItems { get; set; } = 100;

    /// <summary>Propagate CancellationToken in new async overloads (default true). convert_to_async_bridge and run_uplift.</summary>
    public bool PropagateCancellationTokens { get; set; } = true;

    // ── run_uplift ─────────────────────────────────────────────────────────────

    /// <summary>Bridge method targets to uplift. Each has BridgedMethodName and optional ProjectName. run_uplift only.</summary>
    public List<UpliftTarget>? UpliftTargets
    {
        get; set;
    }

    /// <summary>Max callers per bridged method (default 10). run_uplift and asyncify.</summary>
    public int MaxCallersPerMethod { get; set; } = 10;

    // ── flag_migration_candidates ──────────────────────────────────────────────

    /// <summary>"targets" (default) or "project". flag_migration_candidates only.</summary>
    public string FlagScope { get; set; } = "targets";

    /// <summary>Explicit methods to flag (FlagScope="targets"). flag_migration_candidates only.</summary>
    public List<FlagCandidateTarget>? FlagTargets
    {
        get; set;
    }

    /// <summary>Restrict scan to one project; null = entire solution. flag_migration_candidates (scope=project) and asyncify.</summary>
    public string? ProjectName
    {
        get; set;
    }

    /// <summary>Migration pattern (default "AsyncBridgeCandidate"). flag_migration_candidates and asyncify.</summary>
    public string Pattern { get; set; } = "AsyncBridgeCandidate";

    /// <summary>Minimum score to flag (default 50). flag_migration_candidates and asyncify.</summary>
    public int MinScore { get; set; } = 50;

    /// <summary>Re-evaluate already-flagged methods (flag_migration_candidates scope=project only).</summary>
    public bool ForceRescan { get; set; } = false;

    // ── asyncify ───────────────────────────────────────────────────────────────

    /// <summary>Explicit (FilePathWrapper, MethodName) targets; skips the flag-discovery phase. asyncify only.</summary>
    public List<FlagCandidateTarget>? MethodTargets
    {
        get; set;
    }

    /// <summary>Method names to skip in all asyncify phases. asyncify only.</summary>
    public List<string>? Exclusions
    {
        get; set;
    }

    /// <summary>Max methods to convert in the bridge phase (default 50). asyncify only.</summary>
    public int MaxMethods { get; set; } = 50;

    /// <summary>Min score eligible for bridge conversion (score ≥ threshold eligible, default 60). asyncify only.</summary>
    public int ScoreThreshold { get; set; } = 60;

    // ── handler_extract ────────────────────────────────────────────────────────

    /// <summary>
    /// Extraction targets for <c>handler_extract</c>. Each entry specifies one code block to
    /// extract into a new private method. ContextSnippet identifies the block to extract.
    /// </summary>
    public List<HandlerExtractTarget>? HandlerExtractTargets
    {
        get; set;
    }
}

/// <summary>One edit in a batch <c>ReplaceSnippet</c> call.</summary>
public class SnippetEdit
{
    // Wire type is string, not FilePathWrapper -> see comment on HandlerExtractTarget.FilePath above.
    /// <summary>Absolute path of the .cs file this edit applies to.</summary>
    [BatchItemField("Path of the .cs file this edit applies to. Every item needs its own filePath.", Required = true)]
    public string FilePath { get; set; } = "";
    /// <summary>Text to find and replace; indentation and the amount of spacing may differ from the file.</summary>
    [BatchItemField("Text to find and replace; indentation and the amount of spacing may differ from the file.", Required = true)]
    public string OldContent { get; set; } = "";
    /// <summary>Replacement text, re-indented to the file. May be empty (pure deletion) or longer than OldContent (net insertion).</summary>
    [BatchItemField("Replacement text, re-indented to the file. May be empty (pure deletion) or longer than OldContent (net insertion).", Required = true)]
    public string? NewContent { get; set; }
    /// <summary>Optional line immediately before OldContent, for disambiguation.</summary>
    public string? LineBefore
    {
        get; set;
    }
    /// <summary>Optional line immediately after OldContent, for disambiguation.</summary>
    public string? LineAfter
    {
        get; set;
    }
    /// <summary>Optional name of the member containing the intended OldContent match.</summary>
    [BatchItemField("Optional name of the member containing the intended OldContent match.")]
    public string? WithinMember
    {
        get; set;
    }
    /// <summary>Only needed when OldContent matches more than once: the 1-based start line of the intended match, copied from the ambiguity error. Omit it otherwise.</summary>
    [BatchItemField("Only needed when OldContent matches more than once: the 1-based start line of the intended match, copied from the ambiguity error. Omit it otherwise.")]
    public int? MatchLine
    {
        get; set;
    }
}

/// <summary>One edit in a batch ModifyModifier call.</summary>
public class ModifierEdit
{
    // Wire type is string, not FilePathWrapper -> see comment on HandlerExtractTarget.FilePath above.
    [BatchItemField("Path of the .cs file this edit applies to. Every item needs its own filePath.", Required = true)]
    public string FilePath { get; set; } = "";
    [BatchItemField("Name of the member to modify.", Required = true)]
    public string TargetName { get; set; } = "";
    // The enums stay non-nullable so the emitted item schema offers no null; HasModifier/HasAction tell an omitted field
    // from the enum's first value, which the batch refuses instead of applying silently.
    private NonAccessibilityModifier? _modifier;
    private AddRemoveAction? _action;

    [BatchItemField("Non-accessibility modifier to add or remove.", Required = true)]
    public NonAccessibilityModifier Modifier
    {
        get => _modifier.GetValueOrDefault();
        set => _modifier = value;
    }
    [BatchItemField("Whether to add or remove the modifier.", Required = true)]
    public AddRemoveAction Action
    {
        get => _action.GetValueOrDefault();
        set => _action = value;
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasModifier => _modifier.HasValue;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasAction => _action.HasValue;
    [BatchItemField("Optional verbatim source line used to disambiguate the target.")]
    public string? ContextSnippet
    {
        get; set;
    }
    [BatchItemField("Optional line immediately before the target, for disambiguation.")]
    public string? LineBefore
    {
        get; set;
    }
    [BatchItemField("Optional line immediately after the target, for disambiguation.")]
    public string? LineAfter
    {
        get; set;
    }
}

/// <summary>One edit in a batch ModifyAttribute call.</summary>
public class AttributeEdit
{
    // Wire type is string, not FilePathWrapper -> see comment on HandlerExtractTarget.FilePath above.
    [BatchItemField("Path of the .cs file this edit applies to. Every item needs its own filePath.", Required = true)]
    public string FilePath { get; set; } = "";
    [BatchItemField("Name of the type or member that carries the attribute.", Required = true)]
    public string TargetName { get; set; } = "";
    [BatchItemField("Existing attribute to modify, by name. Alias: attribute.")]
    public string ExistingAttribute { get; set; } = "";
    /// <summary>Alias for <see cref="ExistingAttribute"/> (supply one or the other; both with different values is rejected). The attribute to add/replace/remove.</summary>
    [BatchItemField("Alias for existingAttribute: the attribute to add, replace or remove.")]
    public string? Attribute
    {
        get; set;
    }
    [BatchItemField("Whether to add, replace or remove the attribute.", Required = true)]
    public AttributeModifyAction Action
    {
        get; set;
    }
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: required for Action=replace, unused for add/remove ->
    // same rule as ModifyAttribute's own newAttribute parameter.
    [BatchItemField("Required when action is replace.")]
    public string? NewAttribute
    {
        get; set;
    }
    [BatchItemField("Optional verbatim source line used to disambiguate the target.")]
    public string? ContextSnippet
    {
        get; set;
    }
    [BatchItemField("Optional line immediately before the target, for disambiguation.")]
    public string? LineBefore
    {
        get; set;
    }
    [BatchItemField("Optional line immediately after the target, for disambiguation.")]
    public string? LineAfter
    {
        get; set;
    }
}

/// <summary>One edit in a batch ModifyBaseType call.</summary>
public class BaseTypeEdit
{
    [BatchItemField("Path of the .cs file this edit applies to. Every item needs its own filePath.", Required = true)]
    public string FilePath { get; set; } = "";
    [BatchItemField("Name of the type whose base list changes.", Required = true)]
    public string TypeName { get; set; } = "";
    [BatchItemField("Base type or interface to add or remove.", Required = true)]
    public string BaseTypeName { get; set; } = "";
    [BatchItemField("Whether to add or remove the base type.", Required = true)]
    public AddRemoveAction Action
    {
        get; set;
    }
    [BatchItemField("Optional verbatim source line used to disambiguate the target.")]
    public string? ContextSnippet
    {
        get; set;
    }
    [BatchItemField("Optional line immediately before the target, for disambiguation.")]
    public string? LineBefore
    {
        get; set;
    }
    [BatchItemField("Optional line immediately after the target, for disambiguation.")]
    public string? LineAfter
    {
        get; set;
    }
}
