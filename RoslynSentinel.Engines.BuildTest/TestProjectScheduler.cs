namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Runs the per-project test runs, all at once or one at a time.</summary>
internal static class TestProjectScheduler
{
    /// <summary>Runs <paramref name="runOne"/> for every item and returns the results in input order.</summary>
    public static Task<TResult[]> RunAllAsync<TItem, TResult>(
        IReadOnlyList<TItem> items,
        bool sequential,
        Func<TItem, CancellationToken, Task<TResult>> runOne,
        CancellationToken cancellationToken) =>
        throw new NotImplementedException(); // TODO: implement (Step 5)
}
