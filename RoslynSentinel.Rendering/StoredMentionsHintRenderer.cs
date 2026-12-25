using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="StoredMentionsHint"/> into a GetLargeResult call for the bucket's stored rows.</summary>
public sealed class StoredMentionsHintRenderer : FactRenderer<StoredMentionsHint>
{
    /// <summary>One sample: the comment bucket of a stored result.</summary>
    protected override IReadOnlyList<StoredMentionsHint> SampleFacts =>
    [
        new StoredMentionsHint("comment", "0123456789abcdef0123456789abcdef", "successData.comment"),
    ];

    /// <summary>Renders the GetLargeResult call for the bucket; empty when the tool is not callable.</summary>
    /// <param name="fact">The stored-mentions fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(StoredMentionsHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(context, $"to read every residual mention in bucket '{fact.Bucket}'.",
            GetLargeResultCallArgs.ResultId(fact.ResultId), GetLargeResultCallArgs.Path(WirePaths.ToWire(fact.Path)));
        return hint is null ? [] : [hint];
    }
}
