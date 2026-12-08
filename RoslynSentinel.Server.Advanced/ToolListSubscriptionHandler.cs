using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Serves <c>subscriptions/listen</c> on the HTTP host, so a 2026-07-28 client is told when the tool list changes.
/// </summary>
/// <remarks>
/// A 2026-07-28 HTTP request is stateless, and the SDK's built-in handler grants nothing there and ends the stream at once.
/// This handler replaces it: the held-open response of the listen request carries the notifications. HTTP only: the
/// replacement is total, and on stdio the built-in handler already delivers tools/list_changed.
/// </remarks>
public static class ToolListSubscriptionHandler
{
    /// <summary>
    /// Creates a handler that streams <c>tools/list_changed</c> for every change of <paramref name="tools"/>.
    /// </summary>
    /// <param name="tools">The live tool collection shared by every session.</param>
    /// <param name="stopping">Ends open streams when the host stops, so they do not hold up the shutdown.</param>
    public static McpRequestHandler<SubscriptionsListenRequestParams, EmptyResult> Create(
        McpServerPrimitiveCollection<McpServerTool> tools,
        CancellationToken stopping) =>
        (request, cancellationToken) => ListenAsync(request, tools, stopping, cancellationToken);

    private static async ValueTask<EmptyResult> ListenAsync(
        RequestContext<SubscriptionsListenRequestParams> request,
        McpServerPrimitiveCollection<McpServerTool> tools,
        CancellationToken stopping,
        CancellationToken cancellationToken)
    {
        var subscriptionId = request.JsonRpcRequest.Id;
        if (request.Params?.Notifications?.ToolsListChanged != true)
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
