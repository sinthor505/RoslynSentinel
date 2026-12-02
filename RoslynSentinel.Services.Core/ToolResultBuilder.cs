using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Core;

/// <summary>Builds the tool envelope from an engine result: applies hints, then folds an error through the caller's rule.</summary>
public static class ToolResultBuilder
{
    // Intentional deviation from the proposal's D-Q123 type name: no ErrorFold type is created; the error rule returns the
    // existing ResultError (same (code, message) shape that ToToolResult.ToError builds today).

    /// <summary>
    /// Wraps <paramref name="result"/> in a success envelope (<c>IsError = false</c>) after applying its engine hints, or in an
    /// error envelope when <paramref name="error"/> returns a <see cref="ResultError"/>.
    /// </summary>
    public static SentinelCallToolResult<object> Build<T>(T result, Func<T, ResultError?> error) where T : class
    {
        if (result is IHasEngineHints { EngineHints.Count: > 0 })
        {
            var applyHints = HintDiscovery.GetApplierInvoker(result.GetType());
            if (applyHints is null)
            {
                HintRenderingGuard.Warn?.Invoke($"{result.GetType().Name} carries engine hints but no IResultHintApplier is registered for it; the hints are not rendered.");
            }
            else
            {
                result = (T)applyHints(result);
            }
        }

        var resultError = error(result);
        return resultError is null
            ? new SentinelCallToolResult<object> { IsError = false, SuccessData = result }
            : new SentinelCallToolResult<object> { IsError = true, ErrorData = resultError };
    }
}
