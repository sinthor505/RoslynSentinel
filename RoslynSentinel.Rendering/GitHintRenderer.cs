using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Git;
using RoslynSentinel.Git.Vocabulary;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Rendering;

/// <summary>Renders Git facts into the next-call hints for their situation.</summary>
public sealed class GitHintRenderer : FactRenderer<GitHint>
{
    private const string AnyPaths = "...";
    private const string PathPlaceholder = "<path>";
    private const string SolutionPlaceholder = "<path to .slnx>";

    private const string ActionListPurpose = "to list the existing entries, as an example of passing action";
    private const string ConfigActionPurpose = "to read one key, as an example of passing action";
    private const string ConfigValuePurpose = "to set a value, as an example of passing configValue";
    private const string TagCreateExamplePurpose = "to create a tag, as an example of passing tagName";
    private const string InspectTagsPurpose = "to inspect the existing tags";
    private const string InspectWorktreesPurpose = "to inspect the existing worktrees";
    private const string InspectBranchesPurpose = "to inspect the existing branches";
    private const string DeleteTagFirstPurpose = "to delete the existing tag before recreating it";
    private const string CheckTagNamePurpose = "to check the exact tag name, then retry";
    private const string CheckStashEntriesRetryPurpose = "to check the stash entries, then retry";
    private const string CheckWorktreePathPurpose = "to check the exact worktree path, then retry";
    private const string CheckBranchNamePurpose = "to check the exact branch name, then retry";
    private const string UndoTagDeletePurpose = "to undo the delete";
    private const string SeeEveryEntryPurpose = "to see every entry";
    private const string CommitFirstPurpose = "to commit the changes first";
    private const string StashFirstPurpose = "to stash the changes first";
    private const string ListChangedPathsPurpose = "to list the changed paths";
    private const string CheckoutStashBasePurpose = "to check out the commit or branch the stash was created on, then apply again";
    private const string SeeStashOriginPurpose = "to see where each entry was made";
    private const string SeeTreePurpose = "to see the tree before editing";
    private const string SeeStashEntriesPurpose = "to see the stash entries";
    private const string SeeWhatChangedPurpose = "to see what changed";
    private const string StashReloadPendingReason = "the reload call needs the solution path, so it is rendered from the WorkspaceReloadHint reported with this fact";
    private const string CheckStashEntriesPurpose = "to check the stash entries";
    private const string ListBranchesPurpose = "to list the existing branches";
    private const string CheckWorktreeStatePurpose = "to check the worktree's state";
    private const string WorkInWorktreePurpose = "to work in the new worktree";
    private const string SeeNonMainEntryPurpose = "to see which entry has IsMain false";
    private const string LeaveWorktreePurpose = "to load a solution in a different worktree, then remove this one from there";
    private const string RemoveDirtyPurpose = "to delete it anyway and permanently lose those changes";
    private const string DeleteKeptBranchPurpose = "to delete the kept branch once merged";
    private const string ListChangedAndUntrackedPurpose = "to list changed and untracked paths";
    private const string StageFirstPurpose = "to stage changes first";
    private const string UndoStagingPurpose = "to undo the staging";
    private const string AbortPurpose = "to back out of the in-progress operation";
    private const string StageWholeInsteadPurpose = "to stage the whole file instead";
    private const string ListHunksPurpose = "to list the hunks and their hunkIds";
    private const string ListHunksPassIdsPurpose = "to list the hunks and pass their hunkIds";
    private const string StageWholePurpose = "to stage the whole file";
    private const string PickAgainFingerprintPurpose = "to pick again with the new hunkFingerprint";
    private const string SelectAgainPurpose = "to list the current hunks and select again";
    private const string PickAgainPurpose = "to list the hunks again and pick again";
    private const string StageChosenPurpose = "to stage these hunks; narrow hunkIds to stage only some of them";
    private const string UndoAnnotatedTagDeletePurpose = "to undo the delete; add message to recreate it as an annotated tag";
    private const string VerifyStagedPurpose = "to verify what was staged";
    private const string CheckAlreadyStagedPurpose = "to check whether the change is already staged";
    private const string CheckRepositoryStatePurpose = "to check the repository state before retrying";
    private const string UnstageWithoutResetPurpose = "to unstage without moving HEAD";
    private const string GetCommitHashPurpose = "to get a commit hash for ref";
    private const string SwitchBranchPurpose = "to switch once the branch is chosen";
    private const string LoadInsideRepositoryPurpose = "to load a solution inside the repository first, if it is elsewhere";
    private const string GetHunkIdsPurpose = "to get hunkIds";
    private const string FindCommitPurpose = "to find the commit";
    private const string UndoPushedPurpose = "to undo the pushed commit";
    private const string SeeStatePurpose = "to see the current state";
    private const string FinaliseRevertPurpose = "to finalise the revert";
    private const string ReadConfigValuePurpose = "to read the key's current value";

    /// <summary>One sample fact per GitHintKey (every key except None), so the renderer's coverage is checked by a test. Listed explicitly: a new key must add its sample here.</summary>
    protected override IReadOnlyList<GitHint> SampleFacts =>
    [
        Sample(GitHintKey.ActionMissing),
        Sample(GitHintKey.ConfigActionMissing),
        Sample(GitHintKey.ConfigValueMissing),
        Sample(GitHintKey.TagNameMissing),
        Sample(GitHintKey.TagAlreadyExists),
        Sample(GitHintKey.AlreadyExists),
        Sample(GitHintKey.TargetNotFound),
        Sample(GitHintKey.TagDeleted),
        Sample(GitHintKey.StashIndexMissing),
        Sample(GitHintKey.WorkingTreeDirty),
        Sample(GitHintKey.StashConflict),
        Sample(GitHintKey.StashRollbackUnverified),
        Sample(GitHintKey.StashRestoreUnverified),
        Sample(GitHintKey.NothingToStash),
        Sample(GitHintKey.StashChangedDisk),
        Sample(GitHintKey.StashCountMismatch),
        Sample(GitHintKey.WorktreeBranchMissing),
        Sample(GitHintKey.WorktreeStateUnknown),
        Sample(GitHintKey.WorktreeAdded),
        Sample(GitHintKey.WorktreeRemoveMain),
        Sample(GitHintKey.WorktreeRemoveCurrent),
        Sample(GitHintKey.WorktreeRemoveDirty),
        Sample(GitHintKey.WorktreeBranchKept),
        Sample(GitHintKey.PathNotFound),
        Sample(GitHintKey.NothingToCommit),
        Sample(GitHintKey.CommitLeftStaged),
        Sample(GitHintKey.OperationInProgress),
        Sample(GitHintKey.HunkUnsupported),
        Sample(GitHintKey.HunkSelectionInvalid),
        Sample(GitHintKey.HunkCutUnsupported),
        Sample(GitHintKey.HunkStale),
        Sample(GitHintKey.HunkIndexChanged),
        Sample(GitHintKey.HunkApplyRejected),
        Sample(GitHintKey.HunksListed),
        Sample(GitHintKey.StagedCountMismatch),
        Sample(GitHintKey.NoUnstagedChanges),
        Sample(GitHintKey.DiffFailed),
        Sample(GitHintKey.ResetRefMissing),
        Sample(GitHintKey.RevertRefMissing),
        Sample(GitHintKey.CheckoutBranchMissing),
        Sample(GitHintKey.RepositoryNotFound),
        Sample(GitHintKey.HunkFingerprintWithoutIds),
        Sample(GitHintKey.CommitHashUnknown),
        Sample(GitHintKey.AmendPublished),
        Sample(GitHintKey.NothingToAbort),
        Sample(GitHintKey.RevertStaged),
        Sample(GitHintKey.ConfigValueReadable),
        Sample(GitHintKey.ListWorktrees),
    ];

    /// <summary>Builds a sample fact for a key, with placeholder Name, Hash, Path and Operation values.</summary>
    /// <param name="key">The key to sample.</param>
    private static GitHint Sample(GitHintKey key) => new(key)
    {
        Name = "Sample",
        Hash = "0000000",
        Path = "Sample.cs",
        HunkIds = "1",
        HunkFingerprint = "0000000",
        Operation = GitRemoteOperation.branch,
    };

    /// <summary>Renders the calls for the fact's key, in order, omitting calls to tools that are not callable.</summary>
    /// <param name="fact">The Git fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key has no rendering.</exception>
    protected override IReadOnlyList<ResponseHint> Render(GitHint fact, RenderContext context)
    {
        ResponseHint? Git(string purpose, GitOperation operation, params CallArg<GitCallArgs>[] rest) =>
            CallBuilder.Call(context, purpose, [GitCallArgs.Operation(operation), .. rest]);
        ResponseHint? Remote(string purpose, GitRemoteOperation operation, params CallArg<GitRemoteCallArgs>[] rest) =>
            CallBuilder.Call(context, purpose, [GitRemoteCallArgs.Operation(operation), .. rest]);
        ResponseHint? Load(string purpose, CallArg<LoadSolutionCallArgs> argument) =>
            CallBuilder.Call(context, purpose, argument);

        ResponseHint?[] calls = fact.Key switch
        {
            GitHintKey.ActionMissing =>
            [
                Remote(ActionListPurpose, fact.Operation!.Value, GitRemoteCallArgs.Action(GitAction.list)),
            ],
            GitHintKey.ConfigActionMissing =>
            [
                Remote(ConfigActionPurpose, GitRemoteOperation.config, GitRemoteCallArgs.Action(GitAction.get), GitRemoteCallArgs.ConfigKey("user.name")),
            ],
            GitHintKey.ConfigValueMissing =>
            [
                Remote(ConfigValuePurpose, GitRemoteOperation.config, GitRemoteCallArgs.Action(GitAction.set), GitRemoteCallArgs.ConfigKey("user.name"), GitRemoteCallArgs.ConfigValue("Ada")),
            ],
            GitHintKey.TagNameMissing =>
            [
                Remote(TagCreateExamplePurpose, GitRemoteOperation.tag, GitRemoteCallArgs.Action(GitAction.create), GitRemoteCallArgs.TagName("v1.0.0")),
            ],
            GitHintKey.TagAlreadyExists =>
            [
                Remote(InspectTagsPurpose, GitRemoteOperation.tag, GitRemoteCallArgs.Action(GitAction.list)),
                Remote(InspectWorktreesPurpose, GitRemoteOperation.worktree, GitRemoteCallArgs.Action(GitAction.list)),
                Remote(InspectBranchesPurpose, GitRemoteOperation.branch),
                Remote(DeleteTagFirstPurpose, GitRemoteOperation.tag, GitRemoteCallArgs.Action(GitAction.delete), GitRemoteCallArgs.TagName(fact.Name!)),
            ],
            GitHintKey.AlreadyExists =>
            [
                Remote(InspectTagsPurpose, GitRemoteOperation.tag, GitRemoteCallArgs.Action(GitAction.list)),
                Remote(InspectWorktreesPurpose, GitRemoteOperation.worktree, GitRemoteCallArgs.Action(GitAction.list)),
                Remote(InspectBranchesPurpose, GitRemoteOperation.branch),
            ],
            GitHintKey.TargetNotFound =>
            [
                Remote(CheckTagNamePurpose, GitRemoteOperation.tag, GitRemoteCallArgs.Action(GitAction.list)),
                Remote(CheckStashEntriesRetryPurpose, GitRemoteOperation.stash, GitRemoteCallArgs.Action(GitAction.list)),
                Remote(CheckWorktreePathPurpose, GitRemoteOperation.worktree, GitRemoteCallArgs.Action(GitAction.list)),
                Remote(CheckBranchNamePurpose, GitRemoteOperation.branch),
            ],
            GitHintKey.TagDeleted =>
            [
                Remote(fact.Annotated ? UndoAnnotatedTagDeletePurpose : UndoTagDeletePurpose, GitRemoteOperation.tag, GitRemoteCallArgs.Action(GitAction.create), GitRemoteCallArgs.TagName(fact.Name!), GitRemoteCallArgs.Ref(fact.Hash!)),
            ],
            GitHintKey.StashIndexMissing =>
            [
                Remote(SeeEveryEntryPurpose, GitRemoteOperation.stash, GitRemoteCallArgs.Action(GitAction.list)),
            ],
            GitHintKey.WorkingTreeDirty =>
            [
                Git(CommitFirstPurpose, GitOperation.commit),
                Remote(StashFirstPurpose, GitRemoteOperation.stash, GitRemoteCallArgs.Action(GitAction.push)),
                Git(ListChangedPathsPurpose, GitOperation.status),
            ],
            GitHintKey.StashConflict =>
            [
                Remote(CheckoutStashBasePurpose, GitRemoteOperation.checkout),
                Remote(SeeStashOriginPurpose, GitRemoteOperation.stash, GitRemoteCallArgs.Action(GitAction.list)),
            ],
            GitHintKey.StashRollbackUnverified =>
            [
                Git(SeeTreePurpose, GitOperation.status),
                Remote(SeeStashEntriesPurpose, GitRemoteOperation.stash, GitRemoteCallArgs.Action(GitAction.list)),
            ],
            GitHintKey.StashRestoreUnverified => [Git(SeeTreePurpose, GitOperation.status)],
            GitHintKey.NothingToStash => [Git(SeeWhatChangedPurpose, GitOperation.status)],
            // The reload call needs the solution path, so the service reports it as a WorkspaceReloadHint of its own.
            GitHintKey.StashChangedDisk => [NextSteps.Pending(context, StashReloadPendingReason)],
            GitHintKey.StashCountMismatch =>
            [
                Remote(CheckStashEntriesPurpose, GitRemoteOperation.stash, GitRemoteCallArgs.Action(GitAction.list)),
            ],
            GitHintKey.WorktreeBranchMissing => [Remote(ListBranchesPurpose, GitRemoteOperation.branch)],
            GitHintKey.WorktreeStateUnknown =>
            [
                Remote(CheckWorktreeStatePurpose, GitRemoteOperation.worktree, GitRemoteCallArgs.Action(GitAction.list)),
            ],
            GitHintKey.WorktreeAdded => [Load(WorkInWorktreePurpose, LoadSolutionCallArgs.SolutionPath(fact.SolutionPath ?? SolutionPlaceholder))],
            GitHintKey.WorktreeRemoveMain =>
            [
                Remote(SeeNonMainEntryPurpose, GitRemoteOperation.worktree, GitRemoteCallArgs.Action(GitAction.list)),
            ],
            GitHintKey.WorktreeRemoveCurrent => [Load(LeaveWorktreePurpose, LoadSolutionCallArgs.SolutionPath(SolutionPlaceholder))],
            GitHintKey.WorktreeRemoveDirty =>
            [
                Remote(RemoveDirtyPurpose, GitRemoteOperation.worktree, GitRemoteCallArgs.Action(GitAction.remove), GitRemoteCallArgs.WorktreePath(fact.Path!), GitRemoteCallArgs.DiscardUncommittedChanges()),
            ],
            GitHintKey.WorktreeBranchKept =>
            [
                Remote(DeleteKeptBranchPurpose, GitRemoteOperation.branch, GitRemoteCallArgs.BranchName(fact.Name!), GitRemoteCallArgs.DeleteBranch()),
            ],
            GitHintKey.PathNotFound => [Git(ListChangedAndUntrackedPurpose, GitOperation.status)],
            GitHintKey.NothingToCommit =>
            [
                Git(StageFirstPurpose, GitOperation.stage, GitCallArgs.Paths(AnyPaths)),
                Git(SeeWhatChangedPurpose, GitOperation.status),
            ],
            GitHintKey.CommitLeftStaged => [Git(UndoStagingPurpose, GitOperation.unstage)],
            GitHintKey.OperationInProgress => [Git(AbortPurpose, GitOperation.abort)],
            GitHintKey.HunkUnsupported => [Git(StageWholeInsteadPurpose, GitOperation.stage, GitCallArgs.Paths(PathPlaceholder))],
            GitHintKey.HunkSelectionInvalid => [Git(ListHunksPurpose, GitOperation.hunks, GitCallArgs.Paths(PathPlaceholder))],
            GitHintKey.HunkCutUnsupported =>
            [
                Git(ListHunksPassIdsPurpose, GitOperation.hunks, GitCallArgs.Paths(fact.Path!)),
                Git(StageWholePurpose, GitOperation.stage, GitCallArgs.Paths(fact.Path!)),
            ],
            GitHintKey.HunkStale => [Git(PickAgainFingerprintPurpose, GitOperation.hunks, GitCallArgs.Paths(fact.Path!))],
            GitHintKey.HunkIndexChanged =>
            [
                Git(SelectAgainPurpose, GitOperation.hunks, GitCallArgs.Paths(fact.Path!)),
                Git(StageWholePurpose, GitOperation.stage, GitCallArgs.Paths(fact.Path!)),
            ],
            GitHintKey.HunkApplyRejected =>
            [
                Git(PickAgainPurpose, GitOperation.hunks, GitCallArgs.Paths(PathPlaceholder)),
                Git(StageWholePurpose, GitOperation.stage, GitCallArgs.Paths(PathPlaceholder)),
            ],
            // A path holding a comma would be split as CSV, so it goes as a one-item JSON array.
            GitHintKey.HunksListed =>
            [
                Git(StageChosenPurpose, GitOperation.stage,
                    GitCallArgs.Paths(fact.Path!.Contains(',') ? System.Text.Json.JsonSerializer.Serialize(new[] { fact.Path }) : fact.Path),
                    GitCallArgs.HunkIds(fact.HunkIds!), GitCallArgs.HunkFingerprint(fact.HunkFingerprint!)),
            ],
            GitHintKey.StagedCountMismatch => [Git(VerifyStagedPurpose, GitOperation.diff, GitCallArgs.Ref("staged"))],
            GitHintKey.NoUnstagedChanges =>
            [
                Git(SeeWhatChangedPurpose, GitOperation.status),
                Git(CheckAlreadyStagedPurpose, GitOperation.diff, GitCallArgs.Ref("staged"), GitCallArgs.Paths(AnyPaths)),
            ],
            GitHintKey.DiffFailed => [Git(CheckRepositoryStatePurpose, GitOperation.status)],
            GitHintKey.ResetRefMissing => [Git(UnstageWithoutResetPurpose, GitOperation.unstage)],
            GitHintKey.RevertRefMissing => [Git(GetCommitHashPurpose, GitOperation.log)],
            GitHintKey.CheckoutBranchMissing =>
            [
                Remote(ListBranchesPurpose, GitRemoteOperation.branch),
                Remote(SwitchBranchPurpose, GitRemoteOperation.checkout),
            ],
            GitHintKey.RepositoryNotFound => [Load(LoadInsideRepositoryPurpose, LoadSolutionCallArgs.SolutionPath(SolutionPlaceholder))],
            GitHintKey.HunkFingerprintWithoutIds => [Git(GetHunkIdsPurpose, GitOperation.hunks)],
            GitHintKey.CommitHashUnknown => [Git(FindCommitPurpose, GitOperation.log)],
            GitHintKey.AmendPublished => [Git(UndoPushedPurpose, GitOperation.revert, GitCallArgs.Ref("HEAD"))],
            GitHintKey.NothingToAbort => [Git(SeeStatePurpose, GitOperation.status)],
            GitHintKey.RevertStaged => [Git(FinaliseRevertPurpose, GitOperation.commit)],
            GitHintKey.ConfigValueReadable =>
            [
                Remote(ReadConfigValuePurpose, GitRemoteOperation.config, GitRemoteCallArgs.Action(GitAction.get), GitRemoteCallArgs.ConfigKey(fact.Name!)),
            ],
            GitHintKey.ListWorktrees =>
            [
                Remote(InspectWorktreesPurpose, GitRemoteOperation.worktree, GitRemoteCallArgs.Action(GitAction.list)),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(fact), fact.Key, "No rendering for this Git hint key."),
        };

        return calls.OfType<ResponseHint>().ToList();
    }
}
