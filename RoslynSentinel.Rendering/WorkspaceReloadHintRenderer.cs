using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="WorkspaceReloadHint"/> into a forced LoadSolution call.</summary>
public sealed class WorkspaceReloadHintRenderer : FactRenderer<WorkspaceReloadHint>
{
    private const string Purpose = "to reload the solution from disk.";

    /// <summary>One sample: a known solution path.</summary>
    protected override IReadOnlyList<WorkspaceReloadHint> SampleFacts =>
    [
        new WorkspaceReloadHint("Sample.slnx"),
    ];

    /// <summary>Renders the reload call; empty when the solution path is not known or the tool is not callable.</summary>
    /// <param name="fact">The reload fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(WorkspaceReloadHint fact, RenderContext context)
    {
        if (string.IsNullOrWhiteSpace(fact.SolutionPath))
        {
            return [];
        }

        var hint = CallBuilder.Call(context, Purpose, LoadSolutionCallArgs.SolutionPath(fact.SolutionPath), LoadSolutionCallArgs.ForceReload());
        return hint is null ? [] : [hint];
    }
}
