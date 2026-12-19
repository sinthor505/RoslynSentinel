using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Modernization;

/// <summary>Rewrites a class to the .NET BackgroundService hosting model.</summary>
public class BackgroundServiceModernizationEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public BackgroundServiceModernizationEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Converts a class into a .NET BackgroundService.
    /// </summary>
    /// <remarks>
    /// Limitation: existing interfaces are kept after BackgroundService, but a class that derives from a non-interface
    /// base class (or from a base type the semantic model cannot resolve) is refused with a
    /// <see cref="TargetIneligibleException"/>, because it cannot derive from both that base and BackgroundService.
    /// </remarks>
    public async Task<DocumentEditResult> ModernizeToBackgroundServiceAsync(FilePathWrapper filePath, string className, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax ?? throw new InvalidOperationException("Could not parse syntax root.");
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList(), "Class", className) ?? throw MemberRefactoringNotFound.Class(className, root, filePath.ToString());
        // Existing interfaces must survive the conversion. A base class cannot be told apart from an interface
        // by syntax alone, so classify through the semantic model of the original (unmodified) tree.
        var keptInterfaces = new List<BaseTypeSyntax>();
        if (classNode.BaseList != null)
        {
            var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
            foreach (var existing in classNode.BaseList.Types)
            {
                var existingType = semanticModel?.GetTypeInfo(existing.Type, cancellationToken).Type;
                if (existingType?.TypeKind == TypeKind.Interface)
                {
                    keptInterfaces.Add(existing.WithoutTrivia());
                    continue;
                }

                // Refuse before any text is produced so the file is left unchanged.
                var baseName = existing.Type.ToString();
                var isResolvedClass = existingType != null && existingType.TypeKind != TypeKind.Error;
                throw new TargetIneligibleException(isResolvedClass
                    ? $"Class '{className}' already derives from '{baseName}'; a class cannot derive from both {baseName} and BackgroundService. Convert it manually or remove the base class first."
                    : $"Class '{className}' has base type '{baseName}' that could not be resolved as an interface, so it may be a base class; a class cannot derive from both a base class and BackgroundService. Make sure '{baseName}' resolves (or is an interface), or convert the class manually.");
            }
        }

        // 1. Add using
        if (!root.Usings.Any(u => u.Name?.ToString() == "Microsoft.Extensions.Hosting"))
        {
            root = root.AddUsings(SyntaxFactory.UsingDirective(SyntaxFactory.ParseName("Microsoft.Extensions.Hosting")).WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed).WithAdditionalAnnotations(Formatter.Annotation));
            // Re-find class node after root modification (stale reference otherwise)
            classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList(), "Class", className) ?? throw new InvalidOperationException("Class not found after root modification.");
        }

        // 2. Change base class
        var baseType = SyntaxFactory.SimpleBaseType(SyntaxFactory.ParseTypeName("BackgroundService"));
        // The base list takes over the line break that ended the class header, so the brace stays on its own line.
        // BackgroundService first, then the kept interfaces.
        var baseTypes = new List<BaseTypeSyntax> { baseType };
        baseTypes.AddRange(keptInterfaces);
        var baseList = SyntaxFactory.BaseList(SyntaxFactory.SeparatedList(baseTypes));
        ClassDeclarationSyntax newClass;
        if (classNode.BaseList != null)
        {
            newClass = classNode.WithBaseList(baseList.WithTriviaFrom(classNode.BaseList).WithAdditionalAnnotations(Formatter.Annotation));
        }
        else
        {
            var headerEnd = classNode.TypeParameterList?.GreaterThanToken ?? classNode.Identifier;
            newClass = classNode.ReplaceToken(headerEnd, headerEnd.WithTrailingTrivia()).WithBaseList(baseList.WithTrailingTrivia(headerEnd.TrailingTrivia).WithAdditionalAnnotations(Formatter.Annotation));
        }

        // 3. Add ExecuteAsync override
        var executeAsync = SyntaxFactory.MethodDeclaration(SyntaxFactory.ParseTypeName("Task"), "ExecuteAsync").AddModifiers(SyntaxFactory.Token(SyntaxKind.ProtectedKeyword), SyntaxFactory.Token(SyntaxKind.OverrideKeyword), SyntaxFactory.Token(SyntaxKind.AsyncKeyword)).AddParameterListParameters(SyntaxFactory.Parameter(SyntaxFactory.Identifier("stoppingToken")).WithType(SyntaxFactory.ParseTypeName("CancellationToken"))).WithBody(SyntaxFactory.Block(SyntaxFactory.WhileStatement(SyntaxFactory.PrefixUnaryExpression(SyntaxKind.LogicalNotExpression, SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName("stoppingToken"), SyntaxFactory.IdentifierName("IsCancellationRequested"))), SyntaxFactory.Block(SyntaxFactory.ExpressionStatement(SyntaxFactory.ParseExpression("await Task.Delay(1000, stoppingToken)"))))));
        newClass = newClass.AddMembers(executeAsync.WithLeadingTrivia(SyntaxFactory.CarriageReturnLineFeed).WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed).WithAdditionalAnnotations(Formatter.Annotation));
        var newRoot = root.ReplaceNode(classNode, newClass);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            UpdatedText = await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
            FilePath = filePath
        };
    }
}
