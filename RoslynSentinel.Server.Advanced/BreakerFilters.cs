using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Call-tool filters for the breakers that refuse tool calls once a session is halted.
/// Public because Server.Advanced has no InternalsVisibleTo for its tests (the repo's existing pattern).
/// </summary>
public static class BreakerFilters
{
    /// <summary>The failure envelope as a protocol-level error result (the shape LoopLatchFilter.Refusal returns).</summary>
    public static CallToolResult BuildErrorResult(ResultError error, IReadOnlyList<ResponseHint>? hints = null)
    {
        var envelope = SentinelCallToolResult<object>.Fail(error) with { Hints = hints is { Count: > 0 } ? hints : null };
        return new CallToolResult
        {
            Content = [new TextContentBlock { Text = EnvelopeWire.Serialize(envelope, SentinelToolFactory.WireSerializerOptions) }],
            IsError = true,
        };
    }

    // Refuses every tool outside ToolSurfaceNames.AlwaysAvailable while the startup configuration report is Halted (plan_startup_configuration_registry Q5a).
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateConfigurationHaltFilter(Func<ConfigurationReport> report)
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                try
                {
                    var current = report();
                    var toolName = context.Params?.Name;

                    if (current.Halted && (toolName is null || !ToolSurfaceNames.AlwaysAvailable.Contains(toolName)))
                    {
                        return BuildErrorResult(new ResultError(
                            FailureCode.ConfigurationInvalid,
                            $"The server's startup configuration has {current.Problems.Count} problem(s). {ServerStatusTools.ToolName} lists them.",
                            StructuredDetail: current.Problems.Cast<object>().ToList()));
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Configuration halt pre-check failed: {ex}");
                }

                return await next(context, cancellationToken);
            });
    }

    /// <summary>Registers <see cref="CreateConfigurationHaltFilter"/> on a builder, for a host that runs only this filter (its tests).</summary>
    public static void AddConfigurationHaltFilter(IMcpRequestFilterBuilder filters, Func<ConfigurationReport> report) =>
        filters.AddCallToolFilter(CreateConfigurationHaltFilter(report));

    public static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateUnrecoverableBreakerFilter()
    {

        // Unrecoverable breaker: a server-integrity fault (currently a failed operation-blob
        // write, meaning a change landed on disk with no undo record) halts the session for
        // good. See IUnrecoverableBreaker for why this is not IManualCircuitBreaker and has no
        // reset. Registered as its own filter rather than folded into the orientation-breaker
        // one above so neither can mask the other's message.
        //
        // The authoritative enforcement is in PersistentWorkspaceManager.ApplyProposedChangesAsync
        // -> the write chokepoint, which no mutating tool can bypass. This filter exists so the
        // refusal also arrives as a protocol-level IsError carrying the specific diagnostic,
        // rather than only as a per-tool error, and so tools that would do expensive analysis
        // before their first write fail fast.
        //
        // Allowlist rather than a list of mutating tools: a deny-list would silently omit any
        // tool added later, which is the same forgotten-call-site mode that produced this
        // defect. Anything not in the allow-list is refused, so the safe default is "refused".
        // The allow-list is defined by [UnrecoverableBreaker(Allowed)] attributes on tool methods.
        // These are the tools an operator or agent needs to read the state and stop cleanly.
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                try
                {
                    IUnrecoverableBreaker? breaker = context.Server.Services?.GetService<IUnrecoverableBreaker>();
                    var toolName = context.Params?.Name;

                    if (breaker is not null && breaker.IsTripped() &&
                        !UnrecoverableBreakerPolicy.IsAllowed(toolName))
                    {
                        return BuildErrorResult(new ResultError(FailureCode.SessionHalted, breaker.StateMessage() ?? "The server recorded an unrecoverable integrity failure. This session cannot continue."));
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Unrecoverable breaker pre-check failed: {ex}");
                }

                return await next(context, cancellationToken);
            });
    }
}
