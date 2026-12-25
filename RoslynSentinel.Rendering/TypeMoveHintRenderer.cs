using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="TypeMoveHint"/> into a MoveType call that gives the type its own file.</summary>
public sealed class TypeMoveHintRenderer : FactRenderer<TypeMoveHint>
{
    private const string Purpose = "to move the whole type into its own file.";

    /// <summary>One sample: a type (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<TypeMoveHint> SampleFacts =>
    [
        new TypeMoveHint("Sample.cs", "SampleType"),
    ];

    /// <summary>Renders the MoveType call; empty when the tool is not callable.</summary>
    /// <param name="fact">The type-move fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(TypeMoveHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            MoveTypeCallArgs.FilePath(fact.FilePath),
            MoveTypeCallArgs.TypeName(fact.TypeName),
            MoveTypeCallArgs.Destination("ownFile"));
        return hint is null ? [] : [hint];
    }
}
