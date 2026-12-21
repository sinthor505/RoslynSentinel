using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders thread-safety facts into a next-call hint that shows the method as declared.</summary>
public sealed class ThreadSafetyHintRenderer : FactRenderer<ThreadSafetyHint>
{
    /// <summary>Purpose text for the hint that shows the method as declared.</summary>
    public const string Purpose = "to see the method as declared.";

    /// <summary>One sample fact per <see cref="ThreadSafetyHintKey"/> member, listed by hand so a new key fails until it has a sample.</summary>
    protected override IReadOnlyList<ThreadSafetyHint> SampleFacts =>
    [
        new(ThreadSafetyHintKey.MethodHasNoBlockBody, "Sample.cs", "Sample"),
    ];

    /// <summary>Renders the thread-safety hint for its key; empty when no hint applies.</summary>
    /// <param name="fact">The thread-safety fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ThreadSafetyHint fact, RenderContext context)
    {
        var hint = fact.Key switch
        {
            ThreadSafetyHintKey.MethodHasNoBlockBody => CallBuilder.Call(
                context,
                Purpose,
                GetMethodSourceCallArgs.FilePath(fact.FilePath),
                GetMethodSourceCallArgs.MethodName(fact.MethodName)),
            _ => null,
        };

        return hint is null ? [] : [hint];
    }
}
