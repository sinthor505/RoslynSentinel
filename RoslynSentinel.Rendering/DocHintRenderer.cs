using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders doc-comment ID facts into a next-call hint for the project doc tool.</summary>
public sealed class DocHintRenderer : FactRenderer<DocHint>
{
    /// <summary>Purpose text for hints that point at the docs and trailer IDs in use.</summary>
    public const string TrailersPurpose = "to list the docs and trailer IDs in use.";

    /// <summary>Purpose text for hints that point at the docs.</summary>
    public const string DocsPurpose = "to list the docs.";

    /// <summary>One sample fact per <see cref="DocHintKey"/> member, listed by hand so a new key fails until it has a sample.</summary>
    protected override IReadOnlyList<DocHint> SampleFacts =>
    [
        new(DocHintKey.InvalidDocId),
        new(DocHintKey.IdNotFound),
        new(DocHintKey.CloseIdNotFound),
    ];

    /// <summary>Renders the doc hint for its key; empty when no hint applies.</summary>
    /// <param name="fact">The doc hint fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(DocHint fact, RenderContext context)
    {
        // docType is required by ProjectDoc's schema although action=trailers ignores it.
        ResponseHint? TrailersCall(string purpose) =>
            CallBuilder.Call(context, purpose, ProjectDocCallArgs.Action(DocAction.trailers), ProjectDocCallArgs.DocType(nameof(DocType.plan)));

        var hint = fact.Key switch
        {
            DocHintKey.IdNotFound or DocHintKey.InvalidDocId => TrailersCall(TrailersPurpose),
            // TODO: CloseIdNotFound says "list the docs" but action=trailers lists only docs that have trailer commits; action=list lists all.
            DocHintKey.CloseIdNotFound => TrailersCall(DocsPurpose),
            _ => null,
        };

        return hint is null ? [] : [hint];
    }
}
