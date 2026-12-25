using System.Collections.Generic;

using RoslynSentinel.Services.Advanced.SubAgent;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="SubAgentRunFailedHint"/> into a sentence naming the failed run and its logs.</summary>
public sealed class SubAgentRunFailedHintRenderer : FactRenderer<SubAgentRunFailedHint>
{
    /// <summary>One sample with a log folder and one without.</summary>
    protected override IReadOnlyList<SubAgentRunFailedHint> SampleFacts =>
    [
        new("20260101-000000-000-0123abcd", "TestRuns/SubAgent/20260101-000000-000-0123abcd/subagent/Logs"),
        new("20260101-000000-000-0123abcd", null),
    ];

    /// <summary>Renders one caveat with the run id and, when there is one, the log folder.</summary>
    /// <param name="fact">The failed-run fact to render.</param>
    /// <param name="context">Per-call render inputs; not read.</param>
    protected override IReadOnlyList<ResponseHint> Render(SubAgentRunFailedHint fact, RenderContext context)
    {
        var text = fact.LogFolder is null
            ? $"The failed run has id {fact.RunId}. It failed before the launch returned a log folder."
            : $"The failed run has id {fact.RunId}. Its logs are in {fact.LogFolder}, relative to the scratch root.";
        return [new ResponseHint(ResponseHintKind.Caveat, text)];
    }
}
