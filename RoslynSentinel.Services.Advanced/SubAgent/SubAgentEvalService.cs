using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Services.Advanced.SubAgent;

/// <summary>
/// Plain DI-constructed implementation backing <see cref="SubAgentEvalTools"/>: runs a prompt against
/// a real model (on a model host chosen per call) in a throwaway worktree, then builds and tests whatever the model left.
/// </summary>
public sealed class SubAgentEvalService(IWorkspaceManager workspaceManager, ISubAgentHarness harness, ILogger logger, IBackgroundReloadSource? backgroundReloadSource = null)
{
    public async Task<SubAgentEvalResult> SubAgentEval(
        ToolCallReason reason, string prompt, string model, int maxTokensPerTurn,
        string? baseBranch, int? turnCap, int? wallClockCapMinutes, bool disposeWorktree, string? hostAlias, string promptPreamble, CancellationToken cancellationToken)
    {
        var validationError = SubAgentModelRun.Validate(prompt, model, maxTokensPerTurn, turnCap, wallClockCapMinutes);
        if (validationError is not null)
        {
            throw WriteRefusal.ToException(validationError);
        }

        var loadError = await SubAgentModelRun.AwaitSolutionLoadAsync(workspaceManager, cancellationToken, backgroundReloadSource);
        if (loadError is not null)
        {
            throw WriteRefusal.ToException(loadError);
        }

        var solutionPath = workspaceManager.SolutionPath;
        if (string.IsNullOrEmpty(solutionPath))
        {
            throw new SolutionNotLoadedException(SolutionNotLoadedMessage.Build(workspaceManager.LoadState) + " SubAgentEval branches the loaded solution's git repo.");
        }

        // Before the worktree/child launch, so an unknown alias, a down host or a missing model costs nothing.
        var (baseUrl, hostError) = await harness.CheckHostAsync(hostAlias, model, cancellationToken);
        if (hostError is not null)
        {
            throw WriteRefusal.ToException(hostError);
        }

        var runId = SubAgentRunNaming.NewRunId();
        string? logFolder = null;
        logger.LogInformation("SubAgentEval {RunId}: starting for model {Model}. Reason: {Reason}", runId, model, reason);

        try
        {
            await using var session = await harness.LaunchAsync(
                new SubAgentLaunchRequest(solutionPath, runId, string.IsNullOrWhiteSpace(baseBranch) ? "HEAD" : baseBranch, model, disposeWorktree),
                cancellationToken);
            logFolder = session.LogFolder;

            var run = await session.RunModelAsync(
                new SubAgentModelRequest(
                    SubAgentPromptKind.Coding, promptPreamble + prompt, model, baseUrl, maxTokensPerTurn,
                    turnCap ?? SubAgentModelRun.DefaultTurnCap, wallClockCapMinutes ?? SubAgentModelRun.DefaultWallClockCapMinutes),
                cancellationToken);

            // Read what the model touched before the post-run Build/RunTest snapshots, so the
            // snapshots' own side effects can never be mistaken for the model's edits.
            var touchedPaths = session.GetTouchedPaths();

            var verification = await session.VerifyAsync(cancellationToken);

            return SubAgentEvalResult.From(run, verification, touchedPaths);
        }
        catch (SubAgentLaunchException ex)
        {
            logger.LogWarning(ex, "SubAgentEval {RunId}: launch failed.", runId);
            throw;
        }
        catch (OperationCanceledException)
        {
            // The caller cancelled; the await-using above has already torn the child server down.
            throw;
        }
        // Kept although it catches everything: see the same wrapper in SubAgentService.
        catch (Exception ex) when (ex is not SentinelException)
        {
            logger.LogError(ex, "SubAgentEval {RunId}: failed unexpectedly.", runId);
            throw new SubAgentLaunchException(FailureCode.Exception, ToolErrorDetail.ToErrorMessage(ex, "SubAgentEval"), detail: null, ex)
            {
                Facts = [new SubAgentRunFailedHint(runId, logFolder)],
            };
        }
    }

}
