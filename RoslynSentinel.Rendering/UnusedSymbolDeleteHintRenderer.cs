using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="UnusedSymbolDeleteHint"/> into a DeleteUnusedSymbol call.</summary>
public sealed class UnusedSymbolDeleteHintRenderer : FactRenderer<UnusedSymbolDeleteHint>
{
    /// <summary>Purpose text for the DeleteUnusedSymbol call.</summary>
    public const string Purpose = "to delete the declaration if nothing uses it.";

    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<UnusedSymbolDeleteHint> SampleFacts =>
    [
        new UnusedSymbolDeleteHint("Sample.cs", "Worker"),
    ];

    /// <summary>Renders the DeleteUnusedSymbol call; empty when the tool is not callable.</summary>
    /// <param name="fact">The delete fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(UnusedSymbolDeleteHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            DeleteUnusedSymbolCallArgs.FilePath(fact.FilePath),
            DeleteUnusedSymbolCallArgs.SymbolName(fact.SymbolName));
        return hint is null ? [] : [hint];
    }
}
