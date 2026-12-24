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
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic.SmallRefactors;

// ── Engine ────────────────────────────────────────────────────────────────────

/// <summary>
/// Augments / fixes known bugs in the standard Microsoft roslyn-mcp server tools.
/// Each method documents which MS tool it replaces and why.
/// </summary>
public class MsToolAugmentEngine : IMethodExtractor
{
    private readonly IWorkspaceManager _workspaceManager;

    public MsToolAugmentEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Renders a type for use in a freshly synthesized parameter/return signature, ignoring any
    /// nullable annotation that came from flow-state analysis rather than the variable's actual
    /// declared nullability. <c>ILocalSymbol.Type</c> obtained via <c>SemanticModel.AnalyzeDataFlow</c>
    /// can carry <see cref="NullableAnnotation.Annotated"/> purely because the compiler's flow
    /// analysis is conservative at the region boundary (e.g. after a loop or multiple branches) ->
    /// not because the variable was ever actually assignable to null. A generated parameter that
    /// blindly copies that annotation ends up typed <c>Foo?</c> for a variable that's really always
    /// non-null (e.g. <c>var sb = new StringBuilder();</c>, never reassigned), and the generated
    /// method body then dereferences it without a null check -> producing a live CS8602 warning
    /// that didn't exist before extraction. Only a type explicitly declared/initialized as nullable
    /// (value types' <c>Nullable<T></c>, or a reference type whose declared type is itself
    /// nullable) should keep the <c>?</c> here; this strips a flow-state-only annotation.
    /// </summary>
    private static string DisplayTypeForExtractedSignature(ITypeSymbol type)
    {
        var normalized = type.NullableAnnotation == NullableAnnotation.Annotated
            ? type.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
            : type;
        return normalized.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
    }

    // True when the selection has an await (await expression, await foreach, await using) that belongs to the
    // enclosing method itself. An await inside a nested lambda, anonymous method or local function does not count.
    private static bool SelectionContainsOwnAwait(IEnumerable<StatementSyntax> statements) =>
        statements.Any(s => s
            .DescendantNodesAndTokensAndSelf(n => n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax)
            .Any(t => t.IsToken && t.IsKind(SyntaxKind.AwaitKeyword)));

    // ── 12. ExtractMethod ─────────────────────────────────────────────────
    // MS Bug: extract_method generates `private void MethodName(...)` when the
    // Selected block ends with `return <expression>`, producing a compile error
    // because the extracted method has the wrong (void) return type.
    // Fix: use SemanticModel.GetTypeInfo() on the return expression, and
    // DataFlowAnalysis.DataFlowsIn to determine the correct parameter list.
    //
    // ── Known issue / fix history -> read this before touching anything below ──
    // This tool has repeatedly shipped "technically succeeded, semantically wrong"
    // bugs: it returns IsError=false, compiles clean, and passes existing tests,
    // while quietly producing the wrong extraction. Every case so far was found by
    // a live agent run, not by the existing test suite, because the sample/test
    // code never exercised the exact resulting shape. Treat a green build/test run
    // as necessary, not sufficient, when changing this method -> re-derive expected
    // output by hand for any new contextSnippet shape you touch.
    //
    // 1. (fixed) Nullable over-annotation on synthesized parameters/return types.
    //    Roslyn's DataFlowAnalysis reports DataFlowsIn/DataFlowsOut symbols with a
    //    flow-state-conservative NullableAnnotation (e.g. `StringBuilder?` for a
    //    local that is unconditionally constructed and never reassigned). Copying
    //    that annotation verbatim into the generated signature produced a live
    //    CS8602 warning that did not exist before extraction. Fixed via
    //    DisplayTypeForExtractedSignature(), which strips NullableAnnotation.Annotated
    //    before calling ToDisplayString(). If a new nullable-looking parameter shows
    //    up in generated output, check whether it's flow-state noise vs. a genuine
    //    (correctly) nullable declared type before "fixing" it again.
    //
    // 2. (fixed) Single-statement selection INSIDE a loop body, sibling statement(s)
    //    silently dropped. contextSnippet matching only one statement inside a loop
    //    whose body has other statements (e.g. `runningTotal += x;` inside
    //    `foreach { runningTotal += x; totalUnits += y; }`) used to extract just
    //    that one statement into a method called once per iteration, silently
    //    dropping the sibling statement and the loop itself from the extraction.
    //    Guarded below: when stmtsInSelection.Count == 1 and block.Parent is a loop
    //    construct with block.Statements.Count > 1, AnalyzeDataFlow on the single
    //    statement checks DataFlowsIn for a local not declared by the loop itself;
    //    if found, refuse rather than guess.
    //
    // 3. (fixed) Single-statement selection BEFORE a loop in the same block ->
    //    same ambiguity, different shape, and the guard from #2 did NOT catch it.
    //    contextSnippet matching only an accumulator's *initializer* (e.g.
    //    `decimal runningTotal = 0m;`), with the loop that actually accumulates
    //    into it appearing later in the *enclosing method body* block (not inside
    //    the loop), was extracted alone. The result: a method that always returns
    //    the initializer's value (e.g. `return 0m;`), with the foreach/its other
    //    local (`totalUnits`) silently stranded in the caller. #2's guard never
    //    fired because it only checks `block.Parent is <LoopType>` -> here
    //    block.Parent is the method declaration, not a loop. Guarded below by
    //    scanning forward from the matched statement's index, within the SAME
    //    block, for a later loop statement; if found, AnalyzeDataFlow on both the
    //    matched statement (VariablesDeclared ∪ WrittenInside) and the loop
    //    (DataFlowsIn ∪ ReadInside ∪ WrittenInside) checks for a shared name.
    //    ⚠ This still only looks one block deep and only forward in the same
    //    block's direct statement list -> a variant where the loop is nested inside
    //    an intervening `if`/`using`/nested block rather than a direct sibling
    //    statement would NOT be caught by either guard. If you find that shape
    //    failing silently, it's the same bug class, not a new one -> generalize the
    //    forward-scan to walk into intervening non-loop block-containing
    //    statements' descendants, not just block.Statements directly.
    //
    // 4. (fixed) Selection containing an await: the extracted method used to be a non-async void/T method with the
    //    await in its body (CS4033). isAsync now counts only awaits that belong to the enclosing method (not those
    //    inside a nested lambda, anonymous method or local function), wraps the return type in Task/Task<T>, adds
    //    `async` to the header and awaits the call. Pinned by ExtractMethodAsyncHandlingTests.
    //
    // General lesson from all three: this tool's failure mode is never a thrown
    // exception or a compile error -> it's a *plausible-looking, compiling, silently
    // incomplete* extraction. When adding new heuristics/guards, prefer refusing
    // with a specific, actionable error (naming the ambiguity and what a wider
    // contextSnippet should cover) over guessing a narrower scope than the caller
    // likely intended. When diagnosing a NEW report of "ExtractMethod did
    // something weird," reproduce with a real dotnet build first -> GetDiagnostics'
    // error *count* is not enough, and neither is the tool's own IsError flag.

    /// <summary>
    /// Extract a block of statements into a new private method using semantic
    /// analysis to determine the correct return type. Fixes the standard
    /// <c>extract_method</c> bug where Selections ending with <c>return expr</c>
    /// produce <c>void</c> return type instead of the expression's actual type.
    /// </summary>
    /// <param name="filePath">Absolute path to the .cs file (must be in loaded solution).</param>
    /// <param name="newMethodName">Valid C# identifier for the new method.</param>
    /// <param name="contextSnippet">
    /// A short unique code snippet identifying the Selection.
    /// When <paramref name="extractEntireBody"/> is <c>true</c>, treated as the name of
    /// the source method whose entire body is extracted.
    /// </param>
    /// <param name="lineBefore">Optional line immediately before the snippet for disambiguation.</param>
    /// <param name="lineAfter">Optional line immediately after the snippet for disambiguation.</param>
    /// <param name="extractEntireBody">
    /// When <c>true</c>, <paramref name="contextSnippet"/> is interpreted as a method name
    /// and the entire block body of that method is used as the Selection.
    /// <paramref name="lineBefore"/> and <paramref name="lineAfter"/> are ignored.
    /// Expression-bodied methods are not supported in this mode.
    /// </param>
    /// <param name="bodyNameParameter">
    /// The caller's parameter that carried the method name, used in the error text of the <paramref name="extractEntireBody"/> mode.
    /// </param>
    public async Task<MsAugmentResult> ExtractMethodSafeAsync(
        FilePathWrapper filePath, string newMethodName, string contextSnippet,
        string? lineBefore = null, string? lineAfter = null,
        bool extractEntireBody = false,
        string bodyNameParameter = "contextSnippet",
        CancellationToken cancellationToken = default)
    {
        if (!SyntaxFacts.IsValidIdentifier(newMethodName))
        {
            return MsAugmentResult.Fail($"'{newMethodName}' is not a valid C# identifier.", FailureCode.InvalidArgument);
        }

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var doc = DocumentLookup.RequireDocument(solution, filePath);

        var root = await doc.GetSyntaxRootAsync(cancellationToken);
        var model = await doc.GetSemanticModelAsync(cancellationToken);
        var sourceText = await doc.GetTextAsync(cancellationToken);
        if (root == null || model == null)
        {
            return MsAugmentResult.Fail("Could not load semantic model.", FailureCode.Exception);
        }

        BlockSyntax? block;
        List<StatementSyntax> stmtsInSelection;

        if (extractEntireBody)
        {
            var candidates = root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.Text == contextSnippet)
                .ToList();

            var bodyNameIsSnippet = bodyNameParameter == nameof(contextSnippet);

            if (candidates.Count == 0)
            {
                // contextSnippet carries the method name here; bodyNameParameter is the caller's name for it, so it is the retry parameter.
                var detail = MemberRefactoringNotFound.DeclarationDetail("method", contextSnippet, bodyNameParameter, MemberRefactoringNotFound.MethodNames(root), filePath.Absolute);
                // The batch failure keeps only the message, so the retry is stated in text, as MemberRefactoringNotFound.BatchDetail does.
                var retryText = bodyNameIsSnippet
                    ? string.Concat(detail.Facts.OfType<RetryTargetHint>().Select(hint => $" Retry with {bodyNameParameter}: '{hint.CorrectedValue}'."))
                    : string.Empty;
                return MsAugmentResult.Fail(
                    detail.Message
                    + retryText
                    + (bodyNameIsSnippet
                        ? " With extractEntireBody: true, contextSnippet is read as the name of the method whose body is extracted."
                        : $" {bodyNameParameter} matches method declarations only (not constructors, accessors or local functions)."), FailureCode.NotFound) with { Facts = detail.Facts };
            }

            if (candidates.Count > 1)
            {
                var listed = string.Join("; ", candidates.Select(m =>
                    $"{(m.Parent as TypeDeclarationSyntax)?.Identifier.Text}.{m.Identifier.Text}{m.TypeParameterList}{m.ParameterList} at line {sourceText.Lines.GetLineFromPosition(m.Identifier.SpanStart).LineNumber + 1}"));
                return MsAugmentResult.Fail(
                    $"'{contextSnippet}' is declared {candidates.Count} times in this file: {listed}. " +
                    (bodyNameIsSnippet
                        ? "Use contextSnippet + lineBefore/lineAfter to identify the correct overload."
                        : $"{bodyNameParameter} takes a name only; exactSourceBlock (with lineBefore/lineAfter) selects statements inside one of them."), FailureCode.Ambiguous);
            }

            // Exactly one candidate here: the empty and the several-match cases returned above.
            var sourceMethod = candidates[0];
            if (sourceMethod.Body == null)
            {
                return MsAugmentResult.Fail(
                    sourceMethod.ExpressionBody != null
                        ? $"'{contextSnippet}' has an expression body (=> ...), so it has no statement block to extract."
                        : $"'{contextSnippet}' is declared without a body, so there is nothing to extract.", FailureCode.TargetIneligible);
            }

            block = sourceMethod.Body;
            stmtsInSelection = block.Statements.ToList();

            if (stmtsInSelection.Count == 0)
            {
                return MsAugmentResult.Fail($"'{contextSnippet}' has an empty body; nothing to extract.", FailureCode.TargetIneligible);
            }
        }
        else
        {
            var snippetMatch = SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter);

            var SelectionSpan = new TextSpan(snippetMatch.Start, snippetMatch.Length);
            var node = root.FindNode(SelectionSpan);

            // Walk up to the nearest block so we can work with statement-level items
            block = node.AncestorsAndSelf().OfType<BlockSyntax>().FirstInOrderOrDefault();
            if (block == null)
            {
                return MsAugmentResult.Fail(
                    "Selection must be inside a method body (no enclosing block found).", FailureCode.InvalidArgument);
            }

            // Find statements that overlap the Selection
            stmtsInSelection = block.Statements
                .Where(s => SelectionSpan.Contains(s.Span) || SelectionSpan.OverlapsWith(s.Span))
                .ToList();

            if (stmtsInSelection.Count == 0)
            {
                // Fall back to the single statement that contains the Selection
                var single = node.AncestorsAndSelf().OfType<StatementSyntax>().FirstInOrderOrDefault();
                if (single != null && block.Statements.Contains(single))
                {
                    stmtsInSelection.Add(single);
                }
                else
                {
                    return MsAugmentResult.Fail(
                        SnippetNodeKindError.Describe(sourceText, root, snippetMatch, "statement", "directly contains the statement(s) to extract") + " Try a broader snippet.", FailureCode.InvalidArgument);
                }
            }

            // A selection that resolves to exactly one statement, inside a loop body that has
            // sibling statements left out of the selection, is a red flag when that statement
            // depends on state declared outside the loop -> e.g. an accumulator pattern like
            // `runningTotal += x` inside `foreach { runningTotal += x; totalUnits += y; }`.
            // Extracting just that one statement produces a method called once per iteration
            // that silently drops the sibling statement and the loop itself from the extraction ->
            // exactly the kind of "technically did something, semantically wrong" result a caller
            // has no way to detect from a success response. Refuse and point at the ambiguity
            // instead of guessing a narrower scope than the caller likely intended (confirmed
            // regression: ContosoOrders BuildOrderSummary/ComputeTotals).
            if (stmtsInSelection is [var onlyLoopBodyStmt]
                && block.Statements.Count > 1
                && block.Parent is ForEachStatementSyntax or ForStatementSyntax
                    or WhileStatementSyntax or DoStatementSyntax)
            {
                var single = onlyLoopBodyStmt;
                var loopLocalNames = new HashSet<string>(
                    block.Parent switch
                    {
                        ForEachStatementSyntax fe => [fe.Identifier.Text],
                        ForStatementSyntax f => f.Declaration?.Variables.Select(v => v.Identifier.Text) ?? [],
                        _ => []
                    });

                var singleDf = model.AnalyzeDataFlow(single);
                bool touchesOuterState = singleDf?.Succeeded == true &&
                    singleDf.DataFlowsIn.Any(s => s.Kind == SymbolKind.Local && !loopLocalNames.Contains(s.Name));

                if (touchesOuterState)
                {
                    var siblingPreview = string.Join(" / ",
                        block.Statements.Where(s => s != single)
                                        .Select(s => s.ToString().Trim())
                                        .Where(t => t.Length > 0)
                                        .Take(3));
                    return MsAugmentResult.Fail(
                        $"contextSnippet matched only one statement inside a loop body that has other " +
                        $"statement(s) ({siblingPreview}) and uses state declared outside the loop. " +
                        "Extracting just this statement would run the new method once per iteration and " +
                        "silently leave the sibling statement(s) behind. If you meant to extract the whole " +
                        "loop (and anything around it), widen contextSnippet to cover that whole span " +
                        "verbatim - e.g. from the first line before the loop through the loop's closing " +
                        "brace. If you really do mean just this one statement, use lineBefore/lineAfter " +
                        "naming its immediate neighbors to confirm the narrower selection.", FailureCode.InvalidArgument);
                }
            }

            // Same ambiguity, different shape: a single matched statement that sits BEFORE a loop
            // later in the same block (not inside it -> possibly with other non-loop statements
            // in between, e.g. another unrelated declaration), where the statement declares/assigns
            // a local that the loop then reads or mutates. Extracting just this statement strands
            // the loop and produces a method whose only job -> initializing state the loop depends
            // on -> looks complete but silently detaches from the accumulation that follows
            // (confirmed regression: ContosoOrders BuildOrderSummary/ComputeTotals, where
            // `decimal runningTotal = 0m;` alone was matched and extracted, leaving the `foreach`
            // that actually accumulates into `runningTotal` -> two statements later in the same
            // block -> behind in the caller).
            if (stmtsInSelection is [var onlyLoopBeforeStmt]
                && block.Statements.Count > 1
                && block.Parent is not (ForEachStatementSyntax or ForStatementSyntax
                    or WhileStatementSyntax or DoStatementSyntax))
            {
                var single = onlyLoopBeforeStmt;
                var singleIndex = block.Statements.IndexOf(single);
                var laterLoop = singleIndex >= 0
                    ? block.Statements.Skip(singleIndex + 1)
                        .FirstInOrderOrDefault(s => s is ForEachStatementSyntax or ForStatementSyntax
                            or WhileStatementSyntax or DoStatementSyntax)
                    : null;

                if (laterLoop != null)
                {
                    var singleDf = model.AnalyzeDataFlow(single);
                    var declaredOrWrittenBySingle = singleDf?.Succeeded == true
                        ? new HashSet<string>(
                            singleDf.VariablesDeclared.Select(s => s.Name)
                                .Concat(singleDf.WrittenInside.Select(s => s.Name)))
                        : [];

                    var loopDf = model.AnalyzeDataFlow(laterLoop);
                    bool loopConsumesIt = loopDf?.Succeeded == true &&
                        (loopDf.DataFlowsIn.Any(s => declaredOrWrittenBySingle.Contains(s.Name))
                            || loopDf.ReadInside.Any(s => declaredOrWrittenBySingle.Contains(s.Name))
                            || loopDf.WrittenInside.Any(s => declaredOrWrittenBySingle.Contains(s.Name)));

                    if (loopConsumesIt)
                    {
                        return MsAugmentResult.Fail(
                            $"contextSnippet matched only one statement (\"{single.ToString().Trim()}\") " +
                            "in a block that later contains a loop reading or mutating the same variable " +
                            "it declares/assigns. Extracting just this statement would strand the loop, " +
                            "leaving a method that looks complete but no longer connects to the " +
                            "accumulation that follows. If you meant to extract the initialization " +
                            "together with the loop (and anything else around it), widen contextSnippet " +
                            "to cover that whole span verbatim. If you really do mean just this one " +
                            "statement, use lineBefore/lineAfter naming its immediate neighbors to " +
                            "confirm the narrower selection.", FailureCode.InvalidArgument);
                    }
                }
            }
        }

        var firstStmt = stmtsInSelection.FirstInOrder();
        var lastStmt = stmtsInSelection.LastInOrder();

        // Determine the return type of the extracted method
        string returnTypeStr = "void";
        bool returnsValue = false;

        if (lastStmt is ReturnStatementSyntax retStmt && retStmt.Expression != null)
        {
            var typeInfo = model.GetTypeInfo(retStmt.Expression, cancellationToken);
            if (typeInfo.Type != null
             && typeInfo.Type.SpecialType != SpecialType.System_Void
             && typeInfo.Type.TypeKind != TypeKind.Error)
            {
                returnTypeStr = typeInfo.Type.ToDisplayString(
                    SymbolDisplayFormat.MinimallyQualifiedFormat);
                returnsValue = true;
            }
        }

        // Find variables that flow into the Selection -> these become parameters. Locals that
        // ALSO flow out (mutated inside the Selection, then read afterward) need their final
        // value reported back to the caller too -> tracked in outVarNames and handled below.
        var parameters = new List<(string Name, string TypeStr)>();
        var outVarNames = new HashSet<string>();
        // Locals declared FRESH inside the Selection (so they never appear in DataFlowsIn ->
        // nothing flows in, there's no pre-existing value) but read afterward. These must also
        // be reported back to the caller, but as an additional return value only -> NOT as a
        // parameter, since there's nothing for the caller to pass in.
        var declaredOutVars = new List<(string Name, string TypeStr)>();
        try
        {
            var df = model.AnalyzeDataFlow(firstStmt, lastStmt);
            if (df?.Succeeded == true)
            {
                var flowsOut = new HashSet<ISymbol>(df.DataFlowsOut, SymbolEqualityComparer.Default);
                var flowsIn = new HashSet<ISymbol>(df.DataFlowsIn, SymbolEqualityComparer.Default);

                foreach (var sym in df.DataFlowsIn)
                {
                    if (sym.Kind == SymbolKind.Local && sym is ILocalSymbol local)
                    {
                        parameters.Add((local.Name, DisplayTypeForExtractedSignature(local.Type)));
                        if (flowsOut.Contains(local))
                        {
                            outVarNames.Add(local.Name);
                        }
                    }
                    else if (sym.Kind == SymbolKind.Parameter && sym is IParameterSymbol param && !param.IsThis)
                    {
                        // IsThis excludes the implicit 'this' -> DataFlowsIn reports it whenever
                        // the Selection touches an instance member (e.g. a field), but it is
                        // already implicitly available to a non-static extracted method and is
                        // not valid syntax as an explicit parameter.
                        parameters.Add((param.Name, DisplayTypeForExtractedSignature(param.Type)));
                        if (flowsOut.Contains(param))
                        {
                            outVarNames.Add(param.Name);
                        }
                    }
                }

                foreach (var sym in df.DataFlowsOut)
                {
                    if (sym.Kind == SymbolKind.Local && sym is ILocalSymbol local && !flowsIn.Contains(local))
                    {
                        declaredOutVars.Add((local.Name, DisplayTypeForExtractedSignature(local.Type)));
                    }
                }
            }
        }
        catch { /* best-effort - proceed without parameters if analysis fails */ }

        var outVars = parameters.Where(p => outVarNames.Contains(p.Name)).Concat(declaredOutVars).ToList();

        // No explicit return statement in the Selection, but pre-existing locals are mutated
        // and read afterward -> return their final value(s) so the caller sees the update.
        // Parameters are passed by value; without this the extraction would silently drop it.
        bool returnsOutVars = false;
        if (!returnsValue && outVars.Count > 0)
        {
            returnsOutVars = true;
            returnTypeStr = outVars is [var onlyOutVarA]
                ? onlyOutVarA.TypeStr
                : $"({string.Join(", ", outVars.Select(v => $"{v.TypeStr} {v.Name}"))})";
        }

        // An await that belongs to the enclosing method makes the extracted method async: Task when it returns nothing, Task<T> otherwise.
        bool isAsync = SelectionContainsOwnAwait(stmtsInSelection);
        if (isAsync)
        {
            returnTypeStr = returnsValue || returnsOutVars ? $"Task<{returnTypeStr}>" : "Task";
        }

        // Preserve static-ness from the containing method
        var containingMethod = block.Ancestors()
            .OfType<BaseMethodDeclarationSyntax>()
            .FirstInOrderOrDefault();
        bool isStatic = containingMethod?
            .Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)) == true;

        // Determine the containing type BEFORE any tree modifications
        var containingType = block.Ancestors()
            .OfType<TypeDeclarationSyntax>()
            .FirstInOrderOrDefault();
        if (containingType == null)
        {
            return MsAugmentResult.Fail(
                "No containing type found - cannot place extracted method.", FailureCode.TargetIneligible);
        }

        // Build the extracted method source text
        var sb = new StringBuilder();
        sb.Append("private ");
        if (isStatic)
        {
            sb.Append("static ");
        }

        if (isAsync)
        {
            sb.Append("async ");
        }

        sb.Append($"{returnTypeStr} {newMethodName}(");
        sb.Append(string.Join(", ", parameters.Select(p => $"{p.TypeStr} {p.Name}")));
        sb.AppendLine(")");
        sb.AppendLine("{");
        foreach (var stmt in stmtsInSelection)
        {
            // Only the first statement's leading trivia is reused by the call site (callStmt below);
            // later statements keep their comments inside the extracted body.
            var bodyStmt = stmt == firstStmt ? stmt.WithoutLeadingTrivia() : stmt;
            sb.AppendLine($"    {bodyStmt.ToFullString().TrimEnd()}");
        }

        if (returnsOutVars)
        {
            var returnExpr = outVars is [var onlyOutVarB]
                ? onlyOutVarB.Name
                : $"({string.Join(", ", outVars.Select(v => v.Name))})";
            sb.AppendLine($"    return {returnExpr};");
        }

        sb.Append('}');

        var newMethodDecl = SyntaxFactory.ParseMemberDeclaration(sb.ToString());
        if (newMethodDecl == null)
        {
            return MsAugmentResult.Fail("Failed to parse the generated method declaration.", FailureCode.Exception);
        }

        // Build the call-site replacement statement
        var argsStr = string.Join(", ", parameters.Select(p => p.Name));
        var invocation = isAsync ? $"await {newMethodName}({argsStr})" : $"{newMethodName}({argsStr})";
        string callText;
        if (returnsValue)
        {
            callText = $"return {invocation};";
        }
        else if (returnsOutVars)
        {
            // outVars declared fresh inside the Selection (declaredOutVars) have no counterpart
            // in the caller's scope -> the call site must declare them (`var name`), not assign to
            // them. outVars that already existed before the Selection (flowed in AND out) must be
            // assigned, not re-declared. Per-element `var` correctly expresses a mix of both in a
            // single deconstruction (e.g. `(existing, var fresh) = Method();`).
            var declaredOutNames = new HashSet<string>(declaredOutVars.Select(v => v.Name));
            var targetExpr = outVars is [var onlyOutVarC]
                ? (declaredOutNames.Contains(onlyOutVarC.Name) ? $"var {onlyOutVarC.Name}" : onlyOutVarC.Name)
                : $"({string.Join(", ", outVars.Select(v => declaredOutNames.Contains(v.Name) ? $"var {v.Name}" : v.Name))})";
            callText = $"{targetExpr} = {invocation};";
        }
        else
        {
            callText = $"{invocation};";
        }

        var callStmt = SyntaxFactory.ParseStatement(callText)
            .WithLeadingTrivia(firstStmt.GetLeadingTrivia())
            .WithTrailingTrivia(SyntaxFactory.TriviaList(SyntaxFactory.LineFeed))
            .WithAdditionalAnnotations(Formatter.Annotation);

        // Replace the Selected statements in the block with the call
        var stmtList = block.Statements.ToList();
        int firstIdx = stmtList.IndexOf(firstStmt);
        if (firstIdx < 0)
        {
            return MsAugmentResult.Fail("Could not locate first statement in block (internal error).", FailureCode.Exception);
        }

        var newStmts = new List<StatementSyntax>();
        newStmts.AddRange(stmtList.Take(firstIdx));
        newStmts.Add(callStmt);
        newStmts.AddRange(stmtList.Skip(firstIdx + stmtsInSelection.Count));

        var editAnnotation = Formatter.Annotation;
        var newBlock = block.WithStatements(SyntaxFactory.List(newStmts));
        // The containing type is tracked by annotation (not by name) so same-named types in one file stay distinct.
        var containingTypeAnnotation = new SyntaxAnnotation();
        var newRoot1 = root.ReplaceNodes(new SyntaxNode[] { block, containingType },
            (old, rewritten) => old == block
                ? newBlock
                : rewritten.WithAdditionalAnnotations(containingTypeAnnotation));

        // Locate the containing type in the modified tree and add the new method
        if (newRoot1.GetAnnotatedNodes(containingTypeAnnotation).OfType<TypeDeclarationSyntax>().ToList() is not [var newContainingType])
        {
            return MsAugmentResult.Fail("Could not re-locate containing type after transformation.", FailureCode.Exception);
        }

        var methodWithTrivia = newMethodDecl
            .WithLeadingTrivia(SyntaxFactory.TriviaList(SyntaxFactory.LineFeed, SyntaxFactory.LineFeed))
            .WithTrailingTrivia(SyntaxFactory.TriviaList(SyntaxFactory.LineFeed))
            //.WithAddedByComment("ExtractMethod")
            .WithAdditionalAnnotations(editAnnotation);

        var updatedType = newContainingType.AddMembers(methodWithTrivia);
        var finalRoot = newRoot1.ReplaceNode(newContainingType, updatedType);

        var formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(doc, finalRoot, await _workspaceManager.ResolveEolAsync(doc, cancellationToken), cancellationToken);
        return MsAugmentResult.Ok((await formattedDoc.GetTextAsync(cancellationToken)).ToString());
    }
}
