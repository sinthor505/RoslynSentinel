using System.Collections.Generic;

namespace RoslynSentinel.Common.ToolSurface;

/// <summary>The kind of gap between a fact and the hints a toolset can render for it.</summary>
public enum HintGapKind
{
    /// <summary>The fact's hint names a tool that is not callable in the active toolset.</summary>
    SurfaceGap,

    /// <summary>The fact was reported but no hint rendered for it.</summary>
    MissingHint,
}

/// <summary>One fact key whose hint could not be rendered usefully, with the tools involved and how often it happened.</summary>
/// <param name="FactType">The short name of the fact type.</param>
/// <param name="Key">The fact key (for example an enum key name) within the fact type.</param>
/// <param name="Kind">What kind of gap this is.</param>
/// <param name="Tools">The tool names the hint wanted that were not callable; empty for a missing hint.</param>
/// <param name="Reason">A short reason for the gap, when one is known.</param>
/// <param name="Count">How many times the gap was recorded.</param>
public sealed record HintGap(string FactType, string Key, HintGapKind Kind, IReadOnlyList<string> Tools, string? Reason, int Count);

/// <summary>Records hint gaps seen at run time and holds the gaps predicted at startup.</summary>
public interface IHintGapRecorder
{
    /// <summary>Records one occurrence of a gap.</summary>
    /// <param name="factType">The short name of the fact type.</param>
    /// <param name="key">The fact key within the fact type.</param>
    /// <param name="kind">What kind of gap this is.</param>
    /// <param name="tools">The tool names involved.</param>
    /// <param name="reason">A short reason, when one is known.</param>
    void Record(string factType, string key, HintGapKind kind, IReadOnlyList<string> tools, string? reason);

    /// <summary>Stores the gaps predicted from the renderers and the active toolset.</summary>
    /// <param name="predicted">The predicted gaps, each with a zero count.</param>
    void SetPredicted(IReadOnlyList<HintGap> predicted);

    /// <summary>Returns the predicted gaps merged with the recorded ones.</summary>
    /// <returns>The current gap list; empty when there are none.</returns>
    IReadOnlyList<HintGap> Snapshot();
}
