namespace RoslynSentinel.Services.Advanced.Asyncify;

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
