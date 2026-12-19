using System.Text.Json.Serialization;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>
/// The outcome of one external file drift or scoped-operation ledger operation. Lists an operation does not fill are
/// empty, counts are zero and <see cref="LedgerOperation"/> is null when no ledger was open.
/// </summary>
public sealed record ExternalFileDriftResult : IOperationResult, IHasFacts
{
    /// <summary>The operation that ran.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public required ExternalFileDriftOperation Operation { get; init; }

    /// <summary>Files listed as changed outside the server after the operation (Status, List, Acknowledge).</summary>
    public IReadOnlyList<string> TrackedFiles { get; init; } = [];

    /// <summary>Files Acknowledge removed from the drift list.</summary>
    public IReadOnlyList<string> ClearedFiles { get; init; } = [];

    /// <summary>Names passed to Acknowledge that match no tracked change.</summary>
    public IReadOnlyList<string> UnmatchedNames { get; init; } = [];

    /// <summary>Name of the operation that opened the ledger.</summary>
    public string? LedgerOperation { get; init; }

    /// <summary>Id of the change that opened the ledger.</summary>
    public string? OpeningChangeId { get; init; }

    /// <summary>LedgerList entries, unresolved first, capped; <see cref="LedgerEntryTotal"/> holds the uncapped count.</summary>
    public IReadOnlyList<LedgerEntryBase> LedgerEntries { get; init; } = [];

    /// <summary>Number of entries in the open ledger.</summary>
    public int LedgerEntryTotal { get; init; }

    /// <summary>Entries not marked fixed.</summary>
    public int UnresolvedCount { get; init; }

    /// <summary>Entries LedgerFix marked fixed; <see cref="Caveat"/> warns they were not re-verified.</summary>
    public int MarkedFixedCount { get; init; }

    /// <summary>Unresolved entries LedgerRelease abandoned; <see cref="Caveat"/> warns their files may not compile.</summary>
    public int AbandonedCount { get; init; }

    /// <summary>True when this operation closed the ledger, so unrelated writes are allowed again.</summary>
    public bool LedgerReleased { get; init; }

    /// <summary>Warning about the result that no other field states; null otherwise.</summary>
    public string? Caveat { get; init; }

    /// <summary>Typed next steps a layer above renders.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];

    /// <summary>Always success: a refusal throws.</summary>
    [JsonIgnore]
    public ResultStatus Status => ResultStatus.Success;

    /// <summary>Always null: a refusal throws, so this success-only result carries no error code.</summary>
    [JsonIgnore]
    public string? Code => null;
}
