namespace RoslynSentinel.Services.Advanced.Asyncify;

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
