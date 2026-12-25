using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;

namespace RoslynSentinel.Services.Basic.Navigation;

public class SymbolRelationshipService
{
    private readonly DiscoveryEngine _discoveryEngine;
    private readonly UsageQueryEngine _usageQueryEngine;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly IWorkspaceManager _workspaceManager;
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
    public SymbolRelationshipService(DiscoveryEngine discoveryEngine, UsageQueryEngine usageQueryEngine, SymbolNavigationEngine symbolNavigationEngine, IWorkspaceManager workspaceManager)
    {
        _discoveryEngine = discoveryEngine;
        _usageQueryEngine = usageQueryEngine;
        _symbolNavigationEngine = symbolNavigationEngine;
        _workspaceManager = workspaceManager;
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
            FindUsagesSearchKind.attributeUsages => await _usageQueryEngine.FindAttributeUsagesAsync(name, projectName, filePathResolved, includeTests: includeTests || hideTestHits, hasAttribute: hasAttribute, cancellationToken: cancellationToken),
            FindUsagesSearchKind.objectCreations => await _usageQueryEngine.FindObjectCreationSitesAsync(name, filePathResolved, projectName, sortByFrequency, cancellationToken),
            FindUsagesSearchKind.extensionsFor => Take(await _symbolNavigationEngine.FindExtensionMethodsAsync(name, projectName, containerName, cancellationToken)),
            FindUsagesSearchKind.typesWithAttribute => await _usageQueryEngine.FindTypesByAttributeAsync(name, includeTests || hideTestHits, projectName, cancellationToken),
            FindUsagesSearchKind.methodsByReturnType => await _usageQueryEngine.FindMethodsByReturnTypeAsync(name, cancellationToken),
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

    public async Task<object> QuerySymbolRelationships(ToolCallReason reason, string name, FindUsagesSearchKind searchKind, string? projectName = null, string? filePath = null, bool sortByFrequency = false, bool includeTests = true, string? hasAttribute = null, string? containerName = null, CancellationToken cancellationToken = default)
    {
        // The two kinds that resolve a type: containerName applies to them, and they tell "not found" apart from "found, no rows".
        var resolvesType = searchKind is FindUsagesSearchKind.implementorsOf or FindUsagesSearchKind.extensionsFor;
        var hasContainer = !string.IsNullOrWhiteSpace(containerName);
        if (hasContainer && !resolvesType)
        {
            throw new InvalidArgumentException($"{SelectorParameters.ContainerName} applies only to searchKind {nameof(FindUsagesSearchKind.implementorsOf)} and {nameof(FindUsagesSearchKind.extensionsFor)}, not {searchKind}.");
        }

        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        if (searchKind == FindUsagesSearchKind.objectCreations)
        {
            var resolved = (await _symbolNavigationEngine.LocateSymbolAsync(name, "any", projectName: projectName, cancellationToken: cancellationToken)).Matches;
            if (resolved.Count > 0 && resolved.All(s => MemberSymbolKinds.Contains(s.SymbolKind)))
            {
                var kindsFound = string.Join(", ", resolved.Select(s => s.SymbolKind).Distinct());
                // The container narrows the lookup only for a qualified name that one type declares; the simple name alone covers the rest.
                var containers = resolved.Select(s => s.ContainingType).Distinct().ToList();
                var container = name.Contains('.') && containers is [var only] ? only : null;
                throw new InvalidArgumentException($"'{name}' resolves to a {kindsFound} ({resolved.Count} declaration(s) found), not a type - " + "objectCreations only matches 'new TypeName(...)' expressions and is structurally incapable of " + "returning anything for a member name.")
                {
                    Facts = [new MemberCallSitesHint(resolved[0].SymbolName, container)],
                };
            }
        }

        var hiddenTestProjects = new List<string>();
        RelationshipQuery primary = new([], null);
        NotFoundException? primaryMiss = null;
        try
        {
            primary = await RunRelationshipQueryAsync(searchKind, name, projectName, filePathResolved, sortByFrequency, includeTests, hasAttribute, hiddenTestProjects, containerName, cancellationToken);
        }
        // No broaden pass under containerName: the other kinds cannot honor it, so the refusal and its retry rows stand.
        catch (NotFoundException ex) when (ex.MissingTargetKind != MissingTargetKinds.Project && !hasContainer)
        {
            primaryMiss = ex;
        }

        var results = primary.Rows;
        // A type that was found with no rows is a final empty result.
        if (results.Count > 0 || (primaryMiss is null && resolvesType))
        {
            return new SymbolRelationshipsResult(results, Notes(OtherDataItem.Sources.QuerySymbolRelationships, FindingSeverity.Info, HiddenTestHitsHint(hiddenTestProjects))) { Selection = primary.Selection, Facts = IncludeTestsFacts(hiddenTestProjects.Count > 0) };
        }

        if (primaryMiss is null && !string.IsNullOrWhiteSpace(hasAttribute))
        {
            // Broaden-on-empty cannot honor the hasAttribute filter, so skip it.
            return new SymbolRelationshipsResult(results, Notes(OtherDataItem.Sources.QuerySymbolRelationships, FindingSeverity.Info,
                $"0 results for '{searchKind}' with hasAttribute '{hasAttribute}'. Broaden-on-empty was skipped because it cannot apply the hasAttribute filter." + HiddenTestHitsHint(hiddenTestProjects)))
            {
                Facts = [new RetryInputsHint(new Dictionary<string, string>(), ["hasAttribute"]), .. IncludeTestsFacts(hiddenTestProjects.Count > 0)]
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
            catch (Exception ex) when (ex is NotFoundException or AmbiguousTargetException)
            {
                // The name is not one type for this kind: nothing to report under it.
            }
        }

        // Including tests widens only a search that no project or file already narrows (naming a test project includes it).
        var testsExcluded = !includeTests && string.IsNullOrEmpty(projectName) && string.IsNullOrEmpty(filePath);
        if (broadened.Count == 0)
        {
            // A target that did not resolve is an error, never a zero-result success.
            if (primaryMiss is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primaryMiss).Throw();
            }

            // Only claim a global miss when the whole solution was searched; a narrowed scope
            // (test projects excluded, or a single project) must say what was actually covered.
            var scopeNote = includeTests && string.IsNullOrEmpty(projectName) ? "This is a trustworthy 'not found anywhere' signal, not an error." : "Searched scope: " + (string.IsNullOrEmpty(projectName) ? "non-test projects only" : $"project '{projectName}'" + (includeTests ? string.Empty : " (non-test)")) + ". This is NOT a 'not found anywhere' signal." + HiddenTestHitsHint(hiddenTestProjects) + "";
            return new SymbolRelationshipsResult(results, Notes(OtherDataItem.Sources.QuerySymbolRelationships, FindingSeverity.Caution,
                $"0 results for '{searchKind}'. Broadened search across all relationship kinds - " + "nothing found under any kind. " + scopeNote))
            {
                Facts = IncludeTestsFacts(testsExcluded)
            };
        }

        // Relationships stays null: the per-kind lists are written as arrays beside it.
        return new SymbolRelationshipsResult(null, Notes(OtherDataItem.Sources.QuerySymbolRelationships, FindingSeverity.Caution,
            (primaryMiss is null ? $"0 results for '{searchKind}'." : $"No type '{name}' was found for '{searchKind}'.") + " Broadened search across all relationship kinds." + HiddenTestHitsHint(hiddenTestProjects)))
        {
            BroadenedKinds = broadened.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
            Facts = IncludeTestsFacts(testsExcluded)
        };
    }

    public async Task<BestInsertionResult> GetBestInsertionPoint(ToolCallReason reason, string filePath, string containerName, InsertionMemberKind memberKind, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        var result = await _discoveryEngine.FindBestInsertionPointAsync(filePathResolved, containerName, memberKind.ToString(), cancellationToken: cancellationToken);
        return result;
    }

    public async Task<object> PreviewRenameImpact(ToolCallReason reason, string? filePath = null, string? symbolName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? docCommentId = null, string? projectName = null, CancellationToken cancellationToken = default)
    {
        // Without either locator the engine threw "File not found: " with an empty path, and a 10-chain run
        // (host 113, 2026-11-10, run 209) repeated the same call 9 times. Say what is missing and how to get it.
        if (string.IsNullOrWhiteSpace(filePath) && string.IsNullOrWhiteSpace(docCommentId))
        {
            // The lookup never ran, so the symbol is not known to be missing; the fact lets the renderer offer the symbol lookup that finds the declaring file.
            throw new InvalidArgumentException($"PreviewRenameImpact needs filePath (the file that declares '{symbolName}') or docCommentId plus projectName; " +
                "symbolName alone cannot locate the symbol. Nothing was run.")
            {
                Facts = string.IsNullOrWhiteSpace(symbolName) ? [] : [TargetNotFoundHint.From(MissingTargetKinds.Symbol, symbolName)],
            };
        }

        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        var result = await _discoveryEngine.PreviewRenameImpactAsync(filePathResolved, symbolName, contextSnippet, lineBefore, lineAfter, docCommentId, projectName, cancellationToken);
        return result;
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
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        foreach (var project in solution.Projects)
        {
            if (!TestProjectCheck.IsTestProject(project))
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
        return $" {droppedProjectNames.Count} reference(s) in {projects} test project(s) excluded because includeTests is false.";
    }

    // The includeTests retry, only when test hits were dropped.
    private static IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> IncludeTestsFacts(bool offer)
        => offer ? [NavigationRetries.HiddenTestRetry()] : [];

    /// <summary>
    /// Zero-hit explanation for FindReferences: names the project scope that was searched.
    /// Returns an empty string when the summary has hits.
    /// </summary>
    private static string ZeroResultScopeNote(ListSummary summary, string symbolName, bool includeTests)
    {
        if (summary.TotalCount != 0)
        {
            return string.Empty;
        }

        var scope = includeTests ? "all projects including test projects" : "non-test projects only (includeTests: false)";
        return $" Searched {scope} for the declaration resolved from '{symbolName}'.";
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
        return $" +{hiddenTestProjects.Count} more in test projects ({string.Join(", ", perProject)}), hidden because includeTests is false.";
    }

    // A zero-result success names the symbol that had no hits, so it cannot read as an unresolved name.
    // A symbol with a doc-comment id is named by ResolvedTargetDocCommentId; the note covers only one without.
    private static string ResolvedTargetNote(ListSummary summary, UsageTarget target)
        => summary.TotalCount != 0 || target.Symbol is not { } symbol || symbol.GetDocumentationCommentId() is not null
            ? string.Empty
            : $"The resolved target is {symbol.ToDisplayString()}.";

    // The resolved target of a zero-result search; null when there were hits or the symbol has no doc-comment id.
    private static string? ZeroResultTargetId(ListSummary summary, UsageTarget target)
        => summary.TotalCount == 0 ? target.Symbol?.GetDocumentationCommentId() : null;

    // Count and member names only; the call that includes them is the RetryInputsHint of HiddenFamilyFacts.
    private static string HiddenFamilyNote<TItem>(UsageSearchHits<TItem> hits)
        => hits.HiddenCount == 0
            ? string.Empty
            : $"{hits.HiddenCount} more call sites bind to other members of this family ({string.Join(", ", hits.HiddenMembers)}).";

    // The input that narrowed the target (contextSnippet when no container did, else the container), dropped to include the hidden call sites.
    private static IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> HiddenFamilyFacts<TItem>(UsageSearchHits<TItem> hits, string? containingType, string? contextSnippet)
        => hits.HiddenCount == 0
            ? []
            : [new RetryInputsHint(new Dictionary<string, string>(), [string.IsNullOrWhiteSpace(containingType) && contextSnippet != null ? SelectorParameters.ContextSnippet : SelectorParameters.ContainerName])];

    public async Task<object> FindReferences(ToolCallReason reason, string symbolName, FindReferencesKind kind, string? filePath = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containingType = null, bool includeTests = true, CancellationToken cancellationToken = default, SymbolKindFilter symbolKind = SymbolKindFilter.any)
    {
        // Run(int) selects an overload: the engine gets the bare name and the entry. A name without '(' passes as written.
        // A documentation-comment ID carries its own parameter list, so it passes whole.
        var isDocCommentId = SymbolWireResolver.IsDocCommentId(symbolName);
        var bareName = symbolName;
        var signatureEntry = isDocCommentId ? null : SignatureEntries.TrySplitSignature(symbolName, out bareName);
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
            return new CallersSearchResult(result, summary)
            {
                Selection = hits.Target.Selection,
                ResolvedTargetDocCommentId = ZeroResultTargetId(summary, hits.Target),
                Facts = [.. IncludeTestsFacts(droppedProjectNames.Count > 0), .. isDocCommentId ? [] : HiddenFamilyFacts(hits, containingType, contextSnippet)],
                OtherData = OtherDataItem.Merge(
                    Notes(OtherDataItem.Sources.Search, FindingSeverity.Info, DroppedTestHitsNote(droppedProjectNames), ZeroResultScopeNote(summary, symbolName, includeTests),
                        ResolvedTargetNote(summary, hits.Target), HiddenFamilyNote(hits)),
                    await ConstructionSiteFindings.ForSymbolAsync(hits.Target.Solution, hits.Target.Symbol!, "Search", cancellationToken, path => testDocProjects.ContainsKey(path)))
            };
        }

        if (kind == FindReferencesKind.implementations)
        {
            var hits = await _symbolNavigationEngine.FindImplementationsWithTargetAsync(filePathResolved, targetName, contextSnippet, lineBefore, lineAfter, containingType: containingType, cancellationToken: cancellationToken, includeTests: includeTests, signatureEntry: signatureEntry, symbolKind: symbolKind);
            var result = ExcludeTestHits(hits.Items.ToList(), i => i.FilePath, testDocProjects, droppedProjectNames);
            var summary = SummarizeListResult.Build(result, i => i.FilePath ?? "(unknown)");
            return new ImplementationsSearchResult(result, summary)
            {
                Selection = hits.Target.Selection,
                ResolvedTargetDocCommentId = ZeroResultTargetId(summary, hits.Target),
                Facts = IncludeTestsFacts(droppedProjectNames.Count > 0),
                OtherData = Notes(OtherDataItem.Sources.Search, FindingSeverity.Info, DroppedTestHitsNote(droppedProjectNames), ZeroResultScopeNote(summary, symbolName, includeTests), ResolvedTargetNote(summary, hits.Target))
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
            catch (TargetIneligibleException)
            {
                implementations = [];
                implementationsSkipped = true;
            }

            callers = ExcludeTestHits(callers, c => c.FilePath, testDocProjects, droppedProjectNames);
            implementations = ExcludeTestHits(implementations, i => i.FilePath, testDocProjects, droppedProjectNames);
            var combinedPaths = callers.Select(c => c.FilePath).Concat(implementations.Select(i => i.FilePath ?? "(unknown)")).ToList();
            var summary = SummarizeListResult.Build(combinedPaths, p => p);
            return new ReferencesSearchResult(callers, implementations, summary)
            {
                Selection = hits.Target.Selection,
                ResolvedTargetDocCommentId = ZeroResultTargetId(summary, hits.Target),
                Facts = [.. IncludeTestsFacts(droppedProjectNames.Count > 0), .. isDocCommentId ? [] : HiddenFamilyFacts(hits, containingType, contextSnippet)],
                OtherData = OtherDataItem.Merge(
                    Notes(OtherDataItem.Sources.Search, FindingSeverity.Info, DroppedTestHitsNote(droppedProjectNames), ZeroResultScopeNote(summary, symbolName, includeTests),
                        ResolvedTargetNote(summary, hits.Target), HiddenFamilyNote(hits),
                        implementationsSkipped ? "Implementations skipped: the target cannot have implementations (sealed/static type or non-virtual member)." : string.Empty),
                    await ConstructionSiteFindings.ForSymbolAsync(hits.Target.Solution, hits.Target.Symbol!, "Search", cancellationToken, path => testDocProjects.ContainsKey(path)))
            };
        }

        throw new InvalidArgumentException($"Unhandled kind '{kind}'.");
    }
}