using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="DetectorListHint"/> into a DescribeScanDetectors call.</summary>
public sealed class DetectorListHintRenderer : FactRenderer<DetectorListHint>
{
    /// <summary>Purpose text for the DescribeScanDetectors call.</summary>
    public const string Purpose = "to list the available detectors and their ids.";

    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<DetectorListHint> SampleFacts =>
    [
        new DetectorListHint(),
    ];

    /// <summary>Renders the DescribeScanDetectors call; empty when the tool is not callable.</summary>
    /// <param name="fact">The detector-list fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(DetectorListHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call<DescribeScanDetectorsCallArgs>(context, Purpose);
        return hint is null ? [] : [hint];
    }
}
