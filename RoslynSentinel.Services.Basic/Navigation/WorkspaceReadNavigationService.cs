using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Basic.Data;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>Return payload for <c>GetMethodSourceTool</c>.</summary>
public record MethodSourceResult : IOtherDataResult
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; }
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Scope/truncation metadata for the containing file. See <see cref="ReadEnvelope"/>.</summary>
    public ReadEnvelope ReadScope { get; init; } = null!;
    /// <summary>Condensed method declaration: modifiers, return type, name, and parameter list -> no body.</summary>
    public string Signature { get; init; } = "";
    /// <summary>Attributes declared on the method, in declaration order.</summary>
    public List<MethodAttributeInfo> Attributes { get; init; } = new();
    /// <summary>Complete source text of the method including attributes and body.</summary>
    public string Source { get; init; } = "";
    /// <summary>Set only for a special case of the read, see <see cref="ReadNotice"/>.</summary>
    [System.Text.Json.Serialization.JsonPropertyOrder(-1)]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReadNotice? Notice { get; init; }
}

/// <summary>One attribute applied to a method.</summary>
public record MethodAttributeInfo
{
    /// <summary>Attribute name as written in source, e.g. "MigrationCandidate" or "Obsolete".</summary>
    public string Name { get; init; } = "";
    /// <summary>Argument list contents (no outer parentheses), e.g. "\"AsyncBridgeCandidate\", Score = 80". Empty string when no arguments.</summary>
    public string Arguments { get; init; } = "";
}

/// <summary>
/// Plain implementation class for the read/navigation slice of workspace tools: GetMethodSourceTool,
/// GetFileOutlineTool, ListAllTool, SearchSolutionTextTool, GetOperationDetailTool, GetLargeResultTool. Method bodies
/// are verbatim moves from WorkspaceTools -> see docs/current/plans/closed/plan_split_workspace_refactoring_tools_for_di.md
/// (Decision 1-Amendment). Not an [McpServerToolType]; the MCP surface lives in WorkspaceReadNavigationTools.
///
/// WorkspaceTools.cs still holds the six live/registered copies of these tools (each with a
/// short comment pointing back here); this class is the shared implementation both
/// WorkspaceReadNavigationTools and WorkspaceTools delegate to.
/// </summary>
public class WorkspaceReadNavigationService
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger<WorkspaceReadNavigationService> _logger;
    // Points at the solution-wide shared instance (RoslynSentinel.Common.SharedJsonOptions.Default)
    // rather than constructing its own, per docs/current/plans/closed/plan_shared_json_serializer_options.md.
    // Kept as a same-named field rather than replacing all 28 call sites with the fully-qualified
    // name, since this is an internal serialize/deserialize round-trip within this class either way.
    private static readonly JsonSerializerOptions _jsonOptions = RoslynSentinel.Common.Utilities.SharedJsonOptions.Default;
    // Which tools this server can serve; null (unit tests, hosts without a surface) = treat every tool as callable.
    private readonly ActiveToolSurface? _activeToolSurface;

    public WorkspaceReadNavigationService(IWorkspaceManager workspaceManager, ILogger<WorkspaceReadNavigationService> logger, ActiveToolSurface? activeToolSurface = null)
    {
        _workspaceManager = workspaceManager;
        _logger = logger;
        _activeToolSurface = activeToolSurface;
    }

    /// <summary>The surface's callable check for error text that names other tools, or null when there is no surface.</summary>
    private Func<string, bool>? CallableCheck => _activeToolSurface is null ? null : _activeToolSurface.IsCallable;

    // Tool-naming tail of the ListAll truncation warning; names only tools isCallable reports callable (null = every tool), ListSolutionItems standing in for ListAll.
    internal static string TruncationRecoveryAdvice(Func<string, bool>? isCallable)
    {
        bool Callable(string tool) => isCallable is null || isCallable(tool);

        var callers = new List<string>();
        if (Callable("Search")) callers.Add(ToolCallHint.Call("Search", ("mode", "references")));
        if (Callable("QuerySymbolRelationships")) callers.Add(ToolCallHint.Call("QuerySymbolRelationships"));

        var orientation = new List<string>();
        if (Callable("ListAll")) orientation.Add(ToolCallHint.Call("ListAll"));
        else if (Callable("ListSolutionItems")) orientation.Add(ToolCallHint.Call("ListSolutionItems"));
        if (Callable("GetFileOutline")) orientation.Add(ToolCallHint.Call("GetFileOutline"));

        var callerClause = callers.Count == 0 ? null : "For all callers/implementations of a symbol use " + string.Join(" or ", callers);
        var orientationClause = orientation.Count == 0 ? null : "for orientation use " + string.Join(" or ", orientation);

        if (callerClause is null && orientationClause is null) return "";
        if (orientationClause is null) return callerClause + ".";
        if (callerClause is null) return char.ToUpperInvariant(orientationClause[0]) + orientationClause[1..] + ".";
        return callerClause + "; " + orientationClause + ".";
    }

    // Tool-naming sentence of the SearchSolutionText zero-match warning; names only tools isCallable reports callable (null = every tool), ListSolutionItems standing in for ListAll.
    internal static string NoMatchBrowseAdvice(Func<string, bool>? isCallable)
    {
        bool Callable(string tool) => isCallable is null || isCallable(tool);

        var items = new List<string>();
        if (Callable("ListAll")) items.Add(ToolCallHint.Call("ListAll") + " to browse the solution's structure");
        else if (Callable("ListSolutionItems")) items.Add(ToolCallHint.Call("ListSolutionItems") + " to browse the solution's structure");
        if (Callable("ProjectDoc")) items.Add("ProjectDoc to read plan/handoff/documentation files directly");
        if (Callable("GetFileOutline")) items.Add("GetFileOutline to get the constructors, members, enums, fields, properties, etc of a file");

        return items.Count switch
        {
            0 => "",
            1 => "Use " + items[0] + ".",
            2 => "Use " + items[0] + ", or " + items[1] + ".",
            _ => "Use " + string.Join(", ", items.GetRange(0, items.Count - 1)) + ", or " + items[^1] + ".",
        };
    }

    // The message offers ranked file candidates (same or similar file name) with a prefilled ReadFile
    // call, says plainly when no loaded file has a similar name, and offers to report the file as
    // non-existent. Searching by file name turns most wrong-path retries into a one-shot redirect.
    internal static ResultError BuildFileNotFoundError(Solution solution, string normalizedPath, Func<string, bool>? isCallable = null)
    {
        // A file the server itself moved (RenameSymbol, SyncTypeAndFilename) is named at its new path instead of hedged.
        var moved = DocumentLookup.FindMovedTo(solution, normalizedPath);
        return new(ToolErrorCode.FileNotFound, FileNotFoundMessage.Build(normalizedPath, DocumentLookup.FindFileCandidates(solution, normalizedPath), solution.Projects.Count(), isCallable, DocumentLookup.FindDeclaringTypeFiles(solution, normalizedPath), moved?.NewPath, moved?.ToolName, DocumentLookup.FindFolderFileNames(solution, normalizedPath)));
    }

    /// <summary>
    /// Builds the MethodNotFound message for GetMethodSource. Parts, each only when it applies: the original sentence,
    /// a qualified-name hint, same-name non-method members in this file, same-name methods elsewhere in the solution,
    /// and the list of methods this file declares. Solution-wide lookup is best-effort and skipped on failure.
    /// </summary>
    internal static async Task<ResultError> BuildMethodNotFoundErrorAsync(Solution solution, SyntaxNode root, string methodName, string requestedFilePath, string? solutionRoot, CancellationToken cancellationToken)
    {
        var parts = new List<string>
        {
            $"Method or constructor '{methodName}' not found in '{requestedFilePath}'."
        };

        var declsByFile = new Dictionary<string, List<BaseMethodDeclarationSyntax>>(StringComparer.Ordinal);
        var name = methodName;
        var lastDot = methodName.LastIndexOf('.');
        if (lastDot >= 0)
        {
            var bare = methodName[(lastDot + 1)..];
            var bareIsMethodInFile = root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>()
                .Any(m => GetMethodOrCtorName(m).Equals(bare, StringComparison.OrdinalIgnoreCase));
            parts.Add($"'{methodName}' looks qualified; pass the bare method name '{bare}' (and the file that declares it) instead. " +
                (bareIsMethodInFile ? $"'{bare}' does exist as a method in this file." : $"'{bare}' is not a method in this file."));
            name = bare;
        }

        var localFunctions = FindLocalFunctions(root, name);
        if (name.Length > 0)
        {
            var cmp = StringComparison.OrdinalIgnoreCase;
            string? otherKind = null;
            if (root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(p => p.Identifier.Text.Equals(name, cmp)))
                otherKind = "property";
            else if (root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f => f.Declaration.Variables.Any(v => v.Identifier.Text.Equals(name, cmp))))
                otherKind = "field";
            else if (root.DescendantNodes().OfType<EventDeclarationSyntax>().Any(e => e.Identifier.Text.Equals(name, cmp)))
                otherKind = "event";
            if (otherKind != null)
            {
                parts.Add($"'{name}' exists in this file as a {otherKind}, not a method; read it with {ToolCallHint.Call("Member", ("operation", "view"), ("memberName", name))}.");
            }
            else if (localFunctions.Count > 0)
            {
                // TODO: case-only local function suggestions are text only, not rows
                parts.Add(BuildLocalFunctionListing(localFunctions, name, requestedFilePath));
            }
        }

        try
        {
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var project in solution.Projects)
            {
                var memberDeclarations = await SymbolFinder.FindDeclarationsAsync(project, name, ignoreCase: true, SymbolFilter.Member, cancellationToken);
                var candidates = memberDeclarations.OfType<IMethodSymbol>().ToList();
                // Constructor symbols are named ".ctor", so a class-name query only reaches them through the type declaration.
                var typeDeclarations = await SymbolFinder.FindDeclarationsAsync(project, name, ignoreCase: true, SymbolFilter.Type, cancellationToken);
                candidates.AddRange(typeDeclarations.OfType<INamedTypeSymbol>()
                    .SelectMany(t => t.Constructors)
                    .Where(c => c.MethodKind == MethodKind.Constructor && !c.IsImplicitlyDeclared));
                foreach (var symbol in candidates)
                {
                    var location = symbol.Locations.AnyOneOrDefault(l => l.IsInSource);
                    if (location == null || location.SourceTree == null)
                    {
                        continue;
                    }
                    var fullPath = location.SourceTree.FilePath;
                    var displayPath = !string.IsNullOrEmpty(solutionRoot) ? Path.GetRelativePath(solutionRoot, fullPath) : fullPath;
                    var line = location.GetLineSpan().StartLinePosition.Line + 1;
                    var label = symbol.MethodKind == MethodKind.Constructor
                        ? $"{symbol.ContainingType?.Name} (constructor)"
                        : $"{symbol.ContainingType?.Name}.{symbol.Name}";
                    var entry = $"  - {displayPath}:{line} ({label})";
                    if (seen.Add(entry))
                    {
                        found.Add(entry);
                        if (symbol.DeclaringSyntaxReferences.AnyOneOrDefault()?.GetSyntax(cancellationToken) is BaseMethodDeclarationSyntax declSyntax)
                        {
                            if (!declsByFile.TryGetValue(fullPath, out var fileDecls))
                            {
                                fileDecls = new List<BaseMethodDeclarationSyntax>();
                                declsByFile[fullPath] = fileDecls;
                            }
                            fileDecls.Add(declSyntax);
                        }
                    }
                }
            }

            if (found.Count > 0)
            {
                var lines = string.Join("\n", found.Take(5));
                if (found.Count > 5)
                {
                    lines += $"\n  (+{found.Count - 5} more)";
                }
                parts.Add("A method or constructor with this name is declared in:\n" + lines);
            }
            else if (localFunctions.Count == 0)
            {
                parts.Add($"No method or constructor named '{name}' is declared in any project of the loaded solution (tests included). If the name may be a substring or differently spelled, call {ToolCallHint.Call("Search", ("mode", "method"), ("query", name), ("exactMatch", "false"))}; a file outside the loaded solution cannot be searched until it is loaded.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort lookup: skip the solution-wide step rather than leak exception text into the result.
        }

        var rows = new List<AmbiguousCandidate>();
        foreach (var (fullPath, fileDecls) in declsByFile)
        {
            var fileRows = BuildCandidateRows(fileDecls, fullPath);
            for (var j = 0; j < fileRows.Count; j++)
            {
                var row = fileRows[j];
                var declaredName = GetMethodOrCtorName(fileDecls[j]);
                var selections = row.Selections is { Count: > 0 } existing
                    ? existing.Select(s => s with { Name = s.Name ?? declaredName, FilePath = fullPath }).ToList()
                    : new List<RoslynSentinel.Common.Resolution.CandidateSelection> { new RoslynSentinel.Common.Resolution.CandidateSelection { Name = declaredName, ContainerName = string.IsNullOrEmpty(row.ContainingType) ? null : row.ContainingType, FilePath = fullPath } };
                rows.Add(row with { Selections = selections });
            }
        }

        var fileMethodNames = root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>()
            .Select(GetMethodOrCtorName)
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        parts.Add(fileMethodNames.Count == 0
            ? "This file declares no methods or constructors."
            : "Methods and constructors in this file: " + string.Join(", ", fileMethodNames.Take(12)) + (fileMethodNames.Count > 12 ? $" (+{fileMethodNames.Count - 12} more)" : ""));

        return new ResultError(ToolErrorCode.MethodNotFound, string.Join(" ", parts), null, ToolErrorDetail.ToStructuredDetail(rows.Take(candidateCap).ToList()));
    }

    /// <summary>Name of the nearest enclosing class, struct, record or interface of <paramref name="member"/>, or null when there is none.</summary>
    private static string? GetNearestTypeName(SyntaxNode member) => member.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text;

    private const int candidateCap = 10;

    private static List<AmbiguousCandidate> BuildCandidateRows(IReadOnlyList<BaseMethodDeclarationSyntax> matches, string requestedFilePath)
    {
        // The retry values verified over these declarations (signature, container) come from the shared row builder.
        var verified = matches is not [var firstMatch, ..]
            ? []
            : SyntaxTargetResolver.BuildDeclarationCandidates(
                matches.Select(m => SyntaxTargetResolver.DescribeNode(m, GetMethodOrCtorName(m), m.SyntaxTree.GetText())).ToList(),
                firstMatch.SyntaxTree.GetText(),
                requestedFilePath);

        return matches.Take(candidateCap).Select((m, i) => new AmbiguousCandidate(
            FilePath: requestedFilePath,
            Line: m.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
            Kind: m is ConstructorDeclarationSyntax ? "constructor" : "method",
            Signature: BuildSignature(m),
            ContainingType: GetNearestTypeName(m) ?? string.Empty,
            ContextSnippet: verified[i].ContextSnippet,
            LineBefore: verified[i].LineBefore,
            Counted: true)
        {
            Symbol = verified[i].Symbol,
            Selections = verified[i].Selections,
        }).ToList();
    }

    private static string BuildSignatureRetry(string requestedFilePath, string entry, string? containerName) =>
        string.IsNullOrWhiteSpace(containerName)
            ? ToolCallHint.Call("GetMethodSource", ("filePath", requestedFilePath), ("methodName", entry))
            : ToolCallHint.Call("GetMethodSource", ("filePath", requestedFilePath), ("methodName", entry), ("containerName", containerName));

    /// <summary>
    /// Builds the NotFound error for GetMethodSource when a name exists but no declaration has the requested parameter types.
    /// Lists the same-named declarations as candidates and the declared signatures, and names a retry with the first one.
    /// </summary>
    internal static ResultError BuildSignatureNotFoundError(IReadOnlyList<BaseMethodDeclarationSyntax> named, string bareName, string signatureEntry, string? containerName, string requestedFilePath)
    {
        var declared = named.Select(m => MemberSelection.SignatureEntryOf(m)).OfType<string>().ToList();
        var narrowed = string.IsNullOrWhiteSpace(containerName) ? "" : $", narrowed to type '{containerName}'";
        var message = $"No overload of '{bareName}' matches '{signatureEntry}' (searched '{requestedFilePath}'{narrowed}).";
        if (declared is [var firstDeclared, ..])
        {
            message += $" Declared: {string.Join("; ", declared)}. To retry, {BuildSignatureRetry(requestedFilePath, firstDeclared, containerName)}.";
        }

        return new ResultError(ToolErrorCode.MethodNotFound, message, null, ToolErrorDetail.ToStructuredDetail(BuildCandidateRows(named, requestedFilePath)));
    }

    /// <summary>
    /// Builds the Ambiguous error for GetMethodSource when a name is still declared more than once after the container
    /// filter and name match. Lists each candidate (containing type, signature, line range, capped at 10)
    /// and names retries that work: <c>containerName</c> only for types with exactly one candidate (at most 3),
    /// <c>GetMethodSource</c> with the signature of the first candidate when all candidates share one containing type
    /// and that signature is unique (overloads), and <c>ReadFile</c> with any candidate's real line range (the first shown as the example).
    /// </summary>
    internal static ResultError BuildAmbiguousMethodError(IReadOnlyList<BaseMethodDeclarationSyntax> matches, string methodName, string? containerName, string requestedFilePath)
    {
        var entries = matches.Select(m =>
        {
            var span = m.GetLocation().GetLineSpan();
            return (Method: m, Type: GetNearestTypeName(m), Signature: BuildSignature(m), Start: span.StartLinePosition.Line + 1, End: span.EndLinePosition.Line + 1);
        }).ToList();

        var candidates = BuildCandidateRows(matches, requestedFilePath);

        var listed = entries.Take(candidateCap).Select((e, i) =>
            $"{i + 1}. {(e.Type is null ? "" : e.Type + ".")}{Regex.Replace(e.Signature, @"\s+", " ")} - lines {e.Start}-{e.End}");
        var more = entries.Count > candidateCap ? $" (+{entries.Count - candidateCap} more)" : "";
        var narrowed = string.IsNullOrWhiteSpace(containerName) ? "" : $", narrowed to type '{containerName}'";
        var parts = new List<string>
        {
            $"Method or constructor '{methodName}' is declared {entries.Count} times in '{requestedFilePath}' (searched the whole file{narrowed}). " +
            $"GetMethodSource never picks one for you. Candidates: {string.Join("; ", listed)}{more}.",
        };

        var singleCandidateTypes = entries.Where(e => e.Type is not null)
            .GroupBy(e => e.Type!, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1)
            .Select(g => g.Key)
            .Take(3)
            .ToList();
        if (singleCandidateTypes.Count > 0)
        {
            var retries = singleCandidateTypes.Select(t => ToolCallHint.Call("GetMethodSource", ("filePath", requestedFilePath), ("methodName", methodName), ("containerName", t)));
            parts.Add($"To choose a type, retry {string.Join(" or ", retries)}.");
        }

        parts.Add($"To choose between overloads, read the lines of any listed candidate using its 'lines S-E' above, for example {ToolCallHint.Call("ReadFile", ("filePath", requestedFilePath), ("startLine", entries[0].Start.ToString()), ("endLine", entries[0].End.ToString()))}.");

        // Overloads of one type: a signature retry names the first candidate's signature when no other candidate shares it.
        var firstType = entries[0].Type;
        var firstEntry = MemberSelection.SignatureEntryOf(entries[0].Method);
        if (firstType is not null && firstEntry is not null
            && entries.All(e => e.Type == firstType)
            && entries.Count(e => MemberSelection.SignatureEntryOf(e.Method) == firstEntry) == 1)
        {
            parts.Add($"To retry with that signature, {BuildSignatureRetry(requestedFilePath, firstEntry, containerName)}.");
        }

        return new ResultError(ToolErrorCode.Ambiguous, string.Join(" ", parts), null, ToolErrorDetail.ToStructuredDetail(candidates));
    }

    public async Task<SentinelCallToolResult<MethodSourceResult, ResultError>> GetMethodSource(
        ToolCallReason reason,
        string filePath, string methodName,
        string? containerName = null,
        CancellationToken cancellationToken = default)
    {
        // A signature suffix (Run(int, string)) selects one overload; every later path sees the bare name.
        var signatureEntry = MemberSelection.TrySplitSignature(methodName, out var bareName);
        methodName = bareName;
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            // fold queued/differing disk text first so the read and its recorded hash match disk (plan_stale_read_guard_followups 9e/9f-2)
            await _workspaceManager.FlushPendingFoldsAsync(cancellationToken);
            await _workspaceManager.SyncFileFromDiskIfStaleAsync(filePathResolved, cancellationToken);
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var normalizedPath = Path.GetFullPath(filePathResolved);
            var document = solution.GetDocumentIdsWithFilePath(normalizedPath).Select(solution.GetDocument).AnyOneOrDefault() ?? solution.Projects.SelectMany(p => p.Documents).AnyOneOrDefault(d => !string.IsNullOrEmpty(d.FilePath) && string.Equals(Path.GetFullPath(d.FilePath), normalizedPath, StringComparison.OrdinalIgnoreCase));
            // Findings that describe how this call resolved its file; the success returns carry them.
            var readFindings = new List<OtherDataItem>();
            if (document == null)
            {
                // A bare file name that is the only loaded document with that name continues with that document.
                var bare = DocumentLookup.TryResolveUniqueBareName(solution, filePath);
                if (bare is null)
                {
                    return new SentinelCallToolResult<MethodSourceResult, ResultError>()
                    {
                        IsError = true,
                        ErrorData = BuildFileNotFoundError(solution, normalizedPath, CallableCheck)
                    };
                }

                filePathResolved = _workspaceManager.ResolveFromWire(bare.Path);
                await _workspaceManager.SyncFileFromDiskIfStaleAsync(filePathResolved, cancellationToken);
                solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                document = DocumentLookup.RequireDocument(solution, filePathResolved);
                readFindings.Add(OtherDataItem.FileResolved(filePath, bare.Path));
            }

            var root = await document.GetSyntaxRootAsync(cancellationToken: cancellationToken);
            if (root == null)
            {
                return new SentinelCallToolResult<MethodSourceResult, ResultError>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.SyntaxRootNotFound, "Syntax root not found.")
                };
            }

            // Constructors are ConstructorDeclarationSyntax, not MethodDeclarationSyntax, but callers
            // naturally pass the class name for "give me the source of its constructor" -> resolve
            // both node kinds under the shared BaseMethodDeclarationSyntax base.
            // containerName is optional on purpose: every existing call names a method that is unique in its file and
            // passes no container, so a mandatory parameter would break them. The first match is never returned when
            // several remain; the Ambiguous error lists every candidate and the retry that picks one.
            var hasContainer = !string.IsNullOrWhiteSpace(containerName);
            var declared = root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>().ToList();
            var inScope = hasContainer
                ? declared.Where(m => SyntaxTargetResolver.ContainerMatches(m, containerName!)).ToList()
                : declared;
            var matches = inScope.Where(m => GetMethodOrCtorName(m).Equals(methodName, StringComparison.Ordinal)).ToList();

            // Same-named declarations stay in view for the signature check; a signature entry keeps only the overloads it matches.
            var named = matches;
            if (signatureEntry is not null)
            {
                matches = matches.Where(m => MemberSelection.MatchesSignature(m, signatureEntry)).ToList();
            }

            var signatureMissed = signatureEntry is not null && matches.Count == 0 && named.Count > 0;
            if (signatureMissed || matches.Count > 1)
            {
                return new SentinelCallToolResult<MethodSourceResult, ResultError>()
                {
                    IsError = true,
                    ErrorData = signatureMissed ? BuildSignatureNotFoundError(named, methodName, signatureEntry!, containerName, filePathResolved) : BuildAmbiguousMethodError(matches, methodName, containerName, filePathResolved)
                };
            }

            if (matches is not [var method])
            {
                if (!hasContainer)
                {
                    // A name that is not a method here may still be exactly one local function: resolve it and say so in a finding.
                    var localFunctions = FindLocalFunctions(root, methodName).Where(l => l.Identifier.Text.Equals(methodName, StringComparison.Ordinal)).ToList();
                    if (signatureEntry is null && localFunctions is [var localFunction])
                    {
                        var localSource = localFunction.ToFullString();
                        var localChars = localSource.Length;
                        var localFileText = await document.GetTextAsync(cancellationToken);
                        _workspaceManager.RecordObserved(filePathResolved, localFileText.ToString());
                        var localSpan = localFunction.GetLocation().GetLineSpan();
                        var localSourceStartLine = localFileText.Lines.GetLineFromPosition(localFunction.FullSpan.Start).LineNumber + 1;
                        var localEnvelope = ReadEnvelopeBuilder.BuildForMember(
                            localFileText.Lines.Count,
                            memberFromLine: localSourceStartLine,
                            memberToLine: localSpan.EndLinePosition.Line + 1,
                            memberCharCount: localChars);
                        var localOwner = DescribeLocalFunctionContainer(localFunction).Owner;
                        var localSignature = BuildLocalFunctionSignature(localFunction);
                        var localAttributes = ExtractLocalFunctionAttributes(localFunction);
                        (localSource, localEnvelope, var localLongLine) = FitMethodSource(localSource, localEnvelope, localSignature, localAttributes);
                        var localNotes = new List<OtherDataItem>(readFindings)
                        {
                            new OtherDataItem("LocalFunctionResolved", $"'{methodName}' is a local function inside {localOwner} (lines {localSpan.StartLinePosition.Line + 1}-{localSpan.EndLinePosition.Line + 1}); this file declares no method or constructor named '{methodName}'.", FindingSeverity.Info)
                        };
                        if (localLongLine)
                        {
                            localNotes.Add(MemberSourcePaging.LongLineItem((string)filePathResolved, localEnvelope.ReturnedFromLine, localEnvelope.ContinuationOffset, localSpan.EndLinePosition.Line + 1));
                        }
                        return new SentinelCallToolResult<MethodSourceResult, ResultError>()
                        {
                            IsError = false,
                            SuccessData = new MethodSourceResult
                            {
                                ReadScope = localEnvelope,
                                Signature = localSignature,
                                Source = localSource,
                                Attributes = localAttributes,
                                Notice = localLongLine ? ReadNotice.LineExceedsBudget : null,
                                OtherData = localNotes,
                            },
                        };
                    }

                    return new SentinelCallToolResult<MethodSourceResult, ResultError>()
                    {
                        IsError = true,
                        ErrorData = await BuildMethodNotFoundErrorAsync(solution, root, methodName, filePathResolved, _workspaceManager.GetSolutionRoot(), cancellationToken)
                    };
                }

                var sourceText = await document.GetTextAsync(cancellationToken);
                var (missMessage, missCandidates) = await SyntaxTargetMessages.BuildContainerMissDetailAsync(solution, root, sourceText, methodName, containerName!, filePathResolved,
                    retryCallTemplate: ToolCallHint.Call("GetMethodSource", ("filePath", "{file}"), ("methodName", "{member}"), ("containerName", "{container}")), methodsOnly: true, cancellationToken: cancellationToken);
                // A wrong-case name inside this container: its correctly cased declarations become rows so the retry can
                // name them. Nothing is resolved here; the call still fails with MethodNotFound.
                var caseOnlyMethods = inScope.Where(m => GetMethodOrCtorName(m).Equals(methodName, StringComparison.OrdinalIgnoreCase)).ToList();
                var caseRows = BuildCandidateRows(caseOnlyMethods, filePathResolved).Select((row, i) =>
                {
                    var declaredName = GetMethodOrCtorName(caseOnlyMethods[i]);
                    var named = row.Selections?.Select(s => s with { Name = s.Name ?? declaredName }).ToList();
                    return row with
                    {
                        Selections = named is { Count: > 0 }
                            ? named
                            : new List<RoslynSentinel.Common.Resolution.CandidateSelection> { new RoslynSentinel.Common.Resolution.CandidateSelection { Name = declaredName, ContainerName = containerName } },
                    };
                }).ToList();
                var candidateRows = caseRows.Concat(missCandidates).ToList();
                return new SentinelCallToolResult<MethodSourceResult, ResultError>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.MethodNotFound, missMessage, null, ToolErrorDetail.ToStructuredDetail(candidateRows))
                };
            }

            var methodSource = method.ToFullString();
            var methodChars = methodSource.Length;
            var attributes = ExtractAttributes(method);
            var signature = BuildSignature(method);
            _logger.LogInformation("GetMethodSource: {SizeChars} chars for '{MethodName}'", methodChars, methodName);
            var fileText = await document.GetTextAsync(cancellationToken);
            _workspaceManager.RecordObserved(filePathResolved, fileText.ToString());
            var fileLineCount = fileText.Lines.Count;
            var methodSpan = method.GetLocation().GetLineSpan();
            // Source is ToFullString() (leading comments and attributes' trivia included), so the reported range starts where that text
            // starts, not where the method token span does: returnedFromLine, returnedToLine and lineCount then describe Source exactly.
            var sourceStartLine = fileText.Lines.GetLineFromPosition(method.FullSpan.Start).LineNumber + 1;
            var envelope = ReadEnvelopeBuilder.BuildForMember(
                fileLineCount,
                memberFromLine: sourceStartLine,
                memberToLine: methodSpan.EndLinePosition.Line + 1,
                memberCharCount: methodChars);
            (methodSource, envelope, var longLine) = FitMethodSource(methodSource, envelope, signature, attributes);
            if (longLine)
            {
                readFindings.Add(MemberSourcePaging.LongLineItem((string)filePathResolved, envelope.ReturnedFromLine, envelope.ContinuationOffset, methodSpan.EndLinePosition.Line + 1));
            }

            return new SentinelCallToolResult<MethodSourceResult, ResultError>()
            {
                IsError = false,
                SuccessData = new MethodSourceResult
                {
                    ReadScope = envelope,
                    Signature = signature,
                    Source = methodSource,
                    Attributes = attributes,
                    Notice = longLine ? ReadNotice.LineExceedsBudget : null,
                    OtherData = OtherDataItem.Merge(null, readFindings),
                },
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetMethodSource failed for '{MethodName}' in '{FilePathWrapper}'", methodName, filePathResolved);
            return new SentinelCallToolResult<MethodSourceResult, ResultError>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetMethodSource")
            };
        }
    }

    /// <summary>Cuts an over-budget <c>GetMethodSource</c> source at a whole line and points the read scope at the
    /// next file line. <paramref name="envelope"/>'s ReturnedFromLine is the file line of the source's first line.</summary>
    private static (string Source, ReadEnvelope Envelope, bool LongLine) FitMethodSource(string source, ReadEnvelope envelope, string signature, List<MethodAttributeInfo> attributes)
    {
        var reservedChars = 1024 + ContentBudget.WireLength(signature)
            + attributes.Sum(a => ContentBudget.WireLength(a.Name) + ContentBudget.WireLength(a.Arguments));
        var (fitted, lineCount, cut, longLine) = MemberSourcePaging.FitSource(source, reservedChars);
        if (!cut)
        {
            return (source, envelope, longLine);
        }

        var nextLine = envelope.ReturnedFromLine + lineCount;
        return (fitted, envelope with { IsComplete = false, ReturnedToLine = nextLine - 1, ContinuationOffset = nextLine }, longLine);
    }

    public async Task<SentinelCallToolResult<FileOutlineResult, ResultError>> GetFileOutline(
    ToolCallReason reason,
    string filePath,
    string? containingType,
    ListAllKind kind,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var normalizedPath = Path.GetFullPath(filePathResolved);
            var document = solution.GetDocumentIdsWithFilePath(normalizedPath).Select(solution.GetDocument).FirstInOrderOrDefault() ?? solution.Projects.SelectMany(p => p.Documents).FirstInOrderOrDefault(d => !string.IsNullOrEmpty(d.FilePath) && string.Equals(Path.GetFullPath(d.FilePath), normalizedPath, StringComparison.OrdinalIgnoreCase));
            // Findings that describe how this call resolved its file; the success return carries them.
            var readFindings = new List<OtherDataItem>();
            if (document == null)
            {
                // A bare file name that is the only loaded document with that name continues with that document.
                var bare = DocumentLookup.TryResolveUniqueBareName(solution, filePath);
                if (bare is null)
                {
                    return new SentinelCallToolResult<FileOutlineResult, ResultError>()
                    {
                        IsError = true,
                        ErrorData = BuildFileNotFoundError(solution, normalizedPath, CallableCheck)
                    };
                }

                filePathResolved = _workspaceManager.ResolveFromWire(bare.Path);
                document = DocumentLookup.RequireDocument(solution, filePathResolved);
                readFindings.Add(OtherDataItem.FileResolved(filePath, bare.Path));
            }

            var root = await document.GetSyntaxRootAsync(cancellationToken: cancellationToken);
            if (root == null)
            {
                return new SentinelCallToolResult<FileOutlineResult, ResultError>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.SyntaxRootNotFound, "Syntax root not found.")
                };
            }

            var declarations = OutlineWalker.ExtractDeclarations(root);
            var grouped = OutlineGrouper.Group(declarations);
            var filtered = OutlineGrouper.Filter(grouped, containingType, OutlineKinds.FromListAllKind(kind));
            if (filtered.AvailableKinds != null)
            {
                readFindings.Add(new OtherDataItem(OutlineGrouper.FilterNoMatchCode, $"no outline rows match containerName '{containingType ?? "none"}' and kind '{kind}'; the file has {grouped.Types.Count} type rows and {declarations.Count} outline rows (types and members) before filtering", FindingSeverity.Info));
            }

            var fileText = await document.GetTextAsync(cancellationToken);
            // records the whole-file hash so a later write is checked for staleness; success path only
            _workspaceManager.RecordObserved(filePathResolved, fileText.ToString());
            var fileLineCount = fileText.Lines.Count;
            var fileByteCount = System.Text.Encoding.UTF8.GetByteCount(fileText.ToString());
            var envelope = ReadEnvelopeBuilder.Build(fileLineCount, fileByteCount, returnedFromLine: 1, returnedToLine: fileLineCount);

            return new SentinelCallToolResult<FileOutlineResult, ResultError>()
            {
                IsError = false,
                SuccessData = new FileOutlineResult
                {
                    ReadScope = envelope,
                    Namespace = filtered.Namespace,
                    Types = filtered.Types,
                    AvailableContainingTypes = filtered.AvailableContainingTypes,
                    AvailableKinds = filtered.AvailableKinds,
                    OtherData = OtherDataItem.Merge(null, readFindings),
                },
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetFileOutline failed for '{FilePathWrapper}'", filePathResolved);
            return new SentinelCallToolResult<FileOutlineResult, ResultError>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetFileOutline")
            };
        }
    }

    public async Task<SentinelCallToolResult<object>> ListAll(
        ToolCallReason reason,
        ListAllKind kind = ListAllKind.all,
        string? projectName = null,
        string? nameFilter = null,
        bool exactMatch = true,
        int? maxItems = null,
        bool includeTests = true,
        string? containingType = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            var projects = solution.Projects.AsEnumerable();
            if (!string.IsNullOrEmpty(projectName))
            {
                projects = projects.Where(p => string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase));
            }
            var hideTestProjects = string.IsNullOrEmpty(projectName) && !includeTests;
            var hiddenByProject = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            var solutionRoot = _workspaceManager.GetSolutionRoot();
            var kindFilter = OutlineKinds.FromListAllKind(kind);
            // '|' separates alternative names (any one matches); a filter without '|' is one name, unchanged.
            var nameFilters = string.IsNullOrEmpty(nameFilter)
                ? Array.Empty<string>()
                : nameFilter.Contains('|')
                    ? nameFilter.Split('|').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray()
                    : new[] { nameFilter };
            var entries = new List<SolutionSymbolEntry>();
            var totalMatches = 0;
            var allMatches = maxItems is null ? null : new List<(string FilePath, string ProjectName)>();
            foreach (var project in projects)
            {
                var isHiddenTestProject = hideTestProjects && TestProjectDetector.IsTestProject(project);
                foreach (var document in project.Documents)
                {
                    if (string.IsNullOrEmpty(document.FilePath))
                    {
                        continue;
                    }

                    var root = await document.GetSyntaxRootAsync(cancellationToken);
                    if (root == null)
                    {
                        continue;
                    }

                    var filePath = new FilePathWrapper(document.FilePath);
                    foreach (var (item, itemNode) in OutlineWalker.ExtractDeclarations(root, includePositionalRecordProperties: true))
                    {
                        if (kindFilter != null && item.Kind != kindFilter)
                        {
                            continue;
                        }

                        if (!string.IsNullOrEmpty(nameFilter))
                        {
                            // Enum member rows are qualified (Type.Member); a bare member name also matches the part after the last '.'.
                            var bareName = item.Kind == OutlineKinds.EnumMember ? item.Name.Substring(item.Name.LastIndexOf('.') + 1) : item.Name;
                            var matches = nameFilters.Any(f => exactMatch
                                ? string.Equals(item.Name, f, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(bareName, f, StringComparison.OrdinalIgnoreCase)
                                : item.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
                                    || bareName.Contains(f, StringComparison.OrdinalIgnoreCase));
                            if (!matches)
                            {
                                continue;
                            }
                        }

                        if (!string.IsNullOrEmpty(containingType)
                            && !string.Equals(item.Container, containingType, StringComparison.OrdinalIgnoreCase)
                            && !(item.Container?.EndsWith("." + containingType, StringComparison.OrdinalIgnoreCase) ?? false))
                        {
                            continue;
                        }

                        if (isHiddenTestProject)
                        {
                            hiddenByProject.TryGetValue(project.Name, out var hiddenSoFar);
                            if (hiddenSoFar < HiddenTestMatchCapPerProject)
                            {
                                hiddenByProject[project.Name] = hiddenSoFar + 1;
                            }

                            continue;
                        }

                        totalMatches++;
                        allMatches?.Add((document.FilePath, project.Name));
                        if (maxItems is null || entries.Count < maxItems.Value)
                        {
                            entries.Add(new SolutionSymbolEntry(filePath, item.Kind, item.Name, item.Container, item.StartLine, item.EndLine, OutlineWalker.NamespaceDocCommentId(itemNode), item.Signature, item.ContextSnippet));
                        }
                    }
                }
            }

            var hiddenTestHint = hiddenByProject.Count == 0
                ? null
                : BuildHiddenTestMatchHint(hiddenByProject, hasVisibleHits: totalMatches > 0);

            var result = new SentinelCallToolResult<object> { IsError = false, SuccessData = new SymbolListResult(entries, Summary: null) };

            if (totalMatches > entries.Count)
            {
                var summary = SummarizeListResult.BuildWithProjects(allMatches!, m => m.FilePath, m => m.ProjectName, maxFilesShown: 10);
                var truncationItems = new List<OtherDataItem>();
                if (hiddenTestHint is not null)
                {
                    truncationItems.Add(new OtherDataItem(OtherDataItem.Sources.Search, hiddenTestHint, FindingSeverity.Info));
                }
                truncationItems.Add(new OtherDataItem(OtherDataItem.Sources.Search, $"Truncated: showing the first {entries.Count} of {totalMatches} matching declarations (cap {maxItems}), spread over {summary.FileCount} files and {summary.ByProject!.Count} projects - summary.byProject and summary.byFile (top {summary.ByFile.Count} files, {summary.TruncatedFileCount} more files not shown) count ALL matches, use them to pick where to look. Narrow with query (name filter) or projectName, or use mode: symbol.{(TruncationRecoveryAdvice(CallableCheck) is { Length: > 0 } advice ? " " + advice : "")}", FindingSeverity.Caution));
                return result with
                {
                    SuccessData = new SymbolListResult(entries, summary, OtherDataItem.Merge(null, truncationItems)),
                };
            }

            if (totalMatches == 0 && !string.IsNullOrEmpty(containingType))
            {
                return result with
                {
                    SuccessData = new SymbolListResult(entries, Summary: null, OtherData: OtherDataItem.Merge(null, new[] { new OtherDataItem(OtherDataItem.Sources.Search, $"No {(kindFilter ?? "declaration")} declaration found with container '{containingType}'. Container is the declaring type name as shown in the result (for example 'MyClass'); use mode: symbol with containerName to look up a member by name.", FindingSeverity.Info) })),
                };
            }

            if (totalMatches == 0 && !string.IsNullOrEmpty(nameFilter))
            {
                return result with
                {
                    SuccessData = new SymbolListResult(entries, Summary: null, OtherData: OtherDataItem.Merge(null, new[] { new OtherDataItem(OtherDataItem.Sources.Search, $"No {(kindFilter ?? "declaration")} named '{nameFilter}' found ({(exactMatch ? "exact" : "substring")} match). Use mode: symbol to search every kind at once" + (exactMatch ? ", or pass exactMatch: false for a substring match." : ".") + (hiddenTestHint is null ? string.Empty : " " + hiddenTestHint), FindingSeverity.Info) })),
                };
            }

            if (hiddenTestHint is null)
            {
                return result;
            }

            return result with { SuccessData = new SymbolListResult(entries, Summary: null, OtherData: OtherDataItem.Merge(null, new[] { new OtherDataItem(OtherDataItem.Sources.Search, hiddenTestHint, FindingSeverity.Info) })) };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ListAll failed (kind={Kind}, projectName={ProjectName})", kind, projectName);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "ListAll")
            };
        }
    }

    // A '/'-containing fileGlob whose first path segment matches a test project's name (for example
    // "MyProj.Tests/**/*.cs") is an explicit request for that project, so includeTests is implied
    // (same rule as naming a test project in projectName/filePath). A wildcard segment counts only when it
    // selects test projects exclusively ("*.Tests/**"); one that also matches a non-test project
    // ("MyProj.*/**/*.cs", "*Proj/**") is a wildcard over the solution and never counts, so such a glob
    // hides test hits like a plain "**/*.cs" does. A segment made only of '*' ("**/*.cs", "*/Foo.cs") names
    // nothing. Brace alternatives inside the segment are judged one by one. Malformed globs still raise
    // GlobSyntaxException from GlobToRegex.
    // The same rule applies to a test project's folder: a leading run of glob segments that matches the project
    // directory relative to the solution root ("tests/Foo/**/*.cs"), whatever the project is called.
    private static bool GlobNamesTestProject(string? fileGlob, IEnumerable<(string Name, string Directory, bool IsTest)> projects)
    {
        if (string.IsNullOrEmpty(fileGlob))
        {
            return false;
        }

        var glob = fileGlob.Replace('\\', '/');
        var projectList = projects.ToList();

        bool SelectsOnlyTests(string globPart, Func<(string Name, string Directory, bool IsTest), string> key)
        {
            var partRegex = "^" + GlobToRegex(globPart) + "$";
            var matched = projectList.Where(p => Regex.IsMatch(key(p), partRegex, RegexOptions.IgnoreCase)).ToList();
            return matched.Count > 0 && matched.All(p => p.IsTest);
        }

        return FirstGlobSegments(glob)
                .SelectMany(ExpandBraceAlternatives)
                .Any(alternative => SelectsOnlyTests(alternative, p => p.Name))
            || ExpandBraceAlternatives(glob)
                .SelectMany(DirectoryPrefixes)
                .Any(prefix => SelectsOnlyTests(prefix, p => p.Directory));
    }

    // The leading directory parts of a brace-expanded glob: "a/b/*.cs" gives "a" and "a/b". Stops at "**" (any depth names
    // no folder) and at a leftover '{' (unterminated; GlobToRegex reports it on the full glob). A part made only of '*'
    // and '/' names nothing.
    private static IEnumerable<string> DirectoryPrefixes(string glob)
    {
        var segments = glob.Split('/');
        for (int count = 1; count < segments.Length; count++)
        {
            var segment = segments[count - 1];
            if (segment == "**" || segment.Contains('{'))
            {
                yield break;
            }

            var prefix = string.Join('/', segments, 0, count);
            if (prefix.Any(c => c != '*' && c != '/'))
            {
                yield return prefix;
            }
        }
    }

    // Expands the first {a,b} group of a glob segment (recursively) into plain alternatives: "{A,B}" gives "A" and "B".
    // A segment with no terminated '{' group comes back unchanged, so GlobToRegex still reports a malformed glob.
    private static IEnumerable<string> ExpandBraceAlternatives(string segment)
    {
        int depth = 0;
        int groupStart = -1;
        for (int i = 0; i < segment.Length; i++)
        {
            if (segment[i] == '{')
            {
                if (depth++ == 0)
                {
                    groupStart = i;
                }
            }
            else if (segment[i] == '}' && depth > 0 && --depth == 0)
            {
                var prefix = segment[..groupStart];
                var suffix = segment[(i + 1)..];
                return SplitTopLevelCommas(segment[(groupStart + 1)..i])
                    .SelectMany(alternative => ExpandBraceAlternatives(prefix + alternative + suffix));
            }
        }

        return [segment];
    }

    // The first path segment of each glob a brace list expands to, skipping any '/' inside {...}: "{A,B}/x.cs" gives
    // "{A,B}", "{A/x.cs,B/y.cs}" gives "A" and "B". No '/' outside a brace list, a leading '/', a segment made only of
    // '*', and an unterminated '{' give nothing; GlobToRegex still reports a malformed glob when the full glob is matched.
    private static IEnumerable<string> FirstGlobSegments(string glob)
    {
        if (!glob.Contains('/'))
        {
            return [];
        }

        int depth = 0;
        int groupStart = -1;
        int groupEnd = -1;
        for (int i = 0; i < glob.Length; i++)
        {
            switch (glob[i])
            {
                case '{':
                    if (depth++ == 0 && groupStart < 0)
                    {
                        groupStart = i;
                    }

                    break;
                case '}' when depth > 0:
                    if (--depth == 0 && groupEnd < 0)
                    {
                        groupEnd = i;
                    }

                    break;
                case '/' when depth == 0:
                    var segment = glob[..i];
                    return segment.Length == 0 || segment.All(c => c == '*') ? [] : [segment];
            }
        }

        if (groupEnd < 0)
        {
            return [];
        }

        var prefix = glob[..groupStart];
        var suffix = glob[(groupEnd + 1)..];
        return SplitTopLevelCommas(glob[(groupStart + 1)..groupEnd])
            .SelectMany(alternative => FirstGlobSegments(prefix + alternative + suffix));
    }

    // Cap on hidden (test-project) match lines counted per project when includeTests is false. These
    // counts only feed the hidden-test-projects note and never consume maxResults.
    private const int HiddenTestMatchCapPerProject = 1000;

    private static string BuildHiddenTestMatchHint(IReadOnlyDictionary<string, int> hiddenCounts, bool hasVisibleHits)
    {
        var total = hiddenCounts.Values.Sum();
        var anyCapped = hiddenCounts.Values.Any(c => c >= HiddenTestMatchCapPerProject);
        var totalText = anyCapped ? $"{total}+" : total.ToString();
        var perProject = string.Join(", ", hiddenCounts
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => $"{kv.Key} {kv.Value}{(kv.Value >= HiddenTestMatchCapPerProject ? "+" : string.Empty)}"));
        return hasVisibleHits
            ? $"+{totalText} more in test projects ({perProject}), hidden because includeTests is false - rerun with includeTests: true to include them."
            : $"{totalText} match(es) in test projects ({perProject}) are hidden because includeTests is false - rerun with includeTests: true to see them.";
    }

    // Recovery pass (empty visible result only): at most this many relaxed candidates are counted,
    // each capped per project, so the extra scan stays cheap. Relaxed hits are never returned.
    private const int RecoveryCandidateLimit = 6;

    private const int RecoveryCountCapPerProject = 1000;

    // Kind: 0 = same pattern with fileGlob dropped, 1 = dotted-name prefix (Foo.Bar.Baz -> Foo.Bar, Foo),
    // 2 = one alternative of a '|' alternation. Candidates are literal case-insensitive substrings.
    // An empty list means there is nothing to relax (no fileGlob, no dotted name, no '|'), and the
    // recovery pass is skipped entirely.
    private static List<(string Text, bool DropGlob, int Kind)> BuildRelaxationCandidates(string pattern, string? fileGlob, bool globMatchedAnyDocument)
    {
        var candidates = new List<(string Text, bool DropGlob, int Kind)>();
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return candidates;
        }

        var hasGlob = !string.IsNullOrEmpty(fileGlob);
        if (hasGlob)
        {
            candidates.Add((pattern, true, 0));
        }

        // Glob-kept candidates cannot hit when the glob matched no document at all.
        var globKeptCanHit = !hasGlob || globMatchedAnyDocument;
        if (globKeptCanHit && Regex.IsMatch(pattern, @"^\w+(\.\w+)+$"))
        {
            var segments = pattern.Split('.');
            for (var length = segments.Length - 1; length >= 1; length--)
            {
                candidates.Add((string.Join(".", segments.Take(length)), false, 1));
            }
        }

        if (globKeptCanHit && pattern.Contains('|'))
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { pattern };
            foreach (var alternative in pattern.Split('|').Select(a => a.Trim()).Where(a => a.Length > 0))
            {
                if (seen.Add(alternative))
                {
                    candidates.Add((alternative, false, 2));
                }
            }
        }

        return candidates.Take(RecoveryCandidateLimit).ToList();
    }

    private static string FormatRecoveryCount(IReadOnlyDictionary<string, int> perProject)
    {
        var sum = perProject.Values.Sum();
        return perProject.Values.Any(c => c >= RecoveryCountCapPerProject) ? $"{sum}+" : sum.ToString();
    }

    private static List<KeyValuePair<string, int>> TopRecoveryProjects(IReadOnlyDictionary<string, int> perProject)
    => perProject.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Take(3).ToList();

    // Runs only when a text search has no visible hit: ONE extra flattened parallel pass counts literal
    // case-insensitive substring hits (no regex) for the relaxed candidates, split into visible and
    // hidden test-project hits and per project. The result is advice text only - relaxed matches are
    // never returned as hits. Returns null when there is nothing to relax or no candidate hit anything.
    private static async Task<string?> BuildRecoveryHintAsync(
        Solution solution,
        IReadOnlyList<(Document Document, string ProjectName, bool IsTest)> documents,
        string pattern, string? fileGlob, bool includeTests, bool effectiveIncludeTests,
        int globMatchedDocCount, string? solutionRoot, CancellationToken cancellationToken)
    {
        var candidates = BuildRelaxationCandidates(pattern, fileGlob, globMatchedDocCount > 0);
        if (candidates.Count == 0)
        {
            return null;
        }

        var hasGlob = !string.IsNullOrEmpty(fileGlob);
        var visible = candidates.Select(_ => new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase)).ToArray();
        var inTests = candidates.Select(_ => new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase)).ToArray();
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Environment.ProcessorCount, TaskScheduler = TaskScheduler.Default };

        await Parallel.ForEachAsync(documents, options, async (item, ct) =>
        {
            var (document, projectName, isTest) = item;
            var globOk = !hasGlob || GlobMatchesFileName(new FilePathWrapper(document.FilePath ?? "", solutionRoot), fileGlob!);
            var active = new List<int>();
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].DropGlob || globOk)
                {
                    active.Add(i);
                }
            }

            if (active.Count == 0)
            {
                return;
            }

            var text = await document.GetTextAsync(ct);
            var counts = new int[candidates.Count];
            foreach (var line in text.ToString().Split('\n'))
            {
                foreach (var i in active)
                {
                    if (line.IndexOf(candidates[i].Text, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        counts[i]++;
                    }
                }
            }

            foreach (var i in active)
            {
                var added = Math.Min(counts[i], RecoveryCountCapPerProject);
                if (added == 0)
                {
                    continue;
                }

                // Candidates that keep the glob share the main pass's view rule; a glob-dropped candidate
                // no longer has the glob naming a test project, so only the includeTests argument counts.
                var hiddenDoc = isTest && !(candidates[i].DropGlob ? includeTests : effectiveIncludeTests);
                (hiddenDoc ? inTests[i] : visible[i]).AddOrUpdate(projectName, added, (_, existing) => Math.Min(RecoveryCountCapPerProject, existing + added));
            }
        });

        var entries = new List<string>();
        for (var i = 0; i < candidates.Count; i++)
        {
            var visibleCount = visible[i].Values.Sum();
            var testCount = inTests[i].Values.Sum();
            if (visibleCount == 0 && testCount == 0)
            {
                continue;
            }

            var label = candidates[i].DropGlob ? $"the same pattern outside fileGlob '{fileGlob}'" : $"'{candidates[i].Text}'";
            string Top(ConcurrentDictionary<string, int> d) => string.Join(", ", TopRecoveryProjects(d).Select(kv => $"{kv.Key} {kv.Value}{(kv.Value >= RecoveryCountCapPerProject ? "+" : string.Empty)}"));
            if (visibleCount > 0)
            {
                var entry = $"{FormatRecoveryCount(visible[i])} for {label} ({Top(visible[i])})";
                if (testCount > 0)
                {
                    entry += $", plus {FormatRecoveryCount(inTests[i])} in test projects ({Top(inTests[i])}; needs includeTests: true)";
                }
                entries.Add(entry);
            }
            else
            {
                entries.Add($"{FormatRecoveryCount(inTests[i])} in test projects for {label} ({Top(inTests[i])}; rerun with includeTests: true)");
            }
        }

        if (entries.Count == 0)
        {
            return null;
        }

        // Suggestion: prefer candidates with visible hits, glob-dropped first, then the longest dotted prefix
        // (most specific), then the alternative with the most hits; fall back to test-project-only candidates.
        int? Pick(Func<int, bool> hasHits)
        {
            var ranked = Enumerable.Range(0, candidates.Count)
                .Where(hasHits)
                .OrderBy(i => candidates[i].Kind)
                .ThenBy(i => candidates[i].Kind == 2 ? -(visible[i].Values.Sum() + inTests[i].Values.Sum()) : i)
                .ToList();
            return ranked.Count > 0 ? ranked[0] : null;
        }

        var fromTestsOnly = false;
        var pick = Pick(i => visible[i].Count > 0);
        if (pick == null)
        {
            pick = Pick(i => inTests[i].Count > 0);
            fromTestsOnly = true;
        }

        string suggestion;
        var chosen = candidates[pick!.Value];
        if (chosen.DropGlob)
        {
            var topProject = TopRecoveryProjects(fromTestsOnly ? inTests[pick.Value] : visible[pick.Value])[0].Key;
            // Advisory text on a read path: when 2+ projects share the name, a project-directory glob would point at
            // an arbitrary one of them, so the hint drops it instead of picking the first.
            string? projectFile;
            var topProjectIsAmbiguous = false;
            try
            {
                projectFile = ProjectLookup.FindProject(solution, topProject, ignoreCase: true)?.FilePath;
            }
            catch (ToolAmbiguousMatchException)
            {
                projectFile = null;
                topProjectIsAmbiguous = true;
            }

            if (topProjectIsAmbiguous)
            {
                suggestion = fromTestsOnly
                    ? "Rerun without fileGlob, with includeTests: true."
                    : "Rerun without fileGlob.";
            }
            else
            {
                var relativeProjectFile = projectFile == null ? string.Empty : new FilePathWrapper(projectFile, solutionRoot).Relative.Replace('\\', '/');
                var slash = relativeProjectFile.LastIndexOf('/');
                var projectDir = slash > 0 ? relativeProjectFile[..slash] : topProject;
                suggestion = fromTestsOnly
                    ? $"Rerun with fileGlob: '{projectDir}/**/*.cs', includeTests: true (or without fileGlob)."
                    : $"Rerun without fileGlob or with fileGlob: '{projectDir}/**/*.cs'.";
            }
        }
        else
        {
            suggestion = fromTestsOnly
                ? $"Rerun with query: '{chosen.Text}', includeTests: true."
                : $"Rerun with query: '{chosen.Text}'.";
        }

        return $"0 matches for '{pattern}'; {string.Join("; ", entries)}. {suggestion}";
    }

    public async Task<SentinelCallToolResult<object>> SearchSolutionText(
        ToolCallReason reason,
        string pattern, string? fileGlob = null, int maxResults = 200, bool includeTests = true, int contextLines = 0,
        CancellationToken cancellationToken = default)
    {
        try
        {
            contextLines = Math.Clamp(contextLines, 0, 10);
            // fold queued/differing disk text first so the read and its recorded hash match disk (plan_stale_read_guard_followups 9e/9f-2)
            await _workspaceManager.FlushPendingFoldsAsync(cancellationToken);
            var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
            IReadOnlyList<string>? ContextOf(IReadOnlyList<string> source, int hit, bool before) => contextLines <= 0 ? null : (before ? source.Skip(Math.Max(0, hit - contextLines)).Take(Math.Min(contextLines, hit)) : source.Skip(hit + 1).Take(contextLines)).Select(ctxLine => ctxLine.Trim()).Select(ctxText => ctxText.Length > 120 ? ctxText[..120] + "…" : ctxText).ToList();

            // Every project (test projects included) is scanned in one flattened pass over documents;
            // includeTests is only a view filter. Test-project matches are counted per project (hidden
            // when includeTests is false) so the otherData note can say exactly what to rerun with.
            var projectScans = solution.Projects
                .Select(p => (Project: p, IsTest: TestProjectDetector.IsTestProject(p)))
                .ToList();
            // FilePathWrapper.Relative is empty unless a root is supplied; a '/'-containing fileGlob
            // is matched against Relative, so omitting the root made every such glob match 0 files.
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            var effectiveIncludeTests = includeTests
                || GlobNamesTestProject(fileGlob, projectScans.Select(s => (
                    s.Project.Name,
                    s.Project.FilePath is { } projectFile
                        ? Path.GetDirectoryName(new FilePathWrapper(projectFile, solutionRoot).Relative)?.Replace('\\', '/') ?? string.Empty
                        : string.Empty,
                    s.IsTest)));
            var documentsToScan = projectScans
                .SelectMany(s => s.Project.Documents.Select(d => (Document: d, ProjectName: s.Project.Name, IsTest: s.IsTest)))
                .ToList();

            // Lightweight hits only (1-based line and column); previews, context and enclosing members are built after the cap, for the kept rows alone.
            var hits = new ConcurrentBag<(Document Document, FilePathWrapper FilePath, int Line, int Column, MatchKind Kind)>();
            var hiddenCounts = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var warnings = new List<string>();
            int globMatchedDocCount = 0;
            Regex? regex = null;
            bool regexPatternValid = true;

            try
            {
                regex = new Regex(pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase, matchTimeout: TimeSpan.FromSeconds(5));
            }
            catch (ArgumentException)
            {
                regexPatternValid = false;
                warnings.Add($"Pattern '{pattern}' is not a valid regex - only literal substring matches are returned.");
            }

            var scanOptions = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Environment.ProcessorCount, TaskScheduler = TaskScheduler.Default };

            await Parallel.ForEachAsync(documentsToScan, scanOptions, async (item, ct) =>
            {
                var (document, projectName, isTest) = item;
                var hidden = isTest && !effectiveIncludeTests;

                var docPath = new FilePathWrapper(document.FilePath ?? "", solutionRoot);
                if (!string.IsNullOrEmpty(fileGlob))
                {
                    if (!GlobMatchesFileName(docPath, fileGlob))
                    {
                        return;
                    }

                    Interlocked.Increment(ref globMatchedDocCount);
                }

                var hiddenAlready = 0;
                if (hidden && hiddenCounts.TryGetValue(projectName, out hiddenAlready) && hiddenAlready >= HiddenTestMatchCapPerProject)
                {
                    return;
                }

                var text = await document.GetTextAsync(ct);
                var lines = text.ToString().Split('\n');
                var docHiddenCount = 0;

                for (int i = 0; i < lines.Length; i++)
                {
                    if (hidden)
                    {
                        if (hiddenAlready + docHiddenCount >= HiddenTestMatchCapPerProject)
                        {
                            break;
                        }
                    }

                    var line = lines[i];
                    var literalCol = line.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
                    Match? regexMatch = null;
                    if (regex != null)
                    {
                        try
                        {
                            var m = regex.Match(line);
                            if (m.Success)
                            {
                                regexMatch = m;
                            }
                        }
                        catch (RegexMatchTimeoutException)
                        {
                        }
                    }

                    if (literalCol < 0 && regexMatch == null)
                    {
                        continue;
                    }

                    if (hidden)
                    {
                        docHiddenCount++;
                        continue;
                    }

                    if (literalCol >= 0)
                    {
                        hits.Add((document, docPath, i + 1, literalCol + 1, MatchKind.Literal));
                    }

                    if (regexMatch != null)
                    {
                        hits.Add((document, docPath, i + 1, regexMatch.Index + 1, MatchKind.Regex));
                    }
                }

                if (docHiddenCount > 0)
                {
                    hiddenCounts.AddOrUpdate(projectName, docHiddenCount, (_, existing) => existing + docHiddenCount);
                }
            });

            // Every visible document was scanned, so `hits` is the complete match set. A ConcurrentBag has no
            // defined enumeration order, so order it by path, line and column (literal before regex at one
            // position) and keep the first hit of each line, which also collapses one file reached through several
            // projects; only then apply the maxResults cap. The kept rows therefore never depend on how the
            // parallel scan was scheduled.
            var orderedHits = hits
                .OrderBy(h => h.FilePath.Absolute, StringComparer.OrdinalIgnoreCase)
                .ThenBy(h => h.Line).ThenBy(h => h.Column).ThenBy(h => h.Kind);
            var uniqueHits = orderedHits.DistinctBy(h => (h.FilePath.Absolute.ToUpperInvariant(), h.Line)).ToList();

            // Counted before the cap: the summary covers every matching line.
            var matchSummary = SummarizeListResult.Build(uniqueHits, h => h.FilePath.Absolute);
            int totalMatchCount = matchSummary.TotalCount;
            var matches = new List<TextSearchMatch>();
            bool? reportedRegexValidity = regexPatternValid ? null : false;
            // Previews, context lines and enclosing members are built for the kept rows only. The kept hits are in
            // path order, so one document's text and syntax root are held at a time.
            DocumentId? renderedDocumentId = null;
            Microsoft.CodeAnalysis.Text.SourceText? renderedText = null;
            string[] renderedLines = [];
            SyntaxNode? renderedRoot = null;
            foreach (var hit in uniqueHits.Take(maxResults))
            {
                if (hit.Document.Id != renderedDocumentId)
                {
                    renderedDocumentId = hit.Document.Id;
                    var documentText = await hit.Document.GetTextAsync(cancellationToken);
                    renderedText = documentText;
                    // Runs once per document among the returned hits only; documents cut by maxResults are never recorded.
                    var wholeText = documentText.ToString();
                    _workspaceManager.RecordObserved(hit.FilePath, wholeText);
                    renderedLines = wholeText.Split('\n');
                    renderedRoot = await hit.Document.GetSyntaxRootAsync(cancellationToken);
                }

                var lineIndex = hit.Line - 1;
                var preview = renderedLines[lineIndex].Trim();
                if (preview.Length > 120)
                {
                    preview = preview[..120] + "…";
                }

                string? enclosingMember = null;
                if (renderedRoot != null && renderedText != null && lineIndex < renderedText.Lines.Count)
                {
                    var lineStart = renderedText.Lines[lineIndex].Start;
                    var lineLength = renderedText.Lines[lineIndex].End - lineStart;
                    var position = lineStart + Math.Clamp(hit.Column - 1, 0, Math.Max(0, lineLength));
                    enclosingMember = EnclosingMemberResolver.GetEnclosingMemberName(renderedRoot, position);
                }

                var match = new TextSearchMatch(hit.FilePath.Absolute, hit.Line, hit.Column, preview, hit.Kind, enclosingMember, ContextOf(renderedLines, lineIndex, before: true), ContextOf(renderedLines, lineIndex, before: false));
                matches.Add(match);
            }

            int returnedMatchCount = matches.Count;
            var hiddenHint = hiddenCounts.IsEmpty
                ? string.Empty
                : BuildHiddenTestMatchHint(hiddenCounts, hasVisibleHits: totalMatchCount > 0);

            if (totalMatchCount == 0)
            {
                // The recovery pass runs only here (empty visible result), never during the main scan.
                var recoveryHint = await BuildRecoveryHintAsync(solution, documentsToScan, pattern, fileGlob, includeTests, effectiveIncludeTests, globMatchedDocCount, solutionRoot, cancellationToken);
                if (!string.IsNullOrEmpty(fileGlob) && globMatchedDocCount == 0)
                {
                    // A glob that matches no document in any project is an empty answer, not a failure.
                    var matchedAgainstDescription = fileGlob.Replace('\\', '/').Contains('/')
                        ? "the solution-relative path"
                        : "the bare filename";
                    var allRelativePaths = solution.Projects
                        .SelectMany(p => p.Documents)
                        .Select(d =>
                        {
                            var wrapper = new FilePathWrapper(d.FilePath ?? "", solutionRoot);
                            // Relative is empty when no solution root is available to resolve against
                            // (e.g. an in-memory solution with no backing .sln/.slnx) - fall back to
                            // Absolute rather than silently dropping a real document from the samples.
                            var path = string.IsNullOrEmpty(wrapper.Relative) ? wrapper.Absolute : wrapper.Relative;
                            return path.Replace('\\', '/');
                        })
                        .Where(p => !string.IsNullOrEmpty(p))
                        .Distinct()
                        .ToList();
                    var sampleRelativePaths = allRelativePaths.Take(3).ToList();
                    var globExampleFolder = PickGlobExampleFolder(allRelativePaths, fileGlob) ?? "MyProject";
                    var sampleText = sampleRelativePaths.Count > 0
                        ? $"Example paths in this solution: {string.Join(", ", sampleRelativePaths)}."
                        : "This solution has no documents to match against.";
                    warnings.Add(
                        $"fileGlob '{fileGlob}' matched 0 documents in any project (matched against {matchedAgainstDescription}), so the search for " +
                        $"'{pattern}' did not run against any document. {sampleText} Rerun without fileGlob: {ToolCallHint.Call("Search", ("mode", "text"), ("query", pattern))}, or root the glob at a project folder, e.g. '{globExampleFolder}/**/*.cs'.");
                }
                else
                {
                    if (hiddenHint.Length > 0 || recoveryHint != null)
                    {
                        warnings.Add($"No matches were found for '{pattern}' (case-insensitive, per line, C# files only).");
                    }
                    else
                    {
                        warnings.Add(
                            $"No matches were found for '{pattern}' as either a literal substring or a regex pattern. Try adjusting the search pattern. Matching is case-insensitive and per line, over C# source files only; a|b alternation is supported. The text may have been reworded, so search for a shorter distinctive fragment, or search each alternative separately. " +
                            $"If you were searching for a known symbol by name, use {ToolCallHint.Call("Search", ("mode", "symbol"))} instead (semantic lookup, not text matching)." +
                            (NoMatchBrowseAdvice(CallableCheck) is { Length: > 0 } advice ? " " + advice : ""));
                    }
                    if (hiddenHint.Length > 0)
                    {
                        warnings.Add(hiddenHint);
                    }
                    else if (!effectiveIncludeTests && documentsToScan.Any(d => d.IsTest))
                    {
                        // Test projects are scanned but their hits hidden; none matched either, yet say so, so a zero is never read as "tests were searched".
                        warnings.Add($"Test projects were excluded from this result (includeTests: false) and hold no match either. To include them: {ToolCallHint.Call("Search", ("mode", "text"), ("query", pattern), ("includeTests", "true"))}.");
                    }
                }
                if (recoveryHint != null)
                {
                    warnings.Add(recoveryHint);
                }
                var justTripped = _workspaceManager.RecordSearchOutcome(0);
                var zeroHitItems = new List<OtherDataItem>();
                if (justTripped)
                {
                    zeroHitItems.Add(new OtherDataItem("OrientationBreaker", string.Join(" ", warnings), FindingSeverity.Warning));
                }
                else if (warnings.Count > 0)
                {
                    zeroHitItems.Add(new OtherDataItem(OtherDataItem.Sources.Search, string.Join(" ", warnings)));
                }
                zeroHitItems.AddRange(NotFoundEvidence.ForZeroHitSearch(solutionRoot, pattern, isRegex: regexPatternValid, searchedScope: string.IsNullOrEmpty(fileGlob) ? null : fileGlob, isInScope: string.IsNullOrEmpty(fileGlob) ? null : path => GlobMatchesFileName(new FilePathWrapper(path, solutionRoot), fileGlob!)));
                return new SentinelCallToolResult<object> { IsError = false, SuccessData = new TextSearchResult(matchSummary, matches, reportedRegexValidity, OtherDataItem.Merge(null, zeroHitItems)) };
            }
            else if (totalMatchCount > returnedMatchCount)
            {
                warnings.Add($"{totalMatchCount} matches found, returning the first {returnedMatchCount}. Narrow fileGlob/pattern or increase maxResults to see more.");
            }

            _workspaceManager.RecordSearchOutcome(totalMatchCount);

            string? warning = warnings.Count > 0 ? string.Join(" ", warnings) : null;
            var payloadItems = new List<OtherDataItem>();
            if (hiddenHint.Length > 0)
            {
                payloadItems.Add(new OtherDataItem(OtherDataItem.Sources.Search, hiddenHint));
            }
            if (warning is not null)
            {
                payloadItems.Add(new OtherDataItem(OtherDataItem.Sources.Search, warning, FindingSeverity.Caution));
            }
            return new SentinelCallToolResult<object> { IsError = false, SuccessData = new TextSearchResult(matchSummary, matches, reportedRegexValidity, OtherDataItem.Merge(null, payloadItems)) };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Search (mode: text) failed for '{Pattern}'", pattern);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "Search (mode: text)")
            };
        }
    }

    // Picks the folder shown in the zero-match glob hint: the first path segment of the candidate whose folder shares the
    // longest case-insensitive prefix with the glob's first segment; the first candidate's folder when none shares a character.
    private static string? PickGlobExampleFolder(IEnumerable<string> relativePaths, string fileGlob)
    {
        var globFolder = fileGlob.Replace('\\', '/').Split('/')[0];
        string? best = null;
        var bestPrefix = 0;
        foreach (var path in relativePaths)
        {
            var folder = path.Split('/')[0];
            if (string.IsNullOrEmpty(folder))
            {
                continue;
            }

            best ??= folder;
            var prefix = 0;
            while (prefix < folder.Length && prefix < globFolder.Length
                && char.ToUpperInvariant(folder[prefix]) == char.ToUpperInvariant(globFolder[prefix]))
            {
                prefix++;
            }

            if (prefix > bestPrefix)
            {
                best = folder;
                bestPrefix = prefix;
            }
        }

        return best;
    }

    // Adds the zero-hit EditAttribution note to a non-text search that matched nothing. Text mode adds its own notes inside SearchSolutionText.
    // A symbol search first tries the recorded edit effect for its query (EditEffectEvidence); when that names a rename or move, it replaces the attribution lookup.
    public SentinelCallToolResult<object> AddZeroHitEvidence(SearchMode mode, string? query, SentinelCallToolResult<object> result)
    {
        // Zero hit is judged from SuccessData alone (IsZeroHit).
        if (result.IsError || mode == SearchMode.text || !IsZeroHit(result.SuccessData))
        {
            return result;
        }

        var notes = ZeroHitEvidence.For(mode, query, _workspaceManager.GetSolutionRoot());
        if (notes.Count == 0)
        {
            return result;
        }

        if (result.SuccessData is IOtherDataResult data)
        {
            return result with { SuccessData = data.WithOtherData(notes) };
        }

        return result;
    }

    // A relationship result is a zero hit when its Summary counts none, a wrapper when it has no rows; a broadened
    // relationship result (null Relationships) and a dictionary are never one; any other collection is one when empty.
    private static bool IsZeroHit(object? data)
    {
        return data switch
        {
            CallersSearchResult callers => callers.Summary.TotalCount == 0,
            ImplementationsSearchResult implementations => implementations.Summary.TotalCount == 0,
            ReferencesSearchResult references => references.Summary.TotalCount == 0,
            SymbolListResult symbolList => symbolList.Symbols.Count == 0,
            SymbolSearchResult symbols => symbols.Matches.Count == 0,
            SymbolRelationshipsResult relationships => relationships.Relationships is { Count: 0 },
            TypeMembersResult typeMembers => typeMembers.Members.Count == 0,
            System.Collections.IDictionary => false,
            System.Collections.ICollection collection => collection.Count == 0,
            _ => false,
        };
    }

    // Globs without a path separator (e.g. "*.cs", "OrderService.cs") are matched against the
    // bare filename so callers can filter by name without knowing the file's directory. Globs
    // with a separator (e.g. "**/OrderService.cs", "ContosoOrders.Core/*.cs") are matched against
    // the path relative to the solution root instead -> matching them against Path.GetFileName()
    // would strip the very directory segment the glob is testing for, so a glob like "**/*.cs"
    // could never match anything.
    private static bool GlobMatchesFileName(FilePathWrapper filePath, string glob)
    {
        var normalizedGlob = glob.Replace('\\', '/');
        var candidate = normalizedGlob.Contains('/') ? filePath.Relative.Replace('\\', '/') : Path.GetFileName(filePath.Absolute);
        var regexPattern = "^" + GlobToRegex(normalizedGlob) + "$";
        return Regex.IsMatch(candidate, regexPattern, RegexOptions.IgnoreCase);
    }

    // Translates glob syntax to a regex fragment: "**/" matches any depth (including none),
    // a lone "**" matches anything, a single "*"/"?" stay within one path segment so they don't
    // accidentally cross a "/" boundary, "{a,b,...}" becomes alternation (each alternative
    // translated recursively, so nested wildcards/classes inside a brace group still work), and
    // "[abc]"/"[!abc]" become a (possibly negated) regex character class. Any other unsupported
    // construct - or a "{"/"[" with no matching close - throws GlobSyntaxException naming the
    // offending character and index, rather than silently Regex.Escape-ing it into a literal that
    // will never match any real file (see docs/current/blockers/
    // blocking_error_search_fileglob_brace_pattern_silently_matches_nothing.md).
    private static string GlobToRegex(string glob)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < glob.Length)
        {
            if (glob[i] == '*' && i + 1 < glob.Length && glob[i + 1] == '*')
            {
                if (i + 2 < glob.Length && glob[i + 2] == '/')
                {
                    sb.Append("(?:.*/)?");
                    i += 3;
                }
                else
                {
                    sb.Append(".*");
                    i += 2;
                }
            }
            else if (glob[i] == '*')
            {
                sb.Append("[^/]*");
                i++;
            }
            else if (glob[i] == '?')
            {
                sb.Append("[^/]");
                i++;
            }
            else if (glob[i] == '{')
            {
                int depth = 1;
                int j = i + 1;
                while (j < glob.Length && depth > 0)
                {
                    if (glob[j] == '{')
                    {
                        depth++;
                    }
                    else if (glob[j] == '}')
                    {
                        depth--;
                    }
                    j++;
                }

                if (depth != 0)
                {
                    throw new GlobSyntaxException(
                        $"fileGlob '{glob}' has an unterminated '{{' starting at index {i}. " +
                        "Close it with '}', e.g. '{Foo,Bar}'.");
                }

                var inner = glob[(i + 1)..(j - 1)];
                var alternatives = SplitTopLevelCommas(inner);
                if (alternatives.Count < 2)
                {
                    throw new GlobSyntaxException(
                        $"fileGlob '{glob}' has a '{{...}}' group at index {i} with no top-level ',' " +
                        "separator. Brace alternation needs at least two comma-separated options, e.g. '{Foo,Bar}'.");
                }

                sb.Append("(?:").Append(string.Join('|', alternatives.Select(GlobToRegex))).Append(')');
                i = j;
            }
            else if (glob[i] == '}')
            {
                throw new GlobSyntaxException(
                    $"fileGlob '{glob}' has an unmatched '}}' at index {i} with no preceding '{{'.");
            }
            else if (glob[i] == '[')
            {
                int j = glob.IndexOf(']', i + 1);
                if (j < 0)
                {
                    throw new GlobSyntaxException(
                        $"fileGlob '{glob}' has an unterminated '[' starting at index {i}. " +
                        "Close it with ']', e.g. '[abc]' or '[!abc]'.");
                }

                var body = glob[(i + 1)..j];
                var negate = body.StartsWith('!');
                if (negate)
                {
                    body = body[1..];
                }

                if (body.Length == 0)
                {
                    throw new GlobSyntaxException(
                        $"fileGlob '{glob}' has an empty '[...]' character class at index {i}. " +
                        "List at least one character, e.g. '[abc]' or '[!abc]'.");
                }

                var escapedBody = Regex.Escape(body).Replace("\\-", "-");
                sb.Append('[').Append(negate ? "^" : "").Append(escapedBody).Append(']');
                i = j + 1;
            }
            else if (glob[i] == ']')
            {
                throw new GlobSyntaxException(
                    $"fileGlob '{glob}' has an unmatched ']' at index {i} with no preceding '['.");
            }
            else
            {
                sb.Append(Regex.Escape(glob[i].ToString()));
                i++;
            }
        }

        return sb.ToString();
    }

    // Splits a "{...}" group's inner text on top-level commas only - a comma inside a nested
    // "{...}" (e.g. "{a,{b,c}}") stays part of that nested group instead of splitting the outer one.
    private static List<string> SplitTopLevelCommas(string inner)
    {
        var parts = new List<string>();
        int depth = 0;
        int start = 0;
        for (int k = 0; k < inner.Length; k++)
        {
            if (inner[k] == '{')
            {
                depth++;
            }
            else if (inner[k] == '}')
            {
                depth--;
            }
            else if (inner[k] == ',' && depth == 0)
            {
                parts.Add(inner[start..k]);
                start = k + 1;
            }
        }

        parts.Add(inner[start..]);
        return parts;
    }

    public async Task<SentinelCallToolResult<object>> GetOperationDetail(
        ToolCallReason reason,
        string changeId, string? filter = null, int maxItems = 50, int offset = 0,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var solutionRoot = _workspaceManager.GetSolutionRoot();
            var blobPath = OperationBlobWriter.FindBlobPath(changeId, solutionRoot);
            if (blobPath == null)
            {
                return new SentinelCallToolResult<object>()
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"No operation blob found for changeId '{changeId}'. Verify the changeId, or check that a solution is loaded. Operation blobs older than {RuntimeStateRetention.OperationsMaxAge.TotalDays:0} days, and all but the newest {RuntimeStateRetention.OperationsMaxCount}, are deleted when a solution loads (the newest 24 hours are always kept).")
                };
            }

            var json = await File.ReadAllTextAsync(blobPath, cancellationToken);
            var doc = JsonSerializer.Deserialize<JsonElement>(json);
            var allItems = doc.GetProperty("items").EnumerateArray().Select(e => JsonSerializer.Deserialize<OperationItemRecord>(e.GetRawText())!).ToList();
            OperationItemRecord.ResolveAfterSources(allItems);
            IEnumerable<OperationItemRecord> filtered = allItems;
            if (!string.IsNullOrEmpty(filter))
            {
                if (filter.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                {
                    var pathFilter = filter[5..];
                    filtered = allItems.Where(r => r.FilePath.Contains(pathFilter, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    var outcome = ResolveOutcomeFilter(filter);
                    if (outcome is null)
                    {
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = true,
                            ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"Unknown filter \"{filter}\". Accepted prefixes: fail/err -> failures, warn/skip -> skipped, ok/pass/info/success -> succeeded, roll/revert/undo -> rolledback. Use file:<path> to filter by path, or omit for all items.")
                        };
                    }

                    filtered = allItems.Where(r => r.Outcome == outcome.Value);
                }
            }

            var filteredList = filtered.ToList();
            var safeOffset = Math.Max(0, offset);
            var slice = filteredList.Skip(safeOffset).Take(maxItems).ToList();
            var nextOffset = safeOffset + slice.Count;
            var hasMore = nextOffset < filteredList.Count;
            return new SentinelCallToolResult<object>()
            {
                IsError = false,
                SuccessData = new OperationDetailResult
                {
                    ChangeId = changeId,
                    BlobName = Path.GetFileName(blobPath),
                    TotalItems = filteredList.Count,
                    ReturnedItems = slice.Count,
                    Offset = safeOffset,
                    NextOffset = hasMore ? nextOffset : null,
                    Filter = filter,
                    Items = slice,
                }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetOperationDetail failed for '{ChangeId}'", changeId);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetOperationDetail")
            };
        }
    }

    // Maps a human-readable filter string to an ItemRecordOutcome via prefix matching.
    // Returns null when the prefix is unrecognised so the caller can return a helpful error.
    private static ItemRecordOutcome? ResolveOutcomeFilter(string filter)
    {
        string f = filter.ToLowerInvariant();
        if (f.StartsWith("fail") || f.StartsWith("err"))
            return ItemRecordOutcome.Failed;
        if (f.StartsWith("skip") || f.StartsWith("warn"))
            return ItemRecordOutcome.Skipped;
        if (f.StartsWith("ok") || f.StartsWith("pass") || f.StartsWith("info") || f.StartsWith("success") || f.StartsWith("succeed"))
            return ItemRecordOutcome.Succeeded;
        if (f.StartsWith("roll") || f.StartsWith("revert") || f.StartsWith("undo"))
            return ItemRecordOutcome.RolledBack;
        if (f.StartsWith("manual") || f.StartsWith("needs_manual"))
            return ItemRecordOutcome.NeedsManualReview;
        return null;
    }

    private static string GetMethodOrCtorName(BaseMethodDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => m.Identifier.Text,
        ConstructorDeclarationSyntax c => c.Identifier.Text,
        _ => ""
    };

    private static string BuildSignature(BaseMethodDeclarationSyntax method)
    {
        var modifiers = method.Modifiers.ToString();
        var name = GetMethodOrCtorName(method);
        var parameters = method.ParameterList.ToString();
        if (method is MethodDeclarationSyntax m)
        {
            var returnType = m.ReturnType.ToString();
            var typeParams = m.TypeParameterList?.ToString() ?? "";
            return string.IsNullOrEmpty(modifiers) ? $"{returnType} {name}{typeParams}{parameters}" : $"{modifiers} {returnType} {name}{typeParams}{parameters}";
        }

        return string.IsNullOrEmpty(modifiers) ? $"{name}{parameters}" : $"{modifiers} {name}{parameters}";
    }

    private static List<MethodAttributeInfo> ExtractAttributes(BaseMethodDeclarationSyntax method) => method.AttributeLists.SelectMany(al => al.Attributes).Select(a => new MethodAttributeInfo { Name = a.Name.ToString(), Arguments = a.ArgumentList?.Arguments.ToString() ?? "", }).ToList();

    private static List<LocalFunctionStatementSyntax> FindLocalFunctions(SyntaxNode root, string name)
    {
        var all = root.DescendantNodes().OfType<LocalFunctionStatementSyntax>().ToList();
        var exact = all.Where(l => l.Identifier.Text.Equals(name, StringComparison.Ordinal)).ToList();
        return exact.Count > 0 ? exact : all.Where(l => l.Identifier.Text.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Owner text for a local function ("Type.Member", or whichever part exists) and, when the containing member is a
    /// method or constructor, its name for a GetMethodSource retry (null otherwise).
    /// </summary>
    private static (string Owner, string? RetryMethodName) DescribeLocalFunctionContainer(LocalFunctionStatementSyntax local)
    {
        var member = local.Ancestors().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault();
        var typeName = GetNearestTypeName(local);
        string? memberName = member switch
        {
            BaseMethodDeclarationSyntax m => GetMethodOrCtorName(m),
            PropertyDeclarationSyntax p => p.Identifier.Text,
            FieldDeclarationSyntax f => f.Declaration.Variables.FirstOrDefault()?.Identifier.Text,
            _ => null,
        };
        var owner = typeName != null && memberName != null ? $"{typeName}.{memberName}" : typeName ?? memberName ?? "file scope";
        var retry = member is BaseMethodDeclarationSyntax ? memberName : null;
        return (owner, retry);
    }

    private static string BuildLocalFunctionSignature(LocalFunctionStatementSyntax local)
    {
        var modifiers = local.Modifiers.ToString();
        var typeParams = local.TypeParameterList?.ToString() ?? "";
        var text = $"{modifiers} {local.ReturnType} {local.Identifier.Text}{typeParams}{local.ParameterList}";
        return System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Replace("( ", "(").Replace(" )", ")").Trim();
    }

    private static List<MethodAttributeInfo> ExtractLocalFunctionAttributes(LocalFunctionStatementSyntax local) => local.AttributeLists.SelectMany(al => al.Attributes).Select(a => new MethodAttributeInfo { Name = a.Name.ToString(), Arguments = a.ArgumentList?.Arguments.ToString() ?? "", }).ToList();

    /// <summary>
    /// Lists the local functions that share a name GetMethodSource could not resolve to one method: each container, the
    /// first five with a retry (GetMethodSource on a containing method, and ReadFile by line range for the first).
    /// </summary>
    private static string BuildLocalFunctionListing(IReadOnlyList<LocalFunctionStatementSyntax> locals, string name, string requestedFilePath)
    {
        var descriptions = new List<string>();
        var hints = new List<string>();
        for (var i = 0; i < Math.Min(locals.Count, 5); i++)
        {
            var span = locals[i].GetLocation().GetLineSpan();
            var (owner, retryMethod) = DescribeLocalFunctionContainer(locals[i]);
            descriptions.Add($"inside {owner} (lines {span.StartLinePosition.Line + 1}-{span.EndLinePosition.Line + 1})");
            if (retryMethod != null)
            {
                hints.Add($"To read the one inside {owner}: {ToolCallHint.Call("GetMethodSource", ("filePath", requestedFilePath), ("methodName", retryMethod))}.");
            }
            if (i == 0)
            {
                hints.Add($"To read the first by line range: {ToolCallHint.Call("ReadFile", ("filePath", requestedFilePath), ("startLine", (span.StartLinePosition.Line + 1).ToString()), ("endLine", (span.EndLinePosition.Line + 1).ToString()))}.");
            }
        }
        var more = locals.Count > 5 ? $" (+{locals.Count - 5} more)" : "";
        var head = $"'{name}' exists in this file as {locals.Count} local function{(locals.Count == 1 ? "" : "s")}, not a method: {string.Join("; ", descriptions)}{more}.";
        return hints.Count == 0 ? head : head + " " + string.Join(" ", hints);
    }

    // Paths a caller can page in a stored Envelope result: the marshaller's recorded omitted paths when the file has them (the
    // first is the default), else the largest arrays and strings of the stored envelope.
    private static IReadOnlyList<string> EnvelopePagePaths(ResultWrapper stored, JsonNode root)
    {
        var recorded = (stored.Omitted ?? [])
            .Select(p => p.Path)
            .Where(p => ResultPager.SelectNode(root, p) is JsonArray or JsonValue)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (recorded.Count > 0)
        {
            return recorded;
        }

        var pageable = ResultPager.PageablePaths(root, 8);
        if (pageable.Any())
        {
            return pageable;
        }

        return ResultPager.SelectNode(root, "errorData.message") is JsonValue message
            && message.TryGetValue(out string? messageText)
            && ResultPager.SplitLines(messageText).Count > 1
                ? ["errorData.message"]
                : pageable;
    }

    // GetLargeResult for a stored Envelope file that carries a Sequence (proposal_sequence_pager.md slice 6, Decided 10): offset
    // and limit count sequence units (list records interleaved, or lines), the page is built by SequencePager.BuildPage from the
    // stored full envelope, and path is ignored (with a note). The response is one EnvelopePageResult - the page cursor
    // (offset/returned/total/nextOffset/hasMoreData) plus the page in the full envelope shape - and the envelope level keeps no
    // cursor of its own beyond the hasMoreData flag (omitted when false). BuildPage gets the budget the marshaller uses (LargeResultHelper.DefaultBudgetChars
    // minus LargeResultHelper.PageSafetyMarginChars, a small digits margin; no echo reserve, as echo and stamps are added on top) for the WHOLE response: the wrapper around the page is measured and the
    // page budget reduced by the excess, so the marshaller finds the response within budget and neither re-pages it nor gives it
    // a new resultId. No ResultPager.Fit refit: the page is already built to the budget.
    private SentinelCallToolResult<object> PageSequence(
        ResultWrapper stored, string? path, int offset, int? limit, string resultId)
    {
        const int maxAttempts = 6;
        JsonSerializerOptions wire = SentinelToolFactory.NullOmittingSdkOptions;
        var full = (JsonObject)stored.Data!;
        SequenceDescriptor sequence = stored.Sequence!;
        int budget = LargeResultHelper.DefaultBudgetChars - LargeResultHelper.PageSafetyMarginChars;
        int unitLimit = limit is > 0 ? limit.Value : 0;
        string unit = sequence.Kind == SequenceKind.Lines ? "lines" : "records";

        string FetchHint(int nextOffset) => LargeResultHints.FetchCall(resultId, offset: nextOffset);

        SentinelCallToolResult<object> Wrap(SequencePage built)
        {
            bool more = built.NextOffset is not null;
            // The page record is the only cursor: the stored tool's own hasMoreData/nextOffset would contradict it,
            // so the inner envelope copy carries neither.
            SequenceMessages.StripToolPaging(built.Page);
            SequenceMessages.MarkPartialPage(full, sequence, built);
            string message = SequenceMessages.ForPage(full, sequence, built, built.NextOffset is { } next ? FetchHint(next) : null);
            if (!string.IsNullOrWhiteSpace(path))
            {
                message += $" Note: this result is paged by sequence unit ({unit}), so offset counts {unit} and path '{path.Trim()}' was ignored.";
            }

            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = new EnvelopePageResult
                {
                    Path = EnvelopePageResult.DisplayPath(sequence.Paths),
                    Offset = built.Offset,
                    Returned = built.Returned,
                    Total = built.Total,
                    Unit = unit,
                    NextOffset = built.NextOffset,
                    HasMoreData = more,
                    Envelope = built.Page,
                    OtherData = built.ContractViolation
                        ? new List<OtherDataItem>
                        {
                            new OtherDataItem(OtherDataItem.Sources.GetLargeResult, message),
                            new OtherDataItem(OtherDataItem.Sources.GetLargeResult, $"One unit is larger than a page ({built.ViolationDetail}); it is returned alone, whole, and paging continues after it.", FindingSeverity.Caution),
                        }
                        : new List<OtherDataItem>
                        {
                            new OtherDataItem(OtherDataItem.Sources.GetLargeResult, message),
                        },
                },
                // The non-optional envelope flag is kept truthful (a false here while the page has more would stop a reader);
                // nextOffset is not repeated at the envelope level.
                HasMoreData = more,
                // Server-side marker (never serialized): this page is already cut to the budget, so the marshaller must neither
                // re-page it nor store it under a new resultId when one oversize unit leaves it over budget. The factory also
                // raises OversizeUnitSignal, which keeps the offload filter from storing it in every mode (no marshaller runs in mode off).
                Paging = PagingHints.ForAlreadyPagedPage(),
            };
        }

        int WireLength(SentinelCallToolResult<object> result) =>
            JsonSerializer.Serialize(result, wire.GetTypeInfo(typeof(object))).Length;

        int innerBudget = budget;
        SequencePage page = SequencePager.BuildPage(full, sequence, offset, unitLimit, innerBudget, wire);
        SentinelCallToolResult<object> response = Wrap(page);
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            int excess = WireLength(response) - budget;
            if (excess <= 0 || page.Returned <= 1)
            {
                break;
            }

            // Shrink from the size the page actually has, not from the budget it was given: the page stops up to one unit
            // short of that budget, so a small excess taken off the budget can leave the same units on every retry.
            innerBudget = page.EstimatedChars - excess;
            page = SequencePager.BuildPage(full, sequence, offset, unitLimit, innerBudget, wire);
            response = Wrap(page);
        }

        if (page.ContractViolation)
        {
            // A stored page is the one place a violation can be seen after the first response, and the static builder has no logger of
            // its own, so the server log gets it here (the marshaller logs the same page again when it sees it over budget).
            _logger.LogWarning(
                "Tool GetLargeResult page of result {ResultId} breaks the paging unit contract: {Detail}",
                resultId,
                page.ViolationDetail);
        }

        return response;
    }

    // GetLargeResult for a stored ResultWrapperType.Envelope file (plan_wire_result_marshaller.md Step 5): the stored Data is the
    // full wire envelope, so a page is a slice of one array (elements) or string (whole lines) addressed by an OmittedPart-style
    // path. The page is fitted to LargeResultHelper.DefaultBudgetChars minus LargeResultHelper.PageSafetyMarginChars (no echo reserve; echo and stamps are added on top) with ResultPager, so
    // the marshaller, which uses the same budget, never cuts it again, and the offload filter never sees it over its threshold.
    private static SentinelCallToolResult<object> PageEnvelope(
        ResultWrapper stored, string? path, int offset, int? limit, string resultId)
    {
        JsonSerializerOptions wire = SentinelToolFactory.NullOmittingSdkOptions;
        JsonNode root = stored.Data!;
        IReadOnlyList<string> available = EnvelopePagePaths(stored, root);
        string availableText = available.Count == 0 ? "none" : string.Join(", ", available);

        string FetchHint(int? fromOffset, string forPath) => LargeResultHints.FetchCall(resultId, offset: fromOffset, path: forPath);

        string? effectivePath = string.IsNullOrWhiteSpace(path) ? available.FirstInOrderOrDefault() : path.Trim();
        if (effectivePath is null)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.NotFound,
                    "The stored result has no array or multi-line string to page. It was stored whole; re-run the tool with narrower arguments.")
            };
        }

        JsonNode? node = ResultPager.SelectNode(root, effectivePath);
        if (node is null)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.NotFound, DescribeMissingPagePath(effectivePath, available, availableText, FetchHint))
            };
        }

        JsonArray? array = node as JsonArray;
        string? text = node is JsonValue value && value.TryGetValue(out string? s) ? s : null;
        if (array is null && text is null)
        {
            var children = node is JsonObject obj ? $" Its properties: {string.Join(", ", obj.Select(p => effectivePath + "." + p.Key))}." : string.Empty;
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument,
                    $"Path '{effectivePath}' is a {node.GetValueKind().ToString().ToLowerInvariant()}, and only arrays and strings can be paged.{children} Pageable paths: {availableText}.")
            };
        }

        List<string>? lines = text is null ? null : ResultPager.SplitLines(text);
        string unit = array is not null ? ResultPager.UnitItems : ResultPager.UnitLines;
        int total = array?.Count ?? lines!.Count;
        int start = Math.Clamp(offset, 0, total);
        // Omitted limit: the page is as many elements or lines as fit the budget (default fills the budget; plan_wire_result_marshaller).
        int want = limit is null ? total - start : Math.Min(Math.Max(1, limit.Value), total - start);
        int budget = LargeResultHelper.DefaultBudgetChars - LargeResultHelper.PageSafetyMarginChars;

        SentinelCallToolResult<object> Build(int count, string? warning)
        {
            // count 0 with elements left means the next element or line alone is larger than a page: step over it.
            bool skippedOne = count == 0 && start < total;
            int next = skippedOne ? start + 1 : start + count;
            bool more = next < total;
            var page = new EnvelopePageResult
            {
                Path = effectivePath,
                Offset = start,
                Returned = count,
                Total = total,
                Unit = unit,
                NextOffset = more ? next : null,
                HasMoreData = more,
                Items = array is null ? null : new JsonArray(array.Skip(start).Take(count).Select(n => n?.DeepClone()).ToArray()),
                Text = array is not null ? null : string.Concat(lines!.Skip(start).Take(count)),
                OtherData = warning is null
                    ? null
                    : new List<OtherDataItem> { new OtherDataItem(OtherDataItem.Sources.GetLargeResult, warning, FindingSeverity.Caution) },
            };
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = page,
                HasMoreData = more,
                NextOffset = more ? next : null,
                // This path-based page is already fitted to the budget by the loop below (an element larger than a page is stepped
                // over, never returned), so the marshaller must not cut or store it again.
                Paging = PagingHints.ForAlreadyPagedPage(),
            };
        }

        int WireLength(SentinelCallToolResult<object> result) =>
            JsonSerializer.Serialize(result, wire.GetTypeInfo(typeof(object))).Length;

        int count = want;
        if (want > 0 && WireLength(Build(want, null)) > budget)
        {
            string trial = JsonSerializer.Serialize(Build(want, null), wire.GetTypeInfo(typeof(object)));
            var (_, omitted) = ResultPager.Fit(JsonNode.Parse(trial)!, budget, wire, typeof(EnvelopePageResult));
            string mainPath = "successData." + (array is not null ? "items" : "text");
            // A cut anywhere but the page's own list or text means a single element is itself too big for a page.
            count = omitted.Any(p => p.Path != mainPath)
                ? 0
                : omitted.FirstInOrderOrDefault(p => p.Path == mainPath)?.Returned ?? want;
        }

        // The warning is part of the page, so it is measured with it (the warning names the count it explains).
        string? WarningFor(int pageCount)
        {
            if (pageCount == 0 && want > 0)
            {
                return array is not null
                    ? $"Element {start} of '{effectivePath}' is larger than one page and was skipped. Page inside it with {FetchHint(null, $"{effectivePath}[{start}]")}, and continue this list from offset {start + 1}."
                    : $"Line {start} of '{effectivePath}' is longer than one page and was skipped; continue from offset {start + 1}.";
            }

            return limit is not null && pageCount < want
                ? $"Page shrunk from {want} to {pageCount} {unit} to stay under the size threshold. Call {FetchHint(start + pageCount, effectivePath)} to continue."
                : null;
        }

        while (count > 0 && WireLength(Build(count, WarningFor(count))) > budget)
        {
            count = count > 1 ? count - Math.Max(1, count / 10) : 0;
        }

        return Build(count, WarningFor(count));
    }

    // Facts and options for a page path that selects nothing in the stored result: what was searched, pageable paths ranked by their
    // last segment (the shared prefix such as successData would make every path look similar) with a prefilled fetch call, or the
    // no-similar-name fact with a fetch call for the first pageable path, then the full list of pageable paths.
    private static string DescribeMissingPagePath(string wantedPath, IReadOnlyList<string> available, string availableText, Func<int?, string, string> fetchHint)
    {
        static string LastSegment(string path)
        {
            var segment = path[(path.LastIndexOf('.') + 1)..];
            var bracket = segment.IndexOf('[');
            return bracket >= 0 ? segment[..bracket] : segment;
        }

        var parts = new List<string>
        {
            $"Path '{wantedPath}' was not found in the stored result ({available.Count} pageable path(s) searched; paths use property names separated by dots and [i] array indexes, for example successData.items[0].list)."
        };

        var candidates = NameCandidates.Rank(LastSegment(wantedPath), available, LastSegment);
        foreach (var candidate in candidates)
        {
            parts.Add($"Did you mean '{candidate.Item}'? Retry with {fetchHint(null, candidate.Item)}.");
        }

        if (candidates.Count == 0)
        {
            parts.Add($"No pageable path has a name similar to '{wantedPath}'.");
            if (available.Count > 0)
            {
                parts.Add($"{fetchHint(null, available[0])} pages the first pageable path.");
            }
        }

        parts.Add($"Pageable paths: {availableText}.");
        return string.Join(" ", parts);
    }

    // Facts for a GetLargeResult call that resolved to no stored result file: the resultId asked for, the number of stored
    // results, and a prefilled fetch call for the most recent one as an option.
    private static string DescribeLargeResultMiss(string solutionRoot, string resultId)
    {
        var dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(solutionRoot, ".roslynsentinel", "largeresults"));
        var stored = Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "largeresult_*.json").OrderByDescending(f => System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList()
            : [];
        var parts = new List<string> { $"No stored result matches resultId '{resultId}'." };

        var recentIds = stored.Take(3)
            .Select(f => System.IO.Path.GetFileNameWithoutExtension(f))
            .Select(n => n[(n.LastIndexOf('_') + 1)..])
            .ToList();
        parts.Add($"The largeresults directory (.roslynsentinel/largeresults under the solution root) holds {stored.Count} stored result(s).");
        if (recentIds.Count > 0)
        {
            parts.Add($"Most recent resultId: '{recentIds[0]}'; {LargeResultHints.FetchCall(recentIds[0])} pages it.");
        }

        return string.Join(" ", parts);
    }

    // Returned for a stored file GetLargeResult cannot read: one written before the result marshaller (Raw or a typed list wrapper,
    // plan_wire_result_marshaller.md Step 10) or with a Type name that no longer exists. Only Envelope files are written now.
    private const string StoredResultFromOlderServerMessage =
        "This stored result was written by an older server version and cannot be paged; repeat the original call.";

    private static SentinelCallToolResult<object> StoredResultFromOlderServer() =>
    new()
    {
        IsError = true,
        ErrorData = new ResultError(ToolErrorCode.NotFound, StoredResultFromOlderServerMessage)
    };

    public async Task<SentinelCallToolResult<object>> GetLargeResult(
        ToolCallReason reason,
        string resultId,
        int? limitOrNull = null,
        int offset = 0,
        string? path = null,
        CancellationToken cancellationToken = default)
    {
        var solutionRoot = _workspaceManager.GetSolutionRoot();
        string? resolvedPath = null;

        // resultId goes into a file search pattern: anything but letters and digits (a path, a wildcard) is a miss.
        if (!string.IsNullOrEmpty(resultId) && resultId.All(char.IsAsciiLetterOrDigit) && !string.IsNullOrEmpty(solutionRoot))
        {
            var dir = System.IO.Path.Combine(solutionRoot, ".roslynsentinel", "largeresults");
            if (Directory.Exists(dir))
            {
                resolvedPath = Directory
                    .EnumerateFiles(dir, $"largeresult_*_{resultId}.json")
                    .FirstInOrderOrDefault();
            }
        }
        if (resolvedPath == null)
        {
            if (string.IsNullOrEmpty(solutionRoot))
            {
                return new SentinelCallToolResult<object>
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.SolutionNotLoaded,
                                               SolutionNotLoadedMessage.Build(_workspaceManager.LoadState) + " Offloaded results are stored under the solution root, so they cannot be located until a solution is loaded; the file itself is still on disk under .roslynsentinel/largeresults.")
                };
            }

            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.NotFound, DescribeLargeResultMiss(solutionRoot, resultId))
            };
        }

        try
        {
            var json = await File.ReadAllTextAsync(resolvedPath, cancellationToken);
            ResultWrapper all = JsonSerializer.Deserialize<ResultWrapper>(json, _jsonOptions) ?? new ResultWrapper();

            if (all.Data == null)
            {
                return new SentinelCallToolResult<object>
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.Exception, "Result file has no SuccessData payload - it may be corrupt.")
                };
            }

            // Only Envelope files are written now. A numeric Type that names no member is the one old file that deserializes without a
            // JsonException (an unknown Type name throws one, handled below).
            if (all.Type != ResultWrapperType.Envelope)
            {
                return StoredResultFromOlderServer();
            }

            // A stored sequence (marshaller sequence pager) is paged by unit; files without one (Fit-path results) keep the path flow.
            if (all.Sequence is { Kind: not SequenceKind.None } && all.Data is JsonObject)
            {
                return PageSequence(all, path, offset, limitOrNull, resultId);
            }

            return PageEnvelope(all, path, offset, limitOrNull, resultId);
        }
        catch (JsonException ex)
        {
            // An old file whose Type name was deleted (Raw, a typed list wrapper) cannot be deserialized. The exception text names
            // internal types and paths, so it goes to the server log only.
            _logger.LogInformation(ex, "GetLargeResult could not deserialize stored result {ResultId}; treating it as written by an older server", resultId);
            return StoredResultFromOlderServer();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GetLargeResult failed to read stored result {ResultId}", resultId);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.Exception,
                              "Failed to read the stored result file. See the server log for details.")
            };
        }
    }
}
