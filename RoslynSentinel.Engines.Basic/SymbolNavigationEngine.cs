using System.Collections.Concurrent;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Data;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic;

public record CallerInfo(
    string CallerMethod,
    string CallerType,
    string FilePath,
    int Line,
    string CodeSnippet
);

public record SymbolHoverInfo(
    string Name,
    string Kind,
    string FullSignature,
    string? ContainingType,
    string? ContainingNamespace,
    string? Documentation,
    string Accessibility,
    string? DefinedInFile,
    int? DefinedAtLine,
    List<string> Modifiers,
    string? Error = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? ErrorCode = null
) : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ErrorCode ?? ToolErrorCode.Exception : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;

    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

public record ImplementationInfo(
    string TypeName,
    string? FilePath,
    int? Line,
    string Kind
);

public record ReadonlyFieldCandidate(
    string ClassName,
    string FieldName,
    string FieldType,
    int Line
);

/// <summary>
/// The namespaces already visible in a file without qualification: its own declared namespace
/// plus every `using` directive (including any global usings from the project's compilation
/// options). Used to tell a genuinely-missing-using CS0103 apart from one where the candidate's
/// namespace is already in scope and the real fix is a qualifier or accessibility change instead.
/// </summary>
public record FileUsingContext(
    string? DeclaredNamespace,
    List<string> UsingNamespaces
)
{
    public bool IsNamespaceInScope(string? ns) =>
        ns == null || ns == DeclaredNamespace || UsingNamespaces.Contains(ns);
}

public record TypeMemberDetail(
    string Name,
    string Kind,
    string Signature,
    string Accessibility,
    bool IsInherited,
    bool IsOverride,
    bool IsAbstract,
    bool IsStatic,
    string? DefinedInType,
    string? FilePath,
    int? Line
);

public record InterfaceMemberCoverage(
    string MemberSignature,
    bool IsImplemented
);

public record InterfaceImplementorCoverage(
    string ImplementorName,
    string? FilePath,
    int? Line,
    bool IsFullyComplete,
    List<InterfaceMemberCoverage> Members
);

public record ExtensionMethodInfo(
    string MethodName,
    string Signature,
    string DefiningClass,
    string DefiningNamespace,
    string? FilePath,
    int? Line
);

/// <summary>
/// A single declaration site returned by LocateSymbolAsync.
/// All fields required by filePath-gated tools (filePath, contextSnippet, line) are included
/// so callers can feed results directly into inspect_symbol / find_references / get_call_graph
/// without a separate text-search step.
/// </summary>
public record SymbolLocation(
    /// <summary>Simple name without namespace or type prefix.</summary>
    string SymbolName,
    /// <summary>Documentation comment ID for symbol persistence. Null for symbols that don't support it (e.g. locals, lambdas). Pass as docCommentId to symbol-accepting tools.</summary>
    string? DocCommentId,
    /// <summary>Project containing the symbol, needed for SymbolHandle construction.</summary>
    string ProjectName,
    /// <summary>Fully-qualified name, e.g. "RoslynSentinel.Server.DiscoveryEngine.FindAttributeUsagesAsync".</summary>
    string FullyQualifiedName,
    /// <summary>Roslyn symbol kind: Method, Property, Field, NamedType, Event, etc.</summary>
    string SymbolKind,
    /// <summary>Full signature string suitable for display and disambiguation.</summary>
    string Signature,
    /// <summary>Declaring type simple name, null for top-level types.</summary>
    string? ContainingType,
    /// <summary>Declaring namespace, null for global namespace.</summary>
    string? ContainingNamespace,
    /// <summary>Absolute path to the declaring file. Feed directly to filePath parameters.</summary>
    string? FilePath,
    /// <summary>1-based declaration line number.</summary>
    int? Line,
    /// <summary>
    /// Pre-built contextSnippet: the declaration line text, ready to pass to
    /// inspect_symbol / find_references / rename_symbol contextSnippet parameters.
    /// </summary>
    string? ContextSnippet,
    /// <summary>Declared accessibility: Public, Internal, Private, Protected, etc.</summary>
    string Accessibility
);

public class SymbolNavigationEngine
{
    private readonly ISolutionProvider _workspaceManager;
    private readonly ILogger<SymbolNavigationEngine> _logger;
    private readonly Func<string, bool>? _isCallable;
    private readonly UsageTargetResolver _resolver;

    /// <summary>The loaded solution's root directory, or null when no solution with an on-disk path is loaded (in-memory test solutions).</summary>
    public string? SolutionRoot => _workspaceManager.GetSolutionRoot();

    /// <summary>
    /// isCallable is required; pass null when every tool is callable (test hosts without an ActiveToolSurface).
    /// null isCallable means every tool is callable, so hint text names FindReferences; when FindReferences is
    /// not callable the hints name a prefilled Search(mode: references) instead.
    /// </summary>
    public SymbolNavigationEngine(ISolutionProvider workspaceManager, ILogger<SymbolNavigationEngine> logger, Func<string, bool>? isCallable)
    {
        _workspaceManager = workspaceManager;
        _logger = logger;
        _isCallable = isCallable;
        _resolver = new UsageTargetResolver(workspaceManager, logger, isCallable);
    }

    /// <summary>
    /// Locates all declaration sites for a symbol by name without requiring a file path.
    /// Returns structured SymbolLocation records whose FilePathWrapper and ContextSnippet fields
    /// can be passed directly to inspect_symbol, find_references, get_call_graph, rename_symbol,
    /// and all other filePath-gated tools -> eliminating the search_solution_text bootstrap step.
    ///
    /// symbolName: simple or fully-qualified name (e.g. "GetById" or "Acme.SuccessData.Repo.GetById").
    /// symbolKind: optional filter -> "type", "method", "property", "field", "event", or "any" (default).
    /// projectName: optional -> restricts the search to a single project.
    /// exactMatch: true (default) for exact name match; false for prefix/contains (discovery failureMode).
    ///
    /// Returns all matches. Overloads appear as separate entries distinguishable by Signature.
    /// When multiple results are returned, inspect Signature and ContainingType to pick the target,
    /// then supply the chosen FilePathWrapper + ContextSnippet to the next tool call.
    ///
    /// Use this when you need a flattened, display-ready report of EVERY match's metadata at once
    /// (Signature, ContainingType, ContainingNamespace, ProjectName, DocCommentId, Accessibility,
    /// FilePath, Line, ContextSnippet) -- e.g. a "did you mean" hint or a solution-wide discovery
    /// listing. This is NOT obsolete and is not a duplicate of ResolveCandidates/
    /// ResolveCandidatesWithSemanticAsync: those two disambiguate down to ONE target declaration for
    /// a caller that already knows which symbol it wants; this method deliberately returns every
    /// match's data so the caller (or the agent reading the result) can compare them. If you only
    /// need to disambiguate to one target and act on it, use ResolveCandidates (syntax-only, no
    /// filePath needed) or ResolveCandidatesWithSemanticAsync (needs a solution-wide ISymbol)
    /// instead -- see docs/current/proposals/proposal_universal_symbol_resolver.md.
    /// </summary>
    public async Task<List<SymbolLocation>> LocateSymbolAsync(
        string symbolName,
        string symbolKind = "any",
        string? containingType = null,
        string? containingNamespace = null,
        string? projectName = null,
        FilePathWrapper filePath = default,
        bool exactMatch = true,
        bool includeTests = true,
        CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: _workspaceManager is ISolutionProvider-typed (~11 production
        // construction sites across the solution as of 2026-09-25, including AdvancedRefactoringTools.cs,
        // AdvancedRefactoringEngine.cs, DiscoveryEngine.cs, BasicRefactoringEngine.cs,
        // RefactoringSignatureTools.cs, RefactoringStructuralTools.cs, GenerationTools.cs -- widening
        // the constructor to IWorkspaceManager would force touching all of them). Every real
        // ISolutionProvider implementation (PersistentWorkspaceManager, FakeWorkspaceManager) also
        // implements IWorkspaceManager, so this cast is safe today. Cleanup target: widen the
        // constructor and drop this cast once SymbolNavigationEngine's caller list has been
        // consolidated. See docs/current/design/design_read_chokepoint.md.
        // A supplied filePath pins the search to one declaring file. Resolve it through the shared
        // document lookup (case-insensitive; a miss names the closest real paths) instead of comparing
        // strings per location: the old per-location compare was case-sensitive, so a caller path whose
        // casing differed from the loaded solution's filtered out every location and surfaced as a
        // misleading "Symbol not found in the solution". The solution is taken from the resolved
        // document, so both reads see one snapshot.
        Solution solution;
        string? scopedFilePath = null;
        if (filePath.Validated)
        {
            var scopeDocument = (await ((IWorkspaceReader)_workspaceManager).GetDocumentAsync(filePath, ReadSource.Committed, cancellationToken)).GetDocumentOrThrow();
            solution = scopeDocument.Project.Solution;
            scopedFilePath = scopeDocument.FilePath ?? scopeDocument.Name;
        }
        else
        {
            solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        }

        var searchProjects = projectName != null
            ? solution.Projects.Where(p => p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase))
            : solution.Projects;
        if (!includeTests && projectName == null && scopedFilePath == null)
        {
            searchProjects = solution.Projects.Where(p => !TestProjectDetector.IsTestProject(p));
        }

        var filter = symbolKind.ToLowerInvariant() switch
        {
            "type" => SymbolFilter.Type,
            "method" or "property" or "field" or "event" => SymbolFilter.Member,
            _ => SymbolFilter.TypeAndMember
        };

        var results = new ConcurrentBag<SymbolLocation>();
        // Written from Parallel.ForEachAsync below, so it must be a concurrent collection.
        var seen = new ConcurrentDictionary<string, byte>();

        var simpleName = symbolName.Contains('.')
            ? symbolName.Split('.').LastInOrder()
            : symbolName;

        await Parallel.ForEachAsync(searchProjects, async (project, cancellationToken) =>
        {
            Compilation? compilation = null;
            try
            {
                compilation = await project.GetCompilationAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "LocateSymbol: could not compile project '{Project}'", project.Name);
            }

            if (compilation == null)
            {
                return;
            }

            Func<string, bool> nameMatches = exactMatch
                ? n => n == simpleName
                : n => n.Contains(simpleName, StringComparison.OrdinalIgnoreCase);
            var declared = exactMatch
                ? compilation.GetSymbolsWithName(simpleName, filter, cancellationToken)
                : compilation.GetSymbolsWithName(nameMatches, filter, cancellationToken);
            var candidates = SyntaxTargetResolver.WithPositionalRecordProperties(compilation, declared, nameMatches, filter, cancellationToken);

            foreach (var symbol in candidates)
            {
                if (!MatchesKindFilter(symbol, symbolKind))
                {
                    continue;
                }

                if (symbolName.Contains('.') &&
                    !symbol.ToDisplayString().Contains(symbolName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (containingType != null && symbol.ContainingType?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) != containingType)
                {
                    continue;
                }

                if (containingNamespace != null && symbol.ContainingNamespace?.ToDisplayString() != containingNamespace)
                {
                    continue;
                }

                // Emit SymbolHandle once per symbol -> it's the same regardless of location.
                // Null for symbols that don't support it (e.g. locals, labels).
                var docCommentId = symbol.GetDocumentationCommentId();

                foreach (var location in symbol.Locations.Where(l => l.IsInSource))
                {
                    var filePath2 = location.SourceTree?.FilePath;
                    if (string.IsNullOrEmpty(filePath2))
                    {
                        continue;
                    }

                    if (scopedFilePath != null && !PathComparison.Comparer.Equals(scopedFilePath, filePath2))
                    {
                        continue;
                    }

                    var lineSpan = location.GetLineSpan();
                    var line = lineSpan.StartLinePosition.Line + 1;
                    var dedupeKey = filePath2 + ":" + line + ":" + symbol.ToDisplayString();
                    if (!seen.TryAdd(dedupeKey, 0))
                    {
                        continue;
                    }

                    // Build ContextSnippet from the source text -> the exact declaration line.
                    string? contextSnippet = null;
                    try
                    {
                        var sourceText = location.SourceTree?.GetText(cancellationToken);
                        if (sourceText != null && line <= sourceText.Lines.Count)
                        {
                            contextSnippet = sourceText.Lines[line - 1].ToString().Trim();
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogDebug(ex, "LocateSymbol: could not read source text for context snippet");
                    }

                    var sig = symbol switch
                    {
                        IMethodSymbol m => m.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat),
                        IPropertySymbol p => p.Type.ToDisplayString() + " " + p.ToDisplayString(),
                        IFieldSymbol f => f.Type.ToDisplayString() + " " + f.ToDisplayString(),
                        INamedTypeSymbol t => t.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat),
                        _ => symbol.ToDisplayString()
                    };

                    results.Add(new SymbolLocation(
                        FullyQualifiedName: symbol.ToDisplayString(),
                        SymbolName: symbol.Name,
                        SymbolKind: symbol.Kind.ToString(),
                        Signature: sig,
                        ContainingType: symbol.ContainingType?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                        ContainingNamespace: symbol.ContainingNamespace?.IsGlobalNamespace == true
                            ? null
                            : symbol.ContainingNamespace?.ToDisplayString(),
                        ProjectName: project.Name,
                        DocCommentId: docCommentId,
                        Accessibility: symbol.DeclaredAccessibility.ToString(),
                        FilePath: filePath2,
                        Line: line,
                        ContextSnippet: contextSnippet
                    ));
                }
            }
        }).ConfigureAwait(false);

        return results
            .OrderBy(r => r.ContainingNamespace)
            .ThenBy(r => r.ContainingType)
            .ThenBy(r => r.SymbolName)
            .ToList();
    }

    /// <summary>
    /// Returns true when symbol matches the caller-supplied symbolKind string.
    /// SymbolFilter handles coarse type vs member filtering; this handles the fine
    /// sub-kinds (method vs property vs field vs event) that SymbolFilter cannot express.
    /// </summary>
    private static bool MatchesKindFilter(ISymbol symbol, string symbolKind)
    {
        return symbolKind.ToLowerInvariant() switch
        {
            "type" => symbol is INamedTypeSymbol,
            "method" => symbol is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation },
            "property" => symbol is IPropertySymbol,
            "field" => symbol is IFieldSymbol,
            "event" => symbol is IEventSymbol,
            "class" => symbol is INamedTypeSymbol { TypeKind: TypeKind.Class },
            "interface" => symbol is INamedTypeSymbol { TypeKind: TypeKind.Interface },
            "record" => symbol is INamedTypeSymbol { IsRecord: true },
            "struct" => symbol is INamedTypeSymbol { TypeKind: TypeKind.Struct },
            "enum" => symbol is INamedTypeSymbol { TypeKind: TypeKind.Enum },
            "constructor" => symbol is IMethodSymbol { MethodKind: MethodKind.Constructor },
            "parameter" => symbol is IParameterSymbol,
            _ => true   // "any" or unrecognised - include everything
        };
    }

    public async Task<SymbolHoverInfo?> GetSymbolInfoAsync(FilePathWrapper filePath, string contextSnippet, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        ISymbol? symbol = await SnippetSymbolLocator.ResolveForInspectionAsync(document, contextSnippet, lineBefore, lineAfter, cancellationToken);
        if (symbol == null)
        {
            var text = await document.GetTextAsync(cancellationToken);
            // The lookup above already resolved this snippet, so this only fails when it returned early (no syntax root or
            // semantic model); the error then carries the candidate listing.
            if (!SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var snippetResult))
            {
                var formatted = SnippetErrorFormatter.Build(snippetResult, text, contextSnippet, "contextSnippet");
                return ErrorHoverInfo(formatted.Message) with { Facts = formatted.Facts };
            }

            var snippetMatch = snippetResult.Matches.ExactlyOne();

            var root = await document.GetSyntaxRootAsync(cancellationToken);
            if (root != null)
            {
                // The snippet matched, but at a node that is not a symbol: word it like the other wrong-node-kind sites.
                return ErrorHoverInfo(SnippetNodeKindError.Describe(text, root, snippetMatch, "symbol", "includes the identifier directly (e.g. the method name or property name)"), ToolErrorCode.NotFound);
            }

            return ErrorHoverInfo($"No symbol found at snippet '{contextSnippet}'. " +
                "Try a snippet that includes the identifier directly (e.g. the method name or property name).");
        }

        var location = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        int? symLine = null;
        string? symFile = null;
        if (location != null)
        {
            symFile = location.SourceTree?.FilePath;
            symLine = location.GetLineSpan().StartLinePosition.Line + 1;
        }

        string? docSummary = null;
        try
        {
            var docXml = symbol.GetDocumentationCommentXml(cancellationToken: cancellationToken);
            if (!string.IsNullOrWhiteSpace(docXml))
            {
                var match = System.Text.RegularExpressions.Regex.Match(docXml,
                    @"<summary>\s*(.*?)\s*</summary>",
                    System.Text.RegularExpressions.RegexOptions.Singleline);
                if (match.Success)
                {
                    docSummary = System.Text.RegularExpressions.Regex.Replace(
                        match.Groups[1].Value.Trim(), @"\s+", " ");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { }

        var modifiers = new List<string>();
        switch (symbol)
        {
            case IMethodSymbol ms:
                if (ms.IsStatic)
                {
                    modifiers.Add("static");
                }

                if (ms.IsAsync)
                {
                    modifiers.Add("async");
                }

                if (ms.IsVirtual)
                {
                    modifiers.Add("virtual");
                }

                if (ms.IsOverride)
                {
                    modifiers.Add("override");
                }

                if (ms.IsAbstract)
                {
                    modifiers.Add("abstract");
                }

                if (ms.IsSealed)
                {
                    modifiers.Add("sealed");
                }

                break;
            case INamedTypeSymbol ts:
                if (ts.IsStatic)
                {
                    modifiers.Add("static");
                }

                if (ts.IsAbstract)
                {
                    modifiers.Add("abstract");
                }

                if (ts.IsSealed)
                {
                    modifiers.Add("sealed");
                }

                break;
            case IPropertySymbol ps:
                if (ps.IsStatic)
                {
                    modifiers.Add("static");
                }

                if (ps.IsReadOnly)
                {
                    modifiers.Add("readonly");
                }

                if (ps.IsVirtual)
                {
                    modifiers.Add("virtual");
                }

                if (ps.IsOverride)
                {
                    modifiers.Add("override");
                }

                break;
            case IFieldSymbol fs:
                if (fs.IsStatic)
                {
                    modifiers.Add("static");
                }

                if (fs.IsReadOnly)
                {
                    modifiers.Add("readonly");
                }

                if (fs.IsConst)
                {
                    modifiers.Add("const");
                }

                break;
        }

        var fullSig = symbol switch
        {
            IMethodSymbol m => m.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat),
            IPropertySymbol p => p.Type.ToDisplayString() + " " + p.ToDisplayString(),
            IFieldSymbol f => f.Type.ToDisplayString() + " " + f.ToDisplayString(),
            ILocalSymbol l => l.Type.ToDisplayString() + " " + l.Name,
            IParameterSymbol p => p.Type.ToDisplayString() + " " + p.Name,
            INamedTypeSymbol t => t.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat),
            _ => symbol.ToDisplayString()
        };

        return new SymbolHoverInfo(
            Name: symbol.Name,
            Kind: symbol.Kind.ToString(),
            FullSignature: fullSig,
            ContainingType: symbol.ContainingType?.ToDisplayString(),
            ContainingNamespace: symbol.ContainingNamespace?.IsGlobalNamespace == true
                ? null : symbol.ContainingNamespace?.ToDisplayString(),
            Documentation: docSummary,
            Accessibility: symbol.DeclaredAccessibility.ToString(),
            DefinedInFile: symFile,
            DefinedAtLine: symLine,
            Modifiers: modifiers
        );
    }

    private static SymbolHoverInfo ErrorHoverInfo(string error, string? errorCode = null) =>
        new SymbolHoverInfo(
            Name: string.Empty,
            Kind: "Error",
            FullSignature: string.Empty,
            ContainingType: null,
            ContainingNamespace: null,
            Documentation: null,
            Accessibility: "Unknown",
            DefinedInFile: null,
            DefinedAtLine: null,
            Modifiers: new List<string>(),
            Error: error,
            ErrorCode: errorCode
        );

    public async Task<TypeLookupItems<ImplementationInfo>> FindAllImplementationsAsync(
        string typeName, string? projectName = null, string? containerName = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);

        var lookup = await TypeNameLookup.FindSingleAsync(solution, typeName, containerName, projectName, null, cancellationToken);
        var targetSymbol = lookup.Type;

        var results = new List<ImplementationInfo>();

        if (targetSymbol.TypeKind == TypeKind.Interface)
        {
            var implementations = await SymbolFinder.FindImplementationsAsync(targetSymbol, solution, null, cancellationToken);
            foreach (var impl in implementations)
            {
                var loc = impl.Locations.FirstOrDefault(l => l.IsInSource);
                var kind = impl is INamedTypeSymbol nts ? nts.TypeKind.ToString() : impl.Kind.ToString();
                results.Add(new ImplementationInfo(
                    TypeName: impl.ToDisplayString(),
                    FilePath: loc?.SourceTree?.FilePath,
                    Line: loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : null,
                    Kind: kind
                ));
            }
        }

        // Also find derived classes for both abstract and concrete base classes
        if (targetSymbol.TypeKind == TypeKind.Class)
        {
            var derived = await SymbolFinder.FindDerivedClassesAsync(targetSymbol, solution, null, cancellationToken);
            foreach (var d in derived)
            {
                if (results.Any(r => r.TypeName == d.ToDisplayString()))
                {
                    continue;
                }

                var loc = d.Locations.FirstOrDefault(l => l.IsInSource);
                results.Add(new ImplementationInfo(
                    TypeName: d.ToDisplayString(),
                    FilePath: loc?.SourceTree?.FilePath,
                    Line: loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : null,
                    Kind: d.TypeKind.ToString()
                ));
            }
        }

        return new TypeLookupItems<ImplementationInfo>(results, lookup.Selection);
    }

    public async Task<TypeLookupItems<TypeMemberDetail>> GetTypeMembersDetailAsync(
        string typeName, string? projectName = null, bool includeInherited = true, string? containerName = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);

        var lookup = await TypeNameLookup.FindSingleAsync(solution, typeName, containerName, projectName, null, cancellationToken);
        var typeSymbol = lookup.Type;

        var results = new List<TypeMemberDetail>();
        var seen = new HashSet<string>();

        // Enums never benefit from the inherited chain -> it's always System.Enum/System.ValueType
        // boilerplate (Parse, GetValues, ToString, ...) that drowns out the handful of values
        // callers actually asked about, so it's excluded regardless of includeInherited.
        var isEnum = typeSymbol.TypeKind == TypeKind.Enum;

        var typeChain = new List<(INamedTypeSymbol Type, bool IsTarget)> { (typeSymbol, true) };
        if (includeInherited && !isEnum)
        {
            var t = typeSymbol.BaseType;
            while (t != null && t.SpecialType != SpecialType.System_Object)
            {
                typeChain.Add((t, false));
                t = t.BaseType;
            }
        }

        foreach (var (type, isTarget) in typeChain)
        {
            foreach (var member in type.GetMembers().Where(m => !m.IsImplicitlyDeclared))
            {
                if (!isTarget && member.DeclaredAccessibility == Accessibility.Private)
                {
                    continue;
                }

                // Enum members are IFieldSymbols whose default signature (just "Type.Name") hides
                // the one thing callers usually want -> the ordinal/explicit value -> so surface it.
                var sig = isEnum && member is IFieldSymbol { HasConstantValue: true } enumField
                    ? $"{type.Name}.{member.Name} = {enumField.ConstantValue}"
                    : member.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                if (!seen.Add(member.Name + sig))
                {
                    continue;
                }

                var loc = member.Locations.FirstOrDefault(l => l.IsInSource);
                var isOverride = member switch
                {
                    IMethodSymbol m => m.IsOverride,
                    IPropertySymbol p => p.IsOverride,
                    IEventSymbol e => e.IsOverride,
                    _ => false
                };

                results.Add(new TypeMemberDetail(
                    Name: member.Name,
                    Kind: member.Kind.ToString(),
                    Signature: sig,
                    Accessibility: member.DeclaredAccessibility.ToString(),
                    IsInherited: !isTarget,
                    IsOverride: isOverride,
                    IsAbstract: member.IsAbstract,
                    IsStatic: member.IsStatic,
                    DefinedInType: isTarget ? null : type.ToDisplayString(),
                    FilePath: loc?.SourceTree?.FilePath,
                    Line: loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : null
                ));
            }
        }

        return new TypeLookupItems<TypeMemberDetail>(results, lookup.Selection);
    }

    public async Task<InterfaceCoverageResult> VerifyInterfaceCompletenessAsync(
        string interfaceName, string? projectName = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);

        var lookup = await TypeNameLookup.FindSingleAsync(solution, interfaceName, null, projectName, t => t.TypeKind == TypeKind.Interface, cancellationToken);
        var interfaceSymbol = lookup.Type;

        var interfaceMembers = interfaceSymbol.GetMembers()
            .Where(m => !m.IsImplicitlyDeclared)
            .ToList();

        var implementations = await SymbolFinder.FindImplementationsAsync(interfaceSymbol, solution, null, cancellationToken);

        var results = new List<InterfaceImplementorCoverage>();
        foreach (var impl in implementations.OfType<INamedTypeSymbol>())
        {
            var memberCoverage = interfaceMembers.Select(member =>
            {
                var implementation = impl.FindImplementationForInterfaceMember(member);
                return new InterfaceMemberCoverage(
                    MemberSignature: member.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                    IsImplemented: implementation != null
                );
            }).ToList();

            var loc = impl.Locations.FirstOrDefault(l => l.IsInSource);
            results.Add(new InterfaceImplementorCoverage(
                ImplementorName: impl.ToDisplayString(),
                FilePath: loc?.SourceTree?.FilePath,
                Line: loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : null,
                IsFullyComplete: memberCoverage.All(m => m.IsImplemented),
                Members: memberCoverage
            ));
        }

        return new InterfaceCoverageResult(results) { Selection = lookup.Selection };
    }

    // True for a C# keyword type or a type name found in a referenced assembly: FindExtensionMethodsAsync matches those by name.
    private static async Task<bool> IsReferencedTypeNameAsync(Solution solution, string typeName, CancellationToken cancellationToken)
    {
        var text = typeName.Trim();
        var cut = text.IndexOfAny(['<', '[', '?']);
        if (cut >= 0)
        {
            text = text[..cut];
        }

        if (SyntaxFacts.IsPredefinedType(SyntaxFacts.GetKeywordKind(text)))
        {
            return true;
        }

        var lastDot = text.LastIndexOf('.');
        var simpleName = text[(lastDot + 1)..];
        var namespaceName = lastDot < 0 ? null : text[..lastDot];
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation == null)
            {
                continue;
            }

            var pending = new Stack<INamespaceSymbol>();
            pending.Push(compilation.GlobalNamespace);
            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var current = pending.Pop();
                if (current.GetTypeMembers(simpleName).Any(t => t.DeclaringSyntaxReferences.IsEmpty)
                    && (namespaceName is null || current.ToDisplayString() == namespaceName))
                {
                    return true;
                }

                foreach (var nested in current.GetNamespaceMembers())
                {
                    pending.Push(nested);
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Extension methods applicable to the named type. A source type is resolved by the shared type lookup (and brings its
    /// base types and interfaces); a keyword or referenced-assembly type name is matched against receiver names as written.
    /// </summary>
    public async Task<TypeLookupItems<ExtensionMethodInfo>> FindExtensionMethodsAsync(
        string targetTypeName, string? projectName = null, string? containerName = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);

        var searchProjects = projectName != null
            ? solution.Projects.Where(p => p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase))
            : solution.Projects;

        var targetTypeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { targetTypeName };

        if (projectName != null && !searchProjects.Any())
        {
            throw new ToolNotFoundException(
                ProjectNotFoundDetail.Build(projectName, solution.Projects.Select(p => p.Name).ToList()),
                MissingTargetKinds.Project,
                projectName);
        }

        // The type may be declared outside the projects whose extension methods are listed, so the lookup spans the solution.
        TypeLookup? lookup = null;
        try
        {
            lookup = await TypeNameLookup.FindSingleAsync(solution, targetTypeName, containerName, null, null, cancellationToken);
        }
        catch (ToolNotFoundException ex) when (ex.Candidates is null && string.IsNullOrWhiteSpace(containerName))
        {
            if (!await IsReferencedTypeNameAsync(solution, targetTypeName, cancellationToken))
            {
                throw;
            }
        }

        if (lookup != null)
        {
            var typeSymbol = lookup.Type;
            targetTypeNames.Add(typeSymbol.Name);
            targetTypeNames.Add(typeSymbol.ToDisplayString());
            var bt = typeSymbol.BaseType;
            while (bt != null && bt.SpecialType != SpecialType.System_Object)
            {
                targetTypeNames.Add(bt.Name);
                targetTypeNames.Add(bt.ToDisplayString());
                bt = bt.BaseType;
            }
            foreach (var iface in typeSymbol.AllInterfaces)
            {
                targetTypeNames.Add(iface.Name);
                targetTypeNames.Add(iface.ToDisplayString());
            }
        }

        var results = new List<ExtensionMethodInfo>();
        var seen = new HashSet<string>();

        foreach (var project in searchProjects)
        {
            foreach (var document in project.Documents)
            {
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                if (root == null)
                {
                    continue;
                }

                // Syntax-level pre-filter: only look at static classes
                var staticClasses = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                    .Where(c => c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
                    .ToList();

                bool hasExtMethods = false;
                foreach (var classDecl in staticClasses)
                {
                    foreach (var method in classDecl.Members.OfType<MethodDeclarationSyntax>()
                        .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                            && m.ParameterList.Parameters.Count > 0
                            && m.ParameterList.Parameters[0].Modifiers.Any(mod => mod.IsKind(SyntaxKind.ThisKeyword))))
                    {
                        // Check receiver type name against our set before loading semantic model
                        var receiverTypeSyntax = method.ParameterList.Parameters[0].Type?.ToString() ?? "";
                        var receiverSimpleName = receiverTypeSyntax.Split('.').LastInOrder().Split('<').FirstInOrder();
                        if (!targetTypeNames.Contains(receiverSimpleName) && !targetTypeNames.Contains(receiverTypeSyntax))
                        {
                            continue;
                        }

                        hasExtMethods = true;
                        break;
                    }
                    if (hasExtMethods)
                    {
                        break;
                    }
                }

                if (!hasExtMethods)
                {
                    continue;
                }

                // Load semantic model only for documents that have matching extension methods
                var model = await document.GetSemanticModelAsync(cancellationToken);
                if (model == null)
                {
                    continue;
                }

                foreach (var classDecl in staticClasses)
                {
                    foreach (var method in classDecl.Members.OfType<MethodDeclarationSyntax>()
                        .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                            && m.ParameterList.Parameters.Count > 0
                            && m.ParameterList.Parameters[0].Modifiers.Any(mod => mod.IsKind(SyntaxKind.ThisKeyword))))
                    {
                        var methodSymbol = model.GetDeclaredSymbol(method, cancellationToken) as IMethodSymbol;
                        if (methodSymbol == null || !methodSymbol.IsExtensionMethod)
                        {
                            continue;
                        }

                        var receiverType = methodSymbol.Parameters[0].Type;
                        if (!targetTypeNames.Contains(receiverType.Name) &&
                            !targetTypeNames.Contains(receiverType.ToDisplayString()))
                        {
                            continue;
                        }

                        var sig = methodSymbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                        if (!seen.Add(sig))
                        {
                            continue;
                        }

                        var loc = methodSymbol.Locations.FirstOrDefault(l => l.IsInSource);
                        results.Add(new ExtensionMethodInfo(
                            MethodName: methodSymbol.Name,
                            Signature: sig,
                            DefiningClass: classDecl.Identifier.Text,
                            DefiningNamespace: methodSymbol.ContainingNamespace?.IsGlobalNamespace == true
                                ? "" : methodSymbol.ContainingNamespace?.ToDisplayString() ?? "",
                            FilePath: loc?.SourceTree?.FilePath,
                            Line: loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : null
                        ));
                    }
                }
            }
        }

        return new TypeLookupItems<ExtensionMethodInfo>(results, lookup?.Selection);
    }

    public async Task<List<ReadonlyFieldCandidate>> FindReadonlyFieldCandidatesAsync(
        FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (root == null)
        {
            return new List<ReadonlyFieldCandidate>();
        }

        var results = new List<ReadonlyFieldCandidate>();

        foreach (var classDecl in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var candidates = classDecl.Members
                .OfType<FieldDeclarationSyntax>()
                .Where(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)) &&
                    !f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)) &&
                    !f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)) &&
                    !f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword)))
                .SelectMany(f => f.Declaration.Variables.Select(v => (Field: f, Name: v.Identifier.Text)))
                .ToList();

            foreach (var (field, name) in candidates)
            {
                var assignedOutsideCtor = classDecl.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Any(a =>
                    {
                        var refName = a.Left switch
                        {
                            IdentifierNameSyntax id => id.Identifier.Text,
                            MemberAccessExpressionSyntax ma when ma.Expression is ThisExpressionSyntax
                                => ma.Name.Identifier.Text,
                            _ => null
                        };
                        return refName == name &&
                               !a.Ancestors().OfType<ConstructorDeclarationSyntax>().Any();
                    });

                if (!assignedOutsideCtor)
                {
                    results.Add(new ReadonlyFieldCandidate(
                        ClassName: classDecl.Identifier.Text,
                        FieldName: name,
                        FieldType: field.Declaration.Type.ToString(),
                        Line: field.GetLocation().GetLineSpan().StartLinePosition.Line + 1
                    ));
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Returns the namespaces already in scope in a file without qualification -> its own declared
    /// namespace plus every `using` directive local to the file and every `global using` anywhere
    /// in the containing project. Intended for CS0103 triage: a candidate symbol whose namespace is
    /// already in this set cannot be fixed by adding a `using`, so the real problem is a missing
    /// qualifier, accessibility, or a genuinely different symbol. A file declaring several different
    /// namespaces has no single own namespace, so DeclaredNamespace is null for it.
    /// </summary>
    public async Task<FileUsingContext?> GetFileUsingContextAsync(
        FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);
        if (document == null)
        {
            return null;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (root == null)
        {
            return null;
        }

        var declaredNames = root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>()
            .Select(n => n.Name.ToString())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        // Never one of several: code in one of them does not see the others unqualified.
        string? declaredNamespace = declaredNames is [var onlyName] ? onlyName : null;

        var namespaces = new HashSet<string>(StringComparer.Ordinal);

        void CollectUsings(CompilationUnitSyntax compilationUnit, bool globalOnly)
        {
            foreach (var usingDirective in compilationUnit.Usings)
            {
                if (usingDirective.Alias != null || usingDirective.StaticKeyword != default)
                {
                    continue;
                }

                var isGlobal = usingDirective.GlobalKeyword != default;
                if (globalOnly && !isGlobal)
                {
                    continue;
                }

                namespaces.Add(usingDirective.Name?.ToString() ?? usingDirective.NamespaceOrType.ToString());
            }
        }

        CollectUsings(root, globalOnly: false);

        if (document.Project.CompilationOptions != null)
        {
            foreach (var otherDocument in document.Project.Documents)
            {
                if (otherDocument.Id == document.Id)
                {
                    continue;
                }

                if (await otherDocument.GetSyntaxRootAsync(cancellationToken) is CompilationUnitSyntax otherRoot)
                {
                    CollectUsings(otherRoot, globalOnly: true);
                }
            }
        }

        return new FileUsingContext(declaredNamespace, namespaces.ToList());
    }

    /// <summary>
    /// Returns the simple name of the type declaration enclosing the given source position, or
    /// null if the position isn't inside any type (e.g. top-level statements) or the document
    /// can't be found. Intended for CS0122 triage: naming the caller's enclosing type turns
    /// "inaccessible due to its protection level" into a concrete "accessible from X" instruction
    /// without needing full caller-method resolution.
    /// </summary>
    public async Task<string?> GetEnclosingTypeNameAsync(
        FilePathWrapper filePath, int line, int column, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);
        if (document == null)
        {
            return null;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var text = await document.GetTextAsync(cancellationToken);
        if (root == null || line < 1 || line > text.Lines.Count)
        {
            return null;
        }

        var position = text.Lines[line - 1].Start + Math.Max(0, column - 1);
        var token = root.FindToken(Math.Min(position, root.FullSpan.End));
        return token.Parent?.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text;
    }

    /// <summary>
    /// Returns the names of the symbols in scope at the given source position (locals, members of the enclosing types,
    /// members imported by <c>using static</c>, types of imported namespaces), as the semantic model's LookupSymbols sees
    /// them. Intended for the CS0103 closest-name hint. Reads the committed model, which may not contain the pending
    /// edit, so the position is best effort: it is clamped into the document and still lands in the same member in the
    /// common case of a one-line edit. Returns an empty list when the document cannot be found.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetNamesInScopeAsync(
        FilePathWrapper filePath, int line, int column, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);
        if (document == null)
        {
            return [];
        }

        var text = await document.GetTextAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (semanticModel == null || line < 1 || line > text.Lines.Count)
        {
            return [];
        }

        var position = Math.Min(text.Lines[line - 1].Start + Math.Max(0, column - 1), text.Length);
        return semanticModel.LookupSymbols(position)
            .Where(s => !s.IsImplicitlyDeclared && s.Name.Length > 0)
            .Select(s => s.Name)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Resolves the one method declaration a call-graph request targets. With a contextSnippet (or lineBefore/lineAfter) the
    /// shared snippet resolver selects the overload, and a snippet that matches none or several throws the usual snippet error.
    /// Without one, a name with several declarations (an interface member and its implementation included) throws
    /// ToolAmbiguousMatchException carrying a candidate row per declaration. Returns null when no method has that name.
    /// </summary>
    private static MethodDeclarationSyntax? ResolveCallGraphMethod(SyntaxNode root, SourceText sourceText, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken)
    {
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
            .Where(c => c.Kind == CandidateKind.Method).ToList();
        return ResolveCallGraphMethod(candidates, sourceText, methodName, contextSnippet, lineBefore, lineAfter);
    }

    /// <summary>
    /// Candidate-list form of <c>ResolveCallGraphMethod</c> (public so the tree direction in Engines.Advanced shares it): the caller
    /// supplies the method candidates already filtered (for example by class); <paramref name="methodName"/> only names the target in the refusal.
    /// </summary>
    public static MethodDeclarationSyntax? ResolveCallGraphMethod(List<SyntaxNodeCandidate> candidates, SourceText sourceText, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter)
    {
        if (!string.IsNullOrWhiteSpace(contextSnippet) || !string.IsNullOrWhiteSpace(lineBefore) || !string.IsNullOrWhiteSpace(lineAfter))
        {
            return SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
                (c, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(c, matches, failureMode))?.Node as MethodDeclarationSyntax;
        }

        return NameTargetLookup.RequireSingle(candidates.Select(c => c.Node).OfType<MethodDeclarationSyntax>().ToList(), "Method", methodName);
    }

    public async Task<CallGraphNode> GetCallGraphAsync(
        FilePathWrapper filePath,
        string methodName,
        int maxDepth = 3,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);

        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new ToolInvalidArgumentException($"Syntax root is unavailable for '{filePath}'; the file did not parse.");
        }

        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model == null)
        {
            throw new ToolInvalidArgumentException($"Semantic model is unavailable for '{filePath}'; the file could not be analysed.");
        }

        var methodDecl = ResolveCallGraphMethod(root, await document.GetTextAsync(cancellationToken), methodName, contextSnippet, lineBefore, lineAfter, cancellationToken);
        if (methodDecl == null)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        var methodSymbol = model.GetDeclaredSymbol(methodDecl, cancellationToken) as IMethodSymbol;
        if (methodSymbol == null)
        {
            throw new ToolNotFoundException($"Method '{methodName}' in '{filePath}' has no resolvable symbol. Next: {ToolCallHint.Call("GetFileOutline", ("filePath", filePath))} to confirm the method declaration.", MissingTargetKinds.Method, methodName);
        }

        var visited = new HashSet<string>();
        return await BuildCallGraphNodeAsync(methodSymbol, solution, 0, maxDepth, visited, cancellationToken);
    }

    private async Task<CallGraphNode> BuildCallGraphNodeAsync(
        IMethodSymbol method,
        Solution solution,
        int depth,
        int maxDepth,
        HashSet<string> visited,
        CancellationToken cancellationToken = default)
    {
        var loc = method.Locations.FirstInOrderOrDefault(l => l.IsInSource);
        var filePath = loc?.SourceTree?.FilePath;
        var line = loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : (int?)null;

        var node = new CallGraphNode(
            MethodName: method.Name,
            ContainingType: method.ContainingType?.ToDisplayString() ?? string.Empty,
            FilePath: filePath,
            Line: line,
            Callees: new List<CallGraphNode>()
        );

        var fullKey = method.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
            + "@" + (filePath ?? string.Empty) + ":" + (line?.ToString() ?? "?");

        if (depth >= maxDepth || !visited.Add(fullKey))
        {
            return node;
        }

        var syntaxRef = method.DeclaringSyntaxReferences.FirstInOrderOrDefault();
        if (syntaxRef == null)
        {
            return node;
        }

        var syntax = await syntaxRef.GetSyntaxAsync(cancellationToken);
        SyntaxNode? body = syntax switch
        {
            MethodDeclarationSyntax mds => (SyntaxNode?)mds.Body ?? mds.ExpressionBody,
            LocalFunctionStatementSyntax lfs => (SyntaxNode?)lfs.Body ?? lfs.ExpressionBody,
            _ => null
        };
        if (body == null)
        {
            return node;
        }

        Document? methodDoc = null;
        if (filePath != null)
        {
            methodDoc = DocumentLookup.FindDocumentOrNull(solution, filePath);
        }
        if (methodDoc == null)
        {
            return node;
        }

        var model = await methodDoc.GetSemanticModelAsync(cancellationToken);
        if (model == null)
        {
            return node;
        }

        var seenCallees = new HashSet<string>();
        foreach (var invocation in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var si = model.GetSymbolInfo(invocation, cancellationToken);
            // A call that binds to several candidates names none of them, so it is left out rather than guessed.
            var callee = si.Symbol as IMethodSymbol
                ?? (si.CandidateSymbols is [var onlyCandidate] ? onlyCandidate as IMethodSymbol : null);
            if (callee == null)
            {
                continue;
            }

            if (!callee.Locations.Any(l => l.IsInSource))
            {
                continue;
            }

            var calleeKey = callee.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            if (!seenCallees.Add(calleeKey))
            {
                continue; // deduplicate at this level
            }

            var calleeNode = await BuildCallGraphNodeAsync(callee, solution, depth + 1, maxDepth, visited, cancellationToken);
            node.Callees.Add(calleeNode);
        }

        return node;
    }

    public async Task<ReverseCallGraphNode> GetReverseCallGraphAsync(
        FilePathWrapper filePath,
        string methodName,
        int maxDepth = 3,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);

        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new ToolInvalidArgumentException($"Syntax root is unavailable for '{filePath}'; the file did not parse.");
        }

        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model == null)
        {
            throw new ToolInvalidArgumentException($"Semantic model is unavailable for '{filePath}'; the file could not be analysed.");
        }

        var methodDecl = ResolveCallGraphMethod(root, await document.GetTextAsync(cancellationToken), methodName, contextSnippet, lineBefore, lineAfter, cancellationToken);
        if (methodDecl == null)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        var methodSymbol = model.GetDeclaredSymbol(methodDecl, cancellationToken) as IMethodSymbol;
        if (methodSymbol == null)
        {
            throw new ToolNotFoundException($"Method '{methodName}' in '{filePath}' has no resolvable symbol. Next: {ToolCallHint.Call("GetFileOutline", ("filePath", filePath))} to confirm the method declaration.", MissingTargetKinds.Method, methodName);
        }

        var visited = new HashSet<string>();
        return await BuildReverseCallGraphNodeAsync(methodSymbol, solution, 0, maxDepth, visited, cancellationToken);
    }

    private async Task<ReverseCallGraphNode> BuildReverseCallGraphNodeAsync(
        IMethodSymbol method,
        Solution solution,
        int depth,
        int maxDepth,
        HashSet<string> visited,
        CancellationToken cancellationToken = default)
    {
        var loc = method.Locations.FirstOrDefault(l => l.IsInSource);
        var filePath = loc?.SourceTree?.FilePath;
        var line = loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : (int?)null;

        var node = new ReverseCallGraphNode(
            MethodName: method.Name,
            ContainingType: method.ContainingType?.ToDisplayString() ?? string.Empty,
            FilePath: filePath,
            Line: line,
            Callers: new List<ReverseCallGraphNode>()
        );

        var fullKey = method.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
            + "@" + (filePath ?? string.Empty) + ":" + (line?.ToString() ?? "?");

        if (depth >= maxDepth || !visited.Add(fullKey))
        {
            return node;
        }

        // Search direct references to this method AND any corresponding interface method declarations.
        // This ensures callers that use the interface type (e.g. IService.Method()) are included.
        var allReferences = new List<ReferencedSymbol>(
            await SymbolFinder.FindReferencesAsync(method, solution, cancellationToken));

        var containingType = method.ContainingType;
        if (containingType != null)
        {
            foreach (var iface in containingType.AllInterfaces)
            {
                foreach (var ifaceMethod in iface.GetMembers(method.Name).OfType<IMethodSymbol>())
                {
                    var impl = containingType.FindImplementationForInterfaceMember(ifaceMethod) as IMethodSymbol;
                    if (impl != null && SymbolEqualityComparer.Default.Equals(impl.OriginalDefinition, method.OriginalDefinition))
                    {
                        var ifaceRefs = await SymbolFinder.FindReferencesAsync(ifaceMethod, solution, cancellationToken);
                        allReferences.AddRange(ifaceRefs);
                    }
                }
            }
        }

        var seenCallers = new HashSet<string>();

        foreach (var referencedSymbol in allReferences)
        {
            foreach (var location in referencedSymbol.Locations)
            {
                if (!location.Location.IsInSource)
                {
                    continue;
                }

                var refTree = location.Location.SourceTree;
                if (refTree == null)
                {
                    continue;
                }

                var refDoc = solution.GetDocument(refTree);
                if (refDoc == null)
                {
                    continue;
                }

                var refModel = await refDoc.GetSemanticModelAsync(cancellationToken);
                if (refModel == null)
                {
                    continue;
                }

                var pos = location.Location.SourceSpan.Start;
                var callerSymbol = refModel.GetEnclosingSymbol(pos, cancellationToken) as IMethodSymbol;
                if (callerSymbol == null)
                {
                    continue;
                }

                if (!callerSymbol.Locations.Any(l => l.IsInSource))
                {
                    continue;
                }

                var callerKey = callerSymbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                if (!seenCallers.Add(callerKey))
                {
                    continue;
                }

                var callerNode = await BuildReverseCallGraphNodeAsync(callerSymbol, solution, depth + 1, maxDepth, visited, cancellationToken);
                node.Callers.Add(callerNode);
            }
        }

        return node;
    }

    /// <summary>
    /// Finds all call sites (references) to a symbol in the solution.
    /// symbolName: the member name to search for. contextSnippet: optional verbatim substring
    /// of the declaration to disambiguate overloads (e.g. the method signature line).
    /// Returns one CallerInfo per call site with the enclosing method, file, line, and code snippet.
    ///
    /// filePath is optional. When omitted, the symbol is resolved by name across the solution. A name that stands for
    /// several unrelated declarations is refused as ambiguous; one override/implementation family is one target.
    /// Supply filePath to pin the resolution to a specific declaring file.
    /// containingType optionally narrows to the declarations whose containing chain matches it.
    /// Unlike FindCallersWithTargetAsync, call sites of the whole family are kept even when containingType or
    /// contextSnippet selected one member, because callers of this method ask whether a member is in use.
    /// </summary>
    // Only tests call this and FindImplementationsForMemberAsync. Kept: those BugFixTests cases are the engine-level
    // coverage of by-name target resolution that the WithTarget members share.
    // TODO: repoint the BugFixTests cases to the WithTarget members, then remove FindCallersAsync and FindImplementationsForMemberAsync
    public async Task<List<CallerInfo>> FindCallersAsync(
        string? filePath,
        string symbolName,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        string? containingType = null,
        CancellationToken cancellationToken = default)
        => (await SearchCallersAsync(new UsageTargetQuery(filePath, symbolName, contextSnippet, lineBefore, lineAfter, containingType, UsageTargetPurpose.Callers), narrowToTarget: false, cancellationToken)).Items.ToList();

    /// <summary>
    /// The call sites together with the resolved target and solution snapshot, so a caller can ask follow-up questions about
    /// the same symbol (for example its construction sites) without resolving the name a second time. A containingType or
    /// contextSnippet selection keeps only the target's own references and counts the hidden family call sites.
    /// </summary>
    public Task<UsageSearchHits<CallerInfo>> FindCallersWithTargetAsync(
        string? filePath,
        string symbolName,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        string? containingType = null,
        CancellationToken cancellationToken = default,
        bool includeTests = true,
        string? signatureEntry = null,
        SymbolKindFilter symbolKind = SymbolKindFilter.any)
        => SearchCallersAsync(
            new UsageTargetQuery(filePath, symbolName, contextSnippet, lineBefore, lineAfter, containingType, UsageTargetPurpose.Callers) { IncludeTests = includeTests, SignatureEntry = signatureEntry, SymbolKind = symbolKind },
            narrowToTarget: true,
            cancellationToken);

    private async Task<UsageSearchHits<CallerInfo>> SearchCallersAsync(UsageTargetQuery query, bool narrowToTarget, CancellationToken cancellationToken)
    {
        var target = await _resolver.ResolveAsync(query, cancellationToken);
        var solution = target.Solution;
        var symbol = target.Symbol;

        if (symbol == null)
        {
            var missDetail = await DescribeSymbolMissInSolutionAsync(solution, query.SymbolName, "callers", cancellationToken, _isCallable);
            throw new ToolNotFoundException(
                $"symbolName '{query.SymbolName}' could not be resolved anywhere in the solution" +
                (query.ContextSnippet != null ? " with the supplied contextSnippet" : "") + ". " +
                "The lookup never ran, so this is not a zero-references result. " + missDetail, MissingTargetKinds.Symbol, missingTargetName: query.SymbolName);
        }

        IEnumerable<ReferencedSymbol> references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        var hiddenCount = 0;
        IReadOnlyList<string> hiddenMembers = [];
        if (narrowToTarget && target.ExplicitlySelected)
        {
            (references, hiddenCount, hiddenMembers) = UsageTargetResolver.FilterToTarget(references, symbol, query.IncludeTests);
        }

        var results = new List<CallerInfo>();
        await AddCallerRowsAsync(references, solution, new HashSet<string>(), results, cancellationToken);

        return new UsageSearchHits<CallerInfo>(results, target, hiddenCount, hiddenMembers);
    }

    // One row per referencing file line; seen carries the lines already listed across several searches.
    private static async Task AddCallerRowsAsync(
        IEnumerable<ReferencedSymbol> references, Solution solution, HashSet<string> seen, List<CallerInfo> results, CancellationToken cancellationToken)
    {
        foreach (var refGroup in references)
        {
            foreach (var location in refGroup.Locations)
            {
                if (!location.Location.IsInSource)
                {
                    continue;
                }

                var refTree = location.Location.SourceTree;
                if (refTree == null)
                {
                    continue;
                }

                var refDoc = solution.GetDocument(refTree);
                if (refDoc == null)
                {
                    continue;
                }

                var refModel = await refDoc.GetSemanticModelAsync(cancellationToken);
                if (refModel == null)
                {
                    continue;
                }

                var pos = location.Location.SourceSpan.Start;
                var enclosing = refModel.GetEnclosingSymbol(pos, cancellationToken);
                if (enclosing == null)
                {
                    continue;
                }

                // An object-creation or return-type reference inside an expression-bodied member sits on the type's
                // declaration line, so GetEnclosingSymbol reports the type; attribute the nearest member instead.
                if (enclosing is INamedTypeSymbol)
                {
                    var refNode = refTree.GetRoot(cancellationToken).FindNode(location.Location.SourceSpan);
                    var memberSyntax = refNode.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault();
                    var memberSymbol = memberSyntax switch
                    {
                        FieldDeclarationSyntax field => refModel.GetDeclaredSymbol(field.Declaration.Variables[0], cancellationToken),
                        EventFieldDeclarationSyntax evt => refModel.GetDeclaredSymbol(evt.Declaration.Variables[0], cancellationToken),
                        null => null,
                        _ => refModel.GetDeclaredSymbol(memberSyntax, cancellationToken),
                    };
                    enclosing = memberSymbol ?? enclosing;
                }

                var lineSpan = location.Location.GetLineSpan();
                var line = lineSpan.StartLinePosition.Line + 1;

                var key = $"{refTree.FilePath}:{line}";
                if (!seen.Add(key))
                {
                    continue;
                }

                var sourceText = await refDoc.GetTextAsync(cancellationToken);
                var lineText = line <= sourceText.Lines.Count
                    ? sourceText.Lines[line - 1].ToString().Trim()
                    : string.Empty;

                results.Add(new CallerInfo(
                    CallerMethod: enclosing.Name,
                    CallerType: enclosing.ContainingType?.Name ?? string.Empty,
                    FilePath: refTree.FilePath ?? string.Empty,
                    Line: line,
                    CodeSnippet: lineText
                ));
            }
        }
    }

    /// <summary>
    /// The call sites, across the whole override/implementation family, of every symbol the declaration at declarationSpan
    /// declares. For a caller that has already resolved the declaration and asks whether it is in use.
    /// </summary>
    public async Task<List<CallerInfo>> FindCallersOfDeclarationAsync(
        FilePathWrapper filePath, TextSpan declarationSpan, CancellationToken cancellationToken = default)
    {
        var (solution, symbols) = await _resolver.ResolveDeclaredSymbolsAsync(filePath, declarationSpan, cancellationToken);
        var results = new List<CallerInfo>();
        var seen = new HashSet<string>();
        foreach (var symbol in symbols)
        {
            var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
            await AddCallerRowsAsync(references, solution, seen, results, cancellationToken);
        }

        return results;
    }

    /// <summary>
    /// The implementations of every symbol the declaration at declarationSpan declares; empty for a symbol that cannot be
    /// implemented or overridden.
    /// </summary>
    public async Task<List<ImplementationInfo>> FindImplementationsOfDeclarationAsync(
        FilePathWrapper filePath, TextSpan declarationSpan, CancellationToken cancellationToken = default)
    {
        var (solution, symbols) = await _resolver.ResolveDeclaredSymbolsAsync(filePath, declarationSpan, cancellationToken);
        var results = new List<ImplementationInfo>();
        foreach (var symbol in symbols.Where(CanHaveImplementations))
        {
            results.AddRange(await CollectImplementationsAsync(symbol, solution, cancellationToken));
        }

        return results.Distinct().ToList();
    }

    // A type is implementable when something can derive from / implement it: an interface, an abstract class or any
    // non-sealed, non-static class. A member needs to be abstract, virtual, an override or an interface member.
    private static bool CanHaveImplementations(ISymbol symbol)
        => symbol is INamedTypeSymbol namedTarget
            ? namedTarget.TypeKind is TypeKind.Class or TypeKind.Interface && !namedTarget.IsSealed && !namedTarget.IsStatic
            : symbol.IsAbstract || symbol.IsVirtual || symbol.IsOverride
                || symbol.ContainingType?.TypeKind == TypeKind.Interface;

    private static async Task<List<ImplementationInfo>> CollectImplementationsAsync(ISymbol symbol, Solution solution, CancellationToken cancellationToken)
    {
        IEnumerable<ISymbol> implementations = await SymbolFinder.FindImplementationsAsync(symbol, solution, null, cancellationToken);

        // FindImplementationsAsync returns nothing for the overrides of a class member, so a virtual or abstract
        // method/property/event (or an override that is itself overridden) would read as zero implementations
        // with derived overrides present. Union in its overrides (FindOverridesAsync is transitive).
        if (symbol is IMethodSymbol or IPropertySymbol or IEventSymbol
            && symbol.ContainingType is { TypeKind: TypeKind.Class }
            && (symbol.IsVirtual || symbol.IsAbstract || symbol.IsOverride))
        {
            var overrides = await SymbolFinder.FindOverridesAsync(symbol, solution, null, cancellationToken);
            implementations = implementations.Concat(overrides).Distinct(SymbolEqualityComparer.Default).ToList();
        }

        // SymbolFinder.FindImplementationsAsync only finds interface implementers and returns nothing for a
        // class symbol, so an abstract/non-sealed class would read as "confirmed zero implementations" even
        // with derived classes present. Union in the transitive derived classes for a class target.
        if (symbol is INamedTypeSymbol { TypeKind: TypeKind.Class } classTarget)
        {
            var derived = await SymbolFinder.FindDerivedClassesAsync(classTarget, solution, true, null, cancellationToken);
            implementations = implementations.Concat(derived).Distinct(SymbolEqualityComparer.Default).ToList();
        }

        var results = new List<ImplementationInfo>();
        foreach (var impl in implementations)
        {
            var loc = impl.Locations.FirstOrDefault(l => l.IsInSource);
            results.Add(new ImplementationInfo(
                TypeName: impl.ToDisplayString(),
                FilePath: loc?.SourceTree?.FilePath,
                Line: loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : null,
                Kind: impl.Kind.ToString()
            ));
        }

        return results;
    }

    /// <summary>
    /// FindImplementationsForMemberAsync that also returns the resolved target, so a caller can name it. familyAsOneTarget
    /// applies the override/implementation family rule (the implementations half of a references search).
    /// </summary>
    public async Task<UsageSearchHits<ImplementationInfo>> FindImplementationsWithTargetAsync(
        string? filePath,
        string symbolName,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        string? containingType = null,
        CancellationToken cancellationToken = default,
        bool includeTests = true,
        bool familyAsOneTarget = false,
        string? signatureEntry = null,
        SymbolKindFilter symbolKind = SymbolKindFilter.any)
    {
        var query = new UsageTargetQuery(filePath, symbolName, contextSnippet, lineBefore, lineAfter, containingType, UsageTargetPurpose.Implementations)
        {
            IncludeTests = includeTests,
            FamilyIsOneTarget = familyAsOneTarget,
            SignatureEntry = signatureEntry,
            SymbolKind = symbolKind,
        };
        var target = await _resolver.ResolveAsync(query, cancellationToken);
        var solution = target.Solution;
        var symbol = target.Symbol;
        var scopedResolutionFailure = target.ScopedResolutionFailure;

        if (symbol == null)
        {
            var missDetail = target.FailureNamesCandidates
                ? string.Empty
                : await DescribeSymbolMissInSolutionAsync(solution, symbolName, "implementations", cancellationToken, _isCallable, wholeSolutionMiss: scopedResolutionFailure == null);
            throw new ToolNotFoundException(
                "FindImplementations: " + (scopedResolutionFailure ??
                    ($"symbolName '{symbolName}' could not be resolved anywhere in the solution" +
                    (contextSnippet != null ? " with the supplied contextSnippet" : "") + ".")) +
                " The lookup never ran, so this is not a zero-implementations result. " + missDetail, MissingTargetKinds.Symbol, missingTargetName: symbolName) { Facts = target.Facts };
        }

        // The resolved symbol may still be structurally incapable of having implementations - e.g.
        // the eligibility filter found no abstract/virtual/override/interface candidate at all and kept a
        // concrete one. SymbolFinder.FindImplementationsAsync
        // would silently return an empty list for such a symbol, indistinguishable from a genuine
        // "confirmed zero implementations" answer -> detect it up front and say so explicitly instead.
        //
        // Scoped to the by-name path only (filePath blank): when the caller supplies filePath, they
        // pinned resolution to one specific declaration themselves, so a concrete/non-virtual method
        // with zero implementations is a trustworthy, non-ambiguous "confirmed zero" answer, not a
        // symptom of the wrong-candidate disambiguation problem this check exists to catch.
        var skipStructuralCheck = !string.IsNullOrWhiteSpace(filePath);
        var isImplementable = CanHaveImplementations(symbol);
        // Type eligibility applies on every path, including filePath: a type resolved from the named
        // file is just as unable to have implementations when sealed/static/struct/enum/delegate.
        // skipStructuralCheck only relaxes the member check below (a pinned concrete member is a
        // trustworthy "confirmed zero" answer), not the type check.
        if (!isImplementable && symbol is INamedTypeSymbol ineligibleType)
        {
            throw new ToolTargetIneligibleException(
                $"FindImplementations: symbolName '{symbolName}' resolved to {DescribeKind(ineligibleType)} " +
                $"'{ineligibleType.ToDisplayString()}', which is sealed, static or not a class/interface - nothing can " +
                "derive from or implement it, so this is NOT a confirmed zero-implementations result for any " +
                "other symbol of that name. For usages of the type itself use references with kind callers.");
        }

        if (!skipStructuralCheck && !isImplementable)
        {
            throw new ToolTargetIneligibleException(
                $"FindImplementations: symbolName '{symbolName}' resolved to {symbol.Kind} " +
                $"'{symbol.ToDisplayString()}' on {symbol.ContainingType?.TypeKind.ToString().ToLowerInvariant() ?? "an unknown container"} " +
                $"'{symbol.ContainingType?.Name ?? "?"}', which is concrete, non-virtual, and not an interface " +
                "member - it is structurally incapable of having implementations, so this is NOT a confirmed " +
                "zero-implementations result. If you meant the interface/virtual declaration this member " +
                "implements or overrides, disambiguate with contextSnippet or filepath pointing at that " +
                $"declaration specifically, or call {ToolCallHint.Call("Search", ("mode", "symbol"), ("exactMatch", "true"))} first to see every " +
                $"same-named candidate ('{symbolName}') with its containing type and kind.");
        }

        var results = await CollectImplementationsAsync(symbol, solution, cancellationToken);
        return new UsageSearchHits<ImplementationInfo>(results, target, 0, []);
    }

    /// <summary>
    /// Finds all implementations of an interface member or virtual/abstract method in the solution.
    /// Unlike the built-in find_implementations (which requires line numbers), this uses symbolName
    /// with an optional contextSnippet to locate the symbol without coordinates.
    /// Returns ImplementationInfo with type name, file, line, and kind.
    ///
    /// filePath is optional. When omitted, the symbol is resolved by name across the solution.
    /// Supply filePath to pin resolution to a specific declaring file.
    /// containingType optionally narrows to the declarations whose containing chain matches it.
    /// </summary>
    public async Task<List<ImplementationInfo>> FindImplementationsForMemberAsync(
        string? filePath,
        string symbolName,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        string? containingType = null,
        CancellationToken cancellationToken = default,
        bool includeTests = true)
        => (await FindImplementationsWithTargetAsync(filePath, symbolName, contextSnippet, lineBefore, lineAfter, containingType, cancellationToken, includeTests)).Items.ToList();

    /// <summary>
    /// Traces a variable's full lifetime from declaration through every read, write, and capture
    /// across all code paths (loops, conditionals, try/catch) in the enclosing method.
    /// The declaration is a variable declarator or parameter named <paramref name="variableName"/> whose name is on
    /// <paramref name="lineNumber"/> exactly, narrowed by <paramref name="contextSnippet"/> when given.
    /// </summary>
    /// <exception cref="ToolNotFoundException">No such declaration on that line; carries a row per declaration of the name.</exception>
    /// <exception cref="ToolAmbiguousMatchException">Several such declarations on that line; carries a row per declaration.</exception>
    public async Task<VariableLifetimeReport> TraceVariableLifetimeAsync(
        FilePathWrapper filePath,
        string variableName,
        int lineNumber,
        string? contextSnippet = null,
        CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || semanticModel == null)
        {
            return new VariableLifetimeReport { Error = "Could not obtain syntax tree or semantic model." };
        }

        var text = await document.GetTextAsync(cancellationToken);
        if (lineNumber < 1 || lineNumber > text.Lines.Count)
        {
            return new VariableLifetimeReport { Error = $"Line {lineNumber} is out of range.", ErrorCode = ToolErrorCode.InvalidArgument };
        }

        var chosen = SelectVariableDeclaration(root, semanticModel, text, variableName, lineNumber, contextSnippet, filePath.ToString(), cancellationToken);
        SyntaxNode declNode = chosen.Node;
        ISymbol symbol = semanticModel.GetDeclaredSymbol(declNode, cancellationToken)
            ?? throw new ToolNotFoundException($"'{variableName}' on line {lineNumber} of '{filePath}' has no declared symbol.", MissingTargetKinds.Variable, variableName);

        var declLoc = declNode.GetLocation();
        var declLine = chosen.Line;
        var declFilePath = declLoc.SourceTree?.FilePath ?? filePath;

        // Get type name
        string typeName = symbol switch
        {
            ILocalSymbol ls => ls.Type.ToDisplayString(),
            IParameterSymbol ps => ps.Type.ToDisplayString(),
            IFieldSymbol fs => fs.Type.ToDisplayString(),
            _ => "unknown"
        };

        // Scope description from enclosing method
        var enclosingMethod = declNode.Ancestors()
            .OfType<MethodDeclarationSyntax>()
            .FirstInOrderOrDefault();
        string scopeDesc = enclosingMethod != null
            ? $"method: {enclosingMethod.Identifier.Text}"
            : "unknown scope";

        // SuccessData flow analysis on the enclosing method body
        bool definitelyAssigned = false, alwaysAssigned = false, capturedInClosure = false;
        if (enclosingMethod?.Body != null)
        {
            try
            {
                var dataFlow = semanticModel.AnalyzeDataFlow(enclosingMethod.Body);
                if (dataFlow?.Succeeded == true)
                {
                    definitelyAssigned = dataFlow.DefinitelyAssignedOnEntry.Any(s =>
                        SymbolEqualityComparer.Default.Equals(s, symbol));
                    alwaysAssigned = dataFlow.AlwaysAssigned.Any(s =>
                        SymbolEqualityComparer.Default.Equals(s, symbol));
                    capturedInClosure = dataFlow.CapturedInside.Any(s =>
                        SymbolEqualityComparer.Default.Equals(s, symbol));
                }
            }
            catch { /* data flow may fail on complex bodies */ }
        }

        // Find all references via SymbolFinder (cross-file safe)
        var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        var accesses = new List<VariableAccess>();

        // Add declaration entry
        accesses.Add(new VariableAccess(
            FilePath: declFilePath,
            Line: declLine,
            Column: declLoc.GetLineSpan().StartLinePosition.Character + 1,
            AccessKind: "Declaration",
            ContextStack: BuildContextStack(declNode),
            IsInLoop: IsInsideLoop(declNode),
            IsInConditional: IsInsideConditional(declNode)
        ));

        foreach (var refGroup in references)
        {
            foreach (var loc in refGroup.Locations)
            {
                if (!loc.Location.IsInSource)
                {
                    continue;
                }

                var lineSpan = loc.Location.GetLineSpan();
                var refLine = lineSpan.StartLinePosition.Line + 1;
                var refCol = lineSpan.StartLinePosition.Character + 1;
                var refFilePath = loc.Location.SourceTree?.FilePath ?? filePath;

                // Determine access kind from surrounding AST
                var refDoc = DocumentLookup.FindDocumentOrNull(solution, refFilePath);
                if (refDoc == null)
                {
                    continue;
                }

                var refRoot = await refDoc.GetSyntaxRootAsync(cancellationToken);
                if (refRoot == null)
                {
                    continue;
                }

                var tokenNode = refRoot.FindToken(loc.Location.SourceSpan.Start).Parent;
                string accessKind = DetermineAccessKind(tokenNode, variableName);

                accesses.Add(new VariableAccess(
                    FilePath: refFilePath,
                    Line: refLine,
                    Column: refCol,
                    AccessKind: accessKind,
                    ContextStack: BuildContextStack(tokenNode),
                    IsInLoop: IsInsideLoop(tokenNode),
                    IsInConditional: IsInsideConditional(tokenNode)
                ));
            }
        }

        accesses.Sort((a, b) =>
        {
            var fc = string.Compare(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase);
            return fc != 0 ? fc : a.Line.CompareTo(b.Line);
        });

        return new VariableLifetimeReport
        {
            VariableName = variableName,
            TypeName = typeName,
            DeclarationFile = declFilePath,
            DeclarationLine = declLine,
            ScopeDescription = scopeDesc,
            IsDefinitelyAssigned = definitelyAssigned,
            IsAlwaysAssigned = alwaysAssigned,
            IsCapturedInClosure = capturedInClosure,
            Accesses = accesses
        };
    }

    // The one declarator or parameter the trace is about: its name is on the exact line and contextSnippet (when given) covers it.
    private static (SyntaxNode Node, SyntaxToken Identifier, int Line) SelectVariableDeclaration(
        SyntaxNode root,
        SemanticModel semanticModel,
        SourceText text,
        string variableName,
        int lineNumber,
        string? contextSnippet,
        string filePath,
        CancellationToken cancellationToken)
    {
        var all = root.DescendantNodes()
            .Select(node => (Node: node, Identifier: DeclaredVariableIdentifier(node)))
            .Where(d => d.Identifier.Text == variableName)
            .Select(d => (d.Node, d.Identifier, Line: text.Lines.GetLineFromPosition(d.Identifier.SpanStart).LineNumber + 1))
            .ToList();

        // A snippet picks a declaration when one of its matches covers the declared name.
        bool Picks(string snippet, SyntaxToken identifier) => SnippetLookup.Resolve(text, snippet).Matches
            .Any(m => m.Start <= identifier.SpanStart && m.Start + m.Length >= identifier.Span.End);

        var onLine = all.Where(d => d.Line == lineNumber).ToList();
        var selected = string.IsNullOrWhiteSpace(contextSnippet) ? onLine : onLine.Where(d => Picks(contextSnippet, d.Identifier)).ToList();
        if (selected.Count == 1)
        {
            return selected[0];
        }

        // The retry for a row: its line, plus a snippet checked to pick only it when the line declares the name more than once.
        IReadOnlyList<RoslynSentinel.Common.Resolution.CandidateSelection> SelectionsFor((SyntaxNode Node, SyntaxToken Identifier, int Line) target)
        {
            var sameLine = all.Where(d => d.Line == target.Line).ToList();
            var selection = new RoslynSentinel.Common.Resolution.CandidateSelection { LineNumber = target.Line };
            if (sameLine.Count == 1)
            {
                return [selection];
            }

            var line = text.Lines[target.Line - 1];
            var index = sameLine.FindIndex(d => d.Node == target.Node);
            var snippets = new[]
            {
                // From the name up to the next same-named one, then from the previous one up to the name.
                TextSpan.FromBounds(target.Identifier.SpanStart, index + 1 < sameLine.Count ? sameLine[index + 1].Identifier.SpanStart : line.End),
                TextSpan.FromBounds(index > 0 ? sameLine[index - 1].Identifier.Span.End : line.Start, target.Identifier.Span.End),
            };
            var verified = snippets
                .Select(span => text.ToString(span).Trim())
                .FirstInOrderOrDefault(snippet => sameLine.Where(d => Picks(snippet, d.Identifier)).Select(d => d.Node).SequenceEqual([target.Node]));
            return verified is null ? [] : [selection with { ContextSnippet = verified }];
        }

        AmbiguousCandidate Row((SyntaxNode Node, SyntaxToken Identifier, int Line) declaration)
        {
            var declared = semanticModel.GetDeclaredSymbol(declaration.Node, cancellationToken);
            var owner = declared?.ContainingSymbol;
            while (owner is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction })
            {
                owner = owner.ContainingSymbol;
            }

            var kind = declared switch
            {
                IParameterSymbol => "parameter",
                IFieldSymbol => "field",
                _ => "local",
            };
            var lineText = text.Lines[declaration.Line - 1].ToString().Trim();
            return new AmbiguousCandidate(filePath, declaration.Line, kind, lineText, owner?.ContainingType?.Name, lineText, null, true)
            {
                Symbol = owner is null ? variableName : $"{owner.ToDisplayString()}.{variableName}",
                Selections = SelectionsFor(declaration),
            };
        }

        const int MaxRows = 10;
        if (selected.Count > 1)
        {
            throw new ToolAmbiguousMatchException(
                $"{selected.Count} declarations of '{variableName}' are on line {lineNumber} of '{filePath}'.",
                selected.Take(MaxRows).Select(Row).ToList());
        }

        if (all.Count == 0)
        {
            throw new ToolNotFoundException(
                DescribeVariableMiss(root, text.Lines[lineNumber - 1].Span, variableName, lineNumber, filePath),
                MissingTargetKinds.Variable, variableName);
        }

        var message = onLine.Count > 0
            ? $"contextSnippet picks none of the {onLine.Count} declaration(s) of '{variableName}' on line {lineNumber} of '{filePath}'."
            : $"'{variableName}' is not declared on line {lineNumber} of '{filePath}' (searched variable declarations and parameters on that line). It is declared on line(s) {string.Join(", ", all.Select(d => d.Line).Distinct())}.";
        throw new ToolNotFoundException(
            message, MissingTargetKinds.Variable, variableName,
            candidates: (onLine.Count > 0 ? onLine : all).Take(MaxRows).Select(Row).ToList());
    }

    /// <summary>
    /// The not-found text of TraceVariableLifetimeAsync: what was searched, then the ranked variables and parameters declared in the
    /// member that contains the requested line (the whole file when the line is outside every member), each with its declaration line
    /// and a prefilled retry, or the no-similar-name fact with the names the scope does declare. The calling tool appends its own
    /// GetFileOutline option for a NotFound result, so none is added here. Ranking is <see cref="NameCandidates.Rank{T}"/>.
    /// </summary>
    private static string DescribeVariableMiss(SyntaxNode root, TextSpan targetLineSpan, string variableName, int lineNumber, string filePath)
    {
        const int MaxListedNames = 15;
        var scopeNode = root.FindToken(targetLineSpan.Start).Parent?.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault() ?? root;
        var scope = scopeNode is MemberDeclarationSyntax ? $"the member that contains line {lineNumber}" : $"'{filePath}'";

        var declared = new List<(string Name, int Line)>();
        foreach (var node in scopeNode.DescendantNodesAndSelf())
        {
            var identifier = DeclaredVariableIdentifier(node);
            if (identifier.Text.Length > 0)
            {
                declared.Add((identifier.Text, identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
            }
        }

        var distinct = declared.GroupBy(d => d.Name, StringComparer.Ordinal).Select(g => g.FirstInOrder()).ToList();
        var parts = new List<string>
        {
            $"Variable '{variableName}' was not found near line {lineNumber} in '{filePath}' (searched variable declarations and parameters on that line; no line of the file declares that name)."
        };

        var ranked = NameCandidates.Rank(variableName, distinct, d => d.Name);
        foreach (var (candidate, _) in ranked)
        {
            parts.Add($"Did you mean '{candidate.Name}'? Retry with variableName: '{candidate.Name}'. It is declared at line {candidate.Line}; lineNumber: {candidate.Line} selects it.");
        }

        if (ranked.Count == 0)
        {
            parts.Add(distinct.Count == 0
                ? $"No variable or parameter is declared in {scope}."
                : $"No variable or parameter declared in {scope} has a similar name to '{variableName}'. Declared there: {string.Join(", ", distinct.Take(MaxListedNames).Select(d => d.Name))}{(distinct.Count > MaxListedNames ? $" (+{distinct.Count - MaxListedNames} more)" : string.Empty)}.");
        }

        return string.Join(" ", parts);
    }

    // The name a node declares when it declares a traceable variable: declarator, parameter, foreach variable, or a pattern,
    // out var or deconstruction designation. Otherwise the default token.
    private static SyntaxToken DeclaredVariableIdentifier(SyntaxNode node) => node switch
    {
        VariableDeclaratorSyntax declarator => declarator.Identifier,
        ParameterSyntax parameter => parameter.Identifier,
        ForEachStatementSyntax loop => loop.Identifier,
        SingleVariableDesignationSyntax designation => designation.Identifier,
        _ => default,
    };

    private static string DetermineAccessKind(SyntaxNode? node, string varName)
    {
        if (node == null)
        {
            return "Read";
        }

        // ref/out argument
        var argList = node.Ancestors().OfType<ArgumentSyntax>().FirstInOrderOrDefault();
        if (argList != null)
        {
            if (argList.RefKindKeyword.IsKind(SyntaxKind.RefKeyword))
            {
                return "Ref";
            }

            if (argList.RefKindKeyword.IsKind(SyntaxKind.OutKeyword))
            {
                return "Out";
            }
        }

        // return statement
        if (node.Ancestors().OfType<ReturnStatementSyntax>().Any())
        {
            return "Return";
        }

        // assignment -> LHS?
        var assignment = node.Ancestors().OfType<AssignmentExpressionSyntax>().FirstInOrderOrDefault();
        if (assignment != null)
        {
            var lhsText = assignment.Left.ToString();
            if (lhsText == varName || lhsText.EndsWith("." + varName))
            {
                return "Write";
            }
        }

        // local variable declaration initializer
        var declarator = node.Ancestors().OfType<VariableDeclaratorSyntax>().FirstInOrderOrDefault();
        if (declarator?.Identifier.Text == varName)
        {
            return "Declaration";
        }

        // lambda/anonymous method capture
        if (node.Ancestors().Any(a => a is LambdaExpressionSyntax or AnonymousFunctionExpressionSyntax))
        {
            return "Capture";
        }

        return "Read";
    }

    private static string BuildContextStack(SyntaxNode? node)
    {
        if (node == null)
        {
            return "";
        }

        var parts = new List<string>();
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case MethodDeclarationSyntax m: parts.Add($"method:{m.Identifier.Text}"); break;
                case ConstructorDeclarationSyntax c: parts.Add($"ctor:{c.Identifier.Text}"); break;
                case ForStatementSyntax: parts.Add("for"); break;
                case ForEachStatementSyntax fe: parts.Add($"foreach({fe.Identifier.Text})"); break;
                case WhileStatementSyntax: parts.Add("while"); break;
                case DoStatementSyntax: parts.Add("do-while"); break;
                case IfStatementSyntax: parts.Add("if"); break;
                case SwitchStatementSyntax: parts.Add("switch"); break;
                case TryStatementSyntax: parts.Add("try"); break;
                case CatchClauseSyntax: parts.Add("catch"); break;
                case FinallyClauseSyntax: parts.Add("finally"); break;
                case LambdaExpressionSyntax: parts.Add("lambda"); break;
            }
        }
        parts.Reverse();
        return string.Join(" > ", parts);
    }

    private static bool IsInsideLoop(SyntaxNode? node) =>
        node?.Ancestors().Any(a =>
            a is ForStatementSyntax or
            ForEachStatementSyntax or
            WhileStatementSyntax or
            DoStatementSyntax) == true;

    private static bool IsInsideConditional(SyntaxNode? node) =>
        node?.Ancestors().Any(a =>
            a is IfStatementSyntax or
            SwitchStatementSyntax or
            ConditionalExpressionSyntax) == true;

    /// <summary>
    /// Builds a "symbolName 'X' WAS found declared at: ..." hint for a contextSnippet-resolution
    /// failure, from the name-only candidate declarations (syntax nodes) already available at the call
    /// site. Input: syntax nodes, expected to come from ONE file (the body does not check this; each
    /// line number comes from the node's own syntax tree, -1 when it has none). Output: the first 3
    /// nodes as "line N `first line`", the first line trimmed to 50 chars (47 plus "..." when longer),
    /// joined by ", ", with " (+N more)" appended when there are more than 3, then ". " (trailing
    /// space). Returns an empty string when there are no candidates. Mirrors BasicRefactoringEngine's
    /// NearMissList hint shape (line + first-line preview, up to 3, "+N more" suffix) so an agent sees
    /// the same style of actionable error across every tool in this codebase that resolves by
    /// name+contextSnippet, not just the BasicRefactoringEngine mutation tools. Use it when a
    /// contextSnippet did not match although the name exists in the file. For an ambiguous solution-wide
    /// name that needs a retry, use <see cref="DescribeCandidateLocations"/>.
    /// <seealso cref="DescribeCandidateLocations"/>
    /// </summary>
    public static string DescribeNameOnlyCandidates(IReadOnlyList<SyntaxNode> candidates, string symbolName)
    {
        if (candidates.Count == 0)
        {
            return string.Empty;
        }

        var previews = candidates.Take(3).Select(c =>
        {
            var line = (c.SyntaxTree?.GetLineSpan(c.Span).StartLinePosition.Line + 1) ?? -1;
            var text = c.ToString().Split('\n').FirstInOrder().Trim();
            if (text.Length > 50)
            {
                text = string.Concat(text.AsSpan(0, 47), "...");
            }

            return $"line {line} `{text}`";
        });

        var count = candidates.Count;
        var suffix = count > 3 ? $" (+{count - 3} more)" : "";
        return $"symbolName '{symbolName}' WAS found declared at: {string.Join(", ", previews)}{suffix}. ";
    }

    /// <summary>
    /// The detail that follows a by-name symbol miss (FindCallers, FindImplementations): <see cref="SymbolNotFoundDetail.BuildAsync"/>
    /// over every project of <paramref name="solution"/>, so the ranked "did you mean" candidates (each with a prefilled
    /// FindReferences call for <paramref name="kind"/> pinned to the candidate's file) or, when none is similar, the no-similar-name
    /// fact and one orientation call.
    /// </summary>
    private static async Task<string> DescribeSymbolMissInSolutionAsync(Solution solution, string symbolName, string kind, CancellationToken cancellationToken, Func<string, bool>? isCallable, bool wholeSolutionMiss = true)
    {
        // wholeSolutionMiss: false when the resolution that missed was scoped to a file (FindImplementations with a filePath/contextSnippet); the candidates here are still solution-wide.
        var projects = solution.Projects.ToList();

        // isCallable decides whether the prefilled next call is FindReferences or, on a surface without it, Search(mode: references).
        return await SymbolNotFoundDetail.BuildAsync(
            projects, symbolName, "any", $"{projects.Count} project(s)", null, isCallable: isCallable,
            nextCall: candidate => FindReferencesCall(candidate.Name, kind, candidate.FilePath, isCallable),
            cancellationToken: cancellationToken, wholeSolution: wholeSolutionMiss);
    }

    private static readonly string[] TestAttributeNames =
        ["TestAttribute", "TestCaseAttribute", "TestCaseSourceAttribute", "FactAttribute", "TheoryAttribute", "TestMethodAttribute"];

    /// <summary>Candidate rank for hints: 0 = non-test type, 1 = non-test member, 2 = test code (lower is listed first).</summary>
    internal static int RankCandidate(ISymbol symbol) => IsTestSymbol(symbol) ? 2 : symbol is INamedTypeSymbol ? 0 : 1;

    /// <summary>True for a test-attributed symbol or one declared in a directory whose name contains "Tests".</summary>
    private static bool IsTestSymbol(ISymbol symbol)
    {
        if (symbol.GetAttributes().Any(a => a.AttributeClass is { } c && TestAttributeNames.Contains(c.Name)))
        {
            return true;
        }

        var path = symbol.Locations.FirstOrDefault(l => l.IsInSource)?.SourceTree?.FilePath;
        var directory = string.IsNullOrEmpty(path) ? null : Path.GetDirectoryName(path);
        return !string.IsNullOrEmpty(directory)
            && directory.Split('\\', '/').Any(s => s.Contains("Tests", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Returns "" or a string that starts with one space: " Next: FindReferences(...)" built for the best-ranked candidate
    /// (RankCandidate, stable). A type is pinned by filePath only (types resolve by name); a member also gets its
    /// verbatim declaration-line contextSnippet (plus lineBefore when that line is not unique in its file).
    /// </summary>
    public static string BuildFindReferencesNextCall(string symbolName, string kind, IReadOnlyList<SemanticSymbolCandidate> candidates, Func<string, bool>? isCallable = null)
    {
        var best = candidates.FirstInOrderByOrDefault(c => RankCandidate(c.Symbol));
        if (best == null)
        {
            return string.Empty;
        }

        var site = UsageTargetResolver.ResolveDeclarationSite(best);
        var isType = best.Symbol is INamedTypeSymbol;
        return FormatFindReferencesNextCall(symbolName, kind, site.File, isType ? null : site.Snippet, site.IsUnique ? null : site.LineBefore, isCallable);
    }

    internal static string FormatFindReferencesNextCall(string symbolName, string kind, string filePath, string? contextSnippet, string? lineBefore, Func<string, bool>? isCallable)
    {
        if (string.IsNullOrWhiteSpace(filePath) || filePath == "?")
        {
            return string.Empty;
        }

        var findReferencesCallable = isCallable is null || isCallable("FindReferences");
        // FindReferences takes symbolName and kind; the Search fallback takes query and mode (kind callers/implementations are Search modes too, anything else is references).
        var known = findReferencesCallable
            ? new List<(string Name, string Value)> { ("symbolName", symbolName), ("kind", kind), ("filePath", filePath) }
            : new List<(string Name, string Value)> { ("mode", SearchModeForKind(kind)), ("query", symbolName), ("filePath", filePath) };
        if (!string.IsNullOrWhiteSpace(contextSnippet))
        {
            known.Add(("contextSnippet", contextSnippet));
            if (!string.IsNullOrWhiteSpace(lineBefore))
            {
                known.Add(("lineBefore", lineBefore));
            }
        }

        if (findReferencesCallable)
        {
            return " " + ToolCallHint.Next("FindReferences", string.Empty, known.ToArray());
        }

        return isCallable!("Search") ? " " + ToolCallHint.Next("Search", string.Empty, known.ToArray()) : string.Empty;
    }

    /// <summary>The Search mode equivalent to a FindReferences kind: callers and implementations map to themselves, anything else to references.</summary>
    private static string SearchModeForKind(string kind) => kind is "callers" or "implementations" ? kind : "references";

    /// <summary>
    /// The call (no "Next:" prefix) that finds the references of a candidate: FindReferences, or, when FindReferences is
    /// not callable per <paramref name="isCallable"/> (null = every tool is), a prefilled Search for the same symbol and file;
    /// empty when neither is callable.
    /// </summary>
    private static string FindReferencesCall(string name, string kind, string? filePath, Func<string, bool>? isCallable)
    {
        if (isCallable is null || isCallable("FindReferences"))
        {
            return string.IsNullOrEmpty(filePath)
                ? ToolCallHint.Call("FindReferences", ("symbolName", name), ("kind", kind))
                : ToolCallHint.Call("FindReferences", ("symbolName", name), ("kind", kind), ("filePath", filePath));
        }

        if (!isCallable("Search"))
        {
            return string.Empty;
        }

        return string.IsNullOrEmpty(filePath)
            ? ToolCallHint.Call("Search", ("mode", SearchModeForKind(kind)), ("query", name))
            : ToolCallHint.Call("Search", ("mode", SearchModeForKind(kind)), ("query", name), ("filePath", filePath));
    }

    /// <summary>
    /// Cheap pre-check so callers (e.g. Member's dispatch for remove/replace, which only take a bare
    /// memberName) can detect that the named member is actually an enum member and route to
    /// RemoveEnumMemberAsync/ReplaceEnumMemberAsync instead of RemoveMemberAsync/ReplaceMemberAsync
    /// (whose resolver, ResolveMemberByNameOrSnippet, can never match an EnumMemberDeclarationSyntax ->
    /// it isn't a MemberDeclarationSyntax). Returns null if memberName doesn't resolve to an enum
    /// member at all (including "not found" and "ambiguous") -> callers should let the normal
    /// resolution path in whichever method they call next surface the real error in that case.
    /// </summary>
    public async Task<string?> TryGetEnumMemberContainerNameAsync(FilePathWrapper filePath, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);
        if (document == null)
        {
            return null;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            return null;
        }

        var candidates = SyntaxTargetResolver.FilterByContainingTypeStrict(
            SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken)
                .Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum))
                .ToList(), containerName);
        try
        {
            var target = SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
                (c, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(c, matches, failureMode), filePath: document.FilePath ?? string.Empty);
            return target?.Kind == CandidateKind.EnumMember && target.Node.Parent is EnumDeclarationSyntax enumDecl ? enumDecl.Identifier.Text : null;
        }
        catch (ToolAmbiguousMatchException) when (candidates.Count >= 2 && candidates.Any(c => c.Kind == CandidateKind.EnumMember))
        {
            // An enum member competes with another declaration of the name: the caller must choose, not get a silent edit of either.
            throw;
        }
        catch (ToolException)
        {
            return null;
        }
    }

    /// <summary>
    /// Cheap pre-check so callers (e.g. Member's dispatch) can route to the enum-specific
    /// Add/Remove/ReplaceEnumMemberAsync methods instead of the class/struct/interface/record-only
    /// AddMembersAsync/RemoveMemberAsync/ReplaceMemberAsync/InsertMemberAfterAsync/InsertMemberBeforeAsync
    /// family. Returns false (not an error) if the container isn't found at all -> callers should let
    /// the normal resolution path in whichever method they call next surface the real "not found"
    /// error, rather than this pre-check swallowing it.
    /// </summary>
    public async Task<bool> IsEnumContainerAsync(FilePathWrapper filePath, string containerName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);
        if (document == null)
        {
            return false;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            return false;
        }

        var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, containerName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        try
        {
            var resolved = SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
                (c, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(c, matches, failureMode));
            return resolved?.Kind == CandidateKind.Enum;
        }
        catch (ToolException)
        {
            return false;
        }
    }

    public record ContainerMemberInfo(string? Name, string Kind, string Signature, int StartLine, int EndLine);

    /// <summary>
    /// One member's declaration as written (leading doc comment, attributes, body/initializer),
    /// as returned by GetMemberSourceAsync. MemberStartLine/MemberEndLine are the 1-based extent of
    /// the member, unchanged when Source was truncated (IsComplete == false).
    /// </summary>
    public record MemberSourceInfo(string? Name, string Kind, string Source, int MemberStartLine, int MemberEndLine, bool IsComplete)
    {
        /// <summary>First file line in Source; set only when Source was cut.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public int? ReturnedStartLine { get; init; }

        /// <summary>Last file line in Source; set only when Source was cut.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public int? ReturnedEndLine { get; init; }

        /// <summary>The automatic pick of a type over other declarations of the name; null when there was none.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public SelectionFact? Selection { get; init; }
    }
    /// <summary>
    /// Lists the direct members of one container (class/struct/interface/record) in one file,
    /// syntax-scoped rather than symbol-scoped -> unlike GetTypeInfo/GetTypeMembersDetailAsync
    /// (which resolve by type name across the whole solution's compilation and include inherited
    /// members), this only looks at the exact container the caller is about to edit, so its
    /// output lines up with what RemoveMember/ReplaceMember need: an exact memberName plus enough
    /// signature text to build a contextSnippet if the name turns out to be overloaded.
    /// </summary>
    public async Task<List<ContainerMemberInfo>> GetContainerMembersAsync(FilePathWrapper filePath, string containerName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException($"Syntax root or source text is unavailable for '{filePath}'; the file did not parse.");
        }

        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, containerName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        var containerNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (c, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(c, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (containerNode is EnumDeclarationSyntax enumDecl)
        {
            var enumLines = sourceText.Lines;
            var enumResult = enumDecl.Members.Select(m =>
            {
                var signature = m.EqualsValue != null ? $"{m.Identifier.Text} = {m.EqualsValue.Value}" : m.Identifier.Text;
                return new ContainerMemberInfo(m.Identifier.Text, "enumMember", signature, enumLines.GetLineFromPosition(m.SpanStart).LineNumber + 1, enumLines.GetLineFromPosition(m.Span.End).LineNumber + 1);
            }).ToList();
            return enumResult;
        }

        if (containerNode == null || containerNode is not TypeDeclarationSyntax typeDecl)
        {
            // TODO: the Search call in this lead belongs in a rendered hint (plan_shared_text_builders_typed_facts, advice outside the builders)
            var detail = MemberRefactoringNotFound.DeclarationDetail("container", containerName, nameof(containerName), MemberRefactoringNotFound.TypeNames(root), filePath.ToString());
            throw new ToolNotFoundException(
                detail.Message +
                " Searched: class, interface, struct, record and enum declarations matching this name and the contextSnippet/lineBefore/lineAfter filter. " +
                $"{ToolCallHint.Call("Search", ("mode", "text"), ("query", containerName))} finds the name as text.", MissingTargetKinds.Container, containerName) { Facts = detail.Facts };
        }

        var lines = sourceText.Lines;
        var result = typeDecl.Members.Select(m =>
        {
            var kind = m switch
            {
                MethodDeclarationSyntax => "method",
                PropertyDeclarationSyntax => "property",
                FieldDeclarationSyntax => "field",
                ConstructorDeclarationSyntax => "constructor",
                EventDeclarationSyntax or EventFieldDeclarationSyntax => "event",
                IndexerDeclarationSyntax => "indexer",
                _ => m.Kind().ToString()
            };
            var declStart = m.AttributeLists.Count > 0 ? m.AttributeLists.Last().Span.End : m.SpanStart;
            var signature = sourceText.ToString(TextSpan.FromBounds(declStart, m.Span.End)).Trim();
            var firstLineEnd = signature.IndexOfAny(['\n', '{', ';']);
            if (firstLineEnd > 0)
            {
                signature = signature[..firstLineEnd].Trim();
            }

            return new ContainerMemberInfo(SyntaxTargetResolver.GetMemberName(m), kind, signature, lines.GetLineFromPosition(m.SpanStart).LineNumber + 1, lines.GetLineFromPosition(m.Span.End).LineNumber + 1);
        }).ToList();
        return result;
    }

    /// <summary>
    /// Returns one member's declaration source as written: the leading documentation comment (if
    /// any), attribute lists, signature, and body/initializer/accessors, taken verbatim from the
    /// file (the first line starts at the first doc-comment or declaration token, so it carries no
    /// leading indentation; later lines keep the file's own). Supports class-level members and enum
    /// members. A memberName that names a type (class, interface, struct, record, enum; nested included)
    /// returns that whole declaration with Kind = class/interface/struct/record/enum; same 200-line cap. With preferredTarget
    /// omitted (null) a type is preferred over its own constructors only, and any other same-named match is Ambiguous;
    /// class returns the type even when a same-named member exists, and constructor returns the constructor. An automatic
    /// pick of a type is recorded in Source.Selection (see <see cref="SyntaxTargetResolver.SelectForRead"/>). Resolution is by
    /// name, narrowed by containerName, then contextSnippet/lineBefore/lineAfter. A containerName that matches
    /// no candidate is refused (NotFound, listing the types that declare the member). Unlike remove/replace, an overloaded name with no
    /// contextSnippet is reported as Ambiguous rather than silently resolved to the first overload,
    /// since a read that returns the wrong overload is worse than an error. Output is capped at
    /// 200 lines; past the cap Source is the first 200 lines, IsComplete is false, and MemberEndLine is
    /// still the member's real last line so a follow-up file-read call is one precise call.
    /// callingTool names the tool whose ambiguity text is built: "Member" (default) or "ReadFile" (its memberName read).
    /// </summary>
    public async Task<(EditOutcome Outcome, string? Message, string? ErrorCode, MemberSourceInfo? Source)> GetMemberSourceAsync(FilePathWrapper filePath, string memberName, string? containerName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, PreferredTarget? preferredTarget = null, string callingTool = "Member", CancellationToken cancellationToken = default)
    {
        const int MaxSourceLines = 200;

        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new ToolInvalidArgumentException($"Cannot read '{filePath}': syntax root or source text is unavailable; the file did not parse.");
        }

        // Outline and ListAll print enum members as Type.Member; accept that form here by splitting it into
        // container + bare name when the dotted text names nothing itself and the part after the dot does.
        // TODO: Member(replace/remove) and other memberName consumers still take the bare enum member name only (qualified form accepted for view/ReadFile only)
        var dotIndex = memberName.IndexOf('.');
        if (dotIndex > 0 && dotIndex == memberName.LastIndexOf('.') && dotIndex < memberName.Length - 1
            && SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken).Count == 0
            && SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName.Substring(dotIndex + 1), cancellationToken).Count > 0)
        {
            containerName ??= memberName.Substring(0, dotIndex);
            memberName = memberName.Substring(dotIndex + 1);
        }

        var allNameCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken, includeLocalFunctions: true);
        if (!string.IsNullOrWhiteSpace(containerName))
        {
            // A named container that holds no candidate is refused, not ignored.
            // A container that names a type keeps that type too; preferType lets a class target select it.
            var narrowed = SyntaxTargetResolver.FilterByContainerKeepingNamedType(allNameCandidates, containerName, preferType: preferredTarget == PreferredTarget.@class);
            if (narrowed.Count == 0)
            {
                var nameIsMember = allNameCandidates.Any(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum));
                var includeTypeKinds = allNameCandidates.Any(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum);
                var (message, candidates) = await SyntaxTargetMessages.BuildContainerMissDetailAsync(solution, root, sourceText, memberName, containerName, document.FilePath ?? string.Empty, ToolCallHint.Call("ReadFile", ("filePath", "{file}"), ("memberName", "{member}"), ("containerName", "{container}")), methodsOnly: false, includeTypeKinds: includeTypeKinds, cancellationToken: cancellationToken);
                if (!nameIsMember)
                {
                    // The member is in no type of the file: add what the file does declare, similar names and the next call.
                    message += " " + await MemberNotFoundDetail.BuildAsync(document, root, memberName, containerName, includeHead: false, cancellationToken);
                }

                throw new ToolNotFoundException(message, MissingTargetKinds.Member, memberName, candidates: candidates);
            }

            allNameCandidates = narrowed;
        }

        // Local functions rank below members and types (PreferMembersOverLocalFunctions). When one is dropped,
        // shadowHint names it so the caller can retry with containerName.
        var shadowHint = SyntaxTargetResolver.BuildShadowedLocalFunctionHint(allNameCandidates, sourceText);
        var namedCandidates = SyntaxTargetResolver.PreferMembersOverLocalFunctions(allNameCandidates);
        if (namedCandidates.Count == 0)
        {
            throw new ToolNotFoundException(
                await MemberNotFoundDetail.BuildAsync(document, root, memberName, containerName, includeHead: true, cancellationToken), MissingTargetKinds.Member, memberName);
        }

        var (readCandidates, passedOver, selectionRule) = SyntaxTargetResolver.SelectForRead(namedCandidates, preferredTarget, !string.IsNullOrWhiteSpace(contextSnippet));
        Func<List<SyntaxNodeCandidate>, List<int>, string, string> buildHint =
            (candidates, matches, failureMode) =>
            {
                // callingTool no longer changes the text: each candidate's call is rendered for the calling tool at the boundary.
                var hint = SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode);

                if (failureMode == "ambiguous" && candidates.All(c => c.Kind == CandidateKind.Constructor) && allNameCandidates.Any(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum))
                {
                    hint += $" These are constructors; preferredTarget: class returns the type '{memberName}'.";
                }

                return hint;
            };

        SyntaxNodeCandidate? resolved;
        try
        {
            resolved = SyntaxTargetResolver.ResolveBySnippetOrThrow(readCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
                buildHint, filePath: document.FilePath ?? string.Empty);
        }
        catch (ToolAmbiguousMatchException ambiguous) when (preferredTarget == PreferredTarget.constructor && ambiguous.Candidates is not null)
        {
            // A retry drops preferredTarget unless the row asks for it, and an omitted one reads the type, not the constructor.
            throw new ToolAmbiguousMatchException(ambiguous.Message, ambiguous.Candidates.Select(SelectingTheConstructor).ToList(), ambiguous.Snippet) { Facts = ambiguous.Facts };
        }

        if (resolved == null)
        {
            throw new ToolNotFoundException(await MemberNotFoundDetail.BuildAsync(document, root, memberName, containerName, includeHead: true, cancellationToken), MissingTargetKinds.Member, missingTargetName: memberName);
        }

        var member = resolved.Node;
        var docComment = member.GetLeadingTrivia()
            .FirstInOrderOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia));
        // Use FullSpan: a documentation-comment trivia's Span starts after its leading "///" (or "/**") marker.
        var start = docComment != default ? docComment.FullSpan.Start : member.SpanStart;
        var end = member.Span.End;

        var lines = sourceText.Lines;
        var startLineIndex = lines.GetLineFromPosition(start).LineNumber;
        var endLineIndex = lines.GetLineFromPosition(end).LineNumber;
        var isComplete = true;
        if (endLineIndex - startLineIndex + 1 > MaxSourceLines)
        {
            end = lines[startLineIndex + MaxSourceLines - 1].End;
            isComplete = false;
        }

        var kind = resolved.Kind switch
        {
            CandidateKind.Method => "method",
            CandidateKind.Property => "property",
            CandidateKind.Field => "field",
            CandidateKind.Constructor => "constructor",
            CandidateKind.Event => "event",
            CandidateKind.Indexer => "indexer",
            CandidateKind.EnumMember => "enumMember",
            CandidateKind.Class => "class",
            CandidateKind.Interface => "interface",
            CandidateKind.Struct => "struct",
            CandidateKind.Record => "record",
            CandidateKind.Enum => "enum",
            CandidateKind.LocalFunction => "localFunction",
            _ => resolved.Kind.ToString()
        };

        var info = new MemberSourceInfo(resolved.Name, kind, sourceText.ToString(TextSpan.FromBounds(start, end)), startLineIndex + 1, endLineIndex + 1, isComplete);
        // The pick is disclosed only when the rule left the type it chose; a constructor or member was asked for by selector.
        if (selectionRule is not null && passedOver.Count > 0 && resolved.Node is BaseTypeDeclarationSyntax)
        {
            info = info with { Selection = DescribeReadSelection(resolved, passedOver, selectionRule, sourceText, document.FilePath ?? string.Empty, memberName, containerName, preferredTarget, contextSnippet, allNameCandidates.Count) };
        }

        // A constructor was selected while its type shares the name: say how to read the type instead.
        string? hint = null;
        if (resolved.Kind == CandidateKind.Constructor && allNameCandidates.Any(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum))
        {
            hint = $"'{memberName}' also names the type {memberName}, and this is its constructor; preferredTarget: class returns the type.";
        }

        if (resolved.Kind == CandidateKind.LocalFunction)
        {
            var owner = string.IsNullOrEmpty(resolved.ContainingTypeName) ? resolved.EnclosingMemberName : $"{resolved.ContainingTypeName}.{resolved.EnclosingMemberName}";
            hint = $"'{memberName}' is a local function inside {owner} (lines {resolved.StartLine}-{resolved.EndLine}).";
        }

        if (shadowHint is not null)
        {
            hint = hint is null ? shadowHint : hint + " " + shadowHint;
        }

        return (EditOutcome.Modified, hint, null, info);
    }

    // A row whose retry must ask for the constructor: an omitted preferredTarget reads the type.
    private static AmbiguousCandidate SelectingTheConstructor(AmbiguousCandidate row)
        => row.Kind != "constructor"
            ? row
            : row with
            {
                Selections = row.Selections?.Select(s => s with { PreferredTarget = nameof(PreferredTarget.constructor) }).ToList()
            };

    // The disclosure of a member read that chose a type: the rows for what the rule passed over, at most ten.
    private static SelectionFact DescribeReadSelection(
        SyntaxNodeCandidate chosen, List<SyntaxNodeCandidate> passedOver, string rule, SourceText sourceText, string filePath,
        string memberName, string? containerName, PreferredTarget? preferredTarget, string? contextSnippet, int candidateCount)
    {
        var shown = passedOver.Take(10).ToList();
        var others = SyntaxTargetResolver.BuildDeclarationCandidates([.. shown, chosen], sourceText, filePath)
            .Take(shown.Count)
            .Select(SelectingTheConstructor)
            .ToList();
        var chosenSymbol = SyntaxTargetResolver.BuildDeclarationCandidates([chosen], sourceText, filePath)[0].Symbol ?? chosen.Name;
        var trace = ResolutionTrace.Create(
            "file",
            $"name={memberName} containerName={containerName} preferredTarget={preferredTarget} snippet={contextSnippet != null}",
            candidateCount,
            ResolutionOutcomes.Resolved,
            rule,
            passedOver.Select(c => new ExcludedCandidate(c.Preview, rule)).ToList(),
            resolver: nameof(GetMemberSourceAsync));
        return new SelectionFact(chosenSymbol, rule, others, trace);
    }

    /// <summary>
    /// The member candidates that can have implementations (abstract, virtual, override, or an interface member), or all of
    /// them when none can. A kind check: a member that cannot have implementations is not a candidate while one that can exists.
    /// </summary>
    public static List<SemanticSymbolCandidate> EligibleForImplementations(List<SemanticSymbolCandidate> candidates)
    {
        var eligible = candidates.Where(c =>
            c.Symbol.IsAbstract || c.Symbol.IsVirtual || c.Symbol.IsOverride
                || c.Symbol.ContainingType?.TypeKind == TypeKind.Interface).ToList();
        return eligible.Count > 0 ? eligible : candidates;
    }

    /// <summary>
    /// Returns the full type hierarchy for a named type: base class chain, implemented interfaces,
    /// derived classes, and (if an interface) all implementing types.
    /// </summary>
    public async Task<TypeHierarchyReport> GetTypeHierarchyAsync(
        string typeName,
        string? projectName = null,
        string? containerName = null,
        CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see LocateSymbolAsync above for rationale (production-caller cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);

        var searchProjects = projectName != null
            ? solution.Projects.Where(p => p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase))
            : solution.Projects;

        TypeLookup lookup;
        try
        {
            lookup = await TypeNameLookup.FindSingleAsync(solution, typeName, containerName, projectName, null, cancellationToken);
        }
        catch (ToolNotFoundException ex) when (ex.MissingTargetKind == MissingTargetKinds.Type && ex.Candidates is null)
        {
            // No type of that name at all: replace the plain miss with the ranked near names and their retry calls.
            var searched = searchProjects.ToList();
            var scope = projectName != null ? $"project '{projectName}'" : $"{searched.Count} project(s)";

            // When GetTypeInfo is not callable on this surface, a type candidate gets a prefilled Search(mode: symbol) instead.
            var detail = await SymbolNotFoundDetail.BuildAsync(
                searched, typeName, "type", scope, projectName, isCallable: _isCallable,
                nextCall: candidate => candidate.Kind != "type"
                    ? string.Empty
                    : _isCallable is null || _isCallable("GetTypeInfo")
                        ? ToolCallHint.Call("GetTypeInfo", ("typeName", candidate.Name))
                        : _isCallable("Search")
                            ? ToolCallHint.Call("Search", ("mode", "symbol"), ("query", candidate.Name), ("symbolKind", "type"))
                            : string.Empty,
                cancellationToken: cancellationToken, wholeSolution: projectName == null);
            throw new ToolNotFoundException(detail, MissingTargetKinds.Type, typeName) { Trace = ex.Trace };
        }

        var typeSymbol = lookup.Type;

        // Base class chain (excluding System.Object)
        var baseChain = new List<string>();
        var bt = typeSymbol.BaseType;
        while (bt != null && bt.SpecialType != SpecialType.System_Object)
        {
            baseChain.Add(bt.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
            bt = bt.BaseType;
        }

        // Implemented interfaces (direct only at type level, AllInterfaces for full set)
        var interfaces = typeSymbol.AllInterfaces
            .Select(i => i.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat))
            .ToList();

        // Derived classes
        var derivedEntries = new List<TypeHierarchyEntry>();
        if (typeSymbol.TypeKind == TypeKind.Class)
        {
            var derived = await SymbolFinder.FindDerivedClassesAsync(typeSymbol, solution, null, cancellationToken);
            foreach (var d in derived)
            {
                var loc = d.Locations.FirstOrDefault(l => l.IsInSource);
                derivedEntries.Add(new TypeHierarchyEntry(
                    TypeName: d.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                    FilePath: loc?.SourceTree?.FilePath,
                    Line: loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : null,
                    Kind: d.TypeKind.ToString()
                ));
            }
        }

        // Implementing types (interface only)
        var implementingEntries = new List<TypeHierarchyEntry>();
        if (typeSymbol.TypeKind == TypeKind.Interface)
        {
            var impls = await SymbolFinder.FindImplementationsAsync(typeSymbol, solution, null, cancellationToken);
            foreach (var impl in impls.OfType<INamedTypeSymbol>())
            {
                var loc = impl.Locations.FirstOrDefault(l => l.IsInSource);
                implementingEntries.Add(new TypeHierarchyEntry(
                    TypeName: impl.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                    FilePath: loc?.SourceTree?.FilePath,
                    Line: loc != null ? loc.GetLineSpan().StartLinePosition.Line + 1 : null,
                    Kind: impl.TypeKind.ToString()
                ));
            }
        }

        return new TypeHierarchyReport
        {
            Selection = lookup.Selection,
            TypeName = typeSymbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            BaseClass = typeSymbol.BaseType?.SpecialType == SpecialType.System_Object
                ? null
                : typeSymbol.BaseType?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            BaseClassChain = baseChain,
            ImplementedInterfaces = interfaces,
            DerivedTypes = derivedEntries,
            ImplementingTypes = implementingEntries,
            IsInterface = typeSymbol.TypeKind == TypeKind.Interface,
            IsAbstract = typeSymbol.IsAbstract,
            IsSealed = typeSymbol.IsSealed
        };
    }

    /// <summary>Upper bound on classes examined by the structural interface-match scan.</summary>
    private const int MaxStructuralScanClasses = 5000;

    private static bool SameType(ITypeSymbol a, ITypeSymbol b) =>
    SymbolEqualityComparer.Default.Equals(a, b)
    || a.ToDisplayString() == b.ToDisplayString();

    private static bool SameParameters(IReadOnlyList<IParameterSymbol> a, IReadOnlyList<IParameterSymbol> b) =>
    a.Count == b.Count
    && a.Zip(b, (x, y) => x.RefKind == y.RefKind && SameType(x.Type, y.Type)).All(same => same);

    /// <summary>
    /// Whether the class itself declares a public instance member matching the interface member by name, kind, parameter types,
    /// return/property/event type and (for properties) accessor set.
    /// </summary>
    private static bool DeclaresPublicInstanceMatch(INamedTypeSymbol candidate, ISymbol required) =>
        candidate.GetMembers(required.Name).Any(declared =>
            !declared.IsStatic
            && declared.DeclaredAccessibility == Accessibility.Public
            && (required, declared) switch
            {
                (IMethodSymbol r, IMethodSymbol d) =>
                    d.MethodKind == MethodKind.Ordinary
                    && r.TypeParameters.Length == d.TypeParameters.Length
                    && SameParameters(r.Parameters, d.Parameters)
                    && r.ReturnsByRef == d.ReturnsByRef
                    && SameType(r.ReturnType, d.ReturnType),
                (IPropertySymbol r, IPropertySymbol d) =>
                    SameType(r.Type, d.Type)
                    && SameParameters(r.Parameters, d.Parameters)
                    && (r.GetMethod == null || d.GetMethod is { DeclaredAccessibility: Accessibility.Public })
                    && (r.SetMethod == null || d.SetMethod is { DeclaredAccessibility: Accessibility.Public }),
                (IEventSymbol r, IEventSymbol d) => SameType(r.Type, d.Type),
                _ => false,
            });

    /// <summary>
    /// Non-generic, non-abstract source classes that declare every instance member of the named non-generic interface
    /// (same name, kind, parameter types, return type and accessor set, public) while not listing the interface among their
    /// interfaces. Ordered by name, at most <paramref name="maxResults"/>. Empty when the interface is generic or has no instance
    /// member; a name that is not one source interface throws. The scan examines at most <c>MaxStructuralScanClasses</c> classes.
    /// </summary>
    public async Task<TypeLookupItems<string>> FindStructuralInterfaceMatchesAsync(
        string interfaceName,
        int maxResults,
        CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see GetTypeHierarchyAsync above for rationale.
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var lookup = await TypeNameLookup.FindSingleAsync(solution, interfaceName, null, null, t => t.TypeKind == TypeKind.Interface, cancellationToken);
        var iface = lookup.Type;
        var empty = new TypeLookupItems<string>([], lookup.Selection);
        if (iface.IsGenericType)
        {
            return empty;
        }

        var compilations = new List<Compilation>();
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(cancellationToken);
            if (compilation != null)
            {
                compilations.Add(compilation);
            }
        }

        var required = iface.AllInterfaces.Reverse().Append(iface)
            .SelectMany(i => i.GetMembers())
            .Where(m => !m.IsStatic && (m is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol or IEventSymbol))
            .ToList();
        if (required.Count == 0)
        {
            return empty;
        }

        var matches = new HashSet<string>(StringComparer.Ordinal);
        var scanned = 0;
        foreach (var compilation in compilations)
        {
            foreach (var candidate in compilation
                .GetSymbolsWithName(_ => true, SymbolFilter.Type, cancellationToken)
                .OfType<INamedTypeSymbol>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (candidate.TypeKind != TypeKind.Class || candidate.IsAbstract || candidate.IsStatic || candidate.IsGenericType
                    || candidate.DeclaringSyntaxReferences.IsEmpty
                    || candidate.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, iface)))
                {
                    continue;
                }

                if (++scanned > MaxStructuralScanClasses)
                {
                    return empty with { Items = matches.OrderBy(n => n, StringComparer.Ordinal).Take(maxResults).ToList() };
                }

                if (required.All(m => DeclaresPublicInstanceMatch(candidate, m)))
                {
                    matches.Add(candidate.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
                }
            }
        }

        return empty with { Items = matches.OrderBy(n => n, StringComparer.Ordinal).Take(maxResults).ToList() };
    }

    /// <summary>
    /// Solution-wide counterpart to DescribeNameOnlyCandidates: builds a "Candidates (retry with filePath
    /// + contextSnippet of the one you mean):" block from SemanticSymbolCandidate (ISymbol-backed matches,
    /// not one file's syntax nodes). Input: candidates (solution-wide, as the callers pass them) and
    /// optional excluded candidates that a contextSnippet narrowed away. Output: up to 10 counted
    /// candidates in RankCandidate order, each as "  - kind signature [in containingType] at file:line (a top-level type
    /// says "in namespace X"; no clause in the global namespace),
    /// contextSnippet="..."" plus lineBefore="..." when the declaration line is not unique in its file,
    /// then a "(+N more)" line when there are more than 10. If excluded candidates were passed, a
    /// "Not counted (pass filePath to select): file:line (Type.Name, kind), ..." tail lists all of them
    /// (no cap). Returns an empty string for no candidates. Used by FindCallersAsync/
    /// FindImplementationsForMemberAsync's by-name-across-solution path when a contextSnippet misses
    /// every candidate, or when no contextSnippet was supplied and narrowing still leaves more than
    /// one candidate - both cases where silently picking FirstOrDefault() would resolve to an
    /// arbitrary same-named symbol instead of the one the caller meant. Use it for an ambiguous name
    /// that needs a retry; for a name found in one file whose contextSnippet missed, see
    /// <see cref="DescribeNameOnlyCandidates"/>.
    /// <seealso cref="DescribeNameOnlyCandidates"/>
    /// </summary>
    public static string DescribeCandidateLocations(
        List<SemanticSymbolCandidate> candidates,
        IReadOnlyList<SemanticSymbolCandidate>? excluded = null)
    {
        if (candidates.Count == 0)
        {
            return string.Empty;
        }

        const int maxListed = 10;
        var sb = new System.Text.StringBuilder("Candidates (retry with filePath + contextSnippet of the one you mean):");
        foreach (var a in UsageTargetResolver.BuildAmbiguousCandidates(candidates))
        {
            var inClause = a.ContainingType is { Length: > 0 } ? $" in {a.ContainingType}"
                : a.ContainingNamespace is { } ns ? $" in namespace {ns}"
                : string.Empty;
            sb.Append($"\n  - {a.Kind} {a.Signature}{inClause} at {a.FilePath}:{a.Line}");
            sb.Append($", contextSnippet=\"{a.ContextSnippet}\"");
            if (a.LineBefore is not null)
            {
                sb.Append($", lineBefore=\"{a.LineBefore}\"");
            }
        }

        if (candidates.Count > maxListed)
        {
            sb.Append($"\n  (+{candidates.Count - maxListed} more)");
        }

        if (excluded is { Count: > 0 })
        {
            var dropped = excluded.Select(c =>
            {
                var site = UsageTargetResolver.ResolveDeclarationSite(c);
                var kind = c.Symbol.ContainingType?.TypeKind == TypeKind.Interface
                    ? "interface member"
                    : DescribeKind(c.Symbol);
                var qualifiedName = c.Symbol.ContainingType is { } containingType
                    ? $"{containingType.Name}.{c.Symbol.Name}"
                    : c.Symbol.Name;
                var inNamespace = c.Symbol is INamedTypeSymbol { ContainingType: null } && NamespaceOfTopLevelType(c.Symbol) is { } ns
                    ? $" in namespace {ns}"
                    : string.Empty;
                return $"{site.File}:{site.Line} ({qualifiedName}, {kind}){inNamespace}";
            });
            sb.Append("\nNot counted (pass filePath to select): ").Append(string.Join(", ", dropped));
        }

        sb.Append('\n');
        return sb.ToString();
    }

    internal static string? NamespaceOfTopLevelType(ISymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null;

    internal static string DescribeKind(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol t => t.TypeKind.ToString().ToLowerInvariant(),
        IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } => "constructor",
        _ => symbol.Kind.ToString().ToLowerInvariant()
    };
}
/// <summary>
/// A closed set of declaration kinds recognized by ResolveCandidates, replacing the ad-hoc
/// per-call-site MemberDeclarationSyntax/BaseTypeDeclarationSyntax/EnumMemberDeclarationSyntax
/// switch statements previously duplicated across GetMemberName, GetContainerMembersAsync, and
/// FindImplementationsForMemberAsync (see docs/current/proposals/proposal_universal_symbol_resolver.md).
/// </summary>

/// <summary>
/// A solution-wide semantic match for a name, from ResolveCandidates' opt-in includeSemantic path.
/// Requires a compiled Compilation -- meaningfully more expensive than the always-populated
/// syntax-level SyntaxNodeCandidate list, so callers only pay this cost when they ask for it.
/// </summary>
public sealed record SemanticSymbolCandidate(
    ISymbol Symbol,
    string ContainingAssembly,
    string? FilePath,
    bool IsFromSource);
/// <summary>
/// The full candidate set for a name: this file's syntax matches (always populated, cheap, a
/// free side effect of already having the parsed root) plus solution-wide semantic matches
/// (null unless the caller opts in with includeSemantic: true, since resolving ISymbols needs a
/// compiled Compilation).
/// </summary>
public sealed record SymbolMatchSet(
    string Name,
    List<SyntaxNodeCandidate> SyntaxMatches,
    List<SemanticSymbolCandidate>? SemanticMatches);
