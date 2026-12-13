using RoslynSentinel.Engines.Advanced.Migration;

namespace RoslynSentinel.Services.Advanced.Asyncify;

/// <summary>
/// One page of migration candidates from <c>ScanAsyncMigrationCandidates</c> with <c>summarize=false</c>.
/// </summary>
/// <param name="Candidates">The candidates on this page.</param>
/// <param name="TotalCandidates">Number of candidates across all pages, after the minimum score filter.</param>
/// <param name="NextOffset">Offset of the next page, or <c>null</c> when this page reaches the end.</param>
public sealed record MigrationCandidatePageResult(
    IReadOnlyList<MigrationCandidateFinding> Candidates,
    int TotalCandidates,
    int? NextOffset);
