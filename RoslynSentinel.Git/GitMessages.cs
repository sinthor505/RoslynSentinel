namespace RoslynSentinel.Git;

/// <summary>Sentences the engine uses at two or more sites.</summary>
internal static class GitMessages
{
    public const string RepoRelativePaths = "Paths must be repo-relative and inside the repository root; retry with exact names.";

    public const string RetryWithChangedPaths = "Nothing to act on; retry with the paths that have changes.";

    public const string TrackedFilesChangedOnDisk = "Tracked files changed on disk.";

    public const string InvalidName = "Use a name that git accepts, then retry.";

    public const string WorktreePathForm = "worktreePath is an absolute path outside the repository.";

    public const string NeverOverwritten = "An existing tag, branch or worktree is never overwritten; a different name or path avoids the clash.";
}
