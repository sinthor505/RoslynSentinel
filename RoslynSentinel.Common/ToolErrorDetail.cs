namespace RoslynSentinel.Common;

/// <summary>
/// The wire shape of ambiguous-candidate structured detail lives here.
/// </summary>
public static class ToolErrorDetail
{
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
    /// Render-less kernel of the exception-to-ResultError translation. Records the missing-target kind on the
    /// ambient call context, maps the exception to a code and message, and attaches StructuredDetail when present.
    /// The mapper in the Services layer adds hints on top of this kernel.
    /// </summary>
    /// <param name="ex">The caught exception.</param>
    /// <param name="context">Short label prefixed to the message (e.g. "ApplyDiff diff apply for 'Foo.cs'").</param>
    public static ResultError ToResultError(Exception ex, string context)
    {
        // Error-policy side channel, text-neutral: records the missing-target kind on the ambient call context.
        if (ex is ToolNotFoundException notFound)
            ToolCallContext.Current?.RecordMissingTarget(notFound.MissingTargetKind);
        var (code, message) = ToCodeAndMessage(ex, context);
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
    /// Message-only form of <see cref="ToResultError"/>, for callers that return a bare string.
    /// </summary>
    public static string ToErrorMessage(Exception ex, string context)
    {
        var (_, message) = ToCodeAndMessage(ex, context);
        return message;
    }

    private static (string Code, string Message) ToCodeAndMessage(Exception ex, string context)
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

        // TODO the exception type and raw message reach the wire here, against the CLAUDE.md rule on tool errors
        return (ToolErrorCode.Exception, $"{context} failed unexpectedly ({ex.GetType().Name}). Data: {ex.Message}");
    }
}
