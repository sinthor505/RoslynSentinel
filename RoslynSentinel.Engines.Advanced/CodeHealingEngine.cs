using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Advanced;

public class CodeHealingEngine
{
    private readonly IWorkspaceReader _workspaceManager;
    private readonly SentinelConfiguration _config;

    public CodeHealingEngine(IWorkspaceReader workspaceManager, SentinelConfiguration config)
    {
        _workspaceManager = workspaceManager;
        _config = config;
    }

    public async Task<DocumentEditResult> FixThreadSleepAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        var rewriter = new ThreadSleepRewriter();
        var newRoot = rewriter.Visit(root);
        var formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString()
        };
    }

    private class ThreadSleepRewriter : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            var call = node.Expression.ToString();
            if (call is "Thread.Sleep" or "System.Threading.Thread.Sleep")
            {
                var asyncMethod = node.Ancestors().OfType<MethodDeclarationSyntax>().FirstInOrderOrDefault(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.AsyncKeyword)));
                if (asyncMethod != null)
                {
                    var delay = SyntaxFactory.InvocationExpression(
                        SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName("Task"), SyntaxFactory.IdentifierName("Delay")),
                        node.ArgumentList);
                    return SyntaxFactory.AwaitExpression(delay).WithTriviaFrom(node).WithAdditionalAnnotations(Formatter.Annotation);
                }
            }
            return base.VisitInvocationExpression(node);
        }
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> AddRetryPolicyAsync(string f, int sl, int el, int rc, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, f);

        var root = await document.GetSyntaxRootAsync(cancellationToken: cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + f + "'.");
        }

        var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();
        MethodDeclarationSyntax? method = null;
        if (sl > 0 && el > 0)
        {
            method = methods.FirstInOrderOrDefault(m =>
            {
                var span = m.GetLocation().GetLineSpan();
                return span.StartLinePosition.Line + 1 >= sl && span.EndLinePosition.Line + 1 <= el;
            });
        }
        method ??= methods.FirstInOrderOrDefault();
        if (method?.Body == null)
        {
            var withBody = methods.Where(m => m.Body != null).Select(m => m.Identifier.ValueText).Distinct().ToList();
            var searched = sl > 0 && el > 0
                ? "Looked for a method with a block body inside lines " + sl + "-" + el + ", else the first method in the file."
                : "Looked for the first method in the file.";
            var listing = withBody.Count > 0
                ? " Methods in '" + f + "' with a block body: " + string.Join(", ", withBody) + "."
                : " No method in '" + f + "' has a block body.";
            throw new NotFoundException("Method body not found in '" + f + "'. " + searched + listing, MissingTargetKinds.Method);
        }

        var retryDecl = SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(
                SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.IntKeyword)),
                SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.VariableDeclarator(
                        SyntaxFactory.Identifier("_retryCount"), null,
                        SyntaxFactory.EqualsValueClause(
                            SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(0)))))));

        var tryBody = SyntaxFactory.Block(
            method.Body.Statements.Add(SyntaxFactory.BreakStatement()));

        var filterExpr = SyntaxFactory.BinaryExpression(
            SyntaxKind.LessThanExpression,
            SyntaxFactory.IdentifierName("_retryCount"),
            SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(rc)));

        var catchBody = SyntaxFactory.Block(
            SyntaxFactory.ExpressionStatement(
                SyntaxFactory.PostfixUnaryExpression(SyntaxKind.PostIncrementExpression,
                    SyntaxFactory.IdentifierName("_retryCount"))));

        var catchClause = SyntaxFactory.CatchClause(
            SyntaxFactory.CatchDeclaration(SyntaxFactory.ParseTypeName("Exception")),
            SyntaxFactory.CatchFilterClause(filterExpr),
            catchBody);

        var whileStmt = SyntaxFactory.WhileStatement(
            SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression),
            SyntaxFactory.Block(SyntaxFactory.TryStatement(tryBody, SyntaxFactory.SingletonList(catchClause), null)));

        // The new body keeps the old body's brace trivia (indentation, the line break after the closing brace), so the
        // lines around the method keep their layout; only the annotated body is formatted.
        var newBody = SyntaxFactory.Block(retryDecl, whileStmt).WithTriviaFrom(method.Body).WithAdditionalAnnotations(Formatter.Annotation);
        var newMethod = method.WithBody(newBody);
        var newRoot = root.ReplaceNode(method, newMethod);
        var formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = f,
            UpdatedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString()
        };
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentChangeSet> ModernizeExceptionsAsync(List<ExceptionTarget> targets, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var changes = new DocumentChangeSet();

        foreach (var target in targets)
        {
            var document = DocumentLookup.FindDocumentOrNull(solution, target.FilePath);
            if (document == null)
            {
                continue;
            }

            var root = await document.GetSyntaxRootAsync(cancellationToken);
            var text = await document.GetTextAsync(cancellationToken);
            if (target.Line < 1 || target.Line > text.Lines.Count)
            {
                continue;
            }

            var lineSpan = text.Lines[target.Line - 1].Span;
            var node = root?.FindNode(lineSpan).DescendantNodesAndSelf().OfType<ThrowStatementSyntax>().FirstInOrderOrDefault();

            if (node?.Expression is ObjectCreationExpressionSyntax oce)
            {
                var ns = root?.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault()?.Name.ToString();
                var newExceptionName = target.NewExceptionName;
                var newOce = oce.WithType(SyntaxFactory.ParseTypeName(newExceptionName).WithTriviaFrom(oce.Type).WithAdditionalAnnotations(Formatter.Annotation));
                var newRoot = root!.ReplaceNode(oce, newOce);
                var formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
                changes[target.FilePath] = (await formattedDoc.GetTextAsync(cancellationToken)).ToString();

                // Generate the new exception class
                var nsDeclaration = string.IsNullOrEmpty(ns) ? "" : $"namespace {ns};\n";
                var newExceptionSource = $@"using System;

{nsDeclaration}
public class {newExceptionName} : Exception
{{
    public {newExceptionName}() {{ }}
    public {newExceptionName}(string message) : base(message) {{ }}
    public {newExceptionName}(string message, Exception inner) : base(message, inner) {{ }}
}}";
                var newFilePath = Path.Combine(Path.GetDirectoryName(target.FilePath) ?? "", $"{newExceptionName}.cs");
                changes[newFilePath] = newExceptionSource;
            }
        }

        return changes;
    }

    public record ExceptionTarget(FilePathWrapper FilePath, int Line, string NewExceptionName);
}
