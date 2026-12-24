using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Services.Advanced.SubAgent;

/// <summary>
/// Plain DI-constructed implementation backing <see cref="SubAgentTools"/>: dispatches a prompt to a
/// real model (on a model host chosen per call) in a throwaway worktree and returns what the model said. Unlike
/// <see cref="SubAgentEvalService"/> it has no build/test opinion.
/// </summary>
public sealed class SubAgentService(IWorkspaceManager workspaceManager, ILogger logger, IBackgroundReloadSource? backgroundReloadSource = null)
{
    /// <summary>
    /// System prompt for the dispatched model. Not the coding-agent prompt: that one tells the model to
    /// make the smallest change and verify it with a build, which is wrong for a general question.
    /// </summary>
    public const string SystemPrompt = """
        You are a sub-agent, dispatched by another agent to complete one task and report back. You work
        inside a real C#/.NET repository through the RoslynSentinel MCP tool server. You have NO shell,
        terminal, or filesystem access outside these tools.

        - Do what the task asks, and only that. Make no edits unless the task asks for them.
        - Never invent a tool name, parameter, or symbol you have not seen in this session. If you are
          unsure something exists, look it up first.
        - If a tool call fails, read the error and adjust; do not repeat the same failing call.
        - Your final message is the only thing returned to the agent that dispatched you. Put the
          complete answer in it. Any edits you make happen in a throwaway copy of the repository that
          is deleted when you finish, so they are not returned.
        - If you are blocked or cannot complete the task as described, say so explicitly rather than
          guessing.
        """;

    /// <summary>Appended to the prompt when <see cref="SubAgentResponseFormat.Json"/> is requested.</summary>
    public const string JsonInstruction =
        "\n\nYour final message must be a single JSON value and nothing else: no prose before or after it, " +
        "and no markdown code fence.";

    /// <summary>The prompt as the dispatched model sees it, with any response-format instruction applied.</summary>
    public static string ApplyResponseFormat(string prompt, SubAgentResponseFormat responseFormat) =>
        responseFormat == SubAgentResponseFormat.Json ? prompt + JsonInstruction : prompt;

    public async Task<SubAgentResult> SubAgent(
        ToolCallReason reason, string prompt, string model, int maxTokensPerTurn,
        int? turnCap, int? wallClockCapMinutes, SubAgentResponseFormat responseFormat, bool disposeWorktree, string? hostAlias, string promptPreamble, CancellationToken cancellationToken)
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
            throw new SolutionNotLoadedException(SolutionNotLoadedMessage.Build(workspaceManager.LoadState) + " SubAgent branches the loaded solution's git repo.");
        }

        // Before the worktree/child launch, so an unknown alias, a down host or a missing model costs nothing.
        var (baseUrl, hostError) = await SubAgentModelRun.ResolveAndCheckHostAsync(hostAlias, model, cancellationToken);
        if (hostError is not null)
        {
            throw WriteRefusal.ToException(hostError);
        }

        var runId = SubAgentRunNaming.NewRunId();
        string? logDirectory = null;
        logger.LogInformation("SubAgent {RunId}: starting for model {Model}. Reason: {Reason}", runId, model, reason);

        try
        {
            await using var child = await new SubAgentChildServerLauncher(logger)
                .LaunchAsync(solutionPath, runId, "HEAD", model, disposeWorktree, cancellationToken);
            logDirectory = child.LogDirectory;

            var run = await SubAgentModelRun.RunAsync(
                child, SystemPrompt, promptPreamble, ApplyResponseFormat(prompt, responseFormat), model, baseUrl, maxTokensPerTurn,
                turnCap, wallClockCapMinutes, cancellationToken);

            var output = run.Transcript.FinalMessage();

            return new SubAgentResult
            {
                Output = output,
                Converged = run.Converged,
                StopReason = run.StopReason.ToString(),
                TurnCount = run.TurnCount,
                TranscriptPath = run.TranscriptPath,
                OtherData = OtherDataItem.Merge(null, BuildOutputFindings(run.Transcript, output)),
            };
        }
        catch (SubAgentLaunchException ex)
        {
            logger.LogWarning(ex, "SubAgent {RunId}: launch failed.", runId);
            throw;
        }
        catch (OperationCanceledException)
        {
            // The caller cancelled; the await-using above has already torn the child server down.
            throw;
        }
        // Kept although it catches everything: it is the only place the caller learns the run id and log
        // folder of a failed run, which the server's failure filter cannot add.
        // TODO: report run id and log folder as a typed fact, then delete this wrapper (it puts a local path and the unsanitised exception text on the wire).
        catch (Exception ex) when (ex is not SentinelException)
        {
            // Never surface the raw exception or stack trace. The type name plus the capped message goes
            // in Detail so the caller can tell a bad host or model from an internal fault without a
            // debugger (e.g. a host's "No models loaded" arrives as an InvalidOperationException).
            logger.LogError(ex, "SubAgent {RunId}: failed unexpectedly.", runId);
            throw new SubAgentLaunchException(FailureCode.Exception,
                $"SubAgent failed unexpectedly ({ex.GetType().Name}). Run id {runId}; see the server log and the run's agent.log for detail." + (logDirectory is null ? "" : $" Logs: {logDirectory}"),
                ex.Message.Length > 400 ? ex.Message[..400] : ex.Message, ex);
        }
    }

    /// <summary>Says when Output is not the model's final message, so a caller does not read reasoning as an answer or "" as success.</summary>
    private static IReadOnlyList<OtherDataItem> BuildOutputFindings(AgentTranscript transcript, string output)
    {
        if (transcript.FinalMessageIsFromReasoning())
        {
            return [new OtherDataItem("SubAgent", "The model's final message had no content; Output is its last reasoning text.", FindingSeverity.Caution)];
        }

        return string.IsNullOrWhiteSpace(output)
            ? [new OtherDataItem("SubAgent", "The model's final message was empty, so Output is empty; see TranscriptPath for what it did.", FindingSeverity.Caution)]
            : [];
    }
}
