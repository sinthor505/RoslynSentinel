using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// Branch, checkout, remote (push/fetch/pull), tag, stash and worktree operations, split out of the
/// Git tool so the always-loaded Git schema stays small. Delegates to the same GitService methods.
/// Deliberately NOT marked [UnrecoverableBreaker]: only the read-oriented Git tool is allowed while
/// the unrecoverable breaker is tripped.
/// </summary>
[McpServerToolType]
public class GitRemoteTools
{
    private readonly GitRemoteService _gitRemoteService;
    private readonly ILogger<GitRemoteTools> _logger;

    public GitRemoteTools(IWorkspaceManager workspaceManager,
        ILogger<GitRemoteTools> logger)
    {
        _logger = logger;
        _gitRemoteService = new GitRemoteService(workspaceManager, logger);
    }

    [McpServerTool(Name = "GitRemote")]
    [Produces(DataTag.Report)]
    [Description("Git branch, checkout, push, fetch, pull, tag, stash, worktree and config. status, log, diff, commit, stage and the rest are the Git tool.")]
    public Task<SentinelCallToolResult<object>> GitRemoteTool(
    [Description(ToolParams.Reason)] ToolCallReason reason,
    [Description("Requirements. branch: omit branchName to list, else creates it from startPoint (deleteBranch=true deletes it). checkout: branchName required; createBranch=true creates it from startPoint if missing. push/fetch/pull: remoteName (default origin). tag: action; create/delete need tagName. stash: action; apply/pop need stashIndex. worktree: action; add needs worktreePath+branchName; remove needs worktreePath. config: action get needs configKey; set needs configKey and configValue; unset needs configKey. get reads any key except ones that can hold credentials; set/unset write only an allowlisted set of keys in the repository's local config, listed in the error when refused.")]
        GitRemoteOperation operation,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: action is required when operation=tag, stash, worktree or config; refused for every other operation.
    [Description("tag: list|create|delete. stash: list|push|apply|pop. worktree: list|add|remove. config: get|set|unset.")]
        GitAction? action = null,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: branchName is required for operation=checkout; optional for operation=branch (omit to list).
    [Description("branch/checkout/worktree add: branch to create/delete/switch to/use in the new worktree (branch: omit to list; checkout, worktree add: required).")]
        string? branchName = null,
    [Description("Base ref for a new branch (default HEAD). checkout and worktree add: only with createBranch=true.")]
        string? startPoint = null,
    [Description("branch: true deletes branchName instead of creating it.")]
        bool deleteBranch = false,
    [Description("checkout: true creates branchName from startPoint if missing (else plain checkout). worktree add: true creates branchName (must not exist); false checks out an existing one.")]
        bool createBranch = false,
    [Description("push/fetch/pull: the remote to operate on.")]
        string remoteName = "origin",
    [Description("push: true also sets upstream tracking.")]
        bool setUpstream = false,
    [Description("pull: true rebases instead of merging.")]
        bool rebase = false,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: tagName is required for tag create/delete; unused otherwise.
    [Description("tag create/delete: the tag name, e.g. v1.2.0.")]
        string? tagName = null,
    [Description("tag create: commit to tag (default HEAD).")]
        string? @ref = null,
    [Description("tag create: makes an annotated tag. stash push: entry label.")]
        string? message = null,
    [Description("tag list: number of entries (max 100).")]
        int count = 20,
    [Description("stash push: paths to stash (CSV or JSON array); omit for everything tracked.")]
        string? paths = null,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: stashIndex is required for stash apply/pop (no default); unused otherwise.
    [Description("stash apply/pop: which entry; 0 is the newest. Required, there is no default. See action: list.")]
        int? stashIndex = null,
    [Description("stash push: also stash untracked (not ignored) files. Default false: untracked files stay in the working tree.")]
        bool includeUntracked = false,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: worktreePath is required for worktree add/remove; unused otherwise.
    [Description("worktree add/remove: absolute path of the worktree. For add it must be OUTSIDE the repository root.")]
        string? worktreePath = null,
    [Description("worktree remove only: true removes a worktree with uncommitted or untracked files, permanently discarding them (--force). Default false: a dirty worktree is refused, listing changed paths. Main, current and locked worktrees are always refused.")]
        bool discardUncommittedChanges = false,
    [Description("list actions and config get: absolute path to a different repo/worktree.")]
        string? repoPath = null,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: configKey is required for config get, set and unset; unused otherwise.
    [Description("config: the key, e.g. user.name")]
        string? configKey = null,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: configValue is required for config set; unused otherwise.
    [Description("config set: the value to store")]
        string? configValue = null,
    CancellationToken cancellationToken = default) => ToolCall.RunAsync("GitRemote", _logger, () => _gitRemoteService.GitRemoteTool(reason, operation, action, branchName, startPoint, deleteBranch, createBranch, remoteName, setUpstream, rebase, tagName, @ref, message, count, paths, stashIndex, includeUntracked, worktreePath, discardUncommittedChanges, repoPath, configKey, configValue, cancellationToken));
}
