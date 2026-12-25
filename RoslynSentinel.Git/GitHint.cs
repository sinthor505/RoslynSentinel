using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Git.Vocabulary;

namespace RoslynSentinel.Git;

/// <summary>The Git situations that have a suggested next call.</summary>
public enum GitHintKey
{
    None,
    ActionMissing,
    ConfigActionMissing,
    ConfigValueMissing,
    TagNameMissing,
    TagAlreadyExists,
    AlreadyExists,
    TargetNotFound,
    TagDeleted,
    StashIndexMissing,
    WorkingTreeDirty,
    StashConflict,
    StashRollbackUnverified,
    StashRestoreUnverified,
    NothingToStash,
    StashChangedDisk,
    StashCountMismatch,
    WorktreeBranchMissing,
    WorktreeStateUnknown,
    WorktreeAdded,
    WorktreeRemoveMain,
    WorktreeRemoveCurrent,
    WorktreeRemoveDirty,
    WorktreeBranchKept,
    PathNotFound,
    NothingToCommit,
    CommitLeftStaged,
    OperationInProgress,
    HunkUnsupported,
    HunkSelectionInvalid,
    HunkCutUnsupported,
    HunkStale,
    HunkIndexChanged,
    HunkApplyRejected,
    HunksListed,
    StagedCountMismatch,
    NoUnstagedChanges,
    DiffFailed,
    ResetRefMissing,
    RevertRefMissing,
    CheckoutBranchMissing,
    RepositoryNotFound,
    HunkFingerprintWithoutIds,
    CommitHashUnknown,
    AmendPublished,
    NothingToAbort,
    RevertStaged,
    ConfigValueReadable,
    ListWorktrees,
}

/// <summary>A Git situation with a suggested next call; the renderer chooses the wording and the calls.</summary>
/// <param name="Key">The situation.</param>
public sealed record GitHint(GitHintKey Key) : IEngineHint
{
    /// <summary>Tag name or config key, for the keys that read it.</summary>
    public string? Name
    {
        get; init;
    }

    /// <summary>Commit hash, for the keys that read it.</summary>
    public string? Hash
    {
        get; init;
    }

    /// <summary>File or worktree path, for the keys that read it.</summary>
    public string? Path
    {
        get; init;
    }

    /// <summary>Comma-separated ids of the listed hunks, for HunksListed.</summary>
    public string? HunkIds
    {
        get; init;
    }

    /// <summary>Fingerprint of the diff the ids belong to, for HunksListed.</summary>
    public string? HunkFingerprint
    {
        get; init;
    }

    /// <summary>The one solution file at the root of a new worktree, or null when there is none or several.</summary>
    public string? SolutionPath
    {
        get; init;
    }

    /// <summary>Whether the deleted tag was annotated, for TagDeleted.</summary>
    public bool Annotated
    {
        get; init;
    }

    /// <summary>The GitRemote operation, for the keys that read it.</summary>
    public GitRemoteOperation? Operation
    {
        get; init;
    }
}
