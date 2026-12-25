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

// Golden pins for the inline hunk and stage texts (Error and ErrorDetail, with the tool calls rendered), pinned through the
// tool class GitTools, not GitService. Literals were captured from the pre-extraction source; a changed literal is a wording
// change and needs a decision, not a quiet update. Sites with no cheap GitTools trigger are renderer-pinned only (see report).
// Sibling of GitHintTableGoldenHunksTests (table detail) and GitHintInlineGoldenTagStashTests.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Category("GitTools")]
[Category("OutOfProcess")] // starts git processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitHintInlineGoldenHunkStageTests
{
    private string _repoDir = null!;
    private GitService _gitTools = null!;

    [SetUp]
    public void SetUp()
    {
        _repoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitGoldenHunkStage_" + Guid.NewGuid());
        GitTestRepo.InitRepo(_repoDir);
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "readme");
        GitTestRepo.CommitAll(_repoDir, "init");

        // Same wiring as GitHintTableGoldenHunksTests: the tools only need the fake solution path to find the git root.
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(_repoDir, "Fake.sln") };
        _gitTools = new GitService(workspaceManager, NullLogger<GitService>.Instance);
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
    public async Task NoChanges_HunksOfCleanTrackedFile_PinsMessageAndDetailAsync()
    {
        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden hunks no unstaged changes",
            operation: GitOperation.hunks,
            paths: "README.md"));

        AssertGolden(
            result,
            GitErrorCodes.NoChanges,
            "No unstaged changes in 'README.md'; the change may already be staged. Nothing to act on; retry with the paths that have changes. Nothing was changed.",
            null,
            new GitHint(GitHintKey.NoUnstagedChanges));
    }

    [Test]
    public async Task HunkUnsupported_HunksOfUntrackedFile_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "new.txt"), "untracked");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden hunks untracked",
            operation: GitOperation.hunks,
            paths: "new.txt"));

        AssertGolden(
            result,
            GitErrorCodes.HunkUnsupported,
            "'new.txt' is untracked: untracked files have no hunks to choose from. Nothing was changed. Only a file kind with text hunks can be staged by hunk.",
            null,
            new GitHint(GitHintKey.HunkUnsupported));
    }

    [Test]
    public async Task HunkSelection_HunksOfTwoFiles_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "a");
        File.WriteAllText(Path.Combine(_repoDir, "b.txt"), "b");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden hunks two paths",
            operation: GitOperation.hunks,
            paths: "a.txt,b.txt"));

        AssertGolden(
            result,
            GitErrorCodes.HunkSelection,
            "hunks works on one file at a time; got 2. Nothing was changed. Pass hunkIds or lineRange exactly as operation=hunks lists them.",
            null,
            new GitHint(GitHintKey.HunkSelectionInvalid));
    }

    [Test]
    public async Task HunkSelection_StageHunkIdsWithoutFingerprint_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden stage hunkIds no fingerprint",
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

    [Test]
    public async Task HunkStale_StageWithWrongFingerprint_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden stage stale fingerprint",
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

    [Test]
    public async Task HunkSelection_StageHunkIdsOutOfRange_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden stage hunkIds out of range",
            operation: GitOperation.stage,
            paths: "a.txt",
            hunkIds: "9",
            hunkFingerprint: "82a8e5e4cb0c"));

        AssertGolden(
            result,
            GitErrorCodes.HunkSelection,
            "Hunk id 9 is out of range. Valid hunk ids are 1 to 1. Hunks (id: new-file lines): 1: 1. Nothing was staged. Pass hunkIds or lineRange exactly as operation=hunks lists them.",
            null,
            new GitHint(GitHintKey.HunkSelectionInvalid));
    }

    [Test]
    public async Task HunkSelection_StageLineRangeNotNumbers_PinsMessageAndDetailAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "one");
        GitTestRepo.CommitAll(_repoDir, "add a");
        File.WriteAllText(Path.Combine(_repoDir, "a.txt"), "two");

        var result = await ServiceError.ExpectAsync(() => _gitTools.GitTool(
            reason: "golden stage lineRange not numbers",
            operation: GitOperation.stage,
            paths: "a.txt",
            lineRange: "abc"));

        AssertGolden(
            result,
            GitErrorCodes.HunkSelection,
            "'abc' is not a valid line range. Use a single new-file line number like \"52\" or a range like \"40-80\". Hunks (id: new-file lines): 1: 1. Nothing was staged. Pass hunkIds or lineRange exactly as operation=hunks lists them.",
            null,
            new GitHint(GitHintKey.HunkSelectionInvalid));
    }

    // Asserts the refusal shape and then the full literals for the error code, the Message (ErrorData.Message) and the
    // rendered Detail (ErrorData.Detail), then the facts. Assert.Multiple reports every mismatch in one run.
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
