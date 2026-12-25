using System.ComponentModel;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Metadata;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// MCP surface for the Search tool. Holds the [McpServerTool] attributes and delegates to
/// <see cref="SearchService"/>. It is separate from <c>WorkspaceReadNavigationTools</c> because the search
/// service depends on the Basic analysis engines, which the Core navigation slice may not reference.
/// Registered in ToolClassRegistry and DI; WorkspaceTools keeps an attribute-less delegator.
/// </summary>
[McpServerToolType]
public class SearchTools
{
    private readonly SearchService _search;

    public SearchTools(SearchService search)
    {
        _search = search;
    }

    [McpServerTool(Name = "Search", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Produces(DataTag.FileList)]
    [Produces(DataTag.DocCommentId)]
    [Produces(DataTag.ProjectName)]
    [Description("Search; mode picks the target. text: regex/literal scan of .cs files (restrict with fileGlob); symbol and declaration-kind modes also accept fileGlob. symbol: declaration lookup by name. references/callers/implementations: usages of a symbol (callers = call sites, implementations = overrides/implementers). attribute: where an attribute is applied. Declaration-kind modes (all, namespace, class, interface, method, property, struct, record, enum, enum member, constructor, field) list up to 30 rows; summary shows truncation - narrow with query or projectName. Zero matches is not an error.")]
    public Task<object> SearchSolutionTool(
    [Description(ToolParams.Reason)] ToolCallReason reason,
    SearchMode mode,
    [Description("text: regex/literal (| alternates). Symbol modes: required name. Declaration-kind modes: optional name filter. references/callers/implementations: Run(int) selects an overload. symbol and usage modes also take a docCommentId.")]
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
    => _search.Search(reason, mode, query, fileGlob, maxResults, symbolKind, containerName, containingNamespace, projectName, exactMatch, filePath, contextSnippet, lineBefore, lineAfter, includeTests, hasAttribute, contextLines, cancellationToken);

    /// <summary>
    /// Hard cap on rows returned by Search in declaration-kind modes; extra matches are counted in the payload's summary and flagged by a payload otherData note.
    /// </summary>
    public const int KindListingMaxItems = SearchService.KindListingMaxItems;
}
