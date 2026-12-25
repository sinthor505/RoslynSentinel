using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>The full rows of one residual-mention bucket are stored as a large result.</summary>
/// <param name="Bucket">Wire name of the bucket.</param>
/// <param name="ResultId">Id of the stored detail envelope.</param>
/// <param name="Path">Internal path of the bucket's rows inside that envelope (see <see cref="ResidualMentionSummarizer.DetailPath"/>).</param>
public sealed record StoredMentionsHint(string Bucket, string ResultId, string Path) : IEngineHint;
