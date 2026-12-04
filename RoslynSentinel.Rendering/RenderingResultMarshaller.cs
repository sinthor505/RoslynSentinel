using System.Reflection;
using System.Text.Json;
using RoslynSentinel.Common;

namespace RoslynSentinel.Rendering;

/// <summary>Wraps an <see cref="IToolResultMarshaller"/> and renders engine facts into the tool result.</summary>
public sealed class RenderingResultMarshaller : IToolResultMarshaller
{
    /// <summary>Creates the marshaller.</summary>
    /// <param name="inner">The marshaller that owns the wire form when no hints apply.</param>
    /// <param name="dispatcher">Routes the engine facts of the call to response hints.</param>
    /// <param name="surface">The active tool surface, or null when none is set.</param>
    public RenderingResultMarshaller(IToolResultMarshaller inner, FactRenderDispatcher dispatcher, ActiveToolSurface? surface) => throw new NotImplementedException(); // TODO implement (Step 5b)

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
        CancellationToken cancellationToken) => throw new NotImplementedException(); // TODO implement (Step 5b)
}
