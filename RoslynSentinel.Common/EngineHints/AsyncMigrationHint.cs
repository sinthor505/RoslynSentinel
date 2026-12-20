namespace RoslynSentinel.Common.EngineHints;

/// <summary>Which async migration advice applies.</summary>
public enum AsyncMigrationHintKey
{
    /// <summary>An async method that already exists takes no CancellationToken; adding one to it is the next step.</summary>
    AddCancellationToken,

    /// <summary>Candidate flags were removed or are stale; a forced rescan scores the methods again.</summary>
    RescanCandidates,

    /// <summary>No candidates are at hand; a scan flags and lists them.</summary>
    ScanForCandidates,

    /// <summary>No handler extraction targets were given; a scan for that pattern lists them.</summary>
    ScanHandlerCandidates,

    /// <summary>Candidates scored below the minimum score.</summary>
    LowerMinScore,

    /// <summary>Methods already carry a candidate flag and have not been processed.</summary>
    ProcessFlagged,

    /// <summary>Where the targets of an uplift run come from.</summary>
    UpliftTargetsSource,

    /// <summary>Where the targets of a CancellationToken propagation run come from.</summary>
    PropagateTargetsSource,

    /// <summary>A method that could not be converted; its source shows the blocking calls.</summary>
    ReviewMethodSource,

    /// <summary>Event handlers keep their signature; their logic can move into a method that is converted instead.</summary>
    ExtractHandlerLogic,

    /// <summary>The change's blob holds the items that need manual review.</summary>
    ManualReviewDetail,

    /// <summary>The change's blob holds the skipped items.</summary>
    SkippedDetail,

    /// <summary>The change's blob holds the failed items.</summary>
    FailureDetail,
}

/// <summary>
/// An engine fact: the next step of an async migration. The Rendering layer renders it; the fact itself carries no wording
/// and names no tool.
/// </summary>
/// <param name="Key">Which advice applies.</param>
/// <param name="ChangeId">The change the advice is about; null when it is not about a change.</param>
/// <param name="MinScore">The minimum candidate score the advice is about; null when it is not about a score.</param>
/// <param name="FilePath">The file that holds the method; null when not known.</param>
/// <param name="MethodName">The method the advice is about; null when not known.</param>
/// <param name="ProjectName">The project the run was scoped to; null for the whole solution.</param>
public sealed record AsyncMigrationHint(
    AsyncMigrationHintKey Key,
    string? ChangeId = null,
    int? MinScore = null,
    string? FilePath = null,
    string? MethodName = null,
    string? ProjectName = null) : IEngineHint;
