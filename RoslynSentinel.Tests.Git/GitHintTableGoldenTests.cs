using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Git;
using RoslynSentinel.Git.Vocabulary;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Common.ResultContract;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Git;

// Golden pins for the error code, message (ErrorData.Message and ErrorData.Detail) and facts of Git refusals,
// pinned through the tool classes (GitTools / GitRemoteTools), not GitService.
// A changed literal is a wording change and needs a decision, not a quiet update.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Category("GitTools")]
[Category("OutOfProcess")] // starts git processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitHintTableGoldenTests
{
    private string _repoDir = null!;
    private GitService _gitTools = null!;
    private GitRemoteService _gitRemote = null!;

    [SetUp]
    public void SetUp()
    {
        _repoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitGolden_" + Guid.NewGuid());
        GitTestRepo.InitRepo(_repoDir);
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "readme");
        GitTestRepo.CommitAll(_repoDir, "init");

        // Same wiring as GitToolsSmokeTests: the tools only need the fake solution path to find the git root.
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(_repoDir, "Fake.sln") };
        _gitTools = new GitService(workspaceManager, NullLogger<GitService>.Instance);
        _gitRemote = new GitRemoteService(workspaceManager, NullLogger<GitRemoteService>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        // Windows can leave .git object files read-only; clear that before the recursive delete.
        if (!Directory.Exists(_repoDir))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(_repoDir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_repoDir, recursive: true);
    }

    [Test]
    public async Task PathNotFound_StageMissingPath_PinsMessageAndDetailAsync()
    {
        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden path not found",
            operation: GitOperation.stage,
            scope: GitStageScope.listed,
            paths: "missing.txt"));

        AssertGolden(
            result,
            GitErrorCodes.PathNotFound,
            "The following paths are not tracked and do not exist on disk: \"missing.txt\". Nothing was staged. Paths must be repo-relative and inside the repository root; retry with exact names.",
            null,
            new GitHint(GitHintKey.PathNotFound));
    }

    [Test]
    public async Task IgnoredPath_StageIgnoredUntrackedFile_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, ".gitignore"), "ignored/\n");
        Directory.CreateDirectory(Path.Combine(_repoDir, "ignored"));
        File.WriteAllText(Path.Combine(_repoDir, "ignored", "file.txt"), "ignored content");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden ignored path",
            operation: GitOperation.stage,
            scope: GitStageScope.listed,
            paths: "ignored/file.txt"));

        AssertGolden(
            result,
            GitErrorCodes.IgnoredPath,
            "The following paths are ignored by .gitignore: \"ignored/file.txt\". git add -f is not offered, so ignored files are never force-added. Remove them from the list or un-ignore them in .gitignore to stage them, then retry. Nothing was staged.",
            null);
    }

    [Test]
    public async Task NothingToCommit_CommitOnCleanTree_PinsMessageAndDetailAsync()
    {
        var branch = GitTestRepo.RunGit(_repoDir, "rev-parse", "--abbrev-ref", "HEAD");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden nothing to commit",
            operation: GitOperation.commit,
            message: "nothing here"));

        AssertGolden(
            result,
            GitErrorCodes.NothingToCommit,
            "git commit failed: On branch " + branch + "\r\nnothing to commit, working tree clean\nNothing is staged; paths or scope on the commit call also select what to commit.",
            null,
            new GitHint(GitHintKey.NothingToCommit));
    }

    [Test]
    public async Task OperationInProgress_ConflictingRevert_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");
        var twoHash = GitTestRepo.CommitAll(_repoDir, "change a to two");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "three");
        GitTestRepo.CommitAll(_repoDir, "change a to three");
        var twoShort = GitTestRepo.RunGit(_repoDir, "rev-parse", "--short", twoHash);

        // Reverting "two" after "three" conflicts on a.txt and leaves the repo mid-revert.
        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden revert conflict",
            operation: GitOperation.revert,
            @ref: twoHash));

        AssertGolden(
            result,
            GitErrorCodes.OperationInProgress,
            "error: could not revert " + twoShort + "... change a to two\n"
            + "hint: After resolving the conflicts, mark them with\n"
            + "hint: \"git add/rm <pathspec>\", then run\n"
            + "hint: \"git revert --continue\".\n"
            + "hint: You can instead skip this commit with \"git revert --skip\".\n"
            + "hint: To abort and get back to the state before \"git revert\",\n"
            + "hint: run \"git revert --abort\".\n"
            + "hint: Disable this message with \"git config set advice.mergeConflict false\" Repository is mid-revert. Resolve the conflicts in the working tree and commit, or back out.",
            null,
            new GitHint(GitHintKey.OperationInProgress));
    }

    [Test]
    public async Task RefRequiredReset_ResetWithoutRef_PinsMessageAndDetailAsync()
    {
        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden reset without ref",
            operation: GitOperation.reset,
            mode: GitResetMode.soft));

        AssertGolden(
            result,
            GitErrorCodes.RefRequired,
            "reset needs an explicit ref, e.g. ref: \"HEAD~1\" to undo the last commit (working tree kept). Nothing was reset.",
            null,
            new GitHint(GitHintKey.ResetRefMissing));
    }

    [Test]
    public async Task RefRequiredRevert_RevertWithoutRef_PinsMessageAndDetailAsync()
    {
        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden revert without ref",
            operation: GitOperation.revert));

        AssertGolden(
            result,
            GitErrorCodes.RefRequired,
            "ref is required for operation=revert: pass ref, e.g. a commit hash.",
            null,
            new GitHint(GitHintKey.RevertRefMissing));
    }

    [Test]
    public async Task RefRequiredCheckout_CheckoutWithoutBranchName_PinsMessageAndDetailAsync()
    {
        var result = await ServiceError.ExpectAsync(() => _gitRemote.GitRemoteTool(
            reason: "golden checkout without branch",
            operation: GitRemoteOperation.checkout));

        AssertGolden(
            result,
            GitErrorCodes.RefRequired,
            "branchName is required for operation=checkout. Pass the branch to switch to, and createBranch=true if it doesn't exist yet.",
            null,
            new GitHint(GitHintKey.CheckoutBranchMissing));
    }

    [Test]
    public async Task RefRequiredStash_StashApplyWithoutIndex_PinsMessageAndDetailAsync()
    {
        var result = await ServiceError.ExpectAsync(() => _gitRemote.GitRemoteTool(
            reason: "golden stash apply without index",
            operation: GitRemoteOperation.stash,
            action: GitAction.apply));

        AssertGolden(
            result,
            GitErrorCodes.RefRequired,
            "git stash apply needs stashIndex (0 = newest). Nothing was changed.",
            null,
            new GitHint(GitHintKey.StashIndexMissing));
    }

    [Test]
    public async Task RefRequiredTag_TagCreateWithoutTagName_PinsMessageAndDetailAsync()
    {
        var result = await ServiceError.ExpectAsync(() => _gitRemote.GitRemoteTool(
            reason: "golden tag create without name",
            operation: GitRemoteOperation.tag,
            action: GitAction.create));

        AssertGolden(
            result,
            GitErrorCodes.RefRequired,
            "git tag create needs tagName. Nothing was changed.",
            null,
            new GitHint(GitHintKey.TagNameMissing));
    }

    [Test]
    public async Task RefRequiredWorktree_WorktreeAddWithoutPath_PinsMessageAndDetailAsync()
    {
        var result = await ServiceError.ExpectAsync(() => _gitRemote.GitRemoteTool(
            reason: "golden worktree add without path",
            operation: GitRemoteOperation.worktree,
            action: GitAction.add,
            branchName: "golden-branch"));

        AssertGolden(
            result,
            GitErrorCodes.RefRequired,
            "git worktree add needs worktreePath. worktreePath is an absolute path outside the repository. add also takes branchName. Nothing was changed.",
            null);
    }

    [Test]
    public async Task AlreadyExists_TagCreateOnExistingTag_PinsMessageAndDetailAsync()
    {
        GitTestRepo.RunGit(_repoDir, "tag", "v1.0.0");
        var headShort = GitTestRepo.RunGit(_repoDir, "rev-parse", "--short", "HEAD");

        var result = await ServiceError.ExpectAsync(() => _gitRemote.GitRemoteTool(
            reason: "golden tag already exists",
            operation: GitRemoteOperation.tag,
            action: GitAction.create,
            tagName: "v1.0.0"));

        AssertGolden(
            result,
            GitErrorCodes.AlreadyExists,
            "Tag 'v1.0.0' already exists (points at " + headShort + "). An existing tag is never overwritten or moved. Use a new name, or delete it first and recreate. Nothing was changed.",
            null,
            new GitHint(GitHintKey.TagAlreadyExists) { Name = "v1.0.0" });
    }

    // Asserts the refusal shape and then the full literals for the error code, the Message (ErrorData.Message) and the
    // rendered Detail (ErrorData.Detail). Assert.Multiple reports every mismatch in one run.
    private static void AssertGolden(ResultError result, string errorCode, string message, string? detail, params GitHint[] facts)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorCode, Is.EqualTo(errorCode));
            Assert.That(result.Message, Is.EqualTo(message));
            Assert.That(result.Detail, Is.EqualTo(detail));
            Assert.That(result.Facts, Is.EqualTo(facts));
        }
    }
}
