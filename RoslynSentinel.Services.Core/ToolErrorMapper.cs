using RoslynSentinel.Common;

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
    /// <param name="context">Short label prefixed to the message (e.g. "ApplyDiff diff apply for 'Foo.cs'").</param>
    // The ISolutionProvider parameter is kept for call-site compatibility.
    public static ResultError ToResultError(Exception ex, ISolutionProvider workspaceManager, string context)
    {
        var result = ToolErrorDetail.ToResultError(ex, context);
        return result with { Message = AppendHints(ex, result.Message), Facts = ex is RoslynSentinel.Common.EngineHints.IHasFacts h ? h.Facts : [] };
    }

    /// <summary>
    /// Same mapping as <see cref="ToResultError"/>, for the handful of tool methods that return a
    /// bare <see cref="string"/> instead of a <see cref="SentinelCallToolResult{T}"/> (e.g. <c>Produces(DataTag.ResultOnly)</c>
    /// methods in <c>GenerationTools</c>) and so have nowhere to put a structured <see cref="ResultError"/>.
    /// </summary>
    public static string ToErrorMessage(Exception ex, ISolutionProvider workspaceManager, string context)
    {
        return AppendHints(ex, ToolErrorDetail.ToErrorMessage(ex, context));
    }

    // Append-only: without facts no hint discovery runs and the message is returned unchanged.
    private static string AppendHints(Exception ex, string message)
    {
        if (ex is not ToolException { Facts.Count: > 0 } toolEx)
        {
            return message;
        }

        var sentences = HintDiscovery.RenderHints(toolEx.Facts);
        return sentences.Count > 0 ? message + " " + string.Join(" ", sentences) : message;
    }
}
