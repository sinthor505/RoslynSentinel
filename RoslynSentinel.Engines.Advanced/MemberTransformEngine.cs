using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Advanced;

/// <summary>Whole-type and member-shape transforms: member sorting and method-to-property conversion.</summary>
public class MemberTransformEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public MemberTransformEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public async Task<DocumentEditResult> SortMembersAsync(FilePathWrapper filePath, string containerName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        // Deviation from the factory doc: the only tool that reaches this (ApplyClassCodeTransform sort_members) names the parameter className, so the retry hint says className, not this method's containerName.
        var container = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireDeclared<TypeDeclarationSyntax>(root, containerName, c => c.Identifier.Text, "type", "className", filePath, RoslynSentinel.Common.NotFound.MissingTargetKinds.Type);

        static int CategoryOf(MemberDeclarationSyntax m) => m switch
        {
            FieldDeclarationSyntax => 0,
            ConstructorDeclarationSyntax => 1,
            DestructorDeclarationSyntax => 2,
            PropertyDeclarationSyntax => 3,
            IndexerDeclarationSyntax => 4,
            EventDeclarationSyntax or EventFieldDeclarationSyntax => 5,
            MethodDeclarationSyntax => 6,
            OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax => 7,
            ClassDeclarationSyntax or RecordDeclarationSyntax or StructDeclarationSyntax or InterfaceDeclarationSyntax or EnumDeclarationSyntax => 8,
            _ => 9
        };
        static bool IsStatic(MemberDeclarationSyntax m) => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword));
        var sorted = container.Members.OrderBy(CategoryOf).ThenBy(m => IsStatic(m) ? 0 : 1).ThenBy(m => SyntaxTargetResolver.GetMemberName(m) ?? "").ToList();
        if (sorted.SequenceEqual(container.Members))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                UpdatedText = (await document.GetTextAsync(cancellationToken)).ToString(),
                Message = "Members are already sorted - nothing to change."
            };
        }

        var newContainer = container.WithMembers(SyntaxFactory.List(sorted));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, container, newContainer, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    /// <summary>
    /// Converts a parameterless method to a get-only expression-bodied property and rewrites every M() in the
    /// solution (and cref="M()") to M. Writes nothing: <see cref="DocumentEditResult.Changes"/> holds the new text of
    /// every affected file. Anything that cannot be rewritten correctly is refused as TargetIneligible.
    /// Several methods of that name in the file are refused as Ambiguous, with their candidates, unless
    /// <paramref name="contextSnippet"/> (plus lineBefore/lineAfter) selects one.
    /// </summary>
    public async Task<DocumentEditResult> ConvertMethodToPropertyAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        MethodDeclarationSyntax? methodNode = null;
        if (root != null)
        {
            var sourceText = await document.GetTextAsync(cancellationToken);
            var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
                .Where(c => c.Node is MethodDeclarationSyntax)
                .ToList();
            methodNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
                (all, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(all, matches, failureMode), filePath: filePath.ToString())?.Node as MethodDeclarationSyntax;
        }

        if (methodNode == null)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        if (methodNode.ParameterList.Parameters.Any())
        {
            // A line range, not the name: the method may be one of several overloads.
            var methodLines = methodNode.GetLocation().GetLineSpan();
            throw new TargetIneligibleException("Could not convert method to property: methods with parameters cannot become properties; remove them first or keep it a method.")
            {
                Facts = [new ReadTargetHint(filePath.ToString(), StartLine: methodLines.StartLinePosition.Line + 1, EndLine: methodLines.EndLinePosition.Line + 1)],
            };
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (semanticModel?.GetDeclaredSymbol(methodNode, cancellationToken) is not IMethodSymbol symbol)
        {
            throw CannotConvertToProperty($"'{methodName}' has no method symbol.");
        }

        RequirePropertyShape(methodNode, symbol);
        await RequireNoDependentDeclarationsAsync(symbol, solution, cancellationToken);

        // Same single-pass shape as SignatureEditEngine.RemoveMethodParameterAsync: all edits of a file are collected
        // against one root and applied by one ReplaceNodes, so no edit shifts another's span.
        FilePathWrapper declPath = document.FilePath ?? filePath;
        var rootByPath = new Dictionary<FilePathWrapper, SyntaxNode> { [declPath] = root! };
        var documentByPath = new Dictionary<FilePathWrapper, Document> { [declPath] = document };
        var editNodesByPath = new Dictionary<FilePathWrapper, HashSet<SyntaxNode>> { [declPath] = [methodNode] };
        var callSites = 0;

        var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        foreach (var location in references.SelectMany(r => r.Locations))
        {
            var refDoc = location.Document;
            var line = location.Location.GetLineSpan().StartLinePosition.Line + 1;
            var site = $"{refDoc.FilePath}:{line}";
            if (location.IsImplicit)
            {
                throw CannotConvertToProperty($"'{methodName}' is called implicitly (a pattern-based use such as foreach or await) at {site}.");
            }

            if (refDoc is SourceGeneratedDocument || refDoc.FilePath == null)
            {
                throw CannotConvertToProperty($"'{methodName}' is used in generated code ({refDoc.Name}), which cannot be edited.");
            }

            FilePathWrapper refPath = refDoc.FilePath;
            if (!rootByPath.TryGetValue(refPath, out var refRoot))
            {
                refRoot = await refDoc.GetSyntaxRootAsync(cancellationToken) ?? throw CannotConvertToProperty($"no syntax tree for {refDoc.FilePath}.");
                rootByPath[refPath] = refRoot;
                documentByPath[refPath] = refDoc;
                editNodesByPath[refPath] = [];
            }

            var node = refRoot.FindNode(location.Location.SourceSpan, findInsideTrivia: true, getInnermostNodeForTie: true);
            if (node is not SimpleNameSyntax name)
            {
                throw CannotConvertToProperty($"the use at {site} is not a simple name and cannot be rewritten.");
            }

            if (name.IsPartOfStructuredTrivia())
            {
                if (name.FirstAncestorOrSelf<NameMemberCrefSyntax>() is { Parameters: not null } cref)
                {
                    editNodesByPath[refPath].Add(cref);
                }

                continue;
            }

            if (name.Ancestors().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" }))
            {
                continue;
            }

            ExpressionSyntax callee = name.Parent switch
            {
                MemberAccessExpressionSyntax access when access.Name == name => access,
                MemberBindingExpressionSyntax binding when binding.Name == name => binding,
                _ => name
            };
            if (callee.Parent is not InvocationExpressionSyntax invocation || invocation.Expression != callee || invocation.ArgumentList.Arguments.Count != 0)
            {
                throw CannotConvertToProperty($"'{methodName}' is used as a method group (delegate conversion) at {site}; a property cannot be used that way.");
            }

            var model = await documentByPath[refPath].GetSemanticModelAsync(cancellationToken);
            if (IsResultDiscarded(invocation, model!, cancellationToken))
            {
                throw CannotConvertToProperty($"the result of '{methodName}()' is discarded at {site}; a property access cannot stand as a statement. Options: assign or use the result there, or keep it a method.");
            }

            if (editNodesByPath[refPath].Add(invocation))
            {
                callSites++;
            }
        }

        var result = new DocumentChangeSet();
        foreach (var (path, nodes) in editNodesByPath)
        {
            if (nodes.Count == 0)
            {
                continue;
            }

            var fileDocument = documentByPath[path];
            var newRoot = rootByPath[path].ReplaceNodes(nodes, (original, rewritten) => rewritten switch
            {
                MethodDeclarationSyntax m => ToExpressionProperty(m),
                InvocationExpressionSyntax i => i.Expression.WithLeadingTrivia(i.GetLeadingTrivia()).WithTrailingTrivia(i.GetTrailingTrivia()),
                NameMemberCrefSyntax c => c.WithParameters(null),
                _ => rewritten
            });
            var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(fileDocument, newRoot, await _workspaceManager.ResolveEolAsync(fileDocument, cancellationToken), cancellationToken);
            result[path.Equals(declPath) ? filePath : path] = (await formatted.GetTextAsync(cancellationToken)).ToString();
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = result[filePath],
            Changes = result,
            Message = $"Converted '{methodName}' to a property; {callSites} call site(s) rewritten, {result.Count} file(s) changed. Nothing is written yet."
        };
    }

    private static TargetIneligibleException CannotConvertToProperty(string fact) => new($"Could not convert method to property: {fact}");

    // Declaration-only checks: what the method itself must look like to become an expression-bodied property.
    private static void RequirePropertyShape(MethodDeclarationSyntax method, IMethodSymbol symbol)
    {
        var name = symbol.Name;
        if (symbol.IsGenericMethod)
        {
            throw CannotConvertToProperty($"'{name}' has type parameters.");
        }

        if (symbol.ReturnsVoid)
        {
            throw CannotConvertToProperty($"'{name}' returns void.");
        }

        if (symbol.IsAsync)
        {
            throw CannotConvertToProperty($"'{name}' is async; a property accessor cannot be async.");
        }

        if (symbol.IsVirtual || symbol.IsOverride || symbol.IsAbstract || symbol.ContainingType.TypeKind == TypeKind.Interface || method.ExplicitInterfaceSpecifier != null)
        {
            throw CannotConvertToProperty($"'{name}' is virtual, abstract, an override or an interface member; related declarations would no longer match.");
        }

        if (method.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword) || m.IsKind(SyntaxKind.ExternKeyword)))
        {
            throw CannotConvertToProperty($"'{name}' is partial or extern.");
        }

        if (method.AttributeLists.Any(a => a.Target != null) || symbol.GetAttributes().Any(a => !AllowsProperty(a.AttributeClass)))
        {
            throw CannotConvertToProperty($"'{name}' has an attribute that is not valid on a property.");
        }

        if (method.ExpressionBody != null)
        {
            return;
        }

        if (method.Body?.Statements is not [ReturnStatementSyntax { Expression: { } returned }])
        {
            throw CannotConvertToProperty("the method body must be a single return statement or an expression body.");
        }

        if (method.Body.DescendantTrivia().Any(t => (t.IsDirective || t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia)) && !returned.Span.Contains(t.Span)))
        {
            throw CannotConvertToProperty($"the body of '{name}' has comments or directives outside the returned expression, which would be lost. Options: move them above the method first.");
        }
    }

    private static bool AllowsProperty(INamedTypeSymbol? attributeClass)
    {
        for (var type = attributeClass; type != null; type = type.BaseType)
        {
            var usage = type.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "System.AttributeUsageAttribute");
            if (usage?.ConstructorArguments is [{ Value: int validOn }])
            {
                return ((AttributeTargets)validOn & AttributeTargets.Property) != 0;
            }
        }

        return true;
    }

    // Other declarations that would break or change meaning: overloads, same-named inherited or derived members, and
    // interface members this method implements (also on behalf of a derived class).
    private static async Task RequireNoDependentDeclarationsAsync(IMethodSymbol symbol, Solution solution, CancellationToken cancellationToken)
    {
        var name = symbol.Name;
        var containingType = symbol.ContainingType;
        if (containingType.GetMembers(name).Length > 1)
        {
            throw CannotConvertToProperty($"'{containingType.Name}' declares more than one member named '{name}' (overloads).");
        }

        for (var baseType = containingType.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            if (baseType.GetMembers(name).Length > 0)
            {
                throw CannotConvertToProperty($"base type '{baseType.Name}' also declares a member named '{name}'.");
            }
        }

        var types = new List<INamedTypeSymbol> { containingType };
        if (containingType.TypeKind == TypeKind.Class)
        {
            var derived = (await SymbolFinder.FindDerivedClassesAsync(containingType, solution, cancellationToken: cancellationToken)).ToList();
            var clash = derived.AnyOneOrDefault(t => t.GetMembers(name).Length > 0);
            if (clash != null)
            {
                throw CannotConvertToProperty($"derived type '{clash.Name}' declares a member named '{name}'.");
            }

            types.AddRange(derived);
        }

        var methodId = symbol.OriginalDefinition.GetDocumentationCommentId();
        foreach (var type in types)
        {
            var implemented = type.AllInterfaces.SelectMany(i => i.GetMembers(name))
                .AnyOneOrDefault(m => type.FindImplementationForInterfaceMember(m)?.OriginalDefinition.GetDocumentationCommentId() == methodId);
            if (implemented != null)
            {
                throw CannotConvertToProperty($"'{name}' implements '{implemented.ContainingType.Name}.{name}'.");
            }
        }
    }

    // A property access is not a valid statement, so M() whose value nobody reads cannot become M.
    private static bool IsResultDiscarded(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        SyntaxNode current = invocation;
        while (current.Parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == current)
        {
            current = conditional;
        }

        static bool IsVoidLike(ISymbol? symbol) => symbol is IMethodSymbol method
            && (method.ReturnsVoid || (method.IsAsync && method.ReturnType is INamedTypeSymbol { Arity: 0, Name: "Task" or "ValueTask" }));

        return current.Parent switch
        {
            ExpressionStatementSyntax => true,
            ForStatementSyntax loop => loop.Incrementors.Any(e => e == current) || loop.Initializers.Any(e => e == current),
            LambdaExpressionSyntax lambda => IsVoidLike(model.GetSymbolInfo(lambda, cancellationToken).Symbol),
            ArrowExpressionClauseSyntax arrow => IsVoidLike(model.GetDeclaredSymbol(arrow.Parent!, cancellationToken)),
            _ => false
        };
    }

    private static PropertyDeclarationSyntax ToExpressionProperty(MethodDeclarationSyntax method)
    {
        var arrow = method.ExpressionBody
            ?? SyntaxFactory.ArrowExpressionClause(((ReturnStatementSyntax)method.Body!.Statements[0]).Expression!.WithoutTrivia());
        return SyntaxFactory.PropertyDeclaration(method.AttributeLists, method.Modifiers, method.ReturnType, null, method.Identifier, null, arrow, null, SyntaxFactory.Token(SyntaxKind.SemicolonToken))
            .WithLeadingTrivia(method.GetLeadingTrivia())
            .WithTrailingTrivia(method.GetTrailingTrivia())
            .WithAdditionalAnnotations(Formatter.Annotation);
    }
}
