using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Engines.Basic.Extraction;

public class MemberExtractionEngine
{
    // {0} is the target class name.
    private const string DuplicatedCompanionMessage = "Duplicated in {0}; move or remove the staying callers";

    private readonly IWorkspaceManager _workspaceManager;

    public MemberExtractionEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    // stripAttributes follows cancellationToken so existing positional callers keep compiling.
    public async Task<MemberExtractionResult> ExtractAsync(FilePathWrapper filePath, string className, IReadOnlyList<string> methodNames, string targetClassName, ExtractionErrorPolicy errorPolicy, CancellationToken cancellationToken = default, string? stripAttributes = null)
    {
        var original = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var (sourceDocument, sourceDeclaration, sourceSymbol) = await LocateSourceClassAsync(original, filePath, className, cancellationToken);
        var takenNames = await CollectTypeNamesAsync(original, cancellationToken);
        RefuseUnsupportedClassShape(sourceDeclaration, sourceSymbol, className);
        RefuseExistingTarget(original, sourceDocument, targetClassName, takenNames);
        var (implFieldName, takenFieldName) = ResolveWrapperFieldName(sourceSymbol, targetClassName);

        var solutionRoot = _workspaceManager.GetSolutionRoot();
        var eol = await _workspaceManager.ResolveEolAsync(sourceDocument, cancellationToken);
        var sentinelName = ExtractionSolutionOps.NewSentinelName(className, takenNames);
        var warnings = new List<ExtractionWarning>();
        if (takenFieldName is not null)
        {
            var classLine = sourceDeclaration.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            warnings.Add(new ExtractionWarning(ExtractionWarningKind.WrapperFieldRenamed, implFieldName, filePath, classLine, $"'{className}' already has a member or constructor parameter named '{takenFieldName}', the default name of the field that holds '{targetClassName}'; the field is named '{implFieldName}' instead."));
        }

        var roots = ResolveRoots(sourceDeclaration, sourceDeclaration.SyntaxTree.GetRoot(cancellationToken), filePath, methodNames, errorPolicy, warnings);
        var forwarded = await BuildForwardedSolutionAsync(original, sourceDocument.Id, sourceSymbol, className, sentinelName, roots, targetClassName, implFieldName, eol, ParseAttributeNames(stripAttributes), cancellationToken);

        var checkedSolution = await CheckSharedStateAndMarkCompanionsAsync(forwarded, sourceDocument.Id, filePath, className, sentinelName, targetClassName, roots, eol, warnings, cancellationToken);
        var restored = await RenameSentinelBackAsync(checkedSolution, sourceDocument.Id, sentinelName, className, cancellationToken);
        var changes = await ExtractionSolutionOps.DiffAsync(original, restored, solutionRoot, cancellationToken);
        CollectHashIfRegionWarnings(sourceDeclaration, filePath, className, warnings);
        return new MemberExtractionResult(changes, warnings);
    }

    // Step 15, on S0: an inactive #if/#elif/#else branch inside the source class whose disabled text names the class is not seen by the rename,
    // so the Impl copy carries it unchanged; one warning per such branch, at the directive that opens it.
    private static void CollectHashIfRegionWarnings(ClassDeclarationSyntax declaration, FilePathWrapper filePath, string className, List<ExtractionWarning> warnings)
    {
        var root = declaration.SyntaxTree.GetRoot();
        var span = declaration.Span;
        var name = new System.Text.RegularExpressions.Regex($@"(?<![\p{{L}}\p{{N}}_]){System.Text.RegularExpressions.Regex.Escape(className)}(?![\p{{L}}\p{{N}}_])", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var directives = declaration.DescendantTrivia().Where(t => t.IsDirective).Select(t => t.GetStructure()).OfType<BranchingDirectiveTriviaSyntax>();
        foreach (var directive in directives)
        {
            // Only the directive that opens an inactive branch (IsActive is false for directives nested inside disabled text).
            if (directive is not (IfDirectiveTriviaSyntax or ElifDirectiveTriviaSyntax or ElseDirectiveTriviaSyntax) || !directive.IsActive || directive.BranchTaken || !span.Contains(directive.Span))
            {
                continue;
            }

            var next = directive.GetNextDirective(d => d.IsActive);
            var end = next is null ? span.End : Math.Min(next.SpanStart, span.End);
            if (end <= directive.FullSpan.End)
            {
                continue;
            }

            var mentionsClass = root.DescendantTrivia(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(directive.FullSpan.End, end))
                .Where(t => t.IsKind(SyntaxKind.DisabledTextTrivia))
                .Any(t => name.IsMatch(t.ToString()));
            if (mentionsClass)
            {
                var line = directive.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                warnings.Add(new ExtractionWarning(ExtractionWarningKind.HashIfRegion, className, filePath, line, $"The inactive conditional-compilation region opened at line {line} mentions '{className}' and is not renamed in the extracted copy; edit it manually."));
            }
        }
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
                throw MemberRefactoringNotFound.Method(name, root, filePath.ToString(), nameof(methodNames));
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

            var shaped = methods.Select(overload => (Method: overload, Shape: UnsupportedShape(overload))).FirstInOrderOrDefault(x => x.Shape is not null);
            if (shaped.Shape is not null)
            {
                failures.Add((name, ExtractionRefusalReason.UnsupportedMethodShape, $"'{name}' has an unsupported shape: {shaped.Shape}.", LineOf(shaped.Method)));
                continue;
            }

            valid.Add(name);
        }

        if (failures is not [var firstFailure, ..])
        {
            return valid;
        }

        if (errorPolicy == ExtractionErrorPolicy.rejectAll || valid.Count == 0)
        {
            var first = firstFailure;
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
        var declaration = NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.ValueText == className).ToList() ?? new List<ClassDeclarationSyntax>(), "Class", className);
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

    // The name of the field that holds the extracted class in the source class: "_" + lower-first target name, or that base name plus "_" and a random
    // suffix when a member or constructor parameter of the source already has it (a field of that name would collide, a parameter would shadow it).
    // TakenBase is the base name that was taken, or null when the base name is used.
    private static (string FieldName, string? TakenBase) ResolveWrapperFieldName(INamedTypeSymbol symbol, string targetClassName)
    {
        var baseName = "_" + char.ToLowerInvariant(targetClassName[0]) + targetClassName[1..];
        var taken = new HashSet<string>(symbol.GetMembers().Where(m => !m.IsImplicitlyDeclared).Select(m => m.Name), StringComparer.Ordinal);
        taken.UnionWith(symbol.InstanceConstructors.Where(c => !c.IsImplicitlyDeclared).SelectMany(c => c.Parameters).Select(p => p.Name));
        if (!taken.Contains(baseName))
        {
            return (baseName, null);
        }

        string candidate;
        do
        {
            candidate = baseName + "_" + ExtractionSolutionOps.NewRandomSuffix();
        }
        while (taken.Contains(candidate));
        return (candidate, baseName);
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

    // Comma-separated attribute names as written in source (with or without the "Attribute" suffix; case-sensitive); blank entries are ignored.
    private static IReadOnlySet<string> ParseAttributeNames(string? stripAttributes) =>
        (stripAttributes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);

    // S1 renames the class to the sentinel, S2 adds the Impl document, S3 forwards the roots, S4 prunes what this call orphaned.
    private static async Task<Solution> BuildForwardedSolutionAsync(Solution original, DocumentId sourceDocument, INamedTypeSymbol sourceSymbol, string className, string sentinelName, IReadOnlyList<string> roots, string targetClassName, string implFieldName, string eol, IReadOnlySet<string> stripAttributeNames, CancellationToken cancellationToken)
    {
        var renamed = await ExtractionSolutionOps.RenameTypeAsync(original, sourceSymbol, sentinelName, cancellationToken);
        var documents = new[] { sourceDocument };
        var baseline = await ExtractionSolutionOps.FindUnreferencedMembersAsync(renamed, documents, cancellationToken);
        var withImpl = await ExtractionSolutionOps.AddImplDocumentAsync(renamed, sourceDocument, sentinelName, targetClassName, roots, cancellationToken, stripAttributeNames);
        var forwarded = await ExtractionSolutionOps.ForwardMethodsAsync(withImpl, sourceDocument, sentinelName, roots, targetClassName, implFieldName, eol, cancellationToken);
        return await ExtractionSolutionOps.PruneAsync(forwarded, documents, baseline, cancellationToken);
    }

    private static async Task<Solution> RenameSentinelBackAsync(Solution solution, DocumentId sourceDocument, string sentinelName, string className, CancellationToken cancellationToken)
    {
        var document = solution.GetDocument(sourceDocument) ?? throw new InvalidOperationException("The source document is not part of the solution.");
        var root = await document.GetSyntaxRootAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no C# syntax tree.");
        var model = await document.GetSemanticModelAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no semantic model.");
        var sentinel = NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.ValueText == sentinelName).ToList(), "class", sentinelName)
            ?? throw new InvalidOperationException($"Sentinel class '{sentinelName}' was not found in '{document.Name}'.");
        var symbol = model.GetDeclaredSymbol(sentinel, cancellationToken) ?? throw new InvalidOperationException($"Sentinel class '{sentinelName}' has no declared symbol.");
        return await ExtractionSolutionOps.RenameTypeAsync(solution, symbol, className, cancellationToken);
    }

    // Step 13, on S4 (before the rename back): refuses a field that both classes use and share mutably, then marks every companion kept in both classes
    // and still used by a staying member of the source with [Obsolete] and a DuplicatedCompanion warning.
    private static async Task<Solution> CheckSharedStateAndMarkCompanionsAsync(Solution solution, DocumentId sourceDocumentId, FilePathWrapper filePath, string className, string sentinelName, string targetClassName, IReadOnlyList<string> roots, string eol, List<ExtractionWarning> warnings, CancellationToken cancellationToken)
    {
        var sourceDocument = solution.GetDocument(sourceDocumentId) ?? throw new InvalidOperationException("The source document is not part of the solution.");
        var directory = Path.GetDirectoryName(sourceDocument.FilePath) ?? throw new InvalidOperationException($"Document '{sourceDocument.Name}' has no file path.");
        var implIds = solution.GetDocumentIdsWithFilePath(Path.Combine(directory, targetClassName + ".cs"));
        if (implIds.IsEmpty)
        {
            throw new InvalidOperationException($"The document of the extracted class '{targetClassName}' is not part of the solution.");
        }

        var source = await LoadClassAsync(solution, sourceDocumentId, sentinelName, cancellationToken);
        var impl = await LoadClassAsync(solution, implIds[0], targetClassName, cancellationToken);
        RefuseSharedMutableState(source, impl, className, targetClassName);
        var newRoot = MarkDuplicatedCompanions(source, impl, filePath, className, targetClassName, roots, eol, warnings);
        return newRoot is null ? solution : solution.WithDocumentSyntaxRoot(sourceDocumentId, newRoot);
    }

    private static async Task<(ClassDeclarationSyntax Declaration, SemanticModel Model, INamedTypeSymbol Symbol)> LoadClassAsync(Solution solution, DocumentId documentId, string name, CancellationToken cancellationToken)
    {
        var document = solution.GetDocument(documentId) ?? throw new InvalidOperationException("A document of the extraction is not part of the solution.");
        var root = await document.GetSyntaxRootAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no C# syntax tree.");
        var model = await document.GetSemanticModelAsync(cancellationToken) ?? throw new InvalidOperationException($"Document '{document.Name}' has no semantic model.");
        var declaration = NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.ValueText == name).ToList(), "class", name)
            ?? throw new InvalidOperationException($"Class '{name}' was not found in '{document.Name}'.");
        var symbol = model.GetDeclaredSymbol(declaration, cancellationToken) ?? throw new InvalidOperationException($"Class '{name}' has no declared symbol.");
        return (declaration, model, symbol);
    }

    // A field that is declared (by name) in both classes and referenced from members of both (a constructor's own assignment of it does not count)
    // is only safe when it is const, or readonly and assigned only from a constructor parameter (the pass-through constructor keeps the identity).
    private static void RefuseSharedMutableState((ClassDeclarationSyntax Declaration, SemanticModel Model, INamedTypeSymbol Symbol) source, (ClassDeclarationSyntax Declaration, SemanticModel Model, INamedTypeSymbol Symbol) impl, string className, string targetClassName)
    {
        var implFields = impl.Symbol.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsImplicitlyDeclared).ToDictionary(f => f.Name);
        foreach (var field in source.Symbol.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsImplicitlyDeclared))
        {
            if (field.IsConst || !implFields.TryGetValue(field.Name, out var implField))
            {
                continue;
            }

            var sourceUse = FieldUsage(source.Declaration, source.Model, field);
            var implUse = FieldUsage(impl.Declaration, impl.Model, implField);
            if (!sourceUse.Referenced || !implUse.Referenced)
            {
                continue;
            }

            string? problem = null;
            if (field.IsStatic || implField.IsStatic)
            {
                problem = "it is static";
            }
            else if (!field.IsReadOnly || !implField.IsReadOnly)
            {
                problem = "it is not readonly";
            }
            else if (sourceUse.AssignedOtherwise || implUse.AssignedOtherwise || HasInitializer(field) || HasInitializer(implField))
            {
                problem = "it is readonly but not assigned only from a constructor parameter";
            }

            if (problem is not null)
            {
                throw new ExtractionRefusedException(ExtractionRefusalReason.SharedMutableState, $"Field '{field.Name}' is referenced by members of both '{className}' and '{targetClassName}' and {problem}; only const, or readonly and assigned only from a constructor parameter, can be shared.");
            }
        }

        static bool HasInitializer(IFieldSymbol field) => SingleElement.OrAmbiguous(field.DeclaringSyntaxReferences, "field", field.Name)?.GetSyntax() is VariableDeclaratorSyntax { Initializer: not null };
    }

    // Referenced: a use of the field other than a constructor's `field = expr;` / `this.field = expr;` statement. AssignedOtherwise: such a statement whose value is not a constructor parameter.
    private static (bool Referenced, bool AssignedOtherwise) FieldUsage(ClassDeclarationSyntax declaration, SemanticModel model, IFieldSymbol field)
    {
        var referenced = false;
        var assignedOtherwise = false;
        foreach (var name in declaration.DescendantNodes().OfType<IdentifierNameSyntax>().Where(n => n.Identifier.ValueText == field.Name))
        {
            if (!SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name).Symbol?.OriginalDefinition, field))
            {
                continue;
            }

            if (!IsConstructorAssignmentTarget(name, out var value))
            {
                referenced = true;
                continue;
            }

            if (!IsConstructorParameter(value, model))
            {
                assignedOtherwise = true;
            }
        }

        return (referenced, assignedOtherwise);

        static bool IsConstructorAssignmentTarget(IdentifierNameSyntax name, out ExpressionSyntax value)
        {
            value = name;
            SyntaxNode target = name.Parent is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access && access.Name == name ? access : name;
            if (target.Parent is not AssignmentExpressionSyntax assignment || assignment.Left != target || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
                || assignment.Parent is not ExpressionStatementSyntax { Parent: BlockSyntax })
            {
                return false;
            }

            var constructor = assignment.Ancestors().OfType<ConstructorDeclarationSyntax>().FirstInOrderOrDefault();
            if (constructor is null || assignment.Ancestors().TakeWhile(a => a != constructor).Any(a => a is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            {
                return false;
            }

            value = assignment.Right;
            return true;
        }

        // A parameter, possibly parenthesized or null-coalesced (`p ?? throw ...`): the reference passed in is the one stored.
        static bool IsConstructorParameter(ExpressionSyntax value, SemanticModel model)
        {
            while (true)
            {
                switch (value)
                {
                    case ParenthesizedExpressionSyntax parenthesized:
                        value = parenthesized.Expression;
                        continue;
                    case BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression):
                        value = coalesce.Left;
                        continue;
                    default:
                        return model.GetSymbolInfo(value).Symbol is IParameterSymbol;
                }
            }
        }
    }

    // Companions: non-forwarded methods, properties and constants declared in both classes (same name and signature) and used by another staying member of the source, or not private;
    // and every nested type declared in both (a dead private one is pruned before this).
    // Returns the source document's new root (the companions carry [Obsolete]), or null when there are none. Warning lines are those of the edited source file.
    private static SyntaxNode? MarkDuplicatedCompanions((ClassDeclarationSyntax Declaration, SemanticModel Model, INamedTypeSymbol Symbol) source, (ClassDeclarationSyntax Declaration, SemanticModel Model, INamedTypeSymbol Symbol) impl, FilePathWrapper filePath, string className, string targetClassName, IReadOnlyList<string> roots, string eol, List<ExtractionWarning> warnings)
    {
        var implKeys = new HashSet<string>(impl.Symbol.GetMembers().Select(CompanionKey).OfType<string>(), StringComparer.Ordinal);
        var staying = source.Declaration.Members.Where(m => m is not MethodDeclarationSyntax method || !roots.Contains(method.Identifier.ValueText)).ToList();
        var referencedBy = staying.ToDictionary(m => m, m => ReferencedSymbols(m, source.Model));
        var candidates = new List<(MemberDeclarationSyntax Member, HashSet<string> Names, HashSet<string> StillUsed)>();
        foreach (var member in staying)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var stillUsed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var symbol in DeclaredSymbols(member, source.Model))
            {
                if (CompanionKey(symbol) is not { } key || !implKeys.Contains(key))
                {
                    continue;
                }

                // A private duplicate nobody else uses is pruned from the source; a non-private one stays visible to other code, so it is marked either way.
                var used = referencedBy.Any(r => r.Key != member && r.Value.Contains(symbol));
                if (used || symbol.DeclaredAccessibility != Accessibility.Private || symbol is INamedTypeSymbol)
                {
                    names.Add(symbol.Name);
                    if (used)
                    {
                        stillUsed.Add(symbol.Name);
                    }
                }
            }

            if (names.Count > 0)
            {
                candidates.Add((member, names, stillUsed));
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var message = string.Format(System.Globalization.CultureInfo.InvariantCulture, DuplicatedCompanionMessage, targetClassName);
        var annotation = new SyntaxAnnotation("DuplicatedCompanion");
        var newRoot = source.Declaration.SyntaxTree.GetRoot().ReplaceNodes(candidates.Select(c => c.Member), (old, _) => AddObsolete(old, message, eol).WithAdditionalAnnotations(annotation));
        var marked = newRoot.GetAnnotatedNodes(annotation).OfType<MemberDeclarationSyntax>().OrderBy(n => n.SpanStart).ToList();
        for (var i = 0; i < marked.Count; i++)
        {
            var identifiers = marked[i] switch
            {
                MethodDeclarationSyntax method => [method.Identifier],
                PropertyDeclarationSyntax property => [property.Identifier],
                FieldDeclarationSyntax field => field.Declaration.Variables.Where(v => candidates[i].Names.Contains(v.Identifier.ValueText)).Select(v => v.Identifier).ToList(),
                BaseTypeDeclarationSyntax type => [type.Identifier],
                DelegateDeclarationSyntax @delegate => [@delegate.Identifier],
                _ => new List<SyntaxToken>()
            };
            foreach (var identifier in identifiers)
            {
                var line = identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                var detail = candidates[i].StillUsed.Contains(identifier.ValueText)
                    ? $"'{identifier.ValueText}' is kept in both '{className}' and '{targetClassName}' and is still used by a staying member of '{className}'; move or remove the staying callers."
                    : $"'{identifier.ValueText}' is kept in both '{className}' and '{targetClassName}' and was not removed from the source, so other code may use either copy; remove the copy in '{className}' or in '{targetClassName}' once no caller needs both.";
                warnings.Add(new ExtractionWarning(ExtractionWarningKind.DuplicatedCompanion, identifier.ValueText, filePath, line, detail));
            }
        }

        return newRoot;

        static string? CompanionKey(ISymbol symbol) => symbol switch
        {
            IMethodSymbol { MethodKind: MethodKind.Ordinary } method => $"{method.Name}`{method.TypeParameters.Length}({string.Join(",", method.Parameters.Select(p => p.RefKind + " " + p.Type.ToDisplayString()))})",
            IFieldSymbol { IsConst: true } field => "const " + field.Name,
            IPropertySymbol { IsIndexer: false } property => "property " + property.Name,
            INamedTypeSymbol type => $"type {type.Name}`{type.Arity}",
            _ => null
        };

        static IEnumerable<ISymbol> DeclaredSymbols(MemberDeclarationSyntax member, SemanticModel model) => member switch
        {
            MethodDeclarationSyntax method => model.GetDeclaredSymbol(method) is { } symbol ? [symbol] : [],
            PropertyDeclarationSyntax property => model.GetDeclaredSymbol(property) is { } symbol ? [symbol] : [],
            FieldDeclarationSyntax field => field.Declaration.Variables.Select(v => model.GetDeclaredSymbol(v)).OfType<ISymbol>().ToList(),
            BaseTypeDeclarationSyntax type => model.GetDeclaredSymbol(type) is { } symbol ? [symbol] : [],
            DelegateDeclarationSyntax @delegate => model.GetDeclaredSymbol(@delegate) is { } symbol ? [symbol] : [],
            _ => []
        };

        static HashSet<ISymbol> ReferencedSymbols(MemberDeclarationSyntax member, SemanticModel model)
        {
            var result = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            foreach (var name in member.DescendantNodes().OfType<SimpleNameSyntax>())
            {
                var info = model.GetSymbolInfo(name);
                foreach (var symbol in info.Symbol is { } single ? [single] : info.CandidateSymbols)
                {
                    result.Add(symbol.OriginalDefinition);
                }
            }

            return result;
        }
    }

    // Puts [System.Obsolete("...")] first among the member's attribute lists, keeping the member's leading trivia (doc comment, indent) above it.
    internal static MemberDeclarationSyntax AddObsolete(MemberDeclarationSyntax member, string message, string eol)
    {
        if (member.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() is "Obsolete" or "ObsoleteAttribute" or "System.Obsolete" or "System.ObsoleteAttribute"))
        {
            return member;
        }

        var leading = member.GetLeadingTrivia();
        var indent = leading.Count > 0 && leading[^1].IsKind(SyntaxKind.WhitespaceTrivia) ? leading[^1].ToString() : string.Empty;
        var argument = SyntaxFactory.AttributeArgument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(message)));
        var attribute = SyntaxFactory.Attribute(SyntaxFactory.ParseName("System.Obsolete"), SyntaxFactory.AttributeArgumentList(SyntaxFactory.SingletonSeparatedList(argument)));
        var trailing = indent.Length == 0 ? SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(eol)) : SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(eol), SyntaxFactory.Whitespace(indent));
        var list = SyntaxFactory.AttributeList(SyntaxFactory.SingletonSeparatedList(attribute)).WithLeadingTrivia(leading).WithTrailingTrivia(trailing);
        var stripped = member.WithLeadingTrivia(SyntaxTriviaList.Empty);
        return stripped.WithAttributeLists(stripped.AttributeLists.Insert(0, list));
    }
}
