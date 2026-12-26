using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.CallGuards;

/// <summary>Agent-facing return from every batch-first mutation tool.</summary>
public record BatchResultSummary : IOperationResult
{
    public string ChangeId { get; init; } = string.Empty;
    public string BlobName { get; init; } = "";
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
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
    // TODO: the empty-targets and uplift Directive texts in AsyncifyService still carry next-step sentences; move them to hints.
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
    /// <c>OperationSummary.DeriveOutcome</c>'s reasoning: any real failure, or a run that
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

    /// <summary>FailureCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when items failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(Succeeded, Failed);
}
