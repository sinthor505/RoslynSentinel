using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders thread-safety facts into a next-call hint that shows the method as declared.</summary>
public sealed class ThreadSafetyHintRenderer : FactRenderer<ThreadSafetyHint>
{
    /// <summary>Purpose text for the hint that shows the method as declared.</summary>
    public const string Purpose = "to see the method as declared.";

    /// <summary>Renders the thread-safety hint for its key, or returns null when no hint applies.</summary>
    /// <param name="fact">The thread-safety fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override ResponseHint? Render(ThreadSafetyHint fact, RenderContext context)
    {
        switch (fact.Key)
        {
            case ThreadSafetyHintKey.MethodHasNoBlockBody:
                return CallBuilder.Call(
                    context,
                    Purpose,
                    GetMethodSourceCallArgs.FilePath(fact.FilePath),
                    GetMethodSourceCallArgs.MethodName(fact.MethodName));
            default:
                return null;
        }
    }
}
