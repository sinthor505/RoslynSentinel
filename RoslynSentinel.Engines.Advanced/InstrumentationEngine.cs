using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.NotFound;

namespace RoslynSentinel.Engines.Advanced;

public class InstrumentationEngine
{
    private readonly IWorkspaceReader _workspaceManager;

    public InstrumentationEngine(IWorkspaceReader workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Wraps a method's body in a try/catch/finally block.
    /// </summary>
    [Obsolete("No production caller. Check how it picks its target before wiring it up.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> AddTryCatchToMethodAsync(FilePathWrapper filePath, string methodName, string exceptionType = "Exception", bool addFinally = false, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var methodNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList() ?? new System.Collections.Generic.List<MethodDeclarationSyntax>(), "Method", methodName);
        if (methodNode == null || methodNode.Body == null)
        {
            var detail = methodNode == null ? DeclarationNotFound.Describe("method", nameof(methodName), methodName, root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString()) : null;
            throw new ToolNotFoundException($"Method or body not found: {methodName}." + (detail is null ? "" : " " + detail.Message), MissingTargetKinds.Method, methodName) { Facts = detail?.Facts ?? [] };
        }

        var catchBlock = SyntaxFactory.CatchClause(
            SyntaxFactory.CatchDeclaration(SyntaxFactory.ParseTypeName(exceptionType), SyntaxFactory.Identifier("ex")),
            null,
            SyntaxFactory.Block(
                SyntaxFactory.ThrowStatement() // Rethrow the caught exception
            ));

        var tryStatement = SyntaxFactory.TryStatement(
            methodNode.Body,
            SyntaxFactory.SingletonList(catchBlock),
            addFinally ? SyntaxFactory.FinallyClause(SyntaxFactory.Block()) : null
        );

        var newMethodNode = methodNode.WithBody(SyntaxFactory.Block(tryStatement));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Try/catch added to method.",
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, methodNode, newMethodNode, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    /// <summary>
    /// Wraps all public methods in a class in try/catch blocks.
    /// </summary>
    [Obsolete("No production caller. Check how it picks its target before wiring it up.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> AddTryCatchToClassAsync(FilePathWrapper filePath, string className, string exceptionType = "Exception", CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", className) ?? throw DeclarationNotFound.NotFound($"Class not found: {className}.", "class", nameof(className), className, root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Class, className);
        var publicMethods = classNode.Members.OfType<MethodDeclarationSyntax>()
            .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword)) && m.Body != null)
            .ToList();

        var annotation = Formatter.Annotation;
        var newRoot = root!.ReplaceNodes(publicMethods, (oldMethod, newMethod) =>
        {
            var catchBlock = SyntaxFactory.CatchClause(
                SyntaxFactory.CatchDeclaration(SyntaxFactory.ParseTypeName(exceptionType), SyntaxFactory.Identifier("ex")),
                null,
                SyntaxFactory.Block(SyntaxFactory.ThrowStatement())
            );

            var tryStatement = SyntaxFactory.TryStatement(
                newMethod.Body!,
                SyntaxFactory.SingletonList(catchBlock),
                null
            );

            return newMethod.WithBody(SyntaxFactory.Block(tryStatement)).WithAdditionalAnnotations(annotation);
        });

        var formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Try/catch added to class methods.",
            UpdatedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString()
        };
    }

    /// <summary>
    /// Adds Stopwatch diagnostics (prefix start, postfix stop and log) to a method.
    /// </summary>
    [Obsolete("No production caller. Check how it picks its target before wiring it up.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> AddStopwatchDiagnosticsAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax ?? throw new InvalidOperationException($"Could not parse syntax root for file: {filePath}");
        var methodNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList(), "Method", methodName);
        if (methodNode == null || methodNode.Body == null)
        {
            var detail = methodNode == null ? DeclarationNotFound.Describe("method", nameof(methodName), methodName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), filePath.ToString()) : null;
            throw new ToolNotFoundException($"Method or body not found: {methodName} in file: {filePath}." + (detail is null ? "" : " " + detail.Message), MissingTargetKinds.Method, methodName) { Facts = detail?.Facts ?? [] };
        }

        // Shared annotation for every node introduced below (the added using directive, if any, and
        // the rewritten method) -> lets the final FormatAnnotatedSpansAsync pass reformat just these
        // edited spans instead of reflowing the whole file.
        var annotation = Formatter.Annotation;

        if (!root.Usings.Any(u => u.Name?.ToString() == "System.Diagnostics"))
        {
            root = root.AddUsings(SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("System.Diagnostics")).WithAdditionalAnnotations(annotation));
        }

        // Re-find method after root change
        methodNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList(), "Method", methodName);

        var swStart = SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(SyntaxFactory.IdentifierName("var"))
            .WithVariables(SyntaxFactory.SingletonSeparatedList(
                SyntaxFactory.VariableDeclarator("sw")
                .WithInitializer(SyntaxFactory.EqualsValueClause(SyntaxFactory.InvocationExpression(
                    SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName("Stopwatch"), SyntaxFactory.IdentifierName("StartNew"))))))));

        var swLog = SyntaxFactory.ExpressionStatement(SyntaxFactory.ParseExpression($"Console.WriteLine($\"[{methodName}] completed in {{sw.ElapsedMilliseconds}}ms\")"));

        // If method returns void, just append. If it returns a value, we have to capture the return, log, then return.
        // Using a try/finally block is the most robust way to inject post-fix logic regardless of return statements.

        var finallyClause = SyntaxFactory.FinallyClause(SyntaxFactory.Block(swLog));
        var tryStatement = SyntaxFactory.TryStatement(methodNode!.Body!, SyntaxFactory.List<CatchClauseSyntax>(), finallyClause);

        var newBody = SyntaxFactory.Block(swStart, tryStatement);
        var newMethodNode = methodNode.WithBody(newBody).WithAdditionalAnnotations(annotation);

        var newRoot = root.ReplaceNode(methodNode, newMethodNode);
        var formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Stopwatch diagnostics added to method.",
            UpdatedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString()
        };
    }
}
