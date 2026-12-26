using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Modernization;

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

/// <summary>
/// Safety analysis result for <see cref="PatternConversionAnalysisEngine.AnalyzeForeachForLinqConversionAsync"/>.
/// Reports whether the standard convert_foreach_linq tool is safe to use.
/// </summary>
public record ForeachLinqAnalysis(
    bool IsSafeToConvert,
    string CollectionVariableName,
    int StatementsBeforeForeach,  // # statements between collection decl and foreach that reference the collection
    string? BlockingReason) : IHasFacts
{
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

/// <summary>
/// Pre-flight analyses for conversions to newer idioms (pattern-matching switch, LINQ), where the standard
/// tools can silently lose code.
/// </summary>
public class PatternConversionAnalysisEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public PatternConversionAnalysisEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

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
            var node = root.FindNode(new TextSpan(snippetMatch.Start, snippetMatch.Length));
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
        var source = await WorkspaceSourceReader.ReadAsync(_workspaceManager, filePath, cancellationToken);

        var sourceText = SourceText.From(source);
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken);
        var root = await tree.GetRootAsync(cancellationToken);

        SnippetMatch snippetMatch;
        try { snippetMatch = SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter); }
        catch (SentinelException ex)
        {
            return new ForeachLinqAnalysis(false, "", 0, ex.Message) { Facts = ex.Facts };
        }

        var node = root.FindNode(new TextSpan(snippetMatch.Start, snippetMatch.Length));
        var forEach = node.AncestorsAndSelf().OfType<ForEachStatementSyntax>().FirstInOrderOrDefault();

        if (forEach == null)
        {
            return new ForeachLinqAnalysis(false, "", 0,
                SnippetNodeKindError.Describe(sourceText, root, snippetMatch, "foreach statement", "starts at the foreach keyword"));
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
                "No .Add() calls found in foreach body - not a LINQ Select/ToList() candidate.");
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
                "Cannot determine a single conversion target.");
        }

        var collectionName = collectionNames[0];

        // Find the containing block to inspect statements between declaration and foreach
        if (forEach.Parent is not BlockSyntax containingBlock)
        {
            return new ForeachLinqAnalysis(true, collectionName, 0,
                "The foreach has no containing block, so the statements before it were not analyzed.");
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
            return new ForeachLinqAnalysis(true, collectionName, 0,
                $"Collection '{collectionName}' is not a local variable in this block, so the preceding code was not checked.");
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
                    "by re-initializing the variable with 'new List<T>()'.");
        }

        return new ForeachLinqAnalysis(
            IsSafeToConvert: true,
            CollectionVariableName: collectionName,
            StatementsBeforeForeach: 0,
            BlockingReason: null);
    }
}
