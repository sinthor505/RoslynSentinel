using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Data;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Services.Basic.Navigation;

public class SymbolRelationshipService
{
    private readonly DiscoveryEngine _discoveryEngine;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly ISolutionProvider _workspaceManager;
    private readonly ILogger _logger;
    /// <summary>
    /// <see cref = "FindUsagesSearchKind"/> kinds resolve to symbol-relationship facts that are
    /// meaningful for a member (method/property/field/event), not just a type -> <c>objectCreations</c>
    /// specifically is the exception: it text-matches "new TypeName(...)" sites and is structurally
    /// incapable of ever matching a member.
    /// </summary>
    private static readonly HashSet<string> MemberSymbolKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "Method",
        "Property",
        "Field",
        "Event"
    };
    public SymbolRelationshipService(DiscoveryEngine discoveryEngine, SymbolNavigationEngine symbolNavigationEngine, ISolutionProvider workspaceManager, ILogger logger)
    {
        _discoveryEngine = discoveryEngine;
        _symbolNavigationEngine = symbolNavigationEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    // One query's rows and the automatic type pick behind them (null for kinds that resolve no type).
    private sealed record RelationshipQuery(List<object> Rows, SelectionFact? Selection);

    private async Task<RelationshipQuery> RunRelationshipQueryAsync(FindUsagesSearchKind searchKind, string name, string? projectName, string filePath, bool sortByFrequency, bool includeTests, string? hasAttribute, List<string> hiddenTestProjects, string? containerName, CancellationToken cancellationToken)
    {
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        // attributeUsages, implementorsOf, objectCreations, extensionsFor, methodsByReturnType and typesWithAttribute with includeTests false and no project/file scope are view filters: scan every
        // document, then drop test-project hits here and record their project names in hiddenTestProjects.
        var hideTestHits = (searchKind is FindUsagesSearchKind.attributeUsages or FindUsagesSearchKind.implementorsOf or FindUsagesSearchKind.objectCreations or FindUsagesSearchKind.extensionsFor or FindUsagesSearchKind.methodsByReturnType or FindUsagesSearchKind.typesWithAttribute) && !includeTests && string.IsNullOrEmpty(projectName) && string.IsNullOrEmpty(filePath);
        SelectionFact? selection = null;
        List<TItem> Take<TItem>(TypeLookupItems<TItem> found)
        {
            selection = found.Selection;
            return found.Items.ToList();
        }

        object result = searchKind switch
        {
            FindUsagesSearchKind.implementorsOf => Take(await _symbolNavigationEngine.FindAllImplementationsAsync(name, projectName, containerName, cancellationToken)),
            FindUsagesSearchKind.attributeUsages => await _discoveryEngine.FindAttributeUsagesAsync(name, projectName, filePathResolved, includeTests: includeTests || hideTestHits, hasAttribute: hasAttribute, cancellationToken: cancellationToken),
            FindUsagesSearchKind.objectCreations => await _discoveryEngine.FindObjectCreationSitesAsync(name, filePathResolved, projectName, sortByFrequency, cancellationToken),
            FindUsagesSearchKind.extensionsFor => Take(await _symbolNavigationEngine.FindExtensionMethodsAsync(name, projectName, containerName, cancellationToken)),
            FindUsagesSearchKind.typesWithAttribute => await _discoveryEngine.FindTypesByAttributeAsync(name, includeTests || hideTestHits, projectName, cancellationToken),
            FindUsagesSearchKind.methodsByReturnType => await _discoveryEngine.FindMethodsByReturnTypeAsync(name, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(searchKind), searchKind, "Unhandled searchKind.")
        };
        if (hideTestHits)
        {
            var testDocProjects = await BuildTestDocumentMapAsync(filePathResolved.Absolute, cancellationToken);
            result = searchKind switch
            {
                FindUsagesSearchKind.attributeUsages => (object)ExcludeTestHits((List<AttributeUsageSite>)result, s => s.FilePath.Absolute, testDocProjects, hiddenTestProjects),
                FindUsagesSearchKind.implementorsOf => (object)ExcludeTestHits((List<ImplementationInfo>)result, i => AbsolutePathOrNull(i.FilePath), testDocProjects, hiddenTestProjects),
                FindUsagesSearchKind.objectCreations => (object)ExcludeTestHits((List<ObjectCreationSite>)result, s => s.FilePath.Absolute, testDocProjects, hiddenTestProjects),
                FindUsagesSearchKind.extensionsFor => (object)ExcludeTestHits((List<ExtensionMethodInfo>)result, e => AbsolutePathOrNull(e.FilePath), testDocProjects, hiddenTestProjects),
                FindUsagesSearchKind.methodsByReturnType => (object)ExcludeTestHits((List<SearchResult>)result, r => AbsolutePathOrNull(r.FilePath), testDocProjects, hiddenTestProjects),
                // FindTypesByAttributeAsync already runs FindReferencesAsync over the whole solution, so this filter adds no scan cost.
                FindUsagesSearchKind.typesWithAttribute => (object)ExcludeTestHits((List<SearchResult>)result, r => AbsolutePathOrNull(r.FilePath), testDocProjects, hiddenTestProjects),
                _ => result
            };
        }
        // Every FindUsagesSearchKind backing method returns some IEnumerable<T> -> normalize to
        // List<object> so broaden-on-empty can report a count and label results uniformly
        // regardless of which kind produced them.
        return new RelationshipQuery(((System.Collections.IEnumerable)result).Cast<object>().ToList(), selection);
    }

    public async Task<SentinelCallToolResult<object>> QuerySymbolRelationships(ToolCallReason reason, string name, FindUsagesSearchKind searchKind, string? projectName = null, string? filePath = null, bool sortByFrequency = false, bool includeTests = true, string? hasAttribute = null, string? containerName = null, CancellationToken cancellationToken = default)
    {
        try
        {
            // The two kinds that resolve a type: containerName applies to them, and they tell "not found" apart from "found, no rows".
            var resolvesType = searchKind is FindUsagesSearchKind.implementorsOf or FindUsagesSearchKind.extensionsFor;
            var hasContainer = !string.IsNullOrWhiteSpace(containerName);
            if (hasContainer && !resolvesType)
            {
                throw new ToolInvalidArgumentException($"{SelectorParameters.ContainerName} applies only to searchKind {nameof(FindUsagesSearchKind.implementorsOf)} and {nameof(FindUsagesSearchKind.extensionsFor)}, not {searchKind}.");
            }

            FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
            if (searchKind == FindUsagesSearchKind.objectCreations)
            {
                var resolved = await _symbolNavigationEngine.LocateSymbolAsync(name, "any", projectName: projectName, cancellationToken: cancellationToken);
                if (resolved.Count > 0 && resolved.All(s => MemberSymbolKinds.Contains(s.SymbolKind)))
                {
                    var kindsFound = string.Join(", ", resolved.Select(s => s.SymbolKind).Distinct());
                    return new SentinelCallToolResult<object>
                    {
                        IsError = true,
                        ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"'{name}' resolves to a {kindsFound} ({resolved.Count} declaration(s) found), not a type - " + "objectCreations only matches 'new TypeName(...)' expressions and is structurally incapable of " + $"returning anything for a member name. Use {ToolCallHint.Call("Search", ("mode", "callers"), ("query", name))} " + $"to find call sites, or {ToolCallHint.Call("Search", ("mode", "implementations"), ("query", name))} for overrides.")
                    };
                }
            }

            var hiddenTestProjects = new List<string>();
            RelationshipQuery primary = new([], null);
            ToolNotFoundException? primaryMiss = null;
            try
            {
                primary = await RunRelationshipQueryAsync(searchKind, name, projectName, filePathResolved, sortByFrequency, includeTests, hasAttribute, hiddenTestProjects, containerName, cancellationToken);
            }
            // No broaden pass under containerName: the other kinds cannot honor it, so the refusal and its retry rows stand.
            catch (ToolNotFoundException ex) when (ex.MissingTargetKind != MissingTargetKinds.Project && !hasContainer)
            {
                primaryMiss = ex;
            }

            var results = primary.Rows;
            // A type that was found with no rows is a final empty result.
            if (results.Count > 0 || (primaryMiss is null && resolvesType))
            {
                return new SentinelCallToolResult<object>
                {
                    IsError = false,
                    SuccessData = new SymbolRelationshipsResult(results, Notes(OtherDataItem.Sources.QuerySymbolRelationships, FindingSeverity.Info, HiddenTestHitsHint(hiddenTestProjects))) { Selection = primary.Selection }
                };
            }

            if (primaryMiss is null && !string.IsNullOrWhiteSpace(hasAttribute))
            {
                // Broaden-on-empty cannot honor the hasAttribute filter, so skip it.
                return new SentinelCallToolResult<object>
                {
                    IsError = false,
                    SuccessData = new SymbolRelationshipsResult(results, Notes(OtherDataItem.Sources.QuerySymbolRelationships, FindingSeverity.Info,
                        $"0 results for '{searchKind}' with hasAttribute '{hasAttribute}'. Broaden-on-empty was skipped because it cannot apply the hasAttribute filter; drop hasAttribute to broaden." + HiddenTestHitsHint(hiddenTestProjects)))
                };
            }

            // Broaden-on-empty: the targeted kind came back empty or found no type of that name (and, for
            // objectCreations, the semantic guard above didn't already reject it). Re-run the
            // other 5 kinds so a real "found under a different relationship kind" doesn't get
            // silently missed just because the caller guessed the wrong one.
            var otherKinds = Enum.GetValues<FindUsagesSearchKind>().Where(k => k != searchKind).ToList();
            var broadened = new Dictionary<string, List<object>>();
            foreach (var otherKind in otherKinds)
            {
                try
                {
                    var otherResults = await RunRelationshipQueryAsync(otherKind, name, projectName, filePathResolved, sortByFrequency, includeTests, null, hiddenTestProjects, null, cancellationToken);
                    if (otherResults.Rows.Count > 0)
                    {
                        broadened[otherKind.ToString()] = otherResults.Rows;
                    }
                }
                catch (Exception ex) when (ex is ToolNotFoundException or ToolAmbiguousMatchException)
                {
                    // The name is not one type for this kind: nothing to report under it.
                }
            }

            if (broadened.Count == 0)
            {
                // A target that did not resolve is an error, never a zero-result success.
                if (primaryMiss is not null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primaryMiss).Throw();
                }

                // Only claim a global miss when the whole solution was searched; a narrowed scope
                // (test projects excluded, or a single project) must say what was actually covered.
                var scopeNote = includeTests && string.IsNullOrEmpty(projectName) ? "This is a trustworthy 'not found anywhere' signal, not an error." : "Searched scope: " + (string.IsNullOrEmpty(projectName) ? "non-test projects only" : $"project '{projectName}'" + (includeTests ? string.Empty : " (non-test)")) + (includeTests ? string.Empty : "; pass includeTests: true to include test projects") + ". This is NOT a 'not found anywhere' signal." + HiddenTestHitsHint(hiddenTestProjects) + "";
                return new SentinelCallToolResult<object>
                {
                    IsError = false,
                    SuccessData = new SymbolRelationshipsResult(results, Notes(OtherDataItem.Sources.QuerySymbolRelationships, FindingSeverity.Caution,
                        $"0 results for '{searchKind}'. Broadened search across all relationship kinds - " + "nothing found under any kind. " + scopeNote))
                };
            }

            var totalFound = broadened.Sum(kv => kv.Value.Count);
            var summary = string.Join("; ", broadened.Select(kv => $"{kv.Value.Count} under '{kv.Key}'"));
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                // Relationships stays null: the per-kind lists are written as arrays beside it.
                SuccessData = new SymbolRelationshipsResult(null, Notes(OtherDataItem.Sources.QuerySymbolRelationships, FindingSeverity.Caution,
                    (primaryMiss is null ? $"0 results for '{searchKind}'." : $"No type '{name}' was found for '{searchKind}'.") + " Broadened search across all relationship kinds - " + $"found {totalFound} result(s): {summary}." + HiddenTestHitsHint(hiddenTestProjects)))
                {
                    BroadenedKinds = broadened.ToDictionary(kv => kv.Key, kv => (object)kv.Value)
                }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "QuerySymbolRelationships ({Kind}) failed for '{Name}'", searchKind, name);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "QuerySymbolRelationships")
            };
        }
    }

    public async Task<SentinelCallToolResult<BestInsertionResult, ResultError>> GetBestInsertionPoint(ToolCallReason reason, string filePath, string containerName, InsertionMemberKind memberKind, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var result = await _discoveryEngine.FindBestInsertionPointAsync(filePathResolved, containerName, memberKind.ToString(), cancellationToken: cancellationToken);
            return new SentinelCallToolResult<BestInsertionResult, ResultError>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetBestInsertionPoint failed for '{ContainerName}' in '{FilePathWrapper}'", containerName, filePathResolved);
            return new SentinelCallToolResult<BestInsertionResult, ResultError>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetBestInsertionPoint")
            };
        }
    }

    public async Task<SentinelCallToolResult<object>> PreviewRenameImpact(ToolCallReason reason, string? filePath = null, string? symbolName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? docCommentId = null, string? projectName = null, CancellationToken cancellationToken = default)
    {
        // Without either locator the engine threw "File not found: " with an empty path, and a 10-chain run
        // (host 113, 2026-11-10, run 209) repeated the same call 9 times. Say what is missing and how to get it.
        if (string.IsNullOrWhiteSpace(filePath) && string.IsNullOrWhiteSpace(docCommentId))
        {
            var search = RoslynSentinel.Services.Core.Hints.ToolCallHint.Call("Search", ("mode", "symbol"), ("query", symbolName ?? "<name>"));
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument,
                    $"PreviewRenameImpact needs filePath (the file that declares '{symbolName}') or docCommentId plus projectName; " +
                    $"symbolName alone cannot locate the symbol. Get the declaring file from {search}, then retry with filePath. Nothing was run."),
            };
        }

        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            // Each not-found candidate is offered as this same call with only the id corrected (the request's own projectName, and filePath
            // when it was given). The tool being called is by definition callable, so no isCallable check is needed (this impl has no
            // ActiveToolSurface). The delegate runs at render time only.
            string RetryPreview(string candidateId)
            {
                var pairs = new List<(string Name, string Value)> { ("docCommentId", candidateId) };
                if (!string.IsNullOrWhiteSpace(projectName))
                {
                    pairs.Add(("projectName", projectName));
                }

                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    pairs.Add(("filePath", filePath));
                }

                return ToolCallHint.Call("PreviewRenameImpact", pairs.ToArray());
            }

            var result = await _discoveryEngine.PreviewRenameImpactAsync(filePathResolved, symbolName, contextSnippet, lineBefore, lineAfter, docCommentId, projectName, cancellationToken, RetryPreview);
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PreviewRenameImpact failed for '{SymbolName}' in '{FilePathWrapper}'", symbolName, filePathResolved);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "PreviewRenameImpact")
            };
        }
    }

    private string? AbsolutePathOrNull(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }
        return Path.IsPathRooted(path) ? path : _workspaceManager.ResolveFromWire(path).Absolute;
    }

    // Maps every test-project document path (OrdinalIgnoreCase) to its project name. An explicit filePath that
    // lives in a test project returns an empty map: naming a test project always includes it.
    private async Task<Dictionary<string, string>> BuildTestDocumentMapAsync(string resolvedAbsolutePath, CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // READCHOKEPOINT-CAST: same cast as SymbolNavigationService.LocateSymbolTool; ISolutionProvider has no GetSolutionAsync.
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        foreach (var project in solution.Projects)
        {
            if (!TestProjectDetector.IsTestProject(project))
            {
                continue;
            }
            foreach (var document in project.Documents)
            {
                if (!string.IsNullOrEmpty(document.FilePath))
                {
                    map[document.FilePath] = project.Name;
                }
            }
        }
        if (!string.IsNullOrEmpty(resolvedAbsolutePath) && map.ContainsKey(resolvedAbsolutePath))
        {
            map.Clear();
        }
        return map;
    }

    // Drops hits whose file is a test-project document, recording the project name of each dropped hit.
    private static List<T> ExcludeTestHits<T>(List<T> items, Func<T, string?> filePathOf, IReadOnlyDictionary<string, string> testDocProjects, List<string> droppedProjectNames)
    {
        var kept = new List<T>(items.Count);
        foreach (var item in items)
        {
            string? path = filePathOf(item);
            if (path != null && testDocProjects.TryGetValue(path, out var projectName))
            {
                droppedProjectNames.Add(projectName);
                continue;
            }
            kept.Add(item);
        }
        return kept;
    }

    private static string DroppedTestHitsNote(List<string> droppedProjectNames)
    {
        if (droppedProjectNames.Count == 0)
        {
            return string.Empty;
        }
        int projects = droppedProjectNames.Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return $" {droppedProjectNames.Count} reference(s) in {projects} test project(s) excluded because includeTests is false; pass includeTests: true (needed for blast-radius checks).";
    }

    /// <summary>
    /// Zero-hit explanation for FindReferences: names the project scope that was searched and how to pin or scan instead.
    /// Returns an empty string when the summary has hits.
    /// </summary>
    private static string ZeroResultScopeNote(ListSummary summary, string symbolName, bool includeTests)
    {
        if (summary.TotalCount != 0)
        {
            return string.Empty;
        }

        var scope = includeTests ? "all projects including test projects" : "non-test projects only (includeTests: false)";
        return $" Searched {scope} for the declaration resolved from '{symbolName}'. If you expected hits, pin the right declaration with filePath and contextSnippet, or scan text with {ToolCallHint.Call("Search", ("mode", "text"), ("query", SignatureEntries.IsSignatureEntry(symbolName) ? SignatureEntries.NameOf(symbolName) : symbolName))}.";
    }

    // otherData items for the non-empty notes; null when there are none, so the member is omitted from the payload.
    private static List<OtherDataItem>? Notes(string source, FindingSeverity severity, params string[] notes)
        => OtherDataItem.Merge(null, [.. notes.Where(n => n.Length > 0).Select(n => new OtherDataItem(source, n.Trim(), severity))]);

    // Hint for attributeUsages hits hidden by includeTests: false. Leading space so it appends to a note.
    private static string HiddenTestHitsHint(List<string> hiddenTestProjects)
    {
        if (hiddenTestProjects.Count == 0)
        {
            return string.Empty;
        }
        var perProject = hiddenTestProjects.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).Select(g => $"{g.Key} {g.Count()}");
        return $" +{hiddenTestProjects.Count} more in test projects ({string.Join(", ", perProject)}), hidden because includeTests is false - rerun with includeTests: true to include them.";
    }

    // A zero-result success names the symbol that had no hits, so it cannot read as an unresolved name.
    private static string ResolvedTargetNote(ListSummary summary, UsageTarget target)
        => summary.TotalCount != 0 || target.Symbol is not { } symbol
            ? string.Empty
            : $"The resolved target is {symbol.GetDocumentationCommentId() ?? symbol.ToDisplayString()}.";

    private static string HiddenFamilyNote<TItem>(UsageSearchHits<TItem> hits, string? containingType, string? contextSnippet)
        => hits.HiddenCount == 0
            ? string.Empty
            : CandidateCallRenderer.RenderHiddenFamilyNote(
                hits.HiddenCount,
                hits.HiddenMembers,
                ToolCallContext.Current?.ToolName ?? "Search",
                string.IsNullOrWhiteSpace(containingType) && contextSnippet != null ? SelectorParameters.ContextSnippet : null);

    public async Task<SentinelCallToolResult<object>> FindReferences(ToolCallReason reason, string symbolName, FindReferencesKind kind, string? filePath = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containingType = null, bool includeTests = true, CancellationToken cancellationToken = default, SymbolKindFilter symbolKind = SymbolKindFilter.any)
    {
        try
        {
            // Run(int) selects an overload: the engine gets the bare name and the entry. A name without '(' passes as written.
            var signatureEntry = SignatureEntries.TrySplitSignature(symbolName, out var bareName);
            var targetName = signatureEntry is null ? symbolName : bareName;
            FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
            var testDocProjects = includeTests
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : await BuildTestDocumentMapAsync(filePathResolved.Absolute, cancellationToken);
            var droppedProjectNames = new List<string>();
            if (kind == FindReferencesKind.callers)
            {
                var hits = await _symbolNavigationEngine.FindCallersWithTargetAsync(filePathResolved, targetName, contextSnippet, lineBefore, lineAfter, containingType: containingType, cancellationToken: cancellationToken, includeTests: includeTests, signatureEntry: signatureEntry, symbolKind: symbolKind);
                var result = ExcludeTestHits(hits.Items.ToList(), c => c.FilePath, testDocProjects, droppedProjectNames);
                var summary = SummarizeListResult.Build(result, c => c.FilePath);
                return new SentinelCallToolResult<object>
                {
                    IsError = false,
                    SuccessData = new CallersSearchResult(result, summary)
                    {
                        Selection = hits.Target.Selection,
                        OtherData = OtherDataItem.Merge(
                            Notes(OtherDataItem.Sources.Search, FindingSeverity.Info, DroppedTestHitsNote(droppedProjectNames), ZeroResultScopeNote(summary, symbolName, includeTests),
                                ResolvedTargetNote(summary, hits.Target), HiddenFamilyNote(hits, containingType, contextSnippet)),
                            await ConstructionSiteFindings.ForSymbolAsync(hits.Target.Solution, hits.Target.Symbol!, "Search", cancellationToken, path => testDocProjects.ContainsKey(path)))
                    }
                };
            }

            if (kind == FindReferencesKind.implementations)
            {
                var hits = await _symbolNavigationEngine.FindImplementationsWithTargetAsync(filePathResolved, targetName, contextSnippet, lineBefore, lineAfter, containingType: containingType, cancellationToken: cancellationToken, includeTests: includeTests, signatureEntry: signatureEntry, symbolKind: symbolKind);
                var result = ExcludeTestHits(hits.Items.ToList(), i => i.FilePath, testDocProjects, droppedProjectNames);
                var summary = SummarizeListResult.Build(result, i => i.FilePath ?? "(unknown)");
                return new SentinelCallToolResult<object>
                {
                    IsError = false,
                    SuccessData = new ImplementationsSearchResult(result, summary)
                    {
                        Selection = hits.Target.Selection,
                        OtherData = Notes(OtherDataItem.Sources.Search, FindingSeverity.Info, DroppedTestHitsNote(droppedProjectNames), ZeroResultScopeNote(summary, symbolName, includeTests), ResolvedTargetNote(summary, hits.Target))
                    }
                };
            }

            if (kind == FindReferencesKind.all)
            {
                var hits = await _symbolNavigationEngine.FindCallersWithTargetAsync(filePathResolved, targetName, contextSnippet, lineBefore, lineAfter, containingType: containingType, cancellationToken: cancellationToken, includeTests: includeTests, signatureEntry: signatureEntry, symbolKind: symbolKind);
                var callers = hits.Items.ToList();
                // The implementations half is structurally inapplicable for a concrete target (sealed type,
                // struct, non-virtual member): that is "nothing to implement", not a failure of the whole
                // all-query, so the callers half must still be returned.
                var implementationsSkipped = false;
                List<ImplementationInfo> implementations;
                try
                {
                    implementations = (await _symbolNavigationEngine.FindImplementationsWithTargetAsync(filePathResolved, targetName, contextSnippet, lineBefore, lineAfter, containingType: containingType, cancellationToken: cancellationToken, includeTests: includeTests, familyAsOneTarget: true, signatureEntry: signatureEntry, symbolKind: symbolKind)).Items.ToList();
                }
                catch (ToolTargetIneligibleException)
                {
                    implementations = [];
                    implementationsSkipped = true;
                }

                callers = ExcludeTestHits(callers, c => c.FilePath, testDocProjects, droppedProjectNames);
                implementations = ExcludeTestHits(implementations, i => i.FilePath, testDocProjects, droppedProjectNames);
                var combinedPaths = callers.Select(c => c.FilePath).Concat(implementations.Select(i => i.FilePath ?? "(unknown)")).ToList();
                var summary = SummarizeListResult.Build(combinedPaths, p => p);
                return new SentinelCallToolResult<object>
                {
                    IsError = false,
                    SuccessData = new ReferencesSearchResult(callers, implementations, summary)
                    {
                        Selection = hits.Target.Selection,
                        OtherData = OtherDataItem.Merge(
                            Notes(OtherDataItem.Sources.Search, FindingSeverity.Info, DroppedTestHitsNote(droppedProjectNames), ZeroResultScopeNote(summary, symbolName, includeTests),
                                ResolvedTargetNote(summary, hits.Target), HiddenFamilyNote(hits, containingType, contextSnippet),
                                implementationsSkipped ? "Implementations skipped: the target cannot have implementations (sealed/static type or non-virtual member)." : string.Empty),
                            await ConstructionSiteFindings.ForSymbolAsync(hits.Target.Solution, hits.Target.Symbol!, "Search", cancellationToken, path => testDocProjects.ContainsKey(path)))
                    }
                };
            }

            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"Unhandled kind '{kind}'.")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "FindReferences ({Kind}) failed for '{SymbolName}'", kind, symbolName);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "FindReferences")
            };
        }
    }
}