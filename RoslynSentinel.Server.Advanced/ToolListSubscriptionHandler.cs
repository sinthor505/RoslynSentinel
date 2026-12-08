using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Serves <c>subscriptions/listen</c> on stdio and HTTP, so a 2026-07-28 client is told when the tool list changes.
/// </summary>
/// <remarks>
/// Replaces the SDK's built-in handler completely, for two reasons. On HTTP a 2026-07-28 request is stateless, and the
/// built-in handler grants nothing there and ends the stream at once. On stdio it delivers changes but sends nothing when
/// the subscription opens, so a client would keep a stale list after a server restart. Only tool-list changes are granted:
/// this server has no prompts or resources, so add them here if that changes.
/// </remarks>
public static class ToolListSubscriptionHandler
{
    /// <summary>
    /// Acknowledges the subscription, sends one <c>tools/list_changed</c>, then one per change of the live tool collection
    /// until the client cancels or disconnects, or the host stops.
    /// </summary>
    public static async ValueTask<EmptyResult> HandleAsync(
        RequestContext<SubscriptionsListenRequestParams> request,
        CancellationToken cancellationToken)
    {
        var subscriptionId = request.JsonRpcRequest.Id;

        // The collection ToolsetService changes: the host's own options on stdio, shared into each HTTP request by McpHttpTransportSetup.
        if (request.Params?.Notifications?.ToolsListChanged != true || request.Server.ServerOptions.ToolCollection is not { } tools)
        {
            // Nothing this server can deliver was asked for: grant nothing and end the stream, like the built-in handler.
            await SendAcknowledgedAsync(request.Server, subscriptionId, new SubscriptionsListenNotifications(), cancellationToken).ConfigureAwait(false);
            return new EmptyResult();
        }

        // One slot: changes that arrive while a notification is being sent merge into the next one.
        var signal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

        // The first signal is sent right after the acknowledgement: a change made before this stream opened (or while an
        // earlier one was down) was not delivered, so the client re-lists once.
        signal.Writer.TryWrite(true);

        EventHandler changed = (_, _) => signal.Writer.TryWrite(true);

        // Ends with the host too, so an open stream does not hold up the shutdown.
        var stopping = request.Services?.GetService<IHostApplicationLifetime>()?.ApplicationStopping ?? CancellationToken.None;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopping);

        // Subscribed before the acknowledgement, so no change is lost between the two.
        tools.Changed += changed;
        try
        {
            await SendAcknowledgedAsync(request.Server, subscriptionId, new SubscriptionsListenNotifications { ToolsListChanged = true }, lifetime.Token).ConfigureAwait(false);
            await foreach (var _ in signal.Reader.ReadAllAsync(lifetime.Token).ConfigureAwait(false))
            {
                await SendAsync(request.Server, subscriptionId, NotificationMethods.ToolListChangedNotification, new JsonObject(), lifetime.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // The client disconnected or the host is stopping: the normal end of a subscription.
        }
        finally
        {
            tools.Changed -= changed;
        }

        return new EmptyResult();
    }

    private static Task SendAcknowledgedAsync(McpServer server, RequestId subscriptionId, SubscriptionsListenNotifications granted, CancellationToken cancellationToken)
    {
        var parameters = JsonSerializer.SerializeToNode(
            new SubscriptionsAcknowledgedNotificationParams { Notifications = granted },
            McpJsonUtilities.DefaultOptions)!.AsObject();
        return SendAsync(server, subscriptionId, NotificationMethods.SubscriptionsAcknowledgedNotification, parameters, cancellationToken);
    }

    /// <summary>Sends one notification on the listen request's own stream, tagged with the subscription id.</summary>
    private static Task SendAsync(McpServer server, RequestId subscriptionId, string method, JsonObject parameters, CancellationToken cancellationToken)
    {
        parameters["_meta"] = new JsonObject
        {
            // The id keeps its JSON type (string or number), as the client sent it.
            [MetaKeys.SubscriptionId] = JsonSerializer.SerializeToNode(subscriptionId, McpJsonUtilities.DefaultOptions),
        };
        return server.SendMessageAsync(new JsonRpcNotification { Method = method, Params = parameters }, cancellationToken);
    }
}
