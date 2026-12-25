using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="SolutionItemsHint"/> into a ListSolutionItems call.</summary>
public sealed class SolutionItemsHintRenderer : FactRenderer<SolutionItemsHint>
{
    private const string Purpose = "to list the solution-folder items.";

    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<SolutionItemsHint> SampleFacts =>
    [
        new SolutionItemsHint(),
    ];

    /// <summary>Renders the listing call; empty when the tool is not callable.</summary>
    /// <param name="fact">The solution-items fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(SolutionItemsHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(context, Purpose, ListSolutionItemsCallArgs.Kind(SolutionItemsKind.solutionItems));
        return hint is null ? [] : [hint];
    }
}
