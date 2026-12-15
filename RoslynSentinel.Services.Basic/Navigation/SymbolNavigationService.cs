using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Data;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.Navigation;

public class SymbolNavigationService
{
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly ImpactAnalyzer _impactAnalyzer;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;

    // Which tools this server can serve, for the not-found hints; null (unit tests, hosts without a surface) = every tool callable.
    private readonly ActiveToolSurface? _activeToolSurface;

    public SymbolNavigationService(
        SymbolNavigationEngine symbolNavigationEngine,
        ImpactAnalyzer impactAnalyzer,
        IWorkspaceManager workspaceManager,
        ILogger logger,
        ActiveToolSurface? activeToolSurface = null)
    {
        _activeToolSurface = activeToolSurface;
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

        var result = await _symbolNavigationEngine.LocateSymbolAsync(symbolName, symbolKind.ToString(), containingType, containingNamespace, projectName, filePathResolved, exactMatch, includeTests, cancellationToken);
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
            // READCHOKEPOINT-CAST: same cast as SymbolNavigationEngine.LocateSymbolAsync; ISolutionProvider has no GetSolutionAsync.
            solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
            foreach (var project in solution.Projects)
            {
                if (TestProjectDetector.IsTestProject(project))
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
            if (excluded > 0)
            {
                var withTests = (await _symbolNavigationEngine.LocateSymbolAsync(symbolName, symbolKind.ToString(), containingType, containingNamespace, projectName, filePathResolved, exactMatch, true, cancellationToken)).Where(InGlob).ToList();
                testRetryFoundNothing = withTests.Count == 0;
                hiddenNote = withTests.Count > 0
                    ? $" {withTests.Count} declaration(s) were found in test project(s) ({string.Join(", ", withTests.GroupBy(l => l.ProjectName).Select(g => $"{g.Key} {g.Count()}"))}), hidden because includeTests is false; pass includeTests: true to see them."
                    : $" {excluded} test project(s) were also searched and hold no match, so the name is not declared anywhere in the solution.";
            }

            // The searched projects mirror SymbolNavigationEngine.LocateSymbolAsync: a validated filePath pins the engine
            // to one file and keeps every project; otherwise test projects are dropped when includeTests is false.
            solution ??= await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var pinnedToFile = filePathResolved.Validated;
            var testsFiltered = !includeTests && projectName == null && !pinnedToFile;
            var searchedProjects = solution.Projects
                .Where(p => projectName == null || p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase))
                .Where(p => !testsFiltered || !TestProjectDetector.IsTestProject(p))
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
            var message = await SymbolNotFoundDetail.BuildAsync(searchedProjects, symbolName, symbolKind.ToString(), scope, projectName, isCallable: _activeToolSurface is null ? null : _activeToolSurface.IsCallable, nextCall: null, cancellationToken, wholeSolution: wholeSolution,
                containingType: containingType, containerFilePath: pinnedToFile ? filePathResolved.Absolute : null); // arm I container arguments; ignored while the inventory switch is off

            // Only for exactMatch=true: a wanted name that is a substring of a declared name gets the retry hint.
            if (exactMatch)
            {
                var substringMatches = (await _symbolNavigationEngine.LocateSymbolAsync(symbolName, symbolKind.ToString(), containingType, containingNamespace, projectName, filePathResolved, exactMatch: false, includeTests, cancellationToken)).Where(InGlob).ToList();
                if (substringMatches.Count > 0)
                {
                    message += $" exactMatch=false would match {substringMatches.Count} declaration(s): {(globRoot is null ? ToolCallHint.Call("Search", ("mode", "symbol"), ("query", symbolName), ("exactMatch", "false")) : ToolCallHint.Call("Search", ("mode", "symbol"), ("query", symbolName), ("exactMatch", "false"), ("fileGlob", fileGlob!)))}.";
                }
            }

            // Zero matches is an answer, not an error: the guidance is a hint, whose text the wire path filter leaves as is.
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            return new SymbolSearchResult(result, OtherDataItem.Merge(null, ZeroHitEvidence.For(SearchMode.symbol, symbolName, solutionRoot)))
            {
                ResponseHints = [new ResponseHint(ResponseHintKind.Caveat, RelativizeHintText(message + hiddenNote, solutionRoot))],
            };
        }

        return new SymbolSearchResult(result, excluded > 0
            ? [new OtherDataItem(OtherDataItem.Sources.Search, $"{excluded} test project(s) were excluded because includeTests is false; pass includeTests: true to include them.")]
            : null);
    }

    // The not-found text also carries candidate and orientation paths, some inside a rendered tool call where backslashes
    // are doubled (ToolCallHint), so both spellings of the solution root are removed.
    private static string RelativizeHintText(string text, string? solutionRoot)
    {
        var root = solutionRoot?.TrimEnd('\\', '/');
        if (string.IsNullOrEmpty(root))
        {
            return text;
        }

        var escapedRootPrefix = (root + "\\").Replace("\\", "\\\\");
        return WirePathRewriter.RelativizeInText(text.Replace(escapedRootPrefix, string.Empty, StringComparison.OrdinalIgnoreCase), root, out _);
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
        // Prefilled option for a not-found snippet, shared by the info branch, its default text and the catch path.
        var outlineOption = $"{ToolCallHint.Call("GetFileOutline", ("filePath", filePath))} shows the file's members and their lines; lineBefore/lineAfter pin a match.";

        try
        {
            // Same file-lookup guard as ReplaceSnippetBatch: a blank path or no loaded solution keeps its own text;
            // a misspelt or missing file gets the shared not-found text with its near matches.
            if (!filePathResolved.Validated
                && (filePathResolved.FailureReason == FilePathFailureReason.NoSolutionLoaded || string.IsNullOrWhiteSpace(filePathResolved.Absolute)))
            {
                throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, filePathResolved.FailureReason == FilePathFailureReason.NoSolutionLoaded ? SolutionNotLoadedMessage.Build(_workspaceManager.LoadState) : "path could not be resolved."));
            }
            var lookup = await _workspaceManager.GetDocumentAsync(filePathResolved, ReadSource.Committed, cancellationToken);
            if (!lookup.TryGetDocument(out _))
            {
                throw new ResultErrorException(lookup.ToResultError());
            }

            if (aspect == InspectSymbolAspect.info)
            {
                var symbolInfo = await _symbolNavigationEngine.GetSymbolInfoAsync(filePathResolved, contextSnippet, lineBefore, lineAfter, cancellationToken);
                if (symbolInfo == null || symbolInfo.Kind == "Error")
                {
                    var snippetPreview = contextSnippet.Length > 60 ? contextSnippet[..60] + "..." : contextSnippet;
                    var errorMsg = string.IsNullOrEmpty(symbolInfo?.Error) ?
                        $"Could not resolve a symbol in '{filePathResolved}' for contextSnippet \"{snippetPreview}\". " +
                        "This means one of: the snippet text does not appear verbatim in the file, it matched a " +
                        "location with no bindable symbol (e.g. whitespace, a keyword, or a comment), or it matched " +
                        "more than one location and lineBefore/lineAfter did not disambiguate. " +
                        outlineOption
                        : symbolInfo!.Error + " " + outlineOption;
                    // error-policy side channel (plan_error_policy_pointer Step 5); text-neutral
                    ToolCallContext.Current?.RecordMissingTarget("symbol");
                    throw new ResultErrorException(new ResultError(symbolInfo?.ErrorCode ?? ToolErrorCode.NotFound, errorMsg) { Facts = symbolInfo?.Facts ?? [] });
                }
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

                if (!string.IsNullOrEmpty(result.Error))
                {
                    // error-policy side channel (plan_error_policy_pointer Step 5); text-neutral
                    // Only a symbol-resolution miss (ErrorCode NotFound) counts; every lookup miss carries a code, and a null code is an
                    // internal failure (no syntax root, or an unexpected exception) that Code reports as Exception.
                    if (result.ErrorCode == ToolErrorCode.NotFound) { ToolCallContext.Current?.RecordMissingTarget("symbol"); }
                    throw new ResultErrorException(new ResultError(result.Code!, result.Error));
                }

                return result;
            }
            throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Unhandled aspect '{aspect}'."));
        }
        catch (ResultErrorException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "InspectSymbol ({Aspect}) failed in '{FilePathWrapper}'", aspect, filePathResolved);
            if (ex is ToolNotFoundException && (aspect == InspectSymbolAspect.info || aspect == InspectSymbolAspect.blastRadius))
            {
                // The engine throws a snippet miss; the mapped text gets the same prefilled option as the info branch.
                var mapped = ToolErrorMapper.ToResultError(ex, _workspaceManager, "InspectSymbol");
                // with: the structured detail, facts and trace of the mapped error stay.
                throw new ResultErrorException(mapped with { Message = mapped.Message + " " + outlineOption });
            }
            throw new ResultErrorException(ToolErrorMapper.ToResultError(ex, _workspaceManager, "InspectSymbol"));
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
        throw new ResultErrorException(new ResultError(ToolErrorCode.InvalidArgument, $"Unhandled include '{include}'."));
    }
}
