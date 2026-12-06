using RoslynSentinel.Git;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// Pins the rendered text of Git hint sites that no scenario test reaches ("renderer-pinned only", plan Step 2f):
/// each expected string is the original engine expression copied before the site moved onto a hint key, so a drift
/// in <see cref="GitHintText"/> or in the engine prose around an Inline token shows here. The engine-to-facts wiring is
/// verified by reading the diff, not by these tests.
/// </summary>
[TestFixture]
[Category("GitHint")]
public class GitHintRenderLiteralTests
{
    [Test]
    public void StashRestore_CountMismatchNote_RendersOriginalText()
    {
        // Original: $" Expected {expected} stash entries afterwards but found {entriesAfter}; check {call}."
        const int expected = 1;
        const int entriesAfter = 2;
        var original = $" Expected {expected} stash entries afterwards but found {entriesAfter}; check {ToolCallHint.Call("GitRemote", ("operation", "stash"), ("action", "list"))}.";
        var result = new GitStashResult
        {
            Action = "pop",
            Note = $" Expected {expected} stash entries afterwards but found {entriesAfter}; check {GitHintTokens.Inline(GitTextHintKey.StashListCall)}.",
            Hints = [new GitTextHint(GitTextHintKey.StashListCall)]
        };

        var applied = GitHintText.Apply(result);

        Assert.That(applied.Note, Is.EqualTo(original));
    }

    [Test]
    public void StashRestore_UnverifiedCleanError_RendersOriginalText()
    {
        // Original: $"git stash {action} failed: {stderr}. The tree could not be verified clean afterwards" + ""
        //   + $"; stash entries: {entriesNow} (was {entriesBefore}). The stash entry was kept. Run {call} before editing."
        const string action = "apply";
        const string stderr = "boom";
        const int entriesNow = 2;
        const int entriesBefore = 3;
        var original = $"git stash {action} failed: {stderr}. The tree could not be verified clean afterwards" +
                       "" +
                       $"; stash entries: {entriesNow} (was {entriesBefore}). The stash entry was kept. Run {ToolCallHint.Call("Git", ("operation", "status"))} before editing.";
        var result = new GitStashResult
        {
            Action = action,
            IsError = true,
            Error = $"git stash {action} failed: {stderr}. The tree could not be verified clean afterwards" +
                    "" +
                    $"; stash entries: {entriesNow} (was {entriesBefore}). The stash entry was kept. Run {GitHintTokens.Inline(GitTextHintKey.GitStatusCall)} before editing.",
            Hints = [new GitTextHint(GitTextHintKey.GitStatusCall)]
        };

        var applied = GitHintText.Apply(result);

        Assert.That(applied.Error, Is.EqualTo(original));
    }

    [Test]
    public void StashRollbackConflict_UnverifiedRollback_RendersOriginalErrorAndDetail()
    {
        // Original Error: $"Applying stash@{{{stashIndex}}} conflicts, and the rollback could not be verified ({string.Join("; ", failed)}). "
        //   + $"The stash entry was kept. Run {call} before editing."
        // Original ErrorDetail: $"Call {status call} to see the tree; {stash list call} shows the stash entries."
        const int stashIndex = 0;
        var failed = new List<string> { "git reset --merge exited 1", "stash entry count is 2, expected 3" };
        var originalError = $"Applying stash@{{{stashIndex}}} conflicts, and the rollback could not be verified ({string.Join("; ", failed)}). " +
                            $"The stash entry was kept. Run {ToolCallHint.Call("Git", ("operation", "status"))} before editing.";
        var originalDetail = $"Call {ToolCallHint.Call("Git", ("operation", "status"))} to see the tree; {ToolCallHint.Call("GitRemote", ("operation", "stash"), ("action", "list"))} shows the stash entries.";
        var result = new GitStashResult
        {
            Action = "apply",
            IsError = true,
            Error = $"Applying stash@{{{stashIndex}}} conflicts, and the rollback could not be verified ({string.Join("; ", failed)}). " +
                    $"The stash entry was kept. Run {GitHintTokens.Inline(GitTextHintKey.GitStatusCall)} before editing.",
            Hints = [new GitTextHint(GitTextHintKey.StashRollbackUnverified), new GitTextHint(GitTextHintKey.GitStatusCall)]
        };

        var applied = GitHintText.Apply(result);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(applied.Error, Is.EqualTo(originalError));
            Assert.That(applied.ErrorDetail, Is.EqualTo(originalDetail));
            Assert.That(GitHintText.Render(GitTextHintKey.StashRollbackUnverified, null), Is.EqualTo(originalDetail));
        }
    }

    [Test]
    public void WorktreeRemove_RemoveFailedError_RendersOriginalText()
    {
        // Original (stillThere false): $"git worktree remove failed: {stderr}. " + $"Check its state with {call}."
        const string stderr = "boom";
        var original = $"git worktree remove failed: {stderr}. " +
                       $"Check its state with {ToolCallHint.Call("GitRemote", ("operation", "worktree"), ("action", "list"))}.";
        var result = new GitWorktreeResult
        {
            Action = "remove",
            IsError = true,
            Error = $"git worktree remove failed: {stderr}. " + $"Check its state with {GitHintTokens.Inline(GitTextHintKey.WorktreeListCall)}.",
            Hints = [new GitTextHint(GitTextHintKey.WorktreeListCall)]
        };

        var applied = GitHintText.Apply(result);

        Assert.That(applied.Error, Is.EqualTo(original));
    }

    [Test]
    public void LoadDiff_GitDiffFailedDetail_RendersOriginalText()
    {
        // Original ErrorDetail (LoadDiffForPathAsync, git diff exit code not 0):
        //   $"Call {ToolCallHint.Call("Git", ("operation", "status"))} to check the repository state, then retry."
        // Original Error: $"git diff failed: {CleanGitStderr(raw.Stderr)}. Nothing was changed." (engine text, unchanged)
        var original = $"Call {ToolCallHint.Call("Git", ("operation", "status"))} to check the repository state, then retry.";
        var result = new GitHunksResult
        {
            Path = "a.txt",
            IsError = true,
            Error = "git diff failed: boom. Nothing was changed.",
            Hints = [new GitTextHint(GitTextHintKey.GitDiffFailedRetry)]
        };

        var applied = GitHintText.Apply(result);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(applied.ErrorDetail, Is.EqualTo(original));
            Assert.That(GitHintText.Render(GitTextHintKey.GitDiffFailedRetry, null), Is.EqualTo(original));
        }
    }

    [Test]
    public void StageHunks_ApplyRejectedDetail_RendersOriginalText()
    {
        // Original ErrorDetail (StageHunksAsync, git apply exit code not 0):
        //   $"Re-run {ToolCallHint.Call("Git", ("operation", "hunks"), ("paths", "<path>"))} and pick again, or stage the whole file with {ToolCallHint.Call("Git", ("operation", "stage"), ("paths", "<path>"))}."
        var original = $"Re-run {ToolCallHint.Call("Git", ("operation", "hunks"), ("paths", "<path>"))} and pick again, or stage the whole file with {ToolCallHint.Call("Git", ("operation", "stage"), ("paths", "<path>"))}.";
        var result = new GitStageHunksResult
        {
            Path = "a.txt",
            IsError = true,
            Error = "git apply rejected the selected hunks: boom. Nothing was staged.",
            Hints = [new GitTextHint(GitTextHintKey.HunkApplyRejectedNextStep)]
        };

        var applied = GitHintText.Apply(result);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(applied.ErrorDetail, Is.EqualTo(original));
            Assert.That(GitHintText.Render(GitTextHintKey.HunkApplyRejectedNextStep, null), Is.EqualTo(original));
        }
    }

    [Test]
    public void TryGetGitRoot_NoRepositoryFound_FactsPlusRenderedAdviceEqualsOriginalText()
    {
        // Original engine text: $"No git repository found. Searched upward from the server's base directory and working directory without finding a .git entry, and no solution is loaded to search from either. If the repository is elsewhere, call {ToolCallHint.Call("LoadSolution", ("solutionPath", "<path to .slnx>"))} with a solution inside it first."
        var original = $"No git repository found. Searched upward from the server's base directory and working directory without finding a .git entry, and no solution is loaded to search from either. If the repository is elsewhere, call {ToolCallHint.Call("LoadSolution", ("solutionPath", "<path to .slnx>"))} with a solution inside it first.";
        const string engineFacts = "No git repository found. Searched upward from the server's base directory and working directory without finding a .git entry, and no solution is loaded to search from either.";

        var advice = GitHintText.RenderRootFailure(GitRootFailure.NoRepositoryFound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(engineFacts + " " + advice, Is.EqualTo(original));
            Assert.That(GitHintText.JoinRootFailure(engineFacts, GitRootFailure.NoRepositoryFound), Is.EqualTo(original));
        }
    }

    [Test]
    public void TryGetGitRoot_RepoPathAndSolutionDirectoryFailures_RenderNoAdvice()
    {
        // Originals carried no tool-call text: the whole message is the engine's fact text (the "Pass repoPath" sentence
        // names the Git tool's own parameter), so the renderer must add nothing for these causes.
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GitHintText.RenderRootFailure(GitRootFailure.RepoPathNotARepository), Is.Empty);
            Assert.That(GitHintText.RenderRootFailure(GitRootFailure.SolutionDirectoryNotInRepository), Is.Empty);
        }
    }

    [Test]
    public void StageHunks_RemainingCountMismatchWarning_RendersOriginalText()
    {
        // Original Warning (BuildStageHunksResultAsync; renderer-pinned only: the mismatch has no cheap scenario):
        //   $"Staged {selection.WholeHunks.Count + selection.SubHunks.Count} hunk(s) but the remaining count is {remaining?.ToString() ?? "unknown"} " +
        //   $"(expected {expected}); verify with {ToolCallHint.Call("Git", ("operation", "diff"), ("ref", "staged"))}."
        const int staged = 2;
        const string remaining = "unknown";
        const int expected = 1;
        var original = $"Staged {staged} hunk(s) but the remaining count is {remaining} " +
                       $"(expected {expected}); verify with {ToolCallHint.Call("Git", ("operation", "diff"), ("ref", "staged"))}.";
        var result = new GitStageHunksResult
        {
            Path = "a.txt",
            Warning = $"Staged {staged} hunk(s) but the remaining count is {remaining} " +
                      $"(expected {expected}); verify with {GitHintTokens.Inline(GitTextHintKey.GitDiffStagedCall)}.",
            Hints = [new GitTextHint(GitTextHintKey.GitDiffStagedCall)]
        };

        var applied = GitHintText.Apply(result);

        Assert.That(applied.Warning, Is.EqualTo(original));
    }
}
