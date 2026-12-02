using System.ComponentModel;
using RoslynSentinel.Common.Configuration;

using Microsoft.Extensions.Logging;

namespace RoslynSentinel.Tools.Basic;

// ─── Result types ────────────────────────────────────────────────────────────

public class DocReadResult : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null || !Found;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => !Found && Error is null ? ResultStatus.NotFound : ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => !IsError ? null : (ErrorCode ?? (!Found && Error is null ? ToolErrorCode.NotFound : ToolErrorCode.Exception));

    [System.Text.Json.Serialization.JsonIgnore]
    public string? ErrorCode { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error ?? (Found ? null : "Document not found");

    public bool Found
    {
        get; set;
    }
    public string Filename { get; set; } = "";
    public string? Content
    {
        get; set;
    }
    public string? Error
    {
        get; set;
    }
    /// <summary>
    /// Set when basename fallback resolved the request to a path other than the one asked for.
    /// Without this the substitution is invisible: Found=true and only Filename differs, which
    /// once caused a whole agent run to execute the wrong plan (run 20260910-013550-398).
    /// </summary>
    public string? Warning
    {
        get; set;
    }
}

public class DocWriteResult : IOperationResult
{
    public bool IsError
    {
        get; set;
    }
    public string Filename { get; set; } = "";
    public string FullPath { get; set; } = "";
    public int BytesWritten
    {
        get; set;
    }
    public string? Error
    {
        get; set;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ErrorCode ?? ToolErrorCode.Exception : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? ErrorCode { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;
}

public class DocListResult : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ErrorCode ?? ToolErrorCode.Exception : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? ErrorCode { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;

    public List<string> Files { get; set; } = [];
    public int Count
    {
        get; set;
    }
    public string? Error
    {
        get; set;
    }
}

// ─── Tool class ──────────────────────────────────────────────────────────────

[McpServerToolType]
public class DocumentationTools
{

    public DocumentationTools(
        IWorkspaceManager workspaceManager,
        SentinelHostOptions hostOptions,
        ILogger<DocumentationTools> logger)
    {
        _documentationService = new DocumentationService(workspaceManager, hostOptions, logger);
    }
    private readonly DocumentationService _documentationService;
    // Legacy bare-object implementation behind the ProjectDoc tool; ProjectDocTool wraps it in SentinelCallToolResult.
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
    CancellationToken cancellationToken = default) => _documentationService.ProjectDocTool(reason, action, docType, name, content, cancellationToken);
}
