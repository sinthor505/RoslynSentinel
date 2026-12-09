// Coverage for proposal_reduce_tool_schema_token_cost.md Step 4b, slice 4b-2: McpToolsetControlTool switches
// on-demand toolsets on and off at runtime, only in claude-lean. Three layers:
//   1. ToolsetService unit tests against a bare McpServerOptions (no host).
//   2. Schema parity: a tool the service builds is identical to the same tool registered at startup.
//   3. In-process MCP host (same shape as ClaudeLeanModeTests): list_changed really reaches a client,
//      an enabled tool is callable, dependencies of on-demand classes resolve, other modes lack the tool.
using System.IO.Pipelines;
using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class McpToolsetControlTests
{
    private const string Reason = "toolset control test call";

    private static readonly System.Reflection.Assembly[] ToolAssemblies =
        [typeof(ServerStatusTools).Assembly, typeof(AdvancedRefactoringTools).Assembly];

    // ---- helpers: bare service ----

    private static (ToolsetService Service, McpServerPrimitiveCollection<McpServerTool> Collection) CreateService(bool withCollection = true)
    {
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        var options = Options.Create(new McpServerOptions { ToolCollection = withCollection ? collection : null });
        var service = new ToolsetService(
            new ToolSurfaceController(options),
            new ServiceCollection().BuildServiceProvider(),
            ToolClassRegistry.ClaudeLeanOnDemandToolClasses,
            () => ToolAssemblies);
        return (service, collection);
    }

    private static string[] AllSetToolNames(ToolSetName set) => ToolsetCatalog.GetToolNames(set).ToArray();

    // ---- ToolsetService ----

    [TestCase(ToolSetName.declarations)]
    [TestCase(ToolSetName.moveExtract)]
    [TestCase(ToolSetName.projectAdmin)]
    [TestCase(ToolSetName.testCategories)]
    [TestCase(ToolSetName.modelEval)]
    [TestCase(ToolSetName.git)]
    public void Enable_AddsTheWholeSet_AndAccountsForEveryName(ToolSetName set)
    {
        var (service, collection) = CreateService();

        var change = service.SetEnabled(set, enabled: true);

        Assert.That(change.Enabled, Is.True);
        Assert.That(change.Changed, Is.True);
        Assert.That(change.UnavailableTools, Is.Empty, "with both tool assemblies loaded every catalog name must resolve");
        Assert.That(change.AddedTools, Is.EquivalentTo(AllSetToolNames(set)));
        Assert.That(collection.PrimitiveNames, Is.EquivalentTo(AllSetToolNames(set)));
        Assert.That(change.ActiveTools, Is.EquivalentTo(AllSetToolNames(set)));
        Assert.That(service.EnabledToolSets, Is.EqualTo(new[] { set }));
    }

    [Test]
    public void Enable_IsIdempotent_AndRaisesChangedOnce()
    {
        var (service, collection) = CreateService();
        int changed = 0;
        collection.Changed += (_, _) => changed++;

        service.SetEnabled(ToolSetName.declarations, true);
        int countAfterFirst = collection.Count;
        var second = service.SetEnabled(ToolSetName.declarations, true);

        Assert.That(second.Changed, Is.False);
        Assert.That(second.AddedTools, Is.Empty);
        Assert.That(collection.Count, Is.EqualTo(countAfterFirst));
        Assert.That(changed, Is.EqualTo(1), "enabling a whole toolset must be one list_changed, not one per tool; the repeat must be none");
    }

    [Test]
    public void EnabledToolSetsChanged_RaisedOnceOnRealChange_NotOnIdempotentCall()
    {
        var (service, _) = CreateService();
        var raised = new List<ToolSetName[]>();
        service.EnabledToolSetsChanged += sets => raised.Add(sets.ToArray());

        service.SetEnabled(ToolSetName.git, true);
        Assert.That(raised, Has.Count.EqualTo(1));
        Assert.That(raised[0], Is.EquivalentTo(new[] { ToolSetName.git }));

        service.SetEnabled(ToolSetName.git, true);
        Assert.That(raised, Has.Count.EqualTo(1), "re-enabling an enabled set is not a change and must not raise");

        service.SetEnabled(ToolSetName.declarations, true);
        Assert.That(raised, Has.Count.EqualTo(2));
        Assert.That(raised[1], Is.EquivalentTo(new[] { ToolSetName.git, ToolSetName.declarations }));

        service.SetEnabled(ToolSetName.git, false);
        Assert.That(raised, Has.Count.EqualTo(3));
        Assert.That(raised[2], Is.EqualTo(new[] { ToolSetName.declarations }));

        service.SetEnabled(ToolSetName.git, false);
        Assert.That(raised, Has.Count.EqualTo(3), "disabling an already-disabled set is not a change and must not raise");
    }

    [Test]
    public void EnabledToolSetsChanged_ThrowingSubscriber_DoesNotBreakSetEnabled()
    {
        var (service, _) = CreateService();
        service.EnabledToolSetsChanged += _ => throw new InvalidOperationException("subscriber failure");

        Assert.DoesNotThrow(() => service.SetEnabled(ToolSetName.git, true));
        Assert.That(service.EnabledToolSets, Does.Contain(ToolSetName.git));
    }

    [Test]
    public void Disable_RemovesExactlyWhatWasAdded_AndIsIdempotent()
    {
        var (service, collection) = CreateService();
        service.SetEnabled(ToolSetName.declarations, true);
        service.SetEnabled(ToolSetName.projectAdmin, true);
        int changed = 0;
        collection.Changed += (_, _) => changed++;

        var off = service.SetEnabled(ToolSetName.declarations, false);
        var offAgain = service.SetEnabled(ToolSetName.declarations, false);

        Assert.That(off.Changed, Is.True);
        Assert.That(off.Enabled, Is.False);
        Assert.That(off.RemovedTools, Is.EquivalentTo(AllSetToolNames(ToolSetName.declarations)));
        Assert.That(collection.PrimitiveNames, Is.EquivalentTo(AllSetToolNames(ToolSetName.projectAdmin)));
        Assert.That(offAgain.Changed, Is.False);
        Assert.That(offAgain.RemovedTools, Is.Empty);
        Assert.That(changed, Is.EqualTo(1));
        Assert.That(service.EnabledToolSets, Is.EqualTo(new[] { ToolSetName.projectAdmin }));
    }

    [Test]
    public void Disable_WhenNeverEnabled_IsANoOp()
    {
        var (service, collection) = CreateService();
        int changed = 0;
        collection.Changed += (_, _) => changed++;

        var change = service.SetEnabled(ToolSetName.moveExtract, false);

        Assert.That(change.Changed, Is.False);
        Assert.That(change.Enabled, Is.False);
        Assert.That(changed, Is.Zero);
    }

    [Test]
    public void Enable_NeverReplacesAnExistingTool_AndDisableLeavesItAlone()
    {
        var (service, collection) = CreateService();
        var startupTool = McpServerTool.Create((string x) => x, new McpServerToolCreateOptions { Name = "ModifyEnum" });
        collection.Add(startupTool);

        var change = service.SetEnabled(ToolSetName.declarations, true);
        service.SetEnabled(ToolSetName.declarations, false);

        Assert.That(change.UnavailableTools, Does.Contain("ModifyEnum"));
        Assert.That(change.AddedTools, Does.Not.Contain("ModifyEnum"));
        Assert.That(collection.TryGetPrimitive("ModifyEnum", out var remaining), Is.True);
        Assert.That(remaining, Is.SameAs(startupTool));
    }

    [Test]
    public void SetEnabled_UnknownToolSet_Throws_AndChangesNothing()
    {
        var (service, collection) = CreateService();

        Assert.That(() => service.SetEnabled((ToolSetName)99, true), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(collection, Is.Empty);
        Assert.That(service.EnabledToolSets, Is.Empty);
    }

    [Test]
    public void SetEnabled_WithoutAToolCollection_ThrowsActionableError()
    {
        var (service, _) = CreateService(withCollection: false);

        Assert.That(() => service.SetEnabled(ToolSetName.declarations, true),
            Throws.InvalidOperationException.With.Message.Contains("tool collection"));
    }

    [Test]
    public void Enable_ToolFromAnUnsupportedClass_IsReportedUnavailable()
    {
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        var service = new ToolsetService(
            new ToolSurfaceController(Options.Create(new McpServerOptions { ToolCollection = collection })),
            new ServiceCollection().BuildServiceProvider(),
            new HashSet<string>(StringComparer.Ordinal),
            () => ToolAssemblies);

        var change = service.SetEnabled(ToolSetName.declarations, true);

        Assert.That(change.AddedTools, Is.Empty);
        Assert.That(change.UnavailableTools, Is.EquivalentTo(AllSetToolNames(ToolSetName.declarations)));
        Assert.That(collection, Is.Empty);
    }

    [Test]
    public void ConcurrentToggling_KeepsStateAndCollectionConsistent()
    {
        var (service, collection) = CreateService();
        var sets = Enum.GetValues<ToolSetName>();

        Parallel.For(0, 240, i =>
        {
            service.SetEnabled(sets[i % sets.Length], enabled: (i / sets.Length) % 2 == 0);
        });

        // Whatever interleaving happened, the collection holds exactly the tools of the sets reported on.
        var expected = service.EnabledToolSets.SelectMany(AllSetToolNames).ToArray();
        Assert.That(collection.PrimitiveNames, Is.EquivalentTo(expected));
        Assert.That(service.DynamicToolNames, Is.EquivalentTo(expected));

        foreach (var set in sets)
        {
            service.SetEnabled(set, false);
        }

        Assert.That(collection, Is.Empty);
    }

    [Test]
    [Category("ToolClassRegistry")] // sentinel:auto-category
    public void Catalog_SetsAreDisjoint_AndExcludeCoreTools()
    {
        var all = Enum.GetValues<ToolSetName>().SelectMany(AllSetToolNames).ToArray();

        Assert.That(all, Is.Unique);
        Assert.That(all.Intersect(ToolClassRegistry.ClaudeLeanToolNames), Is.Empty);
        Assert.That(ToolsetCatalog.AllToolNames, Has.Count.EqualTo(all.Length), "every ToolsetCatalog.ToolsBySet entry must be counted once in ToolsetCatalog.AllToolNames");
        Assert.That(all, Is.Not.Empty);
    }

    [Test]
    [Category("ToolsetControlTools")] // sentinel:auto-category
    public void Catalog_EverySetIsRegisteredAndDescribed()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var toolsBySet = (System.Collections.IDictionary)typeof(ToolsetCatalog).GetField("ToolsBySet", flags)!.GetValue(null)!;
        var summaries = (System.Collections.IDictionary)typeof(ToolsetCatalog).GetField("Summaries", flags)!.GetValue(null)!;
        foreach (var set in Enum.GetValues<ToolSetName>())
        {
            Assert.That(toolsBySet.Contains(set), Is.True, $"add {set} to ToolsetCatalog.ToolsBySet");
            Assert.That(summaries.Contains(set), Is.True, $"add {set} to ToolsetCatalog.Summaries");
        }
    }

    // ---- schema parity with startup registration ----

    [Test]
    public void DynamicTools_AreIdenticalToTheSameToolsRegisteredAtStartup()
    {
        // --mode claude registers every set tool at startup through the startup population (ToolClassRegistry tables); the service must
        // produce byte-identical protocol tools (schema patching, x-tags, limits, lean profile).
        using var host = BuildHost(advanced: true, mode: "Claude", includeTools: null);
        var startup = host.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection!;

        var (service, collection) = CreateService();
        foreach (var set in Enum.GetValues<ToolSetName>())
        {
            service.SetEnabled(set, true);
        }

        // DeclarationTool, ParameterEditTool, SemanticFindReplaceTool, NamedArgumentsTool, TagTestCategoriesTool, QualifyCrefsTool, SubAgentTool, TypeConsumersTool and SuggestTypePlacementTool are the catalog tools --mode claude does not register (they exist
        // only as on-demand claude-lean tools or behind their own mode, see DeclarationToolTests, ParameterEditToolTests,
        // SemanticFindReplaceToolTests and NamedArgumentsToolTests), so there is no startup instance to compare them with.
        foreach (var name in ToolsetCatalog.AllToolNames.Where(n => n is not ("Declaration" or "ParameterEdit" or "SemanticFindReplace" or "NamedArguments" or "TagTestCategories" or "QualifyCrefs" or "SubAgent" or "TypeConsumers" or "SuggestTypePlacement")))
        {
            Assert.That(startup.TryGetPrimitive(name, out var expected), Is.True, $"{name} should be a startup tool in --mode claude");
            Assert.That(collection.TryGetPrimitive(name, out var actual), Is.True);
            Assert.That(Json(actual!), Is.EqualTo(Json(expected!)), $"{name} differs from its startup registration");
        }
    }

    private static string Json(McpServerTool tool) => JsonSerializer.Serialize(tool.ProtocolTool, ModelContextProtocol.McpJsonUtilities.DefaultOptions);

    // ---- in-process host ----

    private static IHost BuildHost(bool advanced, string mode, string? includeTools, Pipe? clientToServer = null, Pipe? serverToClient = null, TabToolsetStateStore? tabState = null)
    {
        var activeModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mode };
        var include = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (includeTools is not null)
        {
            include.Add(includeTools);
        }

        var services = new ServiceCollection();
        if (advanced)
        {
            services.AddRoslynSentinelEnginesAdvanced();
        }
        else
        {
            services.AddRoslynSentinelEnginesBasic();
        }

        var mcpBuilder = services.AddMcpServer();
        if (clientToServer is not null && serverToClient is not null)
        {
            mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        }

        if (advanced)
        {
            mcpBuilder.AddRoslynSentinelToolsAdvanced(services, activeModes, include);
        }
        else
        {
            mcpBuilder.AddRoslynSentinelToolsBasic(services, activeModes, include);
        }

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        if (tabState is not null)
        {
            hostBuilder.Services.AddSingleton(tabState);
        }

        return hostBuilder.Build();
    }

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

    private sealed class LiveServer : IAsyncDisposable
    {
        public required ListChangedProbe Probe
        {
            get; init;
        }

        public required IHost Host
        {
            get; init;
        }
        public required McpClient Client
        {
            get; init;
        }

        /// <summary>The host's run task; it completes when the host has stopped, also when the host stops itself.</summary>
        public required Task HostRun
        {
            get; init;
        }

        /// <summary>
        /// The server's stdin. Completing it is what a client process exiting does; disposing the SDK client leaves the pipe open.
        /// </summary>
        public required PipeWriter ServerInput
        {
            get; init;
        }
        public int ListChangedCount => Probe.Count;

        /// <summary>
        /// The initialize-handshake protocol revision. Clients on it get a session-wide list_changed broadcast;
        /// the SDK client's own default is 2026-07-28, where the server only notifies subscriptions/listen
        /// subscribers (see Lean_ClientOn20260728_GetsListChangedOnlyOverASubscription).
        /// </summary>
        public const string LegacyProtocol = "2025-11-25";

        public static async Task<LiveServer> StartAsync(bool advanced, string mode, string? includeTools = null, string? protocolVersion = LegacyProtocol, string[]? startupArgs = null, TabToolsetStateStore? tabState = null)
        {
            var clientToServer = new Pipe();
            var serverToClient = new Pipe();
            var host = BuildHost(advanced, mode, includeTools, clientToServer, serverToClient, tabState);
            if (startupArgs is not null)
            {
                var warnings = ServerStartupHelpers.ApplyStartupToolsets(host.Services, startupArgs);
                Assert.That(warnings, Is.Empty, string.Join("; ", warnings));
            }

            var hostRun = host.RunAsync();

            var transport = new StreamClientTransport(
                serverInput: clientToServer.Writer.AsStream(),
                serverOutput: serverToClient.Reader.AsStream(),
                loggerFactory: NullLoggerFactory.Instance);
            // Registered through the options, not after CreateAsync: the server sends list_changed right after the client's
            // initialized notification, which can arrive before CreateAsync returns.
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
            var client = await McpClient.CreateAsync(
                transport,
                clientOptions: clientOptions,
                cancellationToken: TestContext.CurrentContext.CancellationToken);

            return new LiveServer { Host = host, Client = client, Probe = probe, HostRun = hostRun, ServerInput = clientToServer.Writer };
        }

        public Task<bool> WaitForListChangedAsync(TimeSpan timeout) => Probe.Signal.WaitAsync(timeout);

        public async Task<string[]> ToolNamesAsync()
        {
            var tools = await Client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
            return tools.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        public async Task<CallToolResult> CallAsync(string tool, Dictionary<string, object?> args) =>
            await Client.CallToolAsync(tool, args, cancellationToken: TestContext.CurrentContext.CancellationToken);

        public Task<CallToolResult> ToggleAsync(string name, bool enabled) =>
            CallAsync("McpToolsetControl", new()
            {
                ["reason"] = Reason,
                ["names"] = new[] { name },
                ["enabled"] = enabled
            });

        public static string Text(CallToolResult result) =>
            string.Join("\n", result.Content.OfType<TextContentBlock>().Select(b => b.Text));

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            if (!HostRun.IsCompleted)
            {
                await Host.StopAsync();
            }

            Host.Dispose();
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Lean_AdvertisesListChanged_AndEnableThenDisableEachSendOneNotification(bool advanced)
    {
        await using var live = await LiveServer.StartAsync(advanced, "claude-lean");
        Assert.That(live.Client.ServerCapabilities.Tools?.ListChanged, Is.True, "tools capability must advertise listChanged");
        var before = await live.ToolNamesAsync();
        Assert.That(before, Does.Contain("McpToolsetControl"));

        var on = await live.ToggleAsync("GetWorkspaceHealth", enabled: true);
        Assert.That(on.IsError, Is.Not.True, LiveServer.Text(on));
        Assert.That(await live.WaitForListChangedAsync(TimeSpan.FromSeconds(10)), Is.True, $"no tools/list_changed after enabling (negotiated protocol {live.Client.NegotiatedProtocolVersion})");
        await Task.Delay(300);
        Assert.That(live.ListChangedCount, Is.EqualTo(1), "one notification for the whole set");

        var during = await live.ToolNamesAsync();
        Assert.That(during, Is.SupersetOf(before));
        Assert.That(during, Does.Contain("GetWorkspaceHealth"));

        var off = await live.ToggleAsync("GetWorkspaceHealth", enabled: false);
        Assert.That(off.IsError, Is.Not.True, LiveServer.Text(off));
        Assert.That(await live.WaitForListChangedAsync(TimeSpan.FromSeconds(10)), Is.True, "no tools/list_changed after disabling");
        Assert.That(await live.ToolNamesAsync(), Is.EqualTo(before));

        var again = await live.ToggleAsync("GetWorkspaceHealth", enabled: false);
        await Task.Delay(300);
        Assert.That(LiveServer.Text(again), Does.Contain("already off"));
        Assert.That(live.ListChangedCount, Is.EqualTo(2), "a no-op must not notify");
    }

    [Test]
    public async Task RestoredStart_SendsOneToolListChangedAfterInitialized()
    {
        var stateDir = Path.Combine(Path.GetTempPath(), "rs-tabstate-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TabToolsetStateStore(stateDir, null) { RestoredAtStartup = true };
            await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean", tabState: store);
            Assert.That(await live.WaitForListChangedAsync(TimeSpan.FromSeconds(10)), Is.True, "no tools/list_changed after initialized on a restored start");
            await Task.Delay(500);
            Assert.That(live.ListChangedCount, Is.EqualTo(1), "exactly one notification per host");
        }
        finally
        {
            if (Directory.Exists(stateDir))
            {
                Directory.Delete(stateDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task PlainStart_SendsOneToolListChangedAfterInitialized()
    {
        var stateDir = Path.Combine(Path.GetTempPath(), "rs-tabstate-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TabToolsetStateStore(stateDir, null) { RestoredAtStartup = false };
            await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean", tabState: store);
            Assert.That(await live.WaitForListChangedAsync(TimeSpan.FromSeconds(10)), Is.True, "a launcher-started tab start with no restore must still send tools/list_changed after initialized");
            await Task.Delay(500);
            Assert.That(live.ListChangedCount, Is.EqualTo(1), "exactly one notification per host");
        }
        finally
        {
            if (Directory.Exists(stateDir))
            {
                Directory.Delete(stateDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task Lean_ClientOn20260728_GetsListChangedOnlyOverASubscription()
    {
        // A client on the 2026-07-28 revision is notified only through a subscriptions/listen stream it
        // opened; without one the server must not broadcast. So McpToolsetControlTool still works there (the tools are
        // callable and a re-list shows them), and a client that subscribes is told.
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean", protocolVersion: null);
        Assert.That(live.Client.NegotiatedProtocolVersion, Is.EqualTo("2026-07-28"));

        await live.ToggleAsync("DeclarationTools", enabled: true);
        await Task.Delay(500);
        Assert.That(live.ListChangedCount, Is.Zero, "no subscription yet, so no notification");
        Assert.That(await live.ToolNamesAsync(), Does.Contain("Declaration"), "a re-list sees the new tools");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CurrentContext.CancellationToken);
        var listen = live.Client.SendRequestAsync(
            new JsonRpcRequest
            {
                Method = RequestMethods.SubscriptionsListen,
                Params = System.Text.Json.Nodes.JsonNode.Parse("""{"notifications":{"toolsListChanged":true}}"""),
            },
            cts.Token);

        // The first tools/list_changed is sent right after the acknowledgement, before any change: wait for it, then the change.
        Assert.That(await live.WaitForListChangedAsync(TimeSpan.FromSeconds(10)), Is.True, "a subscribed 2026-07-28 client gets its immediate tools/list_changed");
        var afterSubscribe = live.ListChangedCount;

        await live.ToggleAsync("DeclarationTools", enabled: false);
        bool notified = await live.WaitForListChangedAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(300);
        Assert.That(live.ListChangedCount - afterSubscribe, Is.EqualTo(1), "exactly one more notification for the change");
        cts.Cancel();
        try
        {
            await listen;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ModelContextProtocol.McpException)
        {
            // The listen request is long-lived; cancelling it ends the test's subscription.
        }

        Assert.That(notified, Is.True, "a subscribed 2026-07-28 client must receive tools/list_changed");
    }

    private static Task ListenAsync(McpClient client, CancellationToken cancellationToken) =>
        client.SendRequestAsync(
            new JsonRpcRequest
            {
                Method = RequestMethods.SubscriptionsListen,
                Params = System.Text.Json.Nodes.JsonNode.Parse("""{"notifications":{"toolsListChanged":true}}"""),
            },
            cancellationToken);

    private static async Task CancelListenAsync(CancellationTokenSource cts, Task listen)
    {
        cts.Cancel();
        try
        {
            await listen;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ModelContextProtocol.McpException)
        {
            // The listen request is long-lived; cancelling it ends the subscription.
        }
    }

    /// <summary>
    /// Counts the handlers ToolListSubscriptionHandler has on the shared tool collection's Changed event. The SDK exposes no
    /// list, so this reads the event's private backing field: a field-like event keeps its delegate chain in a private field
    /// with the event's name. Other handlers (the session's own, the surface controller's) are not counted.
    /// </summary>
    private static int OpenSubscriptionCount(McpServerPrimitiveCollection<McpServerTool>? tools)
    {
        Assert.That(tools, Is.Not.Null, "the host registers a shared tool collection");
        FieldInfo? field = null;
        for (var type = tools!.GetType(); type is not null && field is null; type = type.BaseType)
        {
            field = type.GetField("Changed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        }

        Assert.That(field, Is.Not.Null, "the private backing field of the Changed event was not found; the SDK layout changed");
        var handlers = (Delegate?)field!.GetValue(tools);
        // The handler is a lambda, so its method sits in a compiler-generated class nested in ToolListSubscriptionHandler.
        return handlers?.GetInvocationList().Count(h => h.Method.DeclaringType?.DeclaringType == typeof(ToolListSubscriptionHandler)) ?? 0;
    }

    [Test]
    public async Task RestartedStart_ClientOn20260728_GetsOneListChangedWhenItSubscribes()
    {
        var stateDir = Path.Combine(Path.GetTempPath(), "rs-tabstate-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TabToolsetStateStore(stateDir, null) { RestoredAtStartup = true };
            await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean", protocolVersion: null, tabState: store);
            Assert.That(live.Client.NegotiatedProtocolVersion, Is.EqualTo("2026-07-28"));
            await Task.Delay(500);
            Assert.That(live.ListChangedCount, Is.Zero, "no subscription yet, so no notification on a restored start");

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CurrentContext.CancellationToken);
            var listen = ListenAsync(live.Client, cts.Token);
            Assert.That(await live.WaitForListChangedAsync(TimeSpan.FromSeconds(10)), Is.True, "subscribing must give the client its tools/list_changed");
            await Task.Delay(300);
            var afterSubscribe = live.ListChangedCount;
            Assert.That(afterSubscribe, Is.EqualTo(1), "exactly one list_changed when the client subscribes");

            await live.ToggleAsync("DeclarationTools", enabled: true);
            Assert.That(await live.WaitForListChangedAsync(TimeSpan.FromSeconds(10)), Is.True, "no tools/list_changed for the change");
            await Task.Delay(300);
            Assert.That(live.ListChangedCount - afterSubscribe, Is.EqualTo(1), "exactly one more notification for one change");

            await CancelListenAsync(cts, listen);
        }
        finally
        {
            if (Directory.Exists(stateDir))
            {
                Directory.Delete(stateDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task OpenSubscription_ClientDisconnect_EndsTheSubscriptionAndStopsTheHost()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean", protocolVersion: null);
        // Read the shared collection now: the host's services are disposed once it has stopped.
        var tools = live.Host.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection;
        Assert.That(OpenSubscriptionCount(tools), Is.Zero, "no subscription yet");
        var listen = ListenAsync(live.Client, TestContext.CurrentContext.CancellationToken);
        Assert.That(await live.WaitForListChangedAsync(TimeSpan.FromSeconds(10)), Is.True, "subscribing must give the client its tools/list_changed");
        Assert.That(OpenSubscriptionCount(tools), Is.EqualTo(1), "the open subscription has one Changed handler");

        // No cancel of the listen request and no StopAsync: the end of stdin alone must end the subscription and then the host.
        await live.ServerInput.CompleteAsync();
        var finished = await Task.WhenAny(live.HostRun, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.That(finished, Is.SameAs(live.HostRun), "the open subscription kept the host running for more than 5 s after stdin closed");
        await live.HostRun;
        Assert.That(OpenSubscriptionCount(tools), Is.Zero, "the ended subscription removed its Changed handler");

        // The listen request has no defined outcome once the server is gone; wait for it so it does not outlive the test.
        await live.Client.DisposeAsync();
        await listen.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    [Test]
    public async Task EnabledTool_IsCallable_WithoutRelisting()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");

        // GetWorkspaceHealthTool lives in a class whose dependencies are registered for dynamic use only. It was not listed before the enable.
        await live.ToggleAsync("GetWorkspaceHealth", enabled: true);

        var health = await live.CallAsync("GetWorkspaceHealth", new() { ["reason"] = Reason });
        Assert.That(LiveServer.Text(health), Does.Not.Contain("Unable to resolve"), "dependencies of on-demand classes must be registered");
        Assert.That(LiveServer.Text(health), Does.Not.Contain("No service for type"));
        Assert.That(health.IsError, Is.Not.True, LiveServer.Text(health));
    }

    [Test]
    public async Task Enable_StatusMessage_TellsNonRefreshingClientsToReconnect()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");

        var result = await live.ToggleAsync("GetWorkspaceHealth", enabled: true);

        Assert.That(LiveServer.Text(result), Does.Contain("/mcp"));
        Assert.That(LiveServer.Text(result), Does.Not.Contain("called by name"));
    }

    [Test]
    public async Task StartupToolsets_Declarations_ListsTheSetInTheFirstToolsList()
    {
        // --toolsets takes names now: the declaration tools are addressed by tool name, not by the retired group name.
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean", startupArgs: new[] { "--toolsets=Declaration,ModifyEnum,TypedMember" });

        var names = await live.ToolNamesAsync();

        Assert.That(names, Does.Contain("TypedMember"));
        Assert.That(names, Does.Contain("Declaration"));
        Assert.That(names, Does.Contain("ModifyEnum"));
        Assert.That(names, Does.Contain("Search"));
    }

    [Test]
    public async Task StartupToolsets_NoFlag_LeavesTheLeanSurfaceUnchanged()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");

        var names = await live.ToolNamesAsync();

        Assert.That(names, Does.Not.Contain("TypedMember"));
    }

    [Test]
    public void ParseToolsets_ParsesNamesCaseInsensitively_AcceptsHyphenAliases_AndCollectsUnknown()
    {
        var (sets, unknown) = ServerStartupHelpers.ParseToolsets(new[] { "--toolsets=Declarations, move-extract ,nope,projectAdmin,7" });

        Assert.That(sets, Is.EqualTo(new[] { ToolSetName.declarations, ToolSetName.moveExtract, ToolSetName.projectAdmin }));
        Assert.That(unknown, Is.EqualTo(new[] { "nope", "7" }));
    }

    [Test]
    public void ApplyStartupToolsets_UnknownName_WarnsAndAppliesNothingFromThatList()
    {
        // An unknown --toolsets name rejects the whole list (ToolsetValidationException), so GitRemote is not applied either.
        using var host = BuildHost(advanced: true, "claude-lean", null);

        var warnings = ServerStartupHelpers.ApplyStartupToolsets(host.Services, new[] { "--toolsets=nope,GitRemote" });

        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Does.Contain("nope"));
        Assert.That(host.Services.GetRequiredService<ToolSurfaceController>().RuntimeToolNames, Does.Not.Contain("GitRemote"));
    }

    [Test]
    public void ApplyStartupToolsets_OutsideClaudeLean_AppliesRegisteredToolByName()
    {
        // Every registered tool is reachable by name on every server, so a name outside the claude-lean set is applied silently on the Workspace host.
        using var host = BuildHost(advanced: true, "Workspace", null);

        var warnings = ServerStartupHelpers.ApplyStartupToolsets(host.Services, new[] { "--toolsets=Declaration" });

        Assert.That(warnings, Is.Empty);
        Assert.That(host.Services.GetRequiredService<ToolSurfaceController>().RuntimeToolNames, Does.Contain("Declaration"));
    }

    [Test]
    public async Task DisabledTool_IsNotCallable()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");
        await live.ToggleAsync("GetWorkspaceHealth", enabled: true);
        await live.ToggleAsync("GetWorkspaceHealth", enabled: false);

        var call = await live.CallAsync("GetWorkspaceHealth", new() { ["reason"] = Reason });

        Assert.That(call.IsError, Is.True);
        Assert.That(LiveServer.Text(call), Does.Contain("GetWorkspaceHealth"));
    }

    [Test]
    public async Task McpServerStatus_PointsInactiveToolsAtTheToolset_AndReportsEnabledOnesActive()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");

        var inactive = await live.CallAsync("McpServerStatus", new() { ["toolListing"] = "inactive", ["toolNameFilter"] = "Declaration", ["reason"] = Reason });
        Assert.That(LiveServer.Text(inactive), Does.Contain("McpToolsetControl(reason:"));
        Assert.That(LiveServer.Text(inactive), Does.Contain("names: [\\\"Declaration\\\"]"));

        await live.ToggleAsync("Declaration", enabled: true);

        var after = await live.CallAsync("McpServerStatus", new() { ["toolListing"] = "inactive", ["toolNameFilter"] = "Declaration", ["reason"] = Reason });
        Assert.That(LiveServer.Text(after), Does.Not.Contain("McpToolsetControl(reason:"));
        Assert.That(LiveServer.Text(after), Does.Not.Contain("names: [\\\"Declaration\\\"]"));
        Assert.That(after.IsError, Is.Not.True, LiveServer.Text(after));
        Assert.That(LiveServer.Text(after), Does.Contain("Declaration"));
    }

    [TestCase(true)]
    [TestCase(false)]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ToolClassRegistry")] // sentinel:auto-category
    public void OnDemandClasses_AreConstructibleFromTheLeanContainer(bool advanced)
    {
        using var host = BuildHost(advanced, "claude-lean", includeTools: null);
        var candidates = McpToolSchemaPatcher.DiscoverToolMethods(ToolAssemblies)
            .Where(t => ToolsetCatalog.AllToolNames.Contains(t.ToolName) && ToolClassRegistry.ClaudeLeanOnDemandToolClasses.Contains(t.ToolType.Name))
            .Where(t => advanced || (t.ToolType != typeof(AdvancedRefactoringTools) && t.ToolType != typeof(SubAgentTools)))
            .Select(t => t.ToolType)
            .Distinct()
            .ToArray();

        Assert.That(candidates, Is.Not.Empty);
        foreach (var type in candidates)
        {
            Assert.That(() => ActivatorUtilities.CreateInstance(host.Services, type), Throws.Nothing, $"{type.Name} must be constructible");
        }
    }

    [TestCase(true, "Workspace")]
    [TestCase(false, "Workspace")]
    [TestCase(true, "Claude")]
    [TestCase(false, "Claude")]
    [TestCase(true, "claude-lean")]
    [TestCase(false, "claude-lean")]
    [Category("ToolClassRegistry")]
    public void WorkspaceTools_AndReadNavigationTools_ResolveFromTheContainer_AndSearchIsDeclaredOnce(bool advanced, string mode)
    {
        using var host = BuildHost(advanced, mode, includeTools: null);

        Assert.That(host.Services.GetService<WorkspaceTools>(), Is.Not.Null, "WorkspaceTools must resolve");
        Assert.That(host.Services.GetService<WorkspaceReadNavigationTools>(), Is.Not.Null, "WorkspaceReadNavigationTools must resolve");

        // Tool names declared by the two classes, as the registry would expose them: each name exactly once.
        var declared = new[] { typeof(WorkspaceTools), typeof(WorkspaceReadNavigationTools) }
            .SelectMany(t => t.GetMethods()
                .Select(m => (Class: t.Name, Attr: m.GetCustomAttributes(typeof(McpServerToolAttribute), inherit: false).OfType<McpServerToolAttribute>().FirstOrDefault()))
                .Where(x => x.Attr?.Name is not null)
                .Select(x => (x.Class, Name: x.Attr!.Name!)))
            .ToArray();
        Assert.That(declared.GroupBy(x => x.Name).Where(g => g.Count() > 1).Select(g => g.Key), Is.Empty, "no tool name may be declared by both classes");

        foreach (var name in new[] { "Search", "GetMethodSource", "GetFileOutline", "ListAll", "GetOperationDetail", "GetLargeResult" })
        {
            Assert.That(declared.Count(x => x.Name == name), Is.EqualTo(1), $"{name} must be declared exactly once");
            Assert.That(declared.Single(x => x.Name == name).Class, Is.EqualTo(nameof(WorkspaceReadNavigationTools)), $"{name} lives on WorkspaceReadNavigationTools");
        }
    }

    [Test]
    public void LeanHost_StartsWithNoDynamicToolsAndTheExactCoreSurface()
    {
        using var host = BuildHost(advanced: true, "claude-lean", includeTools: null);

        var names = host.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection!.PrimitiveNames;
        Assert.That(names, Has.Count.EqualTo(ClaudeLeanModeTests.CoreTools.Length), "ToolClassRegistry.ClaudeLeanToolNames and ClaudeLeanModeTests.CoreTools must agree; edit both");
        Assert.That(names, Is.EquivalentTo(ClaudeLeanModeTests.CoreTools), "ToolClassRegistry.ClaudeLeanToolNames and ClaudeLeanModeTests.CoreTools must agree; edit both");
        Assert.That(host.Services.GetRequiredService<ToolsetService>().DynamicToolNames, Is.Empty);
    }

    [TestCase(true, "Claude")]
    [TestCase(true, "Workspace")]
    [TestCase(true, "Refactor")]
    [TestCase(true, "Admin")]
    [TestCase(false, "Claude")]
    [TestCase(false, "Workspace")]
    public async Task OtherModes_DoNotExposeTheToolsetTool(bool advanced, string mode)
    {
        await using var live = await LiveServer.StartAsync(advanced, mode);

        Assert.That(await live.ToolNamesAsync(), Does.Not.Contain("McpToolsetControl"));
    }

    [Test]
    public async Task IncludeTools_CannotSmuggleTheToolsetToolIntoAnotherMode()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "Workspace", includeTools: "ToolsetControlTools");

        Assert.That(await live.ToolNamesAsync(), Does.Not.Contain("McpToolsetControl"));
    }

    [Test]
    public void OtherModes_RegisterAToolsetService()
    {
        using var host = BuildHost(advanced: true, "Claude", includeTools: null);

        Assert.That(host.Services.GetService<ToolsetService>(), Is.Not.Null);
    }

    [Test]
    public async Task McpToolsetControl_RejectsAnUnknownToolSet()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");

        var call = await live.ToggleAsync("notASet", enabled: true);

        Assert.That(call.IsError, Is.True);
        Assert.That(live.ListChangedCount, Is.Zero);
        Assert.That(LiveServer.Text(call), Does.Contain("notASet"));
    }

    [TestCase("Declaration", "Declaration")]
    [TestCase("DeclarationTools", "Declaration")]
    [TestCase("GetWorkspaceHealth", "GetWorkspaceHealth")]
    public async Task Names_ToolAndClassEntries_Enable(string entry, string expectedTool)
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");
        Assert.That(await live.ToolNamesAsync(), Does.Not.Contain(expectedTool));

        var call = await live.ToggleAsync(entry, enabled: true);

        Assert.That(call.IsError, Is.Not.True, LiveServer.Text(call));
        using var wire = JsonDocument.Parse(LiveServer.Text(call));
        var sources = wire.RootElement.GetProperty("successData").GetProperty("otherData")
            .EnumerateArray()
            .Select(item => item.GetProperty("source").GetString());
        Assert.That(sources, Does.Contain(OtherDataItem.Sources.McpToolsetControl));
        Assert.That(await live.ToolNamesAsync(), Does.Contain(expectedTool));
    }

    [Test]
    public void Schema_HasNamesArray_AndNoToolSetProperty()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var json = Json(McpToolSchemaPatcher.CreateSentinelTool(
            typeof(ToolsetControlTools).GetMethod(nameof(ToolsetControlTools.McpToolsetControlTool))!, typeof(ToolsetControlTools), services));

        Assert.That(json, Does.Contain("\"names\""));
        Assert.That(json, Does.Not.Contain("\"toolSet\""));
    }

    // ---- DeclarationTool (step 4a-1): merges ModifyModifierTool, ChangeAccessibilityTool, ModifyAttributeTool and ModifyBaseTypeTool; on-demand in claude-lean only ----

    private static readonly string[] DeclarationOriginals = ["ModifyModifier", "ChangeAccessibility", "ModifyAttribute", "ModifyBaseType"];

    [Test]
    public async Task Declaration_IsAbsentFromLeanUntilItsClassIsEnabled_AndReplacesTheFourOriginalsThere()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");

        var before = await live.ToolNamesAsync();
        Assert.That(before, Does.Not.Contain("Declaration"));
        Assert.That(before, Does.Not.Contain("ModifyModifier"));

        await live.ToggleAsync("DeclarationTools", enabled: true);
        var on = await live.ToolNamesAsync();
        Assert.That(on, Does.Contain("Declaration"));
        foreach (var original in DeclarationOriginals)
        {
            Assert.That(on, Does.Not.Contain(original), $"Declaration replaces {original} in claude-lean");
        }

        await live.ToggleAsync("DeclarationTools", enabled: false);
        Assert.That(await live.ToolNamesAsync(), Does.Not.Contain("Declaration"));
    }

    [Test]
    public async Task Declaration_EnabledOnLean_IsCallable_AndRejectsAWrongParamSubsetByName()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");
        await live.ToggleAsync("DeclarationTools", enabled: true);

        var call = await live.CallAsync("Declaration", new() { ["reason"] = Reason, ["operation"] = "accessibility", ["filePath"] = "X.cs", ["targetName"] = "M" });

        string text = LiveServer.Text(call);
        Assert.That(text, Does.Contain("requires 'filePath', 'targetName' and 'accessibility'"), "the class must be constructible from the lean container and the tool callable");
        Assert.That(text, Does.Not.Contain("Unable to resolve"));
        Assert.That(text, Does.Not.Contain("No service for type"));
    }

    [TestCase(true, "Claude")]
    [TestCase(true, "Workspace")]
    [TestCase(true, "Refactor")]
    [TestCase(false, "Claude")]
    [TestCase(false, "Refactor")]
    public async Task OtherModes_DoNotExposeDeclaration_AndKeepTheOriginalTools(bool advanced, string mode)
    {
        await using var live = await LiveServer.StartAsync(advanced, mode);

        var names = await live.ToolNamesAsync();
        Assert.That(names, Does.Not.Contain("Declaration"));
        if (mode is "Claude" or "Refactor")
        {
            Assert.That(names, Is.SupersetOf(DeclarationOriginals));
        }
    }

    [Test]
    public async Task IncludeTools_CannotSmuggleDeclarationIntoAnotherMode()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "Claude", includeTools: "DeclarationTools");

        Assert.That(await live.ToolNamesAsync(), Does.Not.Contain("Declaration"));
    }

    [Test]
    [Category("DeclarationTools")] // sentinel:auto-category
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public void Declaration_EmittedSchema_IsSmallerThanTheFourToolsItMerges()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        int Size(Type type, string method) =>
            Json(McpToolSchemaPatcher.CreateSentinelTool(type.GetMethod(method)!, type, services)).Length;

        int declaration = Size(typeof(DeclarationTools), nameof(DeclarationTools.DeclarationTool));
        int modifier = Size(typeof(RefactoringStructuralTools), nameof(RefactoringStructuralTools.ModifyModifierTool));
        int accessibility = Size(typeof(RefactoringSignatureTools), nameof(RefactoringSignatureTools.ChangeAccessibilityTool));
        int attribute = Size(typeof(RefactoringStructuralTools), nameof(RefactoringStructuralTools.ModifyAttributeTool));
        int baseType = Size(typeof(RefactoringStructuralTools), nameof(RefactoringStructuralTools.ModifyBaseTypeTool));
        int originals = modifier + accessibility + attribute + baseType;
        TestContext.Out.WriteLine($"Emitted schema chars: Declaration={declaration}, ModifyModifier={modifier}, ChangeAccessibility={accessibility}, ModifyAttribute={attribute}, ModifyBaseType={baseType}, originals={originals}");

        Assert.That(declaration, Is.LessThan(originals));
    }

    // ---- ParameterEditTool (step 4a-2): merges MethodSignatureTool and ConstructorParameterTool; on-demand in claude-lean only ----

    private static readonly string[] ParameterEditOriginals = ["MethodSignature", "ConstructorParameter"];

    [Test]
    public async Task ParameterEdit_IsAbsentFromLeanUntilItsClassIsEnabled_AndReplacesTheTwoOriginalsThere()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");

        var before = await live.ToolNamesAsync();
        Assert.That(before, Does.Not.Contain("ParameterEdit"));
        Assert.That(before, Does.Not.Contain("MethodSignature"));

        await live.ToggleAsync("ParameterEditTools", enabled: true);
        var on = await live.ToolNamesAsync();
        Assert.That(on, Does.Contain("ParameterEdit"));
        foreach (var original in ParameterEditOriginals)
        {
            Assert.That(on, Does.Not.Contain(original), $"ParameterEdit replaces {original} in claude-lean");
        }

        await live.ToggleAsync("ParameterEditTools", enabled: false);
        Assert.That(await live.ToolNamesAsync(), Does.Not.Contain("ParameterEdit"));
    }

    [Test]
    public async Task ParameterEdit_EnabledOnLean_IsCallable_AndRejectsAWrongParamSubsetByName()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "claude-lean");
        await live.ToggleAsync("ParameterEditTools", enabled: true);

        var call = await live.CallAsync("ParameterEdit", new() { ["reason"] = Reason, ["operation"] = "method", ["filePath"] = "X.cs", ["action"] = "add", ["methodName"] = "M" });

        string text = LiveServer.Text(call);
        Assert.That(text, Does.Contain("operation 'method', action 'add' requires 'paramName' and 'paramType'"), "the class must be constructible from the lean container and the tool callable");
        Assert.That(text, Does.Not.Contain("Unable to resolve"));
        Assert.That(text, Does.Not.Contain("No service for type"));
    }

    [TestCase(true, "Claude")]
    [TestCase(true, "Workspace")]
    [TestCase(true, "Refactor")]
    [TestCase(false, "Claude")]
    [TestCase(false, "Refactor")]
    public async Task OtherModes_DoNotExposeParameterEdit_AndKeepTheOriginalTools(bool advanced, string mode)
    {
        await using var live = await LiveServer.StartAsync(advanced, mode);

        var names = await live.ToolNamesAsync();
        Assert.That(names, Does.Not.Contain("ParameterEdit"));
        if (mode is "Claude" or "Refactor")
        {
            Assert.That(names, Is.SupersetOf(ParameterEditOriginals));
        }
    }

    [Test]
    public async Task IncludeTools_CannotSmuggleParameterEditIntoAnotherMode()
    {
        await using var live = await LiveServer.StartAsync(advanced: true, "Claude", includeTools: "ParameterEditTools");

        Assert.That(await live.ToolNamesAsync(), Does.Not.Contain("ParameterEdit"));
    }

    [Test]
    [Category("ParameterEditTools")] // sentinel:auto-category
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public void ParameterEdit_EmittedSchema_IsSmallerThanTheTwoToolsItMerges()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        int Size(Type type, string method) =>
            Json(McpToolSchemaPatcher.CreateSentinelTool(type.GetMethod(method)!, type, services)).Length;

        int parameterEdit = Size(typeof(ParameterEditTools), nameof(ParameterEditTools.ParameterEditTool));
        int methodSignature = Size(typeof(RefactoringSignatureTools), nameof(RefactoringSignatureTools.MethodSignatureTool));
        int constructorParameter = Size(typeof(RefactoringSignatureTools), nameof(RefactoringSignatureTools.ConstructorParameterTool));
        int originals = methodSignature + constructorParameter;
        TestContext.Out.WriteLine($"Emitted schema chars: ParameterEdit={parameterEdit}, MethodSignature={methodSignature}, ConstructorParameter={constructorParameter}, originals={originals}");

        Assert.That(parameterEdit, Is.LessThan(originals));
    }
}
