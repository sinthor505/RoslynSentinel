using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Rendering;

/// <summary>Collects hint gaps recorded during calls and the gaps predicted at startup; thread-safe.</summary>
/// <param name="logger">Receives a log line the first time each gap is recorded; optional.</param>
public sealed class HintGapRecorder(ILogger<HintGapRecorder>? logger = null) : IHintGapRecorder
{
    private readonly object _lock = new();
    private readonly Dictionary<(string, string, HintGapKind), HintGap> _observed = new();
    private List<HintGap> _predicted = new();

    /// <inheritdoc />
    public void Record(string factType, string key, HintGapKind kind, IReadOnlyList<string> tools, string? reason)
    {
        bool first;
        lock (_lock)
        {
            var id = (factType, key, kind);
            if (_observed.TryGetValue(id, out var existing))
            {
                _observed[id] = existing with { Count = existing.Count + 1 };
                first = false;
            }
            else
            {
                _observed[id] = new HintGap(factType, key, kind, tools, reason, 1);
                first = true;
            }
        }

        if (first)
        {
            logger?.LogWarning("Hint gap {Kind}: fact {FactType} key {Key}, tools {Tools}.", kind, factType, key, string.Join(", ", tools));
        }
    }

    /// <inheritdoc />
    public void SetPredicted(IReadOnlyList<HintGap> predicted)
    {
        var copy = new List<HintGap>(predicted);
        lock (_lock)
        {
            _predicted = copy;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<HintGap> Snapshot()
    {
        lock (_lock)
        {
            var observed = _observed.Values
                .OrderBy(g => g.FactType, StringComparer.Ordinal)
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .ToList();
            var observedIds = new HashSet<(string, string, HintGapKind)>(_observed.Keys);
            var predictedOnly = _predicted
                .Where(g => !observedIds.Contains((g.FactType, g.Key, g.Kind)))
                .OrderBy(g => g.FactType, StringComparer.Ordinal)
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .ToList();

            var result = new List<HintGap>(observed.Count + predictedOnly.Count);
            result.AddRange(observed);
            result.AddRange(predictedOnly);
            return result;
        }
    }
}
