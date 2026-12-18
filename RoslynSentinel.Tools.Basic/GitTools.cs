using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Basic;

[McpServerToolType]
public class GitTools
{
    private readonly GitService _service;
    private readonly ILogger<GitTools> _logger;

    public GitTools(IWorkspaceManager workspaceManager,
        ILogger<GitTools> logger,
        IEditAttributionLedgerProvider? editAttributionLedgerProvider = null)
    {
        _logger = logger;
        _service = new GitService(workspaceManager, logger, editAttributionLedgerProvider);
    }

    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "Git")]
    [Produces(DataTag.Report)]
    [Description("Unified git tool. A conflicting revert (or a GitRemote pull) leaves the repo mid-operation (status shows inProgress); abort backs out. stage can take hunkIds+hunkFingerprint or lineRange to stage part of one file. branch, checkout, push, fetch, pull, tag, stash and worktree are the GitRemote tool; config is GitRemote (operation: config).")]
    public Task<SentinelCallToolResult<object>> GitTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Requirements. abort: cancels an in-progress merge/rebase/cherry-pick/revert/am (no other params). reset: ref. revert: ref (the commit). commit: message unless amend. hunks: one path; lists its unstaged hunks with ids and a fingerprint for stage's hunkIds.")]
        GitOperation operation,
        [Description("log: number of entries (max 100). hunks: max hunks listed.")]
        int count = 20,
        [Description("log/diff/show/hunks/stage/unstage/commit: paths (CSV or JSON array). stage/commit: implies scope=listed. hunks, hunkIds, follow: exactly one path.")]
        string? paths = null,
        [Description("diff/show: cap on returned output in UTF-8 bytes (min 1024, max 524288). Large output is paged via GetLargeResult regardless of maxBytes.")]
        int maxBytes = 65536,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: message is required when operation=commit and amend=false; optional when amend=true (omit to keep HEAD's message); unused otherwise.
        [Description("commit: the message (omit with amend to keep HEAD's).")]
        string? message = null,
        [Description("stage: tracked (default) | all (adds untracked) | listed (exactly paths). commit: omit to commit what is staged; scope or paths stages first.")]
        GitStageScope? scope = null,
        [Description("revert: true stages without committing.")]
        bool noCommit = false,
        [Description("commit: true amends HEAD instead of a new commit; message becomes optional (omit to keep HEAD's message).")]
        bool amend = false,
        [Description("reset: \"soft\" moves HEAD only (changes stay staged); \"mixed\" (default) also resets the index (unstaged). No \"hard\".")]
        GitResetMode? mode = null,
        [Description("status/log/diff/show/hunks only: absolute path to a different repo/worktree.")]
        string? repoPath = null,
        [Description("status: max entries listed before truncating to a 10-per-list sample plus full counts (1-5000). Untracked files are listed individually; pass any listed path as-is to stage/commit paths.")]
        int maxEntries = 50,
        [Description("diff/show: true returns a name-status file list instead of the patch. log: one '<shortHash> subject' line per commit in nameOnlyLines. Mutually exclusive with stat.")]
        bool nameOnly = false,
        [Description("diff/show: true returns --stat text instead of the patch. Mutually exclusive with nameOnly.")]
        bool stat = false,
        [Description("revert: parent to keep when reverting a MERGE commit (git revert -m N): 1 = the branch merged into (almost always right), 2 = the branch merged in. Required for a merge commit.")]
        int? mainline = null,
        [Description("A git ref (branch, tag, hash, HEAD~1). log: start ref. show: the commit. diff: working|unstaged|staged, a ref to diff the working tree against, or refA..refB (default: working tree). reset: ref to move HEAD to. revert: commit to revert.")]
        string? @ref = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: hunkIds needs hunkFingerprint and exactly one path in paths; alternative to lineRange; refused for every operation except stage/add.
        [Description("stage: hunk ids from Git(reason: \"<why you call this>\", operation: \"hunks\", paths: \"<one file>\"), e.g. \"1,3\". Needs hunkFingerprint and exactly one path.")]
        string? hunkIds = null,
        [Description("stage: fingerprint from the hunk list (GitHunkStale if the file changed since).")]
        string? hunkFingerprint = null,
        [Description("stage: new-file lines to stage, e.g. \"40-80\" or \"52\"; a hunk partly in range is cut. Or hunkIds.")]
        string? lineRange = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: pickaxe is optional for operation=log; refused for every other operation.
        [Description("log: -S text search")]
        string? pickaxe = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: pickaxeRegex requires pickaxe and operation=log; refused otherwise.
        [Description("log: pickaxe is a regex (-G)")]
        bool pickaxeRegex = false,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: follow needs operation=log and exactly one path in paths; refused for every other operation.
        [Description("log: follow renames (one path)")]
        bool follow = false,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("Git", _logger, () => _service.GitTool(reason, operation, count, paths, maxBytes, message, scope, noCommit, amend, mode, repoPath, maxEntries, nameOnly, stat, mainline, @ref, hunkIds, hunkFingerprint, lineRange, pickaxe, pickaxeRegex, follow, cancellationToken));
}
