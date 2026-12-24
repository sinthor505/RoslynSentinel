using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.Llm;

/// <summary>Server-side single-turn LLM completion, for tools that generate prose from code (e.g. BulkComment).</summary>
public interface ILlmClient
{
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks, before any work is seeded, that the client can reach its model host and that the host lists the model.
    /// Returns null when ready; PreconditionNotMet when the model is not configured or the host is unreachable;
    /// NotFound when the host does not list the model. The default is ready, so a client with no host (a fake) needs no override.
    /// </summary>
    Task<ResultError?> CheckReadyAsync(CancellationToken cancellationToken = default) => Task.FromResult<ResultError?>(null);
}
