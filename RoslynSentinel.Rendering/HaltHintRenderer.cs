using System;
using System.Collections.Generic;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="HaltHint"/> into the call that is available in a halted state.</summary>
public sealed class HaltHintRenderer : FactRenderer<HaltHint>
{
    private const string ListPurpose = "to list what the loaded solution holds.";
    private const string ResetPurpose = "to reset the batch-mutation breaker, once the cause of the failures is addressed.";

    /// <summary>One sample per HaltHintKey member.</summary>
    protected override IReadOnlyList<HaltHint> SampleFacts =>
    [
        new(HaltHintKey.ListWorkspace),
        new(HaltHintKey.ResetMutationBreaker),
    ];

    /// <summary>Renders the call for the fact's key; empty when the tool is not callable.</summary>
    /// <param name="fact">The halt fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key has no rendering.</exception>
    protected override IReadOnlyList<ResponseHint> Render(HaltHint fact, RenderContext context)
    {
        var hint = fact.Key switch
        {
            HaltHintKey.ListWorkspace => NextSteps.ListSolution(context, ListPurpose),
            HaltHintKey.ResetMutationBreaker => CallBuilder.Call<ResetMutationBreakerCallArgs>(context, ResetPurpose),
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this halt hint key."),
        };
        return hint is null ? [] : [hint];
    }
}
