namespace RoslynSentinel.Engines.BuildTest;

// NEW-DTO: RerunPass (Item, Engines.BuildTest)
// Evaluated: TestCaseResult - its TestName is the unqualified display name and it carries stack and output fields that are
// always empty here; GroupedCountSummary - counts per failure signature, no per-test identity.
// Wire impact: new tool output field(s).
/// <summary>A test that failed in the first run and passed when rerun alone.</summary>
/// <param name="TestName">Qualified name: class and test name.</param>
/// <param name="FirstRunMessage">First line of the first-run error.</param>
public record RerunPass(string ProjectName, string TestName, string? FirstRunMessage);

/// <summary>How the rerun of failed tests ended.</summary>
public enum RerunState
{
    /// <summary>Every failed test was rerun.</summary>
    Completed,

    /// <summary>Not rerun: more failures than <see cref="TestRunEngine.MaxFailuresForRerun"/>.</summary>
    OverLimit,

    /// <summary>At least one failed test could not be rerun or matched.</summary>
    Incomplete,
}
