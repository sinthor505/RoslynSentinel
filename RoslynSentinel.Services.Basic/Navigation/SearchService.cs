using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Services.Basic.Data;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>
/// Dispatches one Search call by <see cref="SearchMode"/> to the navigation services (text and declaration-kind listing:
/// <see cref="WorkspaceReadNavigationService"/>; symbol: <see cref="SymbolNavigationService"/>; references, callers,
/// implementations and attribute: <see cref="SymbolRelationshipService"/>), refuses misplaced parameters, and merges the
/// zero-hit evidence and verified-retry notes into the payload. Returns the typed payload; a refusal or failure throws.
/// </summary>
public class SearchService
{
    /// <summary>
    /// Hard cap on rows returned by Search in declaration-kind modes; extra matches are counted in the payload's summary and flagged by a payload otherData note.
    /// </summary>
    public const int KindListingMaxItems = 30;

    private readonly WorkspaceReadNavigationService _service;
    private readonly SymbolNavigationService _symbolNavigation;
    private readonly SymbolRelationshipService _symbolRelationship;
    // Null only when a caller constructs this class without a probe: Search then keeps its unprobed messages.
    private readonly SearchRetryProbe? _probe;
    private readonly ILogger _logger;

    public SearchService(
        WorkspaceReadNavigationService service,
        SymbolNavigationService symbolNavigation,
        SymbolRelationshipService symbolRelationship,
        SearchRetryProbe? probe = null,
        ILogger<SearchService>? logger = null)
    {
        _service = service;
        _symbolNavigation = symbolNavigation;
        _symbolRelationship = symbolRelationship;
        _probe = probe;
        _logger = logger ?? NullLogger<SearchService>.Instance;
    }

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

    private Task<object> DispatchSearchCore(
        ToolCallReason reason, SearchMode mode, string? query, string? fileGlob, int maxResults,
        SymbolKindFilter symbolKind, string? containingType, string? containingNamespace, string? projectName,
        bool exactMatch, string? filePath, string? contextSnippet,
        string? lineBefore, string? lineAfter, bool includeTests, string? hasAttribute, int contextLines, CancellationToken ct)
    {
        switch (mode)
        {
            case SearchMode.text:
                return _service.SearchSolutionText(reason, query ?? string.Empty, fileGlob, maxResults, includeTests, contextLines, cancellationToken: ct);
            case SearchMode.symbol:
                return _symbolNavigation.LocateSymbol(reason, query ?? string.Empty, symbolKind, containingType, containingNamespace, projectName, filePath, exactMatch, includeTests: includeTests, fileGlob: fileGlob, cancellationToken: ct);
            case SearchMode.references:
                return _symbolRelationship.FindReferences(reason, query ?? string.Empty, FindReferencesKind.all, filePath, contextSnippet, lineBefore, lineAfter, containingType: containingType, includeTests: includeTests, cancellationToken: ct, symbolKind: symbolKind);
            case SearchMode.callers:
                return _symbolRelationship.FindReferences(reason, query ?? string.Empty, FindReferencesKind.callers, filePath, contextSnippet, lineBefore, lineAfter, containingType: containingType, includeTests: includeTests, cancellationToken: ct, symbolKind: symbolKind);
            case SearchMode.implementations:
                return _symbolRelationship.FindReferences(reason, query ?? string.Empty, FindReferencesKind.implementations, filePath, contextSnippet, lineBefore, lineAfter, containingType: containingType, includeTests: includeTests, cancellationToken: ct, symbolKind: symbolKind);
            case SearchMode.attribute:
                return _symbolRelationship.QuerySymbolRelationships(reason, query ?? string.Empty, FindUsagesSearchKind.attributeUsages, projectName, filePath, includeTests: includeTests, hasAttribute: hasAttribute, cancellationToken: ct);
            default:
                return _service.ListAll(reason, SearchModeToListAllKind(mode), projectName, query, exactMatch, KindListingMaxItems, containingType: containingType, includeTests: includeTests, fileGlob: fileGlob, cancellationToken: ct);
        }
    }

    // A refusal is a thrown InvalidArgumentException; the tool's ToolCall.RunAsync turns it into the same error envelope as before.
    private static InvalidArgumentException RefuseSearch(string message) => new(message);

    public async Task<object> Search(
        ToolCallReason reason, SearchMode mode, string? query, string? fileGlob, int maxResults,
        SymbolKindFilter symbolKind, string? containerName, string? containingNamespace, string? projectName,
        bool exactMatch, string? filePath, string? contextSnippet,
        string? lineBefore, string? lineAfter, bool includeTests, string? hasAttribute, int contextLines, CancellationToken ct)
    {
        var containingType = containerName;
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
            // TODO: Phase 5 converts hint text to facts
            throw RefuseSearch($"query is required for mode: {mode}. Pass the {what} in query, for example {RoslynSentinel.Services.Core.Hints.ToolCallHint.Call("Search", ("mode", mode.ToString()), ("query", example))}.");
        }

        var misplaced = FindMisplacedSearchParameters(mode, fileGlob, maxResults, symbolKind, containingType, containingNamespace, projectName, exactMatch, filePath, contextSnippet, lineBefore, lineAfter, hasAttribute, contextLines, query);
        if (misplaced is { } refusal)
        {
            var retries = await ProbeAsync(new SearchProbeRequest(mode, query, fileGlob, projectName, containingType, filePath, refusal.Names), ct);
            var retryText = retries is null
                ? string.Empty
                : retries.Count == 0
                    ? " No alternative call returned a match."
                    : " Verified retries (each returned >= 1 match): " + string.Join("; ", retries.Select(retry => $"{retry.Call} -> {retry.FirstHit}")) + ".";
            throw RefuseSearch(refusal.Message + retryText);
        }

        var payload = await DispatchSearchCore(reason, mode, query, fileGlob, maxResults, symbolKind, containingType, containingNamespace, projectName, exactMatch, filePath, contextSnippet, lineBefore, lineAfter, includeTests, hasAttribute, contextLines, ct);
        // A usage query may carry a signature, Run(int); the zero-hit evidence looks for the bare name.
        var evidenceQuery = query;
        if (mode is SearchMode.references or SearchMode.callers or SearchMode.implementations
            && RoslynSentinel.Engines.Core.Resolution.SignatureEntries.TrySplitSignature(query!, out var bareName) is not null)
        {
            evidenceQuery = bareName;
        }

        // LocateSymbol (symbol mode) adds the zero-hit notes itself, so they are not added a second time here.
        var evidenced = mode == SearchMode.symbol ? payload : _service.AddZeroHitEvidence(mode, evidenceQuery, payload);
        // Verified retries are added here, not in AddZeroHitEvidence: the probe takes WorkspaceReadNavigationService, so the service cannot hold it.
        return await AddProbeNotesAsync(mode, query, fileGlob, projectName, containingType, filePath, evidenced, ct);
    }

    // Runs the failure probe; null when there is no probe or it failed (callers then keep the unprobed text). Only the caller's own cancellation propagates.
    private async Task<IReadOnlyList<VerifiedRetry>?> ProbeAsync(SearchProbeRequest request, CancellationToken ct)
    {
        if (_probe is null)
        {
            return null;
        }

        try
        {
            return await _probe.ProbeAsync(request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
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
    private async Task<object> AddProbeNotesAsync(SearchMode mode, string? query, string? fileGlob, string? projectName, string? containingType, string? filePath, object payload, CancellationToken ct)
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

        var retries = await ProbeAsync(new SearchProbeRequest(mode, query, fileGlob, projectName, containingType, filePath, []), ct);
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

        // TODO: Phase 5 converts hint text to facts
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
