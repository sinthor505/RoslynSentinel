using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="EnumEditHint"/> into a ModifyEnum call.</summary>
public sealed class EnumEditHintRenderer : FactRenderer<EnumEditHint>
{
    /// <summary>Purpose text for the ModifyEnum call.</summary>
    public const string Purpose = "to set the enum's complete member list; names left out are removed.";

    /// <summary>Placeholder for the member list, which only the caller knows.</summary>
    public const string ValuesPlaceholder = "<every member to keep, comma-separated>";

    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<EnumEditHint> SampleFacts =>
    [
        new EnumEditHint("Sample.cs", "State"),
    ];

    /// <summary>Renders the ModifyEnum call; empty when the ModifyEnum tool is not callable.</summary>
    /// <param name="fact">The enum fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(EnumEditHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            ModifyEnumCallArgs.FilePath(fact.FilePath),
            ModifyEnumCallArgs.EnumName(fact.EnumName),
            ModifyEnumCallArgs.Values(ValuesPlaceholder));
        return hint is null ? [] : [hint];
    }
}
