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

// Golden pins for the inline (hand-written) failure texts of the tag, stash and config operations (ErrorData.Message and
// ErrorData.Detail), pinned through the tool classes (GitTools / GitRemoteTools), not GitService. Literals are captured from
// the pre-extraction source; a changed literal is a wording change and needs a decision, not a quiet update.
// Sibling of GitHintTableGoldenTests and GitHintTableGoldenHunksTests (table texts only).
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Category("GitTools")]
[Category("OutOfProcess")] // starts git processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitHintInlineGoldenTagStashTests
{
    private string _repoDir = null!;
    private GitService _gitTools = null!;
    private GitRemoteService _gitRemote = null!;

    [SetUp]
    public void SetUp()
    {
        _repoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitGoldenTagStash_" + Guid.NewGuid());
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
    public async Task Refused_TagWithNoAction_PinsMessageAndDetailAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden tag no action",
            operation: GitRemoteOperation.tag));

        AssertGolden(result, GitErrorCodes.ActionRequired, "operation=tag needs action to be one of: list, create, delete (got none). Nothing was changed.", null,
            new GitHint(GitHintKey.ActionMissing) { Operation = GitRemoteOperation.tag });
    }

    [Test]
    public async Task Refused_ConfigWithPushAction_PinsMessageAndDetailAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden config bad action",
            operation: GitRemoteOperation.config,
            action: GitAction.push));

        AssertGolden(result, GitErrorCodes.ActionRequired, "operation=config needs action to be one of: get, set, unset (got push). get takes configKey, set takes configKey and configValue, unset takes configKey. Nothing was changed.", null,
            new GitHint(GitHintKey.ConfigActionMissing));
    }

    [Test]
    public async Task Refused_ConfigSetOfNonWritableKey_PinsMessageAndDetailAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden config set refused key",
            operation: GitRemoteOperation.config,
            action: GitAction.set,
            configKey: "core.bare",
            configValue: "true"));

        AssertGolden(result, GitErrorCodes.Refused, "Config key 'core.bare' is not one this operation writes. Nothing was changed.", "Writable keys: roslynsentinel.*, user.name, user.email, core.autocrlf, core.eol, core.safecrlf, core.longpaths, pull.rebase, push.default, init.defaultBranch, branch.<name>.remote, branch.<name>.merge, branch.<name>.rebase.",
            new GitHint(GitHintKey.ConfigValueReadable) { Name = "core.bare" });
    }

    [Test]
    public async Task Refused_ConfigSetOfDeniedKey_CarriesNoFactAsync()
    {
        // Not writable, and get refuses it too, so no read is suggested.
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden config set denied key",
            operation: GitRemoteOperation.config,
            action: GitAction.set,
            configKey: "http.token",
            configValue: "x"));

        Assert.That(result.IsError, Is.True, "fixture must produce a refusal");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(GitErrorCodes.Refused));
        Assert.That(result.Facts, Is.Empty);
    }

    [Test]
    public async Task AlreadyExists_TagCreateOfExistingTag_PinsMessageAndDetailAsync()
    {
        GitTestRepo.RunGit(_repoDir, "tag", "v1");
        var shortHead = GitTestRepo.RunGit(_repoDir, "rev-parse", "--short", "HEAD").Trim();

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden tag exists",
            operation: GitRemoteOperation.tag,
            action: GitAction.create,
            tagName: "v1"));

        AssertGolden(
            result,
            GitErrorCodes.AlreadyExists,
            "Tag 'v1' already exists (points at " + shortHead + "). An existing tag is never overwritten or moved. Use a new name, or delete it first and recreate. Nothing was changed.",
            null,
            new GitHint(GitHintKey.TagAlreadyExists) { Name = "v1" });
    }

    [Test]
    public async Task WorkingTreeDirty_StashApplyOntoDirtyTree_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");
        var pushed = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden stash setup",
            operation: GitRemoteOperation.stash,
            action: GitAction.push));
        Assert.That(pushed.IsError, Is.False, "setup: stash push must succeed");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "three");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden stash apply dirty",
            operation: GitRemoteOperation.stash,
            action: GitAction.apply,
            stashIndex: 0));

        AssertGolden(
            result,
            GitErrorCodes.WorkingTreeDirty,
            "Cannot apply stash@{0}: the tracked tree has uncommitted changes in: a.txt. Commit or stash them first; applying onto a dirty tree can mix the two sets of changes. Nothing was changed.",
            null,
            new GitHint(GitHintKey.WorkingTreeDirty));
    }

    [Test]
    public async Task Fallback_StashApplyBlockedByUntrackedFile_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        // A stash that adds b.txt; after the stash b.txt is gone from the tree and the index.
        File.WriteAllText(Path.Combine(_repoDir, "b.txt"), "from stash");
        GitTestRepo.RunGit(_repoDir, "add", "b.txt");
        var pushed = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden stash setup",
            operation: GitRemoteOperation.stash,
            action: GitAction.push));
        Assert.That(pushed.IsError, Is.False, "setup: stash push must succeed");
        // An untracked file at the same path makes git refuse the apply without touching the tracked tree.
        File.WriteAllText(Path.Combine(_repoDir, "b.txt"), "untracked in the way");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden stash apply untracked",
            operation: GitRemoteOperation.stash,
            action: GitAction.apply,
            stashIndex: 0));

        AssertGolden(result, GitErrorCodes.Fallback, "git stash apply failed: error: The following untracked working tree files would be overwritten by merge:\n\tb.txt\nPlease move or remove them before you merge.\nAborting. Nothing was changed.", null);
    }

    [Test]
    public async Task StashConflict_StashApplyConflictsWithTree_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");
        var pushed = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden stash setup",
            operation: GitRemoteOperation.stash,
            action: GitAction.push));
        Assert.That(pushed.IsError, Is.False, "setup: stash push must succeed");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "three");
        GitTestRepo.CommitAll(_repoDir, "change a to three");

        // The stash was made on "one" and changes a.txt again, so applying it onto "three" conflicts and is rolled back.
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(
            reason: "golden stash apply conflict",
            operation: GitRemoteOperation.stash,
            action: GitAction.apply,
            stashIndex: 0));

        AssertGolden(
            result,
            GitErrorCodes.StashConflict,
            "Applying stash@{0} conflicts with the current tree in: a.txt. The attempt was rolled back (git reset --merge): the tracked tree is clean again and stash@{0} was kept. Nothing was changed. Apply it again from the commit or branch it was created on.",
            null,
            new GitHint(GitHintKey.StashConflict));
    }

    // Asserts the refusal shape and then the full literals for the error code, the Message (ErrorData.Message) and the
    // rendered Detail (ErrorData.Detail). Assert.Multiple reports every mismatch in one run.
    private static void AssertGolden(SentinelCallToolResult<object> result, string errorCode, string message, string? detail, params GitHint[] facts)
    {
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
