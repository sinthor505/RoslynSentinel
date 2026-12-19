using System.Text.Json.Serialization;

namespace RoslynSentinel.Common.OperationLedger;

// No discriminator: the attribute only makes a base-typed list serialize the derived fields.
[JsonDerivedType(typeof(CallSiteLedgerEntry))]
public abstract record LedgerEntryBase
{
    public required string EntryId
    {
        get; init;
    }
    public required string FilePath
    {
        get; init;
    }
    public required int Line
    {
        get; init;
    }
    public bool IsFixed
    {
        get; init;
    }
    public string? ChangeId
    {
        get; init;
    }
}
// Shared by CallSiteLedgerEntry and MoveMember's PreviewCallSite report. Valid rows never become
// ledger entries (see plan_scoped_operation_ledger.md), so CallSiteLedgerEntry.Status is never
// constructed with Valid - it exists here only so PreviewCallSite can reuse this enum instead of a
// near-duplicate one.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CallSiteStatus
{
    Valid,
    Ambiguous,
    NoCandidateIntroducible,
    NoCandidateBlocked,
    MoveOrderDependent,

    /// <summary>The destination class is one this very call would create, so no receiver of its type can exist at the site yet.</summary>
    DestinationNotCreatedYet
}

public sealed record CallSiteLedgerEntry : LedgerEntryBase
{
    public required string BrokenExpression
    {
        get; init;
    }
    public required string OldStaticType
    {
        get; init;
    }
    public required CallSiteStatus Status
    {
        get; init;
    }
    public string? BlockReason
    {
        get; init;
    }
    public string? SuggestedFix
    {
        get; init;
    }
    public IReadOnlyList<string> CandidatesInScope { get; init; } = [];
}
