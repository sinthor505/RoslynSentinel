using RoslynSentinel.Common;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.OperationLedger;

namespace RoslynSentinel.Services.Advanced.Asyncify;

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

    /// <summary>The summary's facts, forwarded.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts => Summary.Facts;

    /// <summary>True when every attempted caller uplift failed (see <see cref="Status"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when no uplift failed, Failed when none succeeded, PartialSuccess when some of each (Summary.Failed, Summary.Succeeded).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(Summary.Failed, Summary.Succeeded);

    /// <summary>FailureCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.AllItemsFailed : null;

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
