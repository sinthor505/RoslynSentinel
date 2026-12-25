using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Shared next-call builders for renderers, so each suggestion is written once.</summary>
public static class NextSteps
{
    /// <summary>Suggests listing the workspace: ListAll when callable, otherwise ListSolutionItems.</summary>
    /// <param name="context">Per-call render inputs.</param>
    /// <param name="purpose">Why the caller should list the workspace, as a hint sentence.</param>
    public static ResponseHint? ListSolution(RenderContext context, string purpose) =>
        CallBuilder.Call(context, purpose, ListAllCallArgs.Kind("all"))
        ?? CallBuilder.Call(context, purpose, ListSolutionItemsCallArgs.Kind(SolutionItemsKind.all));

    /// <summary>Marks a renderer branch with no next step yet: reports the reason to the context's OnPending sink, renders nothing.</summary>
    /// <param name="context">Per-call render inputs.</param>
    /// <param name="reason">Why the branch has no next step yet.</param>
    internal static ResponseHint? Pending(RenderContext context, string reason)
    {
        context.OnPending?.Invoke(reason);
        return null;
    }
}
