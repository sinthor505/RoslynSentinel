using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders declaration-not-found facts into a next-call hint that shows the file outline.</summary>
public sealed class DeclarationNotFoundHintRenderer : FactRenderer<DeclarationNotFoundHint>
{
    /// <summary>Purpose text for the hint that shows what the file declares.</summary>
    public const string Purpose = "to see what the file declares.";

    /// <summary>One sample fact per DeclarationNotFoundHintKey member, listed explicitly so a new key fails until a sample is added.</summary>
    protected override IReadOnlyList<DeclarationNotFoundHint> SampleFacts =>
    [
        new(DeclarationNotFoundHintKey.NoSimilarName, "Sample.cs"),
    new(DeclarationNotFoundHintKey.NoneDeclared, "Sample.cs"),
];

    /// <summary>Renders the outline hint for either key; empty when no hint applies.</summary>
    /// <param name="fact">The declaration-not-found fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(DeclarationNotFoundHint fact, RenderContext context)
    {
        ResponseHint? hint = fact.Key switch
        {
            DeclarationNotFoundHintKey.NoSimilarName or DeclarationNotFoundHintKey.NoneDeclared =>
                CallBuilder.Call(context, Purpose, GetFileOutlineCallArgs.FilePath(fact.FilePath)),
            _ => null,
        };

        return hint is null ? [] : [hint];
    }
}
