using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Migration;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Services.Advanced.Refactoring;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Advanced;

[McpServerToolType]
public class CommentingTools
{

    private const int DefaultMaxMembers = 200;
    private readonly CommentingService _commentingService;
    private readonly ILogger<CommentingTools> _logger;

    public CommentingTools(
        CommentingEngine commentingEngine,
        IWorkspaceManager workspaceManager,
        ILogger<CommentingTools> logger)
    {
        _logger = logger;
        _commentingService = new CommentingService(commentingEngine, workspaceManager, logger);
    }

    [McpServerTool(Name = "BulkComment")]
    [Description("Adds or refreshes /// summary doc comments across a solution, project, or file; re-invoke with the same scope while RemainingStale > 0 to continue.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: projectName required for scope=project, filePath required
    // for scope=file; neither is individually required by the schema (enforced at runtime instead).
    public Task<SentinelCallToolResult<CommentingResult>> BulkCommentTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("solution (default), project (needs projectName), or file (needs filePath).")]
        ToolScope scope = ToolScope.solution,
        [Description("Required for scope=project.")]
        string? projectName = null,
        [Description("Required for scope=file.")]
        string? filePath = null,
        [Description("true = validate only, don't write.")]
        bool dryRun = false,
        [Description("Cap on members processed this call; re-invoke to continue.")]
        int maxMembers = DefaultMaxMembers,
        [Description("Wall-clock cap in seconds. 0 = unbounded.")]
        int maxRuntimeSeconds = 0,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("BulkComment", _logger, () => _commentingService.BulkCommentTool(reason, scope, projectName, filePath, dryRun, maxMembers, maxRuntimeSeconds, requestParams, cancellationToken));
}
