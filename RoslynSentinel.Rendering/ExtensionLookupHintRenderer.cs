using System.Collections.Generic;
using RoslynSentinel.Common;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="ExtensionLookupHint"/> into a QuerySymbolRelationships call for the type's extension methods.</summary>
public sealed class ExtensionLookupHintRenderer : FactRenderer<ExtensionLookupHint>
{
    /// <summary>Purpose text for the call that lists the extension methods.</summary>
    public const string Purpose = "to list the extension methods of the type.";

    /// <summary>One sample: a type (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<ExtensionLookupHint> SampleFacts =>
    [
        new ExtensionLookupHint("Worker"),
    ];

    /// <summary>Renders the lookup call; empty when the QuerySymbolRelationships tool is not callable.</summary>
    /// <param name="fact">The extension-lookup fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ExtensionLookupHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            QuerySymbolRelationshipsCallArgs.Name(fact.TypeName),
            QuerySymbolRelationshipsCallArgs.SearchKind(FindUsagesSearchKind.extensionsFor));
        return hint is null ? [] : [hint];
    }
}
