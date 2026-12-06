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

    public const string NoTextHunks = "Only a file kind with text hunks can be staged by hunk.";

    public const string HunkSelectionForm = "Pass hunkIds or lineRange exactly as operation=hunks lists them.";

    public static string IgnoredPaths(string names, string verb, string closing) =>
        $"The following paths are ignored by .gitignore: {names}. git add -f is not offered, so ignored files are never force-added. " +
        $"Remove them from the list or un-ignore them in .gitignore to {verb} them, then retry. {closing}";

    public static string IndexLocked(string lockPath) =>
        $"Another git process holds {lockPath}. Wait for it to finish and retry the commit; if no git process is running, the lock is " +
        "stale and deleting that file clears it.";
}
