using System.Net;
using System.Text;

using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Tests.Common;

// LlmHostCheck.CheckAsync against a stub HttpMessageHandler: no network. Asserts the failure code, never message text.
[TestFixture]
public class LlmHostCheckTests
{
    private const string BaseUrl = "http://model-host.invalid/v1";

    private static HttpClient ClientAnswering(Func<HttpRequestMessage, HttpResponseMessage> answer) =>
        new(new StubHandler(answer));

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Test]
    public async Task Check_HostUnreachable_IsPreconditionNotMet()
    {
        using var http = ClientAnswering(_ => throw new HttpRequestException("connection refused"));

        var error = await LlmHostCheck.CheckAsync(BaseUrl, "any-model", "Nothing was written.", CancellationToken.None, http);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
    }

    [Test]
    public async Task Check_HostAnswersWithErrorStatus_IsPreconditionNotMet()
    {
        using var http = ClientAnswering(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var error = await LlmHostCheck.CheckAsync(BaseUrl, "any-model", "Nothing was written.", CancellationToken.None, http);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
    }

    [Test]
    public async Task Check_ModelNotListed_IsNotFound()
    {
        using var http = ClientAnswering(_ => Json("""{"data":[{"id":"alpha-model"}]}"""));

        var error = await LlmHostCheck.CheckAsync(BaseUrl, "gamma-model", "Nothing was written.", CancellationToken.None, http);

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task Check_ModelListed_IsNull_AndAsksTheModelsUrl()
    {
        Uri? requested = null;
        using var http = ClientAnswering(request =>
        {
            requested = request.RequestUri;
            return Json("""{"data":[{"id":"org/Alpha-Model"}]}""");
        });

        var error = await LlmHostCheck.CheckAsync(BaseUrl + "/", "alpha-model", "Nothing was written.", CancellationToken.None, http);

        Assert.That(error, Is.Null);
        Assert.That(requested, Is.EqualTo(new Uri(BaseUrl + "/models")));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}
