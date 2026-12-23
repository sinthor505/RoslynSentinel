using ModelContextProtocol.Protocol;
using RoslynSentinel.Server.Advanced.Delivery;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>
/// Reads a call's outcome. Prefers the typed envelope the call recorded (<see cref="ToolCallContext.Response"/>);
/// falls back to the serialized response body text when no envelope was recorded.
/// </summary>
public static class ResponseRead
{
    /// <summary>
    /// True when the call failed. Reads <c>IsError</c> from the envelope recorded for the current call; when no
    /// envelope was recorded (no context, or none set), falls back to <see cref="OutcomeStages.BodyReportsError"/>.
    /// </summary>
    public static bool IsError(CallToolResult result)
    {
        var response = ToolCallContext.Current?.Response;
        return response is not null ? response.IsError : OutcomeStages.BodyReportsError(result);
    }

    /// <summary>
    /// The error code of a failed call: the <c>Code</c> of the envelope recorded for the current call when it is
    /// non-null; otherwise the code read from the body text by <see cref="ToolTelemetryRecorder.ExtractErrorCode"/>.
    /// </summary>
    public static string ErrorCode(CallToolResult result)
    {
        return ToolCallContext.Current?.Response?.Code ?? ToolTelemetryRecorder.ExtractErrorCode(result);
    }
}
