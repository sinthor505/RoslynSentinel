using RoslynSentinel.Common;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.OperationLedger;

/// <summary>
/// Substrate-derived operation result with structured outcome classification and routed failure hints (spec §3.6).
/// Always produced by <see cref="FromCounts"/> -> never constructed at call sites.
/// </summary>
public sealed class OperationSummary : IOperationResult
{
    public string BlobName { get; init; } = "";
    public string ChangeId { get; init; } = "";

    public int Succeeded
    {
        get; init;
    }
    public int AlreadySatisfied
    {
        get; init;
    }
    public int Skipped
    {
        get; init;
    }
    public int Failed
    {
        get; init;
    }
    public int Blocked
    {
        get; init;
    }
    public int Attempted
    {
        get; init;
    }

    /// <summary>Substrate-derived verdict -> never infer this from Severity or prose scanning.</summary>
    public OperationOutcome Outcome
    {
        get; init;
    }

    /// <summary>
    /// Short substrate-authored sentence stating the verdict and the single most useful next move.
    /// Must not claim completion when <see cref="Outcome"/> is <see cref="OperationOutcome.PartialProgress"/> or <see cref="OperationOutcome.NoProgress"/>.
    /// </summary>
    public string Directive { get; init; } = "";

    public DirectiveKind DirectiveKind
    {
        get; init;
    }
    /// <summary>Only <see cref="ItemOutcome.Failed"/> and <see cref="ItemOutcome.Blocked"/> items. AlreadySatisfied/Skipped/Succeeded never appear here.</summary>
    public IReadOnlyList<ItemFailure> Actionable { get; init; } = Array.Empty<ItemFailure>();
    public bool ActionableTruncated
    {
        get; init;
    }

    /// <summary>True when no progress was made (see <see cref="Status"/>); partial progress is not an error.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>
    /// Failed when the outcome is NoProgress; PartialSuccess when some items failed or were blocked and some succeeded;
    /// Success when nothing was attempted; AlreadyInState when every attempted item needed nothing done; otherwise Success.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status =>
        // A NoProgress outcome with no failed or blocked count (hand-built summary) is still an error: Failed, never Success.
        Outcome == OperationOutcome.NoProgress ? ResultStatus.Failed
        : Failed + Blocked > 0 ? ResultStatusExtensions.FromFailureCount(Failed + Blocked, Succeeded)
        : Outcome == OperationOutcome.NothingToDo && Attempted > 0 ? ResultStatus.AlreadyInState
        : ResultStatus.Success;

    /// <summary>FailureCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when items failed; "No progress was made" for an error without a count; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(Succeeded, Failed + Blocked)
        ?? (IsError ? "No progress was made" : null);

    public bool BreakerOpen
    {
        get; init;
    }

    // ── Derivation ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Derives the <see cref="OperationOutcome"/> from counts according to spec §3.2.
    /// This is the single canonical derivation site -> no call site may compute it independently.
    /// </summary>
    public static OperationOutcome DeriveOutcome(
        int succeeded,
        int alreadySatisfied,
        int skipped,
        int failed,
        int blocked,
        int attempted)
    {
        if (attempted == 0)
        {
            return OperationOutcome.NothingToDo;
        }

        bool hasFailures = failed > 0 || blocked > 0;

        if (!hasFailures && alreadySatisfied == 0 && succeeded > 0)
        {
            return OperationOutcome.CompletedFully;
        }

        if (!hasFailures && alreadySatisfied > 0)
        {
            return OperationOutcome.CompletedWithNoOps;
        }

        if (succeeded > 0 && hasFailures)
        {
            return OperationOutcome.PartialProgress;
        }

        if (succeeded == 0 && hasFailures)
        {
            return OperationOutcome.NoProgress;
        }

        return OperationOutcome.NothingToDo;
    }

    /// <summary>
    /// Factory -> the only way to produce an <see cref="OperationSummary"/>.
    /// Derives <see cref="Outcome"/> from counts in one place; never passes it in.
    /// </summary>
    public static OperationSummary FromCounts(
        string blobName,
        string changeId,
        int succeeded,
        int alreadySatisfied,
        int skipped,
        int failed,
        int blocked,
        int attempted,
        IReadOnlyList<ItemFailure> actionable,
        bool actionableTruncated,
        string directive,
        bool breakerOpen)
    {
        OperationOutcome outcome = DeriveOutcome(succeeded, alreadySatisfied, skipped, failed, blocked, attempted);

        DirectiveKind directiveKind = outcome switch
        {
            OperationOutcome.CompletedFully => DirectiveKind.Proceed,
            OperationOutcome.CompletedWithNoOps => DirectiveKind.Proceed,
            _ => DirectiveKind.ReviewRequired,
        };

        return new OperationSummary
        {
            BlobName = blobName,
            ChangeId = changeId,
            Succeeded = succeeded,
            AlreadySatisfied = alreadySatisfied,
            Skipped = skipped,
            Failed = failed,
            Blocked = blocked,
            Attempted = attempted,
            Outcome = outcome,
            Directive = directive,
            DirectiveKind = directiveKind,
            Actionable = actionable,
            ActionableTruncated = actionableTruncated,
            BreakerOpen = breakerOpen,
        };
    }
}
