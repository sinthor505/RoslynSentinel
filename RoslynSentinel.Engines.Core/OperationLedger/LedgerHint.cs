using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.OperationLedger;

/// <summary>The next step a <see cref="LedgerHint"/> reports for an open scoped operation ledger.</summary>
public enum LedgerHintKey
{
    /// <summary>The ledger's entries can be listed.</summary>
    List,

    /// <summary>One entry can be marked fixed.</summary>
    Fix,

    /// <summary>The ledger can be released.</summary>
    Release,
}

/// <summary>An engine fact about an open scoped operation ledger.</summary>
/// <param name="Key">The next step available.</param>
/// <param name="EntryId">For <see cref="LedgerHintKey.Fix"/>: the id of the entry to mark fixed.</param>
public sealed record LedgerHint(LedgerHintKey Key, string? EntryId = null) : IEngineHint;
