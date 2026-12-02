using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Services.Basic;

/// <summary>Renders the doc trailer engine's facts into sentences and applies them to the ID and close results.</summary>
public sealed class DocTrailerHintRendering :
    IResultHintApplier<DocTrailerIdResult>,
    IResultHintApplier<DocCloseResult>,
    IEngineHintRenderer<DocHint>
{
    public DocTrailerIdResult ApplyHints(DocTrailerIdResult result)
    {
        throw new NotImplementedException(); // TODO implement (Step 7)
    }

    public DocCloseResult ApplyHints(DocCloseResult result)
    {
        throw new NotImplementedException(); // TODO implement (Step 7)
    }

    public string? Render(DocHint fact)
    {
        throw new NotImplementedException(); // TODO implement (Step 7)
    }
}
