using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Telemetry;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>Call-tool filters that capture or record a call: identity, transcript, telemetry, near-miss and error policy.</summary>
public static class RecordStages
{
    /// <summary>
    /// Creates the near-miss record stage (<see cref="NearMissRecordFilter"/>): opens a <see cref="NearMissRecorder"/> scope for the call and writes
    /// the records made during it into <c>result._meta.nearMissSubstitutions</c>. An EVALUATION aid, registered only when
    /// <see cref="NearMissRecorder.IsActive"/> (see <see cref="RoslynSentinelServiceExtensionsBasic.BuildCallToolFilterRegistrations"/>).
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateNearMissRecordFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            (context, cancellationToken) =>
            {
                var logger = context.Server.Services?.GetService<ILoggerFactory>()?.CreateLogger("NearMissRecordFilter");
                return NearMissRecordFilter.InvokeAsync(logger, () => next(context, cancellationToken));
            });
    }

    /// <summary>
    /// Creates the error-policy stage (<see cref="ErrorPolicyFilter"/>): on a not-found error result it appends the operator's
    /// policy pointer or inline entry as one trailing text block. The mode and policy file are read once here, at startup.
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateErrorPolicyFilter()
    {
        var mode = ErrorPolicyOptions.Mode;
        ErrorPolicyDocument? document = mode == ErrorPolicyMode.Inline ? ErrorPolicyDocument.Load(ErrorPolicyOptions.PolicyFilePath!) : null;
        var longEntries = ErrorPolicyFilter.FindLongEntries(document);
        var warned = 0;
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            (context, cancellationToken) =>
            {
                var logger = context.Server.Services?.GetService<ILoggerFactory>()?.CreateLogger("ErrorPolicyFilter");
                // The long-entry warning is logged on the first tool call because no logger exists at registration.
                if (longEntries.Count > 0 && Interlocked.Exchange(ref warned, 1) == 0)
                {
                    ErrorPolicyFilter.WarnLongEntries(longEntries, logger);
                }

                return ErrorPolicyFilter.InvokeAsync(
                    mode,
                    document,
                    context.Params?.Name,
                    context.Params?.Arguments,
                    logger,
                    () => next(context, cancellationToken));
            });
    }

    /// <summary>
    /// Creates the agent identity stage: strips <c>_agentId</c>, <c>_agentType</c> and <c>_sessionId</c> from the arguments and sets
    /// <see cref="OperationContext"/> for the call; the logic is <see cref="AgentIdentityCapture.Enter"/>.
    /// <para>
    /// Must be registered first. The echo snapshots arguments before calling next, so only a filter outside it keeps the
    /// keys out of the echoed arguments, and they must be gone before the validation filter refuses them as unknown. An
    /// AsyncLocal set by an inner filter is not visible to an outer filter's code after next returns, so being outermost
    /// also lets the echo and telemetry read the context.
    /// </para>
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateAgentIdentityFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            // Async on purpose, unlike the telemetry filter: an async method restores the caller's ExecutionContext when it
            // returns, so the AsyncLocal set here cannot leak out of this call.
            async (context, cancellationToken) =>
            {
                // Read before Enter, which must stay synchronous so the AsyncLocal it sets flows to the caller.
                var solution = AgentIdentityCapture.MayReadSolution(context.Params?.Name)
                    ? await TryReadCommittedSolutionAsync(context.Server.Services, cancellationToken)
                    : null;
                AgentIdentityCapture.Enter(
                    context.Params?.Name,
                    context.Params?.Arguments,
                    () => context.Server.Services?.GetService<IEditAttributionLedgerProvider>()?.EditAttributions.CurrentSeq ?? 0,
                    () => context.Server.Services?.GetService<ISolutionProvider>()?.GetSolutionRoot(),
                    // The edit effect note (EditEffectEvidence) needs the index and the in-memory solution; both are used only for mapped-term calls.
                    () => context.Server.Services?.GetService<IEditEffectIndexProvider>()?.EditEffects,
                    () => solution,
                    // True when the manager reports no recorded reload failure, false when one is recorded, null (unknown) with no manager.
                    () => context.Server.Services?.GetService<IWorkspaceReloadFailureProvider>() is { } provider ? provider.ReloadFailure is null : null,
                    // Null unless a host registered an override; the capture then takes the startup setting.
                    () => context.Server.Services?.GetService<WireShapeSettings>()?.Shape);
                return await next(context, cancellationToken);
            });
    }

    // Only when already loaded: the read otherwise waits for a load or throws. A failure costs only part of a not-found note.
    private static async Task<Microsoft.CodeAnalysis.Solution?> TryReadCommittedSolutionAsync(IServiceProvider? services, CancellationToken cancellationToken)
    {
        try
        {
            if (services?.GetService<ISolutionProvider>()?.SolutionLoadStatus != SolutionLoadStatus.Loaded
                || services.GetService<IWorkspaceReader>() is not { } reader)
            {
                return null;
            }

            return await reader.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Solution read for the call context failed: {ex}");
            return null;
        }
    }

    /// <summary>
    /// Creates the call-transcript stage: appends one JSONL line per tool call (arguments as received, <c>isError</c>, the
    /// response text as sent, duration) to the host's <see cref="ToolCallTranscript"/>. The logic is
    /// <see cref="ToolCallTranscriptRecorder.RecordAsync"/>; the filter returns the very same result untouched.
    /// <para>
    /// Must be registered third - directly inside the echo filter and outside <see cref="CreateToolTelemetryFilter"/> - so it
    /// wraps argument validation, the breakers and the ToolError filter (it reads the corrected <c>IsError</c> and the final
    /// text), while the identity and echo filters have already set the <see cref="OperationContext"/> call id and agent id (see
    /// <see cref="RoslynSentinelServiceExtensionsBasic.BuildCallToolFilterRegistrations"/>). The arguments are copied before <c>next</c> runs because the
    /// validation filter repairs parameter-name case in place. With no <see cref="ToolCallTranscript"/> in the container it
    /// passes straight through; writing never fails or blocks a call.
    /// </para>
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateToolCallTranscriptFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                ToolCallTranscript? transcript = null;
                try
                {
                    transcript = context.Server.Services?.GetService<ToolCallTranscript>();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Tool call transcript lookup failed: {ex}");
                }

                return await ToolCallTranscriptRecorder.RecordAsync(
                    transcript, context.Params?.Name, context.Params?.Arguments, () => next(context, cancellationToken));
            });
    }

    /// <summary>
    /// Creates the tool-telemetry stage: counts every tool call (and its outcome and duration) on
    /// <see cref="ToolTelemetry"/>. The logic is <see cref="ToolTelemetryRecorder.RecordAsync"/>.
    /// <para>
    /// Must be registered fifth - immediately inside the emit stage and before every filter that can refuse - so it wraps
    /// argument validation and the breakers (which refuse without calling next) and the ToolError filter, whose
    /// body-isError sync means it reads the corrected <c>CallToolResult.IsError</c> (see
    /// <see cref="RoslynSentinelServiceExtensionsBasic.BuildCallToolFilterRegistrations"/>). Because it records only after <c>next</c> returns, a McpServerStatus
    /// call reports itself only from the following call on. With no <see cref="ToolTelemetry"/> in the container it
    /// passes straight through.
    /// </para>
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateToolTelemetryFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                using var activity = ServerActivityTracker.Shared.Enter();

                ToolTelemetry? telemetry = null;
                try
                {
                    telemetry = context.Server.Services?.GetService<ToolTelemetry>();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Tool telemetry lookup failed: {ex}");
                }

                return await ToolTelemetryRecorder.RecordAsync(telemetry, context.Params?.Name, () => next(context, cancellationToken));
            });
    }
}
