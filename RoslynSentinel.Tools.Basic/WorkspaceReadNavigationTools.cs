using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Services.Basic.Data;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// MCP surface for the read/navigation slice of workspace tools (GetMethodSource, GetFileOutline, ListAll, Search,
/// GetOperationDetail, GetLargeResult). Holds the [McpServerTool] attributes and delegates to
/// <see cref="WorkspaceReadNavigationService"/> (Search to the symbol engines, GetLargeResult to
/// <see cref="LargeResultReader"/>). Registered in ToolClassRegistry and DI;
/// WorkspaceTools keeps attribute-less delegators for source compatibility. See
/// docs/current/plans/closed/plan_split_workspace_refactoring_tools_for_di.md (Decision 1-Amendment).
/// </summary>
[McpServerToolType]
public class WorkspaceReadNavigationTools
{
    private readonly WorkspaceReadNavigationService _service;
    // Needed by the Search members moved here from WorkspaceTools.
    private readonly SymbolNavigationService _symbolNavigation;
    private readonly SymbolRelationshipService _symbolRelationship;
    private readonly LargeResultReader _largeResultReader;
    private readonly ILogger<WorkspaceReadNavigationTools> _logger;
    // Null only when a caller constructs this class without a probe: Search then keeps its unprobed messages.
    private readonly SearchRetryProbe? _probe;

    public WorkspaceReadNavigationTools(
        WorkspaceReadNavigationService service,
        SymbolNavigationService symbolNavigation,
        SymbolRelationshipService symbolRelationship,
        LargeResultReader largeResultReader,
        ILogger<WorkspaceReadNavigationTools>? logger = null,
        SearchRetryProbe? probe = null)
    {
        _probe = probe;
        _service = service;
        _symbolNavigation = symbolNavigation;
        _symbolRelationship = symbolRelationship;
        _largeResultReader = largeResultReader;
        _logger = logger ?? NullLogger<WorkspaceReadNavigationTools>.Instance;
    }
    [McpServerTool(Name = "GetMethodSource", ReadOnly = true)]
    [Produces(DataTag.SourceCode)]
    // hint-ok: const [Description] text cannot call ToolCallHint; names the continuation call for a cut method read
    [Description("Returns a method's or constructor's full source text and attributes. For a constructor, pass the class name. If readScope.continuationOffset is set, continue with ReadFile(startLine: that value, endLine: readScope.returnedFromLine + readScope.lineCount - 1).")]
    public Task<SentinelCallToolResult<MethodSourceResult>> GetMethodSourceTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.MethodName, required: true)][Description(ToolParams.MethodNameWithSignature)] string methodName,
        // Optional on purpose: every existing call names a method that is unique in its file and passes no container.
        [Consumes(DataTag.SymbolName, required: false)][Description("Optional. Narrows the search to the type that declares the method (generic arguments optional: 'Box' or 'Box<T>'; every given segment of 'Outer.Inner' must match, case included). A name that is still declared more than once returns an Ambiguous error listing every candidate; the first match is never returned.")] string? containerName = null,
        CancellationToken cancellationToken = default)
        => ToolCall.RunAsync("GetMethodSource", _logger, () => _service.GetMethodSource(reason, filePath, methodName, containerName, cancellationToken));

    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "GetFileOutline", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Returns a structural outline of a file: types with their members, 1-based line ranges, and signature/contextSnippet on overloads (no bodies).")]
    public Task<SentinelCallToolResult<FileOutlineResult>> GetFileOutlineTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("Outline only this type and its members; simple name (all types with that name) or Outer.Inner.")] [Consumes(DataTag.ContainingType, required: false)] string? containerName = null,
        [Description(ToolParams.ListAllKindValues)] [ExternalInputRequired(DataTag.SymbolKind, required: false)] ListAllKind kind = ListAllKind.all,
        CancellationToken cancellationToken = default)
        => ToolCall.RunAsync("GetFileOutline", _logger, () => _service.GetFileOutline(reason, filePath, containingType: containerName, kind: kind, cancellationToken: cancellationToken));

    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "ListAll", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Lists every declared symbol in the loaded solution with file, kind, name, container, and line range. Call this first if you don't know an exact symbol name.")]
    public Task<SentinelCallToolResult<object>> ListAllTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description(ToolParams.ListAllKindValues)][ExternalInputRequired(DataTag.SymbolKind, required: false)] ListAllKind kind = ListAllKind.all,
        [Description("Restricts to one project. Omit for the whole solution.")]
        [Consumes(DataTag.ProjectName, required: false)] string? projectName = null,
        [Description("false (default) = skip test projects; true = include them. Naming a test project in projectName/filePath always includes it.")] bool includeTests = false,
        CancellationToken cancellationToken = default)
        => ToolCall.RunAsync("ListAll", _logger, () => _service.ListAll(reason, kind, projectName, includeTests: includeTests, cancellationToken: cancellationToken));
    // Deliberately NOT an [McpServerTool]: WorkspaceTools never exposed SearchSolutionText (Search(mode: text) replaced it),
    // and registering this class beside WorkspaceTools must not add a tool to the Workspace/Claude surfaces.
    [Produces(DataTag.Report)]
    [Produces(DataTag.FileList)]
    [Description("Searches source files in the loaded solution for a pattern, evaluated both as a literal substring and (if it compiles) as a regex in one pass. Returns summary (counts of all matching lines, in total and per file) and matches (one row per matching line, capped at maxResults); regexPatternValid is present, as false, only when the pattern does not compile as a regex. Each match has file, line, a preview, and the enclosing member name. For a known symbol name, Search(mode: symbol) is more precise. If you don't know the exact name, call ListAll first.")]
    public Task<SentinelCallToolResult<object>> SearchSolutionTextTool(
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
        => ToolCall.RunAsync("Search (mode: text)", _logger, () => _service.SearchSolutionText(reason, pattern, fileGlob, maxResults, includeTests, cancellationToken: cancellationToken));
    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "GetOperationDetail", ReadOnly = true)]
    [Produces(DataTag.ResultOnly)]
    [Description("Returns a filtered, paged slice of an operation result blob by changeId.")]
    public Task<SentinelCallToolResult<object>> GetOperationDetailTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.ChangeId, required: true)] string changeId,
        [Description("Filters items by outcome (failures/skipped/succeeded/rolledback/NeedsManualReview, with common synonyms) or by file:<path>. Omit for all.")]
        [ToolOptionAttribute(ToolOptionTag.Filter)] string? filter = null,
        [Description("Caps how many filtered items this page returns.")]
        [ToolOptionAttribute(ToolOptionTag.ResultLimit)] int maxItems = 50,
        [Description("Filtered items to skip. Pass NextOffset from the previous response to continue paging.")]
        [ToolOptionAttribute(ToolOptionTag.Offset)] int offset = 0,
        CancellationToken cancellationToken = default)
        => ToolCall.RunAsync("GetOperationDetail", _logger, () => _service.GetOperationDetail(reason, changeId, filter, maxItems, offset, cancellationToken));
    // Allowed while halted: the other allowed tools can return a resultId that only this tool can page.
    [UnrecoverableBreaker(UnrecoverableBreakerAccess.Allowed)]
    [McpServerTool(Name = "GetLargeResult", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Pages a stored large result (the largeResult pointer). offset counts units of its sequence (list records interleaved, or lines); follow nextOffset until hasMoreData is false. path is only for results whose largeResult lists omitted.")]
    public Task<SentinelCallToolResult<object>> GetLargeResultTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("The resultId from the original truncated result.")]
        [Consumes(DataTag.ResultId)] string resultId,
        [Description("Max units (records or lines) per page; omit to fill the size budget.")]
        [ToolOption(ToolOptionTag.ResultLimit)] int? limit = null,
        [Description("Units (records or lines) to skip: the previous nextOffset.")]
        [ToolOption(ToolOptionTag.Offset)] int offset = 0,
        [Description("Only for results whose largeResult lists omitted: the omitted[].path to page (default first); ignored otherwise.")]
        string? path = null,
        CancellationToken cancellationToken = default)
        => _largeResultReader.GetLargeResult(reason, resultId, limit, offset, path: path, cancellationToken: cancellationToken);

    [McpServerTool(Name = "Search", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Produces(DataTag.FileList)]
    [Produces(DataTag.DocCommentId)]
    [Produces(DataTag.ProjectName)]
    [Description("Search; mode picks the target. text: regex/literal scan of .cs files (restrict with fileGlob); symbol and declaration-kind modes also accept fileGlob. symbol: declaration lookup by name. references/callers/implementations: usages of a symbol (callers = call sites, implementations = overrides/implementers). attribute: where an attribute is applied. Declaration-kind modes (all, namespace, class, interface, method, property, struct, record, enum, enum member, constructor, field) list up to 30 rows; summary shows truncation - narrow with query or projectName. Zero matches is not an error.")]
    public Task<SentinelCallToolResult<object>> SearchSolutionTool(
    [Description(ToolParams.Reason)] ToolCallReason reason,
    SearchMode mode,
    [Description("text: regex/literal (| alternates). Symbol modes: required name. Declaration-kind modes: optional name filter. references/callers/implementations: Run(int) selects an overload.")]
        string? query = null,
    [Description("Path glob, e.g. 'MyProj/**/*.cs'. Modes text, symbol and declaration-kind (class, method, ...); not references, callers, implementations, attribute.")]
        [ExternalInputRequired(DataTag.SourceFilepath)] string? fileGlob = null,
    [ToolOptionAttribute(ToolOptionTag.ResultLimit)] int maxResults = 200,
    [ExternalInputRequired(DataTag.SymbolKind)] SymbolKindFilter symbolKind = SymbolKindFilter.any,
    [Description("Type that declares the name: symbol, references, callers, implementations modes; declaration-kind modes filter by container.")]
        [ExternalInputRequired(DataTag.ContainingType)] string? containerName = null,
    [Description("symbol mode.")]
        [ExternalInputRequired(DataTag.ContainingNamespace)] string? containingNamespace = null,
    [Consumes(DataTag.ProjectName, required: false)] string? projectName = null,
    [Description("false = substring.")]
        [ToolOption(ToolOptionTag.MatchType)] bool exactMatch = true,
    [Description("Pins the symbol when its name is ambiguous across files.")]
        [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null,
    [Description("Verbatim source line near the symbol, to disambiguate.")]
        [Consumes(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
    [Description("Adjacent line.")][ExternalInputRequired(DataTag.LineBefore)] string? lineBefore = null,
    [Description("Adjacent line.")][ExternalInputRequired(DataTag.LineAfter)] string? lineAfter = null,
    [Description("true = include test projects.")] bool includeTests = false,
    [Description("attribute mode: owner also carries this attribute.")] string? hasAttribute = null,
    [Description("text mode: 0-10 lines around each match.")] int contextLines = 0,
    CancellationToken cancellationToken = default)
    => DispatchSearch(reason, mode, query, fileGlob, maxResults, symbolKind, containerName, containingNamespace, projectName, exactMatch, filePath, contextSnippet, lineBefore, lineAfter, includeTests, hasAttribute, contextLines, cancellationToken);

    /// <summary>
    /// Hard cap on rows returned by Search in declaration-kind modes; extra matches are counted in the payload's summary and flagged by a payload otherData note.
    /// </summary>
    public const int KindListingMaxItems = 30;

    private static ListAllKind SearchModeToListAllKind(SearchMode mode) => mode switch
    {
        SearchMode.all => ListAllKind.all,
        SearchMode.@namespace => ListAllKind.@namespace,
        SearchMode.@class => ListAllKind.@class,
        SearchMode.@interface => ListAllKind.@interface,
        SearchMode.method => ListAllKind.method,
        SearchMode.property => ListAllKind.property,
        SearchMode.@struct => ListAllKind.@struct,
        SearchMode.record => ListAllKind.record,
        SearchMode.@enum => ListAllKind.@enum,
        SearchMode.enumMember => ListAllKind.enumMember,
        SearchMode.constructor => ListAllKind.constructor,
        SearchMode.field => ListAllKind.field,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unhandled SearchMode in declaration-listing dispatch.")
    };

    private Task<SentinelCallToolResult<object>> DispatchSearchCore(
    ToolCallReason reason, SearchMode mode, string? query, string? fileGlob, int maxResults,
    SymbolKindFilter symbolKind, string? containingType, string? containingNamespace, string? projectName,
    bool exactMatch, string? filePath, string? contextSnippet,
    string? lineBefore, string? lineAfter, bool includeTests, string? hasAttribute, int contextLines, CancellationToken cancellationToken)
    {
        switch (mode)
        {
            case SearchMode.text:
                return ToolCall.RunAsync("Search (mode: text)", _logger, () => _service.SearchSolutionText(reason, query ?? string.Empty, fileGlob, maxResults, includeTests, contextLines, cancellationToken: cancellationToken));
            case SearchMode.symbol:
                return ToolCall.RunAsync("LocateSymbol", _logger, () => _symbolNavigation.LocateSymbol(reason, query ?? string.Empty, symbolKind, containingType, containingNamespace, projectName, filePath, exactMatch, includeTests: includeTests, fileGlob: fileGlob, cancellationToken: cancellationToken));
            case SearchMode.references:
                return ToolCall.RunAsync("FindReferences", _logger, () => _symbolRelationship.FindReferences(reason, query ?? string.Empty, FindReferencesKind.all, filePath, contextSnippet, lineBefore, lineAfter, containingType: containingType, includeTests: includeTests, cancellationToken: cancellationToken, symbolKind: symbolKind));
            case SearchMode.callers:
                return ToolCall.RunAsync("FindReferences", _logger, () => _symbolRelationship.FindReferences(reason, query ?? string.Empty, FindReferencesKind.callers, filePath, contextSnippet, lineBefore, lineAfter, containingType: containingType, includeTests: includeTests, cancellationToken: cancellationToken, symbolKind: symbolKind));
            case SearchMode.implementations:
                return ToolCall.RunAsync("FindReferences", _logger, () => _symbolRelationship.FindReferences(reason, query ?? string.Empty, FindReferencesKind.implementations, filePath, contextSnippet, lineBefore, lineAfter, containingType: containingType, includeTests: includeTests, cancellationToken: cancellationToken, symbolKind: symbolKind));
            case SearchMode.attribute:
                return ToolCall.RunAsync("QuerySymbolRelationships", _logger, () => _symbolRelationship.QuerySymbolRelationships(reason, query ?? string.Empty, FindUsagesSearchKind.attributeUsages, projectName, filePath, includeTests: includeTests, hasAttribute: hasAttribute, cancellationToken: cancellationToken));
            default:
                return ToolCall.RunAsync("ListAll", _logger, () => _service.ListAll(reason, SearchModeToListAllKind(mode), projectName, query, exactMatch, KindListingMaxItems, containingType: containingType, includeTests: includeTests, fileGlob: fileGlob, cancellationToken: cancellationToken));
        }
    }

    private Task<SentinelCallToolResult<object>> RefuseSearch(string message) =>
        ToolCall.RunAsync<object>("Search", _logger, () => throw new RoslynSentinel.Common.ErrorVocabulary.ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, message)));

    private async Task<SentinelCallToolResult<object>> DispatchSearch(
    ToolCallReason reason, SearchMode mode, string? query, string? fileGlob, int maxResults,
    SymbolKindFilter symbolKind, string? containingType, string? containingNamespace, string? projectName,
    bool exactMatch, string? filePath, string? contextSnippet,
    string? lineBefore, string? lineAfter, bool includeTests, string? hasAttribute, int contextLines, CancellationToken cancellationToken)
    {
        if (mode is SearchMode.text or SearchMode.symbol or SearchMode.references or SearchMode.callers or SearchMode.implementations or SearchMode.attribute
            && string.IsNullOrWhiteSpace(query))
        {
            var what = mode switch
            {
                SearchMode.text => "text or regex pattern",
                SearchMode.attribute => "attribute name (with or without the Attribute suffix, e.g. TestFixture)",
                _ => "symbol name"
            };
            var example = mode switch
            {
                SearchMode.text => "TODO",
                SearchMode.attribute => "TestFixture",
                _ => "MyType"
            };
            return await RefuseSearch($"query is required for mode: {mode}. Pass the {what} in query, for example {RoslynSentinel.Services.Core.Hints.ToolCallHint.Call("Search", ("mode", mode.ToString()), ("query", example))}.");
        }

        var misplaced = FindMisplacedSearchParameters(mode, fileGlob, maxResults, symbolKind, containingType, containingNamespace, projectName, exactMatch, filePath, contextSnippet, lineBefore, lineAfter, hasAttribute, contextLines, query);
        if (misplaced is { } refusal)
        {
            var retries = await ProbeAsync(new SearchProbeRequest(mode, query, fileGlob, projectName, containingType, filePath, refusal.Names), cancellationToken);
            var retryText = retries is null
                ? string.Empty
                : retries.Count == 0
                    ? " No alternative call returned a match."
                    : " Verified retries (each returned >= 1 match): " + string.Join("; ", retries.Select(retry => $"{retry.Call} -> {retry.FirstHit}")) + ".";
            return await RefuseSearch(refusal.Message + retryText);
        }

        var searchResult = await DispatchSearchCore(reason, mode, query, fileGlob, maxResults, symbolKind, containingType, containingNamespace, projectName, exactMatch, filePath, contextSnippet, lineBefore, lineAfter, includeTests, hasAttribute, contextLines, cancellationToken);
        // A usage query may carry a signature, Run(int); the zero-hit evidence looks for the bare name.
        var evidenceQuery = query;
        if (mode is SearchMode.references or SearchMode.callers or SearchMode.implementations
            && RoslynSentinel.Engines.Core.Resolution.SignatureEntries.TrySplitSignature(query!, out var bareName) is not null)
        {
            evidenceQuery = bareName;
        }

        if (searchResult.IsError || searchResult.SuccessData is not { } payload)
        {
            return searchResult;
        }

        // LocateSymbol (symbol mode) adds the zero-hit notes itself, so they are not added a second time here.
        var evidenced = mode == SearchMode.symbol ? payload : _service.AddZeroHitEvidence(mode, evidenceQuery, payload);
        // Verified retries are added here, not in AddZeroHitEvidence: the probe takes WorkspaceReadNavigationService, so the service cannot hold it.
        evidenced = await AddProbeNotesAsync(mode, query, fileGlob, projectName, containingType, filePath, evidenced, cancellationToken);
        return ReferenceEquals(evidenced, payload) ? searchResult : searchResult with { SuccessData = evidenced };
    }

    // Runs the failure probe; null when there is no probe or it failed (callers then keep the unprobed text). Only the caller's own cancellation propagates.
    private async Task<IReadOnlyList<VerifiedRetry>?> ProbeAsync(SearchProbeRequest request, CancellationToken cancellationToken)
    {
        if (_probe is null)
        {
            return null;
        }

        try
        {
            return await _probe.ProbeAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Search retry probe failed; the unprobed result is returned.");
            return null;
        }
    }

    // Zero-match symbol and declaration-kind results get one note per verified retry; text, usage modes and attribute are not probed.
    private async Task<object> AddProbeNotesAsync(SearchMode mode, string? query, string? fileGlob, string? projectName, string? containingType, string? filePath, object payload, CancellationToken cancellationToken)
    {
        var isZeroHit = payload switch
        {
            SymbolListResult list => list.Symbols.Count == 0,
            RoslynSentinel.Engines.Basic.SymbolSearchResult symbols => symbols.Matches.Count == 0,
            _ => false,
        };
        if (!isZeroHit || mode is SearchMode.text or SearchMode.references or SearchMode.callers or SearchMode.implementations or SearchMode.attribute || payload is not IOtherDataResult data)
        {
            return payload;
        }

        var retries = await ProbeAsync(new SearchProbeRequest(mode, query, fileGlob, projectName, containingType, filePath, []), cancellationToken);
        if (retries is null || retries.Count == 0)
        {
            return payload;
        }

        return data.WithOtherData(retries.Select(retry => new OtherDataItem(OtherDataItem.Sources.Search, $"{retry.Call} returns >= 1 match (e.g. {retry.FirstHit})")).ToList());
    }

    /// <summary>
    /// Returns a one-line InvalidArgument message when a parameter that the chosen mode ignores was explicitly supplied
    /// with a non-default value, or null when nothing is misplaced. Null, blank and default values (maxResults 200,
    /// contextLines 0, symbolKind any, exactMatch true) count as "not supplied" because clients send defaults.
    /// The example is the caller's own call: mode, query and every supplied parameter the mode uses; misplaced ones are left out.
    /// </summary>
    private static (string Message, IReadOnlyList<string> Names)? FindMisplacedSearchParameters(SearchMode mode, string? fileGlob, int maxResults, SymbolKindFilter symbolKind, string? containingType, string? containingNamespace, string? projectName, bool exactMatch, string? filePath, string? contextSnippet, string? lineBefore, string? lineAfter, string? hasAttribute, int contextLines, string? query = null)
    {
        var isUsageMode = mode is SearchMode.references or SearchMode.callers or SearchMode.implementations;
        var isDeclarationKind = mode is not (SearchMode.text or SearchMode.symbol or SearchMode.attribute) && !isUsageMode;
        var misplaced = new List<string>();
        var applicable = new List<(string Name, string Value)>();

        void Check(string name, string? value, bool supplied, bool applies, string appliesTo)
        {
            if (!supplied)
            {
                return;
            }

            if (applies)
            {
                applicable.Add((name, value ?? string.Empty));
            }
            else
            {
                misplaced.Add($"{name} ({appliesTo})");
            }
        }

        // TODO: fileGlob for references/callers/implementations/attribute modes (post-filter would also need the ListSummary byFile counts recomputed)
        Check("fileGlob", fileGlob, !string.IsNullOrWhiteSpace(fileGlob), mode is SearchMode.text or SearchMode.symbol || isDeclarationKind, "modes text, symbol and declaration-kind only");
        // maxResults is a cap, so ignoring it outside text mode is harmless; an error only costs a weak model a turn.
        Check("contextLines", contextLines.ToString(), contextLines != 0, mode == SearchMode.text, "mode text only");
        Check("symbolKind", symbolKind.ToString(), symbolKind != SymbolKindFilter.any, mode == SearchMode.symbol || isUsageMode, "modes symbol, references, callers, implementations only");
        Check("containerName", containingType, !string.IsNullOrWhiteSpace(containingType), mode == SearchMode.symbol || isUsageMode || isDeclarationKind, "modes symbol, references, callers, implementations and declaration-kind modes only");
        Check("containingNamespace", containingNamespace, !string.IsNullOrWhiteSpace(containingNamespace), mode == SearchMode.symbol, "mode symbol only");
        Check("hasAttribute", hasAttribute, !string.IsNullOrWhiteSpace(hasAttribute), mode == SearchMode.attribute, "mode attribute only");
        Check("contextSnippet", contextSnippet, !string.IsNullOrWhiteSpace(contextSnippet), isUsageMode, "modes references, callers, implementations only");
        Check("lineBefore", lineBefore, !string.IsNullOrWhiteSpace(lineBefore), isUsageMode, "modes references, callers, implementations only");
        Check("lineAfter", lineAfter, !string.IsNullOrWhiteSpace(lineAfter), isUsageMode, "modes references, callers, implementations only");
        Check("exactMatch", "false", !exactMatch, mode == SearchMode.symbol || isDeclarationKind, "mode symbol and declaration-kind modes only");
        Check("filePath", filePath, !string.IsNullOrWhiteSpace(filePath), mode is SearchMode.symbol or SearchMode.attribute || isUsageMode, "modes symbol, references, callers, implementations, attribute only");
        Check("projectName", projectName, !string.IsNullOrWhiteSpace(projectName), mode is SearchMode.symbol or SearchMode.attribute || isDeclarationKind, "modes symbol, attribute and declaration-kind only");

        if (misplaced.Count == 0)
        {
            return null;
        }

        var fix = string.Empty;
        if (!string.IsNullOrWhiteSpace(fileGlob) && (isUsageMode || mode == SearchMode.attribute))
        {
            fix = " To restrict by path use filePath.";
        }
        else if (!string.IsNullOrWhiteSpace(filePath) && mode == SearchMode.text)
        {
            fix = " To restrict text mode by path use fileGlob.";
        }

        string example;
        if (string.IsNullOrWhiteSpace(query))
        {
            example = mode == SearchMode.text
                ? RoslynSentinel.Services.Core.Hints.ToolCallHint.Call("Search", ("mode", "text"), ("query", "TODO"), ("fileGlob", "MyProj/**/*.cs"))
                : RoslynSentinel.Services.Core.Hints.ToolCallHint.Call("Search", ("mode", mode.ToString()), ("query", "MyType"));
        }
        else
        {
            // The schema wire name for SearchMode.enumMember is "enum member"; ToString gives "enumMember".
            var modeWireName = mode == SearchMode.enumMember ? "enum member" : mode.ToString();
            var known = new List<(string Name, string Value)> { ("mode", modeWireName), ("query", query) };
            known.AddRange(applicable);
            example = RoslynSentinel.Services.Core.Hints.ToolCallHint.Call("Search", known.ToArray());
        }

        // Names keep the "fileGlob (mode text only)" form: SearchRetryProbe reads the parameter name before the first space.
        return ($"Search mode {mode} ignores: {string.Join(", ", misplaced)}. Remove it or change mode.{fix} For example {example}.", misplaced);
    }
}
