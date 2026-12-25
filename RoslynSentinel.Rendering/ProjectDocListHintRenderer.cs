using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Core.Docs;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="ProjectDocListHint"/> into a ProjectDoc list call.</summary>
public sealed class ProjectDocListHintRenderer : FactRenderer<ProjectDocListHint>
{
    private const string Purpose = "to list every document under docs/.";

    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<ProjectDocListHint> SampleFacts =>
    [
        new ProjectDocListHint("plan"),
    ];

    /// <summary>Renders the list call; empty when the tool is not callable.</summary>
    /// <param name="fact">The doc-list fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ProjectDocListHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(context, Purpose, ProjectDocCallArgs.Action(DocAction.list), ProjectDocCallArgs.DocType(fact.DocType));
        return hint is null ? [] : [hint];
    }
}
