using System.ComponentModel;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallGuards;

namespace RoslynSentinel.Tools.Basic;

// Operator-adjacent tool: ExternalFileDriftTool (status/list/acknowledge external-change state). Always visible in
// claude-lean (ToolClassRegistry.ClaudeLeanToolNames). Process lifecycle is ServerControlTools in Server.Advanced.
[McpServerToolType]
public class AdminTools
{
    private readonly ExternalFileDriftService _externalFileDrift;

    /// <param name="externalFileDrift">Runs the ExternalFileDrift operations; null (tests) builds one over <paramref name="workspaceManager"/>.</param>
    public AdminTools(IWorkspaceManager workspaceManager, ExternalFileDriftService? externalFileDrift = null)
    {
        _externalFileDrift = externalFileDrift ?? new ExternalFileDriftService(workspaceManager);
    }

    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "ExternalFileDrift")]
    [Produces(DataTag.ResultOnly)]
    [Description("Inspect and clear external file drift: a tracked file changed on disk outside this server. Drift is listed for visibility and does not halt writes; a file you read or edited that drifted is refused with StaleRead until you re-read it with ReadFile. operation Status = the tracked file count and names. List = tracked file paths. Acknowledge = remove files from the visibility list: pass files (from List) with acknowledgeScope ConfirmWithListedFiles (default), or acknowledgeScope ConfirmAll with no files; it does not change whether a write is allowed. Files you did not name stay listed. LedgerList/LedgerFix/LedgerRelease resolve an open MoveMember ledger that refuses unrelated writes.")]
    public ExternalFileDriftResult ExternalFileDriftTool(
    [Description(ToolParams.Reason)] ToolCallReason reason,
    [Description("Status, List, Acknowledge, LedgerList, LedgerFix or LedgerRelease. List shows the files drift detection has listed.")] ExternalFileDriftOperation operation,
    [Description("Only for Acknowledge with ConfirmWithListedFiles: names or relative paths (CSV or JSON array) from List.")] string? files = null,
    [Description("Only for Acknowledge. ConfirmWithListedFiles (default): remove only the named files from the visibility list; refused when files is empty. ConfirmAll: remove every listed file; pass no files.")] ExternalFileDriftAcknowledgeScope acknowledgeScope = ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles,
    [Description("Only for LedgerFix: entry ids (CSV or JSON array) from LedgerList.")] string? entryIds = null,
    CancellationToken cancellationToken = default) => _externalFileDrift.ExternalFileDrift(operation, files, acknowledgeScope, entryIds);
}
