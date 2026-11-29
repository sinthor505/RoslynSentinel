namespace RoslynSentinel.Common;

/// <summary>
/// Builds a <see cref="ResultError"/> from a caught exception without asserting a cause that may
/// not be true. Replaces the old per-tool pattern of appending a fixed "Check that the solution is
/// loaded and the file path is valid" sentence to every exception regardless of type. Call this
/// from every MCP tool method's catch block instead of hand-rolling the mapping.
/// ToResultError is the single exception-to-ResultError translator; it reads the exception's
/// StructuredDetail (IOperationError) and attaches it to the result.
/// </summary>
public static class ToolErrorMapper
{
    /// <summary>
    /// The single exception-to-ResultError translator. Reads the exception's StructuredDetail
    /// (IOperationError) and attaches it when present.
    /// </summary>
    /// <param name="ex">The caught exception.</param>
    /// <param name="workspaceManager">
    /// Unused by the classification itself (callers now throw <see cref="SolutionNotLoadedException"/>
    /// directly instead of returning null from a chokepoint property); kept for call-site compatibility.
    /// </param>
    /// <param name="context">Short label prefixed to the message (e.g. "ApplyDiff diff apply for 'Foo.cs'").</param>
    public static ResultError ToResultError(Exception ex, ISolutionProvider workspaceManager, string context)
    {
        // Error-policy side channel, text-neutral: records the missing-target kind on the ambient call context.
        if (ex is ToolNotFoundException notFound)
            ToolCallContext.Current?.RecordMissingTarget(notFound.MissingTargetKind);
        var (code, message) = ToCodeAndMessage(ex, workspaceManager, context);
        // The structured payload (ambiguous candidates, snippet failure detail, failed diff hunks) is
        // small and capped by the engine, far under the offload threshold, and ToResultError is
        // synchronous, so it is inlined rather than offloaded.
        var detail = (ex as IOperationError)?.StructuredDetail;
        // Detail carries ex.Message only when Message does not already embed it (ToCodeAndMessage
        // currently always does, so Detail is normally null) - avoids sending the same text twice.
        var extraDetail = ex.Message.Length > 0 && !message.Contains(ex.Message, StringComparison.Ordinal) ? ex.Message : null;
        if (detail is { Count: > 0 })
            return new ResultError(code, message, extraDetail, StructuredDetail: detail);
        return new ResultError(code, message, extraDetail);
    }

    /// <summary>
    /// Structured detail for an ambiguous-match failure: the candidates as objects, or null when there are none.
    /// Shared by every ambiguity mapping so the wire shape is defined in one place.
    /// </summary>
    public static IReadOnlyList<object>? ToStructuredDetail(IReadOnlyList<AmbiguousCandidate>? candidates)
    {
        if (candidates is not { Count: > 0 })
            return null;
        return candidates.Cast<object>().ToList();
    }

    /// <summary>
    /// Same mapping as <see cref="ToResultError"/>, for the handful of tool methods that return a
    /// bare <see cref="string"/> instead of a <see cref="SentinelCallToolResult{T}"/> (e.g. <c>Produces(DataTag.ResultOnly)</c>
    /// methods in <c>GenerationTools</c>) and so have nowhere to put a structured <see cref="ResultError"/>.
    /// </summary>
    public static string ToErrorMessage(Exception ex, ISolutionProvider workspaceManager, string context)
    {
        var (_, message) = ToCodeAndMessage(ex, workspaceManager, context);
        return message;
    }

    private static (string Code, string Message) ToCodeAndMessage(Exception ex, ISolutionProvider workspaceManager, string context)
    {
        if (ex is ToolException toolEx)
        {
            return (toolEx.ErrorCode, $"{context} failed: {toolEx.Message}");
        }

        if (ex is OperationCanceledException)
        {
            return (ToolErrorCode.Cancelled, $"{context} was cancelled before it finished. Data: {ex.Message}");
        }

        if (ex is TimeoutException)
        {
            return (ToolErrorCode.TimedOut, $"{context} timed out before it finished. Data: {ex.Message}");
        }

        return (ToolErrorCode.Exception, $"{context} failed unexpectedly ({ex.GetType().Name}). Data: {ex.Message}");
    }
}
