using RoslynSentinel.Git;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.GitOps;

/// <summary>
/// Renders the tool-side hint text (sentences and call fragments that name other tools) for the keys the Git engine
/// attaches to a result, and applies them to the result at the tool boundary.
/// </summary>
internal static class GitHintText
{
    /// <summary>The slot a key's rendered text goes into.</summary>
    internal static GitHintSlot SlotOf(GitTextHintKey key) => GitHintKeySlots.Of(key);

    /// <summary>The rendered tool-side text for a key and its call facts.</summary>
    internal static string Render(GitTextHintKey key, GitHintFacts? facts)
    {
        return key switch
        {
            GitTextHintKey.PathNotFound => GitErrorDetails.PathNotFound,
            GitTextHintKey.IgnoredPath => GitErrorDetails.IgnoredPath,
            GitTextHintKey.NothingToCommit => GitErrorDetails.NothingToCommit,
            GitTextHintKey.OperationInProgress => GitErrorDetails.OperationInProgress,
            GitTextHintKey.RefRequiredReset => GitErrorDetails.RefRequiredReset,
            GitTextHintKey.RefRequiredRevert => GitErrorDetails.RefRequiredRevert,
            GitTextHintKey.RefRequiredCheckout => GitErrorDetails.RefRequiredCheckout,
            GitTextHintKey.RefRequiredStash => GitErrorDetails.RefRequiredStash,
            GitTextHintKey.RefRequiredTag => GitErrorDetails.RefRequiredTag,
            GitTextHintKey.RefRequiredWorktree => GitErrorDetails.RefRequiredWorktree,
            GitTextHintKey.AlreadyExists => GitErrorDetails.AlreadyExists,
            GitTextHintKey.TargetNotFound => GitErrorDetails.TargetNotFound,
            GitTextHintKey.InvalidName => GitErrorDetails.InvalidName,
            GitTextHintKey.WorkingTreeDirty => GitErrorDetails.WorkingTreeDirty,
            GitTextHintKey.NoChanges => GitErrorDetails.NoChanges,
            GitTextHintKey.StashConflict => GitErrorDetails.StashConflict,
            GitTextHintKey.Refused => GitErrorDetails.Refused,
            GitTextHintKey.HunkUnsupported => GitErrorDetails.HunkUnsupported,
            GitTextHintKey.HunkSelection => GitErrorDetails.HunkSelection,
            GitTextHintKey.IndexLocked => GitErrorDetails.IndexLocked(facts?.LockPath ?? string.Empty),
            GitTextHintKey.HookRejected => GitErrorDetails.HookRejected,
            GitTextHintKey.HunkStale => GitErrorDetails.HunkStale,
            GitTextHintKey.PassActionExample => $"Pass action, e.g. {ToolCallHint.Call("GitRemote", ("operation", facts?.Operation ?? string.Empty), ("action", "list"))}.",
            GitTextHintKey.ConfigActionUsage => $"Valid actions are get, set and unset; get takes configKey, set takes configKey and configValue, unset takes configKey. For example {ToolCallHint.Call("GitRemote", ("operation", "config"), ("action", "get"), ("configKey", "user.name"))}.",
            GitTextHintKey.ConfigValueRequired => $"Pass configValue with action=set; an empty string is a valid value. For example {ToolCallHint.Call("GitRemote", ("operation", "config"), ("action", "set"), ("configKey", "user.name"), ("configValue", "Ada"))}.",
            GitTextHintKey.TagDeleteCall => ToolCallHint.Call("GitRemote", ("operation", "tag"), ("action", "delete"), ("tagName", facts?.Name ?? string.Empty)),
            GitTextHintKey.StashListCall => ToolCallHint.Call("GitRemote", ("operation", "stash"), ("action", "list")),
            GitTextHintKey.GitStatusCall => ToolCallHint.Call("Git", ("operation", "status")),
            GitTextHintKey.StashRollbackUnverified => $"Call {ToolCallHint.Call("Git", ("operation", "status"))} to see the tree; {ToolCallHint.Call("GitRemote", ("operation", "stash"), ("action", "list"))} shows the stash entries.",
            GitTextHintKey.WorktreeBranchNotFoundOptions => $"Pass createBranch=true to create it (optionally with startPoint), or list the existing branches with {ToolCallHint.Call("GitRemote", ("operation", "branch"))}.",
            GitTextHintKey.WorktreeListCall => ToolCallHint.Call("GitRemote", ("operation", "worktree"), ("action", "list")),
            GitTextHintKey.WorktreeOnlyLinkedRemovable => $"Only linked worktrees can be removed; {ToolCallHint.Call("GitRemote", ("operation", "worktree"), ("action", "list"))} shows which entry has IsMain false.",
            GitTextHintKey.WorktreeRemoveCurrentSwitch => $"Call {ToolCallHint.Call("LoadSolution", ("solutionPath", "<path to .slnx>"))} on a solution in a different worktree, then remove this one from there.",
            GitTextHintKey.WorktreeRemoveDiscardCall => ToolCallHint.Call("GitRemote", ("operation", "worktree"), ("action", "remove"), ("worktreePath", facts?.Path ?? string.Empty), ("discardUncommittedChanges", "true")),
            GitTextHintKey.GitDiffStagedAnyPathsCall => ToolCallHint.Call("Git", ("operation", "diff"), ("ref", "staged"), ("paths", "...")),
            GitTextHintKey.GitDiffFailedRetry => $"Call {ToolCallHint.Call("Git", ("operation", "status"))} to check the repository state, then retry.",
            GitTextHintKey.GitStageAnyPathsCall => ToolCallHint.Call("Git", ("operation", "stage"), ("paths", "...")),
            GitTextHintKey.GitHunksCall => ToolCallHint.Call("Git", ("operation", "hunks")),
            GitTextHintKey.GitHunksPathCall => ToolCallHint.Call("Git", ("operation", "hunks"), ("paths", facts?.Path ?? string.Empty)),
            GitTextHintKey.GitStagePathCall => ToolCallHint.Call("Git", ("operation", "stage"), ("paths", facts?.Path ?? string.Empty)),
            GitTextHintKey.HunkApplyRejectedNextStep => $"Re-run {ToolCallHint.Call("Git", ("operation", "hunks"), ("paths", "<path>"))} and pick again, or stage the whole file with {ToolCallHint.Call("Git", ("operation", "stage"), ("paths", "<path>"))}.",
            GitTextHintKey.GitAbortCall => ToolCallHint.Call("Git", ("operation", "abort")),
            GitTextHintKey.GitUnstageCall => ToolCallHint.Call("Git", ("operation", "unstage")),
            GitTextHintKey.GitRemoteCheckoutCall => ToolCallHint.Call("GitRemote", ("operation", "checkout")),
            GitTextHintKey.GitDiffStagedCall => ToolCallHint.Call("Git", ("operation", "diff"), ("ref", "staged")),
            GitTextHintKey.TagCreateUndoCall => ToolCallHint.Call("GitRemote", ("operation", "tag"), ("action", "create"), ("tagName", facts?.Name ?? string.Empty), ("ref", facts?.Hash ?? string.Empty)),
            GitTextHintKey.StashDiskNote => $"Tracked files changed on disk; call {ToolCallHint.Call("LoadSolution", ("forceReload", "true"))} before editing C#.",
            GitTextHintKey.WorktreeAddNote => $"Use {ToolCallHint.Call("LoadSolution", ("solutionPath", "<path to .slnx>"))} on a .slnx inside {facts?.Path ?? string.Empty} to work in it; mutating Git operations always target the loaded solution's repo.",
            GitTextHintKey.GitRemoteBranchDeleteCall => ToolCallHint.Call("GitRemote", ("operation", "branch"), ("deleteBranch", "true")),
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, "No text is defined for this hint key.")
        };
    }

    /// <summary>Renders every hint on <paramref name="result"/> into its slot and returns the same result.</summary>
    internal static T Apply<T>(T result) where T : GitResult
    {
        var hints = result.Hints;
        if (hints is null || hints.Count == 0)
        {
            return result;
        }

        Dictionary<GitTextHintKey, GitHintFacts?>? inlineFacts = null;
        foreach (var hint in hints)
        {
            switch (SlotOf(hint.Key))
            {
                case GitHintSlot.ErrorDetail:
                    result.ErrorDetail = Render(hint.Key, hint.Facts);
                    break;
                case GitHintSlot.ErrorReplace:
                    result.Error = Render(hint.Key, hint.Facts);
                    break;
                case GitHintSlot.NotePrefix:
                    // A result type without a Note has nothing to join onto; the hint is dropped.
                    if (TryGetNote(result, out var prefixedNote))
                    {
                        var sentence = Render(hint.Key, hint.Facts);
                        SetNote(result, string.IsNullOrEmpty(prefixedNote) ? sentence : sentence + " " + prefixedNote);
                    }
                    break;
                case GitHintSlot.NoteSuffix:
                    if (TryGetNote(result, out var suffixedNote))
                    {
                        var sentence = Render(hint.Key, hint.Facts);
                        SetNote(result, string.IsNullOrEmpty(suffixedNote) ? sentence : suffixedNote + " " + sentence);
                    }
                    break;
                case GitHintSlot.Inline:
                    inlineFacts ??= new Dictionary<GitTextHintKey, GitHintFacts?>();
                    inlineFacts.TryAdd(hint.Key, hint.Facts); // the first hint with a key supplies its facts
                    break;
                default:
                    break;
            }
        }

        if (inlineFacts is not null)
        {
            result.Error = ReplaceTokens(result.Error, inlineFacts);
            result.ErrorDetail = ReplaceTokens(result.ErrorDetail, inlineFacts);
            if (TryGetNote(result, out var note))
            {
                SetNote(result, ReplaceTokens(note, inlineFacts));
            }

            // GitStageHunksResult.Warning carries a tool call too; it is the only Warning that does (Inline slot only).
            if (result is GitStageHunksResult stageResult)
            {
                stageResult.Warning = ReplaceTokens(stageResult.Warning, inlineFacts);
            }
        }

        return result;
    }

    /// <summary>Replaces every well-formed token whose key has an entry in <paramref name="facts"/>; any other text, including a token with no matching hint, stays as is.</summary>
    private static string? ReplaceTokens(string? text, Dictionary<GitTextHintKey, GitHintFacts?> facts)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        var copiedUpTo = 0;
        var index = text.IndexOf('[');
        while (index >= 0)
        {
            if (GitHintTokens.TryRead(text, index, out var key, out var length) && facts.TryGetValue(key, out var keyFacts))
            {
                builder.Append(text, copiedUpTo, index - copiedUpTo).Append(Render(key, keyFacts));
                copiedUpTo = index + length;
                index = text.IndexOf('[', copiedUpTo);
            }
            else
            {
                index = text.IndexOf('[', index + 1);
            }
        }

        return builder.Append(text, copiedUpTo, text.Length - copiedUpTo).ToString();
    }

    /// <summary>Reads the Note of the seven result types that have one; false for every other type.</summary>
    private static bool TryGetNote(GitResult result, out string? note)
    {
        switch (result)
        {
            case GitCheckoutResult r:
                note = r.Note;
                return true;
            case GitTagResult r:
                note = r.Note;
                return true;
            case GitConfigResult r:
                note = r.Note;
                return true;
            case GitStashResult r:
                note = r.Note;
                return true;
            case GitHunksResult r:
                note = r.Note;
                return true;
            case GitStageHunksResult r:
                note = r.Note;
                return true;
            case GitWorktreeResult r:
                note = r.Note;
                return true;
            default:
                note = null;
                return false;
        }
    }

    /// <summary>Writes the Note of the seven result types that have one; a no-op for every other type.</summary>
    private static void SetNote(GitResult result, string? note)
    {
        switch (result)
        {
            case GitCheckoutResult r:
                r.Note = note;
                break;
            case GitTagResult r:
                r.Note = note;
                break;
            case GitConfigResult r:
                r.Note = note;
                break;
            case GitStashResult r:
                r.Note = note;
                break;
            case GitHunksResult r:
                r.Note = note;
                break;
            case GitStageHunksResult r:
                r.Note = note;
                break;
            case GitWorktreeResult r:
                r.Note = note;
                break;
            default:
                break;
        }
    }

    /// <summary>The tool-side advice appended to the engine's factual text for a root-lookup failure.</summary>
    internal static string RenderRootFailure(GitRootFailure failure)
    {
        return failure == GitRootFailure.NoRepositoryFound
            ? "If the repository is elsewhere, call " + ToolCallHint.Call("LoadSolution", ("solutionPath", "<path to .slnx>")) + " with a solution inside it first."
            : string.Empty;
    }

    /// <summary>The engine's factual root-lookup error with the rendered advice (if any) appended after one separating space.</summary>
    internal static string JoinRootFailure(string error, GitRootFailure failure)
    {
        var advice = RenderRootFailure(failure);
        return advice.Length == 0 ? error : error + " " + advice;
    }

    /// <summary>
    /// The envelope <c>warningDetails</c> text for a list result the engine cut short (status, tag list, stash list, hunks):
    /// what was returned, the totals and the parameter that raises the cap. Null when the result is complete or has no cap.
    /// </summary>
    internal static string? TruncationWarning(GitResult result)
    {
        return result switch
        {
            GitStatusResult s when IsStatusCapped(s) =>
                $"Status is truncated: {s.TotalStagedCount} staged, {s.TotalUnstagedCount} unstaged and {s.TotalUntrackedCount} untracked entries in total, " +
                $"and each list shows only its first {Math.Max(s.Staged.Count, Math.Max(s.Unstaged.Count, s.Untracked.Count))}. " +
                "stagedByStatus and unstagedByStatus hold the per-status counts; maxEntries (up to 5000) lists every entry.",
            GitTagResult t when t.TotalCount > t.Tags.Count =>
                $"Tag list is truncated: {t.Tags.Count} of {t.TotalCount} tags returned; count (up to 100) returns more.",
            GitStashResult s when s.TotalCount > s.Entries.Count =>
                $"Stash list is truncated: {s.Entries.Count} of {s.TotalCount} entries returned; count (up to 100) returns more.",
            GitHunksResult h when h.TotalHunks > h.Hunks.Count =>
                $"Hunk list is truncated: {h.Hunks.Count} of {h.TotalHunks} hunks listed; count (up to 100) lists more. The fingerprint still covers the whole file diff.",
            _ => null,
        };
    }

    // The engine sets the Total*Count fields only on the capped branch, so a total above the listed count means the lists were cut.
    private static bool IsStatusCapped(GitStatusResult s)
    {
        return (s.TotalStagedCount ?? 0) > s.Staged.Count
            || (s.TotalUnstagedCount ?? 0) > s.Unstaged.Count
            || (s.TotalUntrackedCount ?? 0) > s.Untracked.Count;
    }
}

/// <summary>Next-step text paired with <see cref="GitErrorCodes"/> in ResultError.Detail; the text home <see cref="GitHintText.Render"/> delegates to.</summary>
internal static class GitErrorDetails
{
    internal static string PathNotFound => $"Paths must be repo-relative and inside the repository root. Call {ToolCallHint.Call("Git", ("operation", "status"))} to list changed and untracked paths, then retry with exact names.";
    internal const string IgnoredPath = "Remove the ignored entries from paths, or un-ignore them in .gitignore, then retry. This tool never force-adds ignored files.";
    internal static string NothingToCommit => $"Stage changes first with {ToolCallHint.Call("Git", ("operation", "stage"), ("paths", "..."))}, or pass paths/scope on the commit call. Call {ToolCallHint.Call("Git", ("operation", "status"))} to see what changed.";
    internal static string OperationInProgress => $"Call {ToolCallHint.Call("Git", ("operation", "abort"))} to back out of the in-progress operation, or resolve the conflicts in the working tree and commit.";
    internal static string RefRequiredReset => $"Pass ref, e.g. ref: \"HEAD~1\" to undo the last commit with the working tree kept, or call {ToolCallHint.Call("Git", ("operation", "unstage"))} to unstage without moving HEAD.";
    internal static string RefRequiredRevert => $"Pass ref, e.g. a hash taken from {ToolCallHint.Call("Git", ("operation", "log"))}.";
    internal static string RefRequiredCheckout => $"Pass branchName, with createBranch=true if it does not exist yet. {ToolCallHint.Call("GitRemote", ("operation", "branch"))} lists existing branches.";
    internal static string RefRequiredStash => $"Pass stashIndex (0 = newest). {ToolCallHint.Call("GitRemote", ("operation", "stash"), ("action", "list"))} shows every entry.";
    internal static string RefRequiredTag => $"Pass tagName, e.g. {ToolCallHint.Call("GitRemote", ("operation", "tag"), ("action", "create"), ("tagName", "v1.0.0"))}.";
    internal const string RefRequiredWorktree = "Pass worktreePath (absolute, outside the repo) and, for add, branchName.";
    internal static string AlreadyExists => $"Use a different name or path, or inspect the existing entry first with {ToolCallHint.Call("GitRemote", ("operation", "tag"), ("action", "list"))}, {ToolCallHint.Call("GitRemote", ("operation", "worktree"), ("action", "list"))} or {ToolCallHint.Call("GitRemote", ("operation", "branch"))}. This tool never overwrites an existing tag, branch or worktree.";
    internal static string TargetNotFound => $"Check the exact name with {ToolCallHint.Call("GitRemote", ("operation", "tag"), ("action", "list"))}, {ToolCallHint.Call("GitRemote", ("operation", "stash"), ("action", "list"))}, {ToolCallHint.Call("GitRemote", ("operation", "worktree"), ("action", "list"))} or {ToolCallHint.Call("GitRemote", ("operation", "branch"))}, then retry.";
    internal const string InvalidName = "Use a name that git accepts: no spaces, no '..', '~', '^', ':' or trailing '.lock'. Then retry.";
    internal static string WorkingTreeDirty => $"Commit them ({ToolCallHint.Call("Git", ("operation", "commit"))}) or stash them ({ToolCallHint.Call("GitRemote", ("operation", "stash"), ("action", "push"))}) first; applying onto a dirty tree can mix the two sets of changes. {ToolCallHint.Call("Git", ("operation", "status"))} lists the changed paths.";
    internal static string NoChanges => $"Nothing to act on. Call {ToolCallHint.Call("Git", ("operation", "status"))} to see what changed, then retry with the paths that have changes.";
    internal static string StashConflict => $"Check out the commit or branch the stash was created on ({ToolCallHint.Call("GitRemote", ("operation", "checkout"))}), then apply again; {ToolCallHint.Call("GitRemote", ("operation", "stash"), ("action", "list"))} shows where each entry was made.";
    internal const string Refused = "Take the safe alternative the message names, then retry. Nothing was changed.";
    internal static string HunkUnsupported => $"Stage the whole file with {ToolCallHint.Call("Git", ("operation", "stage"), ("paths", "<path>"))} instead, or use a file kind that has text hunks.";
    internal static string HunkSelection => $"Call {ToolCallHint.Call("Git", ("operation", "hunks"), ("paths", "<path>"))} and pass hunkIds or lineRange exactly as it lists them.";
    internal static string IndexLocked(string lockPath) => $"Another git process holds {lockPath}. Wait for it to finish and retry the commit; if no git process is running, the lock is stale and deleting that file clears it.";
    internal const string HookRejected = "The text above ends with the hook's own output. Fix what the hook reports and commit again; the hooks live in .git/hooks, or in the directory named by core.hooksPath.";
    internal static string HunkStale => $"Re-run {ToolCallHint.Call("Git", ("operation", "hunks"), ("paths", "<path>"))} and pick again with the new hunkFingerprint. Nothing was staged.";
}
