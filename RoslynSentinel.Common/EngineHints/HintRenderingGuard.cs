namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// Detects a result that still carries engine hint facts nobody rendered. The flag and the warning sink are static on this
/// non-generic class because a static on the generic result record would be per closed type.
/// </summary>
public static class HintRenderingGuard
{
    /// <summary>When true a forgotten render throws; when false it calls <see cref="Warn"/>. Tests turn it on.</summary>
    public static bool Strict { get; set; }

    /// <summary>Sink for the non-strict warning; the server wires it to its logger. Null drops the warning.</summary>
    public static Action<string>? Warn { get; set; }

    /// <summary>Throws (when <see cref="Strict"/>) or warns when <paramref name="value"/> has hints that were not rendered.</summary>
    public static void CheckRendered(object? value)
    {
        if (value is IHasEngineHints { EngineHints.Count: > 0, HintsRendered: false } hinted)
        {
            var message = $"{hinted.GetType().Name} carries {hinted.EngineHints.Count} engine hint(s) that were not rendered; "
                + "build the result through ToolResultBuilder so its hints are applied.";
            if (Strict)
            {
                throw new InvalidOperationException(message);
            }

            Warn?.Invoke(message);
        }
    }
}
