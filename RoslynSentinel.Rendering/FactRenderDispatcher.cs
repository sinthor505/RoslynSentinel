using System.Collections.Frozen;
using System.Linq;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Rendering;

/// <summary>Maps engine facts to response hints through the registered <see cref="IFactRenderer"/> instances.</summary>
public sealed class FactRenderDispatcher
{
    private static readonly IReadOnlyList<ResponseHint> NoHints = Array.Empty<ResponseHint>();

    private readonly FrozenDictionary<Type, IFactRenderer> _renderersByFactType;

    /// <summary>Creates a dispatcher over the given fact renderers.</summary>
    /// <param name="renderers">The renderers to route facts to, one or more per fact type.</param>
    public FactRenderDispatcher(IEnumerable<IFactRenderer> renderers)
    {
        var byFactType = new Dictionary<Type, IFactRenderer>();
        foreach (var renderer in renderers)
        {
            if (byFactType.TryGetValue(renderer.FactType, out var existing))
            {
                throw new InvalidOperationException(
                    $"Two fact renderers handle fact type {renderer.FactType.FullName}: {existing.GetType().FullName} and {renderer.GetType().FullName}. Each fact type needs exactly one renderer.");
            }

            byFactType.Add(renderer.FactType, renderer);
        }

        _renderersByFactType = byFactType.ToFrozenDictionary();
    }

    /// <summary>Renders the facts for one call into response hints.</summary>
    /// <param name="facts">The engine facts produced by the call.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <returns>The hints produced by the matching renderers, in fact order.</returns>
    public IReadOnlyList<ResponseHint> Render(IReadOnlyList<IEngineHint> facts, RenderContext context)
    {
        if (facts.Count == 0)
        {
            return NoHints;
        }

        var hints = new List<ResponseHint>(facts.Count);
        foreach (var fact in facts)
        {
            if (!_renderersByFactType.TryGetValue(fact.GetType(), out var renderer))
            {
                continue;
            }

            var hint = renderer.Render(fact, context);
            if (hint is not null)
            {
                hints.Add(hint);
            }
        }

        return hints;
    }

    /// <summary>Appends the hint sentences to a tool message.</summary>
    /// <param name="message">The tool's base message.</param>
    /// <param name="hints">The hints whose sentences are appended.</param>
    /// <returns>The message with the hint sentences appended.</returns>
    public static string AppendSentences(string message, IReadOnlyList<ResponseHint> hints)
    {
        if (hints.Count == 0)
        {
            return message;
        }

        var joined = string.Join(" ", hints.Select(CallBuilder.Format));
        return string.IsNullOrEmpty(message) ? joined : message + " " + joined;
    }
}
