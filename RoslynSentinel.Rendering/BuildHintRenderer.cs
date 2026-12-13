using System.Linq;
using RoslynSentinel.Common;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders Build facts into the next-call hints for their situation.</summary>
public sealed class BuildHintRenderer : FactRenderer<BuildHint>
{
    /// <summary>Renders the calls for the fact's key, in order, omitting calls to tools that are not callable.</summary>
    /// <param name="fact">The Build fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key has no rendering.</exception>
    protected override IReadOnlyList<ResponseHint> Render(BuildHint fact, RenderContext context)
    {
        ResponseHint?[] calls = fact.Key switch
        {
            BuildHintKey.ScopeResolvedNothing =>
            [
                Listing(context, "to see valid project/file names."),
            ],
            BuildHintKey.SolutionHasNoProjects =>
            [
                CallBuilder.Call<LoadSolutionCallArgs>(context, "with a populated .slnx/.sln."),
                Listing(context, "to inspect the current workspace."),
            ],
            BuildHintKey.FixBuildErrors =>
            [
                CallBuilder.Call(context, "after fixing the errors in this result (root-cause project first).", BuildCallArgs.Level(BuildVerifyLevel.quickBuild)),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this Build hint key."),
        };

        return calls.OfType<ResponseHint>().ToList();
    }

    /// <summary>Suggests listing the workspace: ListAll when callable, otherwise ListSolutionItems.</summary>
    private static ResponseHint? Listing(RenderContext context, string purpose) =>
        CallBuilder.Call(context, purpose, ListAllCallArgs.Kind("all"))
        ?? CallBuilder.Call(context, purpose, ListSolutionItemsCallArgs.Kind(SolutionItemsKind.all));
}
