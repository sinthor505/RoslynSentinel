using RoslynSentinel.Common.CallContext;

namespace RoslynSentinel.Tests.Support.Basic;

/// <summary>
/// Sets an <see cref="OperationContext"/> for the duration of a test scope and restores the value that
/// <see cref="OperationContext.Current"/> had when the scope began. Nested scopes unwind in order.
/// Dispose the scope in the same async flow that began it, because the context lives in an AsyncLocal slot.
/// </summary>
public sealed class OperationContextScope : IDisposable
{
    // TODO: existing tests may adopt OperationContextScope instead of try/finally Set(null)
    private readonly OperationContext? _previous;
    private bool _disposed;

    private OperationContextScope(OperationContext context, OperationContext? previous)
    {
        Context = context;
        _previous = previous;
        OperationContext.Set(context);
    }

    /// <summary>Builds a plain <see cref="OperationContext"/> and sets it as the current one.</summary>
    public static OperationContextScope Begin(
        string? agentId = null,
        string? agentType = null,
        string operationName = "ReadFile",
        string? reason = null,
        long startSeq = 0) =>
        Begin(new OperationContext(agentId, agentType, operationName, reason, startSeq));

    /// <summary>Sets the given context (any derived type, for example <see cref="ToolCallContext"/>) as the current one.</summary>
    public static OperationContextScope Begin(OperationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new OperationContextScope(context, OperationContext.Current);
    }

    /// <summary>The context this scope set.</summary>
    public OperationContext Context { get; }

    /// <summary>Restores the context that was current when the scope began.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        OperationContext.Set(_previous);
    }
}
