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

    /// <summary>Renders the doc hint for its key, or returns null when no hint applies.</summary>
    /// <param name="fact">The doc hint fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override ResponseHint? Render(DocHint fact, RenderContext context)
    {
        switch (fact.Key)
        {
            case DocHintKey.IdNotFound:
            case DocHintKey.InvalidDocId:
                return CallBuilder.Call(context, TrailersPurpose, ProjectDocCallArgs.Action(DocAction.trailers));
            case DocHintKey.CloseIdNotFound:
                return CallBuilder.Call(context, DocsPurpose, ProjectDocCallArgs.Action(DocAction.trailers));
            default:
                return null;
        }
    }
}
