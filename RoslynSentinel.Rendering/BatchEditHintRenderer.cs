using System.Collections.Generic;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="BatchEditHint"/> into the reason no ready call is given and the call shape that works.</summary>
public sealed class BatchEditHintRenderer : FactRenderer<BatchEditHint>
{
    /// <summary>Caveat naming the batch form; the items are not known, so no call is built.</summary>
    public const string Caveat =
        "One ReplaceSnippet call with batchEdits can carry every affected file, one item per file, each with its own filePath.";

    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<BatchEditHint> SampleFacts =>
    [
        new BatchEditHint(),
    ];

    /// <summary>Renders the caveat; empty when ReplaceSnippet is not callable.</summary>
    /// <param name="fact">The batch-edit fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(BatchEditHint fact, RenderContext context)
    {
        // TODO: a surface with EditSnippets but no ReplaceSnippet gets no batch hint; today's service text covers both.
        return context.IsCallable(ReplaceSnippetCallArgs.ToolName)
            ? [new ResponseHint(ResponseHintKind.Caveat, Caveat)]
            : [];
    }
}
