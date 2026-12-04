using RoslynSentinel.Common;

namespace RoslynSentinel.Services.Core;

/// <summary>Builds the tool envelope from an engine result, folding an error through the caller's rule. Hints are rendered above, from the envelope's facts.</summary>
public static class ToolResultBuilder
{
    // Intentional deviation from the proposal's D-Q123 type name: no ErrorFold type is created; the error rule returns the
    // existing ResultError (same (code, message) shape that ToToolResult.ToError builds today).

    /// <summary>
    /// Wraps <paramref name="result"/> in a success envelope (<c>IsError = false</c>), or in an
    /// error envelope when <paramref name="error"/> returns a <see cref="ResultError"/>.
    /// </summary>
    public static SentinelCallToolResult<object> Build<T>(T result, Func<T, ResultError?> error) where T : class
    {
        var resultError = error(result);
        return resultError is null
            ? new SentinelCallToolResult<object> { IsError = false, SuccessData = result }
            : new SentinelCallToolResult<object> { IsError = true, ErrorData = resultError };
    }
}
