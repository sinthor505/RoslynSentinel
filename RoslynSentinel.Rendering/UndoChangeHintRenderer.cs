using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="UndoChangeHint"/> into an UndoChange call for the change.</summary>
public sealed class UndoChangeHintRenderer : FactRenderer<UndoChangeHint>
{
    /// <summary>Purpose text for the revert.</summary>
    public const string Purpose = "to revert this change, if needed.";

    /// <summary>One sample: a change id (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<UndoChangeHint> SampleFacts =>
    [
        new UndoChangeHint("1a2b3c4d"),
    ];

    /// <summary>Renders the UndoChange call; empty when the UndoChange tool is not callable.</summary>
    /// <param name="fact">The revertable-change fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(UndoChangeHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(context, Purpose, UndoChangeCallArgs.ChangeId(fact.ChangeId));
        return hint is null ? [] : [hint];
    }
}
