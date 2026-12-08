using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Common.Llm;

namespace RoslynSentinel.Tests.ModelEval.ErrorVariants;

/// <summary>
/// A status=incomplete response (the turn was cut off, e.g. at max_output_tokens) is deterministic: CompleteAsync throws
/// ResponseIncompleteException once, with its reason, and does not retry. Scripted model host; no LM Studio needed.
/// </summary>
[TestFixture]
// LlmOptions.Configure is global state, so these fixtures must not run in parallel with each other.
[NonParallelizable]
public class LmStudioAgentClientIncompleteResponseTests
{
    [SetUp]
    public void SetUp()
    {
        LlmOptions.Configure([]);
    }

    [TearDown]
    public void TearDown()
    {
        LlmOptions.Configure([]);
    }

    [Test]
    public async Task CompleteAsync_WhenResponseIsIncomplete_ThrowsResponseIncompleteWithTheReason()
    {
        var handler = new ScriptedModelHandler(ScriptedModelHandler.IncompleteMessageSse("partial", "max_output_tokens"));
        var client = NewClient(handler);

        var ex = await Assert.ThrowsAsync<ResponseIncompleteException>(() => CompleteOnceAsync(client));

        Assert.That(ex!.Reason, Is.EqualTo("max_output_tokens"));
        // Not an InvalidOperationException, so the generic retry filter in CompleteAsync does not catch it.
        Assert.That(ex, Is.Not.InstanceOf<InvalidOperationException>());
        // The same prompt truncates again, so the turn is never re-sent.
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    private static LmStudioAgentClient NewClient(ScriptedModelHandler handler)
    {
        LlmOptions.Configure(["--llm-model", "incomplete-test-model"]);
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost/v1/"),
        };
        return new LmStudioAgentClient(httpClient, "incomplete-test-model", NullLogger<LmStudioAgentClient>.Instance);
    }

    private static Task<AgentChatMessage> CompleteOnceAsync(LmStudioAgentClient client)
    {
        var messages = new[] { new AgentChatMessage { Role = "user", Content = "hello" } };
        return client.CompleteAsync(messages, [], 256, TestContext.CurrentContext.CancellationToken);
    }
}
