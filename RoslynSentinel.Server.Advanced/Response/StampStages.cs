using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Rendering;
using RoslynSentinel.Common;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>Call-tool filters that stamp values onto a response: emit, echo, transport, halt and stale workspace.</summary>
public static class StampStages
{
    /// <summary>
    /// Creates the emit stage: after the inner filters return, writes what the transport, halt and stale-workspace stages
    /// recorded on the call's <see cref="ResponseTransport"/> into the response text. The other stages between this one and
    /// those three see the text without the stamps.
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateResponseEmitFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                var result = await next(context, cancellationToken);
                ResponseTransport.From(context.Items).Apply(result);
                try
                {
                    // Last, after every stage that reads keys; the default shape does nothing.
                    WireShape.For(RoslynSentinel.Common.Envelope.WirePaths.Current).Apply(result, context.Params?.Name);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Wire shape failed: {ex}");
                }

                return result;
            });
    }

    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateHaltStampFilter()
    {
        // Halt stamping: while any breaker is tripped, stamp
        // isSessionHalted / sessionHaltKind / sessionHaltReason / sessionHaltRecovery onto the first
        // text block of every response, so recovery needs no discovery call. Listed outside LoopLatch
        // and argument validation, so it sees latch, validation and breaker refusals; still inner to the echo filter, which
        // stamps last. State is read AFTER next
        // returns, so an orientation breaker an inner filter just reset is not stamped.
        // See docs/current/plans/closed/plan_external_file_drift_tool_and_halt_stamping.md (Decision 3).
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                var result = await next(context, cancellationToken);

                try
                {
                    var services = context.Server.Services;
                    var unrecoverable = services?.GetService<IUnrecoverableBreaker>();
                    var orientation = services?.GetService<IAutomaticCircuitBreaker>();
                    var mutation = services?.GetService<IManualCircuitBreaker>();
                    if (unrecoverable is null || orientation is null || mutation is null)
                    {
                        return result;
                    }

                    // The live tool collection is the authoritative answer to "is ResetMutationBreaker
                    // exposed right now" (static modes, allow-lists and McpToolsetControlTool all land in it).
                    // Any failure to resolve it counts as "not active": the safe recovery text names no reset call.
                    var resetActive = false;
                    try
                    {
                        resetActive = services?
                            .GetService<Microsoft.Extensions.Options.IOptions<ModelContextProtocol.Server.McpServerOptions>>()?
                            .Value.ToolCollection is { } toolCollection &&
                            toolCollection.TryGetPrimitive("ResetMutationBreaker", out _);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Halt stamp ResetMutationBreaker lookup failed: {ex}");
                    }

                    var info = HaltInfo.From(
                        unrecoverable,
                        orientation,
                        mutation,
                        resetActive);

                    if (info is null)
                    {
                        return result;
                    }

                    ResponseTransport.From(context.Items).Halt = info;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Halt stamp failed: {ex}");
                }

                return result;
            });
    }

    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateWorkspaceStaleStampFilter()
    {
        // Stale-workspace stamping: while a workspace reload has failed and not yet succeeded, stamp
        // workspaceStale / workspaceStaleReason / workspaceStaleRecovery onto the first text block of every
        // response, so a caller sees why source edits are refused. State is read AFTER next returns, so a
        // LoadSolution that just cleared the failure is not stamped. Advanced reuses this registration via
        // AddRoslynSentinelToolsBasic. See docs/current/proposals/closed/proposal_workspace_reload_failure_visibility.md (slice 3).
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                var result = await next(context, cancellationToken);

                try
                {
                    var failure = context.Server.Services?.GetService<IWorkspaceReloadFailureProvider>()?.ReloadFailure;
                    if (failure is not null)
                    {
                        var transport = ResponseTransport.From(context.Items);
                        transport.StaleReason = WorkspaceStaleText.Reason(failure);
                        transport.StaleRecovery = StaleRecoveryText(context.Server.Services, context.Params?.Name);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Workspace stale stamp failed: {ex}");
                }

                return result;
            });
    }

    // The block sentence plus the reload call, rendered in every marshaller mode: the stamp is not an envelope hint, so
    // nothing else writes the call. No call when the path is unknown, the tool is not callable or rendering fails.
    private static string StaleRecoveryText(IServiceProvider? services, string? toolName)
    {
        try
        {
            if (services?.GetService<FactRenderDispatcher>() is not { } dispatcher)
            {
                return WorkspaceStaleText.Recovery;
            }

            var fact = new WorkspaceReloadHint(services.GetService<IWorkspaceManager>()?.SolutionPath);
            var surface = services.GetService<ActiveToolSurface>();
            var context = new RenderContext(toolName, surface is null ? _ => true : surface.IsCallable);
            var hints = dispatcher.Render([fact], context);
            FactRenderDispatcher.RecordGuidance(hints);
            return string.Join(" ", hints.Select(CallBuilder.Format).Prepend(WorkspaceStaleText.Recovery));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Workspace stale recovery rendering failed: {ex}");
            return WorkspaceStaleText.Recovery;
        }
    }

    /// <summary>
    /// Creates the transport stamp stage (<see cref="TransportStamp"/>): after the inner filters return, records
    /// workspaceVersion, isServerBinaryStale and launchWarning on the call's <see cref="ResponseTransport"/>, which appends
    /// them to the first text block when its text is a JSON object body. Only a stampable body takes the one-shot launch
    /// warning. An exception is logged and the result is returned unstamped; an exception from <c>next</c> propagates unchanged.
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateTransportStampFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                var result = await next(context, cancellationToken);

                try
                {
                    var transport = ResponseTransport.From(context.Items);
                    transport.WorkspaceVersion = context.Server.Services?.GetService<IWorkspaceManager>()?.WorkspaceVersion;
                    transport.IsServerBinaryStale = ServerBinaryStaleness.EnvelopeFlag;
                    transport.TakeLaunchWarning = LaunchBuildMarker.TakeEnvelopeWarning;
                    transport.StampServerValues = true;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Transport stamp failed: {ex}");
                }

                return result;
            });
    }

    /// <summary>
    /// Creates the tool-call echo stage: stamps a <c>toolCall</c> property (call id, tool name,
    /// truncated arguments as sent) onto the first text block of every response, so a transcript,
    /// log line or offloaded result can be tied back to the call that produced it. See
    /// <see cref="ToolCallEcho"/> and docs/current/plans/closed/plan_tool_call_echo.md.
    /// The echo is off by default; the call id is assigned either way.
    /// <para>
    /// Must be registered right inside <see cref="RecordStages.CreateAgentIdentityFilter"/>, ahead of every other filter: an earlier filter
    /// is further out, so this one post-processes after them and sees the final content of every path (argument-validation rejection, breaker refusals,
    /// the exception catch-all, and the large-result offload stub), none of which carry a tool-level
    /// identifier of their own. The arguments are snapshotted before <c>next</c> runs because the
    /// validation filter repairs parameter-name case in place, and the echo must show what the caller actually sent, apart from the identity keys, which are not the caller's own arguments.
    /// </para>
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateToolCallEchoFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                string? toolCallId = null;
                try
                {
                    toolCallId = ToolCallEcho.NewToolCallId();
                    // The same id reaches the tool (ToolCallContext is set by the identity filter just outside this one), so a commit
                    // trailer can carry the id the response echoes. Assigned even when the echo is off.
                    RoslynSentinel.Common.CallContext.ToolCallContext.Current?.AssignToolCallId(toolCallId);
                }
                catch (Exception ex)
                {
                    // A diagnostic aid must never break a call.
                    Debug.WriteLine($"Tool call id assignment failed: {ex}");
                }

                var echoEnabled = context.Server.Services?.GetService<ToolCallEchoSettings>()?.Enabled
                    ?? RoslynSentinel.Common.CallContext.ToolCallEchoOptions.Enabled;
                if (!echoEnabled || toolCallId is null)
                {
                    return await next(context, cancellationToken);
                }

                System.Text.Json.Nodes.JsonObject? echo = null;
                try
                {
                    echo = ToolCallEcho.CreateEcho(
                        toolCallId, context.Params?.Name, context.Params?.Arguments);
                }
                catch (Exception ex)
                {
                    // A diagnostic aid must never break a call.
                    Debug.WriteLine($"Tool call echo snapshot failed: {ex}");
                }

                var result = await next(context, cancellationToken);

                if (echo is not null)
                {
                    try
                    {
                        ToolCallEcho.Stamp(result, echo);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Tool call echo stamp failed: {ex}");
                    }
                }

                return result;
            });
    }
}
