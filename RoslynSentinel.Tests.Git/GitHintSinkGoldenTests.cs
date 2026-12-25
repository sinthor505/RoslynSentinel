using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Git;
using RoslynSentinel.Git.Vocabulary;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Common.ResultContract;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Git;

// Golden pins for the text that passes through each pass-through sink of GitService: the methods that copy Error and
// ErrorDetail from one result into another. A sink that stops carrying a hint would change one of these literals.
// Sinks 1-4 are pinned through the tool classes (GitTools / GitRemoteTools). Sink 5 (the index-changed HunkStale) is
// reachable only through the afterHunkDiffLoaded constructor argument, so it is pinned on the engine directly.
// Literals were captured by running this fixture; git's own stderr is embedded in some of them and depends on the git
// version, and commit hashes are interpolated.
// Sibling of GitHintInlineGoldenCommitMiscTests, GitHintInlineGoldenHunkStageTests and GitHintTableGoldenTests.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Category("GitTools")]
[Category("OutOfProcess")] // starts git processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitHintSinkGoldenTests
{
    private string _repoDir = null!;
    private string _pullRoot = null!;
    private GitService _gitTools = null!;
    private GitRemoteService _gitRemote = null!;

    [SetUp]
    public void SetUp()
    {
        _repoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitGoldenSink_" + Guid.NewGuid());
        _pullRoot = _repoDir + "-pull";
        GitTestRepo.InitRepo(_repoDir);
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "readme");
        GitTestRepo.CommitAll(_repoDir, "init");

        // Same wiring as GitHintInlineGoldenHunkStageTests: the tools only need the fake solution path to find the git root.
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(_repoDir, "Fake.sln") };
        _gitTools = new GitService(workspaceManager, NullLogger<GitService>.Instance);
        _gitRemote = new GitRemoteService(workspaceManager, NullLogger<GitRemoteService>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        DeleteTree(_repoDir);
        DeleteTree(_pullRoot);
    }

    // Sink 1, AppendInProgressAsync: a commit attempted while a conflicting rebase is in progress.
    [Test]
    public async Task Commit_MidRebase_InProgressAdviceSinkAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        var baseBranch = GitTestRepo.RunGit(_repoDir, "rev-parse", "--abbrev-ref", "HEAD");
        GitTestRepo.RunGit(_repoDir, "checkout", "-b", "feature");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");
        GitTestRepo.CommitAll(_repoDir, "change a to two");
        GitTestRepo.RunGit(_repoDir, "checkout", baseBranch);
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "three");
        GitTestRepo.CommitAll(_repoDir, "change a to three");
        GitTestRepo.RunGit(_repoDir, "checkout", "feature");

        // Rebasing feature onto the base conflicts on a.txt and leaves the repo mid-rebase.
        var (rebaseExit, _, _) = GitTestRepo.RunGitRaw(_repoDir, "rebase", baseBranch);
        Assert.That(rebaseExit, Is.Not.EqualTo(0), "setup: the rebase must conflict");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden sink commit mid rebase",
            operation: GitOperation.commit,
            message: "should not land"));

        AssertGolden(
            result,
            GitErrorCodes.OperationInProgress,
            "git commit failed: U\ta.txt\nerror: Committing is not possible because you have unmerged files.\nhint: Fix them up in the work tree, and then use 'git add/rm <file>'\nhint: as appropriate to mark resolution and make a commit.\nfatal: Exiting because of an unresolved conflict. Repository is mid-rebase. Continuing it is not offered here; finish it in the shell, or back out (the branch returns to its pre-rebase state).",
            null,
            new GitHint(GitHintKey.OperationInProgress));
    }

    // Sink 1, AppendInProgressAsync: a conflicting revert leaves the repo mid-revert.
    [Test]
    public async Task Revert_ConflictingRevert_InProgressAdviceSinkAsync()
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
            reason: "golden sink revert conflict",
            operation: GitOperation.revert,
            @ref: twoHash));

        AssertGolden(
            result,
            GitErrorCodes.OperationInProgress,
            "error: could not revert " + twoShort + "... change a to two\nhint: After resolving the conflicts, mark them with\nhint: \"git add/rm <pathspec>\", then run\nhint: \"git revert --continue\".\nhint: You can instead skip this commit with \"git revert --skip\".\nhint: To abort and get back to the state before \"git revert\",\nhint: run \"git revert --abort\".\nhint: Disable this message with \"git config set advice.mergeConflict false\" Repository is mid-revert. Resolve the conflicts in the working tree and commit, or back out.",
            null,
            new GitHint(GitHintKey.OperationInProgress));
    }

    // Sink 1, AppendInProgressAsync via the GitRemote pull route: a pull whose merge conflicts leaves MERGE_HEAD behind.
    [Test]
    public async Task Pull_ConflictingMerge_InProgressAdviceSinkAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "base");
        GitTestRepo.CommitAll(_repoDir, "add a");
        var baseShort = GitTestRepo.RunGit(_repoDir, "rev-parse", "--short", "HEAD");
        var branch = GitTestRepo.RunGit(_repoDir, "rev-parse", "--abbrev-ref", "HEAD");
        var remote = Path.Combine(_pullRoot, "remote.git");
        var other = Path.Combine(_pullRoot, "other");
        Directory.CreateDirectory(_pullRoot);
        GitTestRepo.RunGit(_pullRoot, "init", "--bare", remote);
        GitTestRepo.RunGit(_repoDir, "remote", "add", "origin", remote);
        GitTestRepo.RunGit(_repoDir, "push", "-u", "origin", branch);
        GitTestRepo.RunGit(_repoDir, "config", "pull.rebase", "false");

        // A second clone pushes a conflicting change to a.txt; the local repo then commits a different one.
        GitTestRepo.RunGit(_pullRoot, "clone", remote, other);
        GitTestRepo.RunGit(other, "config", "user.name", "Test");
        GitTestRepo.RunGit(other, "config", "user.email", "test@example.com");
        File.WriteAllText(Path.Combine(other, "a.txt"), "remote");
        GitTestRepo.CommitAll(other, "remote change to a");
        GitTestRepo.RunGit(other, "push", "origin", branch);
        var remoteShort = GitTestRepo.RunGit(other, "rev-parse", "--short", "HEAD");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "local");
        GitTestRepo.CommitAll(_repoDir, "local change to a");

        var result = await ServiceError.ExpectAsync(() => _gitRemote.GitRemoteTool(
            reason: "golden sink pull conflict",
            operation: GitRemoteOperation.pull));

        AssertGolden(
            result,
            GitErrorCodes.OperationInProgress,
            "Auto-merging a.txt\r\nCONFLICT (content): Merge conflict in a.txt\r\nAutomatic merge failed; fix conflicts and then commit the result.\nFrom " + Path.Combine(_pullRoot, "remote") + "\n   " + baseShort + ".." + remoteShort + "  master     -> origin/master Repository is mid-merge. Resolve the conflicts in the working tree and commit, or back out.",
            null,
            new GitHint(GitHintKey.OperationInProgress));
    }

    // Sink 2, StageHunksAsync load copy: hunkIds on an untracked file fail in LoadFileDiffAsync and are copied as is.
    [Test]
    public async Task Stage_HunkIdsOnUntrackedFile_LoadFailureSinkAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "new.txt"), "untracked");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden sink stage untracked hunks",
            operation: GitOperation.stage,
            paths: "new.txt",
            hunkIds: "1",
            hunkFingerprint: "unused"));

        AssertGolden(
            result,
            GitErrorCodes.HunkUnsupported,
            "'new.txt' is untracked: untracked files have no hunks to choose from. Nothing was changed. Only a file kind with text hunks can be staged by hunk.",
            null,
            new GitHint(GitHintKey.HunkUnsupported));
    }

    // Sink 2, StageHunksAsync SelectHunks copy: hunkIds without a fingerprint is refused by SelectHunks and copied as is.
    [Test]
    public async Task Stage_HunkIdsWithoutFingerprint_SelectionFailureSinkAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden sink stage hunkIds no fingerprint",
            operation: GitOperation.stage,
            paths: "a.txt",
            hunkIds: "1"));

        AssertGolden(
            result,
            GitErrorCodes.HunkSelection,
            "hunkIds needs the hunkFingerprint that operation=hunks returns. Nothing was staged. Pass hunkIds or lineRange exactly as operation=hunks lists them.",
            null,
            new GitHint(GitHintKey.HunkSelectionInvalid));
    }

    // Sink 2, StageHunksAsync SelectHunks copy: a fingerprint that does not match the file is refused by SelectHunks.
    [Test]
    public async Task Stage_HunkIdsWrongFingerprint_SelectionFailureSinkAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden sink stage wrong fingerprint",
            operation: GitOperation.stage,
            paths: "a.txt",
            hunkIds: "1",
            hunkFingerprint: "not-the-fingerprint"));

        AssertGolden(
            result,
            GitErrorCodes.HunkStale,
            "'a.txt' changed since the hunks were listed (fingerprint not-the-fingerprint vs 82a8e5e4cb0c). Pick again with the new hunkFingerprint. Nothing was staged.",
            null,
            new GitHint(GitHintKey.HunkStale) { Path = "a.txt" });
    }

    // Sink 3, HunksAsync load copy: hunks of an untracked file fail in LoadFileDiffAsync and are copied into the GitHunksResult.
    [Test]
    public async Task Hunks_UntrackedFile_LoadFailureSinkAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "new.txt"), "untracked");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden sink hunks untracked",
            operation: GitOperation.hunks,
            paths: "new.txt"));

        AssertGolden(
            result,
            GitErrorCodes.HunkUnsupported,
            "'new.txt' is untracked: untracked files have no hunks to choose from. Nothing was changed. Only a file kind with text hunks can be staged by hunk.",
            null,
            new GitHint(GitHintKey.HunkUnsupported));
    }

    // Sink 4, CommitAsync stageResult.Error copy: scope=tracked with paths is refused by StageAsync, which sets only Error.
    [Test]
    public async Task Commit_ScopeTrackedIndexLocked_StageRefusalSinkAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "changed");
        File.WriteAllText(Path.Combine(_repoDir, ".git", "index.lock"), "");
        var lockPath = _repoDir.Replace('\\', '/') + "/.git/index.lock";

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden sink commit index locked",
            operation: GitOperation.commit,
            message: "should not land",
            scope: GitStageScope.tracked));

        AssertGolden(
            result,
            GitErrorCodes.Fallback,
            "git add failed: fatal: Unable to create '" + lockPath + "': File exists.\n\nAnother git process seems to be running in this repository, or the lock file may be stale",
            null);
    }

    // Not a copy: CommitAsync returns its own PathNotFound text for a listed path that does not exist. Pinned because the
    // brief asks for it; the sink-4 copy is the scope=tracked route above.
    [Test]
    public async Task Commit_MissingListedPath_DirectReturnAsync()
    {
        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden commit missing path",
            operation: GitOperation.commit,
            message: "should not land",
            paths: "nope.txt"));

        AssertGolden(
            result,
            GitErrorCodes.PathNotFound,
            "The following paths are not tracked and do not exist on disk: \"nope.txt\". Nothing was committed. Paths must be repo-relative and inside the repository root; retry with exact names.",
            null,
            new GitHint(GitHintKey.PathNotFound));
    }

    // Sink 5, StageHunksAsync HunkStale from IndexEntryChangedMessageAsync: the index changes after the hunk diff is loaded.
    // Reachable only through the engine's afterHunkDiffLoaded hook (GitTools never sets it), so the engine is built directly.
    [Test]
    public async Task Stage_IndexChangedUnderTheCall_EngineHunkStaleSinkAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");

        Action<string> changeIndexUnderTheCall = root =>
        {
            File.WriteAllText(Path.Combine(root, "a.txt"), "three");
            GitTestRepo.RunGit(root, "add", "a.txt");
        };
        var ops = new GitEngine(
            new FakeWorkspaceManager(WorkspaceAccess.ReadOnly),
            NullLogger<GitEngine>.Instance,
            GitReaders.Default,
            afterHunkDiffLoaded: changeIndexUnderTheCall);

        var hunks = await ops.HunksAsync(_repoDir, "a.txt", 20, CancellationToken.None);
        Assert.That(hunks.IsError, Is.False, "setup: hunks must list the unstaged change");

        // The index entry before the hook runs is the "was" blob; after the stage it is the "now" blob.
        var wasShort = GitTestRepo.RunGit(_repoDir, "rev-parse", "--short", ":a.txt");
        var result = await ops.StageHunksAsync(_repoDir, "a.txt", "1", hunks.Fingerprint, null, CancellationToken.None);
        var nowShort = GitTestRepo.RunGit(_repoDir, "rev-parse", "--short", ":a.txt");

        Assert.That(result.IsError, Is.True, "setup: the stage must be refused");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorKind, Is.EqualTo(GitErrorCodes.HunkStale));
            Assert.That(result.Error, Is.EqualTo(
                "The index entry for 'a.txt' changed between reading the diff and applying it (was " + wasShort + ", now " + nowShort + "): another session changed what is staged for this file. Select again from the current hunks with the new hunkFingerprint, or stage the whole file. Nothing was staged."));
            Assert.That(result.ErrorDetail, Is.Null);
            Assert.That(result.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.HunkIndexChanged) { Path = "a.txt" } }));
        }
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

    // Windows can leave .git object files read-only; clear that before the recursive delete.
    private static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }
}
