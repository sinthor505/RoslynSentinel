using System.Text.Json;

namespace RoslynSentinel.Common.Telemetry;

/// <summary>
/// Reads the error code from a tool response body: <c>errorData.errorCode</c> (the shape ToolErrorMapper writes),
/// else a top-level <c>errorCode</c>. Telemetry and the transcript reader share this one rule.
/// </summary>
public static class ResponseErrorCode
{
    /// <summary>
    /// Returns the error code in a response body, or null when the body is not a JSON object or carries no
    /// non-blank string code in either place.
    /// </summary>
    public static string? Read(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (body.TryGetProperty("errorData", out var errorData)
            && errorData.ValueKind == JsonValueKind.Object
            && errorData.TryGetProperty("errorCode", out var nested)
            && nested.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(nested.GetString()))
        {
            return nested.GetString()!;
        }

        if (body.TryGetProperty("errorCode", out var top)
            && top.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(top.GetString()))
        {
            return top.GetString()!;
        }

        return null;
    }
}
