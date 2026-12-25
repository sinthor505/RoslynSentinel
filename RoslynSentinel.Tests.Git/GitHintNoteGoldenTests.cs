using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Git;
using RoslynSentinel.Git.Vocabulary;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.GitOps;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Git;

// Golden pins for the success notes (SuccessData.Note) that the engine builds from hand-written text, a tool call or
// the shared StashDiskNote property, pinned through the tool classes (GitTools / GitRemoteTools), not GitService.
// Literals are captured from the pre-extraction source; a changed literal is a wording change and needs a decision,
// not a quiet update. The worktree add and remove notes are pinned by GitHintInlineGoldenWorktreeTests.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Category("GitTools")]
[Category("OutOfProcess")] // starts git processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitHintNoteGoldenTests
{
    private string _repoDir = null!;
    private GitService _gitTools = null!;
    private GitRemoteService _gitRemote = null!;

    [SetUp]
    public void SetUp()
    {
        _repoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitGoldenNote_" + Guid.NewGuid());
        GitTestRepo.InitRepo(_repoDir);
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "readme");
        GitTestRepo.CommitAll(_repoDir, "init");

        // Same wiring as GitToolsSmokeTests: the tools only need the fake solution path to find the git root.
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(_repoDir, "Fake.sln") };
        _gitTools = new GitService(workspaceManager, NullLogger<GitService>.Instance);
        _gitRemote = new GitRemoteService(workspaceManager, NullLogger<GitRemoteService>.Instance);
    }

    // A stash that rewrote tracked files reports the reload of the loaded solution beside the Git fact.
    private IEngineHint[] StashDiskFacts() =>
    [
        new WorkspaceReloadHint(Path.Combine(_repoDir, "Fake.sln")),
        new GitHint(GitHintKey.StashChangedDisk),
    ];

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
    public async Task TagDelete_LightweightTag_PinsNoteAsync()
    {
        GitTestRepo.RunGit(_repoDir, "tag", "v1");
        var shortHead = GitTestRepo.RunGit(_repoDir, "rev-parse", "--short", "HEAD").Trim();

        var result = await _gitRemote.GitRemoteTool(
            reason: "golden tag delete lightweight",
            operation: GitRemoteOperation.tag,
            action: GitAction.delete,
            tagName: "v1");

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (GitTagResult)result;
        Assert.That(data.Action, Is.EqualTo("delete"));
        Assert.That(data.Deleted, Is.EqualTo("v1"));
        Assert.That(data.Note, Is.EqualTo("Deleted locally only."));
        Assert.That(data.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.TagDeleted) { Name = "v1", Hash = shortHead } }));
    }

    [Test]
    public async Task TagDelete_AnnotatedTag_PinsNoteAsync()
    {
        GitTestRepo.RunGit(_repoDir, "tag", "-a", "v2", "-m", "release");
        var shortHead = GitTestRepo.RunGit(_repoDir, "rev-parse", "--short", "HEAD").Trim();

        var result = await _gitRemote.GitRemoteTool(
            reason: "golden tag delete annotated",
            operation: GitRemoteOperation.tag,
            action: GitAction.delete,
            tagName: "v2");

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (GitTagResult)result;
        Assert.That(data.Deleted, Is.EqualTo("v2"));
        Assert.That(data.Note, Is.EqualTo(
            "Deleted locally only. The tag was annotated; recreating it does not restore its message and tagger."));
        Assert.That(data.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.TagDeleted) { Name = "v2", Hash = shortHead, Annotated = true } }));
    }

    [Test]
    [Category("MessageTextSubject")] // golden pin: the note wording is what tells the caller there is no undo
    public async Task TagDelete_TagOnATree_OffersNoUndoFactAsync()
    {
        var tree = GitTestRepo.RunGit(_repoDir, "rev-parse", "HEAD^{tree}").Trim();
        GitTestRepo.RunGit(_repoDir, "tag", "v3", tree);

        var result = await _gitRemote.GitRemoteTool(
            reason: "golden tag delete tree",
            operation: GitRemoteOperation.tag,
            action: GitAction.delete,
            tagName: "v3");

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (GitTagResult)result;
        Assert.That(data.Deleted, Is.EqualTo("v3"));
        Assert.That(data.Note, Is.EqualTo("Deleted locally only. The tag did not point at a commit, so this tool cannot recreate it."));
        Assert.That(data.Facts, Is.Empty);
    }

    [Test]
    public async Task StashPush_TrackedChanges_PinsNoteAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "changed");

        var result = await _gitRemote.GitRemoteTool(
            reason: "golden stash push note",
            operation: GitRemoteOperation.stash,
            action: GitAction.push);

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (GitStashResult)result;
        Assert.That(data.Action, Is.EqualTo("push"));
        Assert.That(data.Created, Is.True);
        Assert.That(data.Note, Is.EqualTo(
            "Tracked files changed on disk. Staged changes come back unstaged on pop/apply (--index is not used)."));
        Assert.That(data.Facts, Is.EqualTo(StashDiskFacts()));
    }

    [Test]
    public async Task StashRestore_ApplyKeepsEntry_PinsNoteAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "changed");
        var pushed = await _gitRemote.GitRemoteTool(
            reason: "golden stash setup",
            operation: GitRemoteOperation.stash,
            action: GitAction.push);
        Assert.That(ServiceError.IsError(pushed), Is.False);

        var result = await _gitRemote.GitRemoteTool(
            reason: "golden stash apply note",
            operation: GitRemoteOperation.stash,
            action: GitAction.apply,
            stashIndex: 0);

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (GitStashResult)result;
        Assert.That(data.Action, Is.EqualTo("apply"));
        Assert.That(data.Note, Is.EqualTo(
            "Tracked files changed on disk. Staged state is not restored (--index is not used)."
            + " stash@{0} was applied and kept; 1 stash entry total."));
        Assert.That(data.Facts, Is.EqualTo(StashDiskFacts()));
    }

    [Test]
    public async Task StashRestore_PopDropsEntry_PinsNoteAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "changed");
        var pushed = await _gitRemote.GitRemoteTool(
            reason: "golden stash setup",
            operation: GitRemoteOperation.stash,
            action: GitAction.push);
        Assert.That(ServiceError.IsError(pushed), Is.False);

        var result = await _gitRemote.GitRemoteTool(
            reason: "golden stash pop note",
            operation: GitRemoteOperation.stash,
            action: GitAction.pop,
            stashIndex: 0);

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (GitStashResult)result;
        Assert.That(data.Action, Is.EqualTo("pop"));
        Assert.That(data.Note, Is.EqualTo(
            "Tracked files changed on disk. Staged state is not restored (--index is not used)."
            + " stash@{0} was applied and dropped; 0 stash entries left."));
        Assert.That(data.Facts, Is.EqualTo(StashDiskFacts()));
    }

    [Test]
    public async Task Hunks_OneUnstagedFile_PinsNoteAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "changed");

        var result = await _gitTools.GitTool(
            reason: "golden hunks note",
            operation: GitOperation.hunks,
            paths: "README.md");

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (GitHunksResult)result;
        Assert.That(data.TotalHunks, Is.EqualTo(1));
        Assert.That(data.Note, Is.EqualTo("Hunks are zero-context: adjacent edits are separate hunks."));
        Assert.That(data.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.HunksListed) { Path = "README.md", HunkIds = "1", HunkFingerprint = data.Fingerprint } }));
    }

    // stage has no repoPath, so a stage call would act on the loaded repo, not the listed one.
    [Test]
    public async Task Hunks_WithRepoPath_OffersNoStageFactAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "changed");

        var result = await _gitTools.GitTool(
            reason: "hunks of a named repo",
            operation: GitOperation.hunks,
            paths: "README.md",
            repoPath: _repoDir);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(((GitHunksResult)result).Facts, Is.Empty);
    }
}
