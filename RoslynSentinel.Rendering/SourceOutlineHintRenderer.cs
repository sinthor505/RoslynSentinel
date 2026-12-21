using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="SourceOutlineHint"/> into a GetFileOutline call.</summary>
public sealed class SourceOutlineHintRenderer : FactRenderer<SourceOutlineHint>
{
    /// <summary>Purpose text when the question is whether the file parses.</summary>
    public const string CheckParsesPurpose = "to confirm the file parses.";

    /// <summary>Purpose text when a line number is needed.</summary>
    public const string LocateLinesPurpose = "to see the line ranges in the file; line numbers are 1-based.";

    /// <summary>Purpose text when a member's place is needed.</summary>
    public const string LocateMemberPurpose = "to see each member's line range.";

    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<SourceOutlineHint> SampleFacts =>
    [
        new SourceOutlineHint("Sample.cs", SourceOutlinePurpose.CheckParses),
    ];

    /// <summary>Renders the GetFileOutline call; empty when the tool is not callable.</summary>
    /// <param name="fact">The outline fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(SourceOutlineHint fact, RenderContext context)
    {
        var purpose = fact.Purpose switch
        {
            SourceOutlinePurpose.CheckParses => CheckParsesPurpose,
            SourceOutlinePurpose.LocateLines => LocateLinesPurpose,
            _ => LocateMemberPurpose,
        };
        var hint = CallBuilder.Call(context, purpose, GetFileOutlineCallArgs.FilePath(fact.FilePath));
        return hint is null ? [] : [hint];
    }
}
