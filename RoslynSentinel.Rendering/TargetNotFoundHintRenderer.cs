using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Rendering;

/// <summary>Renders the fallback <see cref="TargetNotFoundHint"/> into a hint toward a search tool that is callable in the active toolset.</summary>
public sealed class TargetNotFoundHintRenderer : FactRenderer<TargetNotFoundHint>
{
    /// <inheritdoc />
    protected override IReadOnlyList<ResponseHint> Render(TargetNotFoundHint fact, RenderContext context)
    {
        throw new NotImplementedException(); // TODO: implement (Step 5)
    }
}
