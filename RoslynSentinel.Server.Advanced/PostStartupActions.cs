using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Git;
using RoslynSentinel.Services.Core.WorkspaceManagement;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// The one place for work that must not delay the server's first answer. Everything here runs after the host has started (the transport is reading), on a background thread; a failing action is logged and does not stop the others. Add new post-startup work to <see cref="Schedule"/>. Periodic work stays in its own BackgroundService.
/// </summary>
public static class PostStartupActions
{
    /// <summary>
    /// Registers the startup solution load now and schedules the post-startup actions to run once the host has started.
    /// The load restores an unrestored solution first, as LoadSolution does; <paramref name="restoreSolution"/> replaces that restore in tests.
    /// </summary>
    public static void Schedule(IServiceProvider services, string? solutionPath, string? baseRepoDirectory, ILogger? logger = null,
        Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? restoreSolution = null)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() => started.TrySetResult());

        logger?.LogInformation("Pre-warming MSBuildLocator and workspace manager...");
        var warmupStart = Stopwatch.StartNew();
        // Concrete type: the 6-argument LoadSolutionAsync overload is on no interface.
        var workspaceManager = services.GetRequiredService<PersistentWorkspaceManager>();
        warmupStart.Stop();
        logger?.LogInformation("MSBuildLocator pre-warm complete in {Ms}ms", warmupStart.ElapsedMilliseconds);

        if (!string.IsNullOrEmpty(baseRepoDirectory))
        {
            workspaceManager.BaseRepoDirectory = baseRepoDirectory;
        }

        if (!string.IsNullOrEmpty(solutionPath))
        {
            logger?.LogInformation("Auto-loading solution: {Path}", solutionPath);
            // The load is registered now so a call that arrives early waits for it instead of failing with no solution
            // loaded; its work waits for the host and the restore (startAfter). Startup auto-load records StartupLoad (not ExplicitLoad) when it fails.
            // Without the restore MSBuild leaves out package and transitive project references, so reference searches miss call sites.
            var advisor = new SolutionRestoreAdvisor(logger ?? NullLogger.Instance, restoreSolution);
            var restored = RestoreAfterAsync(started.Task, advisor, solutionPath, baseRepoDirectory, logger);
            _ = workspaceManager.LoadSolutionAsync(solutionPath, null, SolutionLoadWait.DefaultTimeout, WorkspaceReloadTriggerKind.StartupLoad, restored, default)
                .ContinueWith(
                    t => logger?.LogError(t.Exception!.GetBaseException(), "Auto-load solution failed: {Path}", solutionPath),
                    TaskContinuationOptions.OnlyOnFaulted);
        }

        _ = RunAfterAsync(
            started.Task,
            [
                ("git backend warm-up", () => GitBackendWarmup.Shared.Start()),
                ("tool list dump", () => ConsoleMode.WriteStartupDump(services)),
            ],
            logger);
    }

    private static async Task RestoreAfterAsync(Task started, SolutionRestoreAdvisor advisor, string solutionPath, string? baseRepoDirectory, ILogger? logger)
    {
        // TODO: after a failed restore, reference searches can still miss uses without any warning (ChangeSignature and RenameSymbol refuse).
        await started.ConfigureAwait(false);
        var outcome = await advisor.RestoreBeforeLoadAsync(solutionPath, baseRepoDirectory, forceReload: false, CancellationToken.None).ConfigureAwait(false);
        if (outcome.Note.Length > 0)
        {
            logger?.LogInformation("Before the startup load:{Note}", outcome.Note);
        }
    }

    /// <summary>
    /// Waits for <paramref name="started"/>, then runs each action in order. A throwing action is logged and the rest still run.
    /// </summary>
    public static async Task RunAfterAsync(Task started, IReadOnlyList<(string Name, Action Run)> actions, ILogger? logger = null)
    {
        await started.ConfigureAwait(false);
        foreach (var (name, run) in actions)
        {
            try
            {
                run();
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Post-startup action failed: {Action}", name);
            }
        }
    }
}
