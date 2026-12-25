using RoslynSentinel.Common;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Services.Core;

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
    /// <param name="context">Short label for a message that is not a family error: prefixed to cancelled, timed-out and unexpected-exception messages; a family error keeps its own message</param>
    // The ISolutionProvider parameter is kept for call-site compatibility.
    public static ResultError ToResultError(Exception ex, ISolutionProvider workspaceManager, string context)
        => ToResultError(ex, context);

    /// <summary>
    /// Maps a caught exception to a <see cref="ResultError"/>. The context label prefixes only cancelled, timed-out and unexpected-exception messages; a family error keeps its own message.
    /// </summary>
    /// <param name="ex">The caught exception.</param>
    /// <param name="context">Short label for a message that is not a family error: prefixed to cancelled, timed-out and unexpected-exception messages; a family error keeps its own message</param>
    public static ResultError ToResultError(Exception ex, string context)
    {
        // No sentence is rendered here: the facts travel on ResultError.Facts and the server's render points append it.
        // A carried ResultError is already final: return it so the Facts and Trace below do not overwrite it.
        if (ex is ResultErrorException carried)
            return ToolErrorDetail.WithAttachedDetail(carried.Error, carried);
        var result = ToolErrorDetail.ToResultError(ex, context);
        var trace = ex switch
        {
            AmbiguousTargetException ambiguous => ambiguous.Trace,
            NotFoundException notFound => notFound.Trace,
            _ => null,
        };
        var facts = ex is RoslynSentinel.Common.EngineHints.IHasFacts h ? h.Facts : [];
        // The fallback fact travels with the facts so both render sites see it; interim until Phase 5.4.
        if (ex is NotFoundException { MissingTargetKind: { } kind } nf)
            facts = [.. facts, RoslynSentinel.Engines.Core.NotFound.TargetNotFoundHint.From(kind, nf.MissingTargetName)];
        return result with { Facts = facts, Trace = trace };
    }

    /// <summary>
    /// Same mapping as <see cref="ToResultError(Exception, ISolutionProvider, string)"/>, for the handful of tool methods that return a
    /// bare <see cref="string"/> instead of a <c>SentinelCallToolResult{T}</c> (e.g. <c>Produces(DataTag.ResultOnly)</c>
    /// methods in <c>GenerationTools</c>) and so have nowhere to put a structured <see cref="ResultError"/>.
    /// </summary>
    public static string ToErrorMessage(Exception ex, ISolutionProvider workspaceManager, string context)
    {
        // TODO: the facts of ex are dropped on the bare-string route (no fact producer reaches it today); Phase 5 owns per-item facts.
        return ToolErrorDetail.ToErrorMessage(ex, context);
    }
}
