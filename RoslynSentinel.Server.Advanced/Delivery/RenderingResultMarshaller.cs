using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Server.Advanced.Delivery;

/// <summary>Wraps an <see cref="IToolResultMarshaller"/> and renders engine facts into the tool result.</summary>
public sealed class RenderingResultMarshaller : IToolResultMarshaller
{
    private readonly IToolResultMarshaller _inner;
    private readonly FactRenderDispatcher _dispatcher;
    private readonly ActiveToolSurface? _surface;
    private readonly ISolutionCandidateSource? _solutionCandidates;
    private readonly ILogger<RenderingResultMarshaller>? _logger;

    /// <summary>Creates the marshaller.</summary>
    /// <param name="inner">The marshaller that owns the wire form when no hints apply.</param>
    /// <param name="dispatcher">Routes the engine facts of the call to response hints.</param>
    /// <param name="surface">The active tool surface, or null when none is set.</param>
    /// <param name="solutionCandidates">Finds loadable solution files for the not-loaded hint, or null when there is no search.</param>
    /// <param name="logger">Server-side log for a note or row that could not be added, or null.</param>
    public RenderingResultMarshaller(IToolResultMarshaller inner, FactRenderDispatcher dispatcher, ActiveToolSurface? surface, ISolutionCandidateSource? solutionCandidates = null, ILogger<RenderingResultMarshaller>? logger = null)
    {
        _logger = logger;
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
            var context = new RenderContext(toolName, _surface is null ? _ => true : _surface.IsCallable, null, RoslynSentinel.Server.Advanced.Delivery.ToolCallContext.Current?.Arguments,
                _solutionCandidates is { } source ? source.GetSolutionCandidates : null);
            var hints = _dispatcher.Render(facts, context);
            if (hints.Count > 0)
            {
                // Hints always go to `hints`; the error message is left as the error text.
                result = envelope.WithAddedHints(hints);
                FactRenderDispatcher.RecordGuidance(hints);
            }
        }

        return _inner.MarshalAsync(toolName, method, WithRenderedCandidates(toolName, result), returnType, serializerOptions, cancellationToken);
    }

    // Candidate rows of a returned refusal get their calls; an automatic pick (ISelectionResult) gets its note and call hints. Never throws.
    private object? WithRenderedCandidates(string toolName, object? result)
    {
        try
        {
            if (result is not IErrorItemsEnvelope envelope)
            {
                return result;
            }

            if (envelope.IsError)
            {
                var call = ToolCallContext.Current;
                var name = call?.OperationName is { Length: > 0 } current ? current : toolName;
                return CandidateRowRendering.Fill(envelope.StructuredDetail, name, call?.Arguments) is { } rows ? envelope.WithStructuredDetail(rows) : result;
            }

            if (envelope.UntypedSuccessData is not ISelectionResult { Selection: { } selection })
            {
                return result;
            }

            if (CandidateCallRenderer.RenderSelectionNote(selection) is not { } note)
            {
                return result;
            }

            var noted = envelope.WithAddedErrorItems([note], _logger);
            var context = ToolCallContext.Current;
            var hints = CandidateCallRenderer.RenderSelectionHints(selection, context?.OperationName ?? toolName, context?.Arguments,
                _surface is null ? _ => true : _surface.IsCallable);
            if (hints.Count == 0 || noted is not IErrorItemsEnvelope withNote)
            {
                return noted;
            }

            FactRenderDispatcher.RecordGuidance(hints);
            return withNote.WithAddedHints(hints);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Rendering the candidates for tool {ToolName} failed; returning the result without them.", toolName);
            return result;
        }
    }

    // The envelope's own facts, then the fact of each OtherData entry on its success payload.
    // Shared with CallToolFailureHandler, so a thrown error that skips this marshaller renders the same facts.
    internal static IReadOnlyList<IEngineHint> FactsOf(IErrorItemsEnvelope envelope)
    {
        var own = (envelope as IHasFacts)?.Facts ?? [];
        if ((envelope.UntypedSuccessData as IOtherDataResult)?.OtherData is not { Count: > 0 } items)
        {
            return own;
        }

        return [.. own, .. items.Select(item => item.Fact).OfType<IEngineHint>()];
    }
}
