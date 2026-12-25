using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="SharedMethodRemovalHint"/> into the caller-moving call followed by the caller's own call.</summary>
public sealed class SharedMethodRemovalHintRenderer : FactRenderer<SharedMethodRemovalHint>
{
    /// <summary>Purpose text for the call that moves the callers.</summary>
    public const string ReplacePurpose = "to move every caller to the replacement method first.";

    /// <summary>Purpose text for the repeated call.</summary>
    public const string RepeatPurpose = "to repeat your call once the callers have moved.";

    /// <summary>One sample (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<SharedMethodRemovalHint> SampleFacts =>
    [
        new SharedMethodRemovalHint("M:Sample.Old.Create(System.Int32)", "M:Sample.Factories.Create(System.Int32)"),
    ];

    /// <summary>Renders both calls; empty when SemanticFindReplace is not callable, since the repeat alone would be refused again.</summary>
    /// <param name="fact">The removal fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(SharedMethodRemovalHint fact, RenderContext context)
    {
        // apply, not preview: a preview writes nothing, so the repeated call would still be refused.
        var replace = CallBuilder.Call(
            context,
            ReplacePurpose,
            SemanticFindReplaceCallArgs.Mode(SemanticReplaceMode.apply),
            SemanticFindReplaceCallArgs.Operation(SemanticReplaceOperation.replaceInvocation),
            SemanticFindReplaceCallArgs.Symbol(fact.Symbol),
            SemanticFindReplaceCallArgs.Factory(fact.Factory));
        if (replace is null)
        {
            return [];
        }

        var repeat = CallBuilder.SameCall(context, RepeatPurpose, new Dictionary<string, string>(), []);
        return repeat is null ? [replace] : [replace, repeat];
    }
}
