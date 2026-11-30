namespace RoslynSentinel.Git;

public interface IGitOperations
{
    Task<GitStatusResult> AbortAsync(string gitRoot, CancellationToken cancellationToken);
    Task<GitBranchResult> BranchAsync(string gitRoot, string? branchName, string? startPoint, bool deleteBranch, CancellationToken cancellationToken);
    Task<GitCheckoutResult> CheckoutAsync(string gitRoot, string? branchName, bool createBranch, string? startPoint, CancellationToken cancellationToken);
    Task<GitCommitResult> CommitAsync(string gitRoot, string? message, GitStageScope? scope, string? paths, bool amend, CancellationToken cancellationToken);

    Task<GitConfigResult> ConfigAsync(string gitRoot, GitAction? action, string? key, string? value, CancellationToken cancellationToken);

    Task<GitDiffResult> DiffAsync(string gitRoot, string target, string? paths, int maxBytes, bool nameOnly, bool stat, CancellationToken cancellationToken);
    IReadOnlyList<(string Deleted, string Untracked)> FindIdenticalContentRenames(string gitRoot, IReadOnlyList<string> deleted, IReadOnlyList<string> untracked, ISet<string> claimedDeleted, ISet<string> claimedUntracked);
    Task<GitRemoteResult> FetchAsync(string gitRoot, string remoteName, CancellationToken cancellationToken);
    Task<GitHunksResult> HunksAsync(string gitRoot, string? paths, int count, CancellationToken cancellationToken);
    Task<GitLogResult> LogAsync(string gitRoot, int count, string? refName, string? paths, string? pickaxe, bool pickaxeRegex, bool follow, CancellationToken cancellationToken, bool nameOnly = false);
    Task<GitRemoteResult> PullAsync(string gitRoot, string remoteName, bool rebase, CancellationToken cancellationToken);
    Task<GitRemoteResult> PushAsync(string gitRoot, string remoteName, bool setUpstream, CancellationToken cancellationToken);
    Task<GitStatusResult> ResetAsync(string gitRoot, string? refName, GitResetMode mode, CancellationToken cancellationToken);
    Task<GitRevertResult> RevertAsync(string gitRoot, string? commitHash, bool noCommit, int? mainline, CancellationToken cancellationToken);
    Task<GitShowResult> ShowAsync(string gitRoot, string target, string? paths, int maxBytes, bool nameOnly, bool stat, CancellationToken cancellationToken);
    Task<GitStatusResult> StageAsync(string gitRoot, GitStageScope scope, string? paths, CancellationToken cancellationToken);
    Task<GitStageHunksResult> StageHunksAsync(string gitRoot, string? paths, string? hunkIds, string? hunkFingerprint, string? lineRange, CancellationToken cancellationToken);
    Task<GitStashResult> StashAsync(string gitRoot, GitAction? action, string? message, bool includeUntracked, string? paths, int? stashIndex, int count, CancellationToken cancellationToken);
    Task<GitStatusResult> StatusAsync(string gitRoot, int maxEntries, CancellationToken cancellationToken);
    Task<GitTagResult> TagAsync(string gitRoot, GitAction? action, string? tagName, string? refName, string? message, int count, CancellationToken cancellationToken);
    string? TryGetGitRoot(out string error, out GitRootFailure failure, string? repoPath = null);
    Task<GitStatusResult> UnstageAsync(string gitRoot, string? paths, CancellationToken cancellationToken);
    Task<GitWorktreeResult> WorktreeAsync(string gitRoot, GitAction? action, string? worktreePath, string? branchName, bool createBranch, string? startPoint, bool discardUncommittedChanges, CancellationToken cancellationToken);
}
