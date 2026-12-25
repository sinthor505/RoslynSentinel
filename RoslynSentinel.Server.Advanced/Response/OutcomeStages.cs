using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>Call-tool filters that shape a call's outcome: tool error, workspace not loaded, drift and wire paths.</summary>
public static class OutcomeStages
{
    // Centralized exception filter: an exception that escapes a tool becomes a structured failure (the
    // same SentinelCallToolResult body a tool returns itself: isError + errorData{errorCode, message,
    // detail, structuredDetail}) built by ToolErrorMapper.ToResultError, with CallToolResult.IsError = true.
    // A SolutionNotLoadedException keeps its actionable "Call LoadSolution" sentence and a typed
    // SentinelException keeps its code and payload. A client abort (the request's own token cancelled) is
    // rethrown for the SDK; any other cancellation or timeout becomes a structured Cancelled/TimedOut.
    // Listed after the ToolError stage and before the drift/offload/wire stages, so those never see an
    // escaped exception (unchanged from before). See CallToolFailureHandler.
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateWorkspaceNotLoadedFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            (context, cancellationToken) => CallToolFailureHandler.InvokeAsync(
                () => next(context, cancellationToken), context.Params?.Name, cancellationToken, context.Server.Services));
    }

    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateToolErrorFilter()
    {

        // Domain-failure -> protocol-error sync: every tool in this codebase (by design, see
        // docs/current/feedback_agent_friendly_error_messages.md) catches its own exceptions
        // and returns a SentinelCallToolResult<T>/ApplyChangesResult/etc. with IsError=true instead of
        // throwing, so the MCP SDK's own exception-based IsError detection never fires for a
        // domain-level failure. ResponseRead reads the typed envelope the call recorded (falling back to the
        // serialized body's top-level "isError" field) and copies it onto CallToolResult.IsError (same polarity,
        // so no inversion), so a client relying on the
        // protocol-level flag (rather than parsing the JSON body) sees an accurate signal.
        return next => new ModelContextProtocol.Server.McpRequestHandler<
                ModelContextProtocol.Protocol.CallToolRequestParams,
                ModelContextProtocol.Protocol.CallToolResult>(
                async (context, cancellationToken) =>
                {
                    var result = await next(context, cancellationToken);

                    if (result.IsError != true && ResponseRead.IsError(result))
                    {
                        result.IsError = true;
                    }

                    return result;
                });
    }

    // True when a text block of the serialized response is a JSON object with a top-level "isError": true.
    internal static bool BodyReportsError(ModelContextProtocol.Protocol.CallToolResult result)
    {
        try
        {
            if (result.Content is null)
            {
                return false;
            }

            foreach (var block in result.Content)
            {
                if (block is not ModelContextProtocol.Protocol.TextContentBlock textBlock ||
                    string.IsNullOrEmpty(textBlock.Text))
                {
                    continue;
                }

                using var doc = System.Text.Json.JsonDocument.Parse(textBlock.Text);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(WireKeys.IsError, out var errorProp) &&
                    errorProp.ValueKind == System.Text.Json.JsonValueKind.True)
                {
                    return true;
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Response text isn't JSON (or isn't a SentinelCallToolResult-shaped object) -> not an error body.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"IsError body probe failed: {ex}");
        }

        return false;
    }

    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateDriftFilter()
    {

        // Diagnostic drift check: after every tool call, compare each tracked document's
        // in-memory text against the bytes on disk and log any mismatch. This is a content-level
        // check (unlike GetExternalFileChanges, which depends on the FileSystemWatcher and can miss
        // events under overflow), so it also catches drift the watcher never reported.
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                var result = await next(context, cancellationToken);

                try
                {
                    var workspaceManager = context.Server.Services?.GetService<IWorkspaceDrift>();
                    if (workspaceManager is not null)
                    {
                        var drift = await workspaceManager.GetContentExternalFileChangesAsync(cancellationToken);
                        if (drift.Count > 0)
                        {
                            var logger = context.Server.Services?.GetService<ILogger<PersistentWorkspaceManager>>();
                            logger?.LogWarning(
                                "External file changes detected after tool '{Tool}': {Count} file(s) differ from in-memory workspace state: {Files}",
                                context.Params?.Name, drift.Count, string.Join(", ", drift));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"External file changes drift check filter failed: {ex}");
                }

                return result;
            });
    }

    // Wire path relativization backstop filter (see docs/current/plans/closed/plan_wire_relative_paths_backstop_filter.md):
    // runs inside (registered after) the offload filter so the offload threshold and stored raw file see the
    // relativized text; never throws. Rewrites absolute paths in tool result JSON text blocks to be relative
    // to the solution root, enabling agents to work with portable relative paths.
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateWirePathRelativizeFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                var result = await next(context, cancellationToken);
                RelativizeWirePaths(
                    result,
                    () => context.Server.Services?.GetService<ISolutionProvider>()?.GetSolutionRoot(),
                    context.Server.Services?.GetService<ILogger<PersistentWorkspaceManager>>(),
                    context.Params?.Name);
                return result;
            });
    }

    // The path step of the filter above, also run by CallToolFailureHandler for a body built outside it. Never throws.
    internal static void RelativizeWirePaths(CallToolResult result, Func<string?> solutionRoot, ILogger? logger, string? toolName)
    {
        try
        {
            if (!RoslynSentinel.Engines.Core.Support.WirePathOptions.Enabled || result.Content is null)
            {
                return;
            }

            var root = solutionRoot();
            if (string.IsNullOrEmpty(root))
            {
                return;
            }

            foreach (var block in result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>())
            {
                var text = block.Text;
                if (string.IsNullOrEmpty(text) || !text.AsSpan().TrimStart().StartsWith("{"))
                {
                    continue;
                }

                var rewritten = RoslynSentinel.Engines.Core.Support.WirePathRewriter.RewriteJsonText(text, root, out var rewrites);
                if (rewritten is null)
                {
                    continue;
                }

                block.Text = rewritten;
                logger?.LogDebug("Wire path rewrite: tool '{Tool}' rewrote {Count} value(s)", toolName, rewrites);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Wire path relativize filter failed: {ex}");
        }
    }
}
