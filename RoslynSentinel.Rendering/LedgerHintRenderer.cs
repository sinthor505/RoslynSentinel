using System;
using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="LedgerHint"/> into the ExternalFileDrift ledger call.</summary>
public sealed class LedgerHintRenderer : FactRenderer<LedgerHint>
{
    private const string ListPurpose = "to see the open ledger's entries.";
    private const string FixPurpose = "to mark this entry fixed.";
    private const string ReleasePurpose = "to release the ledger.";

    /// <summary>One sample per LedgerHintKey member.</summary>
    protected override IReadOnlyList<LedgerHint> SampleFacts =>
    [
        new(LedgerHintKey.List),
        new(LedgerHintKey.Fix, "entry-1"),
        new(LedgerHintKey.Release),
    ];

    /// <summary>Renders the call for the fact's key; empty when the tool is not callable, or for Fix without an entry id.</summary>
    /// <param name="fact">The ledger fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key has no rendering.</exception>
    protected override IReadOnlyList<ResponseHint> Render(LedgerHint fact, RenderContext context)
    {
        var hint = fact.Key switch
        {
            LedgerHintKey.List => CallBuilder.Call(context, ListPurpose, ExternalFileDriftCallArgs.Operation(ExternalFileDriftOperation.LedgerList)),
            LedgerHintKey.Fix => string.IsNullOrWhiteSpace(fact.EntryId)
                ? null
                : CallBuilder.Call(
                    context,
                    FixPurpose,
                    ExternalFileDriftCallArgs.Operation(ExternalFileDriftOperation.LedgerFix),
                    ExternalFileDriftCallArgs.EntryIds(fact.EntryId)),
            LedgerHintKey.Release => CallBuilder.Call(context, ReleasePurpose, ExternalFileDriftCallArgs.Operation(ExternalFileDriftOperation.LedgerRelease)),
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this ledger hint key."),
        };
        return hint is null ? [] : [hint];
    }
}
