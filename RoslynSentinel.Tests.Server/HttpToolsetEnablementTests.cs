// Coverage for plan_stateless_http_toolset_enablement.md Step 3: a toolset switched on the HTTP host reaches the client.
// The host is built the way ServerHttp.cs builds it (claude-lean, McpHttpTransportSetup.Configure, MapMcp("/mcp")) on a
// loopback ephemeral port. A 2025-11-25 client gets a session and tools/list_changed; a 2026-07-28 client is served
// statelessly. One that opens subscriptions/listen is sent tools/list_changed over that stream (ToolListSubscriptionHandler);
// one that does not open it only sees the change on its next tools/list.
// No [NonParallelizable]: nothing here mutates process-wide state (see AssemblyInfo.cs). Each test owns its WebApplication
// and its port. The helpers are copied from McpToolsetControlTests.LiveServer, which is private to that class and is not changed.
// Names: the plan wrote the toolset "declarations", but McpToolsetControl names and --toolsets now resolve tool and class
// names only (the set name is rejected), so the tests enable the declarations toolset's tool TypedMember by name.
using System.Reflection;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Advanced;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class HttpToolsetEnablementTests
{
    private const string Reason = "http toolset enablement test call";
    private const string LegacyProtocol = "2025-11-25";
    private const string TypedMember = "TypedMember";
    private static readonly TimeSpan ListChangedTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(5);
    private const string ListenAll = """{"notifications":{"toolsListChanged":true}}""";
    private const string ListenNothing = """{"notifications":{}}""";

    /// <summary>
    /// Counts the notifications of one method that one client receives, keeps the latest params and wakes waiters. Created before the client so the
    /// notifications sent during the handshake are not missed.
    /// </summary>
    private sealed class NotificationProbe
    {
        private int _count;
        private JsonNode? _latest;

        public SemaphoreSlim Signal { get; } = new(0);

        public int Count => Volatile.Read(ref _count);

        public JsonNode? Latest => Volatile.Read(ref _latest);

        public void Record(JsonNode? parameters)
        {
            Volatile.Write(ref _latest, parameters);
            Interlocked.Increment(ref _count);
            Signal.Release();
        }
    }

    /// <summary>A client connected to a host, with its tools/list_changed and subscriptions/acknowledged probes.</summary>
    private sealed record ConnectedClient(McpClient Client, NotificationProbe ListChanged, NotificationProbe Ack) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Client.DisposeAsync();
    }

    private sealed class HttpLiveServer : IAsyncDisposable
    {
        public required WebApplication App
        {
            get; init;
        }

        public required McpClient Client
        {
            get; init;
        }

        public required NotificationProbe Probe
        {
            get; init;
        }

        public required Uri Endpoint
        {
            get; init;
        }

        public required NotificationProbe Ack
        {
            get; init;
        }

        /// <summary>
        /// Starts the ServerHttp-shaped host and connects one client. A null protocolVersion is the SDK default (2026-07-28).
        /// </summary>
        public static async Task<HttpLiveServer> StartAsync(string? protocolVersion, string[]? startupArgs = null)
        {
            var cancellationToken = TestContext.CurrentContext.CancellationToken;
            var builder = WebApplication.CreateBuilder([]);
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            // Host options first: AddRoslynSentinelEnginesBasic only TryAdds a Stdio default, so HTTP must be registered before it.
            builder.Services.AddRoslynSentinelHostOptions(OperatingMode.Production, HostTransport.Http, RespawnPolicy.None);
            builder.Services.AddRoslynSentinelEnginesBasic();
            builder.Services.AddRoslynSentinelEnginesAdvanced();
            builder.Services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
            builder.Services.AddMcpServer()
                .WithHttpTransport(McpHttpTransportSetup.Configure)
                .AddRoslynSentinelToolsAdvanced(
                    builder.Services,
                    LegacyModeToolset.ForModes(
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "claude-lean" },
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase)));

            var app = builder.Build();
            app.MapMcp("/mcp");

            if (startupArgs is not null)
            {
                var warnings = ServerStartupHelpers.ApplyStartupToolsets(app.Services, startupArgs);
                Assert.That(warnings, Is.Empty, string.Join("; ", warnings));
            }

            await app.StartAsync(cancellationToken);
            var endpoint = new Uri(new Uri(app.Urls.First()), "/mcp");

            var connected = await ConnectClientAsync(endpoint, protocolVersion);
            return new HttpLiveServer { App = app, Endpoint = endpoint, Client = connected.Client, Probe = connected.ListChanged, Ack = connected.Ack };
        }

        /// <summary>
        /// Connects one client to a running host. A null protocolVersion is the SDK default (2026-07-28).
        /// </summary>
        public static async Task<ConnectedClient> ConnectClientAsync(Uri endpoint, string? protocolVersion)
        {
            var cancellationToken = TestContext.CurrentContext.CancellationToken;

            // Registered through the options, not after CreateAsync: the server can send notifications during the handshake.
            var listChanged = new NotificationProbe();
            var ack = new NotificationProbe();
            var clientOptions = new McpClientOptions
            {
                ProtocolVersion = protocolVersion,
                Handlers = new McpClientHandlers
                {
                    NotificationHandlers =
                    [
                        new KeyValuePair<string, Func<JsonRpcNotification, CancellationToken, ValueTask>>(
                            NotificationMethods.ToolListChangedNotification,
                            (notification, _) =>
                            {
                                listChanged.Record(notification.Params);
                                return default;
                            }),
                        new KeyValuePair<string, Func<JsonRpcNotification, CancellationToken, ValueTask>>(
                            NotificationMethods.SubscriptionsAcknowledgedNotification,
                            (notification, _) =>
                            {
                                ack.Record(notification.Params);
                                return default;
                            }),
                    ],
                },
            };
            var transport = new HttpClientTransport(
                new HttpClientTransportOptions { Endpoint = endpoint },
                loggerFactory: NullLoggerFactory.Instance);
            var client = await McpClient.CreateAsync(transport, clientOptions: clientOptions, cancellationToken: cancellationToken);

            return new ConnectedClient(client, listChanged, ack);
        }

        public async Task<string[]> ToolNamesAsync()
        {
            var tools = await Client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
            return tools.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        public async Task<CallToolResult> ToggleAsync(string name, bool enabled) =>
            await Client.CallToolAsync(
                "McpToolsetControl",
                new Dictionary<string, object?>
                {
                    ["reason"] = Reason,
                    ["names"] = new[] { name },
                    ["enabled"] = enabled,
                },
                cancellationToken: TestContext.CurrentContext.CancellationToken);

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }

    [Test]
    public async Task LegacyClient_GetsSessionAndListChanged_AfterEnable()
    {
        await using var server = await HttpLiveServer.StartAsync(LegacyProtocol);
        Assert.That(server.Client.NegotiatedProtocolVersion, Is.EqualTo(LegacyProtocol));
        Assert.That(await server.ToolNamesAsync(), Does.Not.Contain(TypedMember));
        var before = server.Probe.Count;

        var on = await server.ToggleAsync(TypedMember, enabled: true);
        Assert.That(on.IsError, Is.Not.True);
        Assert.That(await server.Probe.Signal.WaitAsync(ListChangedTimeout), Is.True, "no tools/list_changed after enabling");
        await Task.Delay(300);
        Assert.That(server.Probe.Count - before, Is.EqualTo(1), "one notification for the enable");

        Assert.That(await server.ToolNamesAsync(), Does.Contain(TypedMember));
    }

    [Test]
    public async Task PerRequestClient_SeesEnabledToolsOnNextList()
    {
        await using var server = await HttpLiveServer.StartAsync(protocolVersion: null);
        Assert.That(server.Client.NegotiatedProtocolVersion, Is.EqualTo("2026-07-28"));
        Assert.That(await server.ToolNamesAsync(), Does.Not.Contain(TypedMember));

        var on = await server.ToggleAsync(TypedMember, enabled: true);
        Assert.That(on.IsError, Is.Not.True);
        Assert.That(await server.ToolNamesAsync(), Does.Contain(TypedMember));

        var off = await server.ToggleAsync(TypedMember, enabled: false);
        Assert.That(off.IsError, Is.Not.True);
        Assert.That(await server.ToolNamesAsync(), Does.Not.Contain(TypedMember));
    }

    [Test]
    public async Task StartupToolsets_AppearForPerRequestClient()
    {
        await using var server = await HttpLiveServer.StartAsync(protocolVersion: null, startupArgs: ["--toolsets=TypedMember"]);

        Assert.That(await server.ToolNamesAsync(), Does.Contain(TypedMember));
    }

    private static Task StartListen(McpClient client, string notificationsJson, CancellationToken cancellationToken) =>
        client.SendRequestAsync(
            new JsonRpcRequest { Method = RequestMethods.SubscriptionsListen, Params = JsonNode.Parse(notificationsJson) },
            cancellationToken);

    private static async Task CancelListenAsync(CancellationTokenSource cts, params Task[] listens)
    {
        cts.Cancel();
        foreach (var listen in listens)
        {
            try
            {
                await listen;
            }
            catch (Exception ex) when (ex is OperationCanceledException or ModelContextProtocol.McpException)
            {
                // The listen request is long-lived; cancelling it ends the subscription.
            }
        }
    }

    private static async Task WaitForSignalAsync(NotificationProbe probe, string because)
    {
        Assert.That(await probe.Signal.WaitAsync(ListChangedTimeout), Is.True, because);
    }

    /// <summary>
    /// Counts the handlers on the shared tool collection's Changed event. The SDK exposes no count, so this reads the event's
    /// private backing field: a field-like event keeps its delegate chain in a private field with the event's name.
    /// </summary>
    private static int ChangedSubscriberCount(HttpLiveServer server)
    {
        var tools = server.App.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection;
        Assert.That(tools, Is.Not.Null, "the host registers a shared tool collection");
        FieldInfo? field = null;
        for (var type = tools!.GetType(); type is not null && field is null; type = type.BaseType)
        {
            field = type.GetField("Changed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        }

        Assert.That(field, Is.Not.Null, "the private backing field of the Changed event was not found; the SDK layout changed");
        var handlers = (Delegate?)field!.GetValue(tools);
        return handlers?.GetInvocationList().Length ?? 0;
    }

    private static async Task<int> WaitForSubscriberCountAsync(HttpLiveServer server, int expected)
    {
        var deadline = DateTime.UtcNow + ListChangedTimeout;
        var count = ChangedSubscriberCount(server);
        while (count != expected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
            count = ChangedSubscriberCount(server);
        }

        return count;
    }

    [Test]
    public async Task PerRequestClient_IsToldListChangedIsSupported()
    {
        await using var server = await HttpLiveServer.StartAsync(protocolVersion: null);
        Assert.That(server.Client.NegotiatedProtocolVersion, Is.EqualTo("2026-07-28"));
        Assert.That(server.Client.ServerCapabilities.Tools?.ListChanged, Is.True);
    }

    [Test]
    public async Task SubscribedPerRequestClient_GetsOneListChangedAfterAck_ThenOnePerChange()
    {
        await using var server = await HttpLiveServer.StartAsync(protocolVersion: null);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CurrentContext.CancellationToken);
        var listen = StartListen(server.Client, ListenAll, cts.Token);

        await WaitForSignalAsync(server.Ack, "no subscriptions/acknowledged after listen");
        Assert.That(server.Ack.Latest?["notifications"]?["toolsListChanged"]?.GetValue<bool>(), Is.True, "the ack grants toolsListChanged");
        await WaitForSignalAsync(server.Probe, "no initial tools/list_changed after the ack");
        await Task.Delay(300);
        Assert.That(server.Probe.Count, Is.EqualTo(1), "exactly one list_changed although nothing changed");

        var on = await server.ToggleAsync(TypedMember, enabled: true);
        Assert.That(on.IsError, Is.Not.True);
        await WaitForSignalAsync(server.Probe, "no tools/list_changed after enabling");
        await Task.Delay(300);
        Assert.That(server.Probe.Count, Is.EqualTo(2), "exactly one more for the enable");
        Assert.That(await server.ToolNamesAsync(), Does.Contain(TypedMember), "the enabled tool is listed while the stream is open");

        var off = await server.ToggleAsync(TypedMember, enabled: false);
        Assert.That(off.IsError, Is.Not.True);
        await WaitForSignalAsync(server.Probe, "no tools/list_changed after disabling");
        await Task.Delay(300);
        Assert.That(server.Probe.Count, Is.EqualTo(3), "exactly one more for the disable");

        var ackId = server.Ack.Latest?["_meta"]?[MetaKeys.SubscriptionId];
        var listId = server.Probe.Latest?["_meta"]?[MetaKeys.SubscriptionId];
        Assert.That(ackId, Is.Not.Null, "the ack carries a subscription id");
        Assert.That(listId?.ToJsonString(), Is.EqualTo(ackId!.ToJsonString()), "the list_changed carries the ack's subscription id");

        await CancelListenAsync(cts, listen);
    }

    [Test]
    public async Task TwoSubscribers_EachGetOneNotificationPerChange()
    {
        await using var server = await HttpLiveServer.StartAsync(protocolVersion: null);
        await using var second = await HttpLiveServer.ConnectClientAsync(server.Endpoint, protocolVersion: null);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CurrentContext.CancellationToken);
        var listenFirst = StartListen(server.Client, ListenAll, cts.Token);
        var listenSecond = StartListen(second.Client, ListenAll, cts.Token);

        await WaitForSignalAsync(server.Probe, "the first subscriber got no initial tools/list_changed");
        await WaitForSignalAsync(second.ListChanged, "the second subscriber got no initial tools/list_changed");
        await Task.Delay(300);
        var firstBefore = server.Probe.Count;
        var secondBefore = second.ListChanged.Count;

        var on = await server.ToggleAsync(TypedMember, enabled: true);
        Assert.That(on.IsError, Is.Not.True);
        await WaitForSignalAsync(server.Probe, "the first subscriber got no tools/list_changed for the enable");
        await WaitForSignalAsync(second.ListChanged, "the second subscriber got no tools/list_changed for the enable");
        await Task.Delay(300);
        Assert.That(server.Probe.Count - firstBefore, Is.EqualTo(1), "the first subscriber gets exactly one for the enable");
        Assert.That(second.ListChanged.Count - secondBefore, Is.EqualTo(1), "the second subscriber gets exactly one for the enable");

        await CancelListenAsync(cts, listenFirst, listenSecond);
    }

    [Test]
    public async Task Listen_WithoutToolsListChanged_GrantsNothingAndCompletes()
    {
        await using var server = await HttpLiveServer.StartAsync(protocolVersion: null);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CurrentContext.CancellationToken);
        var listen = StartListen(server.Client, ListenNothing, cts.Token);

        var finished = await Task.WhenAny(listen, Task.Delay(ListChangedTimeout));
        Assert.That(finished, Is.SameAs(listen), "the listen request without toolsListChanged did not complete within 10 s");
        await listen;

        await WaitForSignalAsync(server.Ack, "no subscriptions/acknowledged for the empty listen");
        Assert.That(server.Ack.Latest?["notifications"]?["toolsListChanged"]?.GetValue<bool>() ?? false, Is.False, "nothing is granted");

        var before = server.Probe.Count;
        var on = await server.ToggleAsync(TypedMember, enabled: true);
        Assert.That(on.IsError, Is.Not.True);
        await Task.Delay(300);
        Assert.That(server.Probe.Count - before, Is.Zero, "no tools/list_changed reaches a client that was granted nothing");
    }

    [Test]
    public async Task CancelledSubscription_RemovesItsChangedHandler()
    {
        await using var server = await HttpLiveServer.StartAsync(protocolVersion: null);
        var before = ChangedSubscriberCount(server);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CurrentContext.CancellationToken);
        var listen = StartListen(server.Client, ListenAll, cts.Token);

        await WaitForSignalAsync(server.Ack, "no subscriptions/acknowledged after listen");
        await WaitForSignalAsync(server.Probe, "no initial tools/list_changed after the ack");
        Assert.That(ChangedSubscriberCount(server), Is.EqualTo(before + 1), "the open subscription added one Changed handler");

        await CancelListenAsync(cts, listen);
        Assert.That(
            await WaitForSubscriberCountAsync(server, before),
            Is.EqualTo(before),
            "the cancelled subscription did not remove its Changed handler within 10 s");
    }

    [Test]
    public async Task OpenSubscription_DoesNotDelayHostStop()
    {
        await using var server = await HttpLiveServer.StartAsync(protocolVersion: null);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CurrentContext.CancellationToken);
        var listen = StartListen(server.Client, ListenAll, cts.Token);

        await WaitForSignalAsync(server.Ack, "no subscriptions/acknowledged after listen");
        await WaitForSignalAsync(server.Probe, "no initial tools/list_changed after the ack");

        var stop = server.App.StopAsync();
        var finished = await Task.WhenAny(stop, Task.Delay(ShutdownTimeout));
        Assert.That(finished, Is.SameAs(stop), "host stop waited on the open subscription for more than 5 s");
        await stop;

        await CancelListenAsync(cts, listen);
    }
}
