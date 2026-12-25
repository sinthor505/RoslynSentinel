using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Server.Advanced.Llm;

namespace RoslynSentinel.Tests.Server;

// LlmOptions is static (process-wide) and reads ROSLYNSENTINEL_LLM_MODEL, so this fixture mutates shared state and must not
// run in parallel with other fixtures that read it; SetUp/TearDown clear the env var and re-run Configure to restore it.
[TestFixture]
[NonParallelizable]
public class LmStudioClientReadinessTests
{
    private const string ModelEnv = "ROSLYNSENTINEL_LLM_MODEL";
    private string? _savedEnv;

    [SetUp]
    public void ClearModel()
    {
        _savedEnv = Environment.GetEnvironmentVariable(ModelEnv);
        Environment.SetEnvironmentVariable(ModelEnv, null);
        LlmOptions.Configure([]);
    }

    [TearDown]
    public void RestoreModel()
    {
        Environment.SetEnvironmentVariable(ModelEnv, _savedEnv);
        LlmOptions.Configure([]);
    }

    private static LmStudioClient NewClient(Func<HttpRequestMessage, HttpResponseMessage> answer) =>
        new(new HttpClient(new StubHandler(answer)) { BaseAddress = new Uri("http://model-host.invalid/v1/") },
            NullLogger<LmStudioClient>.Instance);

    [Test]
    public async Task NoModelConfigured_ConstructsAndCheckReadyIsPreconditionNotMet()
    {
        var calls = 0;
        var client = NewClient(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var error = await client.CheckReadyAsync();

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
        Assert.That(calls, Is.Zero, "No model means nothing to look up on the host.");
    }

    [Test]
    public async Task NoModelConfigured_CompleteAsyncThrowsPreconditionNotMet()
    {
        var client = NewClient(_ => new HttpResponseMessage(HttpStatusCode.OK));

        var thrown = await Assert.ThrowsAsync<EditRefusedException>(() => client.CompleteAsync("system", "user", 16));

        Assert.That(thrown!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
    }

    [Test]
    public async Task ModelConfigured_ListedOnHost_CheckReadyIsNull()
    {
        LlmOptions.Configure(["--llm-model", "alpha-model"]);
        var client = NewClient(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"id":"alpha-model"}]}""", Encoding.UTF8, "application/json"),
        });

        Assert.That(await client.CheckReadyAsync(), Is.Null);
    }

    [Test]
    public async Task ModelConfigured_NotListedOnHost_CheckReadyIsNotFound()
    {
        LlmOptions.Configure(["--llm-model", "alpha-model"]);
        var client = NewClient(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[{"id":"beta-model"}]}""", Encoding.UTF8, "application/json"),
        });

        var error = await client.CheckReadyAsync();

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}
