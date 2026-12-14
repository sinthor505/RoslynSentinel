using System.Diagnostics;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.Telemetry;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Workspace;
using RoslynSentinel.Git;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Server.Advanced.Response;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Shared service registration helpers used by both the stdio server (Program.cs)
/// and the separate HTTP host (RoslynSentinel.HttpHost).
/// </summary>
public static class RoslynSentinelServiceExtensionsBasic
{
    /// <summary>
    /// Registers process-wide host settings (<see cref="OperatingMode"/>, <see cref="HostTransport"/>, <see cref="RespawnPolicy"/>). Call
    /// this <em>before</em> <c>AddRoslynSentinelEnginesBasic</c> (Engines.Basic), which TryAdds a
    /// Production-mode default for callers (chiefly the test assemblies) that never set one.
    /// </summary>
    public static IServiceCollection AddRoslynSentinelHostOptions(
        this IServiceCollection services,
        OperatingMode operatingMode,
        HostTransport transport = HostTransport.Stdio,
        RespawnPolicy respawn = RespawnPolicy.Auto)
    {
        services.AddSingleton(new SentinelHostOptions { OperatingMode = operatingMode, Transport = transport, Respawn = respawn });
        return services;
    }

    /// <summary>
    /// Registers all MCP tool classes (mode-conditional, with optional per-class
    /// <paramref name="includeTools"/>/<paramref name="excludeTools"/> overrides -> see
    /// <see cref="ServerStartupHelpers.ResolveActiveToolClasses"/>) and the centralized error filter.
    /// </summary>
    [Obsolete("Use the ToolsetResolveResult overload")]
    public static IMcpServerBuilder AddRoslynSentinelToolsBasic(
        this IMcpServerBuilder mcpBuilder,
        IServiceCollection services,
        HashSet<string> activeModes,
        HashSet<string>? includeTools = null,
        HashSet<string>? excludeTools = null,
        IReadOnlySet<string>? hideTools = null)
    {
        var surface = LegacyModeToolset.Build(
            activeModes,
            includeTools ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            excludeTools ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            hideTools ?? new HashSet<string>(StringComparer.Ordinal),
            DeclaredToolCatalog.Instance);
        return AddRoslynSentinelToolsBasicCore(mcpBuilder, services, activeModes, includeTools, excludeTools, surface);
    }

    /// <summary>
    /// The registration shared by the legacy and the resolved-surface overloads. <paramref name="activeModes"/>, <paramref name="includeTools"/>
    /// and <paramref name="excludeTools"/> still feed the status report and the claude-lean dependency registrations;
    /// the served and locked names come from <paramref name="surface"/> only.
    /// </summary>
    internal static IMcpServerBuilder AddRoslynSentinelToolsBasicCore(
        IMcpServerBuilder mcpBuilder,
        IServiceCollection services,
        HashSet<string> activeModes,
        HashSet<string>? includeTools,
        HashSet<string>? excludeTools,
        ToolsetResolveResult surface)
    {
        // Wire result marshaller (plan_wire_result_marshaller.md Step 2). Registered unless the switch is off (the default is on),
        // so with ROSLYNSENTINEL_RESULT_MARSHALLER=off there is no IToolResultMarshaller and MarshalResult stays the SDK's identity.
        // Tools resolve it lazily per call from this container.
        // The rendering decorator turns the result's engine facts into hints, then delegates to the wire marshaller.
        // The fact renderers are registered in every mode; both render points skip rendering when the mode is off.
        services.AddRendering();
        if (ResultMarshallerOptions.Mode != ResultMarshallerMode.Off)
        {
            services.AddSingleton<ToolResultMarshaller>();
            services.AddSingleton<IToolResultMarshaller>(sp => new RenderingResultMarshaller(
                sp.GetRequiredService<ToolResultMarshaller>(),
                sp.GetRequiredService<FactRenderDispatcher>(),
                sp.GetService<ActiveToolSurface>()));
        }

        // Per-tool call counters, read by McpServerStatus and updated by the telemetry filter below. Created here (not on
        // first use) so ServerStartedUtc is the server's start. Shared by both flavors: Advanced calls this method.
        services.TryAddSingleton(new ToolTelemetry());

        // Always-on per-session call transcript (one JSONL line per tools/call under the scratch root), written by the transcript filter below.
        // A factory, so each host's container builds its own file; TryAdd, so a test can pre-register one pointed at a temp folder.
        services.TryAddSingleton(_ => new ToolCallTranscript());

        // Per-agent loop latch state (proposal_loop_latch.md). Always registered; the filter is a pass-through unless --loop-latch is on.
        services.TryAddSingleton(sp => new ToolLoopLatch(LoopLatchOptions.TripThreshold, sp.GetService<ILoggerFactory>()?.CreateLogger<ToolLoopLatch>()));

        // Persists the counters to server-telemetry_<instanceId>.json (explicit --working-dir only; otherwise a no-op) every 60 s
        // when changed and once more on graceful host stop. A hosted service starts under both hosts (stdio Generic Host, HTTP
        // WebApplication) and is inert in the tool-manifest ServiceCollection used by --list-tools.
        services.TryAddSingleton(sp => new ToolTelemetryFlusher(
            sp.GetRequiredService<ToolTelemetry>(), logger: sp.GetService<ILogger<ToolTelemetryFlusher>>()));
        services.AddHostedService(sp => new ToolTelemetryFlushService(sp.GetRequiredService<ToolTelemetryFlusher>()));

        // StopServer registers "exit after the response to request id X" here; the outgoing message filter below performs it
        // once that response has been written. Shared by both flavors and both transports because Advanced calls this method.
        services.TryAddSingleton(_ => new ResponseGatedProcessExit());

        RegisterRoslynSentinelToolsBasic(services, mcpBuilder, activeModes, includeTools, excludeTools, surface);

        // One SDK call-tool filter, composed from the stage list (the first stage is the outermost). The list is built inside this
        // callback, so the startup options it reads (near-miss, error policy) are read when the host's server options are built.
        mcpBuilder.WithRequestFilters(filters => filters.AddCallToolFilter(ResponsePipeline.Compose(BuildCallToolFilterRegistrations())));

        AddResponseGatedExitMessageFilter(mcpBuilder);
        AddRestoredToolsetListChangedMessageFilter(mcpBuilder);
        AddProtocolDiagnosticsMessageFilter(mcpBuilder);

        // Tool-list notifications for 2026-07-28 clients, on both transports.
        mcpBuilder.WithSubscriptionsListenHandler(ToolListSubscriptionHandler.HandleAsync);

        return mcpBuilder;
    }

    /// <summary>Registers the Basic tools for a resolved tool surface (Step 1c skeleton).</summary>
    public static IMcpServerBuilder AddRoslynSentinelToolsBasic(this IMcpServerBuilder mcpBuilder,
        IServiceCollection services, ToolsetResolveResult surface)
    {
        var (activeModes, includeTools) = LegacyArgsFor(surface);
        return AddRoslynSentinelToolsBasicCore(mcpBuilder, services, activeModes, includeTools, null, surface);
    }

    /// <summary>
    /// The status-report and dependency inputs of the shared registration for a resolved surface: claude-lean keeps its mode (its
    /// toolset-service and tab-store registrations key on it); any other surface names its tools' classes as the active classes.
    /// </summary>
    // TODO: P2 (Step 11): the claude-lean-only registrations and ActiveToolSurface should read the surface, not a mode name.
    internal static (HashSet<string> ActiveModes, HashSet<string> IncludeTools) LegacyArgsFor(ToolsetResolveResult surface)
    {
        // A legacy mode list is named by joining its modes (--mode=claude-lean,subagenteval), so look for the mode in the list.
        var modes = surface.ToolsetName.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (modes.Contains(ToolClassRegistry.ClaudeLeanMode))
        {
            return (modes, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        var classByTool = DeclaredToolCatalog.Instance.ClassByTool;
        var classes = surface.EnabledToolNames.Where(classByTool.ContainsKey).Select(n => classByTool[n]);
        return (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(classes, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Registers the outgoing-message filter that lets <c>McpServerControl(StopServer)</c> exit the process only after its
    /// JSON-RPC response (or error) has been written: every outgoing message is sent through the rest of the pipeline (the
    /// transport write and flush) and, when it answers the request id the tool registered on <see cref="ResponseGatedProcessExit"/>,
    /// the exit starts after a short grace delay. Pass-through for every other message and when no gate is registered.
    /// An outgoing filter sees every response, notification and request the server sends, so it stays cheap and never throws.
    /// </summary>
    private static void AddResponseGatedExitMessageFilter(IMcpServerBuilder mcpBuilder)
    {
        mcpBuilder.WithMessageFilters(filters => filters.AddOutgoingFilter(next => async (context, cancellationToken) =>
        {
            var gate = context.Services?.GetService<ResponseGatedProcessExit>();
            if (gate is null || !gate.IsPending)
            {
                await next(context, cancellationToken).ConfigureAwait(false);
                return;
            }

            await gate.ObserveOutgoingAsync(context.JsonRpcMessage, () => next(context, cancellationToken)).ConfigureAwait(false);
        }));
    }

    /// <summary>
    /// Registers the incoming-message filter that sends one <c>tools/list_changed</c> after the client's <c>initialized</c>
    /// notification when a <c>TabToolsetStateStore</c> exists in the host (a launcher-started tab start: a restored start, or a
    /// start after <c>StopServer(keepToolsets: false)</c>, where the client must re-list to drop the removed toolset tools).
    /// Pass-through for every other message, for a host with no store, and after the first send. A failed send is logged as a
    /// warning and never breaks the message pipeline. A 2026-07-28 client never sends <c>initialized</c>; it gets its first
    /// <c>tools/list_changed</c> from <see cref="ToolListSubscriptionHandler"/> when it subscribes.
    /// </summary>
    private static void AddRestoredToolsetListChangedMessageFilter(IMcpServerBuilder mcpBuilder)
    {
        // One send per host: a local captured by the closure, not a static, so several hosts in one process each send once.
        int sent = 0;
        mcpBuilder.WithMessageFilters(filters => filters.AddIncomingFilter(next => async (context, cancellationToken) =>
        {
            await next(context, cancellationToken).ConfigureAwait(false);

            if (context.JsonRpcMessage is not JsonRpcNotification notification
                || notification.Method != NotificationMethods.InitializedNotification
                || context.Services?.GetService<TabToolsetStateStore>() is null
                || Interlocked.CompareExchange(ref sent, 1, 0) != 0)
            {
                return;
            }

            var logger = context.Services?.GetService<ILoggerFactory>()?.CreateLogger("RoslynSentinel.RestoredToolsetListChanged");
            try
            {
                await context.Server.SendNotificationAsync(NotificationMethods.ToolListChangedNotification, cancellationToken).ConfigureAwait(false);
                logger?.LogInformation("Sent tools/list_changed after initialized: a tab-state store exists (launcher-started tab start).");
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to send tools/list_changed after initialized for a launcher-started tab start.");
            }
        }));
    }

    /// <summary>
    /// Registers the incoming-message filter that records which MCP protocol revision the client uses and whether it asks for
    /// tool-list notifications (plan_stateless_http_toolset_enablement): logs the requested and negotiated version of
    /// <c>initialize</c>, each <c>server/discover</c>, each change of the per-request protocol version, and every
    /// <c>subscriptions/listen</c> request with its notification flags. A listen request with <c>toolsListChanged: true</c>
    /// also counts in <see cref="ToolsetService.ToolListSubscriptionRequests"/>. Diagnostics only: the pre-pipeline part runs
    /// before <c>next</c> because a listen request does not return until its stream closes, and every failure is swallowed.
    /// </summary>
    private static void AddProtocolDiagnosticsMessageFilter(IMcpServerBuilder mcpBuilder)
    {
        // Per host, like the restored-toolset filter: the last per-request protocol version logged, so each change is logged once.
        string? lastLoggedVersion = null;
        mcpBuilder.WithMessageFilters(filters => filters.AddIncomingFilter(next => async (context, cancellationToken) =>
        {
            ILogger? logger = null;
            var request = context.JsonRpcMessage as JsonRpcRequest;
            try
            {
                logger = context.Services?.GetService<ILoggerFactory>()?.CreateLogger("RoslynSentinel.ProtocolDiagnostics");
                var version = context.JsonRpcMessage.Context?.ProtocolVersion;
                if (version is not null && Interlocked.Exchange(ref lastLoggedVersion, version) != version)
                {
                    logger?.LogInformation("MCP per-request protocol version: {ProtocolVersion}.", version);
                }

                switch (request?.Method)
                {
                    case RequestMethods.Initialize:
                        logger?.LogInformation("MCP initialize: client requested protocol version {ProtocolVersion}.", request.Params?["protocolVersion"]?.ToString());
                        break;
                    case RequestMethods.ServerDiscover:
                        logger?.LogInformation("MCP server/discover received (2026-07-28 or later client).");
                        break;
                    case RequestMethods.SubscriptionsListen:
                        var notifications = request.Params?["notifications"];
                        logger?.LogInformation("MCP subscriptions/listen: notifications {Notifications}.", notifications?.ToJsonString() ?? "(none)");
                        if (notifications?["toolsListChanged"] is JsonValue flag && flag.TryGetValue<bool>(out var wantsTools) && wantsTools)
                        {
                            context.Services?.GetService<ToolsetService>()?.RecordToolListSubscriptionRequest();
                        }

                        break;
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Protocol diagnostics failed before handling an incoming message; the message is handled normally.");
            }

            await next(context, cancellationToken).ConfigureAwait(false);

            if (request?.Method == RequestMethods.Initialize)
            {
                try
                {
                    logger?.LogInformation("MCP initialize: negotiated protocol version {ProtocolVersion}.", context.Server.NegotiatedProtocolVersion);
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Protocol diagnostics failed to read the negotiated protocol version.");
                }
            }
        }));
    }

    /// <summary>
    /// The call-tool stages in list order, which is their nesting order: the first is the outermost
    /// (<see cref="ResponsePipeline.Compose"/> folds them into the one registered SDK filter). Single source for both
    /// that filter and <see cref="CallToolFilterNames"/>, so a test can pin the order. AgentIdentity sits first so its
    /// keys never reach the echo or the argument validator and every other filter can read the context; it never refuses.
    /// ToolCallTranscript sits third, right inside the echo filter and outside telemetry, so it sees the final response and the
    /// corrected IsError of every path (it wraps argument validation, the breakers and ToolError) with the call id already assigned.
    /// ResponseEmit sits fourth, right inside the transcript filter; it writes the transport, halt and stale stamps those stages record.
    /// ToolTelemetry sits fifth, right inside ResponseEmit, so it wraps every filter that can refuse: argument validation
    /// and the breakers (which refuse without calling next), and ToolError, which copies the body's isError onto
    /// CallToolResult.IsError before the telemetry filter reads it. What each filter does, and how they fit with the result
    /// marshaller: docs/current/references/reference_tool_response_pipeline.md.
    /// The transport stamp filter (see <see cref="StampStages.CreateTransportStampFilter"/>) sits outside HaltStamp, WorkspaceStaleStamp and LoopLatch, so it covers the refusal bodies LoopLatch rebuilds, and appends workspaceVersion,
    /// isServerBinaryStale and launchWarning to every JSON object body (written by ResponseEmit).
    /// The error-policy entry (see <see cref="RecordStages.CreateErrorPolicyFilter"/>) is added only when ErrorPolicyOptions.Mode is not Off, directly outside WorkspaceNotLoaded.
    /// </summary>
    // TODO: generate the filter order into docs/generated from CallToolFilterNames so ArchitectureDocFreshnessTests catches a stale filter list in the reference doc.
    private static IReadOnlyList<ResponseStage> BuildCallToolFilterRegistrations()
    {
        var stages = new List<ResponseStage>
        {
        new("AgentIdentity", RecordStages.CreateAgentIdentityFilter()),
        new("ToolCallEcho", StampStages.CreateToolCallEchoFilter()),
        new("ToolCallTranscript", RecordStages.CreateToolCallTranscriptFilter()),
        // Fourth: writes what TransportStamp, HaltStamp and WorkspaceStaleStamp recorded, so the transcript and echo see the stamped text.
        new("ResponseEmit", StampStages.CreateResponseEmitFilter()),
        new("ToolTelemetry", RecordStages.CreateToolTelemetryFilter()),
        // Sixth, outside HaltStamp, WorkspaceStaleStamp and LoopLatch, so the transport stamp also covers the refusal bodies LoopLatch rebuilds.
        new("TransportStamp", StampStages.CreateTransportStampFilter()),
        // Seventh and eighth, outside LoopLatch and argument validation, so the halt and stale stamps also cover latch, validation and breaker refusals.
        new("HaltStamp", StampStages.CreateHaltStampFilter()),
        new("WorkspaceStaleStamp", StampStages.CreateWorkspaceStaleStampFilter()),
        // Ninth, outside argument validation, so it sees (and can refuse before) the validation rejections that
        // make up the alternating-argument-error loops, and inside telemetry, so a refusal is counted like any error.
        new("LoopLatch", GuardStages.CreateLoopLatchFilter()),
        new("ArgumentValidation", GuardStages.CreateArgumentValidationFilter()),
        new("ToolError", OutcomeStages.CreateToolErrorFilter()),
        new("WorkspaceNotLoaded", OutcomeStages.CreateWorkspaceNotLoadedFilter()),
        new("Drift", OutcomeStages.CreateDriftFilter()),
        new("LargeResultOffload", LargeResultOffloadFilter.CreateLargeResultOffloadFilter()),
        new("WirePathRelativize", OutcomeStages.CreateWirePathRelativizeFilter()),
        new("OrientationBreaker", GuardStages.CreateOrientationBreakerFilter()),
        new("UnrecoverableBreaker", BreakerFilters.CreateUnrecoverableBreakerFilter()),
        // Last in the fixed list, beside the unrecoverable breaker (its precedent); refuses calls while the startup configuration report is Halted.
        new("ConfigurationHalt", BreakerFilters.CreateConfigurationHaltFilter(() => StartupSettings.LastReport)),
        };
        if (NearMissRecorder.IsActive)
        {
            // Directly inside ToolTelemetry (fifth), so AgentIdentity, ToolCallEcho, ToolCallTranscript, ResponseEmit and ToolTelemetry keep positions 0-4 and every filter that can
            // rebuild a result (LoopLatch refusal, WorkspaceNotLoaded's failure handler) is inside it. Absent when both near-miss options are at their
            // defaults, so the default build is byte-identical to one without this filter.
            stages.Insert(stages.FindIndex(s => s.Name == "ToolTelemetry") + 1, new ResponseStage("NearMissRecord", RecordStages.CreateNearMissRecordFilter()));
        }

        if (ErrorPolicyOptions.Mode != ErrorPolicyMode.Off)
        {
            // Sits directly outside WorkspaceNotLoaded so it sees thrown errors (already mapped to text by the filter inside it)
            // and returned errors alike. Absent when the mode is Off, so Off is byte-identical to a build without this feature.
            stages.Insert(stages.FindIndex(s => s.Name == "WorkspaceNotLoaded"), new ResponseStage("ErrorPolicy", RecordStages.CreateErrorPolicyFilter()));
        }

        return stages;
    }

    /// <summary>Names of the call-tool stages in the order <see cref="AddRoslynSentinelToolsBasic"/> composes them (outermost first), for the current error-policy mode.</summary>
    public static IReadOnlyList<string> CallToolFilterNames => BuildCallToolFilterRegistrations().Select(s => s.Name).ToArray();

    private static void RegisterRoslynSentinelToolsBasic(IServiceCollection services, IMcpServerBuilder mcpBuilder, HashSet<string> activeModes, HashSet<string>? includeTools, HashSet<string>? excludeTools, ToolsetResolveResult surface)
    {
        // The input is static, so every host and test host fails the same way, instead of a silently dead tool.
        var tableProblems = ToolClassRegistry.DescribeToolClassTableProblems(ToolClassRegistry.ModeToToolClasses, ToolClassRegistry.BasicToolClassTypes, ToolClassRegistry.AdvancedToolClassTypes);
        if (tableProblems.Count > 0)
        {
            throw new InvalidOperationException("ToolClassRegistry tables are inconsistent: " + string.Join(" ", tableProblems));
        }

        var resolvedIncludeTools = includeTools ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var resolvedExcludeTools = excludeTools ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var activeToolClasses = ServerStartupHelpers.ResolveActiveToolClasses(
            activeModes,
            ToolClassRegistry.ModeToToolClasses,
            resolvedIncludeTools,
            resolvedExcludeTools);

        // The per-tool served and locked names come from the resolved surface (the legacy path computes them in
        // LegacyModeToolset.Build); ActiveToolSurface reads ToolSurfaceFilter.EnabledToolNames (resolved lazily, after
        // the Basic and Advanced registrations have both fed the builder), and WriteToolAdviceHelper asks it, so advice
        // and status are per-tool in every mode.

        // The default schema patches are registered as instances from DefaultToolSchemaPatches.All (the classes are
        // internal to Common, so the generic ServiceDescriptor.Singleton<IToolSchemaPatch, X>() form would be CS0122 here).
        // A host adds a patch by registering it before or after this call, and replaces one with RemoveAll<IToolSchemaPatch>()
        // plus its own list. An empty registration falls back to the defaults, so "no patches" is not expressible.
        foreach (var patch in DefaultToolSchemaPatches.All)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IToolSchemaPatch), patch));
        }

        // A host (the eval harness, Step 10) registers its own ParameterSurface first; this one is built on first
        // resolve, which is when tools are built, so it reads SchemaOptions after SchemaOptions.Configure exactly as
        // the patch does today. The patch reads this standalone singleton, never the controller: resolving the
        // controller resolves IOptions<McpServerOptions>, which builds every tool.
        services.TryAddSingleton(_ => ParameterSurface.FromStartup());

        // Unconditional, mode-independent dependencies of the tool classes below (the *Service helpers, the plain ILogger,
        // and a default WriteToolAdviceHelper). TryAdd-only, so the gated WriteToolAdviceHelper registered right after
        // (plain AddSingleton, last wins) overrides the default. See Tools.Basic's ToolServiceCollectionExtensionsBasic.
        services.AddRoslynSentinelToolServicesBasic();

        // Captured before the claude-lean rebinding of activeToolClasses below, which must not leak into advice or status.
        var surfaceToolClasses = activeToolClasses;
        // Advice names only what ActiveToolSurface.IsCallable accepts, so error text never points at a gated-off tool.
        services.AddSingleton(sp => new WriteToolAdviceHelper(sp.GetRequiredService<ActiveToolSurface>().IsCallable));

        // Captured once here (the same values ResolveActiveToolClasses/DescribeNoActiveToolsFailure
        // use to build the startup guidance message) so McpServerStatusTool can report today's actual
        // mode/include-tools/exclude-tools resolution instead of a caller having to guess or
        // restart the server to find out.
        var surfaceModeArg = string.Join(",", activeModes.OrderBy(m => m, StringComparer.OrdinalIgnoreCase));
        var surfaceClassModes = ToolClassRegistry.BuildClassToModes();
        // The instance is built in the factory from surfaceToolClasses (captured above, before the claude-lean rebinding of
        // activeToolClasses) and the filter's enabled names, which exist only once both registrations have fed the builder.
        // The controller is resolved lazily and read through CurrentIfBuilt, so resolving ActiveToolSurface (14 constructors,
        // the engine closure, three filters) never builds the tool collection. No consumer is edited: they all take the DI instance.
        // Nothing reads ServiceDescriptor.ImplementationInstance, so the factory form breaks no reader.
        services.AddSingleton<ActiveToolSurface>(sp =>
        {
            var surfaceFilter = sp.GetRequiredService<ToolSurfaceFilter>();
            var activeToolSurface = new ActiveToolSurface(
                modeArg: surfaceModeArg,
                activeModes: activeModes,
                includeTools: resolvedIncludeTools,
                excludeTools: resolvedExcludeTools,
                activeToolClasses: surfaceToolClasses,
                classModes: surfaceClassModes,
                allowedToolNames: surfaceFilter.EnabledToolNames);
            var controller = new Lazy<ToolSurfaceController?>(() => sp.GetService<ToolSurfaceController>());
            // The live filter replaces the construction-time names, so allowed names follow runtime changes.
            return activeToolSurface.WithLiveFilter(surfaceFilter).WithLiveSnapshot(() => controller.Value?.CurrentIfBuilt);
        });
        // The controller owns the runtime-toolset layer; claude-lean's ToolsetService takes it, so both see one state.
        services.AddSingleton(sp => new ToolSurfaceController(
            sp.GetRequiredService<IOptions<McpServerOptions>>(),
            sp.GetServices<IToolSchemaPatch>(),
            sp.GetService<ParameterSurface>(),
            sp.GetRequiredService<ToolRegistry>(),
            sp.GetRequiredService<ToolSurfaceFilter>()));
        services.AddHostedService<ToolSurfaceStartup>();

        // Singleton so one instance serves the transient OptionsFactory. The population takes the ToolRegistry (built once from
        // the ToolSurfaceStartupRequest singletons) and the ToolSurfaceFilter from DI, so it is registered once here.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<McpServerOptions>, ToolSurfaceStartupPopulation>());

        // ServerStatusTools is always selected (ToolClassRegistry.AlwaysOnToolClasses), independent of
        // activeToolClasses/--mode/--include-tools/--exclude-tools: the one tool meant to be reachable whatever
        // the selection, since it exists for the case where the selection itself might be the problem.
        // Deliberately not a registry class, so never counted or excludable; registered through the BasicToolClassTypes table.

        // claude-lean only: McpToolsetControlTool can add any on-demand tool at runtime, and a tool's class is
        // constructed by ActivatorUtilities from the container - so the DEPENDENCIES of those classes (the Service
        // singletons registered by AddRoslynSentinelToolServicesBasic above) must exist even though their tools are not exposed at
        // startup. The enabled-name set (ToolSurfaceFilter, which ToolSurfaceStartupPopulation applies) already keeps the non-Core
        // tools out of the startup surface, so widening the set here registers dependencies only. Rebinding (not mutating) keeps the
        // ActiveToolSurface/WriteToolAdviceHelper sets above - what McpServerStatusTool and advice report - exact.
        // Registered in every mode (Q25): ToolsetControlTools is now constructed in every host, so its ToolsetService must resolve.
        // Outside claude-lean (or with ToolsetControlTools excluded) the supported-class set is empty.
        bool toolsetControlActive = false;
        IReadOnlySet<string> toolsetSupportedClasses = new HashSet<string>(StringComparer.Ordinal);
        if (activeModes.Contains(ToolClassRegistry.ClaudeLeanMode))
        {
            toolsetControlActive = activeToolClasses.Contains("ToolsetControlTools");
            activeToolClasses = new HashSet<string>(activeToolClasses, StringComparer.OrdinalIgnoreCase);
            foreach (var onDemandClass in ToolClassRegistry.ClaudeLeanOnDemandToolClasses.Where(c => !resolvedExcludeTools.Contains(c)))
            {
                activeToolClasses.Add(onDemandClass);
            }

            services.AddSingleton<IKnownToolClassNames, KnownToolClassNames>();

            if (toolsetControlActive)
            {
                // Excluded classes stay unavailable to toolsets too: SubAgent is on demand (modelEval) and the
                // child server's --exclude-tools=SubAgentTools recursion guard must still hold there.
                toolsetSupportedClasses = new HashSet<string>(
                    ToolClassRegistry.ClaudeLeanOnDemandToolClasses.Where(c => !resolvedExcludeTools.Contains(c)),
                    StringComparer.Ordinal);
                // Per-tab toolset persistence (toolsets.json in the tab state dir). Only when the tab dir is known;
                // ApplyStartupToolsets restores from it and subscribes Save to RuntimeNamesChanged.
                var tabStateDir = ServerInstancePaths.Current.TabStateDir;
                if (tabStateDir is not null)
                {
                    services.AddSingleton(sp => new TabToolsetStateStore(
                        tabStateDir,
                        ExternalEnvironmentSettings.ClaudeCodeSessionIdSetting.Value,
                        sp.GetService<ILoggerFactory>()?.CreateLogger<TabToolsetStateStore>()));
                }
            }
        }

        var supportedClasses = toolsetSupportedClasses;
        services.AddSingleton(sp => new ToolsetService(sp.GetRequiredService<ToolSurfaceController>(), sp, supportedClasses, null, DeclaredToolCatalog.Instance));

        // Sees the claude-lean widened set, so this stays after the activeToolClasses rebinding in the claude-lean block above.
        var selectedBasicTypes = ToolClassRegistry.SelectStartupToolTypes(ToolClassRegistry.BasicToolClassTypes, activeToolClasses, activeModes.Contains(ToolClassRegistry.ClaudeLeanMode));

        // Every [McpServerToolType] class of the Basic assembly is registered (the registry builds every tool once); the filter
        // below carries today's served names, so a mode still serves exactly the tools it served before. The union keeps a
        // selected table class that lacks the attribute registered.
        var allBasicTypes = DeclaredToolCatalog.Instance.TypesIn(typeof(ServerStatusTools).Assembly).Union(selectedBasicTypes).ToList();
        var filterBuilder = ToolSurfaceFilterBuilder.GetOrAdd(services);
        // The surface names what is served and locked; the builder keeps the tools of the registered types it names.
        filterBuilder.AllowedNames = surface.EnabledToolNames;
        filterBuilder.AddSurface(allBasicTypes, allBasicTypes, null, surface.LockedToolNames);
        AddStartupToolClasses(services, allBasicTypes);
        services.TryAddSingleton(sp => new ToolRegistry(sp, sp.GetServices<ToolSurfaceStartupRequest>()));
    }

    /// <summary>
    /// Records one registration method's selected startup tool classes for <c>ToolSurfaceStartupPopulation</c>.
    /// Each class is registered as a singleton so the population can build it; the population turns the list into
    /// the startup tools/list entries.
    /// </summary>
    /// <param name="services">The service collection being configured.</param>
    /// <param name="selected">The classes selected for this launch, in tools/list order.</param>
    internal static void AddStartupToolClasses(IServiceCollection services, IReadOnlyList<Type> selected)
    {
        // Request and table order do not set tools/list order: ToolRegistry sorts every requested class by name, then by tool name.
        // The population runs after the SDK's own options setup, so these tools follow any the host registered itself.
        foreach (var type in selected)
        {
            services.TryAddSingleton(type);
        }

        services.AddSingleton(new ToolSurfaceStartupRequest(selected));
    }

    private static void CreateFreshServerMessage()
    {
    }
}
