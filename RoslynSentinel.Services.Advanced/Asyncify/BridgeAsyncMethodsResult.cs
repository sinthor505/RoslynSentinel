using RoslynSentinel.Common;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Advanced.Asyncify;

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

    /// <summary>The summary's facts, forwarded.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts => Summary.Facts;

    /// <summary>True when every attempted method failed (see <see cref="Status"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when no method failed, Failed when none succeeded, PartialSuccess when some of each (Summary.Failed, Summary.Succeeded).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(Summary.Failed, Summary.Succeeded);

    /// <summary>FailureCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when items failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(Summary.Succeeded, Summary.Failed);
}
