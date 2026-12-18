using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;

namespace RoslynSentinel.Server.Advanced;

/// <summary>The one exception-to-<see cref="ResultError"/> mapping of the server.</summary>
public static class ToolFailureMapping
{
    /// <summary>Returns the error for <paramref name="exception"/>, thrown by the tool <paramref name="toolName"/>.</summary>
    public static ResultError Map(Exception exception, string toolName, ILogger? logger)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }
}
