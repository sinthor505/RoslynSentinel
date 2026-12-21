
namespace RoslynSentinel.Tools.Core.CallGuards;

/// <summary>
/// Marks a tool method as allowed during an unrecoverable breaker trip.
/// Absence of this attribute defaults to Blocked (safe allow-list model: a forgotten tool is refused,
/// not accidentally enabled). The unrecoverable breaker enforces session-fatal drift safety during
/// recovery by restricting tools to a small whitelist of read-only inspection and abort operations.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class UnrecoverableBreakerAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the UnrecoverableBreakerAttribute.
    /// </summary>
    public UnrecoverableBreakerAttribute(UnrecoverableBreakerAccess access)
    {
        Access = access;
    }

    /// <summary>
    /// Access level for this tool method during an unrecoverable breaker trip.
    /// </summary>
    public UnrecoverableBreakerAccess Access { get; }
}
