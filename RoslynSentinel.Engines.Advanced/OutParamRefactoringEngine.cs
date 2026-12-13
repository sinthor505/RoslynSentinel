using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.FindSymbols;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Advanced;

public record OutParamConversionResult(
    [property: System.Text.Json.Serialization.JsonIgnore] bool IsError,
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

        // Find the target method; a local function matches only when no method has that name.
        var methodMatches = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == methodName)
            .Cast<SyntaxNode>()
            .ToList();
        if (methodMatches.Count == 0)
        {
            methodMatches = root.DescendantNodes()
                .OfType<LocalFunctionStatementSyntax>()
                .Where(f => f.Identifier.Text == methodName)
                .Cast<SyntaxNode>()
                .ToList();
        }

        // Only overloads with out parameters are convertible; narrow to them when any exist.
        var outMatches = methodMatches.Where(m => ParameterListOf(m).Parameters.Any(IsOutParameter)).ToList();
        var methodDecl = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(outMatches.Count > 0 ? outMatches : methodMatches, "Method", methodName);

        if (methodDecl == null)
        {
            return new OutParamConversionResult(true, $"Method '{methodName}' not found in {filePath}.", null, null, 0, [], ErrorCode: ToolErrorCode.NotFound);
        }

        var outParams = ParameterListOf(methodDecl).Parameters
            .Where(IsOutParameter)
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

        // An async method cannot declare out parameters, so a Task return type here is an ordinary return value.
        string originalReturn = ReturnTypeOf(methodDecl).ToString();
        bool isVoid = originalReturn == "void";

        // Build the tuple type string
        var outElements = outParams.Select(p => $"{p.Type?.ToString().Trim() ?? "object"} {p.Identifier.Text}");
        string tupleType = isVoid
            ? $"({string.Join(", ", outElements)})"
            : $"({originalReturn} result, {string.Join(", ", outElements)})";

        var originalSignature = $"{originalReturn} {methodName}({ParameterListOf(methodDecl)})";
        var callSiteWarnings = new List<string>();
        int callSitesRewritten = 0;

        // --- Rewrite call sites first, against the original text ---
        // The annotation changes no text, so reference spans stay valid in the declaring document too,
        // and the method can be found again after its call sites have been edited.
        var methodMarker = new SyntaxAnnotation();
        var updatedSolution = solution.WithDocumentSyntaxRoot(
            document.Id, root.ReplaceNode(methodDecl, methodDecl.WithAdditionalAnnotations(methodMarker)));

        var references = await SymbolFinder.FindReferencesAsync(methodSymbol, solution, cancellationToken);
        var callSitesByDocument = references
            .SelectMany(r => r.Locations)
            .GroupBy(l => l.Document.Id);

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
                var node = callRoot.FindNode(location.Location.SourceSpan, findInsideTrivia: true, getInnermostNodeForTie: true);

                // Doc comment references and nameof(M) are not calls and keep compiling.
                if (node.Parent is CrefSyntax || node.Ancestors().OfType<InvocationExpressionSyntax>()
                        .Any(i => i.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" }))
                {
                    continue;
                }

                // The reference must be the thing being invoked, not an argument of some other call.
                var target = node as ExpressionSyntax;
                if (target?.Parent is MemberAccessExpressionSyntax access && access.Name == target)
                {
                    target = access;
                }
                else if (target?.Parent is MemberBindingExpressionSyntax binding)
                {
                    target = binding;
                }

                if (target?.Parent is not InvocationExpressionSyntax invocation || invocation.Expression != target)
                {
                    callSiteWarnings.Add($"TODO: manual rewrite needed at {location.Location.GetLineSpan()} - '{methodName}' is used without being invoked");
                    continue;
                }

                var outArgs = invocation.ArgumentList.Arguments
                    .Where(a => a.RefKindKeyword.IsKind(SyntaxKind.OutKeyword))
                    .ToList();

                // Build new argument list (remove out args)
                var newArgs = invocation.ArgumentList.Arguments
                    .Where(a => !a.RefKindKeyword.IsKind(SyntaxKind.OutKeyword));
                var newArgList = SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(newArgs));
                var newInvocation = invocation.WithArgumentList(newArgList);

                // Determine statement context
                var statement = invocation.Ancestors().OfType<StatementSyntax>().FirstInOrderOrDefault();
                if (statement == null)
                {
                    callSiteWarnings.Add($"Could not rewrite complex call site at {location.Location.GetLineSpan()}");
                    continue;
                }

                StatementSyntax? replacement = null;

                if (statement is ExpressionStatementSyntax exprStmt && exprStmt.Expression == invocation)
                {
                    // Standalone call: Method(arg, out var x, out var y) -> var (x, y) = Method(arg);
                    var discard = isVoid ? null : "_";
                    replacement = BuildDeconstruction(discard, discard, true, outArgs, newInvocation);
                }
                else if (statement is LocalDeclarationStatementSyntax { Declaration.Variables: [{ Initializer: { } initializer } declarator] } localDecl
                         && initializer.Value == invocation && !isVoid)
                {
                    // bool ok = Method(arg, out var x, out var y) -> var (ok, x, y) = Method(arg);
                    var declaredType = localDecl.Declaration.Type;
                    var name = declarator.Identifier.Text;
                    replacement = BuildDeconstruction(
                        $"{declaredType.WithoutTrivia()} {name}", name,
                        declaredType.IsVar || declaredType.ToString() == originalReturn, outArgs, newInvocation);
                }
                else if (statement is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax assignExpr }
                         && assignExpr.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && assignExpr.Right == invocation && !isVoid)
                {
                    // existing = Method(arg, out x, out y) -> (existing, x, y) = Method(arg);
                    replacement = BuildDeconstruction(assignExpr.Left.ToString(), null, false, outArgs, newInvocation);
                }

                if (replacement == null)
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

                callEditor.ReplaceNode(statement, replacement
                    .WithLeadingTrivia(statement.GetLeadingTrivia())
                    .WithTrailingTrivia(statement.GetTrailingTrivia()));
                changed = true;
                callSitesRewritten++;
            }

            if (changed)
            {
                updatedSolution = callEditor.GetChangedDocument().Project.Solution;
            }
        }

        // --- Rewrite the method declaration ---
        var declaringDoc = updatedSolution.GetDocument(document.Id)!;
        var editor = await DocumentEditor.CreateAsync(declaringDoc, cancellationToken);
        var currentDecl = editor.OriginalRoot.GetAnnotatedNodes(methodMarker).ExactlyOne();
        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        editor.ReplaceNode(currentDecl, RewriteDeclarationForTuple(currentDecl, tupleType, outParams, isVoid, eol));

        updatedSolution = editor.GetChangedDocument().Project.Solution;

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

        var newSig = $"{tupleType} {methodName}({string.Join(", ", ParameterListOf(methodDecl).Parameters.Where(p => !IsOutParameter(p)))})";
        return new OutParamConversionResult(
            false,
            $"Converted '{methodName}' to return {tupleType}. {callSitesRewritten} call site(s) rewritten.",
            originalSignature,
            newSig,
            callSitesRewritten,
            callSiteWarnings,
            changes);
    }

    private static bool IsOutParameter(ParameterSyntax parameter) =>
        parameter.Modifiers.Any(m => m.IsKind(SyntaxKind.OutKeyword));

    // The target is a method or a local function; the two share no base type that exposes these.
    private static ParameterListSyntax ParameterListOf(SyntaxNode declaration) =>
        declaration is LocalFunctionStatementSyntax local ? local.ParameterList : ((MethodDeclarationSyntax)declaration).ParameterList;

    private static TypeSyntax ReturnTypeOf(SyntaxNode declaration) =>
        declaration is LocalFunctionStatementSyntax local ? local.ReturnType : ((MethodDeclarationSyntax)declaration).ReturnType;

    private static SyntaxNode RewriteDeclarationForTuple(
        SyntaxNode declaration, string tupleType, List<ParameterSyntax> outParams, bool isVoid, string eol)
    {
        var returnType = ReturnTypeOf(declaration);
        var newReturnType = SyntaxFactory.ParseTypeName(tupleType).WithTriviaFrom(returnType);
        var parameterList = ParameterListOf(declaration);
        var newParamList = SyntaxFactory.ParameterList(
                SyntaxFactory.SeparatedList(parameterList.Parameters.Where(p => !IsOutParameter(p))))
            .WithTriviaFrom(parameterList);

        if (declaration is LocalFunctionStatementSyntax local)
        {
            var newLocal = local.WithReturnType(newReturnType).WithParameterList(newParamList);
            if (local.ExpressionBody is { } localArrow)
            {
                var block = BlockFromExpressionBody(local, localArrow, local.SemicolonToken, isVoid, eol);
                newLocal = newLocal.WithExpressionBody(null).WithSemicolonToken(default)
                    .WithBody(RewriteBodyForTuple(block, outParams, isVoid));
                return EndHeaderLine(newLocal);
            }

            return local.Body == null ? newLocal : newLocal.WithBody(RewriteBodyForTuple(local.Body, outParams, isVoid));
        }

        var method = (MethodDeclarationSyntax)declaration;
        var newMethod = method.WithReturnType(newReturnType).WithParameterList(newParamList);
        if (method.ExpressionBody is { } arrow)
        {
            var block = BlockFromExpressionBody(method, arrow, method.SemicolonToken, isVoid, eol);
            newMethod = newMethod.WithExpressionBody(null).WithSemicolonToken(default)
                .WithBody(RewriteBodyForTuple(block, outParams, isVoid));
            return EndHeaderLine(newMethod);
        }

        return method.Body == null ? newMethod : newMethod.WithBody(RewriteBodyForTuple(method.Body, outParams, isVoid));
    }

    // '=> expr;' becomes the equivalent block, which then takes the same rewrite as a block body.
    private static BlockSyntax BlockFromExpressionBody(
        SyntaxNode declaration, ArrowExpressionClauseSyntax arrow, SyntaxToken semicolon, bool isVoid, string eol)
    {
        var indent = declaration.GetLeadingTrivia().LastInOrderOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToString();
        var expression = arrow.Expression.WithoutTrivia();
        var statement = expression is ThrowExpressionSyntax thrown ? $"throw {thrown.Expression};"
            : isVoid ? $"{expression};"
            : $"return {expression};";

        var block = (BlockSyntax)SyntaxFactory.ParseStatement($"{{{eol}{indent}    {statement}{eol}{indent}}}");
        return block
            .WithLeadingTrivia(SyntaxFactory.Whitespace(indent))
            .WithTrailingTrivia(semicolon.TrailingTrivia);
    }

    // The text before '=>' ends in a space, or nothing; the opening brace goes on its own line.
    private static SyntaxNode EndHeaderLine(SyntaxNode declaration)
    {
        var body = declaration.ChildNodes().OfType<BlockSyntax>().ExactlyOne();
        var lastHeaderToken = body.OpenBraceToken.GetPreviousToken();
        var comments = lastHeaderToken.TrailingTrivia.Where(t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia));
        // The parsed opening brace already ends in the resolved line ending; the header line takes the same one.
        var trailing = SyntaxFactory.TriviaList(comments.SelectMany(c => new[] { SyntaxFactory.Space, c }))
            .AddRange(body.OpenBraceToken.TrailingTrivia);
        return declaration.ReplaceToken(lastHeaderToken, lastHeaderToken.WithTrailingTrivia(trailing));
    }

    private static BlockSyntax RewriteBodyForTuple(
        BlockSyntax body, List<ParameterSyntax> outParams, bool isVoid)
    {
        var outParamNames = outParams.Select(p => p.Identifier.Text).ToList();

        // Each former out param becomes a typed local at method top ('var x = default!' does not compile).
        var localDecls = outParams.Select(p =>
            SyntaxFactory.ParseStatement($"{p.Type} {p.Identifier.Text} = default!;\n")
                .WithLeadingTrivia(body.Statements.FirstOrDefault()?.GetLeadingTrivia()
                    ?? SyntaxFactory.TriviaList(SyntaxFactory.Whitespace("    "))));

        var rewrittenBody = (BlockSyntax)new ReturnRewriter(outParamNames, isVoid).Visit(body);
        var stmts = rewrittenBody.Statements.ToList();
        var newStmts = localDecls.Concat(stmts);

        // Only a void method can fall off the end; a non-void one already returns or throws on every path.
        if (isVoid && stmts.LastInOrderOrDefault() is not (ReturnStatementSyntax or ThrowStatementSyntax))
        {
            newStmts = newStmts.Append(SyntaxFactory.ParseStatement($"return ({string.Join(", ", outParamNames)});\n")
                .WithLeadingTrivia(SyntaxFactory.TriviaList(SyntaxFactory.Whitespace("    "))));
        }

        return rewrittenBody.WithStatements(SyntaxFactory.List(newStmts));
    }

    /// <summary>
    /// Builds the deconstruction statement that replaces a call statement. <paramref name="first"/> is the element for the
    /// original return value ("_", "bool ok", an existing variable, or null for void); <paramref name="canUseVarFirst"/>
    /// says that element may be declared by a leading 'var (...)'.
    /// </summary>
    private static StatementSyntax BuildDeconstruction(
        string? first, string? firstName, bool canUseVarFirst, List<ArgumentSyntax> outArgs, InvocationExpressionSyntax newInvocation)
    {
        var allNew = canUseVarFirst && outArgs.All(a =>
            a.Expression is DeclarationExpressionSyntax { Type.IsVar: true } or IdentifierNameSyntax { Identifier.Text: "_" });

        var elements = outArgs.Select(a =>
            allNew && a.Expression is DeclarationExpressionSyntax decl ? decl.Designation.ToString() : a.Expression.ToString()).ToList();

        var firstElement = allNew ? firstName : first;
        if (firstElement != null)
        {
            elements.Insert(0, firstElement);
        }

        var prefix = allNew ? "var " : "";
        return SyntaxFactory.ParseStatement($"{prefix}({string.Join(", ", elements)}) = {newInvocation.WithoutTrivia()};");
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

        // A return inside a lambda or local function belongs to that function, not to the converted method.
        public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node) => node;

        public override SyntaxNode? VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node) => node;

        public override SyntaxNode? VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax node) => node;

        public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node) => node;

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
