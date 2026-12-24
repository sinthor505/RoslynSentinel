using RoslynSentinel.Common;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Advanced.Asyncify;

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

    /// <summary>The iterations' facts, gathered, distinct.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts => Iterations.SelectMany(iteration => iteration.Facts).Distinct().ToList();

    /// <summary>True when every attempted item failed (see <see cref="Status"/>); a partial or empty run is not an error.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when no iteration failed, Failed when none succeeded, PartialSuccess when some of each (TotalFailed, TotalSucceeded).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(TotalFailed, TotalSucceeded);

    /// <summary>FailureCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when items failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(TotalSucceeded, TotalFailed);
}
