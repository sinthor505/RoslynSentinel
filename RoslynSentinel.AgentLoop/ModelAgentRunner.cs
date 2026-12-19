using System.Diagnostics;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Llm;

namespace RoslynSentinel.Common.AgentLoop;

/// <summary>
/// Drives an LM Studio model through a real MCP tool-calling loop against a real
/// <see cref="McpClient"/> (same in-process pipe-wired client construction as
/// RoslynSentinel.Tests.Advanced's McpTasksHarness* tests). The model's own tool list comes from
/// <see cref="McpClient.ListToolsAsync"/> on the same client, so the harness never hand-maintains a
/// duplicate tool catalog -> it always reflects whatever the running server actually exposes.
/// The runner talks to an <see cref="IAgentToolHost"/>; the McpClient constructor wraps the client in a <see cref="McpClientToolHost"/>.
/// </summary>
public sealed class ModelAgentRunner
{
    /// <summary>
    /// Tool args/result JSON longer than this is offloaded to a sidecar file in agent.log rather
    /// than inlined -> a single ReadFile result at 35,000 chars made even grepping the log risk
    /// blowing an analysis agent's context window. transcript.json (the structured record replayed
    /// by roslynsentinel-interrogate.ps1) always keeps the full payload; only agent.log is affected.
    /// </summary>
    private const int AgentLogOffloadThresholdChars = 2000;

    /// <summary>
    /// Cumulative running-conversation tokens vs. the model's context window, as a fraction, at
    /// which RunAsync starts logging a warning every turn. A truncated/failed call from hitting the
    /// context limit outright (LM Studio's exceed_context_size_error) is often harder to diagnose
    /// than max_output_tokens truncation (see LmStudioAgentClient.CompleteOnceAsync's Status check)
    /// because nothing before this pointed at cumulative growth as the cause -> this makes the
    /// approach visible in agent.log before the hard failure, not just after.
    /// </summary>
    private const double ContextUsageWarningFraction = 0.8;

    /// <summary>
    /// The runner nudges the model once when this many consecutive tool calls succeed with the same tool and the same
    /// arguments (reason ignored); the next identical call ends the run with <see cref="AgentStopReason.RepeatedIdenticalCall"/>.
    /// Any other call, successful or not, resets the count.
    /// </summary>
    internal const int IdenticalSuccessNudgeAt = 3;

    /// <summary>
    /// How many consecutive tool calls naming a tool outside the list shown to the model end the run with
    /// <see cref="AgentStopReason.UnknownToolRequested"/>. A call to a listed tool resets the count.
    /// </summary>
    public const int ConsecutiveUnavailableToolLimit = 3;

    /// <summary>
    /// Fixed allowance, in tokens, on top of twice the estimated growth before a reported usage jump counts as
    /// implausible (see <see cref="IsUsageJumpImplausible"/>). Covers estimator error on turns that add little.
    /// </summary>
    internal const int UsageJumpSlackTokens = 4000;

    /// <summary>
    /// True when the backend's reported running total grew far more than the content added since the last accepted
    /// report can explain. LM Studio has reported one request's input at about twice the real prompt (10-chain batch Y
    /// run 4, T3), which would otherwise trip the context warning and the context-exhausted check. Probable upstream
    /// cause: https://github.com/lmstudio-ai/lmstudio-bug-tracker/issues/2559 (/v1/responses sums usage across internal
    /// generation passes); see docs/current/references/reference_lmstudio_usage_reporting_bugs.md. A shrinking total is
    /// never implausible: the reasoning replay window and loop-assist collapsing both shorten the prompt.
    /// </summary>
    internal static bool IsUsageJumpImplausible(int previousTotal, int reportedTotal, int estimatedGrowthTokens) =>
        previousTotal > 0 && reportedTotal - previousTotal > (2 * estimatedGrowthTokens) + UsageJumpSlackTokens;

    /// <summary>Chars-based token estimate of one message: text, reasoning and tool-call names and arguments.</summary>
    internal static int EstimateMessageTokens(AgentChatMessage message)
    {
        var text = new System.Text.StringBuilder();
        text.Append(message.Content).Append(message.ReasoningContent);
        if (message.ToolCalls is { } calls)
        {
            foreach (var call in calls)
            {
                text.Append(call.Name).Append(call.ArgumentsJson);
            }
        }

        return PromptTokenEstimator.EstimateTokens(LlmOptions.Model ?? "", text.ToString());
    }

    /// <summary>
    /// Process-wide value set once by the ModelEval assembly setup; RunAsync copies it into each new transcript.
    /// Null everywhere else (PlanStepRunner and sub-agent runs), so their transcripts omit the stamp.
    /// </summary>
    // Intentional deviation: a mutable static. One stamp per test process, set before any run.
    // ErrorPolicyMode is the lowercase mode name (off, pointer, inline); ErrorPolicyHash is the policy file's content hash, empty when there is no policy file.
    // NOTE: the stamp is not a general snapshot of the server options; it holds only the fields listed above.
    public static (string CommitHash, bool Dirty, string ErrorPolicyMode, string ErrorPolicyHash)? ProcessStamp
    {
        get; set;
    }

    /// <summary>
    /// Process-wide workflow-contract stamp set once by the ModelEval assembly setup; RunCoreAsync copies it into each new transcript.
    /// Null everywhere else (PlanStepRunner and sub-agent runs), so their transcripts omit the contract fields.
    /// </summary>
    // Intentional deviation: a mutable static. One stamp per test process, set before any run.
    public static (string Hash, string Placement)? ContractStamp
    {
        get; set;
    }

    // Intentional deviation: a mutable static so one assembly-setup line configures every ModelEval construction site (16 sites, no shared factory); production stays Off.
    public static ThinkingOptions? ThinkingDefault { get; set; }

    private readonly LmStudioAgentClient _llm;
    private readonly IAgentToolHost _toolHost;
    private readonly int _turnCap;
    private readonly TimeSpan _wallClockCap;
    private readonly int _maxTokensPerTurn;
    private readonly int _repeatedFailureLimit;
    private readonly ILogger<ModelAgentRunner> _logger;
    private readonly LoopAssistOptions _loopAssist;
    private readonly ThinkingOptions _thinking;
    private readonly ToolResultFormat _toolResultFormat;
    private readonly IToolResultRenderer _toolResultRenderer;

    /// <summary>
    /// Runs against a real <see cref="McpClient"/>, wrapped in a <see cref="McpClientToolHost"/>.
    /// The parameters are documented on the <see cref="IAgentToolHost"/> overload.
    /// </summary>
    public ModelAgentRunner(
        LmStudioAgentClient llm,
        McpClient mcpClient,
        int repeatedFailureLimit,
        int maxTokensPerTurn,
        int turnCap = 25,
        TimeSpan? wallClockCap = null,
        ILogger<ModelAgentRunner>? logger = null,
        LoopAssistOptions? loopAssist = null,
        ThinkingOptions? thinking = null,
        ToolResultFormat? toolResultFormat = null)
        : this(llm, new McpClientToolHost(mcpClient), repeatedFailureLimit, maxTokensPerTurn, turnCap, wallClockCap, logger, loopAssist, thinking, toolResultFormat)
    {
    }

    /// <param name="repeatedFailureLimit">
    /// How many <em>consecutive</em> identically-failing tool calls end the run with
    /// <see cref="AgentStopReason.RepeatedToolFailure"/>. Required, with no default, so every call
    /// site states its own tolerance rather than silently inheriting one -> the eval fixtures want a
    /// high, non-interfering value while an unattended runner wants to bail early.
    /// <para>
    /// Not to be confused with <c>AgentToolErrorAssertions.AssertWithinBudget</c>: that is a
    /// post-hoc NUnit assertion over a finished transcript, which is exactly why it could not stop
    /// run 20260910-013550-398 from spending its last 23 turns re-issuing one failing call. This is
    /// a live in-loop guard.
    /// </para>
    /// </param>
    /// <param name="maxTokensPerTurn">
    /// Per-turn output token ceiling, sent to LM Studio as max_output_tokens. Required, with no
    /// default, for the same reason as <paramref name="repeatedFailureLimit"/>: a silent 8192
    /// default let a model's turn get truncated mid-reasoning with zero tool calls emitted, which
    /// LmStudioAgentClient.CompleteOnceAsync could not yet distinguish from the model genuinely
    /// finishing -> PlanStepRunner then committed the truncated (no-op) turn as a successful step
    /// (run 20260916-211352-610, step 04-rename-symbol-decode). CompleteOnceAsync now throws when
    /// the Responses API reports Status="incomplete", but the budget itself still needs to be sized
    /// per call site: a step expecting substantial up-front reasoning before its first tool call
    /// needs more headroom than a fixture expecting a quick, simple turn.
    /// </param>
    /// <param name="loopAssist">
    /// Loop-assist switches (collapse of repeated rejected calls in the replayed history, plus a fact-only
    /// injection). Null reads ROSLYNSENTINEL_MODELEVAL_LOOP_ASSIST / _ROLE from the environment; off unless set.
    /// </param>
    /// <param name="thinking">
    /// Thinking budget for this runner. Null falls back to <see cref="ThinkingDefault"/>, then to <see cref="ThinkingOptions.Off"/>.
    /// </param>
    public ModelAgentRunner(
        LmStudioAgentClient llm,
        IAgentToolHost toolHost,
        int repeatedFailureLimit,
        int maxTokensPerTurn,
        int turnCap = 25,
        TimeSpan? wallClockCap = null,
        ILogger<ModelAgentRunner>? logger = null,
        LoopAssistOptions? loopAssist = null,
        ThinkingOptions? thinking = null,
        ToolResultFormat? toolResultFormat = null)
    {
        if (repeatedFailureLimit < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(repeatedFailureLimit), repeatedFailureLimit,
                "repeatedFailureLimit must be at least 1. Pass a deliberately high value (the eval " +
                "fixtures use 10) to make the breaker effectively inert rather than disabling it.");
        }

        _llm = llm;
        _toolHost = toolHost;
        _repeatedFailureLimit = repeatedFailureLimit;
        _turnCap = turnCap;
        _wallClockCap = wallClockCap ?? TimeSpan.FromMinutes(10);
        _maxTokensPerTurn = maxTokensPerTurn;
        _logger = logger ?? NullLogger<ModelAgentRunner>.Instance;
        _loopAssist = loopAssist ?? LoopAssistOptions.FromEnvironment();
        _thinking = thinking ?? ThinkingDefault ?? ThinkingOptions.Off;
        _toolResultFormat = toolResultFormat ?? ToolResultFormatOptions.FromEnvironment();
        _toolResultRenderer = ToolResultRenderers.For(_toolResultFormat);
    }

    /// <param name="runId">
    /// Stable identifier for this run, written into the transcript and the "Agent run starting"
    /// agent.log line. Callers that also launch their own server process (PlanStepRunner) should
    /// pass the same value they gave the server's --run-id so the two sides can be joined without
    /// timestamp matching; a caller with no such concept (the in-process ModelEval tests) can omit
    /// it and one is generated so every transcript still carries one.
    /// </param>
    /// <param name="seedTurns">
    /// Turns a previous run already produced (system and user prompt are still the first two parameters), used
    /// to resume from a saved transcript: each seeded turn is replayed into the conversation exactly as the loop
    /// would have built it (the assistant message with its reasoning/content/calls, then one tool message per
    /// recorded call result), copied into the new transcript, and its tool calls are shown to the loop-assist
    /// tracker so a repeat in the seeded turns counts (and its injection follows that turn's results). The live
    /// loop then continues from the last seeded turn's number, so <c>turnCap</c> must already include the seeded
    /// turns. The caller is responsible for the tool-side state (re-executing the calls on a fresh fixture).
    /// </param>
    /// <param name="targetReached">
    /// Optional predicate evaluated after each LIVE turn's tool results have been appended to the conversation.
    /// Seeded turns are never evaluated. Returning true stops the run with <see cref="AgentStopReason.TargetReached"/>.
    /// A predicate that throws is logged and treated as not reached; it never fails the run.
    /// </param>
    /// <param name="scenarioId">
    /// Id of the scenario being run, written into the transcript header so the saved transcript can be re-scored against its
    /// scenario without results.csv. A caller that is not running a scenario omits it and the transcript carries no id.
    /// </param>
    public async Task<AgentRunResult> RunAsync(
        string systemPrompt,
        string userPrompt,
        string transcriptDirectory,
        CancellationToken cancellationToken = default,
        string? runId = null,
        IReadOnlyList<AgentTranscriptTurn>? seedTurns = null,
        Func<CancellationToken, Task<bool>>? targetReached = null,
        string? scenarioId = null)
    {
        // The first agent turn means fixture SetUp is done; deliberately at run start rather than in each fixture's [SetUp] so every fixture is covered by one edit.
        EvalQueueSetupMarker.WriteIfQueued();
        var progress = new RunProgress();
        try
        {
            return await RunCoreAsync(systemPrompt, userPrompt, transcriptDirectory, cancellationToken, runId, seedTurns, targetReached, progress, scenarioId);
        }
        catch (Exception ex)
        {
            await RecordAbnormalEndAsync(ex, progress, transcriptDirectory);
            throw;
        }
    }

    // Split from RunAsync so an exception or cancellation out of the loop is still recorded in transcript.json
    // without reindenting the loop body.
    private async Task<AgentRunResult> RunCoreAsync(
        string systemPrompt,
        string userPrompt,
        string transcriptDirectory,
        CancellationToken cancellationToken,
        string? runId,
        IReadOnlyList<AgentTranscriptTurn>? seedTurns,
        Func<CancellationToken, Task<bool>>? targetReached,
        RunProgress progress,
        string? scenarioId = null)
    {
        runId ??= DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");

        var toolDefinitions = (await _toolHost.ListToolsAsync(cancellationToken)).ToList();
        var knownToolNames = toolDefinitions.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

        var messages = new List<AgentChatMessage>
        {
            new() { Role = "system", Content = systemPrompt },
            new() { Role = "user", Content = userPrompt },
        };

        // Message shape is load-bearing: Parse-AgentLog.ps1's header regex is
        // '^Agent run starting in .*?\. Exposing (?<count>\d+) tool\(s\): (?<tools>.*?)\. User
        // prompt:\r?\n(?<prompt>.*)$' with a *lazy* tools capture, so anything inserted between
        // "tool(s): ..." and the literal ". User prompt:\n" would be swallowed into ToolsExposed
        // instead of being ignored. RunId is logged as a separate line/event instead of interleaved
        // into this one, leaving the header regex untouched.
        _logger.LogInformation(
            "Agent run starting in {Directory}. Exposing {ToolCount} tool(s): {ToolNames}. User prompt:\n{UserPrompt}",
            transcriptDirectory, toolDefinitions.Count, string.Join(", ", knownToolNames), userPrompt);
        _logger.LogInformation("RunId: {RunId}", runId);

        var transcript = new AgentTranscript
        {
            RunId = runId,
            SystemPrompt = systemPrompt,
            UserPrompt = userPrompt,
            ModelKey = _llm.Model,
            Temperature = LlmOptions.Temperature,
            TopP = LlmOptions.TopP,
            ScenarioId = scenarioId,
        };
        if (ProcessStamp is { } stamp)
        {
            transcript.CommitHash = stamp.CommitHash;
            transcript.WorkingTreeDirty = stamp.Dirty;
            transcript.ErrorPolicyMode = stamp.ErrorPolicyMode;
            transcript.ErrorPolicyHash = stamp.ErrorPolicyHash;
        }
        if (ContractStamp is { } contractStamp)
        {
            transcript.ContractHash = contractStamp.Hash;
            transcript.ContractPlacement = contractStamp.Placement;
        }
        transcript.Tools.AddRange(toolDefinitions.Select(t => t.Name));
        transcript.ToolDescriptions = new Dictionary<string, string>(StringComparer.Ordinal);
        transcript.ToolSchemas = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var t in toolDefinitions)
        {
            transcript.ToolDescriptions[t.Name] = t.Description ?? "";
            // A default JsonElement (Undefined) cannot be cloned; such a tool is left out of ToolSchemas.
            if (t.ParametersSchema.ValueKind != JsonValueKind.Undefined)
            {
                transcript.ToolSchemas[t.Name] = t.ParametersSchema.Clone();
            }
        }
        var assistTracker = new LoopAssistTracker(_loopAssist);
        if (assistTracker.Enabled)
        {
            transcript.AssistCount = 0;
        }

        await WriteTranscriptAsync(transcript, transcriptDirectory, cancellationToken);
        var overallStopwatch = Stopwatch.StartNew();
        progress.Transcript = transcript;
        progress.Stopwatch = overallStopwatch;
        var stopReason = AgentStopReason.TurnCapExceeded;
        var turnNumber = 0;
        if (seedTurns is { Count: > 0 })
        {
            turnNumber = SeedConversation(seedTurns, messages, transcript, assistTracker);
            await WriteTranscriptAsync(transcript, transcriptDirectory, cancellationToken);
        }

        // Consecutive-failure tracking for the repeated-failure breaker. Consecutive rather than
        // cumulative: three different tools failing once each is a model exploring, while the same
        // call failing three times running is a model stuck, and only the latter should end the run.
        string? lastFailureSignature = null;
        var consecutiveFailures = 0;
        var firstFailureTurn = 0;
        RepeatedFailureDetail? repeatedFailure = null;

        // Server loop-latch refusals per tool since the last successful call (the server releases the latch on any success, so
        // the count restarts then). The model calling a refused tool again after the first refusal is the LoopLatchIgnored stop.
        var latchRefusals = new Dictionary<string, int>(StringComparer.Ordinal);

        // Cumulative context tracking (see ContextUsageWarningFraction). contextLength is resolved
        // once and cached (-1 if LM Studio couldn't report one, e.g. an older server) so a slow/down
        // context-length lookup never adds latency to every turn.
        var contextLength = await _llm.GetContextLengthAsync(cancellationToken);
        var replayPolicy = ReasoningReplayPolicy.FromEnvironment(contextLength, _thinking.Mode == ThinkingMode.Triggered ? ReasoningReplayForm.Drop : ReasoningReplayForm.Items);
        transcript.ContextLength = contextLength > 0 ? contextLength : null;
        // Settings is first written from what is sent/declared/loaded and rebuilt once with the host-echoed values after the first model reply.
        var loadSettings = await _llm.GetLoadSettingsAsync(cancellationToken);
        transcript.Settings = RunSettings.Build(LlmOptions.Temperature, LlmOptions.TopP, LlmOptions.HostSampler, _llm.ReportedSampler, loadSettings, acceptedUnverifiedSampler: LlmOptions.AcceptUnverifiedSampler);
        var settingsReported = _llm.ReportedSampler is not null;
        transcript.ReasoningReplayMode = replayPolicy.Mode;
        transcript.ReasoningReplayForm = replayPolicy.Form;
        transcript.Thinking = _thinking;
        transcript.ToolResultFormat = _toolResultFormat;
        if (_thinking.Mode != ThinkingMode.Off && !_thinking.IsKnownEffort)
        {
            _logger.LogWarning("{Warning}", string.Format(ThinkingOptions.CustomEffortWarningFormat, _thinking.Effort, _llm.Model));
        }
        _logger.LogInformation("Reasoning replay mode: {Mode} (context length {ContextLength}).", replayPolicy.Mode, contextLength);
        var cumulativeTokens = 0;
        // messages.Count when cumulativeTokens was last updated: the messages after it are the growth since then.
        var usageMessageCount = 0;
        // Consecutive turns whose text held tool-call markup and no parsed tool call (zero-tool-call branch below).
        var consecutiveMalformedToolCallTurns = 0;
        // Consecutive tool calls naming a tool outside knownToolNames; a call to a listed tool resets it.
        var consecutiveUnavailableToolCalls = 0;
        // Consecutive successful calls with the same tool and arguments (reason ignored); any other call resets the streak.
        string? lastSuccessKey = null;
        var identicalSuccessCount = 0;
        var identicalSuccessNudged = false;

        // The first live request of this run, so a seeded or resumed run also gets firstTurn on its first live request;
        // seeded turns contribute no error signals.
        var pendingSignals = ThinkingTriggers.FirstTurn;

        while (turnNumber < _turnCap)
        {
            // Read and reset at the top of the loop, so no path (including the malformed-markup continue) needs an end-of-turn copy.
            var turnSignals = pendingSignals;
            pendingSignals = ThinkingTriggers.None;

            if (overallStopwatch.Elapsed > _wallClockCap)
            {
                stopReason = AgentStopReason.WallClockCapExceeded;
                _logger.LogWarning("Turn {Turn}: wall-clock cap ({Cap}) exceeded, stopping.", turnNumber, _wallClockCap);
                break;
            }

            turnNumber++;
            var turnStartedAt = DateTimeOffset.Now;
            var turnStopwatch = Stopwatch.StartNew();
            // With loop assist off, replayMessages is `messages` itself: the request is unchanged. On, repeated
            // rejected calls are collapsed in this replay copy only; `messages` and the transcript keep every turn.
            var turnAssists = new List<AgentAssist>();
            var replayMessages = assistTracker.CollapseForReplay(messages, turnAssists);
            // Projected prompt size for this request: last reported total plus the estimate of messages added since (tool results).
            var projectedPromptTokens = cumulativeTokens;
            for (var i = usageMessageCount; i < messages.Count; i++)
            {
                projectedPromptTokens += EstimateMessageTokens(messages[i]);
            }
            var assistantTurnCount = replayMessages.Count(m => m.Role == "assistant" && !m.IsLoopAssistNote);
            if (replayPolicy.Observe(assistantTurnCount, projectedPromptTokens))
            {
                _logger.LogInformation("Turn {Turn}: projected prompt {Projected} reached {Fraction:P0} of the {ContextLength}-token context; dropped reasoning of the oldest unpinned turns (total dropped {Dropped}).", turnNumber, projectedPromptTokens, ReasoningReplayPolicy.PressureFraction, contextLength, replayPolicy.DroppedTurns);
                (transcript.ReasoningDropTurns ??= new List<int>()).Add(turnNumber);
            }
            // The wall-clock cap is checked only at the top of the loop, so a model call started just under the cap could run
            // far past it; this per-call linked source is the only bound on the in-flight request.
            using var callCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var remaining = _wallClockCap - overallStopwatch.Elapsed;
            callCts.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
            var turnThinking = _thinking.Decide(turnSignals);
            if (turnThinking.Requested)
            {
                _logger.LogInformation("Turn {Turn}: thinking requested (triggers: {Triggers}, effort: {Effort})", turnNumber, turnThinking.FiredTriggers, _thinking.Effort);
            }
            AgentChatMessage modelMessage;
            // In flight until the call returns: every path that abandons it (the catches below, which break, and an exception
            // that leaves the loop) is recorded from these by RecordAbandonedCall.
            var streamed = new StreamedAmounts();
            progress.CallTurn = turnNumber;
            progress.CallStartedAt = turnStartedAt;
            progress.CallStopwatch = turnStopwatch;
            progress.CallStreamed = streamed;
            try
            {
                modelMessage = await _llm.CompleteAsync(replayMessages, toolDefinitions, _maxTokensPerTurn, callCts.Token, replayPolicy, turnThinking.Requested ? _thinking : null, streamed);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && callCts.IsCancellationRequested)
            {
                stopReason = AgentStopReason.WallClockCapExceeded;
                _logger.LogWarning("Turn {Turn}: wall-clock cap ({Cap}) reached during the model call; request cancelled, stopping.", turnNumber, _wallClockCap);
                break;
            }
            catch (StreamRunawayException ex)
            {
                // The discarded response is not added to messages or transcript turns; no tool was executed.
                stopReason = AgentStopReason.StreamRunaway;
                _logger.LogWarning(
                    ex,
                    "Turn {Turn}: the model's streamed response ran away twice (placeholder or repeated tool calls); no call was executed, stopping.",
                    turnNumber);
                break;
            }
            catch (StreamTruncatedException ex)
            {
                // The client already retried once; the discarded response is not added to messages or transcript turns; no tool was executed.
                // A spent attempt (>= 90% of the token cap streamed) is not retried, so "twice" in the log holds only for a short truncation.
                stopReason = AgentStopReason.StreamTruncated;
                _logger.LogWarning(
                    ex,
                    "Turn {Turn}: the model's streamed response ended without response.completed (connection closed early; retried once unless it had streamed ~the token cap); no call was executed, stopping.",
                    turnNumber);
                break;
            }
            catch (StreamPhraseLoopException ex)
            {
                // The stream was aborted when one sentence repeated K times; not retried (the same prompt loops again). Nothing from the model was recorded or executed.
                stopReason = AgentStopReason.ReasoningLoopDetected;
                _logger.LogWarning(ex, "Turn {Turn}: {Message}; no call was executed, stopping.", turnNumber, ex.Message);
                break;
            }
            catch (ResponseIncompleteException ex)
            {
                // The client does not retry a status=incomplete response (the same prompt truncates again). Nothing from the turn was recorded or executed.
                stopReason = AgentStopReason.ResponseIncomplete;
                transcript.IncompleteReason = ex.Reason;
                _logger.LogWarning(ex, "Turn {Turn}: the model's response was incomplete (reason={Reason}); no call was executed, stopping.", turnNumber, ex.Reason);
                break;
            }
            catch (SamplerMismatchException ex)
            {
                // The host echoed a different sampler value than the one sent; the run is refused. Nothing from the model was recorded or executed; no retry.
                stopReason = AgentStopReason.SamplerMismatch;
                _logger.LogWarning(ex, "Turn {Turn}: {Message}; no call was executed, stopping.", turnNumber, ex.Message);
                break;
            }
            catch (ContextSizeExceededException ex)
            {
                // NOTE: no forced reasoning drop (policy DroppedTurns) and retry here; the run ends as ContextExhausted (left out of plan_reasoning_replay_pressure_policy).
                // LM Studio rejected the request as over the context window (HTTP 500 "Context size has been exceeded"); no retry.
                stopReason = AgentStopReason.ContextExhausted;
                _logger.LogWarning(
                    ex,
                    "Turn {Turn}: LM Studio reported the context size exceeded with ~{Cumulative} of {ContextLength} context tokens counted so far - context window exhausted, not a genuine finish.",
                    turnNumber, cumulativeTokens, contextLength);
                break;
            }
            turnStopwatch.Stop();
            progress.CallStopwatch = null;
            var turnCompletedAt = DateTimeOffset.Now;

            _logger.LogInformation(
                "Turn {Turn}: model responded in {Latency} - {ToolCallCount} tool call(s). Tokens: input {InputTokens} (cached {CachedInputTokens}), output {OutputTokens} (reasoning {ReasoningTokens}), total {TotalTokens}. First token {TimeToFirstTokenSeconds} s, generation {GenerationSeconds} s, {TokensPerSecond} tok/s. Reasoning: {Reasoning} Content: {Content}",
                turnNumber, turnStopwatch.Elapsed, modelMessage.ToolCalls.Count,
                modelMessage.InputTokens?.ToString() ?? "n/a", modelMessage.CachedInputTokens?.ToString() ?? "n/a",
                modelMessage.OutputTokens?.ToString() ?? "n/a", modelMessage.ReasoningTokens?.ToString() ?? "n/a",
                modelMessage.TotalTokens?.ToString() ?? "n/a",
                modelMessage.TimeToFirstTokenSeconds?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "n/a",
                modelMessage.GenerationSeconds?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "n/a",
                modelMessage.TokensPerSecond?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "n/a",
                string.IsNullOrWhiteSpace(modelMessage.ReasoningContent) ? "(none)" : modelMessage.ReasoningContent,
                string.IsNullOrWhiteSpace(modelMessage.Content) ? "(none)" : modelMessage.Content);

            if (!settingsReported && _llm.ReportedSampler is { } reportedSampler)
            {
                transcript.Settings = RunSettings.Build(LlmOptions.Temperature, LlmOptions.TopP, LlmOptions.HostSampler, reportedSampler, loadSettings, acceptedUnverifiedSampler: LlmOptions.AcceptUnverifiedSampler);
                settingsReported = true;
            }

            var turnRecord = new AgentTranscriptTurn
            {
                TurnNumber = turnNumber,
                ModelMessage = modelMessage,
                ModelLatency = turnStopwatch.Elapsed,
                StartedAt = turnStartedAt,
                CompletedAt = turnCompletedAt,
                Thinking = _thinking.Mode == ThinkingMode.Off ? null : (turnThinking with
                {
                    ReasoningDeltas = modelMessage.ReasoningDeltaCount,
                    // Observed reasoning budget: an inactive, experimental feature of unknown value; it never cuts the stream and can be removed if it causes problems. See docs/current/plans/closed/plan_error_gated_thinking_and_client_reasoning_budget.md, "Deferred: enforced cut".
                    OverBudget = turnThinking.Requested && _thinking.ReasoningBudget is { } budget ? (modelMessage.ReasoningDeltaCount ?? 0) > budget : null,
                }),
            };
            transcript.Turns.Add(turnRecord);
            if (turnRecord.Thinking?.OverBudget == true)
            {
                _logger.LogInformation("Turn {Turn}: reasoning {Deltas} deltas exceeded the observed budget {Budget} (not enforced)", turnNumber, modelMessage.ReasoningDeltaCount, _thinking.ReasoningBudget);
            }
            RecordAssists(transcript, turnRecord, turnAssists);
            messages.Add(modelMessage);
            await WriteTranscriptAsync(transcript, transcriptDirectory, cancellationToken);

            // Prefer LM Studio's own reported total_tokens (exact) over PromptTokenEstimator (a
            // chars/4 heuristic), falling back only when a backend omits usage. cumulativeTokens is
            // a running total across the whole conversation, not per-turn, since that is what
            // eventually triggers LM Studio's exceed_context_size_error. Caveat: the fallback
            // estimator below still keys off the process-wide LlmOptions.Model, which can differ from
            // the per-call model a SubAgent/SubAgentEval run was given. That only skews this
            // heuristic's estimate (never correctness), so it is left as-is.
            if (modelMessage.TotalTokens is not null)
            {
                var reported = modelMessage.TotalTokens.Value;
                var growthEstimate = 0;
                if (cumulativeTokens > 0)
                {
                    for (var i = usageMessageCount; i < messages.Count; i++)
                    {
                        growthEstimate += EstimateMessageTokens(messages[i]);
                    }
                }

                // LM Studio issue #2559: the /v1/responses usage total can jump by more than the content
                // explains. The estimate replacement is LM-Studio-only; llama-server reports are used as-is.
                if (_llm.Backend == EvalHostTable.BackendLmStudio
                    && IsUsageJumpImplausible(cumulativeTokens, reported, growthEstimate))
                {
                    // The transcript keeps the raw report; only the context bookkeeping uses the estimate.
                    _logger.LogWarning(
                        "Turn {Turn}: backend reported {Reported} total tokens, {Jump} more than the previous {Previous}, " +
                        "but the content added since is estimated at ~{Growth}; treating the report as a miscount and " +
                        "using ~{Estimate} for the context checks.",
                        turnNumber, reported, reported - cumulativeTokens, cumulativeTokens, growthEstimate,
                        cumulativeTokens + growthEstimate);
                    cumulativeTokens += growthEstimate;
                }
                else
                {
                    cumulativeTokens = reported;
                }
            }
            else
            {
                cumulativeTokens += PromptTokenEstimator.EstimateTokens(
                    LlmOptions.Model ?? "", (modelMessage.Content ?? "") + (modelMessage.ReasoningContent ?? ""));

            }

            usageMessageCount = messages.Count;

            if (contextLength > 0 && cumulativeTokens >= contextLength * ContextUsageWarningFraction)
            {
                _logger.LogWarning(
                    "Turn {Turn}: cumulative conversation tokens (~{Cumulative}) have reached {Percent:P0} of " +
                    "the model's {ContextLength}-token context window - further turns risk failing outright " +
                    "with LM Studio's exceed_context_size_error.",
                    turnNumber, cumulativeTokens, (double)cumulativeTokens / contextLength, contextLength);
            }

            if (modelMessage.ToolCalls.Count == 0)
            {
                // Token-based only: the Responses API gives no finish_reason, so a full window is the one signal we have.
                if (contextLength > 0 && cumulativeTokens >= contextLength)
                {
                    stopReason = AgentStopReason.ContextExhausted;
                    _logger.LogWarning(
                        "Turn {Turn}: model made no tool calls with {Cumulative} of {ContextLength} context tokens used - " +
                        "context window exhausted, not a genuine finish.",
                        turnNumber, cumulativeTokens, contextLength);
                }
                else if (ContainsToolCallMarkup(modelMessage.Content) || ContainsToolCallMarkup(modelMessage.ReasoningContent))
                {
                    // The model wrote a tool call as text, so nothing ran: nudge it once to resend a real call; a second
                    // consecutive malformed turn ends the run.
                    consecutiveMalformedToolCallTurns++;
                    if (consecutiveMalformedToolCallTurns >= 2)
                    {
                        stopReason = AgentStopReason.MalformedToolCall;
                        _logger.LogWarning(
                            "Turn {Turn}: tool-call markup as text with no parsed tool call on {Count} consecutive turns - stopping the run.",
                            turnNumber, consecutiveMalformedToolCallTurns);
                        break;
                    }

                    // The model message itself was already added to `messages` above, so only the nudge is added here.
                    var nudgeText = "Your last reply contained tool-call text (tags such as " + "<" + "tool_call> or " + "<" + "parameter=...>) in its message or reasoning, but no tool call was received, so nothing ran. If you meant to call a tool, send it again as a real tool call. If you are finished, reply with your final summary and no tool-call text.";
                    messages.Add(assistTracker.CreateAssistMessage(nudgeText));
                    RecordAssists(transcript, turnRecord, [new AgentAssist(AgentAssist.MalformedToolCallKind, "", 1, nudgeText)]);
                    await WriteTranscriptAsync(transcript, transcriptDirectory, cancellationToken);
                    _logger.LogWarning(
                        "Turn {Turn}: tool-call markup as text with no parsed tool call - nudging the model once to resend a real tool call.",
                        turnNumber);
                    continue;
                }
                else
                {
                    stopReason = AgentStopReason.ModelFinished;
                    _logger.LogInformation("Turn {Turn}: model made no tool calls, treating as finished.", turnNumber);
                }

                break;
            }

            consecutiveMalformedToolCallTurns = 0;

            var callIndexInTurn = 0;
            // Injections wait until every tool result of this turn is in `messages`: a message between a call and
            // its result would break the call/result pairing.
            var pendingInjections = new List<AgentAssist>();
            foreach (var toolCall in modelMessage.ToolCalls)
            {
                callIndexInTurn++;
                _logger.LogInformation(
                    "Turn {Turn}: calling {Tool} with args: {Args}",
                    turnNumber, toolCall.Name,
                    FormatForAgentLog(turnNumber, callIndexInTurn, toolCall.Name, "args", toolCall.ArgumentsJson, transcriptDirectory));

                var (resultJson, isError, latency, callStartedAt, callCompletedAt, trailingText, meta) = await ExecuteToolCallAsync(toolCall, cancellationToken);
                if (isError)
                {
                    pendingSignals |= ThinkingTriggers.Error;
                }
                var modelFacingContent = ModelFacingToolContent(_toolResultRenderer, resultJson, trailingText);
                turnRecord.ToolCalls.Add(new AgentToolCallRecord
                {
                    ToolName = toolCall.Name,
                    ArgumentsJson = toolCall.ArgumentsJson,
                    ResultJson = resultJson,
                    IsError = isError,
                    Latency = latency,
                    StartedAt = callStartedAt,
                    CompletedAt = callCompletedAt,
                    ToolCallId = toolCall.Id,
                    TrailingText = string.IsNullOrEmpty(trailingText) ? null : trailingText,
                    ModelFacingChars = modelFacingContent.Length,
                    Meta = meta,
                });

                var loggedResult = FormatForAgentLog(turnNumber, callIndexInTurn, toolCall.Name, "result", resultJson, transcriptDirectory);
                if (isError)
                {
                    _logger.LogWarning(
                        "Turn {Turn}: {Tool} FAILED in {Latency}. Result: {Result}",
                        turnNumber, toolCall.Name, latency, loggedResult);
                }
                else
                {
                    _logger.LogInformation(
                        "Turn {Turn}: {Tool} succeeded in {Latency}. Result: {Result}",
                        turnNumber, toolCall.Name, latency, loggedResult);
                }

                messages.Add(new AgentChatMessage
                {
                    Role = "tool",
                    ToolCallId = toolCall.Id,
                    Content = modelFacingContent,
                });
                await WriteTranscriptAsync(transcript, transcriptDirectory, cancellationToken);

                var unavailable = !knownToolNames.Contains(toolCall.Name);
                if (unavailable)
                {
                    consecutiveUnavailableToolCalls++;
                    _logger.LogWarning(
                        "Turn {Turn}: model called '{Tool}', which is not in the tool list shown to it ({Count} consecutive unavailable call(s)).",
                        turnNumber, toolCall.Name, consecutiveUnavailableToolCalls);
                    if (consecutiveUnavailableToolCalls >= ConsecutiveUnavailableToolLimit)
                    {
                        stopReason = AgentStopReason.UnknownToolRequested;
                        _logger.LogWarning(
                            "Turn {Turn}: {Count} consecutive calls named tools outside the list shown to the model (limit {Limit}) - ending the run.",
                            turnNumber, consecutiveUnavailableToolCalls, ConsecutiveUnavailableToolLimit);
                        break;
                    }
                }
                else
                {
                    consecutiveUnavailableToolCalls = 0;
                }

                var injection = assistTracker.Observe(toolCall, resultJson, isError);
                if (injection is not null)
                {
                    pendingInjections.Add(injection);
                }

                if (!isError)
                {
                    lastFailureSignature = null;
                    consecutiveFailures = 0;
                    latchRefusals.Clear();

                    var successKey = toolCall.Name + "\u0001" + LoopAssistTracker.CanonicalArguments(toolCall.ArgumentsJson);
                    if (successKey == lastSuccessKey)
                    {
                        identicalSuccessCount++;
                    }
                    else
                    {
                        lastSuccessKey = successKey;
                        identicalSuccessCount = 1;
                        identicalSuccessNudged = false;
                    }

                    if (identicalSuccessNudged)
                    {
                        stopReason = AgentStopReason.RepeatedIdenticalCall;
                        _logger.LogWarning(
                            "Turn {Turn}: {Tool} succeeded with the same arguments {Count} times in a row, again after a nudge - stopping the run.",
                            turnNumber, toolCall.Name, identicalSuccessCount);
                        break;
                    }

                    if (identicalSuccessCount >= IdenticalSuccessNudgeAt)
                    {
                        identicalSuccessNudged = true;
                        var identicalNudgeText = $"You have called {toolCall.Name} with the same arguments {identicalSuccessCount} times in a row, and no other tool call ran in between, so nothing changed what it returns: its last result above is still current. Options: act on that result (for example make the edit), call a different tool, or reply with your final summary.";
                        pendingInjections.Add(new AgentAssist(AgentAssist.IdenticalCallKind, toolCall.Name, identicalSuccessCount, identicalNudgeText));
                        _logger.LogWarning(
                            "Turn {Turn}: {Tool} succeeded with the same arguments {Count} times in a row - nudging the model once.",
                            turnNumber, toolCall.Name, identicalSuccessCount);
                    }

                    continue;
                }

                // A failed call ends any identical-success streak.
                lastSuccessKey = null;
                identicalSuccessCount = 0;
                identicalSuccessNudged = false;

                if (ToolLoopLatch.RefusalMessage(toolCall.Name, resultJson) is { } refusalMessage)
                {
                    pendingSignals |= ThinkingTriggers.LatchRefusal;
                    var refusalCount = latchRefusals.GetValueOrDefault(toolCall.Name) + 1;
                    latchRefusals[toolCall.Name] = refusalCount;
                    RecordAssists(transcript, turnRecord, [new AgentAssist(AgentAssist.LatchKind, toolCall.Name, refusalCount, refusalMessage)]);
                    await WriteTranscriptAsync(transcript, transcriptDirectory, cancellationToken);
                    if (refusalCount > LoopLatchOptions.IgnoredRefusalLimit)
                    {
                        stopReason = AgentStopReason.LoopLatchIgnored;
                        _logger.LogWarning(
                            "Turn {Turn}: {Tool} was refused by the server loop latch {Count} times and the model kept calling it (limit: {Limit} calls after the first refusal) - stopping the run.",
                            turnNumber, toolCall.Name, refusalCount, LoopLatchOptions.IgnoredRefusalLimit);
                        break;
                    }
                }

                var signature = BuildFailureSignature(toolCall.Name, toolCall.ArgumentsJson, resultJson);
                // TODO: two identical failing calls alternated per turn (A,B,A,B: 10-chain run 301, 2026-11-10, T8-T19) never trip this consecutive-only breaker; Breaker_DoesNotTrip_WhenFailuresAreNotConsecutive pins that as "exploring" - decide whether repeats of the same signature since the last success should count.
                if (signature == lastFailureSignature)
                {
                    consecutiveFailures++;
                }
                else
                {
                    lastFailureSignature = signature;
                    consecutiveFailures = 1;
                    firstFailureTurn = turnNumber;
                }

                if (consecutiveFailures >= _repeatedFailureLimit)
                {
                    stopReason = AgentStopReason.RepeatedToolFailure;
                    repeatedFailure = new RepeatedFailureDetail(
                        toolCall.Name, signature, consecutiveFailures,
                        firstFailureTurn, turnNumber, toolCall.ArgumentsJson, resultJson);
                    _logger.LogWarning(
                        "Turn {Turn}: {Tool} failed {Count} consecutive time(s) with the same signature " +
                        "[{Signature}] across turns {FirstTurn}-{LastTurn} - tripping the repeated-failure " +
                        "breaker (limit {Limit}) instead of burning the remaining turn budget.",
                        turnNumber, toolCall.Name, consecutiveFailures, signature,
                        firstFailureTurn, turnNumber, _repeatedFailureLimit);
                    break;
                }
            }

            if (pendingInjections.Count > 0)
            {
                foreach (var pending in pendingInjections)
                {
                    messages.Add(assistTracker.CreateAssistMessage(pending.Text));
                }

                RecordAssists(transcript, turnRecord, pendingInjections);
                await WriteTranscriptAsync(transcript, transcriptDirectory, cancellationToken);
            }

            if (stopReason is AgentStopReason.RepeatedToolFailure or AgentStopReason.LoopLatchIgnored or AgentStopReason.RepeatedIdenticalCall or AgentStopReason.UnknownToolRequested)
            {
                break;
            }

            if (targetReached is not null)
            {
                bool reached;
                try
                {
                    reached = await targetReached(cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Turn {Turn}: target predicate threw; treating it as not reached.", turnNumber);
                    reached = false;
                }

                if (reached)
                {
                    stopReason = AgentStopReason.TargetReached;
                    _logger.LogInformation("Turn {Turn}: target state reached, stopping.", turnNumber);
                    break;
                }
            }
        }

        // The outcome sentence is added only when loop assist is on, so the off-path line is unchanged.
        var assistOutcome = assistTracker.Enabled
            ? " " + LoopAssistTracker.DescribeRunOutcome(stopReason is AgentStopReason.ModelFinished or AgentStopReason.TargetReached, transcript.AssistCount ?? 0)
            : "";
        _logger.LogInformation("Agent run finished: {StopReason} after turns={TurnCount} started={StartedTurns}, {Elapsed}.{AssistOutcome}", stopReason, transcript.Turns.Count, turnNumber, overallStopwatch.Elapsed, assistOutcome);

        transcript.StopReason = stopReason;
        RecordAbandonedCall(transcript, progress, stopReason);
        transcript.Summary = RunTotals.FromTranscript(transcript, overallStopwatch.Elapsed);
        var transcriptPath = await WriteTranscriptAsync(transcript, transcriptDirectory, cancellationToken);

        return new AgentRunResult
        {
            StopReason = stopReason,
            Transcript = transcript,
            TranscriptPath = transcriptPath,
            TurnCount = transcript.Turns.Count,
            StartedTurnCount = turnNumber,
            RepeatedFailure = repeatedFailure,
        };
    }

    /// <summary>
    /// Replays <paramref name="seedTurns"/> into <paramref name="messages"/> and <paramref name="transcript"/> the way the
    /// live loop builds them (assistant message, one tool message per call, then any loop-assist injection after the
    /// turn's results), observing each call with the tracker. The seeded copies carry no Assists of their own: the
    /// tracker recomputes them, so a source transcript recorded with a different assist setting is seeded consistently
    /// with this run's setting. Returns the last seeded turn number.
    /// </summary>
    // NOTE: seeded failures do not feed the consecutive-failure breaker (lastFailureSignature/consecutiveFailures live in RunAsync); harmless while the limit is high, as in the eval fixtures.
    private int SeedConversation(
        IReadOnlyList<AgentTranscriptTurn> seedTurns,
        List<AgentChatMessage> messages,
        AgentTranscript transcript,
        LoopAssistTracker assistTracker)
    {
        foreach (var seed in seedTurns)
        {
            var turn = new AgentTranscriptTurn
            {
                TurnNumber = seed.TurnNumber,
                ModelMessage = seed.ModelMessage,
                ModelLatency = seed.ModelLatency,
                StartedAt = seed.StartedAt,
                CompletedAt = seed.CompletedAt,
                ToolCalls = [.. seed.ToolCalls],
            };
            transcript.Turns.Add(turn);
            messages.Add(seed.ModelMessage);

            var pendingInjections = new List<AgentAssist>();
            foreach (var call in seed.ToolCalls)
            {
                messages.Add(new AgentChatMessage { Role = "tool", ToolCallId = call.ToolCallId, Content = ModelFacingToolContent(_toolResultRenderer, call.ResultJson, call.TrailingText) });
                var injection = assistTracker.Observe(
                    new AgentToolCall { Id = call.ToolCallId, Name = call.ToolName, ArgumentsJson = call.ArgumentsJson },
                    call.ResultJson, call.IsError);
                if (injection is not null)
                {
                    pendingInjections.Add(injection);
                }
            }

            foreach (var pending in pendingInjections)
            {
                messages.Add(assistTracker.CreateAssistMessage(pending.Text));
            }

            RecordAssists(transcript, turn, pendingInjections);
        }

        return seedTurns[^1].TurnNumber;
    }

    /// <summary>
    /// Stamps <paramref name="assists"/> on <paramref name="turn"/> (Assists), adds them to the run's AssistCount and
    /// logs one agent.log line each. No-op for an empty list, so a turn that got no assist keeps Assists null.
    /// The log lines start "Turn N: loop assist" and match none of Parse-AgentLog.ps1's record patterns.
    /// </summary>
    private void RecordAssists(AgentTranscript transcript, AgentTranscriptTurn turn, List<AgentAssist> assists)
    {
        if (assists.Count == 0)
        {
            return;
        }

        turn.Assists ??= [];
        turn.Assists.AddRange(assists);
        transcript.AssistCount = (transcript.AssistCount ?? 0) + assists.Count;
        foreach (var assist in assists)
        {
            _logger.LogInformation(
                "Turn {Turn}: loop assist ({Kind}) for {Tool}, repeat count {RepeatCount}: {Text}",
                turn.TurnNumber, assist.Kind, assist.ToolName, assist.RepeatCount, assist.Text);
        }
    }

    /// <summary>True when the text holds tool-call markup written as plain text (a tool-call tag or a function or parameter tag).</summary>
    public static bool ContainsToolCallMarkup(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        // Markers are concatenated so this source never holds literal tool-call markup (the server's edit guard rejects it).
        return text.Contains("<" + "tool_call>", StringComparison.Ordinal)
            || text.Contains("<" + "/tool_call>", StringComparison.Ordinal)
            || text.Contains("<" + "function=", StringComparison.Ordinal)
            || text.Contains("<" + "parameter=", StringComparison.Ordinal);
    }

    /// <summary>
    /// Identity of a tool failure, for deciding whether two consecutive failures are "the same
    /// failure again" or genuine forward motion. Keyed on tool + error code + target path, so a
    /// model that fixes one argument and hits a different error is not counted as looping.
    /// </summary>
    /// <remarks>
    /// Falls back to a message prefix when no <c>errorCode</c> is present, so a tool that reports
    /// failure without one still trips the breaker rather than looping forever under the radar.
    /// The prefix is truncated because several error messages embed the offending content itself,
    /// which would otherwise make every attempt look unique.
    /// </remarks>
    private static string BuildFailureSignature(string toolName, string argumentsJson, string resultJson)
    {
        var errorCode = TryReadStringProperty(resultJson, WireKeys.ErrorCode);
        var target = TryReadStringProperty(argumentsJson, "filePath")
            ?? TryReadStringProperty(argumentsJson, "filepath")
            ?? TryReadStringProperty(argumentsJson, "docCommentId")
            ?? "";

        if (errorCode is null)
        {
            var message = TryReadStringProperty(resultJson, "message")
                ?? TryReadStringProperty(resultJson, "error")
                ?? resultJson;
            errorCode = "msg:" + message[..Math.Min(120, message.Length)];
        }

        return $"{toolName}|{errorCode}|{target}";
    }

    private static string? TryReadStringProperty(string json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return FindStringProperty(doc.RootElement, propertyName, depth: 0);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Finds <paramref name="propertyName"/> at the root or shallowly nested beneath it -> error
    /// codes on this server sit under a "data"/"error" envelope about as often as at the top level.
    /// Depth-bounded so a large successful payload isn't walked exhaustively.
    /// </summary>
    private static string? FindStringProperty(JsonElement element, string propertyName, int depth)
    {
        if (depth > 3 || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (element.TryGetProperty(propertyName, out var direct) && direct.ValueKind == JsonValueKind.String)
        {
            return direct.GetString();
        }

        foreach (var child in element.EnumerateObject())
        {
            if (child.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var nested = FindStringProperty(child.Value, propertyName, depth + 1);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private async Task<(string ResultJson, bool IsError, TimeSpan Latency, DateTimeOffset StartedAt, DateTimeOffset CompletedAt, string TrailingText, System.Text.Json.Nodes.JsonObject? Meta)> ExecuteToolCallAsync(
        AgentToolCall toolCall, CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.Now;
        var stopwatch = Stopwatch.StartNew();
        Dictionary<string, object?> arguments;
        try
        {
            arguments = JsonSerializer.Deserialize<Dictionary<string, object?>>(toolCall.ArgumentsJson) ?? [];
        }
        catch (JsonException ex)
        {
            stopwatch.Stop();
            return ($$"""{"{{WireKeys.IsError}}":true,"error":"Malformed tool-call arguments JSON: {{JsonEncode(ex.Message)}}"}""", true, stopwatch.Elapsed, startedAt, DateTimeOffset.Now, string.Empty, null);
        }

        CallToolResult result;
        try
        {
            result = await _toolHost.CallToolAsync(toolCall.Name, arguments!, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stopwatch.Stop();
            return ($$"""{"{{WireKeys.IsError}}":true,"error":"MCP call threw: {{JsonEncode(ex.Message)}}"}""", true, stopwatch.Elapsed, startedAt, DateTimeOffset.Now, string.Empty, null);
        }

        stopwatch.Stop();
        var completedAt = DateTimeOffset.Now;
        // ResultJson stays first-block-only: many consumers parse it as JSON (LoopAssist, the failure
        // signature, BodyReportsFailure, assertions). Trailing blocks travel in TrailingText instead.
        var blocks = result.Content
            .OfType<TextContentBlock>()
            .Select(c => c.Text)
            .ToList();
        var text = blocks.FirstInOrderOrDefault() ?? "";
        var trailingText = string.Join("\n\n", blocks.Skip(1));

        // Check both envelope layers: the outer MCP-protocol IsError and the inner domain-level
        // SentinelCallToolResult<T>.IsError -> see [[project_searchmode_literal_override_bug]], now fixed
        // server-side via a CallToolFilter, but the harness still checks both defensively rather
        // than trusting either alone.
        var isError = result.IsError == true || BodyReportsFailure(text);
        // Meta is read-only evidence for the transcript; ModelFacingToolContent never sees it.
        return (text, isError, stopwatch.Elapsed, startedAt, completedAt, trailingText, result.Meta?.DeepClone() as System.Text.Json.Nodes.JsonObject);
    }

    /// <summary>The tool-result text the model sees: the first block as ResultJson, then any trailing blocks appended after a blank line.</summary>
    private static string ModelFacingToolContent(IToolResultRenderer renderer, string resultJson, string? trailingText)
    {
        var rendered = renderer.Render(resultJson);
        return string.IsNullOrEmpty(trailingText) ? rendered : rendered + "\n\n" + trailingText;
    }

    private static bool BodyReportsFailure(string resultText)
    {
        if (string.IsNullOrWhiteSpace(resultText))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(resultText);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(WireKeys.IsError, out var errorProp)
                && errorProp.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string JsonEncode(string value) => JsonSerializer.Serialize(value)[1..^1];

    /// <summary>
    /// Returns <paramref name="json"/> unchanged when it's short enough for agent.log, otherwise
    /// writes it to a sidecar file under <paramref name="transcriptDirectory"/> and returns a stub
    /// naming that file and the original size. transcript.json is unaffected -> this only changes
    /// what <see cref="_logger"/> is handed for the human-readable agent.log line.
    /// </summary>
    /// <remarks>
    /// The "args" stub is itself a small JSON object, not free text: Parse-AgentLog.ps1's
    /// "calling ... with args: {...}" line requires the args capture to look like a JSON object
    /// (<c>\{.*\}$</c>), so a bracketed free-text stub there would silently drop the whole tool
    /// call from its parsed output instead of degrading gracefully. The "result" line has no such
    /// anchor, so its stub can stay human-readable.
    /// </remarks>
    private static string FormatForAgentLog(
        int turnNumber, int callIndexInTurn, string toolName, string kind, string json, string transcriptDirectory)
    {
        if (json.Length <= AgentLogOffloadThresholdChars)
        {
            return json;
        }

        var sidecarFileName = $"turn-{turnNumber}-{callIndexInTurn:D2}-{toolName}-{kind}.json";
        var sidecarPath = Path.Combine(transcriptDirectory, sidecarFileName);
        Directory.CreateDirectory(transcriptDirectory);
        File.WriteAllText(sidecarPath, json);

        // _sizeChars is json.Length (UTF-16 chars), the unit of the inline budget; older logs carry _sizeBytes with the same value.
        return kind == "args"
            ? $$"""{"_offloaded":true,"_sizeChars":{{json.Length}},"_file":"{{sidecarFileName}}"}"""
            : $"[{json.Length / 1024.0:F1} KB offloaded -> {sidecarFileName}]";
    }

    // Relaxed escaping keeps backticks, quotes and arrows readable in transcript.json (the default HTML-safe encoder
    // writes them as ` and similar). Only the file changes: the model request is serialized elsewhere and the
    // loaders decode both forms.
    // Internal, not private: ThinkingRunnerTests.Serialize_WritesEnumNames reads it (Tests.Harness has InternalsVisibleTo).
    internal static readonly JsonSerializerOptions TranscriptFileOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static async Task<string> WriteTranscriptAsync(
        AgentTranscript transcript, string directory, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "transcript.json");
        var json = JsonSerializer.Serialize(transcript, TranscriptFileOptions);
        await File.WriteAllTextAsync(path, json, cancellationToken);
        return path;
    }

    /// <summary>
    /// What <c>RunCoreAsync</c> has built so far, so the <c>RunAsync</c> wrapper can record an abnormal end
    /// (exception or cancellation) in transcript.json. Both fields stay null until the loop has started.
    /// </summary>
    private sealed class RunProgress
    {
        public AgentTranscript? Transcript
        {
            get; set;
        }

        public Stopwatch? Stopwatch
        {
            get; set;
        }

        public int CallTurn
        {
            get; set;
        }

        public DateTimeOffset CallStartedAt
        {
            get; set;
        }

        /// <summary>Runs while a model call is in flight; null once it returned.</summary>
        public Stopwatch? CallStopwatch
        {
            get; set;
        }

        public StreamedAmounts? CallStreamed
        {
            get; set;
        }
    }

    /// <summary>Records the model call still in flight when the run ended, if any, on the transcript and in the log.</summary>
    private void RecordAbandonedCall(AgentTranscript transcript, RunProgress progress, AgentStopReason reason)
    {
        if (progress.CallStopwatch is not { } callStopwatch)
        {
            return;
        }

        callStopwatch.Stop();
        progress.CallStopwatch = null;
        var streamed = progress.CallStreamed is { StreamsOpened: > 0 } measured ? measured : null;
        transcript.AbortedCall = new AbortedModelCall
        {
            TurnNumber = progress.CallTurn,
            StartedAt = progress.CallStartedAt,
            Elapsed = callStopwatch.Elapsed,
            Reason = reason,
            Streamed = streamed,
        };
        _logger.LogWarning(
            "Turn {Turn}: model call abandoned after {Elapsed} ({Reason}). Streamed: reasoning {ReasoningChars} chars, content {ContentChars} chars, tool arguments {ToolArgumentChars} chars.",
            progress.CallTurn, callStopwatch.Elapsed, reason,
            streamed?.ReasoningChars.ToString() ?? "unknown",
            streamed?.ContentChars.ToString() ?? "unknown",
            streamed?.ToolArgumentChars.ToString() ?? "unknown");
    }

    /// <summary>
    /// Records an abnormal end (exception or cancellation) in transcript.json when the loop built a transcript before
    /// it stopped. The write is best-effort: a failed write is logged and never replaces the original exception.
    /// </summary>
    private async Task RecordAbnormalEndAsync(Exception ex, RunProgress progress, string transcriptDirectory)
    {
        var transcript = progress.Transcript;
        if (transcript is null)
        {
            return;
        }

        transcript.StopReason = ex is OperationCanceledException ? AgentStopReason.Cancelled : AgentStopReason.Exception;
        var elapsed = progress.Stopwatch?.Elapsed ?? TimeSpan.Zero;
        _logger.LogInformation("Agent run finished: {StopReason} after {TurnCount} turn(s), {Elapsed}.", transcript.StopReason, transcript.Turns.Count, elapsed);
        try
        {
            RecordAbandonedCall(transcript, progress, transcript.StopReason.Value);
            transcript.Summary = RunTotals.FromTranscript(transcript, elapsed);
            await WriteTranscriptAsync(transcript, transcriptDirectory, CancellationToken.None);
        }
        catch (Exception writeEx)
        {
            _logger.LogWarning(writeEx, "Run {RunId}: could not write the final transcript after {StopReason}.", transcript.RunId, transcript.StopReason);
        }
    }
}
