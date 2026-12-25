using System.Text.Json.Serialization;
using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Engines.Core.OperationLedger;

/// <summary>Machine-routable failure reason for a single item (spec §3.3).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FailureReason
{
    /// <summary>An async overload already exists by name but lacks a CancellationToken parameter.</summary>
    OverloadAlreadyExists,
    /// <summary>The caller is already async -> normally reclassified to AlreadySatisfied at assembly time.</summary>
    AlreadyAsync,
    /// <summary>No async API equivalent exists for the synchronous call the method makes.</summary>
    NoAsyncEquivalent,
    /// <summary>The transformation was applied but introduced compiler errors.</summary>
    CompilerErrorAfterTransform,
    /// <summary>The symbol, file, or project reference could not be resolved.</summary>
    SymbolNotResolved,
    /// <summary>A required precondition for the operation was not met.</summary>
    PreconditionMissing,
    /// <summary>Failure reason could not be classified.</summary>
    Unknown
}

/// <summary>
/// Per-item failure (spec §3.5).
/// Only emitted for <see cref="ItemOutcome.Failed"/> or <see cref="ItemOutcome.Blocked"/> items.
/// </summary>
public sealed class ItemFailure
{
    public string FilePath { get; init; } = "";
    public string MethodName { get; init; } = "";
    /// <summary>Must be <see cref="ItemOutcome.Failed"/> or <see cref="ItemOutcome.Blocked"/>.</summary>
    public ItemOutcome Outcome { get; init; }
    public FailureReason Reason { get; init; }
    public string Detail { get; init; } = "";
}
