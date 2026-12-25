using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="ForwarderRetargetHint"/> into a RetargetForwarderCallers call.</summary>
public sealed class ForwarderRetargetHintRenderer : FactRenderer<ForwarderRetargetHint>
{
    private const string Purpose = "to retarget the forwarders' callers and delete the forwarders left without references.";

    /// <summary>One sample: a class with forwarders (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<ForwarderRetargetHint> SampleFacts =>
    [
        new ForwarderRetargetHint("Sample.cs", "SampleClass"),
    ];

    /// <summary>Renders the RetargetForwarderCallers call; empty when the tool is not callable.</summary>
    /// <param name="fact">The forwarder-retarget fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ForwarderRetargetHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            RetargetForwarderCallersCallArgs.FilePath(fact.FilePath),
            RetargetForwarderCallersCallArgs.ClassName(fact.ClassName),
            RetargetForwarderCallersCallArgs.RemoveForwarders("true"));
        return hint is null ? [] : [hint];
    }
}
