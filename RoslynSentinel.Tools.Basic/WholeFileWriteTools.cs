using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Basic;

[McpServerToolType]
public class WholeFileWriteTools
{
    // Held for TestFactoryResolveTests, which asserts the tool class holds the WorkspaceTools it was built with.
    private readonly WorkspaceTools _workspaceTools;
    private readonly WholeFileWriteService _wholeFileWriteService;
    private readonly ILogger<WholeFileWriteTools> _logger;

    public WholeFileWriteTools(IWorkspaceManager workspaceManager, WorkspaceTools workspaceTools, ValidationEngine validationEngine, DiffEngine diffEngine, ILogger<WholeFileWriteTools> logger, SymbolNavigationEngine symbolNavigationEngine, ValidateAndApplyService validateAndApply, ActiveToolSurface? activeToolSurface = null, IEdgeGateLeaseSource? edgeGateLeaseSource = null, IEditAttributionLedgerProvider? editAttributionLedgerProvider = null)
    {
        _workspaceTools = workspaceTools;
        _logger = logger;
        _wholeFileWriteService = new WholeFileWriteService(workspaceManager, validationEngine, diffEngine, logger, symbolNavigationEngine, validateAndApply, activeToolSurface, edgeGateLeaseSource: edgeGateLeaseSource, editAttributionLedgerProvider: editAttributionLedgerProvider);
    }

    [McpServerTool(Name = "WriteFile")]
    [Produces(DataTag.ChangeId)]
    [Description("Writes a whole file to disk, creating or overwriting it. For a partial change to an existing file use a targeted edit instead.")]
    public Task<SentinelCallToolResult<object>> WriteFileTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("CreateFile: file must not already exist. ReplaceFile: overwrites, creating if missing.")]
        [ExternalInputRequired(DataTag.Action)] WriteFileOperation operation,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("Full file content. Parent directories are created automatically.")] string content,
        [ToolOption(ToolOptionTag.ValidateOnApply)][Description(ToolParams.ValidateOnApply)] bool validateOnApply = true,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("WriteFile", _logger, () => _wholeFileWriteService.WriteFileTool(reason, operation, filePath, content, validateOnApply, cancellationToken));

    [McpServerTool(Name = "DeleteFile")]
    [Produces(DataTag.ChangeId)]
    [Description("Deletes a file from disk; fails if it doesn't exist. Undoable via UndoChange.")]
    public Task<SentinelCallToolResult<object>> DeleteFileTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath, CancellationToken cancellationToken = default) => ToolCall.RunAsync("DeleteFile", _logger, () => _wholeFileWriteService.DeleteFileTool(reason, filePath, cancellationToken));

    [McpServerTool(Name = "MoveFile")]
    [Produces(DataTag.ResultOnly)]
    [Description("Moves or renames text files in one step that is checked against the build (destinations may be in other projects) and undoable via UndoChange. A pair may name a folder (its contents land at the destination path, subfolders kept, a same-name file refuses, source folders it empties are removed); a single move is a list of one, up to 200 files, one build check, one undo. Fails if a source is missing or binary, or a destination exists.")]
    public Task<SentinelCallToolResult<NamespaceChangeView>> MoveFileTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        // Deliberate deviation from the single-path pattern (plan P9): a list parameter cannot carry the [Consumes]/[ExternalInputRequired] tags (they tag top-level
        // parameters only), so each pair's two paths are validated here and the item schema text rides on the FileMovePair properties ([BatchItemField]).
        [Description(ToolParams.MoveFileMoves)] List<FileMovePair> moves,
        [Description("keep: the text moves unchanged, a .cs namespace stays as written. copyAndObsolete (.cs): copies the file with the folder-derived namespace, marks the old types [Obsolete], migrates callers best effort; refused when the namespace would not change or a type is partial across files. update (.cs): moved files take the namespace their folder gives and callers follow, in the same change (one namespace per call). Non-.cs files accept only keep.")] MoveFileNamespaceHandling namespaceHandling,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        // Owner exception to the mandatory-parameter rule (plan D3, R3): both default to false so the tool never widens project references or visibility unasked.
        [Description(ToolParams.AddProjectReferences)] bool addProjectReferences = false,
        [Description(ToolParams.AddInternalsVisibleTo)] bool addInternalsVisibleTo = false,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("MoveFile", _logger, () => _wholeFileWriteService.MoveFileTool(reason, moves, namespaceHandling, dryRun, addProjectReferences, addInternalsVisibleTo, cancellationToken));

    /// <summary>
    /// Test seam for the MoveFile edge gate (plan Step 26, D13(e)): runs between the gate's compile and its apply on each attempt, so a test can move the workspace
    /// inside that window (for example a foreign write) and exercise the retry. Null in production. Set per tool instance (precedent: PersistentWorkspaceManager.PostWriteFoldOverride).
    /// </summary>
    // Passes through to WholeFileWriteService, which runs the edge gate; tests keep setting it on the tool instance.
    internal Func<CancellationToken, Task>? BetweenEdgeGateAndApply
    {
        get => _wholeFileWriteService.BetweenEdgeGateAndApply;
        set => _wholeFileWriteService.BetweenEdgeGateAndApply = value;
    }

    // CONDITIONAL-PARAM-REVIEW-REQUIRED: changesetFormat=files requires 'changes' (filePath/unifiedDiff
    // unused); changesetFormat=diff requires 'filePath' and 'unifiedDiff' (changes unused). No single
    // param is universally required beyond changesetFormat/action, so a model can supply the wrong
    // subset for its chosen format and only find out at runtime.
    [McpServerTool(Name = "ApplyDiff")]
    [Produces(DataTag.ChangeId)]
    [Description("Applies or validates a change set as either full file contents (changesetFormat=files) or a unified diff (changesetFormat=diff), validating by delta-compile before writing.")]
    public Task<SentinelCallToolResult<object>> ApplyDiffTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("files: use changes (filePath->content map). diff: use filePath+unifiedDiff.")]
        [ExternalInputRequired(DataTag.ChangeseFormat)] ChangesetFormat changesetFormat,
        [ExternalInputRequired(DataTag.Action)] ProposedChangeAction action,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required when changesetFormat=files, unused otherwise.
        [Description("Required for changesetFormat=files: filePath -> newContent map.")]
        [ExternalInputRequired(DataTag.OperationId)] Dictionary<string, string>? changes = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required when changesetFormat=diff, unused otherwise.
        [Description("Required for changesetFormat=diff.")]
        [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required when changesetFormat=diff, unused otherwise.
        [Description("Required for changesetFormat=diff.")]
        [ToolOption(ToolOptionTag.UnifiedDiff)] string? unifiedDiff = null,
        [ToolOption(ToolOptionTag.RetryCount)] int retryCount = 3,
        [ToolOption(ToolOptionTag.ValidateOnApply)][Description(ToolParams.ValidateOnApply)] bool validateOnApply = true,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("ApplyDiff", _logger, () => _wholeFileWriteService.ApplyDiffTool(reason, changesetFormat, action, changes, filePath, unifiedDiff, retryCount, validateOnApply, returnDiff, cancellationToken));
    // Simplified, diff-only sibling of ApplyDiffTool -> collapses ApplyDiffTool's two required-param-sets
    // (files: 'changes' dict / diff: 'filePath'+'unifiedDiff', with 'filePath' silently ignored in
    // files mode) into a single always-required (filePath, unifiedDiff) pair, closing the common
    // agent footgun of supplying unifiedDiff without filePath. Whole-file rewrites now go through
    // WriteFileTool(operation=ReplaceFile) instead of a 'files' mode here. ApplyDiffTool itself is kept
    // unchanged (not deleted) so its multi-file 'files' mode can be reactivated later if needed.
    // Moved here (off the default MCP surface, this class carries no [McpServerToolType]) from
    // WorkspaceTools.cs -> ReplaceSnippetTool there now covers small exact-text edits on the
    // default surface without diff-hunk syntax; this tool is kept for reactivation if a genuine
    // need for multi-line diff-hunk edits resurfaces. See
    // docs/current/design_applyunifieddiff_replace_snippet_v1.md.
    [McpServerTool(Name = "ApplyUnifiedDiff")]
    [Produces(DataTag.ChangeId)]
    [Description("Applies or validates a unified diff against a single file; mismatched hunk lines are re-anchored nearby.")]
    public Task<SentinelCallToolResult<object>> ApplyUnifiedDiffTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("apply: writes the change. validate: checks without writing.")]
        [ExternalInputRequired(DataTag.Action)] ProposedChangeAction action,
        [Description("The single file unifiedDiff applies to.")]
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("The unified diff to apply to filePath.")]
        [ToolOption(ToolOptionTag.UnifiedDiff, required: true)] string unifiedDiff,
        [ToolOption(ToolOptionTag.ValidateOnApply)][Description(ToolParams.ValidateOnApply)] bool validateOnApply = true,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("ApplyUnifiedDiff", _logger, () => _wholeFileWriteService.ApplyUnifiedDiffTool(reason, action, filePath, unifiedDiff, validateOnApply, returnDiff, cancellationToken));
}
