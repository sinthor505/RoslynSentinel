using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RoslynSentinel.AgentLoop;
using RoslynSentinel.Common.Llm;

namespace RoslynSentinel.Tests.Harness;

/// <summary>
/// Shared DI registration for the ModelEval fixtures' <see cref="LmStudioAgentClient"/>.
/// </summary>
public static class ModelEvalServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="LmStudioAgentClient"/> as a typed <see cref="HttpClient"/> client whose
    /// <c>model</c> constructor argument is <see cref="LlmOptions.Model"/>, read when the client is
    /// resolved. A plain <c>AddHttpClient&lt;LmStudioAgentClient&gt;</c> cannot satisfy that bare
    /// <see cref="string"/> parameter, so every fixture registers the client through this method.
    /// </summary>
    /// <param name="services">The service collection to add the client to.</param>
    /// <param name="configureClient">Configures the <see cref="HttpClient"/> (BaseAddress, Timeout).</param>
    public static IHttpClientBuilder AddLmStudioAgentClient(
        this IServiceCollection services,
        Action<HttpClient> configureClient)
    {
        if (!LlmOptions.ShowDetail)
        {
            // Brief console: only warnings and above from the default console provider, plus the
            // summary provider's turn metrics. agent.log's file provider is unaffected.
            services.Configure<LoggerFilterOptions>(options => options.Rules.Add(
                new LoggerFilterRule("Console", null, LogLevel.Warning, null)));
            services.AddSingleton<ILoggerProvider, SummaryConsoleLoggerProvider>();
            if (LlmOptions.ShowStream)
            {
                services.Configure<LoggerFilterOptions>(options => options.Rules.Add(
                    new LoggerFilterRule("Console", LmStudioAgentClient.StreamLogCategory, LogLevel.Information, null)));
            }
        }

        if (!LlmOptions.ShowStream)
        {
            // Console only (provider alias "Console"); agent.log's file provider still receives the delta lines.
            services.Configure<LoggerFilterOptions>(options => options.Rules.Add(
                new LoggerFilterRule("Console", LmStudioAgentClient.StreamLogCategory, LogLevel.None, null)));
        }

        return services
            .AddHttpClient<LmStudioAgentClient>(configureClient)
            .AddTypedClient((http, sp) => new LmStudioAgentClient(
                http,
                LlmOptions.Model!,
                sp.GetRequiredService<ILogger<LmStudioAgentClient>>(),
                sp.GetRequiredService<ILoggerFactory>().CreateLogger(LmStudioAgentClient.StreamLogCategory)));
    }
}
