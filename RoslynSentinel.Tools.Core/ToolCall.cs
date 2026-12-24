using Microsoft.Extensions.Logging;

using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tools.Core;

/// <summary>
/// Runs a tool body and folds its outcome into a <see cref="SentinelCallToolResult{T}"/>.
/// </summary>
public static class ToolCall
{
    /// <summary>
    /// Runs <paramref name="call"/> and returns its value as a success result. A
    /// <see cref="RoslynSentinel.Common.ErrorVocabulary.ResultErrorException"/> carries a finished error and is
    /// returned as-is without logging. Any other exception (cancellation is rethrown) is logged by <see cref="LogFailure"/> and returned as a
    /// failure mapped by <see cref="ToolErrorMapper"/>. A payload that is a result envelope fails as an exception.
    /// </summary>
    public static async Task<SentinelCallToolResult<T>> RunAsync<T>(string toolName, ILogger logger, Func<Task<T>> call)
    {
        try
        {
            return Succeed(await call());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.ResultErrorException ex)
        {
            return SentinelCallToolResult<T>.Fail(ex.Error);
        }
        catch (Exception ex)
        {
            LogFailure(logger, toolName, ex);
            return SentinelCallToolResult<T>.Fail(ToolErrorMapper.ToResultError(ex, ErrorLabel(toolName)), ex);
        }
    }

    /// <summary>
    /// Synchronous form of <see cref="RunAsync{T}"/>: runs <paramref name="call"/> and folds its outcome the same way.
    /// </summary>
    public static SentinelCallToolResult<T> Run<T>(string toolName, ILogger logger, Func<T> call)
    {
        try
        {
            return Succeed(call());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.ResultErrorException ex)
        {
            return SentinelCallToolResult<T>.Fail(ex.Error);
        }
        catch (Exception ex)
        {
            LogFailure(logger, toolName, ex);
            return SentinelCallToolResult<T>.Fail(ToolErrorMapper.ToResultError(ex, ErrorLabel(toolName)), ex);
        }
    }

    /// <summary>
    /// For a body that builds its own envelope because it sets the page cursor flags (GetLargeResult): the envelope is
    /// returned unchanged, and a thrown error is folded as in <see cref="RunAsync{T}"/>.
    /// </summary>
    public static async Task<SentinelCallToolResult<T>> RunPagedAsync<T>(string toolName, ILogger logger, Func<Task<SentinelCallToolResult<T>>> call)
    {
        try
        {
            return await call();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (RoslynSentinel.Common.ErrorVocabulary.ResultErrorException ex)
        {
            return SentinelCallToolResult<T>.Fail(ex.Error);
        }
        catch (Exception ex)
        {
            LogFailure(logger, toolName, ex);
            return SentinelCallToolResult<T>.Fail(ToolErrorMapper.ToResultError(ex, ErrorLabel(toolName)), ex);
        }
    }

    /// <summary>
    /// Wraps a successful value. A payload that is itself a result envelope throws (the caller must return the
    /// payload instead). Advice from an <see cref="RoslynSentinel.Common.EngineHints.IHasResponseHints"/> payload is
    /// lifted onto the envelope's <c>Hints</c>, kept apart from the payload.
    /// </summary>
    private static SentinelCallToolResult<T> Succeed<T>(T value)
    {
        if (value is IErrorItemsEnvelope)
        {
            throw new InvalidOperationException("The call returned a result envelope; return the payload instead.");
        }

        var result = SentinelCallToolResult<T>.Ok(value);
        if (value is RoslynSentinel.Common.EngineHints.IHasResponseHints { ResponseHints: { Count: > 0 } hints })
        {
            return result with { Hints = hints };
        }

        return result;
    }

    // Search runs other services under their own labels (FindReferences, LocateSymbol); the caller only knows the tool it
    // called, so an error of a Search call is prefixed "Search". "Search (mode: text)" already says so.
    private static string ErrorLabel(string toolName) =>
        RoslynSentinel.Common.CallContext.OperationContext.Current?.OperationName == "Search" && !toolName.StartsWith("Search", StringComparison.Ordinal)
            ? "Search"
            : toolName;

    /// <summary>
    /// Logs an exception that escaped a tool body. An expected failure of the <see cref="RoslynSentinel.Common.ErrorVocabulary.SentinelException"/>
    /// family is logged at Information; anything else at Error. Both carry the exception and the throwing assembly name.
    /// </summary>
    public static void LogFailure(ILogger logger, string toolName, Exception exception)
    {
        var level = exception is RoslynSentinel.Common.ErrorVocabulary.SentinelException ? LogLevel.Information : LogLevel.Error;
        logger.Log(level, exception, "{Tool} failed in {Source}", toolName, exception.Source);
    }
}
