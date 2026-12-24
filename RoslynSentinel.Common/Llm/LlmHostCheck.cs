using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.Llm;

/// <summary>
/// The pre-run model host check shared by SubAgent and the LLM client: one <c>GET &lt;baseUrl&gt;/models</c>
/// (OpenAI-compatible, served by both llama-server and LM Studio) that must answer within <see cref="Timeout"/>
/// and list the model.
/// </summary>
public static class LlmHostCheck
{
    /// <summary>How long the <c>GET &lt;baseUrl&gt;/models</c> may take before the host counts as unreachable.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>Most model ids named in a "models present" error.</summary>
    private const int MaxListedModels = 30;

    /// <summary>
    /// Checks the host. Returns null when it answers and lists <paramref name="model"/>; PreconditionNotMet when it is
    /// unreachable or answers with an error status; NotFound when it does not list the model. A cancelled
    /// <paramref name="cancellationToken"/> throws.
    /// </summary>
    /// <param name="baseUrl">The model host's /v1 root.</param>
    /// <param name="model">The model id that must be listed.</param>
    /// <param name="outcome">Closing sentence of each error text, saying what the refusal left undone (for example "Nothing was launched.").</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <param name="httpClient">A client to send the request with; null makes a short-lived one. A passed client is not disposed.</param>
    public static async Task<ResultError?> CheckAsync(
        string baseUrl, string model, string outcome, CancellationToken cancellationToken, HttpClient? httpClient = null)
    {
        var modelsUrl = baseUrl.TrimEnd('/') + "/models";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        string body;
        var ownedClient = httpClient is null ? new HttpClient() : null;
        try
        {
            var http = httpClient ?? ownedClient!;
            using var response = await http.GetAsync(modelsUrl, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                return new ResultError(FailureCode.PreconditionNotMet,
                    $"The model host did not accept the pre-run check: GET {modelsUrl} answered {(int)response.StatusCode} {response.StatusCode}. {outcome}");
            }

            body = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new ResultError(FailureCode.PreconditionNotMet,
                $"The model host is unreachable: GET {modelsUrl} did not answer within {Timeout.TotalSeconds:0} s (TimeoutException). {outcome}");
        }
        catch (Exception ex)
        {
            var kind = ex.InnerException is null ? ex.GetType().Name : $"{ex.GetType().Name} ({ex.InnerException.GetType().Name})";
            return new ResultError(FailureCode.PreconditionNotMet,
                $"The model host is unreachable: GET {modelsUrl} failed with {kind}. {outcome}");
        }
        finally
        {
            ownedClient?.Dispose();
        }

        var listed = LlamaServerModels.Parse(body);
        if (LlamaServerModels.FindListed(listed, model) is not null)
        {
            return null;
        }

        var present = listed.Count == 0
            ? "none (the host answered but listed no models)"
            : string.Join(", ", listed.Take(MaxListedModels).Select(m => m.Id)) + (listed.Count > MaxListedModels ? $" ... ({listed.Count} in total)" : "");
        return new ResultError(FailureCode.NotFound,
            $"Model '{model}' is not in the model list of {modelsUrl}. Models present: {present}. {outcome}");
    }
}
