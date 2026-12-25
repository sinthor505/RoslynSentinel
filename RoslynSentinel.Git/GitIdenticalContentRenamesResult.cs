using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Git;

/// <summary>
/// The identical-content renames of a status: each pair is a deleted path and the untracked file that holds exactly its HEAD content,
/// ordered by deleted then untracked path.
/// </summary>
public sealed record GitIdenticalContentRenamesResult(IReadOnlyList<IdenticalContentRename> Pairs) : IOperationSuccess;

/// <summary>One such pair, as repo-root-relative paths with '/': the deleted path and the untracked path holding its HEAD content.</summary>
public sealed record IdenticalContentRename(string Deleted, string Untracked);
