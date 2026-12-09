using System.Reflection;
using System.Text.Json;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Rendering;

/// <summary>Wraps an <see cref="IToolResultMarshaller"/> and renders engine facts into the tool result.</summary>
public sealed class RenderingResultMarshaller : IToolResultMarshaller
{
    private readonly IToolResultMarshaller _inner;
    private readonly FactRenderDispatcher _dispatcher;
    private readonly ActiveToolSurface? _surface;

    /// <summary>Creates the marshaller.</summary>
    /// <param name="inner">The marshaller that owns the wire form when no hints apply.</param>
    /// <param name="dispatcher">Routes the engine facts of the call to response hints.</param>
    /// <param name="surface">The active tool surface, or null when none is set.</param>
    public RenderingResultMarshaller(IToolResultMarshaller inner, FactRenderDispatcher dispatcher, ActiveToolSurface? surface)
    {
        _inner = inner;
        _dispatcher = dispatcher;
        _surface = surface;
    }

    /// <summary>Returns the object the SDK should turn into the call's content, with engine-fact hints rendered.</summary>
    /// <param name="toolName">Wire name of the tool.</param>
    /// <param name="method">The tool method that produced <paramref name="result"/>.</param>
    /// <param name="result">The awaited value the method returned (null for void or <c>Task</c>).</param>
    /// <param name="returnType">The method's declared <c>T</c> (null for void or <c>Task</c>).</param>
    /// <param name="serializerOptions">The tool's wire serializer options.</param>
    /// <param name="cancellationToken">The call's cancellation token.</param>
    public ValueTask<object?> MarshalAsync(
        string toolName,
        MethodInfo method,
        object? result,
        Type? returnType,
        JsonSerializerOptions serializerOptions,
        CancellationToken cancellationToken)
    {
        if (result is IErrorItemsEnvelope envelope && result is IHasFacts { Facts.Count: > 0 } hasFacts)
        {
            var context = new RenderContext(toolName, _surface is null ? _ => true : _surface.IsCallable);
            var hints = _dispatcher.Render(hasFacts.Facts, context);
            if (hints.Count > 0)
            {
                // A failure reported by the payload alone has no error message to extend, so its hints go to `hints`.
                if (envelope.IsError && envelope.HasErrorData)
                {
                    result = envelope.WithErrorMessageRewritten(m => FactRenderDispatcher.AppendSentences(m, hints));
                }
                else
                {
                    result = envelope.WithAddedHints(hints);
                    foreach (var hint in hints)
                    {
                        ToolGuidanceCollector.Record(hint.Tool, hint.Arguments?.GetValueOrDefault("operation") ?? hint.Arguments?.GetValueOrDefault("action"));
                    }
                }
            }
        }

        return _inner.MarshalAsync(toolName, method, result, returnType, serializerOptions, cancellationToken);
    }
}
