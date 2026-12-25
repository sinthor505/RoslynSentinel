using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Advanced.Refactoring;

/// <summary>
/// Return type for <c>BulkComment</c>. Counts are the authoritative completion signal for a run ->
/// not agent prose. <see cref="RemainingStale"/> tells the caller whether another call is needed
/// to finish the scope; because progress is tracked via <c>[ContentHash]</c> attributes on disk,
/// re-invoking with the same scope resumes for free.
/// </summary>
public sealed class CommentingResult : IOperationResult, IOtherDataResult
{
    /// <summary>Findings about how the call was run (for example a resolved bare file name); null, and so omitted, when there are none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; private set; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items)
    {
        var copy = (CommentingResult)MemberwiseClone();
        copy.OtherData = OtherDataItem.Merge(OtherData, items);
        return copy;
    }

    /// <summary>Set by the tool when the run did none of the work it should have; null for a successful run.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? FailureCode { get; set; }

    /// <summary>Success when <see cref="FailureCode"/> is null, otherwise Failed.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => FailureCode is null ? ResultStatus.Success : ResultStatus.Failed;

    /// <summary>True when the run failed (see <see cref="Status"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>The failure code when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => FailureCode;

    /// <summary>Total members in scope (methods, constructors, properties, enums).</summary>
    public int TotalMembers { get; set; }

    /// <summary>Members that already had a current (matching) content hash -> no work needed.</summary>
    public int AlreadyCurrent { get; set; }

    /// <summary>Members newly stamped with the sentinel <c>[ContentHash]</c> during this call's seed phase.</summary>
    public int Seeded { get; set; }

    /// <summary>Members commented (or re-commented) during this call's work phase.</summary>
    public int CommentedThisCall { get; set; }

    /// <summary>Members still stale (never processed, or changed since last processed) after this call -> nonzero means re-invoke to continue.</summary>
    public int RemainingStale { get; set; }

    /// <summary>
    /// Reason->count over every member skipped this call (LLM failure, apply failure,
    /// maxMembers/maxRuntimeSeconds cap reached). No per-member detail -> file/method names aren't
    /// actionable here; re-invoking with the same scope is the fix for a nonzero
    /// <see cref="RemainingStale"/> regardless of reason. Empty when nothing was skipped.
    /// </summary>
    public Dictionary<string, int> SkippedByReason { get; set; } = [];

    /// <summary>Number of distinct files touched this call. No per-file breakdown -> the top-level counts already cover the run.</summary>
    public int FilesTouched { get; set; }

    /// <summary>"ok" | "caution" | "halt" -> mirrors <see cref="BatchResultSummary.Severity"/>; keyed field, never infer from prose.</summary>
    public string Severity { get; set; } = "ok";

    public bool BreakerOpen { get; set; }

    /// <summary>True when this call ran with dryRun=true -> no LLM calls or writes were made, counts reflect planned work only.</summary>
    public bool DryRun { get; set; }

    /// <summary>Forensic operation blob filename (enables UndoChange) -> empty when dryRun (nothing was written).</summary>
    public string BlobName { get; set; } = "";

    /// <summary>Typed facts carried from failed members; a layer above turns them into hints. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];
}
