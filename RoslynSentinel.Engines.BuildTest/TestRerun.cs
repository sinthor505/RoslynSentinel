namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Rules for rerunning failed tests alone: the filter that selects them and the merge of the rerun's rows.</summary>
public static class TestRerun
{
    /// <summary>The filter term that selects one failed row; null when no safe term exists.</summary>
    public static string? Term(TestCaseResult row) =>
        throw new NotImplementedException(); // TODO: implement (Step 3)

    /// <summary>The rerun filter for a project: the distinct terms, ANDed with the first run's filter; null when there is no term.</summary>
    public static string? ComposeFilter(IEnumerable<TestCaseResult> failedRows, string? effectiveFilter) =>
        throw new NotImplementedException(); // TODO: implement (Step 3)

    /// <summary>The class-qualified test name of a row.</summary>
    public static string QualifiedName(TestCaseResult row) =>
        throw new NotImplementedException(); // TODO: implement (Step 3)

    /// <summary>Merges the rerun rows into the project's first result and adds the tests that passed to <paramref name="passedOnRerun"/>.</summary>
    public static TestRunResult Apply(
        string projectName,
        TestRunResult first,
        IReadOnlyList<TestCaseResult> rerunRows,
        List<RerunPass> passedOnRerun,
        out int unmatchedFailures) =>
        throw new NotImplementedException(); // TODO: implement (Step 3)
}
