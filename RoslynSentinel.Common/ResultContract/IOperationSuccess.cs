using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Common.ResultContract;

/// <summary>
/// The root of every operation result. A returned result means the operation succeeded; a failure throws an exception that
/// implements <see cref="IOperationError"/>, its counterpart. So a result has no status, error flag or error code.
/// </summary>
public interface IOperationSuccess : IHasFacts
{
    /// <summary>Typed facts a layer above turns into hints; empty unless the implementer declares its own.</summary>
    IReadOnlyList<IEngineHint> IHasFacts.Facts => [];
}
