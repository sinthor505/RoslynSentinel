namespace RoslynSentinel.Common.CallGuards;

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
