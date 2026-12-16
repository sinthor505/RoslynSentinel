using System.Linq;
using RoslynSentinel.Common;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders Build facts into the next-call hints for their situation.</summary>
public sealed class BuildHintRenderer : FactRenderer<BuildHint>
{
    /// <summary>One sample fact per <see cref="BuildHintKey"/> member, listed by hand so a new key fails until it has a sample.</summary>
    protected override IReadOnlyList<BuildHint> SampleFacts =>
    [
        new(BuildHintKey.ScopeResolvedNothing),
        new(BuildHintKey.SolutionHasNoProjects),
        new(BuildHintKey.FixBuildErrors),
    ];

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
                NextSteps.ListSolution(context, "to see valid project/file names."),
            ],
            BuildHintKey.SolutionHasNoProjects =>
            [
                CallBuilder.Call<LoadSolutionCallArgs>(context, "with a populated .slnx/.sln."),
                NextSteps.ListSolution(context, "to inspect the current workspace."),
            ],
            BuildHintKey.FixBuildErrors =>
            [
                CallBuilder.Call(context, "after fixing the errors in this result (root-cause project first).", BuildCallArgs.Level(BuildVerifyLevel.quickBuild)),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this Build hint key."),
        };

        return calls.OfType<ResponseHint>().ToList();
    }
}
