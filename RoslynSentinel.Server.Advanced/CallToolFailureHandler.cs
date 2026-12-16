using System.Diagnostics;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Turns an exception that escaped a tool call into the same structured failure a tool returns on its
/// own: a <see cref="SentinelCallToolResult{T}"/> body (<c>isError</c>, <c>errorData</c> with
/// <c>errorCode</c>, <c>message</c>, <c>detail</c>, <c>structuredDetail</c>) built by
/// <see cref="ToolErrorMapper.ToResultError"/>, so a typed throw (<see cref="SentinelException"/>) keeps its
/// code and payload on the wire instead of collapsing to plain text. Used by the central call-tool filter
/// (<c>CreateWorkspaceNotLoadedFilter</c> in <see cref="Response.OutcomeStages"/>).
/// Public rather than internal because Server.Advanced has no InternalsVisibleTo for its tests.
/// </summary>
public static class CallToolFailureHandler
{
    /// <summary>
    /// Runs <paramref name="invoke"/> and maps any exception it throws to a failure result. The one
    /// exception left alone is an <see cref="OperationCanceledException"/> raised while
    /// <paramref name="requestCancellationToken"/> is cancelled (the client aborted the request): that is
    /// rethrown unchanged for the SDK to handle. An <see cref="OperationCanceledException"/> or
    /// <see cref="TimeoutException"/> with the request token still live is an internal cancellation or
    /// timeout and becomes the structured Cancelled / TimedOut error. <paramref name="services"/> (the server's
    /// provider) lets an unknown-tool error see the tool registry and the live filter; without it the error falls
    /// back to the declared-tool lookup.
    /// </summary>
    public static async ValueTask<CallToolResult> InvokeAsync(
        Func<ValueTask<CallToolResult>> invoke, string? toolName, CancellationToken requestCancellationToken,
        IServiceProvider? services = null)
    {
        try
        {
            return await invoke();
        }
        catch (OperationCanceledException) when (requestCancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ToFailureResult(ex, toolName, services);
        }
    }

    /// <summary>
    /// Builds the failure <see cref="CallToolResult"/> for <paramref name="ex"/>: protocol <c>IsError</c> true
    /// and one text block holding the serialized failure envelope, serialized with the wire options used
    /// for a tool's own return value so the two shapes match. A non-<see cref="SentinelException"/> is logged
    /// first because it is an unexpected escape (an SDK binding failure or a genuine bug). A JsonException maps to InvalidArgument instead.
    /// </summary>
    public static CallToolResult ToFailureResult(Exception ex, string? toolName, IServiceProvider? services = null)
    {
        if (ex is not SentinelException)
        {
            Debug.WriteLine($"Unexpected error in CallTool filter: {ex}");
        }

        // The ISolutionProvider argument is documented as unused by the translator; there is no
        // provider to hand it here (and none is needed).
        var name = string.IsNullOrWhiteSpace(toolName) ? "Tool call" : toolName;
        // Argument-binding failures (SDK converter, e.g. ToolCallReason) are caller mistakes, so they are
        // InvalidArgument here, not in the shared ToolErrorMapper.ToCodeAndMessage (tool-internal catch blocks
        // use that, and an internal JSON parse failure is a real fault). A JsonException thrown inside a tool
        // body also lands here; accepted as rare.
        // Idle restart resets on-demand toolsets while the client still lists their tools (2026-11-10); explain instead of "failed unexpectedly".
                ResultError error;
        if (ex is JsonException)
        {
            error = new ResultError(FailureCode.InvalidArgument, $"{name}: invalid arguments - {WorkspaceReloadCause.Sanitize(ex.Message)} Fix the argument and call again.");
        }
        else if (ex is McpProtocolException { Message: var message } && message.StartsWith("Unknown tool", StringComparison.Ordinal))
        {
            error = UnknownToolError(toolName, message, services);
        }
        else
        {
            LogFailure(ex, name, services);
            error = ToolErrorMapper.ToResultError(ex, null!, name);
        }
        var hints = RenderFacts(error, name, services);
        FactRenderDispatcher.RecordGuidance(hints);
        LogTrace(error, name, services);
        // A typed throw such as a snippet no-match skips the result marshaller, so its not-found notes are added here.
        error = error with { OtherData = OtherDataItem.Merge(error.OtherData?.ToList(), NotFoundEvidence.ForCurrentCall(error.ErrorCode)) };
        var envelope = new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = error,
            Hints = hints.Count == 0 ? null : hints,
        };

        return new CallToolResult
        {
            Content = [new TextContentBlock { Text = EnvelopeWire.Serialize(envelope, SentinelToolFactory.WireSerializerOptions) }],
            IsError = true,
        };
    }

    // The trace of a thrown lookup failure, which never reaches the result marshaller. A logging failure never replaces the error.
    private static void LogTrace(ResultError error, string toolName, IServiceProvider? services)
    {
        if (error.Trace is not { } trace)
        {
            return;
        }

        try
        {
            if (services?.GetService<ILoggerFactory>() is { } loggers)
            {
                trace.LogTo(loggers.CreateLogger(typeof(CallToolFailureHandler).FullName!), toolName, ToolCallContext.Current?.ToolCallId);
            }
        }
        catch (Exception logFailure)
        {
            Debug.WriteLine($"Trace logging failed in CallTool filter: {logFailure}");
        }
    }

    // An escaped exception is logged through ToolCall.LogFailure; a ResultErrorException is a finished error and is not logged. A logging failure never replaces the error.
    private static void LogFailure(Exception ex, string toolName, IServiceProvider? services)
    {
        if (ex is ResultErrorException)
        {
            return;
        }

        try
        {
            if (services?.GetService<ILoggerFactory>() is { } loggers)
            {
                RoslynSentinel.Tools.Core.ToolCall.LogFailure(loggers.CreateLogger(typeof(CallToolFailureHandler).FullName!), toolName, ex);
            }
        }
        catch (Exception logFailure)
        {
            Debug.WriteLine($"Failure logging failed in CallTool filter: {logFailure}");
        }
    }

    // Renders the error's facts as envelope hints; the error message stays the error text. Off mode shows none
    // (read per call). A render failure yields no hints: it must never replace the error with a second exception.
    private static IReadOnlyList<ResponseHint> RenderFacts(ResultError error, string toolName, IServiceProvider? services)
    {
        if (error.Facts.Count == 0)
        {
            return [];
        }

        try
        {
            if (ResultMarshallerOptions.Mode == ResultMarshallerMode.Off || services?.GetService<FactRenderDispatcher>() is not { } dispatcher)
            {
                return [];
            }

            var surface = services.GetService<ActiveToolSurface>();
            var context = new RenderContext(toolName, surface is null ? _ => true : surface.IsCallable);
            return dispatcher.Render(error.Facts, context);
        }
        catch (Exception renderFailure)
        {
            Debug.WriteLine($"Hint rendering failed in CallTool filter: {renderFailure}");
            return [];
        }
    }

    /// <summary>
    /// Explains an unknown-tool protocol error: the tool is registered but not enabled on the live surface (a server
    /// restart resets runtime changes), or it is declared but not enabled in this mode, or no tool has that name. The
    /// error names only tools the live surface can call: McpToolsetControl only when it is served and the tool is not
    /// locked, McpServerStatus when it is served, otherwise the served tool names in structuredDetail. A missing
    /// ToolSurfaceFilter keeps the plain text. A failed lookup falls through to the not-declared text, so this never throws.
    /// </summary>
    private static ResultError UnknownToolError(string? toolName, string message, IServiceProvider? services)
    {
        var tool = toolName ?? string.Empty;
        ToolSurfaceFilter? filter = null;
        try
        {
            if (string.IsNullOrWhiteSpace(tool))
            {
                var open = message.IndexOf('\'');
                var close = message.LastIndexOf('\'');
                tool = open >= 0 && close > open ? message.Substring(open + 1, close - open - 1) : string.Empty;
            }

            var registry = services?.GetService<ToolRegistry>();
            filter = services?.GetService<ToolSurfaceFilter>();
            if (registry is not null && filter is not null && registry.Find(tool) is not null && !filter.IsEnabled(tool))
            {
                var prefix = $"{tool} is registered on this server but not enabled on its tool surface (the client's tool list can still show a tool from an earlier server instance). ";
                if (filter.IsEnabled(ToolSurfaceNames.ControlTool) && !filter.LockedToolNames.Contains(tool))
                {
                    return new ResultError(
                        FailureCode.TargetIneligible,
                        prefix + "Option: " + ToolCallHint.Call(ToolSurfaceNames.ControlTool, ("names", $"[\"{tool}\"]")) + " enables it for this server instance, then the call can be retried.");
                }

                if (filter.IsEnabled(ToolSurfaceNames.StatusTool))
                {
                    return new ResultError(
                        FailureCode.TargetIneligible,
                        prefix + "Option: " + ToolCallHint.Call(ToolSurfaceNames.StatusTool, ("toolListing", "inactive"), ("toolNameFilter", tool)) + " shows how it is enabled.");
                }

                return ServedToolsError(FailureCode.TargetIneligible, prefix + ServedListSentence, filter);
            }

            var assemblies = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name?.StartsWith("RoslynSentinel", StringComparison.Ordinal) == true)
                .ToArray();
            if (McpToolSchemaPatcher.DiscoverAllDeclaredTools(assemblies).Any(t => t.ToolName == tool))
            {
                var lead = $"{tool} exists but is not enabled in this server's mode. ";
                return filter is null || filter.IsEnabled(ToolSurfaceNames.StatusTool)
                    ? new ResultError(
                        FailureCode.TargetIneligible,
                        lead + ToolCallHint.Call("McpServerStatus", ("toolListing", "inactive"), ("toolNameFilter", tool)) + " shows how it is enabled.")
                    : ServedToolsError(FailureCode.TargetIneligible, lead + ServedListSentence, filter);
            }
        }
        catch (Exception)
        {
            // Lookup failure: fall through to the not-declared text rather than surface a second error.
        }

        var missing = $"There is no tool named '{tool}' on this server. Check the tool name; ";
        return filter is null || filter.IsEnabled(ToolSurfaceNames.StatusTool)
            ? new ResultError(
                FailureCode.NotFound,
                missing + ToolCallHint.Call("McpServerStatus", ("toolListing", "all")) + " lists every tool.")
            : ServedToolsError(FailureCode.NotFound, missing + ServedListSentence, filter);
    }

    // Names the served tools in the error's structuredDetail (ordinal order) for a surface with no status or control tool to point at.
    private const string ServedListSentence = "The tools this surface serves are listed in structuredDetail.";

    private static ResultError ServedToolsError(string errorCode, string text, ToolSurfaceFilter filter) =>
        new(errorCode, text, StructuredDetail: [new ServedToolsDetail(filter.EnabledToolNames.OrderBy(n => n, StringComparer.Ordinal).ToList())]);
}
