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
/// <see cref="ToolErrorMapper.ToResultError"/>, so a typed throw (<see cref="ToolException"/>) keeps its
/// code and payload on the wire instead of collapsing to plain text. Used by the central call-tool filter
/// (<c>AddWorkspaceNotLoadedFilter</c> in <see cref="RoslynSentinelServiceExtensionsBasic"/>).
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
    /// for a tool's own return value so the two shapes match. A non-<see cref="ToolException"/> is logged
    /// first because it is an unexpected escape (an SDK binding failure or a genuine bug). A JsonException maps to InvalidArgument instead.
    /// </summary>
    public static CallToolResult ToFailureResult(Exception ex, string? toolName, IServiceProvider? services = null)
    {
        if (ex is not ToolException)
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
                var error = ex is JsonException
            ? new ResultError(ToolErrorCode.InvalidArgument, $"{name}: invalid arguments - {WorkspaceReloadCause.Sanitize(ex.Message)} Fix the argument and call again.")
            : ex is McpProtocolException { Message: var message } && message.StartsWith("Unknown tool", StringComparison.Ordinal)
                ? UnknownToolError(toolName, message, services)
                : ToolErrorMapper.ToResultError(ex, null!, name);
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
    /// restart resets runtime changes), or it is declared but not enabled in this mode, or no tool has that name. A failed
    /// lookup falls through to the not-declared text, so this never throws.
    /// </summary>
    private static ResultError UnknownToolError(string? toolName, string message, IServiceProvider? services)
    {
        var tool = toolName ?? string.Empty;
        try
        {
            if (string.IsNullOrWhiteSpace(tool))
            {
                var open = message.IndexOf('\'');
                var close = message.LastIndexOf('\'');
                tool = open >= 0 && close > open ? message.Substring(open + 1, close - open - 1) : string.Empty;
            }

            var registry = services?.GetService<ToolRegistry>();
            var filter = services?.GetService<ToolSurfaceFilter>();
            if (registry is not null && filter is not null && registry.Find(tool) is not null && !filter.IsEnabled(tool))
            {
                var enableText = filter.IsEnabled(ToolSurfaceNames.ControlTool)
                    ? "Option: " + ToolCallHint.Call(ToolSurfaceNames.ControlTool, ("names", $"[\"{tool}\"]")) + " enables it for this server instance, then the call can be retried."
                    : "Option: " + ToolCallHint.Call(ToolSurfaceNames.StatusTool, ("toolListing", "inactive"), ("toolNameFilter", tool)) + " shows how it is enabled.";
                return new ResultError(
                    ToolErrorCode.TargetIneligible,
                    $"{tool} is registered on this server but not enabled on its tool surface (the client's tool list can still show a tool from an earlier server instance). {enableText}");
            }

            var assemblies = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name?.StartsWith("RoslynSentinel", StringComparison.Ordinal) == true)
                .ToArray();
            if (McpToolSchemaPatcher.DiscoverAllDeclaredTools(assemblies).Any(t => t.ToolName == tool))
            {
                return new ResultError(
                    ToolErrorCode.TargetIneligible,
                    $"{tool} exists but is not enabled in this server's mode. "
                    + ToolCallHint.Call("McpServerStatus", ("toolListing", "inactive"), ("toolNameFilter", tool)) + " shows how it is enabled.");
            }
        }
        catch (Exception)
        {
            // Lookup failure: fall through to the not-declared text rather than surface a second error.
        }

        return new ResultError(
            ToolErrorCode.NotFound,
            $"There is no tool named '{tool}' on this server. Check the tool name; "
            + ToolCallHint.Call("McpServerStatus", ("toolListing", "all")) + " lists every tool.");
    }
}
