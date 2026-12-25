using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.ResultContract;

/// <summary>
/// The outcome every operation result exposes, so a result can be inspected, branched on and passed upward
/// without re-parsing it or translating between per-layer vocabularies. <see cref="IsError"/> is derived from
/// <see cref="Status"/> and is the same flag as the MCP protocol's <c>CallToolResult.isError</c>; there is
/// deliberately no <c>IsSuccess</c>.
/// </summary>
/// <remarks>
/// Error message and structured detail are not on this interface: they live on the exception that was
/// thrown (<see cref="IOperationError"/>) and on the wire <see cref="ResultError"/>. After an engine call, a failure
/// means an exception was thrown; a returned result describes an operation that ran. A wrapper or a type with no
/// status of its own may store its flag by implementing <see cref="IsError"/> itself, which overrides the default.
/// A result that can report failure declares its own <see cref="Code"/>, which the tool envelope puts on the wire.
/// A type moves to <see cref="IOperationSuccess"/> once none of its producers returns a failure.
/// </remarks>
[Obsolete("Use IOperationSuccess")]
public interface IOperationResult : IHasFacts
{
    /// <summary>The canonical outcome.</summary>
    ResultStatus Status
    {
        get;
    }

    /// <summary>True when the operation did not succeed. Derived from <see cref="Status"/>; matches the MCP <c>isError</c> flag.</summary>
    bool IsError => Status.IsErrorStatus();

    /// <summary>The error code of a failure, or null when the implementer names none.</summary>
    string? Code => null;

    /// <summary>Typed facts a layer above turns into hints; empty unless the implementer declares its own.</summary>
    IReadOnlyList<IEngineHint> IHasFacts.Facts => [];
}
