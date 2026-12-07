using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.FindSymbols;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced;

public record OutParamConversionResult(
    bool IsError,
    string Message,
    string? OriginalSignature,
    string? NewSignature,
    int CallSitesRewritten,
    List<string> CallSiteWarnings,
    DocumentChangeSet? Changes = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string? ErrorCode = null
) : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ErrorCode ?? ToolErrorCode.Exception : null;
}

public class OutParamRefactoringEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public OutParamRefactoringEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public async Task<OutParamConversionResult> ConvertOutParamsToValueTupleAsync(
        FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);

        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);

        if (document == null)
        {
            return new OutParamConversionResult(true, $"File not found: {filePath}", null, null, 0, [], ErrorCode: ToolErrorCode.NotFound);
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (semanticModel == null)
        {
            return new OutParamConversionResult(true, "Could not get semantic model.", null, null, 0, []);
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            return new OutParamConversionResult(true, "Could not get syntax root.", null, null, 0, []);
        }

        // Find the target method
        var methodMatches = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == methodName)
            .ToList();
        // Only overloads with out parameters are convertible; narrow to them when any exist.
        var outMatches = methodMatches.Where(m => m.ParameterList.Parameters.Any(p => p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.OutKeyword)))).ToList();
        var methodDecl = RoslynSentinel.Common.NameTargetLookup.RequireSingle(outMatches.Count > 0 ? outMatches : methodMatches, "Method", methodName);

        if (methodDecl == null)
        {
            return new OutParamConversionResult(true, $"Method '{methodName}' not found in {filePath}.", null, null, 0, [], ErrorCode: ToolErrorCode.NotFound);
        }

        var outParams = methodDecl.ParameterList.Parameters
            .Where(p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.OutKeyword)))
            .ToList();

        if (outParams.Count < 2)
        {
            return new OutParamConversionResult(true,
                $"Method '{methodName}' has fewer than 2 out parameters ({outParams.Count}). No conversion needed.",
                null, null, 0, [], ErrorCode: ToolErrorCode.TargetIneligible);
        }

        if (semanticModel.GetDeclaredSymbol(methodDecl, cancellationToken) is not IMethodSymbol methodSymbol)
        {
            return new OutParamConversionResult(true, "Could not resolve method symbol.", null, null, 0, []);
        }

        string originalReturn = methodDecl.ReturnType.ToString();
        bool isVoid = originalReturn is "void" or "Task";
        bool isAsync = methodDecl.Modifiers.Any(m => m.IsKind(SyntaxKind.AsyncKeyword));

        // Build the tuple type string
        var outElements = outParams.Select(p =>
            $"{p.Type?.ToString().Replace("out ", "").Trim() ?? "object"} {p.Identifier.Text}");

        string tupleType;
        if (isVoid)
        {
            tupleType = $"({string.Join(", ", outElements)})";
        }
        else
        {
            tupleType = $"({originalReturn} result, {string.Join(", ", outElements)})";
        }

        if (isAsync && isVoid)
        {
            tupleType = $"Task<({string.Join(", ", outElements)})>";
        }
        else if (isAsync && !isVoid)
        {
            tupleType = $"Task<({originalReturn.Replace("Task<", "").TrimEnd('>')} result, {string.Join(", ", outElements)})>";
        }

        var originalSignature = $"{originalReturn} {methodName}({methodDecl.ParameterList})";
        var outParamNames = outParams.Select(p => p.Identifier.Text).ToList();

        // --- Rewrite the method declaration ---
        var editor = await DocumentEditor.CreateAsync(document, cancellationToken);

        // 1. Change return type
        var newReturnType = SyntaxFactory.ParseTypeName(tupleType)
            .WithLeadingTrivia(methodDecl.ReturnType.GetLeadingTrivia())
            .WithTrailingTrivia(methodDecl.ReturnType.GetTrailingTrivia());
        editor.ReplaceNode(methodDecl.ReturnType, newReturnType);

        // 2. Remove out parameters from parameter list
        var newParams = methodDecl.ParameterList.Parameters
            .Where(p => !p.Modifiers.Any(m => m.IsKind(SyntaxKind.OutKeyword)));
        var newParamList = SyntaxFactory.ParameterList(
            SyntaxFactory.SeparatedList(newParams));
        editor.ReplaceNode(methodDecl.ParameterList, newParamList);

        // 3. Rewrite method body: introduce locals for each out param, fix returns
        if (methodDecl.Body != null)
        {
            var newBody = RewriteMethodBody(methodDecl.Body, outParamNames, isVoid);
            editor.ReplaceNode(methodDecl.Body, newBody);
        }

        var modifiedDocument = editor.GetChangedDocument();
        var callSiteWarnings = new List<string>();
        int callSitesRewritten = 0;

        // --- Find and rewrite call sites ---
        var references = await SymbolFinder.FindReferencesAsync(methodSymbol, solution, cancellationToken);
        var callSitesByDocument = references
            .SelectMany(r => r.Locations)
            .GroupBy(l => l.Document.Id);

        // Apply method body changes first
        var updatedSolution = modifiedDocument.Project.Solution;

        foreach (var docGroup in callSitesByDocument)
        {
            var callDoc = updatedSolution.GetDocument(docGroup.Key);
            if (callDoc == null)
            {
                continue;
            }

            var callRoot = await callDoc.GetSyntaxRootAsync(cancellationToken);
            if (callRoot == null)
            {
                continue;
            }

            var callEditor = await DocumentEditor.CreateAsync(callDoc, cancellationToken);
            bool changed = false;

            foreach (var location in docGroup)
            {
                // TODO: in the declaring document callRoot is the rewritten tree but this span is from the original,
                // so same-file call sites are silently left unchanged with no warning.
                var span = location.Location.SourceSpan;
                var node = callRoot.FindNode(span, getInnermostNodeForTie: true);

                // Walk up to find the invocation expression
                var invocation = node.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault()
                    ?? (node as InvocationExpressionSyntax);
                if (invocation == null)
                {
                    continue;
                }

                // Collect out argument variable names used at call site
                var outArgs = invocation.ArgumentList.Arguments
                    .Where(a => a.RefKindKeyword.IsKind(SyntaxKind.OutKeyword))
                    .ToList();

                // Build new argument list (remove out args)
                var newArgs = invocation.ArgumentList.Arguments
                    .Where(a => !a.RefKindKeyword.IsKind(SyntaxKind.OutKeyword));
                var newArgList = SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(newArgs));
                var newInvocation = invocation.WithArgumentList(newArgList);

                // Determine statement context
                var statement = invocation.Ancestors().OfType<StatementSyntax>().FirstOrDefault();
                if (statement == null)
                {
                    callSiteWarnings.Add($"Could not rewrite complex call site at {location.Location.GetLineSpan()}");
                    continue;
                }

                var outVarNames = outArgs.Select(a =>
                {
                    // Handle "out var x" and "out T x" declaration patterns
                    if (a.Expression is DeclarationExpressionSyntax decl)
                    {
                        return decl.Designation is SingleVariableDesignationSyntax sv ? sv.Identifier.Text : "_";
                    }

                    return a.Expression.ToString().TrimStart('_').Trim();
                }).ToList();

                StatementSyntax? replacement = null;

                if (statement is ExpressionStatementSyntax exprStmt && exprStmt.Expression == invocation)
                {
                    // Standalone call: Method(arg, out x, out y)
                    // -> var (x, y) = Method(arg);  or  var (result, x, y) = Method(arg);
                    string tupleVars = isVoid
                        ? $"({string.Join(", ", outVarNames)})"
                        : $"(_, {string.Join(", ", outVarNames)})";
                    replacement = SyntaxFactory.ParseStatement(
                        $"var {tupleVars} = {newInvocation.ToFullString()};")
                        .WithLeadingTrivia(statement.GetLeadingTrivia())
                        .WithTrailingTrivia(statement.GetTrailingTrivia());
                }
                else if (statement is LocalDeclarationStatementSyntax localDecl)
                {
                    // TODO: does not check that the initializer IS the invocation, so `var ok = !M(out a, out b);`
                    // loses the surrounding expression; such sites belong in the complex-usage branch.
                    // bool ok = Method(arg, out x, out y)
                    // -> var (ok, x, y) = Method(arg);
                    var assignedVarName = localDecl.Declaration.Variables.FirstOrDefault()?.Identifier.Text ?? "result";
                    string tupleVars = isVoid
                        ? $"({string.Join(", ", outVarNames)})"
                        : $"({assignedVarName}, {string.Join(", ", outVarNames)})";
                    replacement = SyntaxFactory.ParseStatement(
                        $"var {tupleVars} = {newInvocation.ToFullString()};")
                        .WithLeadingTrivia(statement.GetLeadingTrivia())
                        .WithTrailingTrivia(statement.GetTrailingTrivia());
                }
                else if (statement is ExpressionStatementSyntax exprStmt2 &&
                         exprStmt2.Expression is AssignmentExpressionSyntax assignExpr &&
                         assignExpr.Right == invocation)
                {
                    // existing = Method(arg, out x, out y)
                    var assignedText = assignExpr.Left.ToString();
                    string tupleVars = isVoid
                        ? $"({string.Join(", ", outVarNames)})"
                        : $"({assignedText}, {string.Join(", ", outVarNames)})";
                    replacement = SyntaxFactory.ParseStatement(
                        $"var {tupleVars} = {newInvocation.ToFullString()};")
                        .WithLeadingTrivia(statement.GetLeadingTrivia())
                        .WithTrailingTrivia(statement.GetTrailingTrivia());
                }
                else
                {
                    // Complex usage -> add a TODO comment and do a best-effort argument rewrite.
                    // The comment must be a block comment: the call stays on the same line. Not counted
                    // as rewritten, because the site still needs a manual edit (it is in the warnings).
                    callSiteWarnings.Add(
                        $"TODO: manual rewrite needed at {location.Location.GetLineSpan()} - complex out-param usage");
                    callEditor.ReplaceNode(invocation, newInvocation
                        .WithLeadingTrivia(invocation.GetLeadingTrivia()
                            .Add(SyntaxFactory.Comment("/* TODO: rewrite for ValueTuple return */"))
                            .Add(SyntaxFactory.Space))
                        .WithTrailingTrivia(invocation.GetTrailingTrivia()));
                    changed = true;
                    continue;
                }

                if (replacement != null)
                {
                    callEditor.ReplaceNode(statement, replacement);
                    changed = true;
                    callSitesRewritten++;
                }
            }

            if (changed)
            {
                var changedCallDoc = callEditor.GetChangedDocument();
                updatedSolution = changedCallDoc.Project.Solution;
            }
        }

        // Materialize the changed documents as file text for the caller to route through the
        // shared write chokepoint (ApplyDiff/ApplyProposedChangesAsync) -> this engine must not
        // write to disk itself.
        var changes = new DocumentChangeSet();
        foreach (var pc in updatedSolution.GetChanges(solution).GetProjectChanges())
        {
            foreach (var docId in pc.GetChangedDocuments())
            {
                var newDoc = updatedSolution.GetDocument(docId)!;
                var changedPath = new FilePathWrapper(newDoc.FilePath ?? newDoc.Name, _workspaceManager.GetSolutionRoot());
                changes[changedPath] = (await newDoc.GetTextAsync(cancellationToken)).ToString();
            }
        }

        var newSig = $"{tupleType} {methodName}({string.Join(", ", methodDecl.ParameterList.Parameters.Where(p => !p.Modifiers.Any(m => m.IsKind(SyntaxKind.OutKeyword))))})";
        return new OutParamConversionResult(
            false,
            $"Converted '{methodName}' to return {tupleType}. {callSitesRewritten} call site(s) rewritten.",
            originalSignature,
            newSig,
            callSitesRewritten,
            callSiteWarnings,
            changes);
    }

    private static BlockSyntax RewriteMethodBody(
        BlockSyntax body, List<string> outParamNames, bool isVoid)
    {
        // Insert local variable declarations for each out param at method top
        var localDecls = outParamNames.Select(name =>
            SyntaxFactory.ParseStatement($"var {name} = default!;\n")
                .WithLeadingTrivia(body.Statements.FirstOrDefault()?.GetLeadingTrivia()
                    ?? SyntaxFactory.TriviaList(SyntaxFactory.Whitespace("    "))));

        // Build the tuple expression for returns
        string tupleArgs = isVoid
            ? $"({string.Join(", ", outParamNames)})"
            : $"(result, {string.Join(", ", outParamNames)})";

        // Rewrite return statements
        var rewriter = new ReturnRewriter(outParamNames, isVoid);
        var rewrittenBody = (BlockSyntax)rewriter.Visit(body);

        // Check if there's a trailing return; add one if the body doesn't already end with return
        var stmts = rewrittenBody.Statements.ToList();
        bool lastIsReturn = stmts.LastOrDefault() is ReturnStatementSyntax;

        var newStmts = localDecls.Concat(stmts);
        if (!lastIsReturn)
        {
            var finalReturn = SyntaxFactory.ParseStatement($"return {tupleArgs};\n")
                .WithLeadingTrivia(SyntaxFactory.TriviaList(SyntaxFactory.Whitespace("    ")));
            newStmts = newStmts.Append(finalReturn);
        }

        return rewrittenBody.WithStatements(
            SyntaxFactory.List(newStmts));
    }

    private sealed class ReturnRewriter : CSharpSyntaxRewriter
    {
        private readonly List<string> _outParamNames;
        private readonly bool _isVoid;

        public ReturnRewriter(List<string> outParamNames, bool isVoid)
        {
            _outParamNames = outParamNames;
            _isVoid = isVoid;
        }

        public override SyntaxNode? VisitReturnStatement(ReturnStatementSyntax node)
        {
            string tupleArgs;
            if (node.Expression == null || _isVoid)
            {
                tupleArgs = $"({string.Join(", ", _outParamNames)})";
            }
            else
            {
                tupleArgs = $"({node.Expression}, {string.Join(", ", _outParamNames)})";
            }

            return SyntaxFactory.ParseStatement($"return {tupleArgs};\n")
                .WithLeadingTrivia(node.GetLeadingTrivia())
                .WithTrailingTrivia(node.GetTrailingTrivia());
        }
    }
}
