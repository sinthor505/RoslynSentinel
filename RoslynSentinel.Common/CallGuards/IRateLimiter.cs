namespace RoslynSentinel.Common.CallGuards;

/// <summary>Per-tool call-rate limiting.</summary>
public interface IRateLimiter
{
    /// <summary>Returns a rate-limit rejection message if operationName has exceeded defaultLimit, otherwise null.</summary>
    string? CheckRateLimit(string operationName, int defaultLimit);
}
