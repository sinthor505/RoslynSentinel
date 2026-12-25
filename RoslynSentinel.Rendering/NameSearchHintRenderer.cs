using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="NameSearchHint"/> into a Search call.</summary>
public sealed class NameSearchHintRenderer : FactRenderer<NameSearchHint>
{
    private const string Purpose = "to find declarations or uses of this name.";

    /// <summary>One sample: a symbol search (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<NameSearchHint> SampleFacts =>
    [
        new NameSearchHint(SearchMode.symbol, "SampleName"),
    ];

    /// <summary>Renders the Search call; empty when the tool is not callable.</summary>
    /// <param name="fact">The name-search fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(NameSearchHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            SearchCallArgs.Mode(SearchRetryProbe.ModeWireName(fact.Mode)),
            SearchCallArgs.Query(fact.Query));
        return hint is null ? [] : [hint];
    }
}
