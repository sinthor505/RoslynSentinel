using RoslynSentinel.Server.Advanced;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;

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

    // The restore itself is faked. The load is real (seconds): Schedule takes the concrete workspace manager. The fixture copy has no obj/, so it is unrestored.
    [Test]
    public async Task Schedule_UnrestoredSolution_RestoresAfterTheHostStartsAndBeforeTheLoad()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        var lifetime = new ApplicationLifetime(NullLogger<ApplicationLifetime>.Instance);
        using var services = new ServiceCollection().AddSingleton<IHostApplicationLifetime>(lifetime).AddSingleton(manager).BuildServiceProvider();
        var restores = new List<(string Path, SolutionLoadStatus Status)>();

        PostStartupActions.Schedule(services, fixture.SolutionPath, null, restoreSolution: (path, _, _) =>
        {
            restores.Add((path, manager.SolutionLoadStatus));
            return Task.FromResult(new SolutionRestoreResult(true, true, false, 0, "", TimeSpan.Zero));
        });
        Assert.That(restores, Is.Empty, "the restore must not delay the server's first answer");

        lifetime.NotifyStarted();
        var status = await manager.WaitForLoadAsync(TimeSpan.FromMinutes(2), CancellationToken.None);

        Assert.That(status, Is.EqualTo(SolutionLoadStatus.Loaded));
        Assert.That(restores, Is.EqualTo(new[] { (fixture.SolutionPath, SolutionLoadStatus.Loading) }), "the unrestored solution is restored before the load finishes");
    }
}
