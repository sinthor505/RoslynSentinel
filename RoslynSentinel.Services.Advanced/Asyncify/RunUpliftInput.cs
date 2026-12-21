namespace RoslynSentinel.Services.Advanced.Asyncify;

/// <summary>Canonical input for <c>run_uplift</c>.</summary>
public class RunUpliftInput
{
    public List<UpliftTarget> Targets { get; set; } = new();
    public bool DryRun { get; set; } = false;
    public int MaxCallersPerMethod { get; set; } = 10;
    public bool PropagateCancellationTokens { get; set; } = true;
}
