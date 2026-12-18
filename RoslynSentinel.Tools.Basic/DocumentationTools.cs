using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Basic;

// ─── Tool class ──────────────────────────────────────────────────────────────

[McpServerToolType]
public class DocumentationTools
{

    public DocumentationTools(
        IWorkspaceManager workspaceManager,
        SentinelHostOptions hostOptions,
        ILogger<DocumentationTools> logger)
    {
        _logger = logger;
        _documentationService = new DocumentationService(workspaceManager, hostOptions, logger);
    }
    private readonly DocumentationService _documentationService;
    private readonly ILogger<DocumentationTools> _logger;
    // Legacy bare-object implementation behind the ProjectDoc tool; ProjectDocTool wraps it in the result envelope.
    public object ProjectDocCore(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("read, write, append (completed_work only), list, trailers (docs with Plan:/Closes: commits, unknown IDs), validate (name = doc ID), close (name = doc ID, content = Status text: sets Status, moves to closed/, CLOSED.md entry, fixes links).")]
        DocAction action,
        [Description("Doc category: plan->plans/, handoff->handoffs/, completed_work->completed/ (append-only), documentation->documentation/, state->migration-state.yaml (name ignored). Ignored for trailers/validate/close.")]
        DocType docType,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: name is required for every action except when
        // docType=state (which uses a fixed filename) or action=list.
        [Description("File name or nested relative path, as shown by action=list; doc ID for validate/close. Required except for docType=state.")]
        string? name = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: content is required when action=write or action=append,
        // not used otherwise.
        [Description("Required for action=write/append.")]
        string? content = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default) => _documentationService.ProjectDocCore(reason, action, docType, name, content, cancellationToken);

    [McpServerTool(Name = "ProjectDoc")]
    [Produces(DataTag.Documentation)]
    [Description("Reads, writes, appends, lists project doc files under docs/; trailers/validate/close reconcile docs with Plan:/Closes: commit trailers.")]
    public SentinelCallToolResult<object> ProjectDocTool(
    [Description(ToolParams.Reason)] ToolCallReason reason,
    [Description("read, write, append (completed_work only), list, trailers (docs with Plan:/Closes: commits, unknown IDs), validate (name = doc ID), close (name = doc ID, content = Status text: sets Status, moves to closed/, CLOSED.md entry, fixes links).")]
        DocAction action,
    [Description("Doc category: plan->plans/, handoff->handoffs/, completed_work->completed/ (append-only), documentation->documentation/, state->migration-state.yaml (name ignored). Ignored for trailers/validate/close.")]
        DocType docType,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: name is required for every action except when
    // docType=state (which uses a fixed filename) or action=list.
    [Description("File name or nested relative path, as shown by action=list; doc ID for validate/close. Required except for docType=state.")]
        string? name = null,
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: content is required when action=write or action=append,
    // not used otherwise.
    [Description("Required for action=write/append.")]
        string? content = null,
    // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default) => ToolCall.Run("ProjectDoc", _logger, () => _documentationService.ProjectDocTool(reason, action, docType, name, content, cancellationToken));
}
