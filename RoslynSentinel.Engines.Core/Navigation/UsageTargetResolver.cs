using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;

using static RoslynSentinel.Engines.Core.Navigation.SymbolNavigationEngine;
using RoslynSentinel.Common.Resolution;
using Microsoft.CodeAnalysis.FindSymbols;
using RoslynSentinel.Engines.Core.Support;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Core.Navigation;

internal enum UsageTargetPurpose
{
    Callers,
    Implementations
}

internal record UsageTargetQuery(
    string? FilePath,
    string SymbolName,
    string? ContextSnippet,
    string? LineBefore,
    string? LineAfter,
    string? ContainingType,
    UsageTargetPurpose Purpose)
{
    /// <summary>False drops test-project candidates while a non-test candidate remains.</summary>
    public bool IncludeTests { get; init; } = true;

    /// <summary>True applies the family rule to an implementations lookup too (the implementations half of a references search).</summary>
    public bool FamilyIsOneTarget { get; init; }

    /// <summary>A signature entry such as Run(int); only a method or constructor declaration that matches it stays a candidate.</summary>
    public string? SignatureEntry { get; init; }

    public SymbolKindFilter SymbolKind { get; init; } = SymbolKindFilter.any;
}

public sealed record UsageTarget(
    ISymbol? Symbol,
    Solution Solution,
    string? ScopedResolutionFailure,
    bool FailureNamesCandidates)
{
    /// <summary>The automatic pick that produced Symbol; null when there was none.</summary>
    public SelectionFact? Selection { get; init; }

    /// <summary>True when containingType or a contextSnippet selected the target; false for the family rule.</summary>
    public bool ExplicitlySelected { get; init; }

    /// <summary>Typed facts of the resolution failure, copied onto the exception the caller throws; in-process only, never serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

/// <summary>The hits of a usage search, the target they are about, and what an explicit selection hid.</summary>
public sealed record UsageSearchHits<TItem>(IReadOnlyList<TItem> Items, UsageTarget Target, int HiddenCount, IReadOnlyList<string> HiddenMembers) : IOperationSuccess;

/// <summary>Resolves the symbol a usage search (references, callers, implementations) is about.</summary>
internal class UsageTargetResolver
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger<SymbolNavigationEngine> _logger;
    public UsageTargetResolver(IWorkspaceManager workspaceManager, ILogger<SymbolNavigationEngine> logger)
    {
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    /// <summary>
    /// Resolves the target symbol for the query. A miss that has a message of its own (ambiguity, snippet or container
    /// mismatch) throws; otherwise Symbol is null and the caller reports it, with ScopedResolutionFailure when a
    /// file-scoped lookup failed. A documentation-comment ID (T:, M:, P:, F:, E:) in symbolName names the declaration
    /// itself and is resolved by ResolveDocCommentIdTargetAsync.
    /// </summary>
    public Task<UsageTarget> ResolveAsync(UsageTargetQuery query, CancellationToken cancellationToken)
        => SymbolWireResolver.IsDocCommentId(query.SymbolName)
            ? ResolveDocCommentIdTargetAsync(query, cancellationToken)
            : query.Purpose == UsageTargetPurpose.Callers
                ? ResolveCallersTargetAsync(query, cancellationToken)
                : ResolveImplementationsTargetAsync(query, cancellationToken);

    // A documentation-comment ID names the declaration itself: no name lookup, no family or own-constructor rule, and a
    // contextSnippet has nothing left to select. filePath, containingType and symbolKind must still agree with it.
    // Several projects declaring the same ID are refused as ambiguous; a declaration without a source file (a referenced
    // assembly's symbol) does not count, like in a lookup by name.
    private async Task<UsageTarget> ResolveDocCommentIdTargetAsync(UsageTargetQuery query, CancellationToken cancellationToken)
    {
        var resultNoun = query.Purpose == UsageTargetPurpose.Callers ? "references" : "implementations";
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var resolved = await DocCommentIdResolver.ResolveAsync(solution, query.SymbolName, null, cancellationToken);
        var declarations = resolved.Declarations.Where(d => d.DeclaringFilePaths.Count > 0).ToList();
        if (!string.IsNullOrWhiteSpace(query.FilePath) && declarations.Count > 0)
        {
            var path = _workspaceManager.ResolveFromWire(query.FilePath).Absolute;
            var inFile = declarations.Where(d => d.DeclaringFilePaths.Contains(path, PathComparison.Comparer)).ToList();
            if (inFile.Count == 0)
            {
                throw new NotFoundException(
                    $"'{query.SymbolName}' is declared in {string.Join(", ", declarations.SelectMany(d => d.DeclaringFilePaths))}, not in '{query.FilePath}'. " +
                    $"The lookup never ran, so this is not a zero-{resultNoun} result.", MissingTargetKinds.Symbol, missingTargetName: query.SymbolName,
                    candidates: BuildAmbiguousCandidates(declarations.Select(d => CandidateOf(d.Symbol)).ToList()));
            }

            declarations = inFile;
        }

        var candidates = declarations.Select(d => CandidateOf(d.Symbol)).ToList();
        if (!string.IsNullOrWhiteSpace(query.ContainingType))
        {
            candidates = FilterByContainer(candidates, query.SymbolName, query.ContainingType, resultNoun);
        }

        var matches = candidates;
        candidates = ApplySelectors(query, matches, () => RetryRows(query, BuildAmbiguousCandidates(matches)));
        if (candidates.Count > 1)
        {
            throw AmbiguousByName(query.SymbolName, candidates, []);
        }

        return new UsageTarget(candidates is [var only] ? only.Symbol : null, solution, null, false) { ExplicitlySelected = true };
    }

    /// <summary>
    /// The symbols declared by the declaration that spans declarationSpan in the committed snapshot, for a caller that has
    /// already resolved the declaration: nothing is looked up by name. A field or event field declares one symbol per
    /// declarator; a positional record parameter declares its property. Throws NotFoundException when any of them
    /// cannot be obtained, so the lookup never reads as zero usages.
    /// </summary>
    public async Task<(Solution Solution, IReadOnlyList<ISymbol> Symbols)> ResolveDeclaredSymbolsAsync(
        FilePathWrapper filePath, TextSpan declarationSpan, CancellationToken cancellationToken)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        var declaration = root is null || !root.FullSpan.Contains(declarationSpan)
            ? null
            : root.FindNode(declarationSpan).DescendantNodesAndSelf()
                .FirstInOrderOrDefault(n => n.Span == declarationSpan && n is MemberDeclarationSyntax or ParameterSyntax);

        List<ISymbol?> symbols = (model is null ? null : declaration) switch
        {
            null => [],
            ParameterSyntax parameter => [SyntaxTargetResolver.PositionalRecordProperty(model!, parameter, cancellationToken)],
            BaseFieldDeclarationSyntax field => field.Declaration.Variables
                .Select(v => model!.GetDeclaredSymbol(v, cancellationToken))
                .ToList(),
            _ => [model!.GetDeclaredSymbol(declaration!, cancellationToken)],
        };

        if (symbols.Count == 0 || symbols.Any(s => s is null))
        {
            throw new NotFoundException(
                $"could not obtain the symbol of the declaration in '{filePath}'. The usage lookup never ran, so this is not a zero-references result.",
                MissingTargetKinds.Symbol, missingTargetName: filePath.ToString());
        }

        return (solution, symbols.OfType<ISymbol>().ToList());
    }

    // The sentence a snippet miss adds when the name is a positional record parameter in the file; empty when it is not.
    private static string DescribePositionalParameters(IReadOnlyList<ParameterSyntax> parameters, string symbolName)
    {
        var records = parameters.Select(p => ((RecordDeclarationSyntax)p.Parent!.Parent!).Identifier.ValueText).Distinct().ToList();
        return records.Count == 0
            ? string.Empty
            : $" '{symbolName}' is a positional parameter of record {string.Join(", ", records)}; point contextSnippet at that line or omit it to resolve the property by name.";
    }

    private async Task<UsageTarget> ResolveCallersTargetAsync(UsageTargetQuery query, CancellationToken cancellationToken)
    {
        var (filePath, symbolName, contextSnippet, lineBefore, lineAfter, containingType, _) = query;
        // The solution is fetched per branch below: the filePath branch takes it from the resolved
        // document (one snapshot for lookup and analysis), the by-name branch reads it directly.
        Solution solution;
        ISymbol? symbol = null;
        SelectionFact? selection = null;

        // The MCP tool layer resolves an omitted `filepath` to FilePathWrapper's empty-string default
        // (via ResolveFromWire), not a C# null -> so checking `filePath != null` alone always took this
        // branch, even when no filepath was actually supplied, silently bypassing the by-name
        // fallback below. Treat blank the same as null.
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            // Original path: resolve from the declaring file.
            // Shared document lookup: case-insensitive exact path, then a unique bare name. A miss throws
            // NotFoundException / AmbiguousTargetException naming the closest real paths or the
            // candidates (it used to surface as a bare InvalidOperationException -> errorCode: Exception).
            var document = (await _workspaceManager.GetDocumentAsync(_workspaceManager.ResolveFromWire(filePath), ReadSource.Committed, cancellationToken))
                .GetDocumentOrThrow();
            solution = document.Project.Solution;
            var root = await document.GetSyntaxRootAsync(cancellationToken);
            var model = await document.GetSemanticModelAsync(cancellationToken);
            if (root == null || model == null)
            {
                throw new InvalidOperationException(
                    $"could not obtain a syntax tree/semantic model for '{filePath}'. " +
                    "This is NOT a confirmed zero-references result - the lookup never ran.");
            }

            // Shared by both branches below so the contextSnippet-failure message (immediately
            // below) can report whether symbolName itself WAS found nearby, instead of leaving the
            // caller unsure whether the name or the snippet is the actual problem.
            // Uses ResolveCandidates (kind-complete: methods/properties/fields/types/etc.) rather
            // than a hand-written MethodDeclarationSyntax/PropertyDeclarationSyntax/
            // FieldDeclarationSyntax-only switch -> the old switch's `_ => false` silently dropped
            // ClassDeclarationSyntax (and every other type kind), so a top-level class's own
            // caller-precheck could never resolve the class itself. See
            // docs/current/proposals/proposal_universal_symbol_resolver.md's Motivation section (the "sixth
            // drifted lookup path").
            var declsSourceText = await document.GetTextAsync(cancellationToken);
            var declCandidates = SyntaxTargetResolver.ResolveCandidates(root, declsSourceText, symbolName, cancellationToken, includePositionalRecordProperties: true);
            if (!string.IsNullOrWhiteSpace(containingType))
            {
                var unfilteredDeclCandidates = declCandidates;
                declCandidates = SyntaxTargetResolver.FilterByContainingTypeStrict(declCandidates, containingType);
                if (declCandidates.Count == 0 && unfilteredDeclCandidates.Count > 0)
                {
                    var declaringTypes = string.Join(", ", unfilteredDeclCandidates.Select(c => c.ContainingTypeName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct());
                    throw new NotFoundException(
                        $"'{symbolName}' is declared in {declaringTypes} in '{filePath}', not in '{containingType}'. " +
                        "The lookup never ran, so this is not a zero-references result.", MissingTargetKinds.Symbol, missingTargetName: symbolName,
                        candidates: SyntaxTargetResolver.BuildDeclarationCandidates(unfilteredDeclCandidates, declsSourceText, document.FilePath ?? filePath));
                }
            }
            var decls = declCandidates
                .Select(c => c.Node)
                .OfType<MemberDeclarationSyntax>()
                .ToList();

            if (contextSnippet != null)
            {
                try
                {
                    symbol = await FindAtSnippetAsync(query, document, cancellationToken);
                }
                catch (NotFoundException ex) when (ex.Snippet is not null)
                {
                    // The snippet locator throws (rather than returning null) when the snippet matches nothing;
                    // keep its detail and add the retry fact for the declaring file.
                    throw ex.WithFacts(RetryFacts(BuildFindReferencesNextCallForFile(symbolName, document.FilePath ?? filePath, decls)));
                }

                if (symbol == null)
                {
                    var positionalParameters = SyntaxTargetResolver.FindPositionalRecordParameters(root, n => n == symbolName);
                    throw new NotFoundException(
                        $"contextSnippet did not resolve to a symbol in '{filePath}'" +
                        (string.IsNullOrWhiteSpace(containingType) ? ". " : $" declared by '{containingType}'. ") +
                        $"This is NOT a confirmed zero-references result for '{symbolName}' - the lookup " +
                        "never ran. " + DescribeNameOnlyCandidates(decls.Cast<SyntaxNode>().Concat(positionalParameters).ToList(), symbolName) +
                        "Re-check the snippet against the current source, " +
                        "or omit contextSnippet if the symbolName is unambiguous in this file." +
                        DescribePositionalParameters(positionalParameters, symbolName), MissingTargetKinds.Symbol, missingTargetName: symbolName)
                    {
                        Facts = [.. RetryFacts(BuildFindReferencesNextCallForFile(symbolName, document.FilePath ?? filePath, decls)), new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, document.FilePath ?? filePath)],
                    };
                }

                ApplySelectors(query, [CandidateOf(symbol)], () => RetryRows(query, SyntaxTargetResolver.BuildDeclarationCandidates(declCandidates, declsSourceText, document.FilePath ?? filePath)), atSnippet: true);
            }
            else
            {
                var declarationNodes = declCandidates.Select(c => c.Node).Where(n => n is MemberDeclarationSyntax or ParameterSyntax).ToList();
                (symbol, selection) = SelectInFile(query, solution, model, declCandidates, declarationNodes, declsSourceText, document.FilePath ?? string.Empty, cancellationToken);

                if (symbol == null)
                {
                    var detail = MemberRefactoringNotFound.DeclarationDetail("symbol", symbolName, nameof(symbolName), MemberRefactoringNotFound.MemberNames(root), filePath);
                    throw new NotFoundException(
                        detail.Message +
                        " The lookup never ran, so this is not a zero-references result. Omitting filePath resolves symbolName by name across the solution.", MissingTargetKinds.Symbol, missingTargetName: symbolName) { Facts = detail.Facts };
                }
            }
        }
        else
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);

            // ResolveCandidatesWithSemanticAsync's semantic half already scans every project in the
            // solution regardless of which document's root/text is passed for the free syntax half,
            // so any parseable document works here -- there is no "current file" in the by-name path.
            var anyDoc = solution.Projects.SelectMany(p => p.Documents).FirstInOrder();
            var anyRoot = (await anyDoc.GetSyntaxRootAsync(cancellationToken))!;
            var anyText = await anyDoc.GetTextAsync(cancellationToken);
            var byNameCandidate = await ResolveCandidatesWithSemanticAsync(anyRoot, anyText, symbolName, includeSemantic: true, cancellationToken);
            var allMatches = WithOwnConstructors(byNameCandidate.SemanticMatches ?? []);
            if (!string.IsNullOrWhiteSpace(containingType))
            {
                allMatches = FilterByContainer(allMatches, symbolName, containingType, "references");
            }

            var named = allMatches;
            allMatches = ApplySelectors(query, named, () => RetryRows(query, BuildAmbiguousCandidates(named)));

            if (contextSnippet == null)
            {
                var (target, competing, notCounted, picked) = Narrow(query, solution, allMatches);
                if (competing.Count > 1)
                {
                    throw AmbiguousByName(symbolName, competing, notCounted);
                }

                symbol = target?.Symbol;
                selection = picked;
            }
            else
            {
                // The snippet scan stays member-only (snippet-based type resolution is a separate path).
                var memberMatches = allMatches.Where(c => c.Symbol is not INamedTypeSymbol).ToList();
                (symbol, selection) = await SelectBySnippetAsync(query, solution, memberMatches, cancellationToken);

                if (symbol == null)
                {
                    // The snippet was supplied specifically to disambiguate -> a miss must not
                    // silently fall through to "pick one anyway".
                    throw new NotFoundException(
                        $"contextSnippet did not resolve to a symbol for symbolName " +
                        $"'{symbolName}' in any of the {memberMatches.Count} candidate location(s) found " +
                        "across the solution. This is NOT a confirmed zero-references result - the lookup " +
                        "never ran. " + DescribeCandidateLocations(memberMatches) + DescribeTypeMatchHint(allMatches, symbolName) +
                        "Re-check the snippet against the current source for the " +
                        "specific candidate you meant, or supply filePath to pin resolution to one file.", MissingTargetKinds.Symbol, missingTargetName: symbolName)
                    {
                        Facts = [.. RetryFacts(BuildFindReferencesNextCall(symbolName, allMatches)), .. WithoutSnippetRetryFacts(query, solution, allMatches)],
                    };
                }
            }
        }

        return new UsageTarget(symbol, solution, null, false)
        {
            Selection = selection,
            ExplicitlySelected = IsExplicitlySelected(query, selection),
        };
    }

    private async Task<UsageTarget> ResolveImplementationsTargetAsync(UsageTargetQuery query, CancellationToken cancellationToken)
    {
        var (filePath, symbolName, contextSnippet, lineBefore, lineAfter, containingType, _) = query;
        // The solution is fetched per branch below: the filePath branch takes it from the resolved
        // document (one snapshot for lookup and analysis), the by-name branch reads it directly.
        Solution solution;
        ISymbol? symbol = null;
        SelectionFact? selection = null;
        // Non-null only when the filePath/contextSnippet-scoped lookup ran but definitively failed
        // to resolve (as opposed to "no filePath was supplied, use the by-name paths below") -> used
        // to build an actionable error if every fallback is exhausted, instead of silently returning
        // an empty list that reads identically to a confirmed zero-implementations result.
        string? scopedResolutionFailure = null;
        IReadOnlyList<IEngineHint> scopedResolutionFacts = [];
        // True when scopedResolutionFailure already carries ranked candidates (or the no-similar-name fact) for the pinned file,
        // so the solution-wide candidate text is not appended a second time.
        var scopedFailureNamesCandidates = false;

        // The MCP tool layer resolves an omitted `filepath` to FilePathWrapper's empty-string default
        // (via ResolveFromWire), not a C# null -> so checking `filePath != null` alone always took this
        // branch, even when no filepath was actually supplied, silently bypassing the by-name
        // fallback below. Treat blank the same as null.
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            // Original path: resolve from the declaring file.
            // Shared document lookup: case-insensitive exact path, then a unique bare name. A miss throws
            // NotFoundException / AmbiguousTargetException naming the closest real paths or the
            // candidates, like the callers lookup (this used to fall through to the by-type-name fallback
            // below and could silently answer for a different symbol than the file named).
            var document = (await _workspaceManager.GetDocumentAsync(_workspaceManager.ResolveFromWire(filePath), ReadSource.Committed, cancellationToken))
                .GetDocumentOrThrow();
            solution = document.Project.Solution;
            {
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                var model = await document.GetSemanticModelAsync(cancellationToken);
                if (root == null || model == null)
                {
                    scopedResolutionFailure = $"could not obtain a syntax tree/semantic model for '{filePath}'.";
                }
                else if (contextSnippet != null)
                {
                    try
                    {
                        symbol = await FindAtSnippetAsync(query, document, cancellationToken);
                    }
                    catch (NotFoundException ex) when (ex.Snippet is not null)
                    {
                        // The snippet locator throws (rather than returning null) when the snippet matches nothing;
                        // keep its detail and add the retry fact for the declaring file.
                        var snippetText = await document.GetTextAsync(cancellationToken);
                        var snippetDecls = SyntaxTargetResolver.ResolveCandidates(root, snippetText, symbolName, cancellationToken)
                            .Select(c => c.Node)
                            .OfType<MemberDeclarationSyntax>()
                            .ToList();
                        throw ex.WithFacts(RetryFacts(BuildFindReferencesNextCallForFile(symbolName, document.FilePath ?? filePath, snippetDecls)));
                    }
                    if (symbol == null)
                    {
                        // Same name-only lookup as the no-snippet branch below, used purely to
                        // enrich this message with "symbolName WAS found at line N" when possible ->
                        // does not change resolution/matching behavior, only what the error reports.
                        // Kind-complete (ResolveCandidates), so a type name declared in this file is
                        // reported too, matching the callers lookup's precheck.
                        var nameOnlyText = await document.GetTextAsync(cancellationToken);
                        var positionalParameters = SyntaxTargetResolver.FindPositionalRecordParameters(root, n => n == symbolName);
                        var nameOnlyCandidates = SyntaxTargetResolver.ResolveCandidates(root, nameOnlyText, symbolName, cancellationToken)
                            .Select(c => c.Node)
                            .OfType<MemberDeclarationSyntax>()
                            .Cast<SyntaxNode>()
                            .Concat(positionalParameters)
                            .ToList();
                        scopedResolutionFailure = $"contextSnippet did not resolve to a symbol in '{filePath}'" +
                            (string.IsNullOrWhiteSpace(containingType) ? ". " : $" declared by '{containingType}'. ") +
                            DescribeNameOnlyCandidates(nameOnlyCandidates, symbolName) +
                            DescribePositionalParameters(positionalParameters, symbolName);
                    }
                    else
                    {
                        var selectorText = await document.GetTextAsync(cancellationToken);
                        ApplySelectors(query, [CandidateOf(symbol)], () => RetryRows(query, SyntaxTargetResolver.BuildDeclarationCandidates(
                            SyntaxTargetResolver.ResolveCandidates(root, selectorText, symbolName, cancellationToken, includePositionalRecordProperties: true),
                            selectorText, document.FilePath ?? filePath)), atSnippet: true);
                    }
                }
                else
                {
                    // Kind-complete lookup (methods, properties, fields, constructors and every type
                    // kind) instead of a Method/Property/Field-only switch, which silently dropped a
                    // class/interface/record/struct/enum declared in this file.
                    var declsText = await document.GetTextAsync(cancellationToken);
                    var declCandidates = SyntaxTargetResolver.ResolveCandidates(root, declsText, symbolName, cancellationToken, includePositionalRecordProperties: true);
                    if (!string.IsNullOrWhiteSpace(containingType))
                    {
                        var unfilteredDeclCandidates = declCandidates;
                        declCandidates = SyntaxTargetResolver.FilterByContainingTypeStrict(declCandidates, containingType);
                        if (declCandidates.Count == 0 && unfilteredDeclCandidates.Count > 0)
                        {
                            var declaringTypes = string.Join(", ", unfilteredDeclCandidates.Select(c => c.ContainingTypeName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct());
                            throw new NotFoundException(
                                $"'{symbolName}' is declared in {declaringTypes} in '{filePath}', not in '{containingType}'. " +
                                "The lookup never ran, so this is not a zero-implementations result.", MissingTargetKinds.Symbol, missingTargetName: symbolName,
                                candidates: SyntaxTargetResolver.BuildDeclarationCandidates(unfilteredDeclCandidates, declsText, document.FilePath ?? filePath));
                        }
                    }
                    var decls = declCandidates
                        .Select(c => c.Node)
                        .Where(n => n is MemberDeclarationSyntax or ParameterSyntax)
                        .ToList();

                    // Several distinct symbols are thrown directly (no try/catch wraps this block), so the
                    // caller gets AmbiguousTargetException rather than a scopedResolutionFailure NotFound.
                    (symbol, selection) = SelectInFile(query, solution, model, declCandidates, decls, declsText, document.FilePath ?? string.Empty, cancellationToken);

                    if (symbol == null)
                    {
                        var detail = MemberRefactoringNotFound.DeclarationDetail("symbol", symbolName, nameof(symbolName), MemberRefactoringNotFound.MemberNames(root), filePath);
                        scopedResolutionFailure = detail.Message;
                        scopedResolutionFacts = detail.Facts;
                        scopedFailureNamesCandidates = true;
                    }
                }
            }
        }
        else
        {
            solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);

            // Defect-3 fix: no filePath -> resolve by name across the solution.
            // ResolveCandidatesWithSemanticAsync's semantic half already scans every project in the
            // solution regardless of which document's root/text is passed for the free syntax half,
            // so any parseable document works here -- there is no "current file" in the by-name path.
            var anyDoc = solution.Projects.SelectMany(p => p.Documents).FirstInOrder();
            var anyRoot = (await anyDoc.GetSyntaxRootAsync(cancellationToken))!;
            var anyText = await anyDoc.GetTextAsync(cancellationToken);
            var byNameCandidate = await ResolveCandidatesWithSemanticAsync(anyRoot, anyText, symbolName, includeSemantic: true, cancellationToken);
            var allMatches = WithOwnConstructors(byNameCandidate.SemanticMatches ?? []);
            if (!string.IsNullOrWhiteSpace(containingType))
            {
                allMatches = FilterByContainer(allMatches, symbolName, containingType, "implementations");
            }

            var named = allMatches;
            allMatches = ApplySelectors(query, named, () => RetryRows(query, BuildAmbiguousCandidates(named)));

            if (contextSnippet == null)
            {
                var (target, competing, notCounted, picked) = Narrow(query, solution, allMatches);
                if (competing.Count > 1)
                {
                    throw AmbiguousByName(symbolName, competing, notCounted);
                }

                symbol = target?.Symbol;
                selection = picked;
            }
            else
            {
                // The snippet scan stays member-only.
                var memberMatches = allMatches.Where(c => c.Symbol is not INamedTypeSymbol).ToList();
                (symbol, selection) = await SelectBySnippetAsync(query, solution, memberMatches, cancellationToken);

                if (symbol == null)
                {
                    // The snippet was supplied specifically to disambiguate -> a miss must not
                    // silently fall through to "pick one anyway".
                    throw new NotFoundException(
                        $"contextSnippet did not resolve to a symbol for symbolName " +
                        $"'{symbolName}' in any of the {memberMatches.Count} candidate location(s) found " +
                        "across the solution. This is NOT a confirmed zero-implementations result - the " +
                        "lookup never ran. " + DescribeCandidateLocations(memberMatches) + DescribeTypeMatchHint(allMatches, symbolName) +
                        "Re-check the snippet against the current source for the " +
                        "specific candidate you meant, or supply filePath to pin resolution to one file.", MissingTargetKinds.Symbol, missingTargetName: symbolName)
                    {
                        Facts = [.. RetryFacts(BuildFindReferencesNextCall(symbolName, allMatches)), .. WithoutSnippetRetryFacts(query, solution, allMatches)],
                    };
                }
            }
        }

        return new UsageTarget(symbol, solution, scopedResolutionFailure, scopedFailureNamesCandidates)
        {
            Selection = selection,
            Facts = scopedResolutionFacts,
            ExplicitlySelected = IsExplicitlySelected(query, selection),
        };
    }

    /// <summary>Same as the candidates overload for a file-pinned miss: the first declaration of symbolName in that file.</summary>
    private static RetryTargetHint? BuildFindReferencesNextCallForFile(string symbolName, string filePath, IReadOnlyList<MemberDeclarationSyntax> declarations)
    {
        var decl = declarations.FirstInOrderOrDefault();
        if (decl?.SyntaxTree == null)
        {
            return null;
        }

        var token = decl.DescendantTokens().FirstInOrderOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == symbolName);
        if (token == default)
        {
            token = decl.GetFirstToken();
        }

        var lines = decl.SyntaxTree.GetText().Lines;
        var index = token.GetLocation().GetLineSpan().StartLinePosition.Line;
        var snippet = lines[index].ToString().Trim();
        var isType = decl is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax;
        string? lineBefore = null;
        if (!isType && index > 0 && lines.Count(l => l.ToString().Trim() == snippet) > 1)
        {
            lineBefore = lines[index - 1].ToString().Trim();
        }

        return SymbolNavigationEngine.RetryForDeclaration(symbolName, filePath, isType ? null : snippet, lineBefore);
    }

    // The retry fact as a fact list: empty when the declaration site was not found.
    private static IEnumerable<IEngineHint> RetryFacts(RetryTargetHint? retry) => retry is null ? [] : [retry];

    /// <summary>
    /// Solution-wide semantic companion to ResolveCandidates' syntax-only list. Opt-in only: callers
    /// that don't need cross-file ISymbol resolution should call ResolveCandidates directly rather
    /// than pay compilation cost for a Compilation they won't use.
    ///
    /// Use this when you need an actual ISymbol per match -- e.g. to hand to
    /// SymbolFinder.FindReferencesAsync/FindImplementationsAsync, or to resolve a name with no
    /// filePath pinned down (see FindCallersWithTargetAsync/FindImplementationsWithTargetAsync) -- then run
    /// Narrow over SemanticMatches to reach one target or an ambiguity. SemanticSymbolCandidate is deliberately lean (Symbol,
    /// ContainingAssembly, FilePath, IsFromSource); it does not flatten display-ready fields like
    /// Signature/DocCommentId/ContainingNamespace onto every match. For that -- a report of EVERY
    /// match's metadata at once, e.g. a "did you mean" hint or a solution-wide discovery listing --
    /// use LocateSymbolAsync instead; that is a different consumer shape than this method solves.
    /// </summary>
    public async Task<SymbolMatchSet> ResolveCandidatesWithSemanticAsync(SyntaxNode root, SourceText sourceText, string name, bool includeSemantic, CancellationToken cancellationToken = default)
    {
        var syntaxMatches = SyntaxTargetResolver.ResolveCandidates(root, sourceText, name, cancellationToken);
        if (!includeSemantic)
        {
            return new SymbolMatchSet(name, syntaxMatches, null);
        }

        var semanticMatches = new List<SemanticSymbolCandidate>();
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        foreach (var project in solution.Projects)
        {
            Compilation? compilation = null;
            try
            {
                compilation = await project.GetCompilationAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "ResolveCandidatesWithSemanticAsync: could not compile project '{Project}'", project.Name);
            }

            if (compilation == null)
            {
                continue;
            }

            var declared = compilation.GetSymbolsWithName(name, cancellationToken: cancellationToken);
            foreach (var symbol in SyntaxTargetResolver.WithPositionalRecordProperties(compilation, declared, n => n == name, SymbolFilter.TypeAndMember, cancellationToken))
            {
                var loc = symbol.Locations.FirstOrDefault(l => l.IsInSource);
                semanticMatches.Add(new SemanticSymbolCandidate(symbol, project.AssemblyName, loc?.SourceTree?.FilePath, loc != null));
            }
        }

        return new SymbolMatchSet(name, syntaxMatches, semanticMatches);
    }

    /// <summary>
    /// Returns "'X' is a type ..." when the by-name semantic search found a type that the member-only
    /// contextSnippet scan could not use, so a not-found message says why instead of implying the name
    /// does not exist. Empty when no type matched.
    /// </summary>
    private static string DescribeTypeMatchHint(IReadOnlyList<SemanticSymbolCandidate> matches, string symbolName)
    {
        var typeMatch = matches.FirstInOrderOrDefault(c => c.Symbol is INamedTypeSymbol);
        if (typeMatch == null)
        {
            return string.Empty;
        }

        var site = ResolveDeclarationSite(typeMatch);
        return $"'{symbolName}' is a type ({SymbolNavigationEngine.DescribeKind(typeMatch.Symbol)} at {site.File}:{site.Line}); a type is resolved " +
            "by name or by the filePath of its declaration, not by contextSnippet. ";
    }

    // The same call without the snippet, offered only when the by-name rules then select exactly one type.
    private static IEnumerable<IEngineHint> WithoutSnippetRetryFacts(UsageTargetQuery query, Solution solution, IReadOnlyList<SemanticSymbolCandidate> matches)
        => Narrow(query, solution, matches).Target?.Symbol is INamedTypeSymbol
            ? [new RetryInputsHint(new Dictionary<string, string>(), ["contextSnippet", "lineBefore", "lineAfter"])]
            : [];

    /// <summary>
    /// Structured form of the candidate hint used in ambiguity errors: up to 10 listed candidates
    /// (Counted=true), then up to 10 narrowed-away candidates (Counted=false). Fields come from the same
    /// data DescribeCandidateLocations renders. <c>Selections</c> are verified against both lists together.
    /// </summary>
    public static IReadOnlyList<AmbiguousCandidate> BuildAmbiguousCandidates(
        List<SemanticSymbolCandidate> candidates,
        IReadOnlyList<SemanticSymbolCandidate>? excluded = null)
    {
        const int maxCounted = 10;
        const int maxExcluded = 10;

        static AmbiguousCandidate Describe(SemanticSymbolCandidate c, bool counted)
        {
            var site = ResolveDeclarationSite(c);
            var signature = c.Symbol is IMethodSymbol m
                ? m.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)
                : c.Symbol.Name;
            var containingType = c.Symbol.ContainingType?.Name;
            var isTopLevel = c.Symbol is INamedTypeSymbol { ContainingType: null };
            var kind = !counted && c.Symbol.ContainingType?.TypeKind == TypeKind.Interface
                ? "interface member"
                : DescribeKind(c.Symbol);
            return new AmbiguousCandidate(
                site.File, site.Line, kind, signature, containingType, site.Snippet,
                site.IsUnique ? null : site.LineBefore, counted)
            {
                Symbol = c.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                IsTopLevel = isTopLevel,
                ContainingNamespace = isTopLevel ? NamespaceOfTopLevelType(c.Symbol) : null,
            };
        }

        var shown = candidates.OrderBy(c => RankCandidate(c.Symbol)).Take(maxCounted)
            .Select(c => (Candidate: c, Counted: true))
            .Concat((excluded ?? []).Take(maxExcluded).Select(c => (Candidate: c, Counted: false)))
            .ToList();
        var selections = BuildUsageSelections(
            shown.Select(s => s.Candidate).ToList(),
            candidates.Concat(excluded ?? []).ToList());
        return shown.Select((s, i) => Describe(s.Candidate, s.Counted) with { Selections = selections[i] }).ToList();
    }

    // The usage rules a by-name retry applies: the containing chain, a method signature, and a contextSnippet scanned
    // document by document over the member candidates (types are not found by snippet there).
    private static IReadOnlyList<IReadOnlyList<RoslynSentinel.Common.Resolution.CandidateSelection>> BuildUsageSelections(
        IReadOnlyList<SemanticSymbolCandidate> shown, IReadOnlyList<SemanticSymbolCandidate> all)
    {
        static Location? SourceLocation(ISymbol symbol) => symbol.Locations.FirstInOrderOrDefault(l => l.IsInSource);

        // One entry per declaration: a project built for several frameworks lists the same one several times.
        static string Key(ISymbol symbol) => SourceLocation(symbol) is { } location
            ? $"{location.SourceTree!.FilePath}|{location.SourceSpan.Start}"
            : symbol.ToDisplayString();

        static BaseMethodDeclarationSyntax? MethodDeclaration(ISymbol symbol)
            => symbol is IMethodSymbol ? symbol.DeclaringSyntaxReferences.FirstInOrderOrDefault()?.GetSyntax() as BaseMethodDeclarationSyntax : null;

        static string? FullContainer(ISymbol symbol)
        {
            var chain = new List<string>();
            for (var container = symbol.ContainingSymbol; container is not null; container = container.ContainingSymbol)
            {
                if (container is INamedTypeSymbol or INamespaceSymbol { IsGlobalNamespace: false })
                {
                    chain.Add(container.Name);
                }
            }

            chain.Reverse();
            return chain.Count == 0 ? null : string.Join(".", chain);
        }

        var universe = all.Select(c => c.Symbol).DistinctBy(Key).ToList();
        var everything = universe.Select(Key).ToList();

        List<ISymbol> SnippetOwners(string snippet, IReadOnlyList<ISymbol> among)
        {
            var owners = new List<ISymbol>();
            var members = among.Where(s => s is not INamedTypeSymbol && SourceLocation(s) is not null);
            foreach (var file in members.GroupBy(s => SourceLocation(s)!.SourceTree!))
            {
                var matches = SnippetLookup.Resolve(file.Key.GetText(), snippet).Matches;
                if (matches.Count == 0)
                {
                    continue;
                }

                var inside = file.Where(s => matches.Any(m => SourceLocation(s)!.SourceSpan.Start >= m.Start
                    && SourceLocation(s)!.SourceSpan.Start < m.Start + m.Length)).ToList();

                // Several matches, or a match that declares none of them, could answer the retry with something else.
                if (matches.Count > 1 || inside is not [var onlyInside])
                {
                    return [];
                }

                owners.Add(onlyInside);
            }

            return owners;
        }

        IReadOnlyList<string> Narrow(RoslynSentinel.Common.Resolution.CandidateSelection selection)
        {
            IReadOnlyList<ISymbol> left = universe;
            if (selection.ContainerName is { } container)
            {
                left = left.Where(s => SyntaxTargetResolver.ContainerMatches(s, container)).ToList();
            }

            if (selection.Name is { } entry)
            {
                left = SignatureEntries.SelectBySignature(left, entry, MethodDeclaration, s => s as IMethodSymbol);
            }

            if (selection.ContextSnippet is { } snippet)
            {
                left = SnippetOwners(snippet, left);
            }

            return left.Select(Key).ToList();
        }

        RoslynSentinel.Common.Resolution.CandidateSelection FullValues(string key)
        {
            var symbol = universe[everything.IndexOf(key)];
            var isOverload = MethodDeclaration(symbol) is not null
                && universe.Any(other => Key(other) != key && other is IMethodSymbol && FullContainer(other) == FullContainer(symbol));

            string? snippet = null;
            if (symbol is not INamedTypeSymbol && SourceLocation(symbol) is { } location)
            {
                var text = location.SourceTree!.GetText();
                var line = text.Lines.GetLineFromPosition(location.SourceSpan.Start).LineNumber;
                snippet = CandidateSelectionBuilder.WidenedSnippet(
                    text,
                    CandidateSelectionBuilder.TrimmedLine(text, line),
                    s => SnippetOwners(s, universe) is [var only] && Key(only) == key);
            }

            return new RoslynSentinel.Common.Resolution.CandidateSelection
            {
                Name = isOverload ? SignatureEntries.SignatureEntryOf(MethodDeclaration(symbol)!) : null,
                ContainerName = FullContainer(symbol),
                ContextSnippet = snippet,
            };
        }

        var shownKeys = shown.Select(c => Key(c.Symbol)).ToList();
        var built = CandidateSelectionBuilder.Build(shownKeys, FullValues, Narrow);

        // A top-level type has no selector value, and the builder tries no empty subset: when the bare name alone resolves
        // to it (a type wins over its own constructors), the retry is the name with no selector.
        var typeKeys = universe.OfType<INamedTypeSymbol>().Select(DeclarationKey).ToHashSet();
        var byBareName = universe.Where(s => !IsOwnConstructor(s, typeKeys)).Select(Key).ToList();
        return built
            .Select((selections, i) => selections.Count == 0 && byBareName is [var only] && shownKeys[i] == only
                ? [new RoslynSentinel.Common.Resolution.CandidateSelection()]
                : selections)
            .ToList();
    }

    internal static (string File, int Line, string Snippet, string LineBefore, bool IsUnique) ResolveDeclarationSite(SemanticSymbolCandidate c)
    {
        var loc = c.Symbol.Locations.FirstOrDefault(l => l.IsInSource);
        var file = loc?.SourceTree?.FilePath ?? c.FilePath ?? "?";
        if (loc?.SourceTree == null)
        {
            return (file, -1, string.Empty, string.Empty, true);
        }

        var index = loc.GetLineSpan().StartLinePosition.Line;
        var lines = loc.SourceTree.GetText().Lines;
        if (index >= lines.Count)
        {
            return (file, index + 1, string.Empty, string.Empty, true);
        }

        var snippet = lines[index].ToString().Trim();
        var lineBefore = index > 0 ? lines[index - 1].ToString().Trim() : string.Empty;
        var isUnique = lines.Where(l => l.ToString().Trim() == snippet).Count() == 1;
        return (file, index + 1, snippet, lineBefore, isUnique);
    }

    // One key per declared symbol: the definition part of a partial member, original definition, identified by its first
    // source declaration, so one declaration seen through several compilations is one candidate.
    private static string DeclarationKey(ISymbol symbol)
    {
        var declared = (symbol switch
        {
            IMethodSymbol method => method.PartialDefinitionPart ?? method,
            IPropertySymbol property => property.PartialDefinitionPart ?? property,
            _ => symbol,
        }).OriginalDefinition;
        return declared.Locations.FirstOrDefault(l => l.IsInSource) is { } location
            ? $"{location.SourceTree!.FilePath}|{location.SourceSpan.Start}"
            : declared.ToDisplayString();
    }

    private static bool IsOwnConstructor(ISymbol symbol, HashSet<string> typeKeys)
        => symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } ctor
            && typeKeys.Contains(DeclarationKey(ctor.ContainingType));

    private static bool IsInTestProject(Solution solution, ISymbol symbol)
    {
        var documents = symbol.Locations.Where(l => l.IsInSource).Select(l => solution.GetDocument(l.SourceTree)).OfType<Document>().ToList();
        return documents.Count > 0 && documents.All(d => TestProjectCheck.IsTestProject(d.Project));
    }

    // The one root of the override/implementation family a member belongs to: the top of its override chain, or the single
    // interface member that top implements. Null for anything else, for several interface roots, and for a root declared
    // outside the solution (two unrelated ToString overrides are not one target).
    private static ISymbol? FamilyRoot(ISymbol symbol)
    {
        if (symbol is not (IMethodSymbol or IPropertySymbol or IEventSymbol))
        {
            return null;
        }

        static ISymbol? Overridden(ISymbol member) => member switch
        {
            IMethodSymbol method => method.OverriddenMethod,
            IPropertySymbol property => property.OverriddenProperty,
            IEventSymbol evt => evt.OverriddenEvent,
            _ => null,
        };

        var current = symbol.OriginalDefinition;
        while (Overridden(current) is { } baseMember)
        {
            current = baseMember.OriginalDefinition;
        }

        IEnumerable<ISymbol> implemented = current switch
        {
            IMethodSymbol method => method.ExplicitInterfaceImplementations,
            IPropertySymbol property => property.ExplicitInterfaceImplementations,
            IEventSymbol evt => evt.ExplicitInterfaceImplementations,
            _ => Enumerable.Empty<ISymbol>(),
        };

        if (current.ContainingType is { TypeKind: not TypeKind.Interface } type)
        {
            var key = DeclarationKey(current);
            implemented = implemented.Concat(type.AllInterfaces
                .SelectMany(i => i.GetMembers())
                .Where(member => type.FindImplementationForInterfaceMember(member) is { } implementation && DeclarationKey(implementation) == key));
        }

        var roots = implemented.Select(m => m.OriginalDefinition).DistinctBy(DeclarationKey).ToList();
        var root = roots.Count switch
        {
            0 => current,
            1 => roots[0],
            _ => null,
        };
        return root is not null && root.Locations.Any(l => l.IsInSource) ? root : null;
    }

    private static SemanticSymbolCandidate CandidateOf(ISymbol symbol)
    {
        var location = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        return new SemanticSymbolCandidate(symbol, symbol.ContainingAssembly?.Name ?? string.Empty, location?.SourceTree?.FilePath, location != null);
    }

    // Applies the usage-search rules to a candidate set, in order: one candidate per declaration, test projects (includeTests),
    // a type over its own constructors, the override/implementation family, implementation eligibility. Target is set when one
    // candidate is left; otherwise Competing holds the candidates an ambiguity lists (NotCounted: those a rule removed).
    private static (SemanticSymbolCandidate? Target, List<SemanticSymbolCandidate> Competing, List<SemanticSymbolCandidate> NotCounted, SelectionFact? Selection) Narrow(
        UsageTargetQuery query, Solution solution, IReadOnlyList<SemanticSymbolCandidate> matches)
    {
        var candidates = matches.DistinctBy(c => DeclarationKey(c.Symbol)).ToList();
        var excluded = new List<ExcludedCandidate>();
        List<SemanticSymbolCandidate> alternatives = [];
        string? rule = null;

        if (!query.IncludeTests)
        {
            var production = candidates.Where(c => !IsInTestProject(solution, c.Symbol)).ToList();
            if (production.Count > 0 && production.Count < candidates.Count)
            {
                alternatives = candidates.Except(production).ToList();
                excluded.AddRange(alternatives.Select(c => new ExcludedCandidate(c.Symbol.ToDisplayString(), SelectionRules.IncludeTests)));
                rule = SelectionRules.IncludeTests;
                candidates = production;
            }
        }

        var typeKeys = candidates.Where(c => c.Symbol is INamedTypeSymbol).Select(c => DeclarationKey(c.Symbol)).ToHashSet();
        var ownConstructors = candidates.Where(c => IsOwnConstructor(c.Symbol, typeKeys)).ToList();
        if (ownConstructors.Count > 0)
        {
            candidates = candidates.Except(ownConstructors).ToList();
            alternatives = ownConstructors;
            rule = SelectionRules.TypeOverOwnConstructor;
        }

        var familyApplies = query.Purpose == UsageTargetPurpose.Callers || query.FamilyIsOneTarget;
        if (familyApplies && candidates.Count > 1)
        {
            var roots = candidates.Select(c => FamilyRoot(c.Symbol)).ToList();
            if (roots.All(r => r is not null) && roots.Select(r => DeclarationKey(r!)).Distinct().Count() == 1 && roots is [var firstRoot, ..])
            {
                var rootKey = DeclarationKey(firstRoot!);
                alternatives = candidates.Where(c => DeclarationKey(c.Symbol) != rootKey).ToList();
                rule = SelectionRules.Family;
                candidates = [CandidateOf(firstRoot!)];
            }
        }

        List<SemanticSymbolCandidate> notCounted = [];
        if (query.Purpose == UsageTargetPurpose.Implementations)
        {
            var members = candidates.Where(c => c.Symbol is not INamedTypeSymbol).ToList();
            var eligible = members.Count > 0 ? EligibleForImplementations(members) : members;
            notCounted = members.Except(eligible).ToList();
            candidates = candidates.Except(notCounted).ToList();
        }

        if (candidates is not [var chosen])
        {
            return (null, candidates, notCounted, null);
        }

        if (rule is null || alternatives.Count == 0)
        {
            return (chosen, [], [], null);
        }

        var others = BuildAmbiguousCandidates(alternatives, [chosen]).Take(Math.Min(alternatives.Count, 10)).ToList();
        var trace = ResolutionTrace.Create(
            string.IsNullOrWhiteSpace(query.FilePath) ? "byName" : "file",
            $"name={query.SymbolName} signature={query.SignatureEntry} symbolKind={query.SymbolKind} containerName={query.ContainingType} snippet={query.ContextSnippet != null} includeTests={query.IncludeTests} purpose={query.Purpose}",
            matches.Count,
            ResolutionOutcomes.Resolved,
            rule,
            excluded,
            resolver: nameof(UsageTargetResolver));
        return (chosen, [], [], new SelectionFact(chosen.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat), rule, others, trace));
    }

    private static bool IsExplicitlySelected(UsageTargetQuery query, SelectionFact? selection)
        => (!string.IsNullOrWhiteSpace(query.ContainingType) || query.ContextSnippet != null) && selection?.Rule != SelectionRules.Family;

    // The symbols the declarations in one file declare for symbolName, each with the declaration it came from.
    private static List<(SyntaxNode Node, SemanticSymbolCandidate Candidate)> DeclaredCandidates(
        SemanticModel model, IReadOnlyList<SyntaxNode> declarations, string symbolName, CancellationToken cancellationToken)
    {
        var result = new List<(SyntaxNode Node, SemanticSymbolCandidate Candidate)>();
        foreach (var declaration in declarations)
        {
            IEnumerable<ISymbol?> symbols = declaration switch
            {
                ParameterSyntax parameter => new[] { SyntaxTargetResolver.PositionalRecordProperty(model, parameter, cancellationToken) },
                BaseFieldDeclarationSyntax field => field.Declaration.Variables
                    .Where(v => v.Identifier.ValueText == symbolName)
                    .Select(v => model.GetDeclaredSymbol(v, cancellationToken)),
                _ => new[] { model.GetDeclaredSymbol(declaration, cancellationToken) },
            };
            result.AddRange(symbols.OfType<ISymbol>().Select(s => (declaration, CandidateOf(s))));
        }

        return result;
    }

    // Narrows the declarations found in the named file; several distinct symbols are refused with their declaration rows.
    private static (ISymbol? Symbol, SelectionFact? Selection) SelectInFile(
        UsageTargetQuery query, Solution solution, SemanticModel model, List<SyntaxNodeCandidate> declCandidates,
        IReadOnlyList<SyntaxNode> declarations, SourceText sourceText, string documentPath, CancellationToken cancellationToken)
    {
        var declared = DeclaredCandidates(model, declarations, query.SymbolName, cancellationToken);
        var selected = ApplySelectors(query, declared.Select(d => d.Candidate).ToList(), () => RetryRows(query, SyntaxTargetResolver.BuildDeclarationCandidates(
            declCandidates.Where(c => declared.Any(d => ReferenceEquals(d.Node, c.Node))).ToList(), sourceText, documentPath)));
        var (target, competing, _, selection) = Narrow(query, solution, selected);
        if (competing.Count > 1)
        {
            var competingNodes = competing
                .Select(c => DeclarationKey(c.Symbol))
                .SelectMany(key => declared.Where(d => DeclarationKey(d.Candidate.Symbol) == key).Take(1))
                .Select(d => d.Node)
                .ToList();
            var ambiguousCandidates = declCandidates.Where(c => competingNodes.Any(n => ReferenceEquals(n, c.Node))).ToList();
            throw new AmbiguousTargetException(SyntaxTargetResolver.BuildHintForCandidates(ambiguousCandidates, [], "ambiguous"), SyntaxTargetResolver.BuildDeclarationCandidates(ambiguousCandidates, sourceText, documentPath));
        }

        return (target?.Symbol, selection);
    }

    // The signature and symbolKind selectors. A signature matches only a written method or constructor declaration, so
    // neither a type nor a primary constructor passes it; a static constructor is never selected. The signature is applied to
    // the whole list: matches as written win over matches that differ in nullable annotations alone.
    private static List<T> PassingSelectors<T>(UsageTargetQuery query, IReadOnlyList<T> items, Func<T, ISymbol> symbolOf)
    {
        var signed = query.SignatureEntry is { } entry
            ? SignatureEntries.SelectBySignature(
                items,
                entry,
                item => symbolOf(item) is IMethodSymbol { MethodKind: not MethodKind.StaticConstructor } method
                    ? method.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<BaseMethodDeclarationSyntax>().FirstInOrderOrDefault()
                    : null,
                item => symbolOf(item) as IMethodSymbol)
            : items;

        return signed
            .Where(item => query.SymbolKind switch
            {
                SymbolKindFilter.type => symbolOf(item) is INamedTypeSymbol,
                SymbolKindFilter.method => symbolOf(item) is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation or MethodKind.Constructor },
                SymbolKindFilter.property => symbolOf(item) is IPropertySymbol,
                SymbolKindFilter.field => symbolOf(item) is IFieldSymbol,
                SymbolKindFilter.@event => symbolOf(item) is IEventSymbol,
                _ => true,
            })
            .ToList();
    }

    // Keeps the matches the selectors accept; nothing left of a non-empty set is a miss that carries the rows the name does match.
    private static List<SemanticSymbolCandidate> ApplySelectors(
        UsageTargetQuery query, IReadOnlyList<SemanticSymbolCandidate> matches, Func<IReadOnlyList<AmbiguousCandidate>> rows, bool atSnippet = false)
    {
        var kept = PassingSelectors(query, matches, c => c.Symbol);
        if (kept.Count > 0 || matches.Count == 0)
        {
            return kept;
        }

        var criteria = new List<string>();
        if (query.SignatureEntry is { } entry)
        {
            criteria.Add($"signature '{entry}'");
        }

        if (query.SymbolKind != SymbolKindFilter.any)
        {
            criteria.Add($"symbolKind '{query.SymbolKind}'");
        }

        var implementationsSearch = query.Purpose == UsageTargetPurpose.Implementations;
        var scope = (string.IsNullOrWhiteSpace(query.FilePath) ? "by name across the solution" : $"in '{query.FilePath}'") +
            (string.IsNullOrWhiteSpace(query.ContainingType) ? string.Empty : $" declared by '{query.ContainingType}'") +
            (atSnippet ? " at the supplied contextSnippet" : string.Empty);
        var hasPrimaryConstructor = matches.Any(c => c.Symbol is INamedTypeSymbol type
            && type.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax { ParameterList: not null }));
        // NOTE: the primary-constructor cause is message text only; add a typed field to the not-found detail when a caller needs it.
        var primaryConstructorFact = hasPrimaryConstructor && (query.SignatureEntry != null || query.SymbolKind == SymbolKindFilter.method)
            ? " A primary constructor cannot be selected by signature or symbolKind; the name alone resolves to the type."
            : string.Empty;
        throw new NotFoundException(
            $"no declaration of '{query.SymbolName}' found {scope} has {string.Join(" and ", criteria)}." + primaryConstructorFact +
            $" The lookup never ran, so this is not a zero-{(implementationsSearch ? "implementations" : "references")} result. Each candidate's call selects it.",
            MissingTargetKinds.Symbol, missingTargetName: query.SymbolName, candidates: rows());
    }

    // A retry must not repeat a signature that matched nothing: a row that needs no signature names the bare identifier.
    private static IReadOnlyList<AmbiguousCandidate> RetryRows(UsageTargetQuery query, IReadOnlyList<AmbiguousCandidate> rows)
        => query.SignatureEntry is null
            ? rows
            : rows.Select(r => r with { Selections = r.Selections?.Select(s => s with { Name = s.Name ?? query.SymbolName }).ToList() }).ToList();

    // The by-name matches plus the written constructors of each matched type, which a symbol-name lookup does not return.
    private static List<SemanticSymbolCandidate> WithOwnConstructors(IReadOnlyList<SemanticSymbolCandidate> matches)
    {
        var constructors = matches
            .Select(m => m.Symbol)
            .OfType<INamedTypeSymbol>()
            .SelectMany(t => t.Constructors)
            .Where(c => c.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is ConstructorDeclarationSyntax))
            .Select(c => CandidateOf(c));
        return matches.Concat(constructors).ToList();
    }

    // Keeps the matches whose containing chain matches containingType; none left of several is a NotFound naming where they are.
    private static List<SemanticSymbolCandidate> FilterByContainer(
        List<SemanticSymbolCandidate> matches, string symbolName, string containingType, string resultNoun)
    {
        var filtered = matches.Where(c => SyntaxTargetResolver.ContainerMatches(c.Symbol, containingType)).ToList();
        if (filtered.Count > 0 || matches.Count == 0)
        {
            return filtered;
        }

        var declaringTypes = string.Join(", ", matches
            .Select(c => c.Symbol.ContainingType?.Name ?? (c.Symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : "the global namespace"))
            .Distinct());
        throw new NotFoundException(
            $"symbolName '{symbolName}' is declared in {declaringTypes} (by-name lookup, no filePath), not in '{containingType}'. " +
            $"The lookup never ran, so this is not a zero-{resultNoun} result.", MissingTargetKinds.Symbol, missingTargetName: symbolName,
            candidates: BuildAmbiguousCandidates(matches));
    }

    private static AmbiguousTargetException AmbiguousByName(
        string symbolName, List<SemanticSymbolCandidate> competing, List<SemanticSymbolCandidate> notCounted)
    {
        var typeCount = competing.Count(c => c.Symbol is INamedTypeSymbol);
        var message = typeCount > 0
            ? $"symbolName '{symbolName}' is ambiguous - it matches {typeCount} type(s) and " +
                $"{competing.Count - typeCount} unrelated member(s) across the solution. This is NOT a confirmed " +
                "result for any single symbol - resolution stopped before the lookup ran. " +
                DescribeCandidateLocations(competing, notCounted) +
                "Supply filePath (plus contextSnippet when the target is a member) to pin resolution to the one you mean."
            : $"symbolName '{symbolName}' is ambiguous - {competing.Count} candidates " +
                "found across the solution and no contextSnippet was supplied to disambiguate. " +
                "This is NOT a confirmed result for any single symbol - resolution stopped before " +
                "the lookup ran. " + DescribeCandidateLocations(competing, notCounted) +
                "Supply contextSnippet (a verbatim substring near the intended declaration) or " +
                "filePath to pin resolution to the one you mean.";
        return new AmbiguousTargetException(message, BuildAmbiguousCandidates(competing, notCounted));
    }

    // The snippet lookup, except that a snippet matching several declarations is narrowed by the signature and symbolKind
    // selectors before it is refused: the one selected declaration whose name a match covers is the target.
    private static async Task<ISymbol?> FindAtSnippetAsync(UsageTargetQuery query, Document document, CancellationToken cancellationToken)
    {
        try
        {
            return await SnippetSymbolLocator.FindSymbolAtSnippetAsync(document, query.ContextSnippet!, query.SymbolName, query.LineBefore, query.LineAfter, cancellationToken, query.ContainingType);
        }
        catch (AmbiguousTargetException) when (query.SignatureEntry != null || query.SymbolKind != SymbolKindFilter.any)
        {
            var root = await document.GetSyntaxRootAsync(cancellationToken);
            var model = await document.GetSemanticModelAsync(cancellationToken);
            var text = await document.GetTextAsync(cancellationToken);
            if (root == null || model == null)
            {
                throw;
            }

            var declarations = SyntaxTargetResolver.ResolveCandidates(root, text, query.SymbolName, cancellationToken, includePositionalRecordProperties: true);
            if (!string.IsNullOrWhiteSpace(query.ContainingType))
            {
                declarations = SyntaxTargetResolver.FilterByContainingTypeStrict(declarations, query.ContainingType);
            }

            var matches = SnippetLookup.Resolve(text, query.ContextSnippet!, query.LineBefore, query.LineAfter).Matches;
            var selected = DeclaredCandidates(model, declarations.Select(c => c.Node).ToList(), query.SymbolName, cancellationToken)
                .Select(d => d.Candidate.Symbol)
                .Where(symbol => symbol.Locations.Any(location => location.SourceTree == root.SyntaxTree
                    && matches.Any(match => location.SourceSpan.Start >= match.Start && location.SourceSpan.Start < match.Start + match.Length)))
                .ToList();
            selected = PassingSelectors(query, selected, symbol => symbol)
                .DistinctBy(DeclarationKey)
                .Take(2)
                .ToList();
            if (selected is [var onlySelected])
            {
                return onlySelected;
            }

            throw;
        }
    }

    // Resolves the snippet in every document that declares a member candidate: several distinct symbols, or a symbol in one
    // document and an ambiguity in another, are refused. A null symbol means the snippet matched nothing anywhere.
    private static async Task<(ISymbol? Symbol, SelectionFact? Selection)> SelectBySnippetAsync(
        UsageTargetQuery query, Solution solution, IReadOnlyList<SemanticSymbolCandidate> memberMatches, CancellationToken cancellationToken)
    {
        var resolved = new List<SemanticSymbolCandidate>();
        AmbiguousTargetException? firstAmbiguous = null;
        foreach (var path in memberMatches.Select(c => c.FilePath).OfType<string>().Distinct())
        {
            var document = DocumentLookup.FindDocumentOrNull(solution, path);
            if (document == null)
            {
                continue;
            }

            try
            {
                var found = await FindAtSnippetAsync(query, document, cancellationToken);
                if (found != null)
                {
                    resolved.Add(CandidateOf(found));
                }
            }
            catch (AmbiguousTargetException ambiguous)
            {
                // Keep the first ambiguity: if no document resolves, surface it instead of a misleading NotFound.
                firstAmbiguous ??= ambiguous;
            }
            catch (NotFoundException)
            {
                // snippet not found in this document -> continue (other SentinelException kinds propagate)
            }
        }

        if (resolved.Count == 0)
        {
            return firstAmbiguous != null ? throw firstAmbiguous : (null, null);
        }

        // The snippet can land on a declaration the signature or symbolKind rejects.
        var atSnippet = resolved;
        resolved = ApplySelectors(query, atSnippet, () => RetryRows(query, BuildAmbiguousCandidates(
            atSnippet.Concat(memberMatches).DistinctBy(c => DeclarationKey(c.Symbol)).ToList())), atSnippet: true);

        var (target, competing, notCounted, selection) = Narrow(query, solution, resolved);
        if (firstAmbiguous != null)
        {
            var distinct = resolved.DistinctBy(c => DeclarationKey(c.Symbol)).ToList();
            throw new AmbiguousTargetException(
                $"symbolName '{query.SymbolName}' is ambiguous - the contextSnippet resolves in one file and matches several declarations in another. " +
                "This is NOT a confirmed result for any single symbol - resolution stopped before the lookup ran. " +
                DescribeCandidateLocations(distinct) + "Supply filePath to pin resolution to the one you mean.",
                BuildAmbiguousCandidates(distinct).Concat(firstAmbiguous.Candidates ?? Enumerable.Empty<AmbiguousCandidate>()).ToList());
        }

        if (competing.Count > 1)
        {
            throw new AmbiguousTargetException(
                $"symbolName '{query.SymbolName}' is ambiguous - the contextSnippet resolves to {competing.Count} different symbols. " +
                "This is NOT a confirmed result for any single symbol - resolution stopped before the lookup ran. " +
                DescribeCandidateLocations(competing, notCounted) + "Supply filePath or containerName to pin resolution to the one you mean.",
                BuildAmbiguousCandidates(competing, notCounted));
        }

        return (target?.Symbol, selection);
    }

    /// <summary>
    /// For an explicitly selected target, keeps only the reference groups that are the target's own; a group of another
    /// family member (the search cascades over the whole family) is dropped and counted. includeTests false leaves
    /// test-project locations out of the count, and countsSite (given a file path) every file it rejects.
    /// </summary>
    public static (List<ReferencedSymbol> Kept, int HiddenCount, IReadOnlyList<string> HiddenMembers) FilterToTarget(
        IEnumerable<ReferencedSymbol> references, ISymbol target, bool includeTests, Func<string, bool>? countsSite = null)
    {
        static ISymbol Owner(ISymbol definition)
            => definition is IMethodSymbol { AssociatedSymbol: { } associated } ? associated : definition;

        var targetKey = DeclarationKey(Owner(target));
        var kept = new List<ReferencedSymbol>();
        var dropped = new List<ReferencedSymbol>();
        foreach (var group in references)
        {
            var definition = Owner(group.Definition);
            var isMember = definition is IPropertySymbol or IEventSymbol
                || definition is IMethodSymbol { MethodKind: not (MethodKind.Constructor or MethodKind.StaticConstructor) };
            (isMember && DeclarationKey(definition) != targetKey ? dropped : kept).Add(group);
        }

        static string LineKey(Location location) => $"{location.SourceTree!.FilePath}:{location.GetLineSpan().StartLinePosition.Line}";

        var shown = kept.SelectMany(g => g.Locations).Where(l => l.Location.IsInSource).Select(l => LineKey(l.Location)).ToHashSet();
        var hidden = new HashSet<string>();
        var members = new List<string>();
        foreach (var group in dropped)
        {
            var lines = group.Locations
                .Where(l => l.Location.IsInSource && (includeTests || !TestProjectCheck.IsTestProject(l.Document.Project)))
                .Where(l => countsSite is null || countsSite(l.Location.SourceTree!.FilePath))
                .Select(l => LineKey(l.Location))
                .Where(key => !shown.Contains(key))
                .ToList();
            if (lines.Count > 0)
            {
                hidden.UnionWith(lines);
                members.Add(group.Definition.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat));
            }
        }

        return (kept, hidden.Count, members.Distinct().ToList());
    }
}
