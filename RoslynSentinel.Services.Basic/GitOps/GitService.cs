using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Git;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.GitOps;

public class GitService
{
    private readonly IGitOperations _gitOperations;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly IEditAttributionLedgerProvider? _editAttributionLedgerProvider;

    public GitService(IWorkspaceManager workspaceManager,
        ILogger logger,
        IEditAttributionLedgerProvider? editAttributionLedgerProvider = null)
    {
        _gitOperations = new GitHintApplyingOperations(new GitEngine(workspaceManager, new NullLogger<GitEngine>()));
        _workspaceManager = workspaceManager;
        _editAttributionLedgerProvider = editAttributionLedgerProvider;
    }

    /// <summary>
    /// Info findings for status paths whose latest edit attribution ledger entry was written by another agent.
    /// Git status paths are repo-relative with '/', so each is joined with the repo root to match ledger keys.
    /// </summary>
    private IReadOnlyList<Finding> StatusForeignEditFindings(string gitRoot, GitStatusResult status)
    {
        var paths = new List<string>();
        foreach (var entry in status.Staged.Concat(status.Unstaged))
        {
            paths.Add(Path.Combine(gitRoot, entry.Path.Replace('/', '\\')));
        }

        foreach (var untracked in status.Untracked)
        {
            paths.Add(Path.Combine(gitRoot, untracked.Replace('/', '\\')));
        }

        return EditAttributionFindings.ForCurrentCaller(_editAttributionLedgerProvider, paths);
    }

    /// <summary>
    /// Info findings naming a deleted path and an untracked path that are one moved file (git shows an unstaged move as D plus untracked).
    /// Tier 1 reads this server's MoveFile operation blobs, so it applies only when the status is of the loaded solution's own repo
    /// (<paramref name="includeMoveRecords"/>); tier 2 compares content and works for any repo. See <see cref="GitStatusRenameHints"/>.
    /// </summary>
    private IReadOnlyList<Finding> StatusRenameHintFindings(string gitRoot, GitStatusResult status, bool includeMoveRecords)
    {
        var movePairs = includeMoveRecords ? GitStatusRenameHints.ReadMovePairs(_workspaceManager.GetSolutionRoot(), gitRoot) : null;
        return GitStatusRenameHints.Findings(gitRoot, status, movePairs, _gitOperations);
    }

    public async Task<SentinelCallToolResult<object>> GitTool(
        ToolCallReason reason,
        GitOperation operation,
        int count = 20,
        string? paths = null,
        int maxBytes = 65536,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: message is required when operation=commit and amend=false; optional when amend=true (omit to keep HEAD's message); unused otherwise.
        string? message = null,
        GitStageScope? scope = null,
        bool noCommit = false,
        bool amend = false,
        GitResetMode? mode = null,
        string? repoPath = null,
        int maxEntries = 50,
        bool nameOnly = false,
        bool stat = false,
        int? mainline = null,
        string? @ref = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: hunkIds needs hunkFingerprint and exactly one path in paths; alternative to lineRange; refused for every operation except stage/add.
        string? hunkIds = null,
        string? hunkFingerprint = null,
        string? lineRange = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: pickaxe is optional for operation=log; refused for every other operation.
        string? pickaxe = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: pickaxeRegex requires pickaxe and operation=log; refused otherwise.
        bool pickaxeRegex = false,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: follow needs operation=log and exactly one path in paths; refused for every other operation.
        bool follow = false,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        var isReadOnlyOperation = operation is GitOperation.status or GitOperation.log or GitOperation.diff or GitOperation.show or GitOperation.hunks;
        if (!string.IsNullOrWhiteSpace(repoPath) && !isReadOnlyOperation)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"repoPath is only supported for status/log/diff/show/hunks - operation '{operation}' always targets the loaded solution's repo. Omit repoPath, or switch to a read-only operation.", Detail: null) };
        }

        var gitRoot = _gitOperations.TryGetGitRoot(out var rootError, out var rootFailure, isReadOnlyOperation ? repoPath : null);
        if (gitRoot is null)
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: GitErrorCodes.RootNotFound, Message: GitHintText.JoinRootFailure(rootError, rootFailure), Detail: null) };

        // `ref` is the single spelling for "a git ref" (target/commitHash/branchName/files are renamed to
        // ref/paths by ToolArgumentValidator.ParameterAliases before binding).
        string? resolvedRef = null;
        if (operation is GitOperation.log or GitOperation.show or GitOperation.diff or GitOperation.reset or GitOperation.revert)
        {
            resolvedRef = string.IsNullOrWhiteSpace(@ref) ? null : @ref.Trim();
        }
        else if (!string.IsNullOrWhiteSpace(@ref))
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"ref is only supported for log/show/diff/reset/revert - operation '{operation}' does not use it. Omit ref.", Detail: null) };
        }

        if (mainline is not null && operation != GitOperation.revert)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"mainline is only supported for revert - operation '{operation}' does not use it. Omit mainline.", Detail: null) };
        }

        if ((!string.IsNullOrWhiteSpace(pickaxe) || pickaxeRegex || follow) && operation != GitOperation.log)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"pickaxe, pickaxeRegex and follow are only supported for log - operation '{operation}' does not use them. Omit them.", Detail: null) };
        }

        if (pickaxeRegex && string.IsNullOrWhiteSpace(pickaxe))
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: "pickaxeRegex only goes with pickaxe. Pass the regular expression in pickaxe, or omit pickaxeRegex.", Detail: null) };
        }

        var hasHunkParams = !string.IsNullOrWhiteSpace(hunkIds) || !string.IsNullOrWhiteSpace(hunkFingerprint) || !string.IsNullOrWhiteSpace(lineRange);
        if (hasHunkParams && operation is not (GitOperation.stage or GitOperation.add))
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"hunkIds, hunkFingerprint and lineRange are only supported for stage - operation '{operation}' does not use them. Omit them.", Detail: null) };
        }

        if (!string.IsNullOrWhiteSpace(hunkFingerprint) && string.IsNullOrWhiteSpace(hunkIds))
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"hunkFingerprint only goes with hunkIds. Pass hunkIds (from {ToolCallHint.Call("Git", ("operation", "hunks"))}) with it, or use lineRange without a fingerprint.", Detail: null) };
        }

        if (hasHunkParams && scope != null && scope != GitStageScope.listed)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"You passed hunk parameters (hunkIds/hunkFingerprint/lineRange) together with scope=\"{scope}\", which is ambiguous: hunk staging works on exactly one listed file. Drop scope, or pass scope=\"listed\" with paths.", Detail: null) };
        }

        // Gap A/B: when paths are supplied and scope is null, infer scope=listed for stage/add/commit.
        // However, explicit scope combined with files for all/tracked is an error.
        GitStageScope? effectiveScope = scope;
        if ((operation == GitOperation.stage || operation == GitOperation.add || operation == GitOperation.commit) &&
            !string.IsNullOrWhiteSpace(paths) && scope == null)
        {
            effectiveScope = GitStageScope.listed;
        }

        // For stage/commit with explicit all/tracked scope and a file list, that's an error
        if ((operation == GitOperation.stage || operation == GitOperation.add || operation == GitOperation.commit) &&
            !string.IsNullOrWhiteSpace(paths) && scope != null && scope != GitStageScope.listed)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: ToolErrorCode.InvalidArgument, Message: $"You passed both a file list and scope=\"{scope}\", which is ambiguous. scope=\"{scope}\" ignores the file list and stages/commits by scope instead. Pass scope=\"listed\" to stage/commit exactly the files you named, or drop the file list to use scope=\"{scope}\".", Detail: null) };
        }

        GitResult result = operation switch
        {
            GitOperation.status => await _gitOperations.StatusAsync(gitRoot, maxEntries, cancellationToken),
            GitOperation.log => await _gitOperations.LogAsync(gitRoot, count, resolvedRef, paths, pickaxe, pickaxeRegex, follow, cancellationToken, nameOnly: nameOnly),
            GitOperation.diff => await _gitOperations.DiffAsync(gitRoot, resolvedRef ?? "working", paths, maxBytes, nameOnly, stat, cancellationToken),
            GitOperation.show => await _gitOperations.ShowAsync(gitRoot, resolvedRef ?? "HEAD", paths, maxBytes, nameOnly, stat, cancellationToken),
            GitOperation.stage or GitOperation.add when hasHunkParams => await _gitOperations.StageHunksAsync(gitRoot, paths, hunkIds, hunkFingerprint, lineRange, cancellationToken),
            GitOperation.stage or GitOperation.add => await _gitOperations.StageAsync(gitRoot, effectiveScope ?? GitStageScope.tracked, paths, cancellationToken),
            GitOperation.unstage => await _gitOperations.UnstageAsync(gitRoot, paths, cancellationToken),
            GitOperation.commit => await _gitOperations.CommitAsync(gitRoot, message, effectiveScope, paths, amend, cancellationToken),
            GitOperation.revert => await _gitOperations.RevertAsync(gitRoot, resolvedRef, noCommit, mainline, cancellationToken),
            GitOperation.abort => await _gitOperations.AbortAsync(gitRoot, cancellationToken),
            GitOperation.reset => await _gitOperations.ResetAsync(gitRoot, resolvedRef, mode ?? GitResetMode.mixed, cancellationToken),
            GitOperation.hunks => await _gitOperations.HunksAsync(gitRoot, paths, count, cancellationToken),
            _ => new GitResult { IsError = true, Error = $"Unknown operation '{operation}'." }
        };

        if (!((GitResult)result).IsError)
        {
            if (operation == GitOperation.status && result is GitStatusResult statusResult)
            {
                var ownRepo = string.IsNullOrWhiteSpace(repoPath);
                var statusFindings = new List<Finding>();
                if (ownRepo)
                {
                    // Never attribute for another repo: the edit attribution ledger keys are paths of this solution.
                    statusFindings.AddRange(StatusForeignEditFindings(gitRoot, statusResult));
                }

                // The MoveFile operation record is this solution's, so tier 1 is skipped for another repo; tier 2 (identical content) is not.
                statusFindings.AddRange(StatusRenameHintFindings(gitRoot, statusResult, includeMoveRecords: ownRepo));
                if (statusFindings.Count > 0)
                {
                    return new SentinelCallToolResult<object> { IsError = false, SuccessData = result, Findings = statusFindings, WarningDetails = GitHintText.TruncationWarning(result) };
                }
            }

            var successFindings = new List<Finding>();
            if (operation == GitOperation.commit)
            {
                // A commit result warns when the full test suite is stale (marker read only, never incremented here).
                // The marker belongs to the loaded solution, and commit always targets that solution's repo.
                successFindings.AddRange(FullTestMarkerStore.StaleFindings(_workspaceManager.GetSolutionRoot()));
            }

            // The commit/revert happened but its hash could not be established (another session committed at the
            // same moment and no summary line was usable): an empty CommitHash is honest, silence about it is not.
            if ((result is GitCommitResult { CommitHash.Length: 0 })
                || (result is GitRevertResult { CommitHash.Length: 0, PendingCommit: false }))
            {
                successFindings.Add(new Finding("Git", $"The {operation} succeeded but its CommitHash could not be established (another session probably committed in the same moment). CommitHash is empty rather than a guess; find the commit with {ToolCallHint.Call("Git", ("operation", "log"))}.", FindingSeverity.Warning));
            }

            return successFindings.Count > 0
                ? new SentinelCallToolResult<object> { IsError = false, SuccessData = result, Findings = successFindings, WarningDetails = GitHintText.TruncationWarning(result) }
                : new SentinelCallToolResult<object> { IsError = false, SuccessData = result, WarningDetails = GitHintText.TruncationWarning(result) };
        }
        else
        {
            ToolCallContext.Current?.RecordMissingTarget(GitErrorCodes.MissingTargetKind(result.ErrorKind));
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError(ErrorCode: result.ErrorKind ?? GitErrorCodes.Fallback, Message: result.Error ?? "Unknown Git error", Detail: result.ErrorDetail) };
        }
    }
}
