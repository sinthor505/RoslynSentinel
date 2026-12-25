using RoslynSentinel.Common.Configuration;

namespace RoslynSentinel.AgentLoop;

/// <summary>
/// Decides which assistant turns replay their reasoning on the next request. Block mode replays a fixed
/// window of recent turns. Pressure mode replays everything until the projected prompt reaches
/// <see cref="PressureFraction"/> of the context; then it drops the oldest half of the unpinned turns.
/// The first <see cref="PinnedTurns"/> turns are never dropped. One instance per run.
/// </summary>
[StartupSettingGroup("Reasoning replay")]
public sealed class ReasoningReplayPolicy
{
    /// <summary>Number of leading assistant turns that are never dropped in pressure mode.</summary>
    public const int PinnedTurns = 3;

    /// <summary>Fraction of the context length at which pressure mode drops turns.</summary>
    public const double PressureFraction = 0.7;

    /// <summary>
    /// Overrides <see cref="PressureFraction"/> for experiments, for example a lower threshold to force a drop in a
    /// live run: a number greater than 0 and at most 1. Unset or empty keeps the default.
    /// </summary>
    public const string PressureFractionVariable = "ROSLYNSENTINEL_REASONING_PRESSURE";

    /// <summary>
    /// Fewest replayable (unpinned, not yet dropped) turns a drop needs. A drop removes half of them, so drops come at
    /// least half this many turns apart.
    /// </summary>
    public const int MinDropTurns = 10;

    /// <summary>
    /// After a drop, no further drop until the projected prompt has grown by this fraction of the context beyond its size
    /// at that drop. Stops a run whose pressure comes from tool results (which dropping reasoning cannot relieve) from
    /// dropping, and breaking the prompt cache, on every turn.
    /// </summary>
    public const double HysteresisFraction = 0.1;

    /// <summary>
    /// The fewest recent assistant turns that get their reasoning replayed; the window holds between this many and
    /// twice this many minus one. Replaying every turn's reasoning overflowed a 60k context after 31 turns (10-chain
    /// run 20261110-072746, request of 60437 tokens); the model restates its plan in each turn's reasoning, so the
    /// recent turns carry it.
    /// </summary>
    internal const int ReplayTurns = 10;

    /// <summary>
    /// Overrides <see cref="ReplayTurns"/> for experiments: a non-negative integer, 0 = replay all reasoning.
    /// Unset or empty keeps the default.
    /// </summary>
    internal const string WindowVariable = "ROSLYNSENTINEL_REASONING_WINDOW";

    /// <summary>
    /// Overrides how earlier reasoning is replayed (<see cref="ReasoningReplayForm"/>): items, content or drop.
    /// Unset or empty keeps the default.
    /// </summary>
    internal const string FormVariable = "ROSLYNSENTINEL_REASONING_REPLAY_FORM";

    /// <summary>
    /// Parses the <see cref="WindowVariable"/> text: null when unset or empty, the value for a non-negative integer.
    /// </summary>
    internal static int? ParseWindowOverride(string? text)
    {
        var read = WindowSetting.Read(StartupArgs.Empty, _ => text);
        if (read.Problem is not null)
        {
            throw new FormatException(StartupSettings.DescribeProblems([read.Problem]));
        }

        return read.Value;
    }

    /// <summary>The block window override (<see cref="WindowVariable"/>), re-read on every access; null when unset, empty or invalid.</summary>
    public static readonly StartupSetting<int?> WindowSetting = StartupSetting.NullableInt(null, WindowVariable, "Replay window in turns for block mode (0 = replay all reasoning); unset keeps the default.", SettingScope.AgentLoop, SettingKind.Live, minValue: 0);

    /// <summary>The pressure fraction override (<see cref="PressureFractionVariable"/>), re-read on every access; null when unset, empty or invalid.</summary>
    public static readonly StartupSetting<double?> PressureFractionSetting = StartupSetting.Custom<double?>(
        null,
        PressureFractionVariable,
        null,
        "0.7",
        (string raw, out double? value) =>
        {
            if (double.TryParse(raw.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0 && parsed <= 1)
            {
                value = parsed;
                return true;
            }

            value = null;
            return false;
        },
        "number > 0 and <= 1",
        "Context fraction at which pressure mode drops reasoning turns; unset keeps the default.",
        SettingScope.AgentLoop,
        SettingKind.Live);

    /// <summary>The replay form override (<see cref="FormVariable"/>), re-read on every access; Items when unset or empty.</summary>
    public static readonly StartupSetting<ReasoningReplayForm> FormSetting = StartupSetting.Enum<ReasoningReplayForm>(null, FormVariable, ReasoningReplayForm.Items, "How earlier turns' reasoning is replayed: items (reasoning input items), content (plain assistant text) or drop (not replayed); unset: drop in triggered thinking mode, else items.", SettingScope.AgentLoop, SettingKind.Live);

    /// <summary>
    /// Parses the <see cref="FormVariable"/> text: the default <see cref="ReasoningReplayForm.Items"/> when unset or empty,
    /// otherwise the named form.
    /// </summary>
    internal static ReasoningReplayForm ParseFormOverride(string? text)
    {
        var read = FormSetting.Read(StartupArgs.Empty, _ => text);
        if (read.Problem is not null)
        {
            throw new FormatException(StartupSettings.DescribeProblems([read.Problem]));
        }

        return read.Value;
    }

    /// <summary>
    /// How many of the oldest assistant turns lose their reasoning when <paramref name="assistantTurns"/> turns are replayed,
    /// stepping by <paramref name="window"/> turns at a time; 0 replays every turn's reasoning.
    /// </summary>
    internal static int DroppedTurnsForWindow(int assistantTurns, int window) =>
        window <= 0 ? 0 : Math.Max(0, ((assistantTurns / window) - 1) * window);

    private int _lastDropProjection;

    /// <summary>
    /// Creates a policy for a model with the given context length. A non-null fixed window selects block mode;
    /// null selects pressure mode.
    /// </summary>
    /// <param name="contextLength">Loaded context length of the model, in tokens.</param>
    /// <param name="fixedWindow">Number of recent turns to replay in block mode, or null for pressure mode.</param>
    /// <param name="pressureFraction">Fraction of the context at which pressure mode drops turns (0 &lt; value &lt;= 1).</param>
    public ReasoningReplayPolicy(int contextLength, int? fixedWindow, double pressureFraction = PressureFraction)
    {
        if (pressureFraction is <= 0 or > 1 || double.IsNaN(pressureFraction))
        {
            throw new ArgumentOutOfRangeException(nameof(pressureFraction), pressureFraction, "The pressure fraction must be greater than 0 and at most 1.");
        }

        ContextLength = contextLength;
        EffectivePressureFraction = pressureFraction;
        if ((fixedWindow is null or < 0) && contextLength <= 0)
        {
            FixedWindow = ReplayTurns;
            Mode = $"window:{FixedWindow} (context length unknown)";
        }
        else if (fixedWindow == 0)
        {
            FixedWindow = 0;
            Mode = "all";
        }
        else if (fixedWindow > 0)
        {
            FixedWindow = fixedWindow;
            Mode = $"window:{fixedWindow}";
        }
        else
        {
            FixedWindow = null;
            Mode = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"pressure:{EffectivePressureFraction},pinned:{PinnedTurns}");
        }
    }

    /// <summary>
    /// Builds the policy from the environment: a block window override selects block mode, otherwise pressure mode.
    /// </summary>
    /// <param name="contextLength">Loaded context length of the model, in tokens.</param>
    /// <param name="unsetDefault">The form used when the variable is unset or empty; an explicit value always wins.</param>
    /// <returns>The policy for this run.</returns>
    public static ReasoningReplayPolicy FromEnvironment(int contextLength, ReasoningReplayForm unsetDefault = ReasoningReplayForm.Items)
    {
        var form = FormSetting.Read(StartupArgs.Empty, StartupSettings.EnvironmentReader).Source == SettingSource.Default
            ? unsetDefault
            : ParseFormOverride(StartupSettings.EnvironmentReader(FormVariable));
        return new ReasoningReplayPolicy(
            contextLength,
            ParseWindowOverride(StartupSettings.EnvironmentReader(WindowVariable)),
            ParsePressureFractionOverride(StartupSettings.EnvironmentReader(PressureFractionVariable)) ?? PressureFraction)
        {
            Form = form,
        };
    }

    /// <summary>
    /// Parses the <see cref="PressureFractionVariable"/> text: null when unset or empty, the value for a number greater
    /// than 0 and at most 1 (invariant culture).
    /// </summary>
    internal static double? ParsePressureFractionOverride(string? text)
    {
        var read = PressureFractionSetting.Read(StartupArgs.Empty, _ => text);
        if (read.Problem is not null)
        {
            throw new FormatException(StartupSettings.DescribeProblems([read.Problem]));
        }

        return read.Value;
    }

    /// <summary>Fraction of the context at which pressure mode drops turns for this run.</summary>
    public double EffectivePressureFraction { get; }

    /// <summary>Context length of the model, in tokens, that the policy was created for.</summary>
    public int ContextLength { get; }

    /// <summary>Effective block window in turns; null only in pressure mode.</summary>
    public int? FixedWindow { get; }

    /// <summary>Number of assistant turns dropped so far in pressure mode.</summary>
    public int DroppedTurns { get; private set; }

    /// <summary>Mode text recorded in the transcript, for example "pressure:0.7,pinned:3", "all" or "window:10".</summary>
    public string Mode { get; } = "";

    /// <summary>How earlier turns' reasoning is replayed on the next request (<see cref="FormVariable"/>); items by default.</summary>
    public ReasoningReplayForm Form { get; init; } = ReasoningReplayForm.Items;

    /// <summary>
    /// Observes the projected prompt size for the next request and drops turns when pressure mode requires it.
    /// </summary>
    /// <param name="assistantTurns">Number of non-note assistant turns so far.</param>
    /// <param name="projectedPromptTokens">Projected prompt size of the next request, in tokens.</param>
    /// <returns>True when this call dropped turns.</returns>
    public bool Observe(int assistantTurns, int projectedPromptTokens)
    {
        if (FixedWindow is not null)
        {
            return false;
        }

        if (projectedPromptTokens < ContextLength * EffectivePressureFraction)
        {
            return false;
        }

        // Hysteresis and the minimum block stop drop thrash: when reasoning is a small share of the prompt, one drop does
        // not bring the projection back under the threshold (live run 112 20261114-085254-907 at pressure 0.5 dropped on
        // every turn T24-T32, one cache break each).
        if (_lastDropProjection > 0 && projectedPromptTokens < _lastDropProjection + (ContextLength * HysteresisFraction))
        {
            return false;
        }

        // The dropped set only grows, so the prompt prefix stays stable between drops.
        var replayable = assistantTurns - PinnedTurns - DroppedTurns;
        if (replayable < MinDropTurns)
        {
            return false;
        }

        DroppedTurns += replayable / 2;
        _lastDropProjection = projectedPromptTokens;
        return true;
    }

    /// <summary>
    /// Reports whether the assistant turn at the given index replays its reasoning on the next request.
    /// </summary>
    /// <param name="assistantTurnIndex">0-based index among non-note assistant turns.</param>
    /// <param name="assistantTurns">Number of non-note assistant turns so far.</param>
    /// <returns>True when the turn's reasoning is replayed.</returns>
    public bool ReplaysReasoning(int assistantTurnIndex, int assistantTurns)
    {
        if (FixedWindow is null)
        {
            return assistantTurnIndex < PinnedTurns || assistantTurnIndex >= PinnedTurns + DroppedTurns;
        }

        if (FixedWindow == 0)
        {
            return true;
        }

        return assistantTurnIndex >= DroppedTurnsForWindow(assistantTurns, FixedWindow.Value);
    }
}
