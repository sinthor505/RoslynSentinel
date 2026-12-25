using System.ComponentModel;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Metadata;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.CallGuards;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Tools.Core;

/// <summary>
/// MCP surface for the read/navigation slice of workspace tools (GetMethodSource, GetFileOutline, ListAll,
/// GetOperationDetail). Holds the [McpServerTool] attributes and delegates to
/// <see cref="WorkspaceReadNavigationService"/>. Registered in ToolClassRegistry and DI;
/// WorkspaceTools keeps attribute-less delegators for source compatibility. See
/// docs/current/plans/closed/plan_split_workspace_refactoring_tools_for_di.md (Decision 1-Amendment).
/// </summary>
[McpServerToolType]
public class WorkspaceReadNavigationTools
{
    private readonly WorkspaceReadNavigationService _service;
    private readonly ILogger<WorkspaceReadNavigationTools> _logger;

    public WorkspaceReadNavigationTools(
        WorkspaceReadNavigationService service,
        ILogger<WorkspaceReadNavigationTools>? logger = null)
    {
        _service = service;
        _logger = logger ?? NullLogger<WorkspaceReadNavigationTools>.Instance;
    }
    [McpServerTool(Name = "GetMethodSource", ReadOnly = true)]
    [Produces(DataTag.SourceCode)]
    // hint-ok: const [Description] text cannot call ToolCallHint; names the continuation call for a cut method read
    [Description("Returns a method's or constructor's full source text and attributes. For a constructor, pass the class name. If readScope.continuationOffset is set, continue with ReadFile(startLine: that value, endLine: readScope.returnedFromLine + readScope.lineCount - 1).")]
    public Task<MethodSourceResult> GetMethodSourceTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.MethodName, required: true)][Description(ToolParams.MethodNameWithSignature)] string methodName,
        // Optional on purpose: every existing call names a method that is unique in its file and passes no container.
        [Consumes(DataTag.SymbolName, required: false)][Description("Optional. Narrows the search to the type that declares the method (generic arguments optional: 'Box' or 'Box<T>'; every given segment of 'Outer.Inner' must match, case included). A name that is still declared more than once returns an Ambiguous error listing every candidate; the first match is never returned.")] string? containerName = null,
        CancellationToken cancellationToken = default)
        => _service.GetMethodSource(reason, filePath, methodName, containerName, cancellationToken);

    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "GetFileOutline", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Returns a structural outline of a file: types with their members, 1-based line ranges, and signature/contextSnippet on overloads (no bodies).")]
    public Task<FileOutlineResult> GetFileOutlineTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("Outline only this type and its members; simple name (all types with that name) or Outer.Inner.")][Consumes(DataTag.ContainingType, required: false)] string? containerName = null,
        [Description(ToolParams.ListAllKindValues)][ExternalInputRequired(DataTag.SymbolKind, required: false)] ListAllKind kind = ListAllKind.all,
        CancellationToken cancellationToken = default)
        => _service.GetFileOutline(reason, filePath, containingType: containerName, kind: kind, cancellationToken: cancellationToken);

    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "ListAll", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Lists every declared symbol in the loaded solution with file, kind, name, container, and line range. Call this first if you don't know an exact symbol name.")]
    public Task<object> ListAllTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description(ToolParams.ListAllKindValues)][ExternalInputRequired(DataTag.SymbolKind, required: false)] ListAllKind kind = ListAllKind.all,
        [Description("Restricts to one project. Omit for the whole solution.")]
        [Consumes(DataTag.ProjectName, required: false)] string? projectName = null,
        [Description("false (default) = skip test projects; true = include them. Naming a test project in projectName/filePath always includes it.")] bool includeTests = false,
        CancellationToken cancellationToken = default)
        => _service.ListAll(reason, kind, projectName, includeTests: includeTests, cancellationToken: cancellationToken);
    // Deliberately NOT an [McpServerTool]: WorkspaceTools never exposed SearchSolutionText (Search(mode: text) replaced it),
    // and registering this class beside WorkspaceTools must not add a tool to the Workspace/Claude surfaces.
    [Produces(DataTag.Report)]
    [Produces(DataTag.FileList)]
    [Description("Searches source files in the loaded solution for a pattern, evaluated both as a literal substring and (if it compiles) as a regex in one pass. Returns summary (counts of all matching lines, in total and per file) and matches (one row per matching line, capped at maxResults); regexPatternValid is present, as false, only when the pattern does not compile as a regex. Each match has file, line, a preview, and the enclosing member name. For a known symbol name, Search(mode: symbol) is more precise. If you don't know the exact name, call ListAll first.")]
    public Task<object> SearchSolutionTextTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Text to search for, matched both as a literal substring and as a regex.")]
        [ToolOption(ToolOptionTag.Pattern, required: true)] string pattern,
        [Description("Restricts the search to files whose path matches this glob. Supports *, **, ?, " +
            "{a,b,...} alternation, and [abc]/[!abc] character classes; other special characters are " +
            "rejected with an error naming the unsupported construct. Matches the solution-relative " +
            "path (with / separators) when the glob contains '/', otherwise matches the bare filename. Test projects are scanned too but their hits are hidden unless includeTests: true (or the glob's first path segment names a test project); hidden hits are counted in the status message.")]
        [ExternalInputRequired(DataTag.SourceFilepath)] string? fileGlob = null,
        [Description("Maximum number of matches to scan.")]
        [ToolOptionAttribute(ToolOptionTag.ResultLimit)] int maxResults = 200,
        [Description("false (default) = test projects are scanned but their matches are hidden and only counted in the status message; true = include them. Naming a test project as the glob's first path segment always includes it.")] bool includeTests = false,
        CancellationToken cancellationToken = default)
        => _service.SearchSolutionText(reason, pattern, fileGlob, maxResults, includeTests, cancellationToken: cancellationToken);
    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "GetOperationDetail", ReadOnly = true)]
    [Produces(DataTag.ResultOnly)]
    [Description("Returns a filtered, paged slice of an operation result blob by changeId.")]
    public Task<object> GetOperationDetailTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.ChangeId, required: true)] string changeId,
        [Description("Filters items by outcome (failures/skipped/succeeded/rolledback/NeedsManualReview, with common synonyms) or by file:<path>. Omit for all.")]
        [ToolOptionAttribute(ToolOptionTag.Filter)] string? filter = null,
        [Description("Caps how many filtered items this page returns.")]
        [ToolOptionAttribute(ToolOptionTag.ResultLimit)] int maxItems = 50,
        [Description("Filtered items to skip. Pass NextOffset from the previous response to continue paging.")]
        [ToolOptionAttribute(ToolOptionTag.Offset)] int offset = 0,
        CancellationToken cancellationToken = default)
        => _service.GetOperationDetail(reason, changeId, filter, maxItems, offset, cancellationToken);
}
