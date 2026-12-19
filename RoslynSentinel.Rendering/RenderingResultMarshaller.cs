using System.Reflection;
using System.Text.Json;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Rendering;

/// <summary>Wraps an <see cref="IToolResultMarshaller"/> and renders engine facts into the tool result.</summary>
public sealed class RenderingResultMarshaller : IToolResultMarshaller
{
    private readonly IToolResultMarshaller _inner;
    private readonly FactRenderDispatcher _dispatcher;
    private readonly ActiveToolSurface? _surface;
    private readonly ISolutionCandidateSource? _solutionCandidates;

    /// <summary>Creates the marshaller.</summary>
    /// <param name="inner">The marshaller that owns the wire form when no hints apply.</param>
    /// <param name="dispatcher">Routes the engine facts of the call to response hints.</param>
    /// <param name="surface">The active tool surface, or null when none is set.</param>
    /// <param name="solutionCandidates">Finds loadable solution files for the not-loaded hint, or null when there is no search.</param>
    public RenderingResultMarshaller(IToolResultMarshaller inner, FactRenderDispatcher dispatcher, ActiveToolSurface? surface, ISolutionCandidateSource? solutionCandidates = null)
    {
        _solutionCandidates = solutionCandidates;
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
        if (result is IErrorItemsEnvelope envelope && FactsOf(envelope) is { Count: > 0 } facts)
        {
            var context = new RenderContext(toolName, _surface is null ? _ => true : _surface.IsCallable, null, RoslynSentinel.Common.CallContext.ToolCallContext.Current?.Arguments,
                _solutionCandidates is { } source ? source.GetSolutionCandidates : null);
            var hints = _dispatcher.Render(facts, context);
            if (hints.Count > 0)
            {
                // Hints always go to `hints`; the error message is left as the error text.
                result = envelope.WithAddedHints(hints);
                FactRenderDispatcher.RecordGuidance(hints);
            }
        }

        return _inner.MarshalAsync(toolName, method, result, returnType, serializerOptions, cancellationToken);
    }

    // The envelope's own facts, then the fact of each OtherData entry on its success payload.
    private static IReadOnlyList<IEngineHint> FactsOf(IErrorItemsEnvelope envelope)
    {
        var own = (envelope as IHasFacts)?.Facts ?? [];
        if ((envelope.UntypedSuccessData as IOtherDataResult)?.OtherData is not { Count: > 0 } items)
        {
            return own;
        }

        return [.. own, .. items.Select(item => item.Fact).OfType<IEngineHint>()];
    }
}
