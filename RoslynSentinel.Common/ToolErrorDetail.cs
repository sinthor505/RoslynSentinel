using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Common;

/// <summary>
/// The wire shape of ambiguous-candidate structured detail lives here.
/// </summary>
public static class ToolErrorDetail
{
    /// <summary>
    /// Structured detail for an ambiguous-match failure: the candidates as objects, or null when there are none.
    /// Shared by every ambiguity mapping so the wire shape is defined in one place. Inside a tool call each row is
    /// rendered with its retry call for that tool; with no call context the rows are returned unchanged.
    /// </summary>
    public static IReadOnlyList<object>? ToStructuredDetail(IReadOnlyList<AmbiguousCandidate>? candidates)
    {
        if (candidates is not { Count: > 0 })
            return null;
        var context = ToolCallContext.Current;
        if (context?.ToolName is not { Length: > 0 } toolName)
            return candidates.Cast<object>().ToList();
        return candidates.Select(row => (object)Resolution.CandidateCallRenderer.RenderRow(row, toolName, context.Arguments)).ToList();
    }

    /// <summary>
    /// Render-less kernel of the exception-to-ResultError translation. Records the missing-target kind on the
    /// ambient call context, maps the exception to a code and message, and attaches StructuredDetail when present.
    /// The mapper in the Services layer adds hints on top of this kernel.
    /// </summary>
    /// <param name="ex">The caught exception.</param>
    /// <param name="context">Short label for a message that is not a family error: prefixed to cancelled, timed-out and unexpected-exception messages; a family error keeps its own message</param>
    public static ResultError ToResultError(Exception ex, string context)
    {
        // A finished error carried by ResultErrorException goes to the wire unchanged: no prefix, no detail rebuild.
        if (ex is ResultErrorException carried)
            return WithAttachedDetail(carried.Error, carried);
        // Error-policy side channel, text-neutral: records the missing-target kind on the ambient call context.
        if (ex is NotFoundException notFound)
            ToolCallContext.Current?.RecordMissingTarget(notFound.MissingTargetKind);
        var (code, message) = ToCodeAndMessage(ex, context);
        // The structured payload (ambiguous candidates, snippet failure detail, failed diff hunks) is
        // small and capped by the engine, far under the offload threshold, and ToResultError is
        // synchronous, so it is inlined rather than offloaded.
        var detail = (ex as IOperationError)?.StructuredDetail;
        if (ex is SentinelException { AttachedDetail.Count: > 0 } attached)
            detail = [.. (detail ?? Array.Empty<object>()), .. attached.AttachedDetail];
        // Detail is only what a family error declares for it: its text is already in Message, and for any other
        // exception Detail would put the unsanitised text back on the wire.
        var errorDetail = (ex as SentinelException)?.ErrorDataDetail;
        var facts = (ex as IHasFacts)?.Facts ?? [];
        return new ResultError(code, message, errorDetail, detail is { Count: > 0 } ? detail : null) { Facts = facts };
    }

    /// <summary>
    /// The carried <paramref name="error"/> with the rows attached to <paramref name="ex"/> appended after its own structured detail. Returns
    /// <paramref name="error"/> itself when nothing was attached. Shared by every mapper that returns a carried error.
    /// </summary>
    public static ResultError WithAttachedDetail(ResultError error, Exception ex) =>
        ex is SentinelException { AttachedDetail.Count: > 0 } attached
            ? error with { StructuredDetail = [.. (error.StructuredDetail ?? Array.Empty<object>()), .. attached.AttachedDetail] }
            : error;

    /// <summary>
    /// Message-only form of <see cref="ToResultError"/>, for callers that return a bare string.
    /// </summary>
    public static string ToErrorMessage(Exception ex, string context)
    {
        if (ex is ResultErrorException carried)
            return carried.Error.Message;
        var (_, message) = ToCodeAndMessage(ex, context);
        return message;
    }

    private static (string Code, string Message) ToCodeAndMessage(Exception ex, string context)
    {
        if (ex is SentinelException toolEx)
        {
            return (toolEx.ErrorCode, toolEx.Message);
        }

        // Text of any other exception is not written for callers: only its sanitised first line goes out.
        var cause = WorkspaceReloadCause.Sanitize(ex.Message);

        if (ex is OperationCanceledException)
        {
            return (FailureCode.Cancelled, $"{context} was cancelled before it finished. Data: {cause}");
        }

        if (ex is TimeoutException)
        {
            return (FailureCode.TimedOut, $"{context} timed out before it finished. Data: {cause}");
        }

        return (FailureCode.Exception, $"{context} failed unexpectedly ({ex.GetType().Name}). Data: {cause}");
    }
}
