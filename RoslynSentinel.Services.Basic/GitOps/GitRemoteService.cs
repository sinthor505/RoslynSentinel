using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Git;

namespace RoslynSentinel.Services.Basic.GitOps;

/// <summary>
/// Branch, checkout, remote (push/fetch/pull), tag, stash and worktree operations, split out of the
/// Git tool so the always-loaded Git schema stays small. Delegates to the same GitService methods.
/// Deliberately NOT marked [UnrecoverableBreaker]: only the read-oriented Git tool is allowed while
/// the unrecoverable breaker is tripped.
/// </summary>
public class GitRemoteService
{
    private readonly IGitOperations _gitOperations;

    public GitRemoteService(IWorkspaceManager workspaceManager,
        ILogger logger)
    {
        _gitOperations = new GitEngine(workspaceManager, new NullLogger<GitEngine>());
    }

    public async Task<SentinelCallToolResult<object>> GitRemoteTool(
        ToolCallReason reason,
        GitRemoteOperation operation,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: action is required when operation=tag, stash, worktree or config; refused for every other operation.
        GitAction? action = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: branchName is required for operation=checkout; optional for operation=branch (omit to list).
        string? branchName = null,
        string? startPoint = null,
        bool deleteBranch = false,
        bool createBranch = false,
        string remoteName = "origin",
        bool setUpstream = false,
        bool rebase = false,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: tagName is required for tag create/delete; unused otherwise.
        string? tagName = null,
        string? @ref = null,
        string? message = null,
        int count = 20,
        string? paths = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: stashIndex is required for stash apply/pop (no default); unused otherwise.
        int? stashIndex = null,
        bool includeUntracked = false,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: worktreePath is required for worktree add/remove; unused otherwise.
        string? worktreePath = null,
        bool discardUncommittedChanges = false,
        string? repoPath = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: configKey is required for config get, set and unset; unused otherwise.
        string? configKey = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: configValue is required for config set; unused otherwise.
        string? configValue = null,
        CancellationToken cancellationToken = default)
    {
        var isReadOnlyOperation = (operation is (GitRemoteOperation.tag or GitRemoteOperation.stash or GitRemoteOperation.worktree) && action == GitAction.list)
            || (operation == GitRemoteOperation.config && action == GitAction.get);
        if (!string.IsNullOrWhiteSpace(repoPath) && !isReadOnlyOperation)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"repoPath is only supported for list actions (tag/stash/worktree) and config get - operation '{operation}' always targets the loaded solution's repo. Omit repoPath, or use action: list.", Detail: null) };
        }

        var gitRoot = _gitOperations.TryGetGitRoot(out var rootError, out var rootFailure, isReadOnlyOperation ? repoPath : null);
        if (gitRoot is null)
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = GitResultErrors.RootNotFound(rootError, rootFailure) };

        string? resolvedRef = string.IsNullOrWhiteSpace(@ref) ? null : @ref.Trim();
        if (resolvedRef is not null && operation != GitRemoteOperation.tag)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"ref is only supported for tag create - operation '{operation}' takes its ref from another parameter (branch/checkout: startPoint). Omit ref.", Detail: null) };
        }

        if (action is not null && operation is not (GitRemoteOperation.tag or GitRemoteOperation.stash or GitRemoteOperation.worktree or GitRemoteOperation.config))
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"action is only supported for tag/stash/worktree/config - operation '{operation}' does not use it. Omit action.", Detail: null) };
        }

        if (!string.IsNullOrWhiteSpace(worktreePath) && operation != GitRemoteOperation.worktree)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"worktreePath is only supported for worktree (action: add or remove) - operation '{operation}' does not use it. Omit worktreePath.", Detail: null) };
        }

        if (discardUncommittedChanges && !(operation == GitRemoteOperation.worktree && action == GitAction.remove))
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: "discardUncommittedChanges is only supported for operation=worktree with action=remove. Omit it.", Detail: null) };
        }

        if (stashIndex is not null && operation != GitRemoteOperation.stash)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"stashIndex is only supported for stash - operation '{operation}' does not use it. Omit stashIndex.", Detail: null) };
        }

        if (includeUntracked && operation != GitRemoteOperation.stash)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"includeUntracked is only supported for stash (action: push) - operation '{operation}' does not use it. Omit includeUntracked.", Detail: null) };
        }

        GitResult result = operation switch
        {
            GitRemoteOperation.branch => await _gitOperations.BranchAsync(gitRoot, branchName, startPoint, deleteBranch, cancellationToken),
            GitRemoteOperation.checkout => await _gitOperations.CheckoutAsync(gitRoot, branchName, createBranch, startPoint, cancellationToken),
            GitRemoteOperation.push => await _gitOperations.PushAsync(gitRoot, remoteName, setUpstream, cancellationToken),
            GitRemoteOperation.fetch => await _gitOperations.FetchAsync(gitRoot, remoteName, cancellationToken),
            GitRemoteOperation.pull => await _gitOperations.PullAsync(gitRoot, remoteName, rebase, cancellationToken),
            GitRemoteOperation.tag => await _gitOperations.TagAsync(gitRoot, action, tagName, resolvedRef, message, count, cancellationToken),
            GitRemoteOperation.stash => await _gitOperations.StashAsync(gitRoot, action, message, includeUntracked, paths, stashIndex, count, cancellationToken),
            GitRemoteOperation.worktree => await _gitOperations.WorktreeAsync(gitRoot, action, worktreePath, branchName, createBranch, startPoint, discardUncommittedChanges, cancellationToken),
            GitRemoteOperation.config => await _gitOperations.ConfigAsync(gitRoot, action, configKey, configValue, cancellationToken),
            _ => new GitResult { IsError = true, Error = $"Unknown operation '{operation}'." }
        };

        if (!((GitResult)result).IsError)
        {
            var truncationWarning = GitTruncationWarnings.TruncationWarning(result);
            return new SentinelCallToolResult<object> { IsError = false, SuccessData = truncationWarning is null ? result : ((IOtherDataResult)result).WithOtherData([new OtherDataItem(OtherDataItem.Sources.Git, truncationWarning, FindingSeverity.Caution)]) };
        }
        else
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = GitResultErrors.From(result) };
        }
    }
}
