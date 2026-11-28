using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

public class MemberExtractionEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public MemberExtractionEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public async Task<MemberExtractionResult> ExtractAsync(FilePathWrapper filePath, string className, IReadOnlyList<string> methodNames, string targetClassName, ExtractionErrorPolicy errorPolicy, CancellationToken cancellationToken = default)
    {
        var original = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var (sourceDocument, sourceDeclaration, sourceSymbol) = await LocateSourceClassAsync(original, filePath, className, cancellationToken);
        var takenNames = await CollectTypeNamesAsync(original, cancellationToken);
        RefuseUnsupportedClassShape(sourceDeclaration, sourceSymbol, className);
        RefuseExistingTarget(original, sourceDocument, targetClassName, takenNames);

        var solutionRoot = _workspaceManager.GetSolutionRoot();
        var eol = await _workspaceManager.ResolveEolAsync(sourceDocument, cancellationToken);
        var sentinelName = ExtractionSolutionOps.NewSentinelName(className, takenNames);
        var warnings = new List<ExtractionWarning>();

        var roots = ResolveRoots(sourceDeclaration, sourceDeclaration.SyntaxTree.GetRoot(), filePath, methodNames, errorPolicy, warnings);
        var forwarded = await BuildForwardedSolutionAsync(original, sourceDocument.Id, sourceSymbol, className, sentinelName, roots, targetClassName, eol, cancellationToken);

        // TODO Step 13: shared-mutable-state refusal and duplicated-companion [Obsolete] edit run on 'forwarded' here, before the rename back.
        var restored = await RenameSentinelBackAsync(forwarded, sourceDocument.Id, sentinelName, className, cancellationToken);
        var changes = await ExtractionSolutionOps.DiffAsync(original, restored, solutionRoot, cancellationToken);
        return new MemberExtractionResult(changes, warnings);
    }

    /// <summary>Checks each listed name for eligibility, applies errorPolicy and returns the names to forward.</summary>
    private static IReadOnlyList<string> ResolveRoots(ClassDeclarationSyntax declaration, SyntaxNode root, FilePathWrapper filePath, IReadOnlyList<string> methodNames, ExtractionErrorPolicy errorPolicy, List<ExtractionWarning> warnings)
    {
        var named = new List<(SyntaxNode Node, string Name, string Kind)>();
        foreach (var member in declaration.Members)
        {
            switch (member)
            {
                case MethodDeclarationSyntax method:
                    named.Add((method, method.Identifier.ValueText, "method"));
                    break;
                case PropertyDeclarationSyntax property:
                    named.Add((property, property.Identifier.ValueText, "property"));
                    break;
                case EventDeclarationSyntax evt:
                    named.Add((evt, evt.Identifier.ValueText, "event"));
                    break;
                case BaseFieldDeclarationSyntax field:
                    foreach (var variable in field.Declaration.Variables)
                    {
                        named.Add((field, variable.Identifier.ValueText, field is EventFieldDeclarationSyntax ? "event" : "field"));
                    }
                    break;
                case BaseTypeDeclarationSyntax type:
                    named.Add((type, type.Identifier.ValueText, "type"));
                    break;
                case DelegateDeclarationSyntax del:
                    named.Add((del, del.Identifier.ValueText, "type"));
                    break;
            }
        }

        foreach (var name in methodNames)
        {
            if (!named.Any(m => m.Name == name))
            {
                throw MemberRefactoringNotFound.Method(name, root, filePath.ToString(), "methodNames");
            }
        }

        var failures = new List<(string Name, ExtractionRefusalReason Reason, string Detail, int Line)>();
        var valid = new List<string>();
        foreach (var name in methodNames)
        {
            var candidates = named.Where(m => m.Name == name).ToList();
            var methods = candidates.Where(m => m.Node is MethodDeclarationSyntax).Select(m => (MethodDeclarationSyntax)m.Node).ToList();
            if (methods.Count == 0)
            {
                failures.Add((name, ExtractionRefusalReason.ListedMemberNotMethod, $"'{name}' is a {candidates[0].Kind} and not a method.", LineOf(candidates[0].Node)));
                continue;
            }

            var shaped = methods.Select(overload => (Method: overload, Shape: UnsupportedShape(overload))).FirstOrDefault(x => x.Shape is not null);
            if (shaped.Shape is not null)
            {
                failures.Add((name, ExtractionRefusalReason.UnsupportedMethodShape, $"'{name}' has an unsupported shape: {shaped.Shape}.", LineOf(shaped.Method)));
                continue;
            }

            valid.Add(name);
        }

        if (failures.Count == 0)
        {
            return valid;
        }

        if (errorPolicy == ExtractionErrorPolicy.rejectAll || valid.Count == 0)
        {
            var first = failures[0];
            var others = failures.Skip(1).Select(f => f.Name).ToList();
            var detail = others.Count == 0 ? first.Detail : $"{first.Detail} Other failing names: {string.Join(", ", others)}.";
            throw new ExtractionRefusedException(first.Reason, detail);
        }

        foreach (var failure in failures)
        {
            warnings.Add(new ExtractionWarning(ExtractionWarningKind.LeftBehindMember, failure.Name, filePath, failure.Line, failure.Detail));
        }

        return valid;

        static int LineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

        static string? UnsupportedShape(MethodDeclarationSyntax method)
        {
            if (method.Modifiers.Any(SyntaxKind.AbstractKeyword))
            {
                return "abstract";
            }

            if (method.Modifiers.Any(SyntaxKind.ExternKeyword))
            {
                return "extern";
            }

            if (method.Modifiers.Any(SyntaxKind.PartialKeyword) && method.Body is null && method.ExpressionBody is null)
            {
                return "partial method without a body";
            }

            if (method.ReturnType is RefTypeSyntax)
            {
                return "ref-returning";
            }

            if (method.Body is not null && method.Body.DescendantNodes(n => n is not LocalFunctionStatementSyntax && n is not AnonymousFunctionExpressionSyntax).OfType<YieldStatementSyntax>().Any())
            {
                return "iterator (contains yield)";
            }

            return null;
        }
    }

    private static async Task<(Document Document, ClassDeclarationSyntax Declaration, INamedTypeSymbol Symbol)> LocateSourceClassAsync(Solution solution, FilePathWrapper filePath, string className, CancellationToken cancellationToken)
    {
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var declaration = root?.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.ValueText == className);
        if (declaration is null)
        {
            throw MemberRefactoringNotFound.Class(className, root, filePath.ToString());
        }

        var model = await document.GetSemanticModelAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no semantic model.");
        var symbol = model.GetDeclaredSymbol(declaration, cancellationToken) ?? throw new InvalidOperationException($"Class '{className}' has no declared symbol in '{document.Name}'.");
        return (document, declaration, symbol);
    }

    private static void RefuseUnsupportedClassShape(ClassDeclarationSyntax declaration, INamedTypeSymbol symbol, string className)
    {
        if (symbol.IsStatic)
        {
            throw new ExtractionRefusedException(ExtractionRefusalReason.StaticSource, $"'{className}' is a static class.");
        }

        if (declaration.ParameterList is not null)
        {
            throw new ExtractionRefusedException(ExtractionRefusalReason.PrimaryConstructor, $"'{className}' declares a primary constructor.");
        }

        var instanceConstructors = symbol.InstanceConstructors.Count(c => !c.IsImplicitlyDeclared);
        if (instanceConstructors > 1)
        {
            throw new ExtractionRefusedException(ExtractionRefusalReason.SeveralConstructors, $"'{className}' declares {instanceConstructors} instance constructors.");
        }

        if (declaration.Modifiers.Any(SyntaxKind.PartialKeyword) || symbol.DeclaringSyntaxReferences.Length > 1)
        {
            throw new ExtractionRefusedException(ExtractionRefusalReason.UnsupportedSourceShape, $"'{className}' is partial.");
        }

        if (symbol.ContainingType is not null)
        {
            throw new ExtractionRefusedException(ExtractionRefusalReason.UnsupportedSourceShape, $"'{className}' is nested in '{symbol.ContainingType.Name}'.");
        }

        if (symbol.IsGenericType)
        {
            throw new ExtractionRefusedException(ExtractionRefusalReason.UnsupportedSourceShape, $"'{className}' is generic.");
        }

        if (declaration.BaseList is not null)
        {
            throw new ExtractionRefusedException(ExtractionRefusalReason.UnsupportedSourceShape, $"'{className}' has a base list.");
        }
    }

    private static void RefuseExistingTarget(Solution solution, Document sourceDocument, string targetClassName, IReadOnlySet<string> takenNames)
    {
        if (takenNames.Contains(targetClassName))
        {
            throw new ExtractionRefusedException(ExtractionRefusalReason.TargetAlreadyExists, $"A type named '{targetClassName}' is already declared in the solution.");
        }

        var directory = Path.GetDirectoryName(sourceDocument.FilePath) ?? throw new InvalidOperationException($"Document '{sourceDocument.Name}' has no file path.");
        var targetPath = Path.Combine(directory, targetClassName + ".cs");
        if (!solution.GetDocumentIdsWithFilePath(targetPath).IsEmpty)
        {
            throw new ExtractionRefusedException(ExtractionRefusalReason.TargetAlreadyExists, $"A document already exists at '{targetPath}'.");
        }
    }

    private static async Task<IReadOnlySet<string>> CollectTypeNamesAsync(Solution solution, CancellationToken cancellationToken)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var project in solution.Projects)
        {
            foreach (var document in project.Documents)
            {
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                if (root is null)
                {
                    continue;
                }

                foreach (var node in root.DescendantNodes())
                {
                    switch (node)
                    {
                        case BaseTypeDeclarationSyntax type:
                            names.Add(type.Identifier.ValueText);
                            break;
                        case DelegateDeclarationSyntax @delegate:
                            names.Add(@delegate.Identifier.ValueText);
                            break;
                    }
                }
            }
        }

        return names;
    }

    // S1 renames the class to the sentinel, S2 adds the Impl document, S3 forwards the roots, S4 prunes what this call orphaned.
    private static async Task<Solution> BuildForwardedSolutionAsync(Solution original, DocumentId sourceDocument, INamedTypeSymbol sourceSymbol, string className, string sentinelName, IReadOnlyList<string> roots, string targetClassName, string eol, CancellationToken cancellationToken)
    {
        var renamed = await ExtractionSolutionOps.RenameTypeAsync(original, sourceSymbol, sentinelName, cancellationToken);
        var documents = new[] { sourceDocument };
        var baseline = await ExtractionSolutionOps.FindUnreferencedMembersAsync(renamed, documents, cancellationToken);
        var withImpl = await ExtractionSolutionOps.AddImplDocumentAsync(renamed, sourceDocument, sentinelName, targetClassName, roots, cancellationToken);
        var implFieldName = "_" + char.ToLowerInvariant(targetClassName[0]) + targetClassName[1..];
        var forwarded = await ExtractionSolutionOps.ForwardMethodsAsync(withImpl, sourceDocument, sentinelName, roots, targetClassName, implFieldName, eol, cancellationToken);
        return await ExtractionSolutionOps.PruneAsync(forwarded, documents, baseline, cancellationToken);
    }

    private static async Task<Solution> RenameSentinelBackAsync(Solution solution, DocumentId sourceDocument, string sentinelName, string className, CancellationToken cancellationToken)
    {
        var document = solution.GetDocument(sourceDocument) ?? throw new InvalidOperationException("The source document is not part of the solution.");
        var root = await document.GetSyntaxRootAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no C# syntax tree.");
        var model = await document.GetSemanticModelAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no semantic model.");
        var sentinel = root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.ValueText == sentinelName)
            ?? throw new InvalidOperationException($"Sentinel class '{sentinelName}' was not found in '{document.Name}'.");
        var symbol = model.GetDeclaredSymbol(sentinel, cancellationToken) ?? throw new InvalidOperationException($"Sentinel class '{sentinelName}' has no declared symbol.");
        return await ExtractionSolutionOps.RenameTypeAsync(solution, symbol, className, cancellationToken);
    }
}
