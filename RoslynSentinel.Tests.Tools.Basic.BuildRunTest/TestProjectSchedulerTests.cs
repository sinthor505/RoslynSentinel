using RoslynSentinel.Engines.BuildTest;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

[TestFixture]
public class TestProjectSchedulerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static TaskCompletionSource<string>[] Sources(int count) =>
        Enumerable.Range(0, count)
            .Select(_ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously))
            .ToArray();

    [Test]
    public async Task StartsAllAtOnceAndReturnsInInputOrder()
    {
        var sources = Sources(3);
        var started = new List<int>();

        var run = TestProjectScheduler.RunAllAsync(
            [0, 1, 2],
            sequential: false,
            (item, _) =>
            {
                started.Add(item);
                return sources[item].Task;
            },
            CancellationToken.None);

        Assert.That(started, Is.EqualTo(new[] { 0, 1, 2 }));
        sources[2].SetResult("c");
        sources[1].SetResult("b");
        sources[0].SetResult("a");
        Assert.That(await run.WaitAsync(Wait), Is.EqualTo(new[] { "a", "b", "c" }));
    }

    [Test]
    public async Task SequentialStartsTheNextOnlyAfterThePreviousEnds()
    {
        var sources = Sources(2);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;

        var run = TestProjectScheduler.RunAllAsync(
            [0, 1],
            sequential: true,
            (item, _) =>
            {
                Interlocked.Increment(ref started);
                if (item == 1)
                {
                    secondStarted.SetResult();
                }

                return sources[item].Task;
            },
            CancellationToken.None);

        Assert.That(started, Is.EqualTo(1));
        sources[0].SetResult("a");
        await secondStarted.Task.WaitAsync(Wait);
        sources[1].SetResult("b");
        Assert.That(await run.WaitAsync(Wait), Is.EqualTo(new[] { "a", "b" }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CancellationPropagates(bool sequential)
    {
        using var cancellation = new CancellationTokenSource();
        var run = TestProjectScheduler.RunAllAsync<int, string>(
            [0, 1],
            sequential,
            async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return "never";
            },
            cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThatAsync(() => run.WaitAsync(Wait), Throws.InstanceOf<OperationCanceledException>());
    }
}
