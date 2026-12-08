// Coverage for plan_stateless_http_toolset_enablement.md Step 3: a toolset switched on the HTTP host reaches the client.
// The host is built the way ServerHttp.cs builds it (claude-lean, McpHttpTransportSetup.Configure, MapMcp("/mcp")) on a
// loopback ephemeral port. A 2025-11-25 client gets a session and tools/list_changed; a 2026-07-28 client is served
// statelessly and sees the change on its next tools/list.
// No [NonParallelizable]: nothing here mutates process-wide state (see AssemblyInfo.cs). Each test owns its WebApplication
// and its port. The helpers are copied from McpToolsetControlTests.LiveServer, which is private to that class and is not changed.
// Names: the plan wrote the toolset "declarations", but McpToolsetControl names and --toolsets now resolve tool and class
// names only (the set name is rejected), so the tests enable the declarations toolset's tool TypedMember by name.
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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

    /// <summary>
    /// Counts the tools/list_changed notifications one client receives and wakes waiters. Created before the client so the
    /// notifications sent during the handshake are not missed.
    /// </summary>
    private sealed class ListChangedProbe
    {
        private int _count;

        public SemaphoreSlim Signal { get; } = new(0);

        public int Count => Volatile.Read(ref _count);

        public void Record()
        {
            Interlocked.Increment(ref _count);
            Signal.Release();
        }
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

        public required ListChangedProbe Probe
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
            builder.Services.AddRoslynSentinelEnginesAdvanced();
            builder.Services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
            builder.Services.AddMcpServer()
                .WithHttpTransport(McpHttpTransportSetup.Configure)
                .AddRoslynSentinelToolsAdvanced(
                    builder.Services,
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "claude-lean" },
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase));

            var app = builder.Build();
            app.MapMcp("/mcp");

            if (startupArgs is not null)
            {
                var warnings = ServerStartupHelpers.ApplyStartupToolsets(app.Services, startupArgs);
                Assert.That(warnings, Is.Empty, string.Join("; ", warnings));
            }

            await app.StartAsync(cancellationToken);
            var endpoint = new Uri(new Uri(app.Urls.First()), "/mcp");

            // Registered through the options, not after CreateAsync: the server can send list_changed during the handshake.
            var probe = new ListChangedProbe();
            var clientOptions = new McpClientOptions
            {
                ProtocolVersion = protocolVersion,
                Handlers = new McpClientHandlers
                {
                    NotificationHandlers =
                    [
                        new KeyValuePair<string, Func<JsonRpcNotification, CancellationToken, ValueTask>>(
                            NotificationMethods.ToolListChangedNotification,
                            (_, _) =>
                            {
                                probe.Record();
                                return default;
                            }),
                    ],
                },
            };
            var transport = new HttpClientTransport(
                new HttpClientTransportOptions { Endpoint = endpoint },
                loggerFactory: NullLoggerFactory.Instance);
            var client = await McpClient.CreateAsync(transport, clientOptions: clientOptions, cancellationToken: cancellationToken);

            return new HttpLiveServer { App = app, Client = client, Probe = probe };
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
}
