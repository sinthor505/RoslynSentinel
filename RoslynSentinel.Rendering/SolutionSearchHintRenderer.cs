using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="SolutionSearchHint"/> into a ListWorkspaceSolutions call.</summary>
public sealed class SolutionSearchHintRenderer : FactRenderer<SolutionSearchHint>
{
    private const string Purpose = "to list the .sln and .slnx files under this directory.";

    /// <summary>One sample: a known directory.</summary>
    protected override IReadOnlyList<SolutionSearchHint> SampleFacts =>
    [
        new SolutionSearchHint("SampleDirectory"),
    ];

    /// <summary>Renders the listing call; empty when the directory is not known or the tool is not callable.</summary>
    /// <param name="fact">The solution-search fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(SolutionSearchHint fact, RenderContext context)
    {
        if (string.IsNullOrWhiteSpace(fact.WorkspacePath))
        {
            return [];
        }

        var hint = CallBuilder.Call(context, Purpose, ListWorkspaceSolutionsCallArgs.WorkspacePath(fact.WorkspacePath));
        return hint is null ? [] : [hint];
    }
}
