using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="ReferencesSearchHint"/> into a Search(mode: references) call.</summary>
public sealed class ReferencesSearchHintRenderer : FactRenderer<ReferencesSearchHint>
{
    /// <summary>Purpose text for the usage search.</summary>
    public const string Purpose = "to list every usage, test projects included.";

    /// <summary>One sample: a member with its container (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<ReferencesSearchHint> SampleFacts =>
    [
        new ReferencesSearchHint("Run", "Worker"),
    ];

    /// <summary>Renders the Search call; empty when the Search tool is not callable.</summary>
    /// <param name="fact">The usage fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ReferencesSearchHint fact, RenderContext context)
    {
        var arguments = new List<CallArg<SearchCallArgs>>
        {
            SearchCallArgs.Mode("references"),
            SearchCallArgs.Query(fact.Name),
        };
        if (!string.IsNullOrEmpty(fact.ContainerName))
        {
            arguments.Add(SearchCallArgs.ContainerName(fact.ContainerName));
        }

        // The refusals this follows count usages in test projects, which the search leaves out by default.
        arguments.Add(SearchCallArgs.IncludeTests("true"));

        var hint = CallBuilder.Call(context, Purpose, arguments.ToArray());
        return hint is null ? [] : [hint];
    }
}
