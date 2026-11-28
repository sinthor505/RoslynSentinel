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

        // TODO Step 12: check each listed method's eligibility and apply errorPolicy before the pipeline; roots below are all listed names until then.
        var roots = methodNames;
        var forwarded = await BuildForwardedSolutionAsync(original, sourceDocument.Id, sourceSymbol, className, sentinelName, roots, targetClassName, eol, cancellationToken);

        // TODO Step 13: shared-mutable-state refusal and duplicated-companion [Obsolete] edit run on 'forwarded' here, before the rename back.
        var restored = await RenameSentinelBackAsync(forwarded, sourceDocument.Id, sentinelName, className, cancellationToken);
        var changes = await ExtractionSolutionOps.DiffAsync(original, restored, solutionRoot, cancellationToken);
        return new MemberExtractionResult(changes, warnings);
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
