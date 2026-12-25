using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="OperationDetailHint"/> into a GetOperationDetail call for the change.</summary>
public sealed class OperationDetailHintRenderer : FactRenderer<OperationDetailHint>
{
    /// <summary>Purpose text for the call.</summary>
    public const string Purpose = "to see which files the operation touched.";

    /// <summary>One sample: a change id (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<OperationDetailHint> SampleFacts =>
    [
        new OperationDetailHint("1a2b3c4d"),
    ];

    /// <summary>Renders the GetOperationDetail call; empty when the tool is not callable.</summary>
    /// <param name="fact">The operation-detail fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(OperationDetailHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(context, Purpose, GetOperationDetailCallArgs.ChangeId(fact.ChangeId));
        return hint is null ? [] : [hint];
    }
}
