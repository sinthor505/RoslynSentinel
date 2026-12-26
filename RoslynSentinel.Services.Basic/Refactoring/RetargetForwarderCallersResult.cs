using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// Result of <c>RetargetForwarderCallers</c>: the applied change plus what the retarget did per call site,
/// per forwarder and per introduced or removed holder field. Unresolved sites are listed, never an error.
/// </summary>
public sealed record RetargetForwarderCallersResult : IOperationSuccess
{
    private readonly IReadOnlyList<IEngineHint> _ownFacts = [];

    /// <summary>The deriveInitializers retry, when it would resolve a site this call left unresolved, then the facts of <see cref="Applied"/>.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts
    {
        get => [.. _ownFacts, .. Applied.Facts];
        init => _ownFacts = value;
    }

    /// <summary>The applied (or dry-run) change: files touched, diff, validation state.</summary>
    public required AppliedChangeSummary Applied { get; init; }

    /// <summary>Call sites rewritten to call the new holder directly.</summary>
    public required IReadOnlyList<RewrittenCallSite> Retargeted { get; init; }

    /// <summary>Call sites left unchanged, each with the reason it could not be retargeted.</summary>
    public required IReadOnlyList<UnresolvedSite> Unresolved { get; init; }

    /// <summary>Disposition of each forwarder: whether it was removed or kept, and why.</summary>
    public required IReadOnlyList<ForwarderDisposition> Forwarders { get; init; }

    /// <summary>Fixture fields introduced on the holder types to receive the retargeted calls.</summary>
    public required IReadOnlyList<IntroducedField> IntroducedFields { get; init; }

    /// <summary>Holder fields removed by the cleanup step.</summary>
    public required IReadOnlyList<RemovedHolderField> RemovedHolderFields { get; init; }

    /// <summary>Receiver fields of the old class removed because the removed forwarders were their only users.</summary>
    public required IReadOnlyList<RemovedHolderField> RemovedReceiverFields { get; init; }

    /// <summary>Members the tool refused to treat as forwarders or to retarget, one "Name: cause" entry each; the cause names the retry or the block reason.</summary>
    public required IReadOnlyList<string> RefusedMembers { get; init; }
}
