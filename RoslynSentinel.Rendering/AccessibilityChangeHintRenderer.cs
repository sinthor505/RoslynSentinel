using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="AccessibilityChangeHint"/> into a ChangeAccessibility call.</summary>
public sealed class AccessibilityChangeHintRenderer : FactRenderer<AccessibilityChangeHint>
{
    private const string Purpose = "to make this member internal.";

    /// <summary>One sample: a member (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<AccessibilityChangeHint> SampleFacts =>
    [
        new AccessibilityChangeHint("Sample.cs", "SampleMember"),
    ];

    /// <summary>Renders the ChangeAccessibility call; empty when the tool is not callable.</summary>
    /// <param name="fact">The accessibility fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(AccessibilityChangeHint fact, RenderContext context)
    {
        var hint = CallBuilder.Call(
            context,
            Purpose,
            ChangeAccessibilityCallArgs.FilePath(fact.FilePath),
            ChangeAccessibilityCallArgs.TargetName(fact.Name),
            ChangeAccessibilityCallArgs.Accessibility("internal"));
        return hint is null ? [] : [hint];
    }
}
