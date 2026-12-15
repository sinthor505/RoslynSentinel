namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Runs the per-project test runs, all at once or one at a time.</summary>
internal static class TestProjectScheduler
{
    /// <summary>Runs <paramref name="runOne"/> for every item and returns the results in input order.</summary>
    public static async Task<TResult[]> RunAllAsync<TItem, TResult>(
        IReadOnlyList<TItem> items,
        bool sequential,
        Func<TItem, CancellationToken, Task<TResult>> runOne,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (sequential)
        {
            var results = new TResult[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                results[i] = await runOne(items[i], cancellationToken);
            }

            return results;
        }

        // The async wrapper turns a synchronous throw into a faulted task, so the runs already started are still awaited.
        return await Task.WhenAll(items.Select(async item => await runOne(item, cancellationToken)).ToArray());
    } // TODO: implement (Step 5)
}
