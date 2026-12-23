using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Support.Basic;

/// <summary>
/// Lets tests call a service that returns either a result envelope or a bare payload, and get a
/// <see cref="SentinelCallToolResult{T}"/> back either way. An envelope is returned as is; a payload is folded
/// through <see cref="ToolCall"/> the same way a tool body is.
/// </summary>
public static class TestCall
{
    /// <summary>Async call that already returns an envelope: returned as is.</summary>
    public static Task<SentinelCallToolResult<T>> Run<T>(Func<Task<SentinelCallToolResult<T>>> call) => call();

    /// <summary>Sync call that already returns an envelope: returned as is.</summary>
    public static SentinelCallToolResult<T> Run<T>(Func<SentinelCallToolResult<T>> call) => call();

    /// <summary>Async call that returns a payload: wrapped as a success result by <see cref="ToolCall"/>.</summary>
    public static Task<SentinelCallToolResult<T>> Run<T>(Func<Task<T>> call) =>
        ToolCall.RunAsync("test", NullLogger.Instance, call);

    /// <summary>Sync call that returns a payload: wrapped as a success result by <see cref="ToolCall"/>.</summary>
    public static SentinelCallToolResult<T> Run<T>(Func<T> call) =>
        ToolCall.Run("test", NullLogger.Instance, call);
}
