using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.WorkspaceManagement;
using RoslynSentinel.Git.Vocabulary;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="DriftHint"/> into ExternalFileDrift and Git calls.</summary>
public sealed class DriftHintRenderer : FactRenderer<DriftHint>
{
    private const string ListPurpose = "to see the files listed as changed outside this server.";
    private const string AcknowledgeAllPurpose = "to remove every listed file from the drift list.";
    private const string StatusPurpose = "to see which files changed on disk.";

    /// <summary>One sample per DriftHintKey member.</summary>
    protected override IReadOnlyList<DriftHint> SampleFacts =>
    [
        new(DriftHintKey.ListFiles),
        new(DriftHintKey.AcknowledgeAll),
        new(DriftHintKey.BuildMayBeStale),
    ];

    /// <summary>Renders the calls for the fact's key, omitting calls to tools that are not callable.</summary>
    /// <param name="fact">The drift fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key has no rendering.</exception>
    protected override IReadOnlyList<ResponseHint> Render(DriftHint fact, RenderContext context)
    {
        ResponseHint? ListCall() =>
            CallBuilder.Call(context, ListPurpose, ExternalFileDriftCallArgs.Operation(ExternalFileDriftOperation.List));

        ResponseHint?[] calls = fact.Key switch
        {
            DriftHintKey.ListFiles => [ListCall()],
            DriftHintKey.AcknowledgeAll =>
            [
                CallBuilder.Call(
                    context,
                    AcknowledgeAllPurpose,
                    ExternalFileDriftCallArgs.Operation(ExternalFileDriftOperation.Acknowledge),
                    ExternalFileDriftCallArgs.AcknowledgeScope(ExternalFileDriftAcknowledgeScope.ConfirmAll)),
            ],
            DriftHintKey.BuildMayBeStale =>
            [
                ListCall(),
                CallBuilder.Call(context, StatusPurpose, GitCallArgs.Operation(GitOperation.status)),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this drift hint key."),
        };

        return calls.OfType<ResponseHint>().ToList();
    }
}
