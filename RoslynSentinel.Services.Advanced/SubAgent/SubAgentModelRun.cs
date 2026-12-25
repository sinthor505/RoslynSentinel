using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Services.Advanced.SubAgent;

/// <summary>
/// What both SubAgentTool and SubAgentEvalTool calls share before a model runs: argument validation,
/// run defaults and the solution load wait.
/// </summary>
public static class SubAgentModelRun
{
    /// <summary>Same defaults <c>ModelAgentRunner</c> applies when a caller does not choose.</summary>
    public const int DefaultTurnCap = 25;

    /// <summary>Same default <c>ModelAgentRunner</c> applies when a caller does not choose.</summary>
    public const int DefaultWallClockCapMinutes = 10;

    /// <summary>
    /// Consecutive identical tool failures that end the run. Matches PlanStepRunner: an unattended
    /// dispatched model that is looping on one error should be cut short, not left to burn the turn cap.
    /// </summary>
    public const int RepeatedFailureLimit = 3;

    /// <summary>
    /// Checks the arguments both tools share. Returns an actionable error naming the offending
    /// parameter, or null when everything is acceptable.
    /// </summary>
    public static ResultError? Validate(string? prompt, string? model, int maxTokensPerTurn, int? turnCap, int? wallClockCapMinutes)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return new ResultError(FailureCode.InvalidArgument,
                "prompt is empty. Pass the full task text for the dispatched model, inlined by value (never a file path).");
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            return new ResultError(FailureCode.InvalidArgument,
                "model is empty. Pass the name of a model already loaded on the model host, exactly as the host lists it.");
        }

        if (maxTokensPerTurn < 1)
        {
            return new ResultError(FailureCode.InvalidArgument,
                $"maxTokensPerTurn is {maxTokensPerTurn}; it must be a positive per-turn output token ceiling. " +
                "Size it for the prompt's expected reasoning load (a step needing substantial up-front reasoning needs more headroom).");
        }

        if (turnCap is < 1)
        {
            return new ResultError(FailureCode.InvalidArgument,
                $"turnCap is {turnCap}; omit it for the default ({DefaultTurnCap}) or pass a positive number.");
        }

        if (wallClockCapMinutes is < 1)
        {
            return new ResultError(FailureCode.InvalidArgument,
                $"wallClockCapMinutes is {wallClockCapMinutes}; omit it for the default ({DefaultWallClockCapMinutes}) or pass a positive number.");
        }

        return null;
    }

    /// <summary>Description of the shared <c>hostAlias</c> tool parameter.</summary>
    public const string HostAliasDescription = "Optional alias of a model host from eval-hosts.json (for example 112u or 85lms). Omit for the server's own host (--llm-base-url). " +
        "The host must answer GET <baseUrl>/models within 5 s and list the model, or the call is refused before anything is launched.";

    /// <summary>
    /// Waits, bounded by SolutionLoadWait.DefaultTimeout like GetCurrentSolutionAsync, for a queued or running solution load; returns a SolutionLoadTimeout error when it is still running, else null.
    /// </summary>
    // reloadSource is deliberately trailing (not token-last) so the two existing 2-argument test callers compile unchanged.
    public static async Task<ResultError?> AwaitSolutionLoadAsync(IWorkspaceManager workspaceManager, CancellationToken cancellationToken, IBackgroundReloadSource? reloadSource = null)
    {
        if (workspaceManager.SolutionLoadStatus != SolutionLoadStatus.Loading)
        {
            return null;
        }

        var status = await workspaceManager.WaitForLoadAsync(SolutionLoadWait.DefaultTimeout, cancellationToken);
        return status == SolutionLoadStatus.Loading
            ? new ResultError(FailureCode.SolutionLoadTimeout, SolutionNotLoadedMessage.LoadWaitTimedOutFor(reloadSource, SolutionLoadWait.DefaultTimeout)) { Facts = [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.WaitTimedOut)] }
            : null;
    }
}
