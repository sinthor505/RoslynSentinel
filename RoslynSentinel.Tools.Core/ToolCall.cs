using Microsoft.Extensions.Logging;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Tools.Core;

/// <summary>
/// Runs a tool body and folds its outcome into a <see cref="SentinelCallToolResult{T}"/>.
/// </summary>
public static class ToolCall
{
    /// <summary>
    /// Runs <paramref name="call"/> and returns its value as a success result. A thrown exception
    /// (other than cancellation, which is rethrown) is logged and returned as a failure mapped by
    /// <see cref="ToolErrorMapper"/>.
    /// </summary>
    public static async Task<SentinelCallToolResult<T>> RunAsync<T>(string toolName, ILogger logger, Func<Task<T>> call)
    {
        try
        {
            return SentinelCallToolResult<T>.Ok(await call());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "{Tool} failed", toolName);
            return SentinelCallToolResult<T>.Fail(ToolErrorMapper.ToResultError(ex, toolName));
        }
    }
}
