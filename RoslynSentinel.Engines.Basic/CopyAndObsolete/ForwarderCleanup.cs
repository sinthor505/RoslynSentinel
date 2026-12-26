using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic.CopyAndObsolete;

public sealed record CleanupResult(Solution Solution, IReadOnlyList<ForwarderDisposition> Forwarders, IReadOnlyList<RemovedHolderField> RemovedHolderFields, IReadOnlyList<ForwarderMethod> RemovedForwarders, IReadOnlyList<RemovedHolderField> RemovedReceiverFields);

public static class ForwarderCleanup
{
    /// <summary>
    /// Cleanup on the forked solution (after the retarget): removes each old holder field of the old class that has no
    /// remaining use (D17), then removes each forwarder nothing outside its own declaration references when
    /// <paramref name="removeForwarders"/> is set (D5), and marks each kept forwarder that lacks [Obsolete] (D18).
    /// A forwarder that overrides, is overridden or implements an interface member is never removed, and an override is not marked.
    /// The forwarders are re-read from <paramref name="solutionAfterRetarget"/>; symbols of the original snapshot are not valid here.
    /// ForwarderName is the method name, or Name(ParamType, ...) (minimal display) when the old class declares several methods of that name.
    /// A receiver field of a removed forwarder is removed too once nothing references it, or (private only) once its only references are
    /// constructor assignments of a constructor parameter or a 'new' expression, which go with it.
    /// </summary>
    public static async Task<CleanupResult> RunAsync(Solution solutionAfterRetarget, IWorkspaceManager workspaceManager, FilePathWrapper oldClassFile, string className, IReadOnlyList<string>? memberNames, IReadOnlyCollection<FilePathWrapper> touchedFiles, bool removeForwarders, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(solutionAfterRetarget);
        ArgumentNullException.ThrowIfNull(workspaceManager);
        ArgumentNullException.ThrowIfNull(touchedFiles);

        var removedFields = new List<RemovedHolderField>();
        var solution = await RemoveOldHolderFieldsAsync(solutionAfterRetarget, workspaceManager, oldClassFile, className, touchedFiles, removedFields, cancellationToken);
        var dispositions = new List<ForwarderDisposition>();
        var removedForwarders = new List<ForwarderMethod>();
        solution = await CleanUpForwardersAsync(solution, workspaceManager, oldClassFile, className, memberNames, removeForwarders, dispositions, removedForwarders, cancellationToken);
        var removedReceiverFields = new List<RemovedHolderField>();
        solution = await RemoveUnusedReceiverFieldsAsync(solution, workspaceManager, oldClassFile, className, removedForwarders, removedReceiverFields, cancellationToken);
        return new CleanupResult(solution, dispositions, removedFields, removedForwarders, removedReceiverFields);
    }

    // D17: an old field is a field of the old class's type declared in a touched file (not inside the old class itself).
    // It goes when every reference is an assignment statement of a creation, an identifier, a literal or default, or a plain
    // (non-awaited, non-conditional) factory call; a factory call is accepted because the dropped initializer of a test
    // fixture's engine has no effect the caller depends on, and this follows D17. Its own declaration and initializer
    // (whatever the shape) are not references. Any other use (read, nameof, cref, ref/out, arrow-bodied or
    // embedded-statement assignment, an await or conditional-access value) keeps the field.
    private static async Task<Solution> RemoveOldHolderFieldsAsync(Solution solution, IWorkspaceManager workspaceManager, FilePathWrapper oldClassFile, string className, IReadOnlyCollection<FilePathWrapper> touchedFiles, List<RemovedHolderField> removedFields, CancellationToken cancellationToken)
    {
        var oldClass = await ResolveOldClassAsync(solution, oldClassFile, className, cancellationToken);
        if (oldClass is null)
        {
            return solution;
        }

        var solutionRoot = workspaceManager.GetSolutionRoot();
        var removals = new Dictionary<DocumentId, List<SyntaxNode>>();
        foreach (var file in touchedFiles.Distinct())
        {
            var document = DocumentLookup.FindDocumentOrNull(solution, file);
            var root = document is null ? null : await document.GetSyntaxRootAsync(cancellationToken);
            var model = document is null ? null : await document.GetSemanticModelAsync(cancellationToken);
            if (document is null || root is null || model is null)
            {
                continue;
            }

            foreach (var fieldDeclaration in root.DescendantNodes().OfType<FieldDeclarationSyntax>())
            {
                var removable = new List<VariableDeclaratorSyntax>();
                foreach (var variable in fieldDeclaration.Declaration.Variables)
                {
                    if (model.GetDeclaredSymbol(variable, cancellationToken) is not IFieldSymbol field
                        || field.IsConst
                        || !IsOldClass(field.Type, oldClass)
                        || SymbolEqualityComparer.Default.Equals(field.ContainingType.OriginalDefinition, oldClass.OriginalDefinition))
                    {
                        continue;
                    }

                    var assignments = await FindRemovableAssignmentsAsync(solution, field, cancellationToken);
                    if (assignments is null || assignments.Any(a => solution.GetDocumentId(a.SyntaxTree) is null))
                    {
                        continue;
                    }

                    removable.Add(variable);
                    foreach (var assignment in assignments)
                    {
                        AddRemoval(removals, solution.GetDocumentId(assignment.SyntaxTree)!, assignment);
                    }

                    removedFields.Add(new RemovedHolderField(new FilePathWrapper(document.FilePath ?? document.Name, solutionRoot), field.ContainingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), field.Name));
                }

                if (removable.Count == 0)
                {
                    continue;
                }

                // Removing every declarator would leave an empty declaration, so the whole field declaration goes instead.
                if (removable.Count == fieldDeclaration.Declaration.Variables.Count)
                {
                    AddRemoval(removals, document.Id, fieldDeclaration);
                }
                else
                {
                    foreach (var variable in removable)
                    {
                        AddRemoval(removals, document.Id, variable);
                    }
                }
            }
        }

        // Removals in one document run last-to-first and each re-reads the document, so earlier targets stay valid.
        var current = solution;
        foreach (var pair in removals)
        {
            foreach (var node in pair.Value.OrderByDescending(n => n.SpanStart))
            {
                current = await RemoveNodeAsync(current, pair.Key, node, workspaceManager, cancellationToken);
            }
        }

        return current;
    }

    private static void AddRemoval(Dictionary<DocumentId, List<SyntaxNode>> removals, DocumentId documentId, SyntaxNode node)
    {
        if (!removals.TryGetValue(documentId, out var nodes))
        {
            nodes = [];
            removals[documentId] = nodes;
        }

        if (!nodes.Contains(node))
        {
            nodes.Add(node);
        }
    }

    private static async Task<INamedTypeSymbol?> ResolveOldClassAsync(Solution solution, FilePathWrapper oldClassFile, string className, CancellationToken cancellationToken)
    {
        var document = DocumentLookup.RequireDocument(solution, oldClassFile);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var declaration = root is null ? null : FindClass(root, className);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        return declaration is null || model is null ? null : model.GetDeclaredSymbol(declaration, cancellationToken);
    }

    private static ClassDeclarationSyntax? FindClass(SyntaxNode root, string className)
    {
        // Throws AmbiguousTargetException when several classes in the file share the name; partial parts collapse to one.
        return NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.ValueText == className).ToList(), "Class", className);
    }

    private static bool IsOldClass(ITypeSymbol type, INamedTypeSymbol oldClass)
    {
        var original = type.OriginalDefinition;
        if (SymbolEqualityComparer.Default.Equals(original, oldClass.OriginalDefinition))
        {
            return true;
        }

        // The same source type seen through another project's compilation need not be the same symbol object: fall back to name, namespace and assembly.
        return original.TypeKind == oldClass.TypeKind
            && original.Name == oldClass.Name
            && original.ContainingNamespace?.ToDisplayString() == oldClass.ContainingNamespace?.ToDisplayString()
            && original.ContainingAssembly?.Name == oldClass.ContainingAssembly?.Name;
    }

    // Null when some reference is not a removable assignment; otherwise the assignment statements to delete (possibly none).
    private static async Task<List<ExpressionStatementSyntax>?> FindRemovableAssignmentsAsync(Solution solution, IFieldSymbol field, CancellationToken cancellationToken)
    {
        var assignments = new List<ExpressionStatementSyntax>();
        var referenced = await SymbolFinder.FindReferencesAsync(field, solution, cancellationToken);
        foreach (var location in referenced.SelectMany(r => r.Locations))
        {
            var statement = await TryGetRemovableAssignmentAsync(location, cancellationToken);
            if (statement is null)
            {
                return null;
            }

            if (!assignments.Contains(statement))
            {
                assignments.Add(statement);
            }
        }

        return assignments;
    }

    private static async Task<ExpressionStatementSyntax?> TryGetRemovableAssignmentAsync(ReferenceLocation location, CancellationToken cancellationToken)
    {
        if (!location.Location.IsInSource || location.IsImplicit || location.IsCandidateLocation)
        {
            return null;
        }

        var root = await location.Document.GetSyntaxRootAsync(cancellationToken);
        if (root is null || root.FindToken(location.Location.SourceSpan.Start).Parent is not IdentifierNameSyntax name)
        {
            return null;
        }

        ExpressionSyntax reference = name;
        if (name.Parent is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access && access.Name == name)
        {
            reference = access;
        }

        if (reference.Parent is not AssignmentExpressionSyntax assignment
            || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
            || assignment.Left != reference
            || assignment.Parent is not ExpressionStatementSyntax statement
            || statement.Parent is not BlockSyntax)
        {
            return null;
        }

        return assignment.Right is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or IdentifierNameSyntax or LiteralExpressionSyntax or DefaultExpressionSyntax or InvocationExpressionSyntax
            ? statement
            : null;
    }

    private static async Task<Solution> CleanUpForwardersAsync(Solution solution, IWorkspaceManager workspaceManager, FilePathWrapper oldClassFile, string className, IReadOnlyList<string>? memberNames, bool removeForwarders, List<ForwarderDisposition> dispositions, List<ForwarderMethod> removedForwarders, CancellationToken cancellationToken)
    {
        var oldDocument = DocumentLookup.RequireDocument(solution, oldClassFile);
        var root = await oldDocument.GetSyntaxRootAsync(cancellationToken);
        var model = await oldDocument.GetSemanticModelAsync(cancellationToken);
        var classDeclaration = root is null ? null : FindClass(root, className);
        if (classDeclaration is null || model is null)
        {
            return solution;
        }

        var read = ForwarderShapeReader.Read(model, classDeclaration, memberNames);
        var removals = new HashSet<SyntaxNode>();
        var obsoleteMessages = new Dictionary<SyntaxNode, string>();
        var targets = new List<SyntaxNode>();
        foreach (var forwarder in read.Forwarders)
        {
            var declaration = FindDeclaration(forwarder.Symbol, classDeclaration, cancellationToken);
            if (declaration is null)
            {
                continue;
            }

            // A forwarder is removable only when nothing outside its own declaration references it. Its own body (its delegation, a
            // recursive call) and its own doc comment are skipped; a reference from any other member of the old class, including
            // another forwarder, counts like any other. By shape a forwarder delegates to its target, never to a sibling forwarder.
            var callShaped = new List<bool>();
            await CollectRemainingReferencesAsync(solution, forwarder.Symbol, oldDocument.Id, declaration, callShaped, cancellationToken);
            var remaining = callShaped.Count;
            var targetType = forwarder.TargetType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

            ForwarderDispositionKind kind;
            if (remaining == 0 && removeForwarders)
            {
                kind = await IsContractMemberAsync(solution, forwarder.Symbol, cancellationToken)
                    ? ForwarderDispositionKind.KeptContractMember
                    : ForwarderDispositionKind.Removed;
            }
            else if (callShaped.Contains(true))
            {
                kind = ForwarderDispositionKind.KeptUnresolvedCallers;
            }
            else if (remaining > 0)
            {
                kind = ForwarderDispositionKind.KeptReferencesRemain;
            }
            else
            {
                kind = ForwarderDispositionKind.KeptRemovalNotRequested;
            }

            var obsoleteAdded = false;
            if (kind == ForwarderDispositionKind.Removed)
            {
                removals.Add(declaration);
                targets.Add(declaration);
                removedForwarders.Add(forwarder);
            }
            else if (!forwarder.HasObsolete && !forwarder.Symbol.IsOverride)
            {
                // [Obsolete] on an override of a member that is not obsolete is CS0809, so overrides are left unmarked.
                var qualifier = FindExposingPropertyName(model, declaration, forwarder, cancellationToken) ?? targetType;
                obsoleteMessages[declaration] = BuildUseMessage(qualifier, forwarder.Symbol.Name);
                targets.Add(declaration);
                obsoleteAdded = true;
            }

            dispositions.Add(new ForwarderDisposition(DescribeForwarder(model, classDeclaration, declaration, forwarder.Symbol), targetType, kind, remaining, obsoleteAdded));
        }

        // Last-to-first, so the targets still to edit sit before every edit already made; each step re-reads the document.
        var current = solution;
        foreach (var target in targets.OrderByDescending(n => n.SpanStart))
        {
            current = removals.Contains(target)
                ? await RemoveNodeAsync(current, oldDocument.Id, target, workspaceManager, cancellationToken)
                : await AddObsoleteAsync(current, oldDocument.Id, target, obsoleteMessages[target], workspaceManager, cancellationToken);
        }

        return current;
    }

    // Removes each receiver field of a removed forwarder that nothing references any more. Any reference keeps it, an assignment
    // included: unlike a D17 holder field, the assignment is the old class's own code.
    // TODO: a receiver field that only a constructor assigns (the injected case) stays; decide whether to drop it with its assignment.
    private static async Task<Solution> RemoveUnusedReceiverFieldsAsync(Solution solution, IWorkspaceManager workspaceManager, FilePathWrapper oldClassFile, string className, IReadOnlyList<ForwarderMethod> removedForwarders, List<RemovedHolderField> removedReceiverFields, CancellationToken cancellationToken)
    {
        var current = solution;
        foreach (var fieldName in removedForwarders.Select(f => f.ReceiverFieldName).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            // Each removal changes the document, so the declaration and symbol are read again per field.
            var document = DocumentLookup.RequireDocument(current, oldClassFile);
            var root = await document.GetSyntaxRootAsync(cancellationToken);
            var model = await document.GetSemanticModelAsync(cancellationToken);
            var classDeclaration = root is null ? null : FindClass(root, className);
            if (classDeclaration is null || model?.GetDeclaredSymbol(classDeclaration, cancellationToken) is not INamedTypeSymbol classSymbol)
            {
                continue;
            }

            // The field and its constructors may sit in another part of a partial class.
            var field = classSymbol.GetMembers(fieldName).OfType<IFieldSymbol>().FirstInOrderOrDefault();
            if (field is null
                || field.DeclaringSyntaxReferences.FirstInOrderOrDefault()?.GetSyntax(cancellationToken) is not VariableDeclaratorSyntax variable
                || variable.Parent?.Parent is not FieldDeclarationSyntax fieldDeclaration
                || current.GetDocumentId(variable.SyntaxTree) is not { } fieldDocumentId)
            {
                continue;
            }

            var assignments = new List<ConstructorAssignment>();
            var keep = false;
            var referenced = await SymbolFinder.FindReferencesAsync(field, current, cancellationToken);
            foreach (var location in referenced.SelectMany(r => r.Locations))
            {
                var assignment = field.DeclaredAccessibility == Accessibility.Private ? await TryGetConstructorAssignmentAsync(location, cancellationToken) : null;
                if (assignment is null)
                {
                    keep = true;
                    break;
                }

                assignments.Add(assignment);
            }

            // With constructor assignments, the declaration's own initializer is one more assigned value.
            if (keep || (assignments.Count > 0 && variable.Initializer is { } initializer && !IsDroppableInitializer(initializer.Value)))
            {
                continue;
            }

            var unusedParameters = assignments
                .SelectMany(a => UnreadParametersAfterRemoval(a, assignments, cancellationToken))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var removals = new Dictionary<DocumentId, List<SyntaxNode>>();
            // Removing the only declarator would leave an empty declaration, so the whole field declaration goes instead.
            AddRemoval(removals, fieldDocumentId, fieldDeclaration.Declaration.Variables.Count == 1 ? fieldDeclaration : variable);
            foreach (var assignment in assignments)
            {
                AddRemoval(removals, assignment.DocumentId, assignment.Node);
            }

            var fieldPath = new FilePathWrapper(current.GetDocument(fieldDocumentId)!.FilePath ?? document.Name, workspaceManager.GetSolutionRoot());
            foreach (var pair in removals)
            {
                foreach (var node in pair.Value.OrderByDescending(n => n.SpanStart))
                {
                    current = await RemoveNodeAsync(current, pair.Key, node, workspaceManager, cancellationToken);
                }
            }

            removedReceiverFields.Add(new RemovedHolderField(fieldPath, field.ContainingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), field.Name)
            {
                UnusedConstructorParameters = unusedParameters.Count > 0 ? unusedParameters : null,
            });
        }

        return current;
    }

    // True when something other than a call requires the method: it overrides, a derived class overrides it, or it implements an
    // interface member of its own class or (inherited) of a derived class. None of these shows up as a reference.
    private static async Task<bool> IsContractMemberAsync(Solution solution, IMethodSymbol method, CancellationToken cancellationToken)
    {
        if (method.IsOverride || method.ExplicitInterfaceImplementations.Length > 0)
        {
            return true;
        }

        if ((method.IsVirtual || method.IsAbstract) && (await SymbolFinder.FindOverridesAsync(method, solution, cancellationToken: cancellationToken)).Any())
        {
            return true;
        }

        var derived = await SymbolFinder.FindDerivedClassesAsync(method.ContainingType, solution, transitive: true, cancellationToken: cancellationToken);
        return derived.Prepend(method.ContainingType).Any(type => type.AllInterfaces
            .SelectMany(i => i.GetMembers(method.Name).OfType<IMethodSymbol>())
            .Any(member => SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(member), method)));
    }

    // The one place the "Use X.Y" message is built (D18). The qualifier is the old class's property that exposes the target, else the target type.
    private static string BuildUseMessage(string qualifier, string methodName)
    {
        return "Use " + qualifier + "." + methodName;
    }

    // The one non-private property of the old class through which callers reach the forwarded method: its type is the target
    // type, or an interface the target implements, with a method of the same name and parameter types. Null on none or several.
    private static string? FindExposingPropertyName(SemanticModel model, MethodDeclarationSyntax declaration, ForwarderMethod forwarder, CancellationToken cancellationToken)
    {
        var body = (SyntaxNode?)declaration.ExpressionBody ?? declaration.Body;
        var invocation = body?.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstInOrderOrDefault();

        // A static target method cannot be called through a property value.
        if (invocation is null || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol { IsStatic: false } invoked)
        {
            return null;
        }

        var names = forwarder.Symbol.ContainingType.GetMembers()
            .OfType<IPropertySymbol>()
            .Where(property => !property.IsIndexer
                && property.GetMethod is not null
                && property.DeclaredAccessibility != Accessibility.Private
                && (property.IsStatic || !forwarder.Symbol.IsStatic)
                && Exposes(property.Type, forwarder.TargetType, invoked))
            .Select(property => property.Name)
            .ToList();
        return names is [var onlyName] ? onlyName : null;
    }

    private static bool Exposes(ITypeSymbol propertyType, INamedTypeSymbol targetType, IMethodSymbol invoked)
    {
        var isTarget = SymbolEqualityComparer.Default.Equals(propertyType, targetType);
        if (!isTarget && !(propertyType.TypeKind == TypeKind.Interface && targetType.AllInterfaces.Contains(propertyType, SymbolEqualityComparer.Default)))
        {
            return false;
        }

        var wanted = ParameterShape(invoked);
        var types = propertyType.TypeKind == TypeKind.Interface
            ? propertyType.AllInterfaces.Prepend((INamedTypeSymbol)propertyType)
            : BaseChain(propertyType);
        return types.SelectMany(type => type.GetMembers(invoked.Name).OfType<IMethodSymbol>()).Any(method => ParameterShape(method) == wanted);
    }

    private static IEnumerable<ITypeSymbol> BaseChain(ITypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    // Type parameters compare by name, so a generic method is read from its definition.
    private static string ParameterShape(IMethodSymbol method)
    {
        var shaped = method.IsGenericMethod ? method.OriginalDefinition : method;
        return shaped.Arity + "(" + string.Join(",", shaped.Parameters.Select(p => p.RefKind + " " + p.Type.ToDisplayString())) + ")";
    }

    private static MethodDeclarationSyntax? FindDeclaration(IMethodSymbol symbol, ClassDeclarationSyntax classDeclaration, CancellationToken cancellationToken)
    {
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellationToken) is MethodDeclarationSyntax method
                && method.SyntaxTree == classDeclaration.SyntaxTree
                && classDeclaration.Members.Contains(method))
            {
                return method;
            }
        }

        return null;
    }

    // Same form as ForwarderShapeReader's refused-member text: the bare name, or Name(ParamType, ...) when the class overloads that name.
    private static string DescribeForwarder(SemanticModel model, ClassDeclarationSyntax classDeclaration, MethodDeclarationSyntax declaration, IMethodSymbol symbol)
    {
        var name = declaration.Identifier.ValueText;
        var overloaded = classDeclaration.Members.OfType<MethodDeclarationSyntax>().Count(d => d.Identifier.ValueText == name) > 1;
        if (!overloaded)
        {
            return name;
        }

        return name + "(" + string.Join(", ", symbol.Parameters.Select(p => p.Type.ToMinimalDisplayString(model, declaration.SpanStart))) + ")";
    }

    // One entry per remaining reference: true when call-shaped (invocation, method group, nameof), false for a doc-comment cref.
    private static async Task CollectRemainingReferencesAsync(Solution solution, IMethodSymbol symbol, DocumentId oldDocumentId, MethodDeclarationSyntax declaration, List<bool> callShaped, CancellationToken cancellationToken)
    {
        var referenced = await ForwarderReferenceFilter.FindLocationsAsync(solution, symbol, cancellationToken);
        foreach (var location in referenced)
        {
            if (location.Location.IsInSource && location.Document.Id == oldDocumentId && declaration.FullSpan.Contains(location.Location.SourceSpan))
            {
                continue;
            }

            callShaped.Add(!await IsCrefAsync(location, cancellationToken));
        }
    }

    private static async Task<bool> IsCrefAsync(ReferenceLocation location, CancellationToken cancellationToken)
    {
        if (!location.Location.IsInSource)
        {
            return false;
        }

        var root = await location.Document.GetSyntaxRootAsync(cancellationToken);
        var token = root?.FindToken(location.Location.SourceSpan.Start, findInsideTrivia: true);
        return token?.Parent?.AncestorsAndSelf().Any(n => n is CrefSyntax) == true;
    }

    private static async Task<Solution> RemoveNodeAsync(Solution solution, DocumentId documentId, SyntaxNode target, IWorkspaceManager workspaceManager, CancellationToken cancellationToken)
    {
        var document = solution.GetDocument(documentId);
        var root = document is null ? null : await document.GetSyntaxRootAsync(cancellationToken);
        var node = root is null ? null : Relocate(root, target);
        if (document is null || root is null || node is null)
        {
            return solution;
        }

        var original = await document.GetTextAsync(cancellationToken);
        // An expression-bodied constructor cannot lose its expression: it gets an empty block instead.
        if (node is ArrowExpressionClauseSyntax { Parent: ConstructorDeclarationSyntax constructor })
        {
            var body = TextSpan.FromBounds(node.SpanStart, constructor.SemicolonToken.Span.End);
            return solution.WithDocumentText(documentId, original.WithChanges(new TextChange(body, "{ }")));
        }

        var eol = await workspaceManager.ResolveEolAsync(document, cancellationToken);
        var text = await RoslynFormattingHelper.RemoveNodePreservingTriviaAsync(document, root, node, eol, cancellationToken: cancellationToken);
        return solution.WithDocumentText(documentId, SourceText.From(text, original.Encoding, original.ChecksumAlgorithm));
    }

    private static async Task<Solution> AddObsoleteAsync(Solution solution, DocumentId documentId, SyntaxNode target, string message, IWorkspaceManager workspaceManager, CancellationToken cancellationToken)
    {
        var document = solution.GetDocument(documentId);
        var root = document is null ? null : await document.GetSyntaxRootAsync(cancellationToken);
        var method = root is null ? null : Relocate(root, target) as MethodDeclarationSyntax;
        if (document is null || root is null || method is null)
        {
            return solution;
        }

        var eol = await workspaceManager.ResolveEolAsync(document, cancellationToken);
        var marked = MemberExtractionEngine.AddObsolete(method, message, eol);
        return solution.WithDocumentSyntaxRoot(documentId, root.ReplaceNode(method, marked));
    }

    // Finds the node of an earlier tree again after an edit (the edit may have shifted offsets, e.g. a line-ending normalization):
    // the equivalent node of the same kind nearest to the old position.
    private static SyntaxNode? Relocate(SyntaxNode root, SyntaxNode target)
    {
        SyntaxNode? best = null;
        var bestDistance = int.MaxValue;
        foreach (var candidate in root.DescendantNodes().Where(n => n.RawKind == target.RawKind && n.IsEquivalentTo(target)))
        {
            var distance = Math.Abs(candidate.SpanStart - target.SpanStart);
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        return best;
    }

    // One removable assignment of a receiver field: Node is the statement, or the arrow clause of an expression-bodied constructor.
    private sealed record ConstructorAssignment(DocumentId DocumentId, SyntaxNode Node, ConstructorDeclarationSyntax Constructor, ExpressionSyntax Value, SemanticModel Model);

    // Null unless the reference is the target of a simple assignment in a constructor body whose value is one of that constructor's parameters or a 'new' expression.
    private static async Task<ConstructorAssignment?> TryGetConstructorAssignmentAsync(ReferenceLocation location, CancellationToken cancellationToken)
    {
        if (!location.Location.IsInSource || location.IsImplicit || location.IsCandidateLocation)
        {
            return null;
        }

        var root = await location.Document.GetSyntaxRootAsync(cancellationToken);
        var model = await location.Document.GetSemanticModelAsync(cancellationToken);
        if (root is null || model is null || root.FindToken(location.Location.SourceSpan.Start).Parent is not IdentifierNameSyntax name)
        {
            return null;
        }

        ExpressionSyntax reference = name;
        if (name.Parent is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access && access.Name == name)
        {
            reference = access;
        }

        if (reference.Parent is not AssignmentExpressionSyntax assignment
            || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
            || assignment.Left != reference)
        {
            return null;
        }

        SyntaxNode node;
        ConstructorDeclarationSyntax? constructor;
        if (assignment.Parent is ArrowExpressionClauseSyntax { Parent: ConstructorDeclarationSyntax arrowOwner } arrow)
        {
            node = arrow;
            constructor = arrowOwner;
        }
        else if (assignment.Parent is ExpressionStatementSyntax { Parent: BlockSyntax } statement)
        {
            node = statement;
            // An assignment inside a lambda or local function of a constructor is not the constructor's own.
            constructor = statement.Ancestors().FirstInOrderOrDefault(a => a is BaseMethodDeclarationSyntax or AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or AccessorDeclarationSyntax) as ConstructorDeclarationSyntax;
        }
        else
        {
            return null;
        }

        if (constructor is null)
        {
            return null;
        }

        var value = assignment.Right;
        // A variable declared inside the value (out var, a pattern) may be read after the assignment.
        var isNew = value is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax
            && !value.DescendantNodes().OfType<SingleVariableDesignationSyntax>().Any();
        var isParameter = value is IdentifierNameSyntax
            && model.GetSymbolInfo(value, cancellationToken).Symbol is IParameterSymbol parameter
            && SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, model.GetDeclaredSymbol(constructor, cancellationToken));
        return isNew || isParameter ? new ConstructorAssignment(location.Document.Id, node, constructor, value, model) : null;
    }

    // A declaration initializer that can go with the field: 'new', or null/default/a literal.
    private static bool IsDroppableInitializer(ExpressionSyntax value)
    {
        var bare = value is PostfixUnaryExpressionSyntax suppressed && suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression) ? suppressed.Operand : value;
        return bare is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or LiteralExpressionSyntax || bare.IsKind(SyntaxKind.DefaultExpression);
    }

    // "Ctor(types): name" for each constructor parameter read by this assignment's value that nothing outside the removed assignments reads.
    private static IEnumerable<string> UnreadParametersAfterRemoval(ConstructorAssignment assignment, IReadOnlyList<ConstructorAssignment> removed, CancellationToken cancellationToken)
    {
        if (assignment.Model.GetDeclaredSymbol(assignment.Constructor, cancellationToken) is not IMethodSymbol constructor)
        {
            yield break;
        }

        foreach (var parameter in constructor.Parameters)
        {
            bool Reads(SyntaxNode node) => node is IdentifierNameSyntax name
                && name.Identifier.ValueText == parameter.Name
                && SymbolEqualityComparer.Default.Equals(assignment.Model.GetSymbolInfo(name, cancellationToken).Symbol, parameter);

            if (!assignment.Value.DescendantNodesAndSelf().Any(Reads))
            {
                continue;
            }

            var readElsewhere = assignment.Constructor.DescendantNodes()
                .Any(n => !removed.Any(r => r.Node.SyntaxTree == n.SyntaxTree && r.Node.Span.Contains(n.Span)) && Reads(n));
            if (!readElsewhere)
            {
                var types = string.Join(", ", constructor.Parameters.Select(p => p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
                yield return $"{constructor.ContainingType.Name}({types}): {parameter.Name}";
            }
        }
    }
}
