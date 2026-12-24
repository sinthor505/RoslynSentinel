using System.Diagnostics;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Server.Advanced;

/// <summary>The one exception-to-<see cref="ResultError"/> mapping of the server.</summary>
public static class ToolFailureMapping
{
    /// <summary>
    /// Returns the error for <paramref name="exception"/>, thrown by the tool <paramref name="toolName"/>. A
    /// <see cref="ResultErrorException"/> returns its carried error unchanged and a <see cref="JsonException"/> is an
    /// InvalidArgument; any other exception is logged and mapped by <see cref="ToolErrorMapper"/>. A logging failure never
    /// replaces the error.
    /// </summary>
    public static ResultError Map(Exception exception, string toolName, ILogger? logger)
    {
        if (exception is ResultErrorException carried)
        {
            return carried.Error;
        }

        // Argument-binding failures (SDK converter, e.g. ToolCallReason) are caller mistakes, so they are
        // InvalidArgument here, not in the shared ToolErrorMapper.ToCodeAndMessage (tool-internal catch blocks
        // use that, and an internal JSON parse failure is a real fault). A JsonException thrown inside a tool
        // body also lands here; accepted as rare.
        if (exception is JsonException)
        {
            return new ResultError(FailureCode.InvalidArgument, $"{toolName}: invalid arguments - {WorkspaceReloadCause.Sanitize(exception.Message)} Fix the argument and call again.");
        }

        try
        {
            if (logger is not null)
            {
                ToolCall.LogFailure(logger, toolName, exception);
            }
        }
        catch (Exception logFailure)
        {
            Debug.WriteLine($"Failure logging failed for {toolName}: {logFailure}");
        }

        return ToolErrorMapper.ToResultError(exception, toolName);
    }
}
