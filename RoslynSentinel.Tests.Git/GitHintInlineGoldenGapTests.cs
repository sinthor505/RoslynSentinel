using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Git;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Tools.Core.Envelope;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Git;

// Golden pins for the Step 2 gap sites the first golden fixtures did not reach: the config set refusal without a value (ActionRequired),
// the worktree remove refusal for the worktree the loaded solution is in (IsCurrent), the lineRange refusal that cuts a hunk whose body
// cannot be cut (SelectHunks), and the success note of a discarded dirty worktree removal. Pinned through GitTools / GitRemoteTools, not GitService.
// Literals were captured from the pre-extraction source; a changed literal is a wording change and needs a decision, not a quiet update.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Category("GitTools")]
[Category("OutOfProcess")] // starts git processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitHintInlineGoldenGapTests
{
    private string _repoDir = null!;
    private string _worktreeRoot = null!;
    private GitService _gitTools = null!;
    private GitRemoteService _gitRemote = null!;

    [SetUp]
    public void SetUp()
    {
        _repoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitGoldenGap_" + Guid.NewGuid());
        // Worktrees live in their own temp root, outside the repository (the Refused rule), and are removed in TearDown.
        _worktreeRoot = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitGoldenGapRoot_" + Guid.NewGuid());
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
        DeleteTree(_worktreeRoot);
        DeleteTree(_repoDir);
    }

    [Test]
    public async Task ConfigSet_WithoutValue_PinsMessageAndDetailAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden config set without value",
            operation: GitRemoteOperation.config,
            action: GitAction.set,
            configKey: "user.email"));

        AssertGolden(
            result,
            GitErrorCodes.ActionRequired,
            "action=set needs configValue (got none); an empty string is a valid value. Nothing was changed.",
            null,
            new GitHint(GitHintKey.ConfigValueMissing));
    }

    [Test]
    public async Task WorktreeRemove_LoadedSolutionIsInsideTheWorktree_PinsMessageAndDetailAsync()
    {
        var path = Path.Combine(_worktreeRoot, "wt-current");
        await AddWorktreeAsync(path, "golden-current");
        // The loaded solution sits in the linked worktree, so this tool operates in that worktree and the remove is refused.
        var inside = new GitRemoteService(
            new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(path, "Fake.sln") },
            NullLogger<GitRemoteService>.Instance);

        var result = await TestCall.Run(() => inside.GitRemoteTool(
            reason: "golden worktree remove current",
            operation: GitRemoteOperation.worktree,
            action: GitAction.remove,
            worktreePath: path));

        // The tool names the solution's own worktree path; the loaded solution sits in it, so the path is interpolated.
        AssertGolden(
            result,
            GitErrorCodes.Refused,
            "Worktree '" + path + "' is the worktree git operations run in (the loaded solution's repository); removing it would delete the directory the server is working in. Nothing was removed.",
            null,
            new GitHint(GitHintKey.WorktreeRemoveCurrent));
    }

    [Test]
    public async Task StageLineRange_CutWouldJoinUnterminatedLine_PinsMessageAndDetailAsync()
    {
        // Old line 10 has no newline; a range that misses the first added line would glue "new 10" onto it.
        var baseLines = string.Concat(Enumerable.Range(1, 9).Select(n => "line " + n + "\n"));
        File.WriteAllText(Path.Combine(_repoDir, "f.txt"), baseLines + "line 10");
        GitTestRepo.CommitAll(_repoDir, "add f");
        var workingLines = string.Concat(Enumerable.Range(1, 8).Select(n => "line " + n + "\n"));
        File.WriteAllText(Path.Combine(_repoDir, "f.txt"), workingLines + "new 9\nnew 10\nnew 11\n");

        var result = await TestCall.Run(() => _gitTools.GitTool(
            reason: "golden stage line range cut would join",
            operation: GitOperation.stage,
            paths: "f.txt",
            lineRange: "10-11"));

        AssertGolden(
            result,
            GitErrorCodes.HunkSelection,
            "Hunk 1 spans lines 9-11 but only partly lies in 10-11. The body of hunk 1 is not a run of removed lines followed by a run of added lines (or its cut would join text onto a final line without a newline), so it cannot be cut at that range. Widen the range to 9-11 to take the whole hunk, pass hunkIds, or stage the whole file. Hunks (id: new-file lines): 1: 9-11. Nothing was staged. Pass hunkIds or lineRange exactly as operation=hunks lists them.",
            null,
            new GitHint(GitHintKey.HunkCutUnsupported) { Path = "f.txt" });
    }

    [Test]
    public async Task WorktreeRemove_DirtyWithDiscard_PinsNoteAsync()
    {
        var path = Path.Combine(_worktreeRoot, "wt-discard");
        await AddWorktreeAsync(path, "golden-discard");
        File.WriteAllText(Path.Combine(path, "dirty.txt"), "uncommitted");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden worktree remove discard",
            operation: GitRemoteOperation.worktree,
            action: GitAction.remove,
            worktreePath: path,
            discardUncommittedChanges: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(((GitWorktreeResult)result.SuccessData!).Note, Is.EqualTo(
            "Removed '" + path + "' and discarded uncommitted changes in 1 path(s). They are not recoverable. "
            + "The branch 'golden-discard' was kept."));
        Assert.That(result.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.WorktreeBranchKept) }));
    }

    private async Task AddWorktreeAsync(string path, string branch)
    {
        var added = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden setup add worktree",
            operation: GitRemoteOperation.worktree,
            action: GitAction.add,
            branchName: branch,
            createBranch: true,
            worktreePath: path));
        Assert.That(added.IsError, Is.False, "setup: worktree add must succeed");
    }

    private static void DeleteTree(string dir)
    {
        // Windows can leave .git object files read-only; clear that before the recursive delete.
        if (!Directory.Exists(dir))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(dir, recursive: true);
    }

    // Asserts the refusal shape and then the full literals for the error code, the Message (ErrorData.Message) and the
    // rendered Detail (ErrorData.Detail). Assert.Multiple reports every mismatch in one run.
    private static void AssertGolden(SentinelCallToolResult<object> result, string errorCode, string message, string? detail, params GitHint[] facts)
    {
        Assert.That(result.IsError, Is.True, "fixture must produce a refusal");
        Assert.That(result.IsError, Is.True, "fixture must produce a refusal");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(errorCode));
            Assert.That(result.ErrorData?.Message, Is.EqualTo(message));
            Assert.That(result.ErrorData?.Detail, Is.EqualTo(detail));
            Assert.That(result.Facts, Is.EqualTo(facts));
        }
    }
}
