using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Advanced;

public record SwitchCaseInfo(
    string CaseLabel,
    List<string> AssignedVariables,
    bool HasMultipleAssignments);

public record SwitchConversionAnalysis(
    bool IsSafeToConvert,
    int TotalCases,
    List<SwitchCaseInfo> Cases,
    string? BlockingReason) : IHasFacts
{
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

public record UsingsCleanupResult(
    int OriginalCount,
    int RemovedDuplicates,
    string UpdatedContent,
    bool WrittenToDisk = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Error = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ErrorCode = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult, IHasFacts
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

// -- Result types for the MS bug-fix augmented tools --

/// <summary>
/// Safety analysis result for <see cref="CodeAugmentEngine.AnalyzeForeachForLinqConversionAsync"/>.
/// Reports whether the standard convert_foreach_linq tool is safe to use.
/// </summary>
public record ForeachLinqAnalysis(
    bool IsSafeToConvert,
    string CollectionVariableName,
    int StatementsBeforeForeach,  // # statements between collection decl and foreach that reference the collection
    string? BlockingReason,
    string Recommendation) : IHasFacts
{
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

/// <summary>
/// Preview result from <see cref="CodeAugmentEngine.PreviewAddMissingUsingsAsync"/>.
/// The standard add_missing_usings tool ignores preview:true and applies changes anyway.
/// </summary>
public record AddUsingsPreview(
    bool SolutionRequired,
    List<string> UsingsToAdd,
    string? Warning,
    string UpdatedContent) : IHasFacts  // full file content with usings added (preview only)
{
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

/// <summary>
/// Augments / fixes known bugs in the standard Microsoft roslyn-mcp server tools.
/// Each method documents which MS tool it replaces and why.
/// </summary>
// TODO: grab-bag, the SwitchToPattern and ForeachToLinq analyses belong in Modernization
public class CodeAugmentEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public CodeAugmentEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    // ── 2. AnalyzeSwitchForPatternConversion ─────────────────────────────────
    // MS Bug: convert_to_pattern_matching silently drops variable assignments when
    // a switch case assigns to multiple variables. This pre-flight returns a full
    // analysis so callers can decide whether to proceed.

    /// <summary>
    /// Analyzes a switch statement to determine whether it is safe for pattern-matching
    /// conversion. Use this before calling the standard <c>convert_to_pattern_matching</c>
    /// tool to avoid silent data loss.
    /// </summary>
    public async Task<SwitchConversionAnalysis> AnalyzeSwitchForPatternConversionAsync(
        FilePathWrapper filePath, string contextSnippet, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var doc = DocumentLookup.RequireDocument(solution, filePath);

        var root = await doc.GetSyntaxRootAsync(cancellationToken);
        var text = await doc.GetTextAsync(cancellationToken);
        if (root == null)
        {
            return new SwitchConversionAnalysis(false, 0, [], "Could not parse syntax tree.");
        }

        SwitchStatementSyntax? sw = null;
        SnippetMatch? snippetMatch = null;
        try
        {
            snippetMatch = SnippetLookup.ResolveOrThrow(text, contextSnippet, lineBefore, lineAfter);
            var node = root.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(snippetMatch.Start, snippetMatch.Length));
            sw = node.AncestorsAndSelf().OfType<SwitchStatementSyntax>().FirstInOrderOrDefault();
        }
        catch (SentinelException ex)
        {
            return new SwitchConversionAnalysis(false, 0, [], ex.Message) { Facts = ex.Facts };
        }

        if (sw == null)
        {
            return new SwitchConversionAnalysis(false, 0, [], SnippetNodeKindError.Describe(text, root, snippetMatch!, "switch statement", "starts at the switch keyword"));
        }

        var caseInfos = new List<SwitchCaseInfo>();
        foreach (var section in sw.Sections)
        {
            var label = section.Labels.FirstOrDefault()?.ToString() ?? "default";
            var assignments = section.Statements
                .OfType<ExpressionStatementSyntax>()
                .Select(e => e.Expression)
                .OfType<AssignmentExpressionSyntax>()
                .Select(a => a.Left.ToString())
                .Distinct()
                .ToList();

            caseInfos.Add(new SwitchCaseInfo(label, assignments, assignments.Count > 1));
        }

        var multiAssignCases = caseInfos.Where(c => c.HasMultipleAssignments).ToList();
        bool safe = multiAssignCases.Count == 0;
        string? blockingReason = safe ? null
            : $"Cannot safely convert: {multiAssignCases.Count} case(s) assign to multiple variables. " +
              string.Join("; ", multiAssignCases.Select(c => $"'{c.CaseLabel}' assigns [{string.Join(", ", c.AssignedVariables)}]")) +
              ". The standard tool will silently drop all but the last assignment. Refactor to a single assignment or helper method first.";

        return new SwitchConversionAnalysis(safe, caseInfos.Count, caseInfos, blockingReason);
    }

    // ── 5. SortAndDeduplicateUsings ───────────────────────────────────────────
    // MS Limitation: sort_usings only sorts; it does not remove duplicates.
    // remove_unused_usings removes unused but won't help if both copies are used.
    // This combines sort + dedup in one pass.

    /// <summary>
    /// Sorts <c>using</c> directives alphabetically (System.* first) AND removes
    /// duplicates in a single operation. Fixes the gap between <c>sort_usings</c>
    /// (no dedup) and <c>remove_unused_usings</c> (won't remove a duplicate that
    /// is technically "used").
    /// </summary>
    public async Task<UsingsCleanupResult> SortAndDeduplicateUsingsAsync(
        FilePathWrapper filePath, bool writeToFile = true, CancellationToken cancellationToken = default)
    {
        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        filePath = writeTarget.Path;
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var doc = DocumentLookup.RequireDocument(solution, filePath);
        var root = (await doc.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax)!;
        var original = root.Usings;
        int originalCount = original.Count;

        // Deduplicate: preserve first occurrence. `using X`, `using static X`, `using A = X` and the global forms
        // bring different things into scope, so the form is part of the key.
        var seen = new HashSet<(bool Global, bool Static, string? Alias, string Target)>();
        var deduped = original
            .Where(u => seen.Add((
                u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword),
                u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword),
                u.Alias?.Name.Identifier.ValueText,
                u.NamespaceOrType.ToString())))
            .ToList();

        int removedDuplicates = originalCount - deduped.Count;

        // Sort: System.* first (then sub-namespaces alphabetically), then everything else
        var sorted = deduped
            .OrderBy(u => !IsSystemUsing(u))     // System.* first
            .ThenBy(u => u.Name?.ToString() ?? u.ToString(), StringComparer.OrdinalIgnoreCase);

        var annotation = Formatter.Annotation;
        var newUsings = SyntaxFactory.List(sorted.Select((u, idx) =>
        {
            // Clean up trivia -> each using on its own line, no extra blanks; comments stay with their using.
            // The first original using's leading trivia (file header) is emitted at position 0, so it is not kept twice.
            var isFirstOriginal = u == original[0];
            var clean = u.WithLeadingTrivia(isFirstOriginal ? SyntaxFactory.TriviaList() : KeepCommentLines(u.GetLeadingTrivia()))
                         .WithTrailingTrivia(KeepTrailingComment(u))
                         .WithAdditionalAnnotations(annotation);
            return idx == 0
                ? clean.WithLeadingTrivia(root.Usings.First().GetLeadingTrivia().AddRange(clean.GetLeadingTrivia()))
                : clean;
        }));

        var newRoot = root.WithUsings(newUsings);
        var formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(doc, newRoot, await _workspaceManager.ResolveEolAsync(doc, cancellationToken), cancellationToken);
        var updatedContent = (await formattedDoc.GetTextAsync(cancellationToken)).ToString();

        if (writeToFile)
        {
            try
            {
                await _workspaceManager.ApplyProposedChangesAsync(
                    new DocumentChangeSet { [filePath] = updatedContent },
                    staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet, cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (ex is IWriteFailure)
            {
                var failure = ((IWriteFailure)ex).Failure;
                return writeTarget.WithFinding(new UsingsCleanupResult(originalCount, removedDuplicates, updatedContent, WrittenToDisk: false, Error: failure.Summary, ErrorCode: ((IWriteFailure)ex).ErrorCode) { Facts = failure.Facts });
            }
        }

        return writeTarget.WithFinding(new UsingsCleanupResult(originalCount, removedDuplicates, updatedContent, WrittenToDisk: writeToFile));
    }

    // ── Private Helpers ───────────────────────────────────────────────────────

    private static bool IsCommentTrivia(SyntaxTrivia t) =>
        t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
        || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    // Keeps comment trivia and the end-of-line that follows each comment; drops indentation and blank lines.
    private static SyntaxTriviaList KeepCommentLines(SyntaxTriviaList trivia)
    {
        var kept = new List<SyntaxTrivia>();
        bool afterComment = false;
        foreach (var t in trivia)
        {
            if (IsCommentTrivia(t))
            {
                kept.Add(t);
                afterComment = true;
            }
            else if (afterComment && t.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                kept.Add(t);
                afterComment = false;
            }
        }
        return SyntaxFactory.TriviaList(kept);
    }

    // Trailing trivia of a using is whitespace, an optional // comment and the end of line. Keeps the comment with the
    // whitespace before it and always ends with CRLF, as the normalisation has always done.
    private static SyntaxTriviaList KeepTrailingComment(UsingDirectiveSyntax u)
    {
        var kept = new List<SyntaxTrivia>();
        SyntaxTrivia? space = null;
        foreach (var t in u.GetTrailingTrivia())
        {
            if (t.IsKind(SyntaxKind.WhitespaceTrivia))
            {
                space = t;
            }
            else if (IsCommentTrivia(t))
            {
                if (space is { } s)
                {
                    kept.Add(s);
                }
                kept.Add(t);
                break;
            }
            else
            {
                space = null;
            }
        }
        kept.Add(SyntaxFactory.CarriageReturnLineFeed);
        return SyntaxFactory.TriviaList(kept);
    }

    private static bool IsSystemUsing(UsingDirectiveSyntax u)
    {
        var name = u.Name?.ToString() ?? "";
        return name == "System" || name.StartsWith("System.", StringComparison.Ordinal);
    }

    private static InterpolatedStringTextSyntax MakeText(string raw) =>
        SyntaxFactory.InterpolatedStringText(
            SyntaxFactory.Token(
                SyntaxTriviaList.Empty,
                SyntaxKind.InterpolatedStringTextToken,
                raw, raw,
                SyntaxTriviaList.Empty));

    // ── 6. FormatDocumentSafe ─────────────────────────────────────────────────
    // MS Bug: roslyn-format_document always applies changes immediately.
    // There is NO preview mode -> preview: true is not even a parameter in the MS tool.
    // Fix: Use Roslyn's Formatter.Format() to compute formatted content without writing.
    // preview=true (default) returns formatted content WITHOUT writing to disk.
    // preview=false writes to disk AND updates the in-memory workspace.

    /// <summary>
    /// Formats a C# file using Roslyn's built-in formatter, with true preview support.
    /// Unlike the standard <c>format_document</c> tool, <c>preview=true</c> (the default)
    /// returns the formatted content WITHOUT modifying the file on disk.
    /// </summary>
    public async Task<MsAugmentResult> FormatDocumentSafeAsync(
        FilePathWrapper filePath, bool preview = true, CancellationToken cancellationToken = default)
    {
        var source = await ReadSourceAsync(filePath, cancellationToken);

        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken);
        var root = await tree.GetRootAsync(cancellationToken);

        // Use an AdhocWorkspace for formatting options -> no project or solution needed
        using var workspace = new AdhocWorkspace();
        var formattedRoot = Formatter.Format(root, workspace, cancellationToken: cancellationToken);
        // The formatter inserts Environment.NewLine; return (and write) the file's own resolved EOL instead.
        var formatted = EolUtilities.NormalizeEol(formattedRoot.ToFullString(), _workspaceManager.ResolveEol(filePath.ToString(), source));

        if (!preview)
        {
            Solution? currentSolution;
            currentSolution = await _workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken);

            if (currentSolution != null && currentSolution.GetDocumentIdsWithFilePath(filePath).Any())
            {
                // Solution is loaded -> route through the shared chokepoint so this write gets
                // drift detection, pre-image capture, and workspace resync like every other tool.
                try
                {
                    await _workspaceManager.ApplyProposedChangesAsync(
                        new DocumentChangeSet { [filePath] = formatted },
                        staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet, cancellationToken: cancellationToken);
                }
                catch (Exception ex) when (ex is IWriteFailure)
                {
                    var failure = ((IWriteFailure)ex).Failure;
                    return MsAugmentResult.Fail($"Could not write file '{filePath}': {failure.Summary}", ((IWriteFailure)ex).ErrorCode) with { Facts = failure.Facts };
                }
            }
            else
            {
                // No solution loaded -> the chokepoint requires CurrentSolution, so the write goes
                // through EolFileWriter, which applies the resolved EOL (the chokepoint is unavailable without a solution).
                try
                {
                    // NOTE: so this fallback write does not take the cross-process write lock either; in-process exclusion only.
                    var writeRefusal = await EolFileWriter.WriteAllTextResolvedAsync(filePath, formatted, source, cancellationToken);
                    if (writeRefusal != null)
                    {
                        return MsAugmentResult.Fail($"Could not write file '{filePath}': {writeRefusal}", FailureCode.EolChangeRefused);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { return MsAugmentResult.Fail($"Could not write file '{filePath}': {ex.Message}", FailureCode.Exception); }
            }
        }

        return MsAugmentResult.Ok(formatted);
    }

    // ── 7. AnalyzeForeachForLinqConversion ────────────────────────────────────
    // MS Bug: roslyn-convert_foreach_linq silently overwrites the collection variable
    // with `new List<T>()`, discarding any elements added before the foreach.
    // Example: results.Add("header"); foreach (...) { results.Add(...); }
    //          -> standard tool drops "header" entirely, silently producing wrong code.
    // Fix: Pre-flight analysis that detects unsafe modifications before the foreach.

    /// <summary>
    /// Pre-flight safety analysis for the standard <c>convert_foreach_linq</c> tool.
    /// Detects the case where the collection is modified before the foreach -> which the
    /// standard tool silently destroys by re-initializing the collection variable.
    /// </summary>
    public async Task<ForeachLinqAnalysis> AnalyzeForeachForLinqConversionAsync(
        FilePathWrapper filePath, string contextSnippet,
        string? lineBefore = null, string? lineAfter = null,
        CancellationToken cancellationToken = default)
    {
        var source = await ReadSourceAsync(filePath, cancellationToken);

        var sourceText = SourceText.From(source);
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken);
        var root = await tree.GetRootAsync(cancellationToken);

        SnippetMatch snippetMatch;
        try { snippetMatch = SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter); }
        catch (SentinelException ex)
        {
            return new ForeachLinqAnalysis(false, "", 0, ex.Message, "Cannot analyze.") { Facts = ex.Facts };
        }

        var node = root.FindNode(new TextSpan(snippetMatch.Start, snippetMatch.Length));
        var forEach = node.AncestorsAndSelf().OfType<ForEachStatementSyntax>().FirstInOrderOrDefault();

        if (forEach == null)
        {
            return new ForeachLinqAnalysis(false, "", 0,
                SnippetNodeKindError.Describe(sourceText, root, snippetMatch, "foreach statement", "starts at the foreach keyword"), "Cannot analyze.");
        }

        // Find List.Add() calls in the foreach body to determine the collection variable
        var addCalls = forEach.Statement.DescendantNodesAndSelf()
            .OfType<InvocationExpressionSyntax>()
            .Where(inv => inv.Expression is MemberAccessExpressionSyntax mae
                          && mae.Name.Identifier.Text == "Add")
            .ToList();

        if (addCalls.Count == 0)
        {
            return new ForeachLinqAnalysis(false, "", 0,
                "No .Add() calls found in foreach body - not a LINQ Select/ToList() candidate.",
                "Manual analysis required - this foreach may not be convertible to LINQ.");
        }

        // All Add() calls must target the same collection
        var collectionNames = addCalls
            .Select(c => ((MemberAccessExpressionSyntax)c.Expression).Expression.ToString())
            .Distinct()
            .ToList();

        if (collectionNames.Count > 1)
        {
            return new ForeachLinqAnalysis(false, collectionNames[0], 0,
                $"Multiple collections targeted by Add(): {string.Join(", ", collectionNames)}. " +
                "Cannot determine a single conversion target.",
                "Manual conversion required.");
        }

        var collectionName = collectionNames[0];

        // Find the containing block to inspect statements between declaration and foreach
        if (forEach.Parent is not BlockSyntax containingBlock)
        {
            return new ForeachLinqAnalysis(true, collectionName, 0, null,
                "Use standard convert_foreach_linq tool (no containing block to analyze further).");
        }

        var stmtList = containingBlock.Statements.ToList();
        var foreachIndex = stmtList.IndexOf(forEach);

        // Locate the collection's declaration in the same block
        int declIndex = -1;
        for (int i = 0; i < foreachIndex; i++)
        {
            if (stmtList[i] is LocalDeclarationStatementSyntax localDecl &&
                localDecl.Declaration.Variables.Any(v => v.Identifier.Text == collectionName))
            {
                declIndex = i;
                break;
            }
        }

        if (declIndex < 0)
        {
            return new ForeachLinqAnalysis(true, collectionName, 0, null,
                $"Collection '{collectionName}' is not a local variable in this block. " +
                "Use standard convert_foreach_linq tool if the preceding code is safe.");
        }

        // Count statements between declaration and foreach that reference the collection
        var statementsBetween = stmtList
            .Skip(declIndex + 1)
            .Take(foreachIndex - declIndex - 1)
            .Where(s => s.ToString().Contains(collectionName, StringComparison.Ordinal))
            .ToList();

        if (statementsBetween.Count > 0)
        {
            var examples = statementsBetween
                .Select(s => s.ToString().Trim())
                .Take(3)
                .ToList();
            return new ForeachLinqAnalysis(
                IsSafeToConvert: false,
                CollectionVariableName: collectionName,
                StatementsBeforeForeach: statementsBetween.Count,
                BlockingReason:
                    $"Collection '{collectionName}' is modified {statementsBetween.Count} time(s) before the foreach: " +
                    string.Join("; ", examples) +
                    ". The standard convert_foreach_linq tool would silently discard these modifications " +
                    "by re-initializing the variable with 'new List<T>()'.",
                Recommendation: "Manual conversion required - preserve pre-foreach modifications.");
        }

        return new ForeachLinqAnalysis(
            IsSafeToConvert: true,
            CollectionVariableName: collectionName,
            StatementsBeforeForeach: 0,
            BlockingReason: null,
            Recommendation: "Use standard convert_foreach_linq tool - collection has no modifications before the foreach.");
    }

    // ── 9. PreviewAddMissingUsings ────────────────────────────────────────────
    // MS Bug: roslyn-add_missing_usings with preview:true silently APPLIES changes
    // to the file on disk anyway -> preview is completely ignored. This was confirmed
    // in testing: the file IS modified even when preview:true is specified.
    // Fix: compute what usings WOULD be added using diagnostics + semantic search,
    // without ever touching the file.

    /// <summary>
    /// Computes which <c>using</c> directives would be added without modifying the file.
    /// Fixes the standard <c>add_missing_usings</c> tool's bug where <c>preview:true</c>
    /// is silently ignored and the file is modified on disk.
    /// </summary>
    public async Task<AddUsingsPreview> PreviewAddMissingUsingsAsync(
        FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        // Solution must be loaded -> this tool requires semantic analysis
        Solution? currentSolution;
        currentSolution = await _workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken);

        if (currentSolution == null)
        {
            return new AddUsingsPreview(
                SolutionRequired: true,
                UsingsToAdd: [],
                Warning: SolutionNotLoadedMessage.Build(_workspaceManager.LoadState) + " " +
                         "(The standard add_missing_usings tool requires a solution too.)",
                UpdatedContent: "")
            {
                Facts = SolutionNotLoadedMessage.FactsFor(_workspaceManager.LoadState),
            };
        }

        var doc = DocumentLookup.RequireDocument(currentSolution, filePath);

        var root = await doc.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var model = await doc.GetSemanticModelAsync(cancellationToken);

        if (root == null || model == null)
        {
            return new AddUsingsPreview(
                SolutionRequired: false,
                UsingsToAdd: [],
                Warning: "Could not obtain syntax root or semantic model.",
                UpdatedContent: "");
        }

        // Find CS0246 ("type not found") and CS0103 ("name not found") diagnostics
        var diagnostics = model.GetDiagnostics(cancellationToken: cancellationToken)
            .Where(d => d.Id is "CS0246" or "CS0103")
            .ToList();

        if (diagnostics.Count == 0)
        {
            return new AddUsingsPreview(
                SolutionRequired: false,
                UsingsToAdd: [],
                Warning: null,
                UpdatedContent: root.ToFullString());
        }

        // Extract unresolved identifier names from diagnostics
        var unresolvedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var diag in diagnostics)
        {
            var span = diag.Location.SourceSpan;
            var node = root.FindNode(span);
            var simpleName = node.AncestorsAndSelf()
                .OfType<SimpleNameSyntax>()
                .FirstInOrderOrDefault();
            if (simpleName != null)
            {
                unresolvedNames.Add(simpleName.Identifier.Text);
            }
        }

        // Search all projects in the solution for types matching each unresolved name
        var namespacesToAdd = new HashSet<string>(StringComparer.Ordinal);
        var warnings = new List<string>();

        foreach (var typeName in unresolvedNames)
        {
            bool found = false;
            foreach (var proj in currentSolution.Projects)
            {
                var compilation = await proj.GetCompilationAsync(cancellationToken);
                if (compilation == null)
                {
                    continue;
                }

                var types = compilation.GetSymbolsWithName(typeName, SymbolFilter.Type, cancellationToken);
                foreach (var type in types)
                {
                    var ns = type.ContainingNamespace?.ToDisplayString();
                    if (!string.IsNullOrEmpty(ns) && ns != "<global namespace>")
                    {
                        namespacesToAdd.Add(ns);
                        found = true;
                    }
                }
                if (found)
                {
                    break;
                }
            }
            if (!found)
            {
                warnings.Add($"Could not locate type '{typeName}' in the solution.");
            }
        }

        // Filter out namespaces already present in the file
        var existingUsings = root.Usings
            .Select(u => u.Name?.ToString())
            .Where(n => n != null)
            .ToHashSet(StringComparer.Ordinal)!;

        var newNamespaces = namespacesToAdd
            .Where(ns => !existingUsings.Contains(ns))
            .OrderBy(ns => ns, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (newNamespaces.Count == 0)
        {
            return new AddUsingsPreview(
                SolutionRequired: false,
                UsingsToAdd: [],
                Warning: warnings.Count != 0
                    ? string.Join("; ", warnings)
                    : "All required namespaces are already imported.",
                UpdatedContent: root.ToFullString());
        }

        // Build and insert new using directives without touching the file
        var newUsingNodes = newNamespaces
            .Select(ns => SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(" " + ns))
                .WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed))
            .ToArray();

        var newRoot = root.AddUsings(newUsingNodes);

        return new AddUsingsPreview(
            SolutionRequired: false,
            UsingsToAdd: newNamespaces,
            Warning: warnings.Count != 0 ? string.Join("; ", warnings) : null,
            UpdatedContent: newRoot.ToFullString());
    }

    // ── 10. ExtractConstantSafe ───────────────────────────────────────────────
    // MS Bug: roslyn-extract_constant gives a cryptic error like
    // "Column 99 is beyond end of line" when coordinates don't match ExtractConstantSafeAsync,
    // because the tool takes raw 1-based line/column offsets and provides no
    // human-readable error messages when they are wrong.
    // Fix: uses contextSnippet (not line/col) to find the literal, validates it
    // before ExtractConstantSafeAsync, and gives human-readable errors.

    /// <summary>
    /// Extracts a literal expression to a named constant, using <c>contextSnippet</c>
    /// to locate the literal instead of fragile line/column coordinates.
    /// Fixes the standard <c>extract_constant</c> tool's cryptic "Column 99 is beyond
    /// end of line" error. Replaces ALL identical literals in the file.
    /// </summary>
    public async Task<MsAugmentResult> ExtractConstantSafeAsync(
        FilePathWrapper filePath, string contextSnippet, string constantName,
        string? lineBefore = null, string? lineAfter = null,
        CancellationToken cancellationToken = default)
    {
        if (!SyntaxFacts.IsValidIdentifier(constantName))
        {
            return MsAugmentResult.Fail($"'{constantName}' is not a valid C# identifier.", FailureCode.InvalidArgument);
        }

        var source = await ReadSourceAsync(filePath, cancellationToken);

        var sourceText = SourceText.From(source);
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken);
        var root = await tree.GetRootAsync(cancellationToken);

        var snippetMatch = SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter);

        // Find the nearest literal expression at or near the snippet position
        var node = root.FindNode(new TextSpan(snippetMatch.Start, snippetMatch.Length));
        LiteralExpressionSyntax? literal = null;
        if (node.AncestorsAndSelf().OfType<LiteralExpressionSyntax>().ToList() is [var enclosingLiteral, ..])
        {
            literal = enclosingLiteral;
        }
        else
        {
            // One representative per distinct literal (same kind and value text); identical repeats are all replaced below.
            var seenLiterals = new HashSet<(SyntaxKind Kind, string Text)>();
            var distinctLiterals = new List<LiteralExpressionSyntax>();
            foreach (var candidateLiteral in node.DescendantNodes().OfType<LiteralExpressionSyntax>())
            {
                if (seenLiterals.Add((candidateLiteral.Kind(), candidateLiteral.Token.ValueText)))
                {
                    distinctLiterals.Add(candidateLiteral);
                }
            }

            if (distinctLiterals.Count > 1)
            {
                var rows = distinctLiterals
                    .Select(l => new AmbiguousCandidate(filePath.ToString(), sourceText.Lines.GetLineFromPosition(l.SpanStart).LineNumber + 1, "literal", l.ToString(), null, l.ToString(), null, true))
                    .ToList();
                var listed = string.Join("; ", rows.Select(r => $"line {r.Line} `{r.Signature}`"));
                throw new AmbiguousTargetException(
                    $"Cannot extract a constant: the snippet contains {rows.Count} distinct literals: {listed}. "
                    + "Only one literal can be extracted per call; use a contextSnippet that contains exactly one of them (the listed text of one literal).",
                    rows);
            }

            if (distinctLiterals is [var onlyLiteral])
            {
                literal = onlyLiteral;
            }
        }

        if (literal == null)
        {
            return MsAugmentResult.Fail(
                SnippetNodeKindError.Describe(sourceText, root, snippetMatch, "literal expression", "directly contains the literal to extract"), FailureCode.InvalidArgument);
        }

        if (!literal.IsKind(SyntaxKind.StringLiteralExpression) &&
            !literal.IsKind(SyntaxKind.NumericLiteralExpression) &&
            !literal.IsKind(SyntaxKind.CharacterLiteralExpression) &&
            !literal.IsKind(SyntaxKind.TrueLiteralExpression) &&
            !literal.IsKind(SyntaxKind.FalseLiteralExpression))
        {
            return MsAugmentResult.Fail(
                $"Unsupported literal kind: {literal.Kind()}. " +
                "Only string, numeric, char, and bool literals can be extracted to constants.", FailureCode.TargetIneligible);
        }

        // Find the containing type -> needed to place the constant declaration
        var containingType = literal.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault();
        if (containingType == null)
        {
            return MsAugmentResult.Fail("No containing type found - cannot place the constant declaration.", FailureCode.TargetIneligible);
        }

        // Determine the C# type keyword for the constant
        var typeKeyword = literal.Kind() switch
        {
            SyntaxKind.StringLiteralExpression => "string",
            SyntaxKind.NumericLiteralExpression => DetermineNumericType(literal.Token),
            SyntaxKind.CharacterLiteralExpression => "char",
            _ => "bool"  // true/false
        };

        // Replace ALL identical literals in the file with the constant name
        var literalValueText = literal.Token.ValueText;
        var literalKind = literal.Kind();

        var allMatching = root.DescendantNodes()
            .OfType<LiteralExpressionSyntax>()
            .Where(l => l.Kind() == literalKind && l.Token.ValueText == literalValueText)
            .ToList();

        var constantRef = SyntaxFactory.IdentifierName(constantName);
        // The containing type is tracked by annotation (not by name) so same-named types in one file stay distinct.
        var containingTypeAnnotation = new SyntaxAnnotation();
        var nodesToReplace = new List<SyntaxNode>(allMatching) { containingType };
        var replacedRoot = root.ReplaceNodes(nodesToReplace,
            (old, rewritten) => old == containingType
                ? rewritten.WithAdditionalAnnotations(containingTypeAnnotation)
                : (SyntaxNode)constantRef.WithTriviaFrom(old));

        // Locate the containing type in the rewritten tree and prepend the constant
        if (replacedRoot.GetAnnotatedNodes(containingTypeAnnotation).OfType<TypeDeclarationSyntax>().ToList() is not [var newContainingType])
        {
            return MsAugmentResult.Fail("Could not locate containing type after literal replacement.", FailureCode.Exception);
        }

        // Build: private const <type> <name> = <value>;
        var constDecl = SyntaxFactory.FieldDeclaration(
                SyntaxFactory.VariableDeclaration(
                    SyntaxFactory.ParseTypeName(typeKeyword).WithTrailingTrivia(SyntaxFactory.Space))
                .WithVariables(SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.VariableDeclarator(SyntaxFactory.Identifier(constantName))
                    .WithInitializer(SyntaxFactory.EqualsValueClause(
                        literal.WithoutTrivia())))))
            .WithModifiers(SyntaxFactory.TokenList(
                SyntaxFactory.Token(SyntaxKind.PrivateKeyword).WithTrailingTrivia(SyntaxFactory.Space),
                SyntaxFactory.Token(SyntaxKind.ConstKeyword).WithTrailingTrivia(SyntaxFactory.Space)))
            .WithTrailingTrivia(SyntaxFactory.TriviaList(SyntaxFactory.LineFeed))
            .WithAdditionalAnnotations(Formatter.Annotation);
        //.WithAddedByComment("ExtractConstantSafe");

        var updatedType = newContainingType.WithMembers(
            newContainingType.Members.Insert(0, constDecl));

        var finalRoot = replacedRoot.ReplaceNode(newContainingType, updatedType);
        return MsAugmentResult.Ok(await RoslynFormattingHelper.FormatAnnotatedTextAsync(sourceText, finalRoot, _workspaceManager.ResolveEol(filePath, source), cancellationToken));
    }

    private static string DetermineNumericType(SyntaxToken token)
    {
        var text = token.Text.ToLowerInvariant();
        if (text.EndsWith('m'))
        {
            return "decimal";
        }

        if (text.EndsWith('d'))
        {
            return "double";
        }

        if (text.EndsWith('f'))
        {
            return "float";
        }

        if (text.EndsWith('l'))
        {
            return "long";
        }

        if (text.Contains('.'))
        {
            return "double";
        }

        return "int";
    }

    // ── 11. GenerateToStringSafe ──────────────────────────────────────────────
    // MS Bug: generate_tostring produces $"TypeName { Prop1 = {Prop1} }" where the
    // outer literal braces are NOT escaped, causing CS8086 (invalid interpolation hole).
    // Fix: emit {{ and }} for literal braces surrounding the member list.

    /// <summary>
    /// Generates a <c>ToString()</c> override for a type using a properly-escaped
    /// interpolated string. Fixes the standard <c>generate_tostring</c> bug where
    /// literal <c>{</c> in the format section is left unescaped, causing CS8086.
    /// </summary>
    /// <param name="filePath">Absolute path to the .cs file.</param>
    /// <param name="typeName">Name of the type to add ToString() to.</param>
    /// <param name="members">Optional explicit list of property/field names to include.
    ///     If null/empty, all public instance properties and fields are used.</param>
    public async Task<MsAugmentResult> GenerateToStringSafeAsync(
        FilePathWrapper filePath, string typeName, IList<string>? members = null,
        CancellationToken cancellationToken = default)
    {
        var source = await ReadSourceAsync(filePath, cancellationToken);

        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken);
        var root = await tree.GetRootAsync(cancellationToken);

        var typeDecl = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .Where(t => t.Identifier.Text == typeName).ToList(), "Type", typeName);

        if (typeDecl == null)
        {
            // The names offered are every class, struct, interface and record declared in the file (the lookup above matches TypeDeclarationSyntax).
            var detail = MemberRefactoringNotFound.DeclarationDetail("type", typeName, nameof(typeName), root.DescendantNodes().OfType<TypeDeclarationSyntax>().Select(t => t.Identifier.Text), filePath.Absolute);
            return MsAugmentResult.Fail(detail.Message, FailureCode.NotFound) with { Facts = detail.Facts };
        }

        if (typeDecl.Members.OfType<MethodDeclarationSyntax>()
            .Any(m => m.Identifier.Text == "ToString" && !m.ParameterList.Parameters.Any()))
        {
            return MsAugmentResult.Fail(
                $"'{typeName}' already has a ToString() override. Remove it first.", FailureCode.TargetIneligible);
        }

        // Collect members to include in the ToString output
        var SelectedMembers = new List<string>();
        if (members != null && members.Count > 0)
        {
            SelectedMembers.AddRange(members);
        }
        else
        {
            SelectedMembers.AddRange(
                typeDecl.Members.OfType<PropertyDeclarationSyntax>()
                    .Where(p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                             && !p.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                             && (p.AccessorList?.Accessors.Any(
                                     a => a.IsKind(SyntaxKind.GetAccessorDeclaration)) == true
                                 || p.ExpressionBody != null))
                    .Select(p => p.Identifier.Text));

            SelectedMembers.AddRange(
                typeDecl.Members.OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                             && !f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
                    .SelectMany(f => f.Declaration.Variables.Select(v => v.Identifier.Text)));
        }

        if (SelectedMembers.Count == 0)
        {
            return MsAugmentResult.Fail(
                $"No public properties or fields found on '{typeName}'. Specify members explicitly.", FailureCode.TargetIneligible);
        }

        // Build the interpolated string: $"TypeName {{ Prop1 = {Prop1}, Prop2 = {Prop2} }}"
        // Using {{ and }} to produce literal braces in C# interpolated strings (no CS8086).
        // NOTE: do NOT use a C# interpolated string here -> $"{typeName} {{ " would evaluate
        // {{ to a single { at runtime, defeating the escape. Use concatenation instead.
        // Adjacent literal text is coalesced into ONE text node (as the parser would produce): the formatter
        // puts a space between two adjacent text nodes, which would change the string's content.
        var contents = new List<InterpolatedStringContentSyntax>();
        var pendingText = typeName + " {{ ";

        for (int i = 0; i < SelectedMembers.Count; i++)
        {
            if (i > 0)
            {
                pendingText += ", ";
            }

            pendingText += $"{SelectedMembers[i]} = ";
            contents.Add(MakeText(pendingText));
            contents.Add(SyntaxFactory.Interpolation(
                SyntaxFactory.IdentifierName(SelectedMembers[i])));
            pendingText = string.Empty;
        }

        contents.Add(MakeText(pendingText + " }}"));

        var interpolated = SyntaxFactory.InterpolatedStringExpression(
            SyntaxFactory.Token(SyntaxKind.InterpolatedStringStartToken),
            SyntaxFactory.List(contents),
            SyntaxFactory.Token(SyntaxKind.InterpolatedStringEndToken));

        var method = SyntaxFactory.MethodDeclaration(
                SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.StringKeyword)),
                "ToString")
            .WithModifiers(SyntaxFactory.TokenList(
                SyntaxFactory.Token(SyntaxKind.PublicKeyword)
                    .WithTrailingTrivia(SyntaxFactory.Space),
                SyntaxFactory.Token(SyntaxKind.OverrideKeyword)
                    .WithTrailingTrivia(SyntaxFactory.Space)))
            .WithParameterList(SyntaxFactory.ParameterList())
            .WithExpressionBody(SyntaxFactory.ArrowExpressionClause(interpolated))
            .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken))
            .WithAdditionalAnnotations(Formatter.Annotation);
        //.WithAddedByComment("Generate(kind: generate_to_string_safe)");

        var newTypeDecl = typeDecl.AddMembers(method);
        var newRoot = root.ReplaceNode(typeDecl, newTypeDecl);
        return MsAugmentResult.Ok(await RoslynFormattingHelper.FormatAnnotatedTextAsync(SourceText.From(source), newRoot, _workspaceManager.ResolveEol(filePath, source), cancellationToken));
    }

    /// <summary>
    /// Reads the source text for a file: the loaded workspace document first (in sync with the
    /// workspace and works for in-memory documents), then disk for files not loaded in the solution.
    /// Throws NotFoundException when the file is neither loaded in the solution nor on disk; other IO errors propagate.
    /// </summary>
    private async Task<string> ReadSourceAsync(
        FilePathWrapper filePath, CancellationToken cancellationToken)
    {
        Solution? currentSolution;
        currentSolution = await _workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken);

        var wsDoc = currentSolution?.GetDocumentIdsWithFilePath(filePath)
            .Select(currentSolution.GetDocument)
            .FirstInOrderOrDefault();

        if (wsDoc != null)
        {
            var wsText = await wsDoc.GetTextAsync(cancellationToken);
            return wsText.ToString();
        }

        if (!File.Exists(filePath))
        {
            // Not a document and not on disk: the shared text (a directory fact, same-name and similar files as candidates, or the no-similar-name fact).
            // With no solution loaded nothing is searched, so the text states 0 projects.
            var candidates = currentSolution is null ? [] : DocumentLookup.FindFileCandidates(currentSolution, filePath.Absolute);
            var declaring = currentSolution is null ? null : DocumentLookup.FindDeclaringTypeFiles(currentSolution, filePath.Absolute);
            var text = FileNotFoundMessage.Compose(filePath.Absolute, candidates, currentSolution?.Projects.Count() ?? 0, DeclaringTypeFile.From(declaring));
            throw new NotFoundException(text.Message, MissingTargetKinds.File) { Facts = text.Facts };
        }

        return await File.ReadAllTextAsync(filePath, cancellationToken);
    }
}
