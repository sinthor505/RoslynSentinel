using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Common.Llm;

namespace RoslynSentinel.Common;

/// <summary>
/// Multi-turn, tool-calling LM Studio client for the model-eval harness. Distinct from
/// <see cref="ILlmClient"/>/<c>LmStudioClient</c> (single-turn, plain text, used by BulkComment) ->
/// this client sends the full running message history plus an OpenAI-style <c>tools</c> array on
/// every call and returns whatever the model responded with (prose, tool calls, or both), leaving
/// all looping/dispatch to <see cref="ModelAgentRunner"/>.
///
/// Talks to the OpenAI-compatible <c>/v1/responses</c> endpoint (not <c>/v1/chat/completions</c>)
/// with <c>stream: true</c>, so it works against any Responses-API-compatible server, not just LM
/// Studio. Streaming gives two things <c>/v1/chat/completions</c> doesn't: reasoning content
/// surfaced as its own typed output item (rather than mixed into or absent from the message text),
/// and live per-turn progress logged as tokens arrive instead of one silent block until the whole
/// turn completes.
/// </summary>
public sealed class LmStudioAgentClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<LmStudioAgentClient> _logger;
    private readonly ILogger _streamLogger;

    /// <summary>Logger category of the per-delta lines (reasoning and content), so a host can filter them from its console alone while agent.log keeps them.</summary>
    public const string StreamLogCategory = "RoslynSentinel.AgentLoop.Stream";

    /// <summary>The LM Studio model key this client targets (the per-instance value passed to the constructor).</summary>
    public string Model
    {
        get;
    }

    /// <summary>
    /// The backend of the host this client talks to, from <see cref="EvalHostTable.BackendFor(string)"/>:
    /// <see cref="EvalHostTable.BackendLmStudio"/> or <see cref="EvalHostTable.BackendLlamaServer"/>. Per
    /// instance, not read from the static <see cref="LlmOptions.BaseUrl"/>, so clients aimed at different hosts
    /// in one process each keep their own answer.
    /// </summary>
    public string Backend
    {
        get;
    }

    private readonly Task _loadedModelStatusCheck;
    private readonly SemaphoreSlim _contextLengthLock = new(1, 1);
    private int _cachedContextLength;
    private ModelLoadSettings? _cachedLoadSettings;

    /// <summary>
    /// The sampler values LM Studio echoed in the FIRST completed response of this client; null until a response
    /// that echoed at least one of temperature/top_p/presence_penalty/frequency_penalty arrives.
    /// </summary>
    public SamplerSettings? ReportedSampler
    {
        get; private set;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Consecutive byte-identical tool calls (same name and arguments) in one streamed response that count as a runaway.</summary>
    public const int StreamRunawayIdenticalCallLimit = 3;

    /// <summary>Tool calls in one streamed response above which the response counts as a runaway; other runs peak at 4.</summary>
    public const int StreamRunawayToolCallLimit = 24;

    /// <summary>Event of the warning logged when streamed tool-call arguments repeat one line; the stream is not aborted.</summary>
    public static readonly EventId ToolArgumentRepetitionEvent = new(4101, "ToolArgumentRepetition");

    /// <param name="httpClient">Pre-configured client whose BaseAddress points at the LM Studio /v1/ root.</param>
    /// <param name="model">
    /// The LM Studio model name this client targets. Required and per-instance, deliberately NOT read
    /// from the process-wide static <see cref="LlmOptions.Model"/>: that static is set once at
    /// startup and cannot serve callers (SubAgent/SubAgentEval) that each need a different model per
    /// call from inside one long-lived server process, nor survive two such calls running concurrently.
    /// </param>
    /// <param name="logger">Logger for the client's own diagnostics.</param>
    /// <param name="streamLogger">Logger (category <see cref="StreamLogCategory"/>) for the per-delta lines; null uses <paramref name="logger"/>.</param>
    public LmStudioAgentClient(HttpClient httpClient, string model, ILogger<LmStudioAgentClient> logger, ILogger? streamLogger = null)
    {
        _httpClient = httpClient;
        _logger = logger;
        _streamLogger = streamLogger ?? logger;
        Model = string.IsNullOrWhiteSpace(model)
            ? throw new ArgumentException(
                "model must be a non-empty LM Studio model name (the name of the loaded model, as shown by LM Studio).",
                nameof(model))
            : model;

        Backend = httpClient.BaseAddress is { } baseAddress
            ? EvalHostTable.BackendFor(baseAddress.ToString())
            : EvalHostTable.BackendLmStudio;

        _logger.LogInformation("LM Studio agent client targeting model {Model} at {BaseAddress}", Model, httpClient.BaseAddress);
        _loadedModelStatusCheck = LogLoadedModelStatusAsync();
    }

    /// <summary>
    /// Best-effort startup check against LM Studio's native REST API (<c>/api/v1/models</c>, not the
    /// OpenAI-compat <c>/v1/models</c> -> only the native one reports which models are actually
    /// loaded right now vs merely downloaded, see reference_lmstudio_loaded_models_endpoint) so a run
    /// against the wrong/unloaded model shows up as the first line of agent.log instead of only being
    /// discoverable after the fact. Never throws -> a failed check is logged and otherwise ignored, it
    /// must not block or fail the run over a diagnostic nicety. Kicked off (not awaited) from the
    /// constructor -> a constructor can't be async -> and awaited by <see cref="CompleteOnceAsync"/>
    /// before the first real request, so it never delays DI construction but still guarantees its
    /// log line lands before anything else.
    /// </summary>
    private async Task LogLoadedModelStatusAsync()
    {
        try
        {
            if (Backend == EvalHostTable.BackendLlamaServer)
            {
                using var listed = await _httpClient.GetAsync("models");
                var listedText = await listed.Content.ReadAsStringAsync();
                if (!listed.IsSuccessStatusCode)
                {
                    _logger.LogWarning(
                        "Could not verify loaded model via {Url} ({StatusCode}); proceeding without confirmation.",
                        new Uri(_httpClient.BaseAddress!, "models"), listed.StatusCode);
                    return;
                }

                var models = LlamaServerModels.Parse(listedText);
                var listedEntry = LlamaServerModels.FindListed(models, Model);
                if (LlamaServerModels.FindLoaded(models, Model) is not null)
                {
                    _logger.LogInformation("Confirmed {Model} is loaded on llama-server.", Model);
                }
                else if (listedEntry is { Loaded: false })
                {
                    _logger.LogWarning(
                        "Configured model {Model} is listed by llama-server but not loaded - requests will fail until it is loaded.",
                        Model);
                }
                else if (listedEntry is { Loaded: null })
                {
                    _logger.LogInformation(
                        "Configured model {Model} is listed by llama-server, which reports no load state for it.",
                        Model);
                }
                else
                {
                    _logger.LogWarning(
                        "Configured model {Model} was not found in llama-server's model list at all - check ROSLYNSENTINEL_LLM_MODEL/--llm-model for a typo.",
                        Model);
                }

                return;
            }

            var modelsUrl = new Uri(_httpClient.BaseAddress!, "../api/v1/models");
            using var response = await _httpClient.GetAsync(modelsUrl);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Could not verify loaded model via {Url} ({StatusCode}); proceeding without confirmation.",
                    modelsUrl, response.StatusCode);
                return;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var match = doc.RootElement.GetProperty("models").EnumerateArray()
                .FirstInOrderOrDefault(m => string.Equals(
                    m.TryGetProperty("key", out var k) ? k.GetString() : null, Model, StringComparison.Ordinal));

            if (match.ValueKind != JsonValueKind.Object)
            {
                _logger.LogWarning(
                    "Configured model {Model} was not found in LM Studio's model list at all - check ROSLYNSENTINEL_LLM_MODEL/--llm-model for a typo.",
                    Model);
            }
            else if (!match.TryGetProperty("loaded_instances", out var instances) || instances.GetArrayLength() == 0)
            {
                _logger.LogWarning(
                    "Configured model {Model} is known to LM Studio but has no loaded instance - requests will fail or LM Studio will need to load it on demand.",
                    Model);
            }
            else
            {
                _logger.LogInformation("Confirmed {Model} has a loaded instance on LM Studio.", Model);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Loaded-model check against LM Studio failed; proceeding without confirmation.");
        }
    }

    public async Task<AgentChatMessage> CompleteAsync(
        IReadOnlyList<AgentChatMessage> messages,
        IReadOnlyList<AgentToolDefinition> tools,
        int maxTokens,
        CancellationToken cancellationToken = default,
        ReasoningReplayPolicy? replayPolicy = null,
        ThinkingOptions? thinking = null,
        StreamedAmounts? streamed = null)
    {
        streamed ??= new StreamedAmounts();
        try
        {
            return await CompleteOnceAsync(messages, tools, maxTokens, replayPolicy, thinking, streamed, cancellationToken);
        }
        // ContextSizeExceededException is deliberately excluded from this filter: the same prompt overflows again on retry.
        // ResponseIncompleteException (status=incomplete) is excluded for the same reason: the same prompt truncates again on retry.
        // A StreamTruncatedException whose attempt already streamed ~the whole token cap (Spent) is excluded too: the retry would
        // stream the same ~cap of text again (phrase loops observed live), doubling the wasted time. A short truncation is still retried.
        catch (Exception ex) when (ex is not StreamTruncatedException { Spent: true }
            && ex is StreamIdleTimeoutException or InvalidOperationException or IOException)
        {
            // One retry for transient LM Studio flakiness observed live: the SSE connection going
            // silent forever with no server-side error logged, the connection being forcibly reset
            // by the remote host mid-stream (SocketException wrapped in IOException -> confirmed live
            // 2026-09-08, LM Studio's own log showed the request received but never entering the
            // inference pipeline before the reset), and streaming error events (response.failed/
            // error) that don't reliably repeat on a fresh request. Not retried again -> a second
            // consecutive failure is treated as a real, non-transient problem.
            _logger.LogWarning(
                ex, "LM Studio call failed ({Reason}); retrying once before giving up.", ex.Message);
            return await CompleteOnceAsync(messages, tools, maxTokens, replayPolicy, thinking, streamed, cancellationToken);
        }
        catch (StreamRunawayException ex)
        {
            _logger.LogWarning(ex, "LM Studio stream ran away ({Reason}); retrying once before giving up.", ex.Message);
            return await CompleteOnceAsync(messages, tools, maxTokens, replayPolicy, thinking, streamed, cancellationToken);
        }
    }

    /// <summary>Builds the exception for a tripped phrase-loop detector and logs it; the repeated sentence is truncated to ~80 characters.</summary>
    private StreamPhraseLoopException NewPhraseLoopException(string channel, string sentence)
    {
        const int MaxSentenceChars = 80;
        var shown = sentence.Length > MaxSentenceChars ? sentence[..MaxSentenceChars] + "..." : sentence;
        var message = $"Streamed {channel} degenerated into a phrase loop: \"{shown}\" repeated {StreamPhraseLoopDetector.RepeatLimit} times; stream aborted.";
        _logger.LogWarning("LM Studio phrase loop: {Reason}", message);
        return new StreamPhraseLoopException(message);
    }

    private async Task<AgentChatMessage> CompleteOnceAsync(
        IReadOnlyList<AgentChatMessage> messages,
        IReadOnlyList<AgentToolDefinition> tools,
        int maxTokens,
        ReasoningReplayPolicy? replayPolicy,
        ThinkingOptions? thinking,
        StreamedAmounts streamed,
        CancellationToken cancellationToken)
    {
        await _loadedModelStatusCheck;

        var requestBody = new ResponsesRequest
        {
            Model = Model,
            Input = BuildInputItems(messages, replayPolicy),
            Tools = tools.Count > 0 ? tools.Select(ToWireTool).ToList() : null,
            ToolChoice = tools.Count > 0 ? "auto" : null,
            MaxOutputTokens = maxTokens,
            Stream = true,
            // NOTE: only temperature and top_p are sent; top_k, min_p, repetition_penalty and the other penalties are not enforced per request. That needs a /v1/chat/completions path, deferred until a comparison needs it (docs/current/findings/closed/finding_overnight_token_path_slips.md, item 7)
            Temperature = LlmOptions.Temperature,
            TopP = LlmOptions.TopP,
            Reasoning = thinking is null ? null : new ResponsesReasoning { Effort = thinking.Effort },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "responses")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(requestBody, JsonOptions), Encoding.UTF8, "application/json"),
        };

        var requestStopwatch = System.Diagnostics.Stopwatch.StartNew();
        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogWarning("LM Studio request failed: {StatusCode} {Body}", response.StatusCode, errorBody);
            if (response.StatusCode == HttpStatusCode.InternalServerError &&
                errorBody.Contains("Context size has been exceeded", StringComparison.OrdinalIgnoreCase))
            {
                throw new ContextSizeExceededException($"LM Studio context size exceeded ({response.StatusCode}): {errorBody}");
            }
            throw new InvalidOperationException($"LM Studio request failed with {response.StatusCode}: {errorBody}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        streamed.StreamsOpened++;

        ResponseObject? completedResponse = null;
        TimeSpan? firstGenerationAt = null;
        TimeSpan? completedAt = null;
        var reasoningBuilders = new Dictionary<string, StringBuilder>();
        var messageBuilders = new Dictionary<string, StringBuilder>();
        // Runaway guard state for this one response (see the response.output_item.done branch).
        var toolCallCount = 0;
        var identicalCallStreak = 0;
        string? previousCallKey = null;
        // Phrase-loop detectors, one per channel; function-call text also feeds the spent-truncation estimate below.
        var reasoningLoopDetector = new StreamPhraseLoopDetector();
        var contentLoopDetector = new StreamPhraseLoopDetector();
        // Warn-only, and null once it has warned: tool arguments repeat legitimately (batch edits, generated files), so no
        // threshold is safe enough to abort on.
        StreamPhraseLoopDetector? argumentLoopDetector = new StreamPhraseLoopDetector();
        var functionCallText = new StringBuilder();
        // Argument deltas of calls not yet finished (by item id); output_item.done drops them so nothing is counted twice.
        var argumentBuilders = new Dictionary<string, StringBuilder>();
        var reasoningDeltaCount = 0;

        await foreach (var (eventType, data) in ReadServerSentEventsAsync(reader, cancellationToken))
        {
            if (firstGenerationAt is null && IsGenerationEvent(eventType))
            {
                firstGenerationAt = requestStopwatch.Elapsed;
            }

            switch (eventType)
            {
                case "response.reasoning_text.delta":
                    {
                        var evt = JsonSerializer.Deserialize<ReasoningTextDeltaEvent>(data, JsonOptions)!;
                        var sb = reasoningBuilders.TryGetValue(evt.ItemId, out var existing)
                            ? existing
                            : reasoningBuilders[evt.ItemId] = new StringBuilder();
                        sb.Append(evt.Delta);
                        // Hook point for an enforced reasoning budget (cut and continue). Not built; design and probe facts:
                        // docs/current/plans/closed/plan_error_gated_thinking_and_client_reasoning_budget.md, "Deferred: enforced
                        // cut". Moving the continuation to the runner (a typed exception) is the route to finer stream control.
                        reasoningDeltaCount++;
                        streamed.ReasoningDeltas++;
                        streamed.ReasoningChars += evt.Delta.Length;
                        // One line per delta (normally one token), as for the content channel: scripts/Find-TypoTokenStream.ps1 reads both.
                        _streamLogger.LogInformation("LM Studio reasoning: {Delta}", evt.Delta);
                        if (reasoningLoopDetector.Append(evt.Delta) is { } reasoningLoop)
                        {
                            throw NewPhraseLoopException("reasoning", reasoningLoop);
                        }
                        break;
                    }
                case "response.output_text.delta":
                    {
                        var evt = JsonSerializer.Deserialize<OutputTextDeltaEvent>(data, JsonOptions)!;
                        var sb = messageBuilders.TryGetValue(evt.ItemId, out var existing)
                            ? existing
                            : messageBuilders[evt.ItemId] = new StringBuilder();
                        sb.Append(evt.Delta);
                        streamed.ContentDeltas++;
                        streamed.ContentChars += evt.Delta.Length;
                        _streamLogger.LogInformation("{Backend} streaming: {Delta}", Backend, evt.Delta);
                        if (contentLoopDetector.Append(evt.Delta) is { } contentLoop)
                        {
                            throw NewPhraseLoopException("content", contentLoop);
                        }
                        break;
                    }
                case "response.function_call_arguments.delta":
                    {
                        // Same item_id/delta shape as a text delta.
                        var evt = JsonSerializer.Deserialize<OutputTextDeltaEvent>(data, JsonOptions)!;
                        var sb = argumentBuilders.TryGetValue(evt.ItemId, out var existing)
                            ? existing
                            : argumentBuilders[evt.ItemId] = new StringBuilder();
                        sb.Append(evt.Delta);
                        streamed.ToolArgumentDeltas++;
                        streamed.ToolArgumentChars += evt.Delta.Length;
                        // "tool arguments", not "streaming" or "reasoning": scripts/Find-TypoTokenStream.ps1 must not read these into
                        // the content or reasoning channel.
                        _streamLogger.LogInformation("{Backend} tool arguments: {Delta}", Backend, evt.Delta);
                        // Line breaks inside a JSON string arrive escaped; unescape them so repeated lines count as sentences.
                        if (argumentLoopDetector?.Append(evt.Delta.Replace("\\n", "\n")) is { } argumentLoop)
                        {
                            argumentLoopDetector = null;
                            _logger.LogWarning(
                                ToolArgumentRepetitionEvent,
                                "Streamed tool arguments repeat one line {Count} times: \"{Line}\"; the stream is not aborted.",
                                StreamPhraseLoopDetector.RepeatLimit, argumentLoop);
                        }
                        break;
                    }
                case "response.output_item.done":
                    {
                        var evt = JsonSerializer.Deserialize<OutputItemDoneEvent>(data, JsonOptions)!;
                        if (evt.Item.Type == "function_call")
                        {
                            _logger.LogInformation(
                                "{Backend} streaming: tool call {Tool}({Args})", Backend, evt.Item.Name, evt.Item.Arguments);

                            functionCallText.Append(evt.Item.Name).Append(evt.Item.Arguments);
                            // The finished arguments replace this call's deltas. A host whose delta item_id differs from the item's id
                            // streams one call at a time, so everything pending belongs to this call.
                            if (argumentBuilders.Count == 0)
                            {
                                streamed.ToolArgumentChars += evt.Item.Arguments?.Length ?? 0;
                            }
                            else if (evt.Item.Id is null || !argumentBuilders.Remove(evt.Item.Id))
                            {
                                argumentBuilders.Clear();
                            }
                            toolCallCount++;
                            var callKey = evt.Item.Name + "\n" + evt.Item.Arguments;
                            identicalCallStreak = callKey == previousCallKey ? identicalCallStreak + 1 : 1;
                            previousCallKey = callKey;

                            string? runawayReason = null;
                            if (IsPlaceholderArguments(evt.Item.Arguments))
                            {
                                runawayReason = $"Streamed response degenerated: placeholder arguments in {evt.Item.Name} call ({evt.Item.Arguments}); stream aborted.";
                            }
                            else if (identicalCallStreak >= StreamRunawayIdenticalCallLimit)
                            {
                                runawayReason = $"Streamed response degenerated: {identicalCallStreak} identical {evt.Item.Name} calls in a row ({evt.Item.Arguments}); stream aborted.";
                            }
                            else if (toolCallCount > StreamRunawayToolCallLimit)
                            {
                                runawayReason = $"Streamed response degenerated: {toolCallCount} tool calls in one response, last {evt.Item.Name} ({evt.Item.Arguments}); stream aborted.";
                            }

                            if (runawayReason is not null)
                            {
                                _logger.LogWarning("LM Studio stream runaway: {Reason}", runawayReason);
                                throw new StreamRunawayException(runawayReason);
                            }
                        }
                        break;
                    }
                case "response.completed":
                    {
                        var evt = JsonSerializer.Deserialize<ResponseCompletedEvent>(data, JsonOptions)!;
                        completedResponse = evt.Response;
                        completedAt = requestStopwatch.Elapsed;
                        break;
                    }
                case "response.failed":
                case "error":
                    {
                        _logger.LogWarning("LM Studio streaming error event: {SuccessDetails}", data);
                        throw new InvalidOperationException($"LM Studio returned a streaming error event: {data}");
                    }
            }
        }

        if (completedResponse is null)
        {
            // No backend reports an output token count mid-stream (output_tokens only arrives in response.completed), so the
            // streamed text is estimated with the shared chars-based estimator. >= 90% of the cap means the host most likely closed
            // the stream at max_output_tokens, and a retry would only stream the same amount again.
            var streamedText = string.Concat(
                reasoningBuilders.Values.Select(sb => sb.ToString())
                    .Concat(messageBuilders.Values.Select(sb => sb.ToString()))
                    .Append(functionCallText.ToString())
                    .Concat(argumentBuilders.Values.Select(sb => sb.ToString())));
            var estimatedTokens = PromptTokenEstimator.EstimateTokens(Model, streamedText);
            var spent = (long)estimatedTokens * 10 >= (long)maxTokens * 9;
            throw new StreamTruncatedException(
                "LM Studio stream ended without a response.completed event" +
                (spent ? $" after streaming ~{estimatedTokens} of {maxTokens} tokens (the cap); not retried." : "."),
                spent);
        }

        // A response can arrive via response.completed yet still be truncated -> the Responses API
        // marks this via Status="incomplete" plus IncompleteDetails.Reason (typically
        // "max_output_tokens"), not via a distinct SSE event. Left unchecked, this produces an
        // assistant message with whatever partial reasoning/text streamed before the cutoff and
        // (commonly) zero tool calls -> indistinguishable from the model genuinely deciding it's
        // done, which is exactly what let a truncated turn commit silently as a "successful" no-op
        // PlanStepRunner step (run 20260916-211352-610, step 04-rename-symbol-decode).
        if (completedResponse.Status == "incomplete")
        {
            var reason = completedResponse.IncompleteDetails?.Reason ?? "unknown";
            throw new ResponseIncompleteException(
                $"LM Studio response was truncated (status=incomplete, reason={reason}). " +
                "The model likely hit maxTokensPerTurn before finishing its turn; raise it for this call site.",
                reason);
        }

        // LM Studio always echoes back whatever value it actually used, including its own default
        // when the request omitted the field -> so a mismatch against a value we explicitly sent
        // means LM Studio silently coerced or ignored it (seen for temperature/top_p with certain
        // presets -> see LM Studio bug tracker #1389). A mismatch now refuses the run instead of
        // silently trusting the request body we sent.
        var samplerMismatches = new List<string>();
        if (LlmOptions.Temperature is { } requestedTemperature &&
            completedResponse.Temperature is { } actualTemperature &&
            Math.Abs(requestedTemperature - actualTemperature) > 0.0001)
        {
            samplerMismatches.Add(FormattableString.Invariant(
                $"temperature sent {requestedTemperature:0.###} but the host echoed {actualTemperature:0.###}"));
        }
        if (LlmOptions.TopP is { } requestedTopP &&
            completedResponse.TopP is { } actualTopP &&
            Math.Abs(requestedTopP - actualTopP) > 0.0001)
        {
            samplerMismatches.Add(FormattableString.Invariant(
                $"top_p sent {requestedTopP:0.###} but the host echoed {actualTopP:0.###}"));
        }
        if (samplerMismatches.Count > 0)
        {
            throw new SamplerMismatchException(
                "The model host did not use the sampler value(s) this run sent: " +
                string.Join("; ", samplerMismatches) + ". " +
                "The echoed value is what the host applied to the request (a preset or server-side override " +
                "can take precedence over the request body, LM Studio issue 1389). " +
                "Options: make the host's preset or load settings agree with the value sent, change the value " +
                "sent (--llm-temperature / --llm-top-p), or omit it so the host default is used.");
        }

        if (ReportedSampler is null)
        {
            var echoed = SamplerSettings.FromReported(
                completedResponse.Temperature, completedResponse.TopP,
                completedResponse.PresencePenalty, completedResponse.FrequencyPenalty);
            if (echoed.Temperature is not null || echoed.TopP is not null
                || echoed.PresencePenalty is not null || echoed.FrequencyPenalty is not null)
            {
                ReportedSampler = echoed;
            }
        }

        var reasoningText = string.Concat(reasoningBuilders.Values.Select(sb => sb.ToString()));
        var messageText = completedResponse.Output
            .Where(o => o.Type == "message")
            .SelectMany(o => o.Content ?? [])
            .Where(c => c.Type == "output_text")
            .Select(c => c.Text)
            .FirstInOrderOrDefault();

        var toolCalls = completedResponse.Output
            .Where(o => o.Type == "function_call")
            .Select(o => new AgentToolCall
            {
                Id = o.CallId ?? "",
                Name = o.Name ?? "",
                ArgumentsJson = o.Arguments ?? "{}",
            })
            .ToList();

        double? generationSeconds = firstGenerationAt is { } firstAt && completedAt is { } doneAt
            ? (doneAt - firstAt).TotalSeconds
            : null;
        double? tokensPerSecond = completedResponse.Usage?.OutputTokens is { } outputTokens && generationSeconds is >= 0.001
            ? outputTokens / generationSeconds.Value
            : null;

        return new AgentChatMessage
        {
            Role = "assistant",
            Content = string.IsNullOrEmpty(messageText) ? null : messageText,
            ReasoningContent = string.IsNullOrEmpty(reasoningText) ? null : reasoningText,
            ReasoningDeltaCount = reasoningDeltaCount > 0 ? reasoningDeltaCount : null,
            ToolCalls = toolCalls,
            TotalTokens = completedResponse.Usage?.TotalTokens,
            InputTokens = completedResponse.Usage?.InputTokens,
            OutputTokens = completedResponse.Usage?.OutputTokens,
            CachedInputTokens = completedResponse.Usage?.InputTokensDetails?.CachedTokens,
            ReasoningTokens = completedResponse.Usage?.OutputTokensDetails?.ReasoningTokens,
            TimeToFirstTokenSeconds = firstGenerationAt is { } ttft ? Math.Round(ttft.TotalSeconds, 3) : null,
            GenerationSeconds = generationSeconds is { } gen ? Math.Round(gen, 3) : null,
            TokensPerSecond = tokensPerSecond is { } tps ? Math.Round(tps, 2) : null,
        };
    }

    /// <summary>
    /// Resolves and caches the loaded model's context window via LM Studio's native
    /// <c>/api/v0/models</c> endpoint. Mirrors <c>LmStudioClient.GetContextLengthAsync</c> (that
    /// method is private to a different class with its own HttpClient/model fields, and this is a
    /// small enough GET+parse that duplicating it beats forcing a shared abstraction mid-fix).
    /// Resolution failures are cached too, as -1, so a down LM Studio server doesn't add a failed
    /// HTTP call to every single completion request.
    /// </summary>
    public async Task<int> GetContextLengthAsync(CancellationToken cancellationToken)
    {
        if (_cachedContextLength != 0)
        {
            return _cachedContextLength;
        }

        await _contextLengthLock.WaitAsync(cancellationToken);
        try
        {
            if (_cachedContextLength != 0)
            {
                return _cachedContextLength;
            }

            _cachedContextLength = await FetchContextLengthAsync(cancellationToken);
            return _cachedContextLength;
        }
        finally
        {
            _contextLengthLock.Release();
        }
    }

    private async Task<int> FetchContextLengthAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (Backend == EvalHostTable.BackendLlamaServer)
            {
                using var listedResponse = await _httpClient.GetAsync("models", cancellationToken);
                var listedText = await listedResponse.Content.ReadAsStringAsync(cancellationToken);
                if (!listedResponse.IsSuccessStatusCode)
                {
                    _logger.LogWarning(
                        "Could not fetch context size from llama-server ({StatusCode}); skipping cumulative context-size tracking. Body: {Body}",
                        listedResponse.StatusCode, listedText);
                    return -1;
                }

                var models = LlamaServerModels.Parse(listedText);
                var entry = LlamaServerModels.FindLoaded(models, Model);
                if (entry is null && LlamaServerModels.FindListed(models, Model) is { Loaded: null } unknownState)
                {
                    entry = unknownState;
                }

                if (entry?.ContextLength is int llamaContextLength and > 0)
                {
                    return llamaContextLength;
                }

                _logger.LogWarning(
                    "llama-server's /v1/models response had no context_length for model '{Model}'; skipping cumulative context-size tracking.",
                    Model);
                return -1;
            }

            var modelsUrl = new Uri(_httpClient.BaseAddress!, "../api/v0/models");
            using var response = await _httpClient.GetAsync(modelsUrl, cancellationToken);
            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Could not fetch context size from LM Studio ({StatusCode}); skipping cumulative context-size tracking. Body: {Body}",
                    response.StatusCode, responseText);
                return -1;
            }

            var parsed = JsonSerializer.Deserialize<LmStudioModelsResponse>(responseText, JsonOptions);
            var match = parsed?.Data?.FirstInOrderOrDefault(m => string.Equals(m.Id, Model, StringComparison.Ordinal));
            if (match?.LoadedContextLength is int contextLength and > 0)
            {
                return contextLength;
            }

            _logger.LogWarning(
                "LM Studio's /api/v0/models response had no loaded_context_length for model '{Model}'; skipping cumulative context-size tracking.",
                Model);
            return -1;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to fetch context size from LM Studio; skipping cumulative context-size tracking.");
            return -1;
        }
    }

    /// <summary>
    /// LM Studio's /api/v1/models loaded-instance config for this client's model. Resolved once and cached under
    /// <c>_contextLengthLock</c>; a failed lookup is cached too, as BaseUrl-only settings, so a down server does not
    /// add a failed HTTP call to every completion.
    /// </summary>
    public async Task<ModelLoadSettings> GetLoadSettingsAsync(CancellationToken cancellationToken)
    {
        if (_cachedLoadSettings is not null)
        {
            return _cachedLoadSettings;
        }

        await _contextLengthLock.WaitAsync(cancellationToken);
        try
        {
            if (_cachedLoadSettings is not null)
            {
                return _cachedLoadSettings;
            }

            _cachedLoadSettings = await FetchLoadSettingsAsync(cancellationToken);
            return _cachedLoadSettings;
        }
        finally
        {
            _contextLengthLock.Release();
        }
    }

    private async Task<ModelLoadSettings> FetchLoadSettingsAsync(CancellationToken cancellationToken)
    {
        var baseUrl = _httpClient.BaseAddress!.ToString().TrimEnd('/');
        try
        {
            if (Backend == EvalHostTable.BackendLlamaServer)
            {
                var llamaContextLength = await FetchContextLengthAsync(cancellationToken);
                return new ModelLoadSettings
                {
                    BaseUrl = baseUrl,
                    ContextLength = llamaContextLength > 0 ? llamaContextLength : null,
                };
            }

            var modelsUrl = new Uri(_httpClient.BaseAddress!, "../api/v1/models");
            using var response = await _httpClient.GetAsync(modelsUrl, cancellationToken);
            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Could not fetch load settings from LM Studio ({StatusCode}); recording the base URL only. Body: {Body}",
                    response.StatusCode, responseText);
                return ModelLoadSettings.FromModelsJson(null, Model, baseUrl);
            }

            return ModelLoadSettings.FromModelsJson(responseText, Model, baseUrl);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to fetch load settings from LM Studio; recording the base URL only.");
            return ModelLoadSettings.FromModelsJson(null, Model, baseUrl);
        }
    }

    private sealed class LmStudioModelsResponse
    {
        public List<LmStudioModelInfo>? Data
        {
            get; set;
        }
    }

    private sealed class LmStudioModelInfo
    {
        public string? Id
        {
            get; set;
        }
        [JsonPropertyName("loaded_context_length")]
        public int? LoadedContextLength
        {
            get; set;
        }
    }

    /// <summary>
    /// Parses a raw SSE byte stream into (event, data) pairs. LM Studio sends one "event: &lt;type&gt;"
    /// line followed by one "data: &lt;json&gt;" line per message, separated by a blank line.
    /// Enforces <see cref="LlmOptions.StreamIdleTimeoutSeconds"/> between successive lines -> once
    /// headers are read for a streamed response, <c>HttpClient.Timeout</c> no longer bounds how long
    /// reading the body can take, so without this a connection that goes silent forever (observed
    /// live against LM Studio, with no error logged on either side) hangs the caller indefinitely.
    /// </summary>
    private static async IAsyncEnumerable<(string EventType, string Data)> ReadServerSentEventsAsync(
        StreamReader reader,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var streamIdleTimeout = TimeSpan.FromSeconds(LlmOptions.StreamIdleTimeoutSeconds);
        string? eventType = null;
        while (true)
        {
            string? line;
            using (var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                idleCts.CancelAfter(streamIdleTimeout);
                try
                {
                    line = await reader.ReadLineAsync(idleCts.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new StreamIdleTimeoutException(
                        $"LM Studio SSE stream produced no data for {streamIdleTimeout.TotalSeconds}s; treating the connection as dead.");
                }
            }

            if (line is null)
            {
                yield break;
            }

            if (line.StartsWith("event: ", StringComparison.Ordinal))
            {
                eventType = line["event: ".Length..];
            }
            else if (line.StartsWith("data: ", StringComparison.Ordinal) && eventType is not null)
            {
                yield return (eventType, line["data: ".Length..]);
                eventType = null;
            }
        }
    }

    /// <summary>
    /// True for the first stream events that only arrive once the model is generating. response.created and
    /// response.in_progress are sent at once, before prompt processing; response.output_item.added is the first
    /// event after it, for text and for tool calls alike (measured against a live LM Studio).
    /// </summary>
    private static bool IsGenerationEvent(string eventType) =>
        eventType == "response.output_item.added" || eventType.EndsWith(".delta", StringComparison.Ordinal);

    /// <summary>
    /// True when a streamed tool call's arguments are a degenerate placeholder: a non-empty JSON object whose every
    /// value is a string made only of dots and whitespace (at least two dots), e.g. {"reason":"...","filePath":"..."}.
    /// Unparseable JSON is not a placeholder; the malformed-call handling owns that case.
    /// </summary>
    private static bool IsPlaceholderArguments(string? argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(argumentsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var properties = document.RootElement.EnumerateObject().ToList();
            return properties.Count > 0 && properties.All(property =>
                property.Value.ValueKind == JsonValueKind.String && IsDotPlaceholder(property.Value.GetString()));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsDotPlaceholder(string? value) =>
        value is not null
        && value.Count(c => c == '.') >= 2
        && value.All(c => c == '.' || char.IsWhiteSpace(c));

    /// <summary>
    /// The fewest recent assistant turns that get their reasoning replayed; the window holds between this many and
    /// twice this many minus one. Replaying every turn's reasoning overflowed a 60k context after 31 turns (10-chain
    /// run 20261110-072746, request of 60437 tokens); the model restates its plan in each turn's reasoning, so the
    /// recent turns carry it.
    /// </summary>
    internal const int ReasoningReplayTurns = ReasoningReplayPolicy.ReplayTurns;

    /// <summary>
    /// How many of the oldest assistant turns lose their reasoning when <paramref name="assistantTurns"/> turns are replayed.
    /// It steps by <see cref="ReasoningReplayTurns"/> at a time rather than by one turn: a window sliding every turn changed
    /// the oldest replayed message on every request, so LM Studio's prompt cache matched only the system prompt and tools
    /// from turn 12 on (ten-chain runs 20261112-223508-701 and 20261112-200511-234: cached input fell to ~24.1k tokens
    /// and the time to first token grew to 107 s on a slow host). Stepping breaks the cache once per block.
    /// </summary>
    internal static int ReasoningDroppedTurns(int assistantTurns) =>
        ReasoningDroppedTurns(assistantTurns, ReasoningReplayTurns);

    /// <summary>
    /// <see cref="ReasoningDroppedTurns(int)"/> for a block of <paramref name="window"/> turns; 0 replays every turn's reasoning.
    /// </summary>
    internal static int ReasoningDroppedTurns(int assistantTurns, int window) =>
        ReasoningReplayPolicy.DroppedTurnsForWindow(assistantTurns, window);

    /// <summary>
    /// Overrides <see cref="ReasoningReplayTurns"/> for experiments: a non-negative integer, 0 = replay all reasoning.
    /// Unset or empty keeps the default.
    /// </summary>
    internal const string ReasoningWindowVariable = ReasoningReplayPolicy.WindowVariable;

    /// <summary>
    /// Parses the <see cref="ReasoningWindowVariable"/> text: null when unset or empty, the value for a non-negative integer.
    /// </summary>
    internal static int? ParseReasoningWindowOverride(string? text) => ReasoningReplayPolicy.ParseWindowOverride(text);

    /// <summary>The live reasoning window: <see cref="ReasoningWindowVariable"/> when set, otherwise <see cref="ReasoningReplayTurns"/>.</summary>
    internal static int EffectiveReasoningWindow =>
        ReasoningReplayPolicy.WindowSetting.Value ?? ReasoningReplayTurns;

    /// <summary>Separator joining replayed reasoning and message text in the Content replay form. The only definition of the join; tests assert against it.</summary>
    internal const string ReasoningContentSeparator = "\n\n";

    private static List<object> BuildInputItems(IReadOnlyList<AgentChatMessage> messages, ReasoningReplayPolicy? replayPolicy)
    {
        // A null policy keeps the legacy block window (EffectiveReasoningWindow) below.
        if (replayPolicy is not null)
        {
            var assistantCount = messages.Count(m => m.Role == "assistant" && !m.IsLoopAssistNote);
            var turnOfMessage = new Dictionary<int, int>();
            var turn = 0;
            for (var idx = 0; idx < messages.Count; idx++)
            {
                if (messages[idx].Role == "assistant" && !messages[idx].IsLoopAssistNote)
                {
                    turnOfMessage[idx] = turn++;
                }
            }

            return messages.SelectMany((m, i) => ToInputItems(m, replayReasoning: !turnOfMessage.TryGetValue(i, out var k) || replayPolicy.ReplaysReasoning(k, assistantCount), form: replayPolicy.Form)).ToList();
        }

        var assistantIndexes = messages.Select((m, i) => (m, i)).Where(x => x.m.Role == "assistant" && !x.m.IsLoopAssistNote).Select(x => x.i).ToList();
        var dropped = ReasoningDroppedTurns(assistantIndexes.Count, EffectiveReasoningWindow);
        var firstReplayed = dropped > 0 ? assistantIndexes[dropped] : 0;
        return messages.SelectMany((m, i) => ToInputItems(m, replayReasoning: i >= firstReplayed, form: replayPolicy?.Form ?? ReasoningReplayForm.Items)).ToList();
    }

    private static List<object> ToInputItems(AgentChatMessage message, bool replayReasoning, ReasoningReplayForm form)
    {
        if (message.Role == "tool")
        {
            return
            [
                new FunctionCallOutputItem
                {
                    CallId = message.ToolCallId ?? "",
                    Output = message.Content ?? "",
                },
            ];
        }

        if (message.Role == "assistant")
        {
            // Replay the turn's reasoning and message text, not only its tool calls. The requests are
            // stateless (full history every turn), so a dropped reasoning item is gone for good: the
            // model then sees only "I called X, got Y", never the plan behind it, and loses track of
            // multi-step work. Probe on LM Studio 2026-11-10: with a reasoning input item the model
            // recalled a codeword from it; without, it invented one.
            // Plan plan_triggered_thinking_reasoning_as_content: the Qwen3.5 template renders every assistant
            // turn after the last user query as <think>reasoning</think> plus content, and it re-splits Content
            // that holds a close tag into a think block, which triggers the leak. So the Content and Drop forms
            // add no ReasoningItem and strip think tags from the text (Q4/Q12). The Items form is unchanged.
            var items = new List<object>();
            var text = message.Content ?? "";
            if (form == ReasoningReplayForm.Items)
            {
                if (replayReasoning && !string.IsNullOrEmpty(message.ReasoningContent))
                {
                    items.Add(new ReasoningItem
                    {
                        Id = "rs_" + Guid.NewGuid().ToString("N"),
                        Content = [new ReasoningTextPart { Text = message.ReasoningContent }],
                    });
                }
            }
            else
            {
                if (form == ReasoningReplayForm.Content)
                {
                    var reasoning = replayReasoning ? (message.ReasoningContent ?? "").Trim() : "";
                    var content = message.Content ?? "";
                    text = reasoning.Length > 0 && content.Length > 0
                        ? reasoning + ReasoningContentSeparator + content
                        : reasoning.Length > 0 ? reasoning : content;
                }

                text = ThinkTagText.RemoveTags(text);
            }

            if (!string.IsNullOrEmpty(text) || (message.ToolCalls.Count == 0 && !message.CollapsedToolCalls))
            {
                items.Add(new InputMessageItem { Role = message.Role, Content = text });
            }

            items.AddRange(message.ToolCalls.Select(tc => (object)new FunctionCallItem
            {
                CallId = tc.Id,
                Name = tc.Name,
                Arguments = tc.ArgumentsJson,
            }));
            return items;
        }

        return [new InputMessageItem { Role = message.Role, Content = message.Content ?? "" }];
    }

    /// <summary>The Responses input items for <paramref name="messages"/>, serialized as sent. For tests.</summary>
    internal static string SerializeInputItems(IEnumerable<AgentChatMessage> messages, ReasoningReplayPolicy? replayPolicy = null) =>
        JsonSerializer.Serialize(BuildInputItems(messages.ToList(), replayPolicy), JsonOptions);

    private static ResponsesTool ToWireTool(AgentToolDefinition tool) => new()
    {
        Type = "function",
        Name = tool.Name,
        Description = tool.Description,
        Parameters = tool.ParametersSchema,
    };

    private sealed class ResponsesRequest
    {
        public string Model { get; set; } = "";
        public List<object> Input { get; set; } = [];
        public List<ResponsesTool>? Tools
        {
            get; set;
        }
        [JsonPropertyName("tool_choice")]
        public string? ToolChoice
        {
            get; set;
        }
        [JsonPropertyName("max_output_tokens")]
        public int MaxOutputTokens
        {
            get; set;
        }
        public bool Stream
        {
            get; set;
        }

        // Both omitted (null) unless LlmOptions.Temperature/TopP is explicitly set -> confirmed
        // 2026-09-05 that LM Studio's /v1/responses echoes these back verbatim in
        // ResponseObject.Temperature/TopP when sent, unlike top_k/repeat_penalty/min_p (documented
        // for /v1/chat/completions but absent from /v1/responses' response body AND confirmed via
        // an A/B behavioral test to have zero effect on generation there) -> those three are
        // deliberately NOT wired here; see LlmOptions.TopK's remarks.
        public double? Temperature
        {
            get; set;
        }
        [JsonPropertyName("top_p")]
        public double? TopP
        {
            get; set;
        }

        public ResponsesReasoning? Reasoning { get; init; }
    }

    private sealed class ResponsesReasoning
    {
        public required string Effort { get; init; }
    }

    private sealed class InputMessageItem
    {
        public string Role { get; set; } = "";
        public string Content { get; set; } = "";
    }

    private sealed class FunctionCallItem
    {
        public string Type { get; set; } = "function_call";
        [JsonPropertyName("call_id")]
        public string CallId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Arguments { get; set; } = "";
    }

    private sealed class ReasoningItem
    {
        public string Type { get; set; } = "reasoning";
        public string Id { get; set; } = "";
        public List<ReasoningTextPart> Summary { get; set; } = [];
        public List<ReasoningTextPart> Content { get; set; } = [];
    }

    private sealed class ReasoningTextPart
    {
        public string Type { get; set; } = "reasoning_text";
        public string Text { get; set; } = "";
    }

    private sealed class FunctionCallOutputItem
    {
        public string Type { get; set; } = "function_call_output";
        [JsonPropertyName("call_id")]
        public string CallId { get; set; } = "";
        public string Output { get; set; } = "";
    }

    private sealed class ResponsesTool
    {
        public string Type { get; set; } = "function";
        public string Name { get; set; } = "";
        public string? Description
        {
            get; set;
        }
        public JsonElement Parameters
        {
            get; set;
        }
    }

    private sealed class ReasoningTextDeltaEvent
    {
        [JsonPropertyName("item_id")]
        public string ItemId { get; set; } = "";
        public string Delta { get; set; } = "";
    }

    private sealed class OutputTextDeltaEvent
    {
        [JsonPropertyName("item_id")]
        public string ItemId { get; set; } = "";
        public string Delta { get; set; } = "";
    }

    private sealed class OutputItemDoneEvent
    {
        public OutputItem Item { get; set; } = new();
    }

    private sealed class ResponseCompletedEvent
    {
        public ResponseObject Response { get; set; } = new();
    }

    private sealed class ResponseObject
    {
        public List<OutputItem> Output { get; set; } = [];

        // Only meaningful for verifying LlmOptions.Temperature/TopP were actually honored (see
        // CompleteAsync's post-response check) -> LM Studio always echoes SOME value here (its own
        // default when the request omitted the field), not just when we sent one.
        public double? Temperature
        {
            get; set;
        }
        [JsonPropertyName("top_p")]
        public double? TopP
        {
            get; set;
        }

        [JsonPropertyName("presence_penalty")]
        public double? PresencePenalty
        {
            get; set;
        }
        [JsonPropertyName("frequency_penalty")]
        public double? FrequencyPenalty
        {
            get; set;
        }

        // "completed" | "incomplete" | "failed" per the Responses API spec. A response.completed
        // event does NOT mean the turn actually finished -> a max_output_tokens cutoff still arrives
        // via response.completed, just with Status="incomplete" (see CompleteOnceAsync's post-loop
        // check).
        public string? Status
        {
            get; set;
        }
        [JsonPropertyName("incomplete_details")]
        public IncompleteDetailsObject? IncompleteDetails
        {
            get; set;
        }

        // Present on a well-behaved Responses API server; null on one that omits it entirely (see
        // AgentChatMessage.TotalTokens's estimator-fallback contract).
        public UsageObject? Usage
        {
            get; set;
        }
    }

    private sealed class IncompleteDetailsObject
    {
        // Typically "max_output_tokens" or "content_filter".
        public string? Reason
        {
            get; set;
        }
    }

    private sealed class UsageObject
    {
        [JsonPropertyName("total_tokens")]
        public int? TotalTokens
        {
            get; set;
        }

        [JsonPropertyName("input_tokens")]
        public int? InputTokens
        {
            get; set;
        }

        [JsonPropertyName("output_tokens")]
        public int? OutputTokens
        {
            get; set;
        }

        [JsonPropertyName("input_tokens_details")]
        public UsageDetails? InputTokensDetails
        {
            get; set;
        }

        [JsonPropertyName("output_tokens_details")]
        public UsageDetails? OutputTokensDetails
        {
            get; set;
        }
    }

    private sealed class UsageDetails
    {
        [JsonPropertyName("cached_tokens")]
        public int? CachedTokens
        {
            get; set;
        }

        [JsonPropertyName("reasoning_tokens")]
        public int? ReasoningTokens
        {
            get; set;
        }
    }

    private sealed class OutputItem
    {
        public string Type { get; set; } = "";
        public string? Id
        {
            get; set;
        }
        [JsonPropertyName("call_id")]
        public string? CallId
        {
            get; set;
        }
        public string? Name
        {
            get; set;
        }
        public string? Arguments
        {
            get; set;
        }
        public List<OutputContentPart>? Content
        {
            get; set;
        }
    }

    private sealed class OutputContentPart
    {
        public string Type { get; set; } = "";
        public string Text { get; set; } = "";
    }
}

/// <summary>Thrown when an LM Studio SSE stream stops producing any data for longer than <see cref="LlmOptions.StreamIdleTimeoutSeconds"/>, distinguishing a dead connection from real user/test cancellation.</summary>
public sealed class StreamIdleTimeoutException(string message) : Exception(message);

/// <summary>Thrown when LM Studio answers HTTP 500 with "Context size has been exceeded"; not retried because the same prompt overflows again.</summary>
public sealed class ContextSizeExceededException(string message) : Exception(message);

/// <summary>
/// Thrown when a streamed response degenerates into placeholder or repeated tool calls, so the stream is aborted
/// early instead of running to the token cap. Deliberately NOT an <see cref="InvalidOperationException"/>, so
/// <c>CompleteAsync</c>'s generic retry filter does not catch it; it has its own single retry.
/// </summary>
public sealed class StreamRunawayException(string message) : Exception(message);

/// <summary>
/// Thrown when LM Studio echoes a temperature or top_p that differs from the value this run sent, so the run is refused
/// rather than continued on a sampler the caller did not ask for. Deliberately NOT an <see cref="InvalidOperationException"/>,
/// so <c>CompleteAsync</c>'s generic retry filter does not retry it: the same host configuration mismatches again.
/// </summary>
public sealed class SamplerMismatchException(string message) : Exception(message);

/// <summary>
/// Thrown when an SSE stream ends without a <c>response.completed</c> event (the connection closed early, e.g. the host
/// dropped it mid-generation). Deliberately an <see cref="InvalidOperationException"/>, so <c>CompleteAsync</c>'s generic
/// retry filter keeps its single retry; only a second consecutive truncation reaches <c>ModelAgentRunner</c>, which ends
/// the run as <see cref="AgentStopReason.StreamTruncated"/>. An attempt that had already streamed ~the whole token cap is
/// <see cref="Spent"/> and is excluded from that retry filter by a <c>when</c> condition.
/// </summary>
public sealed class StreamTruncatedException(string message, bool spent = false) : InvalidOperationException(message)
{
    /// <summary>True when the attempt streamed at least 90% of the turn's token cap before the stream ended, so a retry is skipped.</summary>
    public bool Spent
    {
        get;
    } = spent;
}

/// <summary>
/// Thrown when a streamed text or reasoning channel repeats one sentence <see cref="StreamPhraseLoopDetector.RepeatLimit"/> times
/// (a phrase loop), so the stream is aborted early. Deliberately plain <see cref="Exception"/>: not an
/// <see cref="InvalidOperationException"/> or <see cref="IOException"/> (the generic retry filter in <c>CompleteAsync</c> would retry
/// it) and not a <see cref="StreamRunawayException"/>; the same prompt loops again. <c>ModelAgentRunner</c> ends the run as
/// <see cref="AgentStopReason.ReasoningLoopDetected"/>.
/// </summary>
public sealed class StreamPhraseLoopException(string message) : Exception(message);

/// <summary>
/// Thrown when LM Studio reports a response with status=incomplete (for example <c>incomplete_details.reason</c>
/// <c>max_output_tokens</c>), so the turn was cut off before it finished. Deliberately NOT an
/// <see cref="InvalidOperationException"/>, so <c>CompleteAsync</c>'s generic retry filter does not retry it: the same
/// prompt truncates again. <c>ModelAgentRunner</c> ends the run as <see cref="AgentStopReason.ResponseIncomplete"/>.
/// </summary>
public sealed class ResponseIncompleteException(string message, string reason) : Exception(message)
{
    /// <summary>The <c>incomplete_details.reason</c> the server reported, or "unknown" when it reported none.</summary>
    public string Reason
    {
        get;
    } = reason;
}

/// <summary>One message in the running conversation the harness maintains itself (not tied to the wire format).</summary>
public sealed class AgentChatMessage
{
    public required string Role
    {
        get; init;
    } // "system" | "user" | "assistant" | "tool"
    public string? Content
    {
        get; init;
    }
    /// <summary>The model's reasoning/thinking text for this turn, when the backend streams it as a separate channel (e.g. Responses API's "reasoning" output item). Null for roles that never carry it (user/tool) or when the model/backend didn't produce any.</summary>
    public string? ReasoningContent
    {
        get; init;
    }
    public string? ToolCallId
    {
        get; init;
    } // set only on role:"tool" messages
    public List<AgentToolCall> ToolCalls { get; init; } = [];
    /// <summary>
    /// The backend-reported total token count (prompt + completion) for the request that produced
    /// this message, when the backend's response included a usage object. Null for non-assistant
    /// roles and for backends/turns that omitted usage -> callers tracking cumulative context
    /// pressure (see ModelAgentRunner.RunAsync) must fall back to PromptTokenEstimator when null.
    /// </summary>
    public int? TotalTokens
    {
        get; init;
    }

    /// <summary>
    /// Backend-reported prompt (input_tokens) / completion (output_tokens) count for the request that produced
    /// this message; null for non-assistant roles and when the backend omitted usage. Their sum is TotalTokens
    /// when all three are reported.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? InputTokens
    {
        get; init;
    }

    /// <summary>
    /// Backend-reported completion (output_tokens) count for the request that produced this message; see
    /// InputTokens. Null for non-assistant roles and when the backend omitted usage.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? OutputTokens
    {
        get; init;
    }

    /// <summary>
    /// Backend-reported input_tokens_details.cached_tokens: how many of InputTokens were served from the prompt
    /// cache; null for non-assistant roles and when the backend omitted it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? CachedInputTokens
    {
        get; init;
    }

    /// <summary>
    /// Backend-reported output_tokens_details.reasoning_tokens: how many of OutputTokens were reasoning; null for
    /// non-assistant roles and when the backend omitted it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReasoningTokens
    {
        get; init;
    }

    /// <summary>Number of reasoning deltas streamed for this message; null for non-assistant roles and when not measured; omitted from the JSON.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReasoningDeltaCount
    {
        get; init;
    }

    /// <summary>
    /// Client-measured (LM Studio's /v1/responses reports no timing): seconds from sending the request to the first
    /// generation event of the stream, so it includes prompt processing. Null for non-assistant roles and when the
    /// stream had no generation event.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TimeToFirstTokenSeconds
    {
        get; init;
    }

    /// <summary>
    /// Client-measured seconds from the first generation event to response.completed; null when
    /// TimeToFirstTokenSeconds is null.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? GenerationSeconds
    {
        get; init;
    }

    /// <summary>
    /// OutputTokens divided by GenerationSeconds (client-measured, not backend-reported); null when either is missing
    /// or the window is under a millisecond.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TokensPerSecond
    {
        get; init;
    }

    /// <summary>
    /// True for a message the loop-assist feature synthesized (an injection or a collapse note). Replay-only and
    /// internal, so never serialized; such a message does not count as a model turn for the reasoning-replay cap.
    /// </summary>
    internal bool IsLoopAssistNote
    {
        get; init;
    }

    /// <summary>
    /// True for a replay copy of an assistant turn whose repeated tool calls were collapsed away. Internal and
    /// never serialized; it stops a turn left with no calls and no text from replaying as an empty message.
    /// </summary>
    internal bool CollapsedToolCalls
    {
        get; init;
    }
}

public sealed class AgentToolCall
{
    public required string Id
    {
        get; init;
    }
    public required string Name
    {
        get; init;
    }
    public required string ArgumentsJson
    {
        get; init;
    }
}

/// <summary>An MCP tool translated into the shape LM Studio's OpenAI-compatible endpoint expects.</summary>
public sealed class AgentToolDefinition
{
    public required string Name
    {
        get; init;
    }
    public string? Description
    {
        get; init;
    }
    public required JsonElement ParametersSchema
    {
        get; init;
    }
}
