using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Workspace;

// Taken before an MSBuild open starts. Sequence orders the opens, so an older one never replaces the result of a newer one;
// Files is what the known files held before the open read them, so an edit made during the open still differs from the baseline.
internal sealed record OpenTicket(long Sequence, string SolutionPath, IReadOnlyDictionary<FilePathWrapper, PreOpenFileState> Files);

// BaselineHash is the recorded hash at capture time (null: none); a different one at swap time means a write or fold updated it meanwhile.
internal readonly record struct PreOpenFileState(string DiskHash, bool HasBom, string? BaselineHash);
