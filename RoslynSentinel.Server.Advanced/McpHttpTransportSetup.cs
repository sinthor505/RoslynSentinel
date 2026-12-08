using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Configures the MCP HTTP transport for the Advanced HTTP host.
/// </summary>
/// <remarks>
/// Sessions are stateful only for clients that send initialize (plan_stateless_http_toolset_enablement, Decisions 1-2).
/// The SDK builds fresh McpServerOptions per request and, with ConfigureSessionOptions set, per stateful session.
/// Each session shares the singleton McpServerOptions.ToolCollection, so ToolsetService changes and the
/// Changed-driven tools/list_changed notifications stay live for every session. All HTTP clients of one server
/// share one toolset state; this is accepted.
/// A 2026-07-28 client has no session. It gets tools/list_changed over its subscriptions/listen stream, served by
/// <see cref="ToolListSubscriptionHandler"/>; setting that handler also makes server/discover advertise tools.listChanged.
/// </remarks>
public static class McpHttpTransportSetup
{
    /// <summary>
    /// Applies the session mode, the shared tool collection and the tool-list subscription handler to the HTTP transport options.
    /// </summary>
    /// <param name="options">The HTTP transport options to configure.</param>
    public static void Configure(HttpServerTransportOptions options)
    {
        options.SessionMode = HttpServerSessionMode.StatefulForInitializeClients;
        options.ConfigureSessionOptions = (context, sessionOptions, _) =>
        {
            var tools = context.RequestServices
                .GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection;
            sessionOptions.ToolCollection = tools;
            if (tools is not null)
            {
                sessionOptions.Handlers.SubscriptionsListenHandler = ToolListSubscriptionHandler.Create(
                    tools,
                    context.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
            }

            return Task.CompletedTask;
        };
    }
}
