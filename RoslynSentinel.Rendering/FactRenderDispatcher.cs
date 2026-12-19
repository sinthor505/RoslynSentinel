using System.Collections.Frozen;
using System.Linq;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Rendering;

/// <summary>Maps engine facts to response hints through the registered <see cref="IFactRenderer"/> instances.</summary>
public sealed class FactRenderDispatcher
{
    private static readonly IReadOnlyList<ResponseHint> NoHints = Array.Empty<ResponseHint>();

    private readonly FrozenDictionary<Type, IFactRenderer> _renderersByFactType;
    private readonly IHintGapRecorder? _recorder;

    /// <summary>Creates a dispatcher over the given fact renderers.</summary>
    /// <param name="renderers">The renderers to route facts to, one or more per fact type.</param>
    /// <param name="recorder">Receives a hint gap for each rendered fact that produced no hints; null records nothing.</param>
    public FactRenderDispatcher(IEnumerable<IFactRenderer> renderers, IHintGapRecorder? recorder = null)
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
        _recorder = recorder;
    }

    /// <summary>Renders the facts for one call into response hints.</summary>
    /// <param name="facts">The engine facts produced by the call.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <returns>The hints produced by the matching renderers; fallback facts contribute only when no other fact produced a hint.</returns>
    public IReadOnlyList<ResponseHint> Render(IReadOnlyList<IEngineHint> facts, RenderContext context)
    {
        if (facts.Count == 0)
        {
            return NoHints;
        }

        var hints = new List<ResponseHint>(facts.Count);
        var fallbacks = new List<IEngineHint>();
        foreach (var fact in facts)
        {
            if (fact is IFallbackHint { IsFallback: true })
            {
                fallbacks.Add(fact);
            }
            else
            {
                RenderInto(fact, context, hints);
            }
        }

        if (hints.Count == 0)
        {
            foreach (var fact in fallbacks)
            {
                RenderInto(fact, context, hints);
            }
        }

        return WithoutRepeats(hints);
    }

    // Two facts can name the same next step (a service's fact and the boundary's own for one miss); only the first hint is kept.
    private static IReadOnlyList<ResponseHint> WithoutRepeats(List<ResponseHint> hints)
    {
        var kept = new List<ResponseHint>(hints.Count);
        foreach (var hint in hints)
        {
            if (!kept.Any(earlier => IsRepeat(earlier, hint)))
            {
                kept.Add(hint);
            }
        }

        return kept;
    }

    // A call is the same by kind, tool and arguments; a hint without a tool carries its whole advice in the text.
    private static bool IsRepeat(ResponseHint first, ResponseHint second)
    {
        if (first.Kind != second.Kind || first.Tool != second.Tool || (first.Tool is null && first.Text != second.Text))
        {
            return false;
        }

        if (first.Arguments is null || second.Arguments is null)
        {
            return first.Arguments is null && second.Arguments is null;
        }

        return first.Arguments.Count == second.Arguments.Count
            && first.Arguments.All(pair => second.Arguments.TryGetValue(pair.Key, out var value) && value == pair.Value);
    }

    /// <summary>Records the tool and operation of each hint for the tool-guidance collector.</summary>
    /// <param name="hints">The hints to record.</param>
    public static void RecordGuidance(IReadOnlyList<ResponseHint> hints)
    {
        foreach (var hint in hints)
        {
            var operation = ToolCallHint.OperationArgumentNames
                .Select(name => hint.Arguments?.GetValueOrDefault(name))
                .FirstInOrderOrDefault(value => !string.IsNullOrWhiteSpace(value));
            ToolGuidanceCollector.Record(hint.Tool, operation);
        }
    }

    /// <summary>Renders one fact into the hint list and records a gap when its renderer produced no hints.</summary>
    private void RenderInto(IEngineHint fact, RenderContext context, List<ResponseHint> hints)
    {
        if (!_renderersByFactType.TryGetValue(fact.GetType(), out var renderer))
        {
            return;
        }

        var result = renderer.Render(fact, context);
        hints.AddRange(result);
        if (_recorder is not null && result.Count == 0)
        {
            RecordGap(renderer, fact, context);
        }
    }

    private void RecordGap(IFactRenderer renderer, IEngineHint fact, RenderContext context)
    {
        var probe = ProbeZeroHintFact(renderer, fact, context);
        _recorder!.Record(fact.GetType().Name, FactKeys.KeyOf(fact), probe.Kind, probe.Tools, probe.Reason);
    }

    /// <summary>Classifies a fact that rendered no hints on the active surface.</summary>
    /// <param name="renderer">The renderer that produced no hints.</param>
    /// <param name="fact">The fact that was rendered.</param>
    /// <param name="active">The active render context.</param>
    /// <returns>A surface gap naming the non-callable tools when the full surface renders a hint; otherwise a missing hint.</returns>
    internal static GapProbe ProbeZeroHintFact(IFactRenderer renderer, IEngineHint fact, RenderContext active)
    {
        var wanted = new List<string>();
        string? pending = null;
        string? fullPending = null;
        IReadOnlyList<ResponseHint> full;
        try
        {
            renderer.Render(fact, active with
            {
                IsCallable = name =>
                {
                    var ok = active.IsCallable(name);
                    if (!ok && !wanted.Contains(name))
                    {
                        wanted.Add(name);
                    }

                    return ok;
                },
                OnPending = reason => pending ??= reason,
            });
            full = renderer.Render(fact, active with { IsCallable = _ => true, OnPending = reason => fullPending ??= reason });
        }
        catch (Exception ex)
        {
            return new GapProbe(HintGapKind.MissingHint, Array.Empty<string>(), $"render failed: {ex.GetType().Name}");
        }

        if (full.Count > 0)
        {
            return new GapProbe(HintGapKind.SurfaceGap, wanted, null);
        }

        return new GapProbe(HintGapKind.MissingHint, Array.Empty<string>(), fullPending ?? pending);
    }

    /// <summary>The probe outcome for a fact that rendered no hints.</summary>
    internal sealed record GapProbe(HintGapKind Kind, IReadOnlyList<string> Tools, string? Reason);
}
