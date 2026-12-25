using Microsoft.Extensions.Logging;

using RoslynSentinel.AgentLoop;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Advanced.SubAgent;

/// <summary>
/// The <see cref="ISubAgentHarness"/> over <c>AgentLoop</c>: checks the model host, launches the child server
/// in its own worktree, runs the model against it and verifies what it left behind.
/// </summary>
public sealed class AgentLoopSubAgentHarness(ILogger logger) : ISubAgentHarness
{
    /// <summary>How long the pre-run <c>GET &lt;baseUrl&gt;/models</c> may take before the host counts as unreachable.</summary>
    public static readonly TimeSpan HostCheckTimeout = LlmHostCheck.Timeout;

    /// <summary>
    /// Resolves the model host for one call and checks it before anything is launched, so a refusal costs
    /// no worktree or child server. A blank <paramref name="hostAlias"/> selects the process-wide
    /// <see cref="LlmOptions.BaseUrl"/>; an alias is looked up in eval-hosts.json (<paramref name="hostTablePath"/>,
    /// default <see cref="EvalHostTable.DefaultPath"/>). The check is one <c>GET &lt;baseUrl&gt;/models</c> (OpenAI-compatible,
    /// served by both llama-server and LM Studio) that must answer within <see cref="HostCheckTimeout"/> and list
    /// <paramref name="model"/>. Returns the base URL to use, or an error naming what was found.
    /// </summary>
    public static async Task<SubAgentHostCheck> ResolveAndCheckHostAsync(
        string? hostAlias, string model, CancellationToken cancellationToken, string? hostTablePath = null)
    {
        var baseUrl = LlmOptions.BaseUrl;
        if (!string.IsNullOrWhiteSpace(hostAlias))
        {
            IReadOnlyList<EvalHost> table;
            try
            {
                table = EvalHostTable.Load(hostTablePath);
            }
            catch (InvalidOperationException)
            {
                // The exception text names the file's full path; keep it out of the tool result.
                return new SubAgentHostCheck(baseUrl, new ResultError(FailureCode.PreconditionNotMet,
                    $"hostAlias '{hostAlias.Trim()}' could not be resolved: {EvalHostTable.FileName} is present but failed validation. " +
                    "The alias table is read from the file beside the server binary; omit hostAlias to use the process-wide host."));
            }

            var host = EvalHostTable.FindByAlias(table, hostAlias);
            if (host is null)
            {
                var known = table.Count == 0
                    ? $"none ({EvalHostTable.FileName} was not found beside the server binary, or lists no hosts)"
                    : string.Join(", ", table.Select(h => h.Alias));
                return new SubAgentHostCheck(baseUrl, new ResultError(FailureCode.InvalidArgument,
                    $"hostAlias '{hostAlias.Trim()}' is not in {EvalHostTable.FileName}. Known aliases: {known}. " +
                    $"Omitting hostAlias uses the process-wide host {LlmOptions.BaseUrl}."));
            }

            baseUrl = host.BaseUrl;
        }

        // The check applies to the process-wide host as well as to an alias: a down host or a missing model
        // is the same wasted worktree build either way, and no existing test drives SubAgent through a host.
        return new SubAgentHostCheck(baseUrl, await LlmHostCheck.CheckAsync(baseUrl, model, "Nothing was launched.", cancellationToken));
    }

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

    /// <inheritdoc />
    public Task<SubAgentHostCheck> CheckHostAsync(string? hostAlias, string model, CancellationToken cancellationToken) =>
        ResolveAndCheckHostAsync(hostAlias, model, cancellationToken);

    /// <inheritdoc />
    /// <exception cref="SubAgentLaunchException">Any launch step failed; everything created so far has been cleaned up.</exception>
    public async Task<ISubAgentSession> LaunchAsync(SubAgentLaunchRequest request, CancellationToken cancellationToken)
    {
        // The launcher cleans up after a failed launch; nothing that can fail runs after it returns.
        var child = await new SubAgentChildServerLauncher(logger)
            .LaunchAsync(request.SolutionPath, request.RunId, request.BaseBranch, request.Model, request.DisposeWorktree, cancellationToken);
        return new Session(child, logger);
    }

    /// <summary>One launched child server and the model run and verification against it.</summary>
    private sealed class Session(SubAgentChildServer child, ILogger logger) : ISubAgentSession
    {
        public string LogDirectory => child.LogDirectory;

        public string LogFolder =>
            $"TestRuns/{SubAgentRunNaming.RunsFolderName}/{child.RunId}/{SubAgentWorktreeStep.FolderName}/Logs";

        /// <summary>Writes agent.log and transcript.json under <see cref="LogDirectory"/>.</summary>
        public async Task<SubAgentRunOutcome> RunModelAsync(SubAgentModelRequest request, CancellationToken cancellationToken)
        {
            // A fresh HttpClient and LmStudioAgentClient per call: nothing about the model is shared
            // between two calls in flight in this process, which is the whole reason the model is an
            // explicit constructor argument rather than the process-wide LlmOptions.Model.
            // NOTE: SubAgent/SubAgentEval do not coordinate with roslynsentinel-evalqueue.ps1, so a call can still land on a host that is mid-queue (the pre-run check only proves the host answers and lists the model)
            using var httpClient = new HttpClient
            {
                BaseAddress = new Uri(request.BaseUrl.TrimEnd('/') + "/"),
                Timeout = TimeSpan.FromSeconds(Math.Max(LlmOptions.TimeoutSeconds * 4, 600)),
            };

            using var loggerFactory = LoggerFactory.Create(builder =>
                builder.AddProvider(new FlushingFileLoggerProvider(Path.Combine(child.LogDirectory, "agent.log"))));

            var agentClient = new LmStudioAgentClient(httpClient, request.Model, loggerFactory.CreateLogger<LmStudioAgentClient>());
            var runner = new ModelAgentRunner(
                agentClient,
                child.McpClient,
                repeatedFailureLimit: SubAgentModelRun.RepeatedFailureLimit,
                maxTokensPerTurn: request.MaxTokensPerTurn,
                turnCap: request.TurnCap,
                wallClockCap: TimeSpan.FromMinutes(request.WallClockCapMinutes),
                logger: loggerFactory.CreateLogger<ModelAgentRunner>());

            var systemPrompt = request.PromptKind == SubAgentPromptKind.Coding ? AgentSystemPrompts.CodingAgent : SystemPrompt;
            var run = await runner.RunAsync(systemPrompt, request.UserPrompt, child.LogDirectory, cancellationToken, runId: child.RunId);

            return new SubAgentRunOutcome(
                run.Converged, run.StopReason.ToString(), run.TurnCount, run.TranscriptPath, run.Transcript.FinalMessage(),
                run.Transcript.FinalMessageIsFromReasoning(), run.RepeatedFailure?.Signature);
        }

        public IReadOnlyList<string> GetTouchedPaths() => child.GitWorktreeManager.GetDirtyPaths(child.WorktreePath);

        public async Task<SubAgentVerification> VerifyAsync(CancellationToken cancellationToken)
        {
            var buildText = await TryCallAsync("Build", new Dictionary<string, object?>
            {
                ["reason"] = "SubAgentEval: post-run build snapshot.",
                ["level"] = "fullBuild",
                // The counts are all that is read. A full-solution build's stdout/warnings still
                // push the result over the inline-size threshold, in which case the child returns a
                // pointer to a file in its worktree; ResolveOffloadedResult reads it back.
                ["maxDetails"] = 1,
            }, cancellationToken);
            buildText = SubAgentEvalResult.ResolveOffloadedResult(buildText, child.WorktreePath);

            var verification = SubAgentSnapshotReader.Read(buildText, testResultJson: null);
            if (verification.BuildSucceeded)
            {
                var testText = await TryCallAsync("RunTest", new Dictionary<string, object?>
                {
                    ["reason"] = "SubAgentEval: post-run test snapshot.",
                    ["summary"] = false, // Must stay false: SubAgentSnapshotReader.Read reads results[0] for FirstFailedTestName, which summary=true omits.
                    ["maxDetails"] = 1,
                }, cancellationToken);
                testText = SubAgentEvalResult.ResolveOffloadedResult(testText, child.WorktreePath);
                verification = SubAgentSnapshotReader.Read(buildText, testText);
            }

            return verification;
        }

        public ValueTask DisposeAsync() => child.DisposeAsync();

        /// <summary>
        /// Calls a tool on the child server and returns its text, or null when the call itself failed
        /// (a dead child process, a protocol error). A missing snapshot is reported as a note on the
        /// result rather than failing a run whose model work already finished.
        /// </summary>
        private async Task<string?> TryCallAsync(
            string toolName, Dictionary<string, object?> arguments, CancellationToken cancellationToken)
        {
            try
            {
                var result = await child.McpClient.CallToolAsync(
                    toolName, arguments, progress: null, options: null, cancellationToken: cancellationToken);
                return ChildToolResult.Text(result);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "SubAgentEval: the child server's {Tool} call failed.", toolName);
                return null;
            }
        }
    }
}
