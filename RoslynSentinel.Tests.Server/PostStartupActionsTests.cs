using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class PostStartupActionsTests
{
    [Test]
    public async Task RunAfterAsync_WaitsForTheHost_ThenRunsEveryActionInOrder_EvenWhenOneThrows()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ran = new List<string>();

        var run = PostStartupActions.RunAfterAsync(
            started.Task,
            [
                ("first", () => ran.Add("first")),
                ("throws", () => throw new InvalidOperationException("test")),
                ("last", () => ran.Add("last")),
            ]);

        Assert.That(run.IsCompleted, Is.False);
        Assert.That(ran, Is.Empty, "nothing may run before the host has started");

        started.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(ran, Is.EqualTo(new[] { "first", "last" }), "a failing action must not stop the others");
    }
}
