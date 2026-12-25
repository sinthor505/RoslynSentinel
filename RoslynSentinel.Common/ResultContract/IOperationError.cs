using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Common.ResultContract;

/// <summary>
/// The exception-side counterpart of <see cref="IOperationSuccess"/>: a failure carried by an exception. Implemented by
/// SentinelException and by the wire ResultError.
/// </summary>
public interface IOperationError : IHasFacts
{
    /// <summary>The stable error code naming the failure cause.</summary>
    string ErrorCode
    {
        get;
    }

    /// <summary>Human-readable explanation of the failure.</summary>
    string Message
    {
        get;
    }

    /// <summary>The cause category, as a <see cref="ResultStatus"/>.</summary>
    ResultStatus Category
    {
        get;
    }

    /// <summary>Wire-safe payload for the tool layer; null when there is none.</summary>
    System.Collections.Generic.IReadOnlyList<object>? StructuredDetail
    {
        get;
    }

    /// <summary>Typed facts a layer above turns into hints; empty unless the implementer declares its own.</summary>
    IReadOnlyList<IEngineHint> IHasFacts.Facts => [];
}
