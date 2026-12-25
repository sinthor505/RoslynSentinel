using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Git;
using RoslynSentinel.Git.Vocabulary;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class GitHintRendererTests
{
    private const string CallingTool = "Git";

    // Each expected call is "tool|name=value;name=value|purpose". Purposes are literals on purpose (plan Q28).
    private static readonly Dictionary<GitHintKey, string[]> Cases = new()
    {
        [GitHintKey.ActionMissing] = ["GitRemote|operation=stash;action=list|to list the existing entries, as an example of passing action"],
        [GitHintKey.ConfigActionMissing] = ["GitRemote|operation=config;action=get;configKey=user.name|to read one key, as an example of passing action"],
        [GitHintKey.ConfigValueMissing] = ["GitRemote|operation=config;action=set;configKey=user.name;configValue=Ada|to set a value, as an example of passing configValue"],
        [GitHintKey.TagNameMissing] = ["GitRemote|operation=tag;action=create;tagName=v1.0.0|to create a tag, as an example of passing tagName"],
        [GitHintKey.TagAlreadyExists] =
        [
            "GitRemote|operation=tag;action=list|to inspect the existing tags",
            "GitRemote|operation=worktree;action=list|to inspect the existing worktrees",
            "GitRemote|operation=branch|to inspect the existing branches",
            "GitRemote|operation=tag;action=delete;tagName=v2|to delete the existing tag before recreating it",
        ],
        [GitHintKey.AlreadyExists] =
        [
            "GitRemote|operation=tag;action=list|to inspect the existing tags",
            "GitRemote|operation=worktree;action=list|to inspect the existing worktrees",
            "GitRemote|operation=branch|to inspect the existing branches",
        ],
        [GitHintKey.TargetNotFound] =
        [
            "GitRemote|operation=tag;action=list|to check the exact tag name, then retry",
            "GitRemote|operation=stash;action=list|to check the stash entries, then retry",
            "GitRemote|operation=worktree;action=list|to check the exact worktree path, then retry",
            "GitRemote|operation=branch|to check the exact branch name, then retry",
        ],
        [GitHintKey.TagDeleted] = ["GitRemote|operation=tag;action=create;tagName=v2;ref=abc1234|to undo the delete"],
        [GitHintKey.StashIndexMissing] = ["GitRemote|operation=stash;action=list|to see every entry"],
        [GitHintKey.WorkingTreeDirty] =
        [
            "Git|operation=commit|to commit the changes first",
            "GitRemote|operation=stash;action=push|to stash the changes first",
            "Git|operation=status|to list the changed paths",
        ],
        [GitHintKey.StashConflict] =
        [
            "GitRemote|operation=checkout|to check out the commit or branch the stash was created on, then apply again",
            "GitRemote|operation=stash;action=list|to see where each entry was made",
        ],
        [GitHintKey.StashRollbackUnverified] =
        [
            "Git|operation=status|to see the tree before editing",
            "GitRemote|operation=stash;action=list|to see the stash entries",
        ],
        [GitHintKey.StashRestoreUnverified] = ["Git|operation=status|to see the tree before editing"],
        [GitHintKey.NothingToStash] = ["Git|operation=status|to see what changed"],
        // The reload call comes from the service's WorkspaceReloadHint, not from this fact.
        [GitHintKey.StashChangedDisk] = [],
        [GitHintKey.StashCountMismatch] =
        [
            "GitRemote|operation=stash;action=list|to check the stash entries",
        ],
        [GitHintKey.WorktreeBranchMissing] = ["GitRemote|operation=branch|to list the existing branches"],
        [GitHintKey.WorktreeStateUnknown] = ["GitRemote|operation=worktree;action=list|to check the worktree's state"],
        [GitHintKey.WorktreeAdded] = ["LoadSolution|solutionPath=<path to .slnx>|to work in the new worktree"],
        [GitHintKey.WorktreeRemoveMain] = ["GitRemote|operation=worktree;action=list|to see which entry has IsMain false"],
        [GitHintKey.WorktreeRemoveCurrent] = ["LoadSolution|solutionPath=<path to .slnx>|to load a solution in a different worktree, then remove this one from there"],
        [GitHintKey.WorktreeRemoveDirty] = ["GitRemote|operation=worktree;action=remove;worktreePath=src/A.cs;discardUncommittedChanges=true|to delete it anyway and permanently lose those changes"],
        [GitHintKey.WorktreeBranchKept] = ["GitRemote|operation=branch;branchName=v2;deleteBranch=true|to delete the kept branch once merged"],
        [GitHintKey.PathNotFound] = ["Git|operation=status|to list changed and untracked paths"],
        [GitHintKey.NothingToCommit] =
        [
            "Git|operation=stage;paths=...|to stage changes first",
            "Git|operation=status|to see what changed",
        ],
        [GitHintKey.CommitLeftStaged] = ["Git|operation=unstage|to undo the staging"],
        [GitHintKey.OperationInProgress] = ["Git|operation=abort|to back out of the in-progress operation"],
        [GitHintKey.HunkUnsupported] = ["Git|operation=stage;paths=<path>|to stage the whole file instead"],
        [GitHintKey.HunkSelectionInvalid] = ["Git|operation=hunks;paths=<path>|to list the hunks and their hunkIds"],
        [GitHintKey.HunkCutUnsupported] =
        [
            "Git|operation=hunks;paths=src/A.cs|to list the hunks and pass their hunkIds",
            "Git|operation=stage;paths=src/A.cs|to stage the whole file",
        ],
        [GitHintKey.HunkStale] = ["Git|operation=hunks;paths=src/A.cs|to pick again with the new hunkFingerprint"],
        [GitHintKey.HunkIndexChanged] =
        [
            "Git|operation=hunks;paths=src/A.cs|to list the current hunks and select again",
            "Git|operation=stage;paths=src/A.cs|to stage the whole file",
        ],
        [GitHintKey.HunkApplyRejected] =
        [
            "Git|operation=hunks;paths=<path>|to list the hunks again and pick again",
            "Git|operation=stage;paths=<path>|to stage the whole file",
        ],
        [GitHintKey.HunksListed] = ["Git|operation=stage;paths=src/A.cs;hunkIds=1,2;hunkFingerprint=f00d|to stage these hunks; narrow hunkIds to stage only some of them"],
        [GitHintKey.StagedCountMismatch] = ["Git|operation=diff;ref=staged|to verify what was staged"],
        [GitHintKey.NoUnstagedChanges] =
        [
            "Git|operation=status|to see what changed",
            "Git|operation=diff;ref=staged;paths=...|to check whether the change is already staged",
        ],
        [GitHintKey.DiffFailed] = ["Git|operation=status|to check the repository state before retrying"],
        [GitHintKey.ResetRefMissing] = ["Git|operation=unstage|to unstage without moving HEAD"],
        [GitHintKey.RevertRefMissing] = ["Git|operation=log|to get a commit hash for ref"],
        [GitHintKey.CheckoutBranchMissing] =
        [
            "GitRemote|operation=branch|to list the existing branches",
            "GitRemote|operation=checkout|to switch once the branch is chosen",
        ],
        [GitHintKey.RepositoryNotFound] = ["LoadSolution|solutionPath=<path to .slnx>|to load a solution inside the repository first, if it is elsewhere"],
        [GitHintKey.HunkFingerprintWithoutIds] = ["Git|operation=hunks|to get hunkIds"],
        [GitHintKey.CommitHashUnknown] = ["Git|operation=log|to find the commit"],
        [GitHintKey.AmendPublished] = ["Git|operation=revert;ref=HEAD|to undo the pushed commit"],
        [GitHintKey.NothingToAbort] = ["Git|operation=status|to see the current state"],
        [GitHintKey.RevertStaged] = ["Git|operation=commit|to finalise the revert"],
        [GitHintKey.ConfigValueReadable] = ["GitRemote|operation=config;action=get;configKey=v2|to read the key's current value"],
        [GitHintKey.ListWorktrees] = ["GitRemote|operation=worktree;action=list|to inspect the existing worktrees"],
    };

    private static IEnumerable<GitHintKey> CaseKeys() => Cases.Keys;

    [TestCaseSource(nameof(CaseKeys))]
    public void Render_Key_CallsToolsWithArguments(GitHintKey key)
    {
        var hints = Render(key, _ => true);

        var expected = Cases[key];
        Assert.That(hints, Has.Count.EqualTo(expected.Length));
        for (var i = 0; i < expected.Length; i++)
        {
            var parts = expected[i].Split('|');
            var arguments = parts[1]
                .Split(';')
                .Select(pair => pair.Split('=', 2))
                .ToDictionary(pair => pair[0], pair => pair[1]);
            Assert.That(hints[i].Kind, Is.EqualTo(ResponseHintKind.NextCall));
            Assert.That(hints[i].Tool, Is.EqualTo(parts[0]));
            Assert.That(hints[i].Arguments, Is.EquivalentTo(arguments));
            Assert.That(hints[i].Text, Is.EqualTo(parts[2]));
        }
    }

    [TestCase("Git", GitHintKey.WorkingTreeDirty)]
    [TestCase("GitRemote", GitHintKey.WorkingTreeDirty)]
    public void Render_ToolNotCallable_OmitsThatCall(string blockedTool, GitHintKey key)
    {
        var hints = Render(key, tool => tool != blockedTool);

        var expected = Cases[key]
            .Select(entry => entry.Split('|'))
            .Where(parts => parts[0] != blockedTool)
            .Select(parts => parts[2])
            .ToList();
        Assert.That(expected, Is.Not.Empty.And.Count.LessThan(Cases[key].Length));
        Assert.That(hints.Select(hint => hint.Text), Is.EqualTo(expected));
    }

    [Test]
    public void Render_EveryKeyExceptNone_HasACase()
    {
        var keys = Enum.GetValues<GitHintKey>().Where(key => key != GitHintKey.None);

        Assert.That(Cases.Keys, Is.EquivalentTo(keys));
    }

    [TestCase(GitHintKey.None)]
    [TestCase((GitHintKey)9999)]
    public void Render_NoneOrUndefinedKey_Throws(GitHintKey key)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Render(key, _ => true));
    }

    // The two optional inputs a fact can carry each change one call; without them the plain call above is rendered.
    [Test]
    public void Render_AnnotatedTagAndFoundSolution_UseTheirValues()
    {
        IFactRenderer renderer = new GitHintRenderer();
        var context = new RenderContext(CallingTool, _ => true);

        var undo = renderer.Render(new GitHint(GitHintKey.TagDeleted) { Name = "v2", Hash = "abc1234", Annotated = true }, context).Single();
        var load = renderer.Render(new GitHint(GitHintKey.WorktreeAdded) { SolutionPath = "C:/wt/A.slnx" }, context).Single();

        Assert.That(undo.Text, Is.EqualTo("to undo the delete; add message to recreate it as an annotated tag"));
        Assert.That(load.Arguments!["solutionPath"].ToString(), Is.EqualTo("C:/wt/A.slnx"));
    }

    private static IReadOnlyList<ResponseHint> Render(GitHintKey key, Func<string, bool> isCallable)
    {
        IFactRenderer renderer = new GitHintRenderer();
        var fact = new GitHint(key)
        {
            Name = "v2",
            Hash = "abc1234",
            Path = "src/A.cs",
            HunkIds = "1,2",
            HunkFingerprint = "f00d",
            Operation = GitRemoteOperation.stash,
        };

        return renderer.Render(fact, new RenderContext(CallingTool, isCallable));
    }
}
