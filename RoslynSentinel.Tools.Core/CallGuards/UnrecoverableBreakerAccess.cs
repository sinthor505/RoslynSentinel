namespace RoslynSentinel.Tools.Core.CallGuards;

/// <summary>
/// Access level for a tool method during an unrecoverable breaker trip.
/// </summary>
public enum UnrecoverableBreakerAccess
{
    /// <summary>
    /// Tool is blocked during an unrecoverable breaker trip (default if attribute absent).
    /// </summary>
    Blocked,

    /// <summary>
    /// Tool is allowed during an unrecoverable breaker trip.
    /// </summary>
    Allowed
}
