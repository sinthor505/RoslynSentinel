using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Services.Core.Vocabulary;

namespace RoslynSentinel.Services.Core.Navigation;

public class SymbolNavigationService
{
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly ImpactAnalyzer _impactAnalyzer;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;

    public SymbolNavigationService(
        SymbolNavigationEngine symbolNavigationEngine,
        ImpactAnalyzer impactAnalyzer,
        IWorkspaceManager workspaceManager,
        ILogger logger)
    {
        _symbolNavigationEngine = symbolNavigationEngine;
        _impactAnalyzer = impactAnalyzer;
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    public async Task<object> LocateSymbol(
        ToolCallReason reason,
        string symbolName,
        SymbolKindFilter symbolKind = SymbolKindFilter.any,
        string? containingType = null,
        string? containingNamespace = null,
        string? projectName = null,
        string? filePath = null,
        bool exactMatch = true,
        bool includeTests = true,
        string? fileGlob = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);

        var result = (await _symbolNavigationEngine.LocateSymbolAsync(symbolName, symbolKind.ToString(), containingType, containingNamespace, projectName, filePathResolved, exactMatch, includeTests, cancellationToken: cancellationToken)).Matches;
        // A metadata symbol has no FilePath, so a glob drops it. Every later count and retry below uses the same filter.
        var globRoot = string.IsNullOrEmpty(fileGlob) ? null : _workspaceManager.GetSolutionRoot();
        bool InGlob(SymbolLocation l) => globRoot is null || (l.FilePath is { } located && SearchGlob.Matches(new FilePathWrapper(located, globRoot), fileGlob!));
        if (globRoot is not null)
        {
            result = result.Where(InGlob).ToList();
        }

        // Count the test projects that the default search skipped, so the caller can see why a symbol is missing.
        int excluded = 0;
        Microsoft.CodeAnalysis.Solution? solution = null;
        if (!includeTests && projectName == null && string.IsNullOrEmpty(filePath))
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            foreach (var project in solution.Projects)
            {
                if (TestProjectCheck.IsTestProject(project))
                {
                    excluded++;
                }
            }
        }

        if (result.Count == 0)
        {
            // Only the empty path pays for the retry: say where the hidden test-project hits are, or that none exist.
            var hiddenNote = "";
            var testRetryFoundNothing = false;
            var testRetryFoundHits = false;
            if (excluded > 0)
            {
                var withTests = (await _symbolNavigationEngine.LocateSymbolAsync(symbolName, symbolKind.ToString(), containingType, containingNamespace, projectName, filePathResolved, exactMatch, true, cancellationToken: cancellationToken)).Matches.Where(InGlob).ToList();
                testRetryFoundNothing = withTests.Count == 0;
                testRetryFoundHits = withTests.Count > 0;
                hiddenNote = withTests.Count > 0
                    ? $" {withTests.Count} declaration(s) were found in test project(s) ({string.Join(", ", withTests.GroupBy(l => l.ProjectName).Select(g => $"{g.Key} {g.Count()}"))}), hidden because includeTests is false."
                    : $" {excluded} test project(s) were also searched and hold no match, so the name is not declared anywhere in the solution.";
            }

            // The searched projects mirror SymbolNavigationEngine.LocateSymbolAsync: a validated filePath pins the engine
            // to one file and keeps every project; otherwise test projects are dropped when includeTests is false.
            solution ??= await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var pinnedToFile = filePathResolved.Validated;
            var testsFiltered = !includeTests && projectName == null && !pinnedToFile;
            var searchedProjects = solution.Projects
                .Where(p => projectName == null || p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase))
                .Where(p => !testsFiltered || !TestProjectCheck.IsTestProject(p))
                .ToList();
            var scope = projectName != null
                ? $"project '{projectName}'"
                : $"{searchedProjects.Count} project(s), test projects {(testsFiltered ? "excluded" : "included")}";
            if (pinnedToFile)
            {
                scope += $" (declarations pinned to file '{filePathResolved.Relative}', candidates from these projects)";
            }

            // wholeSolution: true only when nothing narrowed the search (project, pinned file, containing type or namespace), so "does not exist in the solution" is a settled fact.
            // Test exclusion does not narrow it when the solution has no test projects or the include-tests retry above also found nothing (plan_error_policy_pointer Step 11g).
            var testsCovered = !testsFiltered || excluded == 0 || testRetryFoundNothing;
            var wholeSolution = projectName == null && !pinnedToFile && testsCovered && string.IsNullOrEmpty(containingType) && string.IsNullOrEmpty(containingNamespace) && string.IsNullOrEmpty(fileGlob);
            // The diagnosis searches by name: an ID gives its qualified name and kind, and failedId makes each candidate carry its own ID for the retry.
            var byDocCommentId = SymbolWireResolver.IsDocCommentId(symbolName);
            var (missQuery, missKind) = byDocCommentId ? SymbolWireResolver.ParseId(symbolName) : (symbolName, symbolKind.ToString());
            var described = await SymbolNotFoundDetail.DescribeAsync(searchedProjects, missQuery, missKind, scope, projectName, failedId: byDocCommentId ? symbolName : null, wholeSolution: wholeSolution,
                containingType: containingType, containerFilePath: pinnedToFile ? filePathResolved.Absolute : null, cancellationToken: cancellationToken); // arm I container arguments; ignored while the inventory switch is off
            var message = described.Message;
            List<IEngineHint> facts = [.. described.Facts];
            if (testRetryFoundHits)
            {
                facts.Add(NavigationRetries.HiddenTestRetry());
            }

            // Only for exactMatch=true: a wanted name that is a substring of a declared name gets the retry hint.
            if (exactMatch && !byDocCommentId)
            {
                var substringMatches = (await _symbolNavigationEngine.LocateSymbolAsync(symbolName, symbolKind.ToString(), containingType, containingNamespace, projectName, filePathResolved, exactMatch: false, includeTests, cancellationToken: cancellationToken)).Matches.Where(InGlob).ToList();
                if (substringMatches.Count > 0)
                {
                    message += $" {substringMatches.Count} declaration(s) match the name as a substring.";
                    // The substring search just ran, so the repeated call is verified: name the hit when there is only one (several: the count above, no guess).
                    var onlyHit = substringMatches is [var single] ? single.FullyQualifiedName : null;
                    facts.Add(new RetryInputsHint(new Dictionary<string, string> { ["exactMatch"] = "false" }, [], onlyHit));
                }
            }

            // Zero matches is an answer, not an error: the diagnosis is otherData, the next calls are facts for Rendering.
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            return new SymbolSearchResult(result, OtherDataItem.Merge([new OtherDataItem(OtherDataItem.Sources.Search, string.IsNullOrEmpty(solutionRoot) ? message + hiddenNote : RoslynSentinel.Engines.Core.Support.WirePathRewriter.RelativizeInText(message + hiddenNote, solutionRoot.TrimEnd('\\', '/'), out _))], ZeroHitEvidence.For(SearchMode.symbol, missQuery, solutionRoot)))
            {
                Facts = facts,
            };
        }

        return new SymbolSearchResult(result, excluded > 0
            ? [new OtherDataItem(OtherDataItem.Sources.Search, $"{excluded} test project(s) were excluded because includeTests is false.")]
            : null);
    }

    public async Task<object> InspectSymbol(
        ToolCallReason reason,
        string filePath,
        string contextSnippet,
        InspectSymbolAspect aspect,
        string? lineBefore = null,
        string? lineAfter = null,
        CancellationToken cancellationToken = default
        )
    {
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);

        try
        {
            // Same file-lookup guard as ReplaceSnippetBatch: a blank path or no loaded solution keeps its own text;
            // a misspelt or missing file gets the shared not-found text with its near matches.
            if (!filePathResolved.Validated
                && (filePathResolved.FailureReason == FilePathFailureReason.NoSolutionLoaded || string.IsNullOrWhiteSpace(filePathResolved.Absolute)))
            {
                if (filePathResolved.FailureReason == FilePathFailureReason.NoSolutionLoaded)
                {
                    throw new SolutionNotLoadedException(SolutionNotLoadedMessage.Build(_workspaceManager.LoadState))
                    {
                        Facts = SolutionNotLoadedMessage.FactsFor(_workspaceManager.LoadState),
                    };
                }
                throw new InvalidArgumentException("path could not be resolved.");
            }
            var lookup = await _workspaceManager.GetDocumentAsync(filePathResolved, ReadSource.Committed, cancellationToken);
            // A missing or ambiguous file throws with its file-miss facts; the boundary maps it.
            lookup.GetDocumentOrThrow();

            if (aspect == InspectSymbolAspect.info)
            {
                var symbolInfo = await _symbolNavigationEngine.GetSymbolInfoAsync(filePathResolved, contextSnippet, lineBefore, lineAfter, cancellationToken);
                // records the DECLARING file (metadata symbols have no DefinedInFile and record nothing)
                if (!string.IsNullOrEmpty(symbolInfo.DefinedInFile))
                {
                    await _workspaceManager.RecordWholeFileObservedAsync(_workspaceManager.ResolveFromWire(symbolInfo.DefinedInFile), cancellationToken);
                }
                return symbolInfo;
            }
            if (aspect == InspectSymbolAspect.blastRadius)
            {
                var result = await _impactAnalyzer.AnalyzeImpactAsync(filePathResolved, contextSnippet, lineBefore, lineAfter, cancellationToken: cancellationToken);
                return result;
            }
            throw new InvalidArgumentException($"Unhandled aspect '{aspect}'.");
        }
        catch (NotFoundException ex) when (ex.MissingTargetKind is null || !MissingTargetKinds.FileKinds.Contains(ex.MissingTargetKind))
        {
            // A symbol or snippet miss (not a missing file): the file is known to exist, so its outline is the next lookup.
            throw ex.WithFacts([new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, filePath)]);
        }
    }

    public async Task<object> GetTypeInfo(
        ToolCallReason reason,
        string typeName,
        TypeInfoInclude include = TypeInfoInclude.both,
        string? projectName = null,
        bool includeInherited = true,
        string? containerName = null,
        CancellationToken cancellationToken = default)
    {
        TypeHierarchyReport? hierarchy = null;
        TypeLookupItems<TypeMemberDetail>? members = null;
        if (include == TypeInfoInclude.hierarchy || include == TypeInfoInclude.both)
        {
            hierarchy = await _symbolNavigationEngine.GetTypeHierarchyAsync(typeName, projectName, containerName, cancellationToken);
        }
        if (include == TypeInfoInclude.members || include == TypeInfoInclude.both)
        {
            members = await _symbolNavigationEngine.GetTypeMembersDetailAsync(typeName, projectName, includeInherited, containerName, cancellationToken);
        }
        if (include == TypeInfoInclude.hierarchy)
        {
            return hierarchy!;
        }
        if (include == TypeInfoInclude.members)
        {
            return new TypeMembersResult(members!.Items) { Selection = members.Selection };
        }
        if (include == TypeInfoInclude.both)
        {
            return new TypeInfoResult(hierarchy!, members!.Items) { Selection = hierarchy!.Selection };
        }
        throw new InvalidArgumentException($"Unhandled include '{include}'.");
    }
}
