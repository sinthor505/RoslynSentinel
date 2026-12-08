using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.AgentLoop;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// <see cref="LmStudioAgentClient"/> handling of <c>response.function_call_arguments.delta</c>: counted, logged, included once
/// in the truncation estimate, and checked for repetition with a warning only (never an abort). No LM Studio needed.
/// </summary>
[TestFixture]
public class LmStudioToolArgumentDeltaTests
{
    private const int MaxTokens = 8192;

    [Test]
    public async Task LegitimateBatchEdit_CompletesWithoutAbort_AndCountsEveryDelta()
    {
        // 30 near-identical edits whose doc sentence repeats: enough to trip the detector, which must not abort.
        var edits = Enumerable.Range(1, 30).Select(n => new
        {
            filePath = "Project/Models.cs",
            oldContent = $"public Dictionary<string, List<int>> Map{n} {{ get; set; }}",
            newContent = $"/// <summary>Null when unknown. Omitted from the JSON when null. </summary>\npublic Dictionary<string, List<int>>? Map{n} {{ get; set; }}",
        });
        var arguments = JsonSerializer.Serialize(new { batchEdits = edits });
        var deltas = arguments.Chunk(8).Select(chunk => new string(chunk)).ToList();
        var body = string.Concat(deltas.Select(ArgumentDelta)) + ItemDone(arguments) + Completed(arguments);
        var logger = new CapturingLogger();
        var streamed = new StreamedAmounts();

        var message = await CompleteAsync(body, logger, streamed, out var handler);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(handler.ResponsesRequests, Is.EqualTo(1));
            Assert.That(message.ToolCalls.Single().ArgumentsJson, Is.EqualTo(arguments));
            Assert.That(message.TimeToFirstTokenSeconds, Is.Not.Null);
            Assert.That(streamed.ToolArgumentDeltas, Is.EqualTo(deltas.Count));
            Assert.That(streamed.ToolArgumentChars, Is.EqualTo(arguments.Length));
        }
    }

    [Test]
    public async Task RepeatedLineInArguments_WarnsOnce_WithoutAbort()
    {
        // The line breaks are JSON-escaped, as they arrive from a host.
        var deltas = Enumerable.Repeat("var total = total + 1;\\n", 60).ToList();
        var arguments = "{\"content\":\"" + string.Concat(deltas) + "\"}";
        var body = ArgumentDelta("{\"content\":\"") + string.Concat(deltas.Select(ArgumentDelta)) + ArgumentDelta("\"}")
            + ItemDone(arguments) + Completed(arguments);
        var logger = new CapturingLogger();

        var message = await CompleteAsync(body, logger, new StreamedAmounts(), out _);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(message.ToolCalls, Has.Count.EqualTo(1));
            Assert.That(logger.Events.Count(e => e == LmStudioAgentClient.ToolArgumentRepetitionEvent.Name), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task UnfinishedArgumentsNearTheTokenCap_CountAsSpent_AndAreNotRetried()
    {
        var handler = new FixedStreamHandler(ArgumentDelta(DistinctText(1100)));
        var client = NewClient(handler, new CapturingLogger());

        var exception = await Assert.ThrowsAsync<StreamTruncatedException>(() => client.CompleteAsync([], [], MaxTokens));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception!.Spent, Is.True);
            Assert.That(handler.ResponsesRequests, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task FinishedArguments_AreNotCountedTwiceInTheTruncationEstimate()
    {
        // About 60% of the cap: counted once it is retried; counted from both the deltas and the finished call it would be "spent".
        var arguments = DistinctText(650);
        var handler = new FixedStreamHandler(ArgumentDelta(arguments) + ItemDone(arguments));
        var client = NewClient(handler, new CapturingLogger());

        await Assert.ThrowsAsync<StreamTruncatedException>(() => client.CompleteAsync([], [], MaxTokens));

        Assert.That(handler.ResponsesRequests, Is.EqualTo(2));
    }

    private static Task<AgentChatMessage> CompleteAsync(
        string body, CapturingLogger logger, StreamedAmounts streamed, out FixedStreamHandler handler)
    {
        handler = new FixedStreamHandler(body);
        return NewClient(handler, logger).CompleteAsync([], [], MaxTokens, streamed: streamed);
    }

    private static LmStudioAgentClient NewClient(HttpMessageHandler handler, ILogger<LmStudioAgentClient> logger) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/v1/") }, "argument-test-model", logger);

    private static string DistinctText(int sentences) =>
        string.Concat(Enumerable.Range(1, sentences).Select(n => $"Distinct sentence number {n} carries its own words. "));

    private static string Sse(string eventType, object payload) =>
        $"event: {eventType}\ndata: {JsonSerializer.Serialize(payload)}\n\n";

    private static string ArgumentDelta(string delta) =>
        Sse("response.function_call_arguments.delta", new { item_id = "fc_1", delta });

    private static string ItemDone(string arguments) =>
        Sse("response.output_item.done", new { item = new { id = "fc_1", type = "function_call", call_id = "call_1", name = "ReplaceSnippet", arguments } });

    private static string Completed(string arguments) =>
        Sse("response.completed", new { response = new { output = new[] { new { type = "function_call", call_id = "call_1", name = "ReplaceSnippet", arguments } } } });

    private sealed class FixedStreamHandler(string sseBody) : HttpMessageHandler
    {
        public int ResponsesRequests
        {
            get; private set;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith("/responses", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            ResponsesRequests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(sseBody, Encoding.UTF8, "text/event-stream"),
            });
        }
    }

    private sealed class CapturingLogger : ILogger<LmStudioAgentClient>
    {
        public List<string?> Events { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Events.Add(eventId.Name);
    }
}
