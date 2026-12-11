using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;


using static RoslynSentinel.Engines.Basic.SymbolNavigationEngine;
using RoslynSentinel.Common.Resolution;

namespace RoslynSentinel.Engines.Basic;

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
    UsageTargetPurpose Purpose);

public sealed record UsageTarget(
    ISymbol? Symbol,
    Solution Solution,
    string? ScopedResolutionFailure,
    bool FailureNamesCandidates);

/// <summary>Resolves the symbol a usage search (references, callers, implementations) is about.</summary>
internal class UsageTargetResolver
{
    private readonly ISolutionProvider _workspaceManager;
    private readonly ILogger<SymbolNavigationEngine> _logger;
    private readonly Func<string, bool>? _isCallable;

    public UsageTargetResolver(ISolutionProvider workspaceManager, ILogger<SymbolNavigationEngine> logger, Func<string, bool>? isCallable)
    {
        _workspaceManager = workspaceManager;
        _logger = logger;
        _isCallable = isCallable;
    }

    /// <summary>
    /// Resolves the target symbol for the query. A miss that has a message of its own (ambiguity, snippet or container
    /// mismatch) throws; otherwise Symbol is null and the caller reports it, with ScopedResolutionFailure when a
    /// file-scoped lookup failed.
    /// </summary>
    public Task<UsageTarget> ResolveAsync(UsageTargetQuery query, CancellationToken cancellationToken)
        => query.Purpose == UsageTargetPurpose.Callers
            ? ResolveCallersTargetAsync(query, cancellationToken)
            : ResolveImplementationsTargetAsync(query, cancellationToken);

    // Two declarations share an overload key when they are the same overload: an interface member and its
    // implementer, or the parts of a partial type, have equal keys and are not ambiguous. Overloads and
    // generic-arity siblings differ in parameter types or type-parameter count.
    private static string GetOverloadKey(SyntaxNode decl)
    {
        return decl switch
        {
            // A positional record property is a member of its own record, never the same overload as another declaration.
            ParameterSyntax { Parent.Parent: RecordDeclarationSyntax record } => "record:" + record.Identifier.ValueText,
            MethodDeclarationSyntax method => $"{method.TypeParameterList?.Parameters.Count ?? 0}|{ParameterOverloadKey(method.ParameterList.Parameters)}",
            BaseMethodDeclarationSyntax baseMethod => $"0|{ParameterOverloadKey(baseMethod.ParameterList.Parameters)}",
            TypeDeclarationSyntax type => (type.TypeParameterList?.Parameters.Count ?? 0).ToString(),
            BaseTypeDeclarationSyntax => "0",
            IndexerDeclarationSyntax indexer => "indexer:" + ParameterOverloadKey(indexer.ParameterList.Parameters),
            _ => string.Empty,
        };
    }

    // The sentence a snippet miss adds when the name is a positional record parameter in the file; empty when it is not.
    private static string DescribePositionalParameters(IReadOnlyList<ParameterSyntax> parameters, string symbolName)
    {
        var records = parameters.Select(p => ((RecordDeclarationSyntax)p.Parent!.Parent!).Identifier.ValueText).Distinct().ToList();
        return records.Count == 0
            ? string.Empty
            : $" '{symbolName}' is a positional parameter of record {string.Join(", ", records)}; point contextSnippet at that line or omit it to resolve the property by name.";
    }

    private static string ParameterOverloadKey(SeparatedSyntaxList<ParameterSyntax> parameters)
    {
        return string.Join(",", parameters.Select(p => string.Join(" ", p.Modifiers.Select(m => m.ValueText).Append(p.Type?.ToString().Trim() ?? string.Empty))));
    }

    private async Task<UsageTarget> ResolveCallersTargetAsync(UsageTargetQuery query, CancellationToken cancellationToken)
    {
        var (filePath, symbolName, contextSnippet, lineBefore, lineAfter, containingType, _) = query;
        // READCHOKEPOINT-CAST: see SymbolNavigationEngine.LocateSymbolAsync for rationale (production-caller cascade avoided).
        // The solution is fetched per branch below: the filePath branch takes it from the resolved
        // document (one snapshot for lookup and analysis), the by-name branch reads it directly.
        Solution solution;
        ISymbol? symbol = null;

        // The MCP tool layer resolves an omitted `filepath` to FilePathWrapper's empty-string default
        // (via ResolveFromWire), not a C# null -> so checking `filePath != null` alone always took this
        // branch, even when no filepath was actually supplied, silently bypassing the by-name
        // fallback below. Treat blank the same as null.
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            // Original path: resolve from the declaring file.
            // Shared document lookup: case-insensitive exact path, then a unique bare name. A miss throws
            // ToolNotFoundException / ToolAmbiguousMatchException naming the closest real paths or the
            // candidates (it used to surface as a bare InvalidOperationException -> errorCode: Exception).
            var document = (await ((IWorkspaceReader)_workspaceManager).GetDocumentAsync(_workspaceManager.ResolveFromWire(filePath), ReadSource.Committed, cancellationToken))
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
                    throw new ToolNotFoundException(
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
                    symbol = await SnippetSymbolLocator.FindSymbolAtSnippetAsync(document, contextSnippet, symbolName, lineBefore, lineAfter, cancellationToken, containingType);
                }
                catch (ToolNotFoundException ex) when (ex.Snippet is not null)
                {
                    // The snippet locator throws (rather than returning null) when the snippet matches nothing;
                    // keep its detail and append the ready-to-run next call for the declaring file.
                    throw new ToolNotFoundException(ex.Message + BuildFindReferencesNextCallForFile(symbolName, "callers", document.FilePath ?? filePath, decls, _isCallable), ex.MissingTargetKind, ex.MissingTargetName, ex.Snippet, ex.Candidates);
                }

                if (symbol == null)
                {
                    var positionalParameters = SyntaxTargetResolver.FindPositionalRecordParameters(root, n => n == symbolName);
                    throw new ToolNotFoundException(
                        $"contextSnippet did not resolve to a symbol in '{filePath}'" +
                        (string.IsNullOrWhiteSpace(containingType) ? ". " : $" declared by '{containingType}'. ") +
                        $"This is NOT a confirmed zero-references result for '{symbolName}' - the lookup " +
                        "never ran. " + DescribeNameOnlyCandidates(decls.Cast<SyntaxNode>().Concat(positionalParameters).ToList(), symbolName) +
                        "Re-check the snippet against GetMethodSource/GetFileOutline output, " +
                        "or omit contextSnippet if the symbolName is unambiguous in this file." +
                        DescribePositionalParameters(positionalParameters, symbolName) + BuildFindReferencesNextCallForFile(symbolName, "callers", document.FilePath ?? filePath, decls, _isCallable), MissingTargetKinds.Symbol, missingTargetName: symbolName); // hint-ok: names tools in prose
                }
            }
            else
            {
                // Preferred set: class members and positional record properties when any exist, otherwise all declarations. Only a
                // preferred set that still holds several distinct overloads is ambiguous (see GetOverloadKey); refuse rather than pick
                // the first. A type named like a positional property stays in the set, so that pair is ambiguous.
                var allDecls = declCandidates.Select(c => c.Node).Where(n => n is MemberDeclarationSyntax or ParameterSyntax).ToList();
                var hasPositional = allDecls.Any(n => n is ParameterSyntax);
                var preferredDecls = allDecls.Where(m => m is ParameterSyntax
                    || (hasPositional && m is BaseTypeDeclarationSyntax)
                    || m.Ancestors().OfType<ClassDeclarationSyntax>().Any()).ToList();
                if (preferredDecls.Count == 0)
                {
                    preferredDecls = allDecls;
                }

                if (preferredDecls.Select(d => GetOverloadKey(d)).Distinct().Count() > 1)
                {
                    var ambiguousCandidates = declCandidates.Where(c => preferredDecls.Any(p => ReferenceEquals(p, c.Node))).ToList();
                    throw new ToolAmbiguousMatchException(SyntaxTargetResolver.BuildHintForCandidates(ambiguousCandidates, [], "ambiguous"), SyntaxTargetResolver.BuildDeclarationCandidates(ambiguousCandidates, declsSourceText, document.FilePath ?? string.Empty));
                }

                var decl = preferredDecls.FirstOrDefault();
                if (decl is ParameterSyntax parameter)
                {
                    symbol = SyntaxTargetResolver.PositionalRecordProperty(model, parameter, cancellationToken);
                }
                else if (decl != null)
                {
                    // GetDeclaredSymbol returns null directly on a FieldDeclarationSyntax (it can
                    // declare multiple variables, so the declared symbol lives on the matching
                    // VariableDeclaratorSyntax child instead) -> fall back to that child so a field
                    // match in `decls` doesn't spuriously read as "not found declared" below.
                    symbol = model.GetDeclaredSymbol(decl, cancellationToken)
                        ?? (decl as FieldDeclarationSyntax)?.Declaration.Variables
                            .Where(v => v.Identifier.Text == symbolName)
                            .Select(v => model.GetDeclaredSymbol(v, cancellationToken))
                            .FirstOrDefault(s => s != null);
                }

                if (symbol == null)
                {
                    throw new ToolNotFoundException(
                        MemberRefactoringNotFound.DeclarationMessage("symbol", symbolName, nameof(symbolName), MemberRefactoringNotFound.MemberNames(root), filePath) +
                        " The lookup never ran, so this is not a zero-references result. Omitting filePath resolves symbolName by name across the solution.", MissingTargetKinds.Symbol, missingTargetName: symbolName);
                }
            }
        }
        else
        {
            solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);

            // Defect-3 fix: no filePath supplied -> resolve by name across the solution.
            // When multiple overloads exist, contextSnippet is used to pick one if supplied;
            // otherwise the by-name resolution below throws unless narrowing leaves exactly one
            // candidate - see the ambiguous-fallback fix comment further down.
            // ResolveCandidatesWithSemanticAsync's semantic half already scans every project in the
            // solution regardless of which document's root/text is passed for the free syntax half,
            // so any parseable document works here -- there is no "current file" in the by-name path.
            var anyDoc = solution.Projects.SelectMany(p => p.Documents).First();
            var anyRoot = (await anyDoc.GetSyntaxRootAsync(cancellationToken))!;
            var anyText = await anyDoc.GetTextAsync(cancellationToken);
            var byNameCandidate = await ResolveCandidatesWithSemanticAsync(anyRoot, anyText, symbolName, includeSemantic: true, cancellationToken);
            var allMatches = byNameCandidate.SemanticMatches ?? [];
            if (!string.IsNullOrWhiteSpace(containingType))
            {
                var containerPrefix = containingType.Split('<')[0].Trim();
                var containerMatches = allMatches.Where(c => c.Symbol?.ContainingType?.Name == containerPrefix).ToList();
                if (containerMatches.Count == 0 && allMatches.Count > 0)
                {
                    var declaringTypes = string.Join(", ", allMatches.Select(c => c.Symbol?.ContainingType?.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct());
                    throw new ToolNotFoundException(
                        $"symbolName '{symbolName}' is declared in {declaringTypes} (by-name lookup, no filePath), not in '{containingType}'. " +
                        "The lookup never ran, so this is not a zero-references result.", MissingTargetKinds.Symbol, missingTargetName: symbolName,
                        candidates: BuildAmbiguousCandidates(allMatches.ToList()));
                }

                allMatches = containerMatches;
            }
            var memberMatches = allMatches
                .Where(c => c.Symbol is not INamedTypeSymbol)
                .ToList();

            // Types are valid targets ("who uses record Foo"), not noise: a lone type match, or a type plus
            // its own constructors, resolves to the type. A type plus an unrelated same-named member is
            // ambiguous. PreferClassMember narrows the member subset only. The contextSnippet scan below
            // stays member-only (snippet-based type resolution is a separate path).
            var (typeMatches, otherMembers) = SplitTypeAndMemberMatches(allMatches, symbolName);
            if (contextSnippet == null && typeMatches.Count > 0)
            {
                symbol = ResolveTypeNameMatch(symbolName, typeMatches, otherMembers, PreferClassMember);
            }
            else if (contextSnippet != null)
            {
                ToolAmbiguousMatchException? firstAmbiguous = null;
                foreach (var candidate in memberMatches)
                {
                    if (candidate.FilePath == null)
                    {
                        continue;
                    }

                    var doc = DocumentLookup.FindDocumentOrNull(solution, candidate.FilePath);
                    if (doc == null)
                    {
                        continue;
                    }

                    try
                    {
                        symbol = await SnippetSymbolLocator.FindSymbolAtSnippetAsync(doc, contextSnippet, symbolName, lineBefore, lineAfter, cancellationToken, containingType);
                        // A snippet can land on a neighbouring declaration or call site; only accept a symbol whose name matches symbolName.
                        if (symbol != null && symbol.Name != symbolName
                            && !(symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } ctorSymbol && ctorSymbol.ContainingType.Name == symbolName))
                        {
                            symbol = null;
                        }
                        if (symbol != null)
                        {
                            break;
                        }
                    }
                    catch (ToolAmbiguousMatchException ambiguous)
                    {
                        // Keep the first ambiguity: if no candidate resolves, surface it instead of a misleading NotFound.
                        firstAmbiguous ??= ambiguous;
                    }
                    catch (ToolNotFoundException)
                    {
                        // snippet not found in this document -> continue (other ToolException kinds propagate)
                    }
                }

                if (symbol == null && firstAmbiguous != null)
                {
                    throw firstAmbiguous;
                }

                if (symbol == null)
                {
                    // The snippet was supplied specifically to disambiguate -> a miss must not
                    // silently fall through to "pick one anyway" below. Without this guard, a
                    // caller-supplied contextSnippet that doesn't match any candidate was dropped
                    // on the floor and PreferClassMember(...).FirstOrDefault() picked an arbitrary
                    // same-named symbol from anywhere in the solution instead - the root cause
                    // traced in docs/current/blockers/closed/blocking_error_member_replace_containername_regression_setup_overload.md's
                    // investigation, reproduced here in the solution-wide by-name path.
                    throw new ToolNotFoundException(
                        $"contextSnippet did not resolve to a symbol for symbolName " +
                        $"'{symbolName}' in any of the {memberMatches.Count} candidate location(s) found " +
                        "across the solution. This is NOT a confirmed zero-references result - the lookup " +
                        "never ran. " + DescribeCandidateLocations(memberMatches) + DescribeTypeMatchHint(allMatches, symbolName) +
                        "Re-check the snippet against GetMethodSource/GetFileOutline output for the " +
                        "specific candidate you meant, or supply filePath to pin resolution to one file." + BuildFindReferencesNextCall(symbolName, "callers", allMatches, _isCallable), MissingTargetKinds.Symbol, missingTargetName: symbolName); // hint-ok: names tools in prose
                }
            }
            else
            {
                var narrowed = PreferClassMember(memberMatches);
                if (narrowed.Count > 1)
                {
                    // No contextSnippet was supplied and narrowing (class-vs-interface-member)
                    // still leaves more than one same-named candidate -> FirstOrDefault() here
                    // would silently pick an arbitrary one across the whole solution. Force the
                    // caller to disambiguate instead of returning results for the wrong symbol.
                    throw new ToolAmbiguousMatchException(
                        $"symbolName '{symbolName}' is ambiguous - {narrowed.Count} candidates " +
                        "found across the solution and no contextSnippet was supplied to disambiguate. " +
                        "This is NOT a confirmed result for any single symbol - resolution stopped before " +
                        "the lookup ran. " + DescribeCandidateLocations(narrowed, memberMatches.Where(m => narrowed.All(n => !SymbolEqualityComparer.Default.Equals(n.Symbol, m.Symbol))).ToList()) +
                        "Supply contextSnippet (a verbatim substring near the intended declaration) or " +
                        "filePath to pin resolution to the one you mean.", BuildAmbiguousCandidates(narrowed, memberMatches.Where(m => narrowed.All(n => !SymbolEqualityComparer.Default.Equals(n.Symbol, m.Symbol))).ToList()));
                }

                symbol = narrowed.FirstOrDefault()?.Symbol;
            }
        }

        return new UsageTarget(symbol, solution, null, false);
    }

    private async Task<UsageTarget> ResolveImplementationsTargetAsync(UsageTargetQuery query, CancellationToken cancellationToken)
    {
        var (filePath, symbolName, contextSnippet, lineBefore, lineAfter, containingType, _) = query;
        // READCHOKEPOINT-CAST: see SymbolNavigationEngine.LocateSymbolAsync for rationale (production-caller cascade avoided).
        // The solution is fetched per branch below: the filePath branch takes it from the resolved
        // document (one snapshot for lookup and analysis), the by-name branch reads it directly.
        Solution solution;
        ISymbol? symbol = null;
        // Non-null only when the filePath/contextSnippet-scoped lookup ran but definitively failed
        // to resolve (as opposed to "no filePath was supplied, use the by-name paths below") -> used
        // to build an actionable error if every fallback is exhausted, instead of silently returning
        // an empty list that reads identically to a confirmed zero-implementations result.
        string? scopedResolutionFailure = null;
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
            // ToolNotFoundException / ToolAmbiguousMatchException naming the closest real paths or the
            // candidates, like FindCallersAsync (this used to fall through to the by-type-name fallback
            // below and could silently answer for a different symbol than the file named).
            var document = (await ((IWorkspaceReader)_workspaceManager).GetDocumentAsync(_workspaceManager.ResolveFromWire(filePath), ReadSource.Committed, cancellationToken))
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
                        symbol = await SnippetSymbolLocator.FindSymbolAtSnippetAsync(document, contextSnippet, symbolName, lineBefore, lineAfter, cancellationToken, containingType);
                    }
                    catch (ToolNotFoundException ex) when (ex.Snippet is not null)
                    {
                        // The snippet locator throws (rather than returning null) when the snippet matches nothing;
                        // keep its detail and append the ready-to-run next call for the declaring file.
                        var snippetText = await document.GetTextAsync(cancellationToken);
                        var snippetDecls = SyntaxTargetResolver.ResolveCandidates(root, snippetText, symbolName, cancellationToken)
                            .Select(c => c.Node)
                            .OfType<MemberDeclarationSyntax>()
                            .ToList();
                        throw new ToolNotFoundException(ex.Message + BuildFindReferencesNextCallForFile(symbolName, "implementations", document.FilePath ?? filePath, snippetDecls, _isCallable), ex.MissingTargetKind, ex.MissingTargetName, ex.Snippet, ex.Candidates);
                    }
                    if (symbol == null)
                    {
                        // Same name-only lookup as the no-snippet branch below, used purely to
                        // enrich this message with "symbolName WAS found at line N" when possible ->
                        // does not change resolution/matching behavior, only what the error reports.
                        // Kind-complete (ResolveCandidates), so a type name declared in this file is
                        // reported too, matching FindCallersAsync's precheck.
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
                }
                else
                {
                    // Kind-complete lookup (methods, properties, fields, constructors and every type
                    // kind) instead of a Method/Property/Field-only switch, which silently dropped a
                    // class/interface/record/struct/enum declared in this file. A constructor is
                    // demoted behind any other match: for `class Foo` the name matches both the type
                    // and its constructor, and the type is the intended target.
                    var declsText = await document.GetTextAsync(cancellationToken);
                    var declCandidates = SyntaxTargetResolver.ResolveCandidates(root, declsText, symbolName, cancellationToken, includePositionalRecordProperties: true);
                    if (!string.IsNullOrWhiteSpace(containingType))
                    {
                        var unfilteredDeclCandidates = declCandidates;
                        declCandidates = SyntaxTargetResolver.FilterByContainingTypeStrict(declCandidates, containingType);
                        if (declCandidates.Count == 0 && unfilteredDeclCandidates.Count > 0)
                        {
                            var declaringTypes = string.Join(", ", unfilteredDeclCandidates.Select(c => c.ContainingTypeName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct());
                            throw new ToolNotFoundException(
                                $"FindImplementations: '{symbolName}' is declared in {declaringTypes} in '{filePath}', not in '{containingType}'. " +
                                "The lookup never ran, so this is not a zero-implementations result.", MissingTargetKinds.Symbol, missingTargetName: symbolName,
                                candidates: SyntaxTargetResolver.BuildDeclarationCandidates(unfilteredDeclCandidates, declsText, document.FilePath ?? filePath));
                        }
                    }
                    var decls = declCandidates
                        .Select(c => c.Node)
                        .Where(n => n is MemberDeclarationSyntax or ParameterSyntax)
                        .ToList();
                    // An interface member is the implementable one, so a positional record property beside it does not compete.
                    if (decls.Any(d => d.Parent is InterfaceDeclarationSyntax))
                    {
                        decls = decls.Where(d => d is not ParameterSyntax).ToList();
                    }

                    // Preferred set: non-constructor declarations when any exist, otherwise all. Only a preferred set that
                    // still holds several distinct overloads is ambiguous (see GetOverloadKey). Thrown directly (no try/catch wraps this block), so the
                    // caller gets ToolAmbiguousMatchException rather than a scopedResolutionFailure NotFound.
                    var preferredDecls = decls.Where(m => m is not ConstructorDeclarationSyntax).ToList();
                    if (preferredDecls.Count == 0)
                    {
                        preferredDecls = decls;
                    }

                    if (preferredDecls.Select(d => GetOverloadKey(d)).Distinct().Count() > 1)
                    {
                        var ambiguousCandidates = declCandidates.Where(c => preferredDecls.Any(p => ReferenceEquals(p, c.Node))).ToList();
                        throw new ToolAmbiguousMatchException(SyntaxTargetResolver.BuildHintForCandidates(ambiguousCandidates, [], "ambiguous"), SyntaxTargetResolver.BuildDeclarationCandidates(ambiguousCandidates, declsText, document.FilePath ?? string.Empty));
                    }

                    var decl = preferredDecls.FirstOrDefault();
                    if (decl is ParameterSyntax parameter)
                    {
                        symbol = SyntaxTargetResolver.PositionalRecordProperty(model, parameter, cancellationToken);
                    }
                    else if (decl != null)
                    {
                        // GetDeclaredSymbol returns null directly on a FieldDeclarationSyntax (it can
                        // declare multiple variables, so the declared symbol lives on the matching
                        // VariableDeclaratorSyntax child instead) -> fall back to that child so a field
                        // match here doesn't spuriously read as "not found declared" below.
                        symbol = model.GetDeclaredSymbol(decl, cancellationToken)
                            ?? (decl as FieldDeclarationSyntax)?.Declaration.Variables
                                .Where(v => v.Identifier.Text == symbolName)
                                .Select(v => model.GetDeclaredSymbol(v, cancellationToken))
                                .FirstOrDefault(s => s != null);
                    }

                    if (symbol == null)
                    {
                        scopedResolutionFailure = MemberRefactoringNotFound.DeclarationMessage("symbol", symbolName, nameof(symbolName), MemberRefactoringNotFound.MemberNames(root), filePath);
                        scopedFailureNamesCandidates = true;
                    }
                }
            }
        }
        else
        {
            solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);

            // Defect-3 fix: no filePath -> resolve by name across the solution.
            // ResolveCandidatesWithSemanticAsync's semantic half already scans every project in the
            // solution regardless of which document's root/text is passed for the free syntax half,
            // so any parseable document works here -- there is no "current file" in the by-name path.
            var anyDoc = solution.Projects.SelectMany(p => p.Documents).First();
            var anyRoot = (await anyDoc.GetSyntaxRootAsync(cancellationToken))!;
            var anyText = await anyDoc.GetTextAsync(cancellationToken);
            var byNameCandidate = await ResolveCandidatesWithSemanticAsync(anyRoot, anyText, symbolName, includeSemantic: true, cancellationToken);
            var allMatches = byNameCandidate.SemanticMatches ?? [];
            if (!string.IsNullOrWhiteSpace(containingType))
            {
                var containerPrefix = containingType.Split('<')[0].Trim();
                var containerMatches = allMatches.Where(c => c.Symbol?.ContainingType?.Name == containerPrefix).ToList();
                if (containerMatches.Count == 0 && allMatches.Count > 0)
                {
                    var declaringTypes = string.Join(", ", allMatches.Select(c => c.Symbol?.ContainingType?.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct());
                    throw new ToolNotFoundException(
                        $"FindImplementations: symbolName '{symbolName}' is declared in {declaringTypes} (by-name lookup, no filePath), not in '{containingType}'. " +
                        "The lookup never ran, so this is not a zero-implementations result.", MissingTargetKinds.Symbol, missingTargetName: symbolName,
                        candidates: BuildAmbiguousCandidates(allMatches.ToList()));
                }

                allMatches = containerMatches;
            }
            var memberMatches = allMatches
                .Where(c => c.Symbol is not INamedTypeSymbol)
                .ToList();

            // Same type-aware split as FindCallersAsync: a lone type (or a type plus its own constructors)
            // resolves to the type; a type plus an unrelated same-named member is ambiguous.
            // PreferImplementableMember narrows the member subset only; the contextSnippet scan stays member-only.
            var (typeMatches, otherMembers) = SplitTypeAndMemberMatches(allMatches, symbolName);
            if (contextSnippet == null && typeMatches.Count > 0)
            {
                symbol = ResolveTypeNameMatch(symbolName, typeMatches, otherMembers, PreferImplementableMember);
            }
            else if (contextSnippet != null)
            {
                ToolAmbiguousMatchException? firstAmbiguous = null;
                foreach (var candidate in memberMatches)
                {
                    if (candidate.FilePath == null)
                    {
                        continue;
                    }

                    var doc = DocumentLookup.FindDocumentOrNull(solution, candidate.FilePath);
                    if (doc == null)
                    {
                        continue;
                    }

                    try
                    {
                        symbol = await SnippetSymbolLocator.FindSymbolAtSnippetAsync(doc, contextSnippet, symbolName, lineBefore, lineAfter, cancellationToken, containingType);
                        // A snippet can land on a neighbouring declaration or call site; only accept a symbol whose name matches symbolName.
                        if (symbol != null && symbol.Name != symbolName
                            && !(symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } ctorSymbol && ctorSymbol.ContainingType.Name == symbolName))
                        {
                            symbol = null;
                        }
                        if (symbol != null)
                        {
                            break;
                        }
                    }
                    catch (ToolAmbiguousMatchException ambiguous)
                    {
                        // Keep the first ambiguity: if no candidate resolves, surface it instead of a misleading NotFound.
                        firstAmbiguous ??= ambiguous;
                    }
                    catch (ToolNotFoundException)
                    {
                        // snippet not found in this document -> continue (other ToolException kinds propagate)
                    }
                }

                if (symbol == null && firstAmbiguous != null)
                {
                    throw firstAmbiguous;
                }

                if (symbol == null)
                {
                    // The snippet was supplied specifically to disambiguate -> a miss must not
                    // silently fall through to "pick one anyway" below. Without this guard, a
                    // caller-supplied contextSnippet that doesn't match any candidate was dropped
                    // on the floor and PreferImplementableMember(...).FirstOrDefault() picked an
                    // arbitrary same-named symbol from anywhere in the solution instead - the same
                    // defect shape fixed above in FindCallersAsync.
                    throw new ToolNotFoundException(
                        $"FindImplementations: contextSnippet did not resolve to a symbol for symbolName " +
                        $"'{symbolName}' in any of the {memberMatches.Count} candidate location(s) found " +
                        "across the solution. This is NOT a confirmed zero-implementations result - the " +
                        "lookup never ran. " + DescribeCandidateLocations(memberMatches) + DescribeTypeMatchHint(allMatches, symbolName) +
                        "Re-check the snippet against GetMethodSource/GetFileOutline output for the " +
                        "specific candidate you meant, or supply filePath to pin resolution to one file." + BuildFindReferencesNextCall(symbolName, "implementations", allMatches, _isCallable), MissingTargetKinds.Symbol, missingTargetName: symbolName); // hint-ok: names tools in prose
                }
            }
            else
            {
                var narrowed = PreferImplementableMember(memberMatches);
                if (narrowed.Count > 1)
                {
                    // No contextSnippet was supplied and narrowing (implementable-vs-concrete)
                    // still leaves more than one same-named candidate -> FirstOrDefault() here
                    // would silently pick an arbitrary one across the whole solution. Force the
                    // caller to disambiguate instead of returning results for the wrong symbol.
                    throw new ToolAmbiguousMatchException(
                        $"symbolName '{symbolName}' is ambiguous - {narrowed.Count} " +
                        "candidates found across the solution and no contextSnippet was supplied to " +
                        "disambiguate. This is NOT a confirmed result for any single symbol - resolution " +
                        "stopped before the lookup ran. " + DescribeCandidateLocations(narrowed, memberMatches.Where(m => narrowed.All(n => !SymbolEqualityComparer.Default.Equals(n.Symbol, m.Symbol))).ToList()) +
                        "Supply contextSnippet (a verbatim substring near the intended declaration) or " +
                        "filePath to pin resolution to the one you mean.", BuildAmbiguousCandidates(narrowed, memberMatches.Where(m => narrowed.All(n => !SymbolEqualityComparer.Default.Equals(n.Symbol, m.Symbol))).ToList()));
                }

                symbol = narrowed.FirstOrDefault()?.Symbol;
            }
        }

        return new UsageTarget(symbol, solution, scopedResolutionFailure, scopedFailureNamesCandidates);
    }

    /// <summary>Same as the candidates overload for a file-pinned miss: the first declaration of symbolName in that file.</summary>
    private static string BuildFindReferencesNextCallForFile(string symbolName, string kind, string filePath, IReadOnlyList<MemberDeclarationSyntax> declarations, Func<string, bool>? isCallable)
    {
        var decl = declarations.FirstOrDefault();
        if (decl?.SyntaxTree == null)
        {
            return string.Empty;
        }

        var token = decl.DescendantTokens().FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == symbolName);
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

        return SymbolNavigationEngine.FormatFindReferencesNextCall(symbolName, kind, filePath, isType ? null : snippet, lineBefore, isCallable);
    }

    /// <summary>
    /// Solution-wide semantic companion to ResolveCandidates' syntax-only list. Opt-in only: callers
    /// that don't need cross-file ISymbol resolution should call ResolveCandidates directly rather
    /// than pay compilation cost for a Compilation they won't use.
    ///
    /// Use this when you need an actual ISymbol per match -- e.g. to hand to
    /// SymbolFinder.FindReferencesAsync/FindImplementationsAsync, or to resolve a name with no
    /// filePath pinned down (see FindCallersAsync/FindImplementationsForMemberAsync) -- then apply a
    /// disambiguation helper (PreferClassMember, PreferImplementableMember, etc.) over
    /// SemanticMatches to pick ONE target. SemanticSymbolCandidate is deliberately lean (Symbol,
    /// ContainingAssembly, FilePath, IsFromSource); it does not flatten display-ready fields like
    /// Signature/DocCommentId/ContainingNamespace onto every match. For that -- a report of EVERY
    /// match's metadata at once, e.g. a "did you mean" hint or a solution-wide discovery listing --
    /// use LocateSymbolAsync instead; that is a different consumer shape than this method solves.
    /// </summary>
    public async Task<SymbolCandidate> ResolveCandidatesWithSemanticAsync(SyntaxNode root, SourceText sourceText, string name, bool includeSemantic, CancellationToken cancellationToken = default)
    {
        var syntaxMatches = SyntaxTargetResolver.ResolveCandidates(root, sourceText, name, cancellationToken);
        if (!includeSemantic)
        {
            return new SymbolCandidate(name, syntaxMatches, null);
        }

        var semanticMatches = new List<SemanticSymbolCandidate>();
        // READCHOKEPOINT-CAST: see SymbolNavigationEngine.LocateSymbolAsync for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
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

        return new SymbolCandidate(name, syntaxMatches, semanticMatches);
    }

    /// <summary>
    /// Splits a by-name semantic match list into type matches and the remaining member matches.
    /// A constructor whose containing type is named <paramref name="symbolName"/> counts as that type
    /// (it is dropped from the member list, and its containing type is added to the type list when no
    /// type match already covers it), so "usages of Foo" covers <c>new Foo(...)</c> without the ctor
    /// being reported as an unrelated same-named member.
    /// </summary>
    private static (List<SemanticSymbolCandidate> Types, List<SemanticSymbolCandidate> Members) SplitTypeAndMemberMatches(
        IReadOnlyList<SemanticSymbolCandidate> matches, string symbolName)
    {
        var types = new List<SemanticSymbolCandidate>();
        var members = new List<SemanticSymbolCandidate>();
        var ownConstructors = new List<SemanticSymbolCandidate>();
        foreach (var match in matches)
        {
            if (match.Symbol is INamedTypeSymbol)
            {
                types.Add(match);
            }
            else if (match.Symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } ctor
                && ctor.ContainingType.Name == symbolName)
            {
                ownConstructors.Add(match);
            }
            else
            {
                members.Add(match);
            }
        }

        foreach (var ctorMatch in ownConstructors)
        {
            var owner = ctorMatch.Symbol.ContainingType.OriginalDefinition;
            if (types.Any(t => SymbolEqualityComparer.Default.Equals(t.Symbol.OriginalDefinition, owner)))
            {
                continue;
            }

            var loc = owner.Locations.FirstOrDefault(l => l.IsInSource);
            types.Add(new SemanticSymbolCandidate(owner, ctorMatch.ContainingAssembly, loc?.SourceTree?.FilePath ?? ctorMatch.FilePath, loc != null));
        }

        return (types, members);
    }

    /// <summary>
    /// Resolves a by-name lookup in which at least one type matched. A single type with no unrelated
    /// same-named member resolves to that type; otherwise (several types, or a type plus an unrelated
    /// same-named member) the existing ambiguity error lists every candidate. <paramref name="preferMember"/>
    /// (PreferClassMember / PreferImplementableMember) narrows the member subset only.
    /// </summary>
    private static ISymbol ResolveTypeNameMatch(
        string symbolName,
        List<SemanticSymbolCandidate> typeMatches,
        List<SemanticSymbolCandidate> otherMembers,
        Func<List<SemanticSymbolCandidate>, List<SemanticSymbolCandidate>> preferMember)
    {
        var narrowedMembers = otherMembers.Count > 0 ? preferMember(otherMembers) : otherMembers;
        var candidates = typeMatches.Concat(narrowedMembers).ToList();
        if (candidates.Count == 1)
        {
            return candidates[0].Symbol;
        }

        var excluded = otherMembers
            .Where(m => narrowedMembers.All(n => !SymbolEqualityComparer.Default.Equals(n.Symbol, m.Symbol)))
            .ToList();
        throw new ToolAmbiguousMatchException(
            $"symbolName '{symbolName}' is ambiguous - it matches {typeMatches.Count} type(s) and " +
            $"{narrowedMembers.Count} unrelated member(s) across the solution. This is NOT a confirmed " +
            "result for any single symbol - resolution stopped before the lookup ran. " +
            DescribeCandidateLocations(candidates, excluded) +
            "Supply filePath (plus contextSnippet when the target is a member) to pin resolution to the one you mean.",
            BuildAmbiguousCandidates(candidates, excluded));
    }

    /// <summary>
    /// Returns "'X' is a type ..." when the by-name semantic search found a type that the member-only
    /// contextSnippet scan could not use, so a not-found message says why instead of implying the name
    /// does not exist. Empty when no type matched.
    /// </summary>
    private static string DescribeTypeMatchHint(IReadOnlyList<SemanticSymbolCandidate> matches, string symbolName)
    {
        var typeMatch = matches.FirstOrDefault(c => c.Symbol is INamedTypeSymbol);
        if (typeMatch == null)
        {
            return string.Empty;
        }

        var site = ResolveDeclarationSite(typeMatch);
        return $"'{symbolName}' is a type ({SymbolNavigationEngine.DescribeKind(typeMatch.Symbol)} at {site.File}:{site.Line}); a type resolves " +
            "by name alone, so omit contextSnippet, or pass filePath of its declaration. ";
    }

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
    // TODO: the by-name retry does not yet accept these values: it compares containingType to the simple type name
    // (plan_resolver_reads_and_ratchet Step 9) and takes no signature in symbolName (Step 10).
    private static IReadOnlyList<IReadOnlyList<RoslynSentinel.Common.Resolution.CandidateSelection>> BuildUsageSelections(
        IReadOnlyList<SemanticSymbolCandidate> shown, IReadOnlyList<SemanticSymbolCandidate> all)
    {
        static Location? SourceLocation(ISymbol symbol) => symbol.Locations.FirstOrDefault(l => l.IsInSource);

        // One entry per declaration: a project built for several frameworks lists the same one several times.
        static string Key(ISymbol symbol) => SourceLocation(symbol) is { } location
            ? $"{location.SourceTree!.FilePath}|{location.SourceSpan.Start}"
            : symbol.ToDisplayString();

        static BaseMethodDeclarationSyntax? MethodDeclaration(ISymbol symbol)
            => symbol is IMethodSymbol ? symbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() as BaseMethodDeclarationSyntax : null;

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
                if (matches.Count > 1 || inside.Count != 1)
                {
                    return [];
                }

                owners.Add(inside[0]);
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
                left = left.Where(s => MethodDeclaration(s) is { } method && SignatureEntries.MatchesSignature(method, entry)).ToList();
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

        return CandidateSelectionBuilder.Build(shown.Select(c => Key(c.Symbol)).ToList(), FullValues, Narrow);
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
}
