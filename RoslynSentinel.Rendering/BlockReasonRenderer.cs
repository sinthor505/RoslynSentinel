using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="BlockReason"/> into one caveat sentence stating why the target was blocked; it names a concrete cause, so no retry call is built.</summary>
public sealed class BlockReasonRenderer : FactRenderer<BlockReason>
{
    /// <summary>One sample with a detail (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<BlockReason> SampleFacts =>
    [
        new BlockReason("the target is generated code", "Edit the generator input instead."),
    ];

    /// <summary>Renders <c>Blocked: {Cause}.</c> plus the detail when present.</summary>
    /// <param name="fact">The block-reason fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(BlockReason fact, RenderContext context)
    {
        var text = $"Blocked: {fact.Cause.TrimEnd().TrimEnd('.')}.";
        if (!string.IsNullOrWhiteSpace(fact.Detail))
        {
            text += " " + fact.Detail.Trim();
        }

        return [new ResponseHint(ResponseHintKind.Caveat, text)];
    }
}
