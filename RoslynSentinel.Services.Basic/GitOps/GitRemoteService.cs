using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Git;
using RoslynSentinel.Git.Vocabulary;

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
    private readonly GitRootLocator _gitRootLocator;
    private readonly IWorkspaceManager _workspaceManager;

    public GitRemoteService(IWorkspaceManager workspaceManager,
        ILogger logger)
    {
        _workspaceManager = workspaceManager;
        _gitOperations = new GitEngine(workspaceManager, new NullLogger<GitEngine>());
        _gitRootLocator = new GitRootLocator(workspaceManager);
    }

    public async Task<object> GitRemoteTool(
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
            throw new InvalidArgumentException($"repoPath is only supported for list actions (tag/stash/worktree) and config get - operation '{operation}' always targets the loaded solution's repo. Omit repoPath, or use action: list.");
        }

        var gitRoot = _gitRootLocator.Locate(isReadOnlyOperation ? repoPath : null);

        string? resolvedRef = string.IsNullOrWhiteSpace(@ref) ? null : @ref.Trim();
        if (resolvedRef is not null && operation != GitRemoteOperation.tag)
        {
            throw new InvalidArgumentException($"ref is only supported for tag create - operation '{operation}' takes its ref from another parameter (branch/checkout: startPoint). Omit ref.");
        }

        if (action is not null && operation is not (GitRemoteOperation.tag or GitRemoteOperation.stash or GitRemoteOperation.worktree or GitRemoteOperation.config))
        {
            throw new InvalidArgumentException($"action is only supported for tag/stash/worktree/config - operation '{operation}' does not use it. Omit action.");
        }

        if (!string.IsNullOrWhiteSpace(worktreePath) && operation != GitRemoteOperation.worktree)
        {
            throw new InvalidArgumentException($"worktreePath is only supported for worktree (action: add or remove) - operation '{operation}' does not use it. Omit worktreePath.");
        }

        if (discardUncommittedChanges && !(operation == GitRemoteOperation.worktree && action == GitAction.remove))
        {
            throw new InvalidArgumentException("discardUncommittedChanges is only supported for operation=worktree with action=remove. Omit it.");
        }

        if (stashIndex is not null && operation != GitRemoteOperation.stash)
        {
            throw new InvalidArgumentException($"stashIndex is only supported for stash - operation '{operation}' does not use it. Omit stashIndex.");
        }

        if (includeUntracked && operation != GitRemoteOperation.stash)
        {
            throw new InvalidArgumentException($"includeUntracked is only supported for stash (action: push) - operation '{operation}' does not use it. Omit includeUntracked.");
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
            // A stash that rewrote tracked files leaves the loaded solution behind the disk.
            if (result.Facts.Any(fact => fact is GitHint { Key: GitHintKey.StashChangedDisk or GitHintKey.StashCountMismatch }))
            {
                result.Facts = [new WorkspaceReloadHint(_workspaceManager.SolutionPath), .. result.Facts];
            }

            // Only tag and stash list results carry a total, and both read count.
            var truncationWarning = GitTruncationWarnings.Apply(result, callReadsCap: true);
            return truncationWarning is null ? result : ((IOtherDataResult)result).WithOtherData([new OtherDataItem(OtherDataItem.Sources.Git, truncationWarning, FindingSeverity.Caution)]);
        }
        else
        {
            throw GitResultErrors.From(result);
        }
    }
}
