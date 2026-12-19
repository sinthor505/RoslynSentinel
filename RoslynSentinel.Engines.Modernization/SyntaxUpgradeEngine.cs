using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Modernization;

public class SyntaxUpgradeEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SentinelConfiguration _config;

    public SyntaxUpgradeEngine(IWorkspaceManager workspaceManager, SentinelConfiguration config)
    {
        _workspaceManager = workspaceManager;
        _config = config;
    }

    public async Task<DocumentEditResult> UpgradeToModernGuardsAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        var rewriter = new ModernGuardRewriter();
        var newRoot = rewriter.Visit(root);

        // Return no-op message when no guard clause patterns were found to upgrade
        if (!rewriter.ChangesMade)
        {
            throw new NotFoundException("No if-throw guard clause patterns found to upgrade in this file.", MissingTargetKinds.Document, filePath);
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = (await (await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)).GetTextAsync(cancellationToken)).ToString()
        };
    }

    public async Task<DocumentEditResult> AddBracesAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        var rewriter = new BracesRewriter();
        var newRoot = rewriter.Visit(root);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = (await (await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)).GetTextAsync(cancellationToken)).ToString()
        };
    }

    public async Task<DocumentEditResult> UpgradePatternMatchingAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        var rewriter = new PatternMatchingRewriter();
        var newRoot = rewriter.Visit(root);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = (await (await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)).GetTextAsync(cancellationToken)).ToString()
        };
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> UseNameofExpressionAsync(FilePathWrapper filePath, string contextSnippet, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var text = await document.GetTextAsync(cancellationToken);
        var snippetMatch = SnippetLookup.ResolveOrThrow(text, contextSnippet, lineBefore, lineAfter);

        var node = root?.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(snippetMatch.Start, snippetMatch.Length))
            .DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>().FirstInOrderOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression));

        if (node != null)
        {
            var nameofExpr = SyntaxFactory.ParseExpression($"nameof({node.Token.ValueText})").WithTriviaFrom(node);
            return new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                FilePath = filePath,
                UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, node, nameofExpr, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
            };
        }
        throw new TargetIneligibleException("No string literal found at the matched context snippet.");
    }

    public async Task<DocumentEditResult> ConvertSwitchToExpressionAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);

        var method = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList() ?? [], "Method", methodName);
        if (method == null)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath);
        }

        var switchStmt = method.DescendantNodes().OfType<SwitchStatementSyntax>().FirstInOrderOrDefault();
        if (switchStmt == null)
        {
            throw new NotFoundException(
                $"No switch statement is declared in method '{methodName}' of '{filePath}', so there is nothing to convert.",
                MissingTargetKinds.SwitchStatement, methodName)
            {
                Facts = [new ReadTargetHint((string)filePath, methodName, (method.Parent as TypeDeclarationSyntax)?.Identifier.Text)]
            };
        }

        var arms = switchStmt.Sections.Select(s =>
        {
            var label = s.Labels.FirstInOrderOrDefault();
            var pattern = label is CaseSwitchLabelSyntax c ? SyntaxFactory.ConstantPattern(c.Value) : (PatternSyntax)SyntaxFactory.DiscardPattern();
            var result = s.Statements.OfType<ReturnStatementSyntax>().FirstInOrderOrDefault()?.Expression ?? SyntaxFactory.ParseExpression("default");
            return SyntaxFactory.SwitchExpressionArm(pattern, result);
        });

        var switchExpr = SyntaxFactory.SwitchExpression(switchStmt.Expression, SyntaxFactory.SeparatedList(arms));
        var newReturn = SyntaxFactory.ReturnStatement(switchExpr);

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, switchStmt, newReturn, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> ConvertSwitchExpressionToStatementAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        throw new OperationNotImplementedException("Conversion not implemented.");
    }

    public async Task<DocumentEditResult> CleanupImplicitSpansAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (semanticModel == null)
        {
            throw new InvalidArgumentException("Semantic model not found for '" + filePath + "'.");
        }

        var newRoot = RemoveRedundantAsSpanCalls(semanticModel, root, cancellationToken);
        if (newRoot == root)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.NoCandidatesFound,
                FilePath = filePath,
                Message = "No removable argument-less AsSpan() call was found: a call is kept when the bare receiver would not compile there or would bind differently.",
                UpdatedText = root.ToFullString()
            };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = (await (await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)).GetTextAsync(cancellationToken)).ToString()
        };
    }

    /// <summary>
    /// Removes argument-less AsSpan() calls only where the bare receiver converts implicitly to the same span type and everything
    /// around it binds as before. Each removal is checked on a speculative compilation that holds the removals accepted so far, so
    /// calls that are only removable one at a time (both branches of a conditional) are judged against the real result.
    /// </summary>
    private static SyntaxNode RemoveRedundantAsSpanCalls(SemanticModel semanticModel, SyntaxNode root, CancellationToken cancellationToken)
    {
        // Only the argument-less form is redundant; AsSpan(start, length) is a slice.
        var candidates = root.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(i => i is { ArgumentList.Arguments.Count: 0, Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "AsSpan" } })
            .ToList();
        if (candidates.Count == 0)
        {
            return root;
        }

        var originalTree = semanticModel.SyntaxTree;
        var tree = originalTree.WithRootAndOptions(root.TrackNodes(candidates), originalTree.Options);
        var compilation = semanticModel.Compilation.ReplaceSyntaxTree(originalTree, tree);
        var removedAny = false;
        foreach (var candidate in candidates)
        {
            var current = tree.GetRoot(cancellationToken);
            var call = current.GetCurrentNode(candidate);
            if (call?.Expression is not MemberAccessExpressionSyntax memberAccess)
            {
                continue;
            }

            var model = compilation.GetSemanticModel(tree);
            // A user-defined AsSpan() need not agree with the type's implicit conversion, so only the framework's is redundant.
            if (model.GetSymbolInfo(call, cancellationToken).Symbol is not IMethodSymbol { ContainingType.Name: "MemoryExtensions" } method
                || method.ContainingNamespace.ToDisplayString() != "System")
            {
                continue;
            }

            var spanType = model.GetTypeInfo(call, cancellationToken).ConvertedType?.ToDisplayString();
            var marker = new SyntaxAnnotation();
            var newRoot = current.ReplaceNode(call, memberAccess.Expression.WithTriviaFrom(call).WithAdditionalAnnotations(Formatter.Annotation, marker));
            var newTree = tree.WithRootAndOptions(newRoot, tree.Options);
            var newCompilation = compilation.ReplaceSyntaxTree(tree, newTree);
            var newModel = newCompilation.GetSemanticModel(newTree);
            if (newTree.GetRoot(cancellationToken).GetAnnotatedNodes(marker).ExactlyOneOrDefault() is not ExpressionSyntax receiver
                || newModel.GetTypeInfo(receiver, cancellationToken).ConvertedType?.ToDisplayString() != spanType
                || !EnclosingBindings(model, call, cancellationToken).SequenceEqual(EnclosingBindings(newModel, receiver, cancellationToken))
                || AddsCompilerError(model, newModel, cancellationToken))
            {
                continue;
            }

            tree = newTree;
            compilation = newCompilation;
            removedAny = true;
        }

        return removedAny ? tree.GetRoot(cancellationToken) : root;
    }

    /// <summary>The symbols that the nodes around an expression bind to, up to its member declaration.</summary>
    private static IEnumerable<string?> EnclosingBindings(SemanticModel model, SyntaxNode node, CancellationToken cancellationToken) =>
        node.Ancestors()
            .TakeWhile(a => a is not MemberDeclarationSyntax)
            .Select(a => model.GetSymbolInfo(a, cancellationToken).Symbol?.ToDisplayString());

    private static bool AddsCompilerError(SemanticModel before, SemanticModel after, CancellationToken cancellationToken)
    {
        var existing = before.GetDiagnostics(cancellationToken: cancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .GroupBy(d => d.Id)
            .ToDictionary(g => g.Key, g => g.Count());
        return after.GetDiagnostics(cancellationToken: cancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .GroupBy(d => d.Id)
            .Any(g => g.Count() > existing.GetValueOrDefault(g.Key));
    }

    public async Task<DocumentEditResult> UseFieldBackedPropertiesAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        // Find private backing-field + property pairs per class and collapse them to auto-properties.
        // A "pair" is: a private field `_foo` of type T  +  a property `Foo` of type T whose
        // get/set accessors read/write only that field (expression-body style).
        var classNodes = root.DescendantNodes().OfType<ClassDeclarationSyntax>().ToList();
        var replaceMap = new Dictionary<SyntaxNode, SyntaxNode>();

        foreach (var classNode in classNodes)
        {
            // Index backing fields: fieldName -> FieldDeclarationSyntax
            var backingFields = classNode.Members
                .OfType<FieldDeclarationSyntax>()
                .Where(f => f.Modifiers.Any(SyntaxKind.PrivateKeyword) &&
                            !f.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                            !f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword))
                .SelectMany(f => f.Declaration.Variables.Select(v => (Name: v.Identifier.Text, Field: f, Var: v)))
                .ToDictionary(x => x.Name, x => x);

            var fieldsToRemove = new HashSet<FieldDeclarationSyntax>();
            var propReplacements = new Dictionary<PropertyDeclarationSyntax, PropertyDeclarationSyntax>();

            foreach (var prop in classNode.Members.OfType<PropertyDeclarationSyntax>())
            {
                if (prop.AccessorList == null)
                {
                    continue;
                }

                var accessors = prop.AccessorList.Accessors;

                // Expect exactly get + set (or get + init), both expression-bodied, no custom body
                var getAcc = accessors.FirstInOrderOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration));
                var setAcc = accessors.FirstInOrderOrDefault(a => a.IsKind(SyntaxKind.SetAccessorDeclaration) || a.IsKind(SyntaxKind.InitAccessorDeclaration));

                if (getAcc == null || getAcc.ExpressionBody == null)
                {
                    continue;
                }

                if (accessors.Count == 2 && setAcc == null)
                {
                    continue;
                }

                if (accessors.Count > 2)
                {
                    continue;
                }

                // get accessor must return the backing field: => _fieldName
                var getExpr = getAcc.ExpressionBody!.Expression.ToString().Trim();

                // Expect camelCase version of property name with leading underscore
                var expectedFieldName = "_" + char.ToLowerInvariant(prop.Identifier.Text[0]) + prop.Identifier.Text.Substring(1);
                if (getExpr != expectedFieldName)
                {
                    continue;
                }

                if (!backingFields.TryGetValue(expectedFieldName, out var fieldInfo))
                {
                    continue;
                }

                // set/init accessor must assign: => _fieldName = value
                if (setAcc != null)
                {
                    if (setAcc.ExpressionBody == null)
                    {
                        continue;
                    }

                    var setExpr = setAcc.ExpressionBody.Expression.ToString().Trim();
                    if (setExpr != $"{expectedFieldName} = value")
                    {
                        continue;
                    }
                }

                // Field type must match property type
                var fieldType = fieldInfo.Field.Declaration.Type.ToString().Trim();
                var propType = prop.Type.ToString().Trim();
                if (fieldType != propType)
                {
                    continue;
                }

                // Build auto-property: `public T Foo { get; set; }` (or `get; init;`)
                var initOrSet = setAcc?.IsKind(SyntaxKind.InitAccessorDeclaration) == true
                    ? SyntaxKind.InitAccessorDeclaration
                    : SyntaxKind.SetAccessorDeclaration;

                var newGetAcc = SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
                    .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));

                var autoAccessors = setAcc != null
                    ? new[]
                    {
                        newGetAcc,
                        SyntaxFactory.AccessorDeclaration(initOrSet)
                            .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken))
                    }
                    : new[] { newGetAcc };

                // Transfer initializer from backing field to auto-property if present
                var fieldInitializer = fieldInfo.Var.Initializer;

                var autoProp = prop
                    .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.List(autoAccessors)))
                    .WithInitializer(fieldInitializer)
                    .WithSemicolonToken(fieldInitializer != null
                        ? SyntaxFactory.Token(SyntaxKind.SemicolonToken)
                        : SyntaxFactory.Token(SyntaxKind.None));

                propReplacements[prop] = autoProp;
                fieldsToRemove.Add(fieldInfo.Field);
            }

            if (propReplacements.Count == 0)
            {
                continue;
            }

            // Rebuild the class without the removed backing fields, with updated auto-properties
            var newMembers = classNode.Members
                .Where(m => !(m is FieldDeclarationSyntax f && fieldsToRemove.Contains(f)))
                // Only the rewritten property is annotated, so the format pass leaves the rest of the class alone.
                .Select(m => m is PropertyDeclarationSyntax p && propReplacements.TryGetValue(p, out var r) ? r.WithAdditionalAnnotations(Formatter.Annotation) : m)
                .ToList();

            replaceMap[classNode] = classNode.WithMembers(SyntaxFactory.List(newMembers));
        }

        if (replaceMap.Count == 0)
        {
            throw new NotFoundException("No backing-field and property pairs found to collapse in this file.", MissingTargetKinds.Document, filePath);
        }

        var newRoot = root.ReplaceNodes(replaceMap.Keys, (orig, _) => replaceMap[orig]);
        var formattedDoc = await RoslynSentinel.Engines.Core.Support.RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString()
        };
    }

    private static bool IsAutoProperty(PropertyDeclarationSyntax prop) =>
        prop.AccessorList != null &&
        prop.AccessorList.Accessors.All(a => a.Body == null && a.ExpressionBody == null);

    public async Task<DocumentEditResult> UpgradeToPrimaryConstructorAsync(FilePathWrapper filePath, string className, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == className).ToList(), "Class", className);
        if (classNode == null)
        {
            throw MemberRefactoringNotFound.Class(className, root, filePath);
        }

        // Find the constructor that consists entirely of field assignments
        var ctors = classNode.Members.OfType<ConstructorDeclarationSyntax>().ToList();
        var ctor = ctors.FirstInOrderOrDefault(c => c.Body != null && c.Body.Statements.Count > 0 &&
            c.Body.Statements.All(s => s is ExpressionStatementSyntax es && es.Expression is AssignmentExpressionSyntax));

        if (ctor == null)
        {
            throw new TargetIneligibleException("Cannot convert: no eligible constructor (must have only assignment statements).");
        }

        if (ctor.Body!.Statements.Any(s =>
        {
            if (s is not ExpressionStatementSyntax es)
            {
                return true;
            }

            if (es.Expression is not AssignmentExpressionSyntax asgn)
            {
                return true;
            }
            // Right side must be a simple identifier (parameter name)
            return asgn.Right is not IdentifierNameSyntax;
        }))
        {
            throw new TargetIneligibleException("Cannot convert: constructor has non-assignment logic.");
        }

        // Build mapping: paramName -> fieldName (as in the class)
        var paramToField = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var stmt in ctor.Body.Statements)
        {
            if (stmt is not ExpressionStatementSyntax es)
            {
                continue;
            }

            if (es.Expression is not AssignmentExpressionSyntax asgn)
            {
                continue;
            }

            var paramName = (asgn.Right as IdentifierNameSyntax)?.Identifier.Text;
            if (paramName == null)
            {
                continue;
            }

            string fieldName;
            if (asgn.Left is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == "this")
            {
                fieldName = ma.Name.Identifier.Text;
            }
            else if (asgn.Left is IdentifierNameSyntax fid)
            {
                fieldName = fid.Identifier.Text;
            }
            else
            {
                continue;
            }

            // Check this param exists in the ctor
            if (ctor.ParameterList.Parameters.Any(p => p.Identifier.Text == paramName))
            {
                paramToField[paramName] = fieldName;
            }
        }

        if (paramToField.Count == 0)
        {
            throw new TargetIneligibleException("Cannot convert: could not map constructor parameters to fields.");
        }

        // Verify fields exist as private readonly in the class
        var fieldToParam = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (param, field) in paramToField)
        {
            var fieldDecl = classNode.Members.OfType<FieldDeclarationSyntax>()
                .ExactlyOneOrDefault(f =>
                    f.Declaration.Variables.Any(v => v.Identifier.Text == field) &&
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)));
            if (fieldDecl == null)
            {
                continue;
            }

            fieldToParam[field] = param;
        }

        if (fieldToParam.Count == 0)
        {
            throw new TargetIneligibleException("Cannot convert: no matching private readonly fields found.");
        }

        // Verify each mapped field is assigned exactly once (in this ctor only)
        // and is not assigned in static initializers
        foreach (var field in fieldToParam.Keys)
        {
            var assignmentCount = classNode.DescendantNodes()
                .OfType<AssignmentExpressionSyntax>()
                .Count(a =>
                {
                    var lhsName = a.Left is IdentifierNameSyntax id ? id.Identifier.Text :
                                  a.Left is MemberAccessExpressionSyntax ma2 && ma2.Expression.ToString() == "this" ? ma2.Name.Identifier.Text : null;
                    return lhsName == field;
                });
            if (assignmentCount > 1)
            {
                throw new TargetIneligibleException($"Cannot convert: field '{field}' is assigned multiple times.");
            }
        }

        // Build the new primary constructor parameter list
        // Start from existing ctor params, keeping only those that are mapped
        var newParams = ctor.ParameterList.Parameters
            .Where(p => paramToField.ContainsKey(p.Identifier.Text))
            .ToList();

        // Also keep params not mapped to fields
        var unmappedParams = ctor.ParameterList.Parameters
            .Where(p => !paramToField.ContainsKey(p.Identifier.Text))
            .ToList();
        newParams.AddRange(unmappedParams);

        var paramListSyntax = SyntaxFactory.ParameterList(
            SyntaxFactory.SeparatedList(newParams.Select(p => p.WithoutTrivia())));

        // Rewrite field usages: _field -> param, field -> param  (within the class body except the ctor and field decls)
        // Build a rewriter that substitutes fieldNames with parameter names
        var rewriteMap = fieldToParam; // field -> param

        // Remove the constructor and the field declarations
        var fieldsToRemove = new HashSet<string>(fieldToParam.Keys);
        var membersToRemove = new List<MemberDeclarationSyntax>();
        membersToRemove.Add(ctor);
        foreach (var fieldDecl in classNode.Members.OfType<FieldDeclarationSyntax>())
        {
            if (fieldDecl.Declaration.Variables.All(v => fieldsToRemove.Contains(v.Identifier.Text)))
            {
                membersToRemove.Add(fieldDecl);
            }
        }

        var newMembers = classNode.Members.Where(m => !membersToRemove.Contains(m)).ToList();

        // Rewrite identifiers: field references -> param names
        var newClassNode = classNode.WithMembers(SyntaxFactory.List(newMembers))
            .WithIdentifier(classNode.Identifier.WithTrailingTrivia())
            .WithParameterList(paramListSyntax.WithCloseParenToken(paramListSyntax.CloseParenToken.WithTrailingTrivia(classNode.Identifier.TrailingTrivia)));

        // Rewrite all IdentifierNameSyntax references of the field names to param names
        var rewriter = new FieldToParamRewriter(rewriteMap);
        newClassNode = (ClassDeclarationSyntax)rewriter.Visit(newClassNode);

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Class converted to primary constructor.",
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, classNode, newClassNode, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> UpgradeToFileScopedNamespaceAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        if (root.DescendantNodes().OfType<FileScopedNamespaceDeclarationSyntax>().Any())
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = "// Already uses file-scoped namespace declaration.",
                UpdatedText = root.ToFullString()
            };
        }

        var nsDecl = root.DescendantNodes().OfType<NamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        if (nsDecl == null)
        {
            throw new NotFoundException("No block-form namespace declaration found in this file.", MissingTargetKinds.Namespace);
        }

        // Preserve all members, usings, and extern aliases from the block namespace
        var fileScopedNs = SyntaxFactory.FileScopedNamespaceDeclaration(nsDecl.Name)
            .WithExterns(nsDecl.Externs)
            .WithUsings(nsDecl.Usings)
            .WithMembers(nsDecl.Members)
            .WithLeadingTrivia(nsDecl.GetLeadingTrivia())
            .WithTrailingTrivia(SyntaxFactory.TriviaList(SyntaxFactory.ElasticCarriageReturnLineFeed));

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Converted to file-scoped namespace.",
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, nsDecl, fileScopedNs, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> UseExceptionExpressionsAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Syntax root not found for '" + filePath + "'.");
        }

        var method = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == methodName).ToList(), "Method", methodName);
        if (method == null)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath);
        }

        var throwStmts = method.DescendantNodes().OfType<ThrowStatementSyntax>()
            .Where(t => t.Expression != null)
            .ToList();

        var replacements = new Dictionary<SyntaxNode, SyntaxNode>();

        foreach (var throwStmt in throwStmts)
        {
            if (throwStmt.Expression is not ObjectCreationExpressionSyntax objCreate)
            {
                continue;
            }

            var typeName = objCreate.Type.ToString();
            var args = objCreate.ArgumentList?.Arguments ?? default;

            if (typeName == "ArgumentNullException" && args is [var nullFirstArg, ..])
            {
                // throw new ArgumentNullException(nameof(x)) -> ArgumentNullException.ThrowIfNull(x);
                var nameofArg = nullFirstArg.Expression;
                string? paramName = null;
                if (nameofArg is InvocationExpressionSyntax nameofInv &&
                    nameofInv.Expression is IdentifierNameSyntax nameofId &&
                    nameofId.Identifier.Text == "nameof")
                {
                    paramName = nameofInv.ArgumentList.Arguments.FirstInOrderOrDefault()?.Expression.ToString();
                }

                if (paramName != null)
                {
                    var replacement = SyntaxFactory.ExpressionStatement(
                        SyntaxFactory.InvocationExpression(
                            SyntaxFactory.MemberAccessExpression(
                                SyntaxKind.SimpleMemberAccessExpression,
                                SyntaxFactory.IdentifierName("ArgumentNullException"),
                                SyntaxFactory.IdentifierName("ThrowIfNull")),
                            SyntaxFactory.ArgumentList(
                                SyntaxFactory.SingletonSeparatedList(
                                    SyntaxFactory.Argument(SyntaxFactory.IdentifierName(paramName))))))
                        .WithLeadingTrivia(throwStmt.GetLeadingTrivia())
                        .WithTrailingTrivia(throwStmt.GetTrailingTrivia());
                    replacements[throwStmt] = replacement;
                }
            }
            else if (typeName == "ArgumentOutOfRangeException" && args is [var rangeFirstArg, ..])
            {
                var nameofArg = rangeFirstArg.Expression;
                string? paramName = null;
                if (nameofArg is InvocationExpressionSyntax nameofInv &&
                    nameofInv.Expression is IdentifierNameSyntax nameofId &&
                    nameofId.Identifier.Text == "nameof")
                {
                    paramName = nameofInv.ArgumentList.Arguments.FirstInOrderOrDefault()?.Expression.ToString();
                }

                if (paramName != null)
                {
                    var replacement = SyntaxFactory.ExpressionStatement(
                        SyntaxFactory.InvocationExpression(
                            SyntaxFactory.MemberAccessExpression(
                                SyntaxKind.SimpleMemberAccessExpression,
                                SyntaxFactory.IdentifierName("ArgumentOutOfRangeException"),
                                SyntaxFactory.IdentifierName("ThrowIfNegative")),
                            SyntaxFactory.ArgumentList(
                                SyntaxFactory.SingletonSeparatedList(
                                    SyntaxFactory.Argument(SyntaxFactory.IdentifierName(paramName))))))
                        .WithLeadingTrivia(throwStmt.GetLeadingTrivia())
                        .WithTrailingTrivia(throwStmt.GetTrailingTrivia());
                    replacements[throwStmt] = replacement;
                }
            }
        }

        if (replacements.Count == 0)
        {
            throw new NotFoundException("No replacements found.", MissingTargetKinds.Document, filePath);
        }

        var newRoot = root.ReplaceNodes(replacements.Keys, (orig, _) => replacements[orig]);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Replacements applied.",
            UpdatedText = newRoot.ToFullString()
        };
    }

    private class FieldToParamRewriter : CSharpSyntaxRewriter
    {
        private readonly Dictionary<string, string> _map;
        public FieldToParamRewriter(Dictionary<string, string> map)
        {
            _map = map;
        }

        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
        {
            var name = node.Identifier.Text;
            if (_map.TryGetValue(name, out var replacement))
            {
                return node.WithIdentifier(SyntaxFactory.Identifier(replacement).WithTriviaFrom(node.Identifier));
            }

            return base.VisitIdentifierName(node);
        }
    }

    private class BracesRewriter : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitIfStatement(IfStatementSyntax node)
        {
            var newNode = base.VisitIfStatement(node) as IfStatementSyntax;
            if (newNode == null)
            {
                return node;
            }

            if (newNode.Statement is not BlockSyntax)
            {
                newNode = newNode.WithStatement(SyntaxFactory.Block(newNode.Statement).WithAdditionalAnnotations(Formatter.Annotation));
            }

            if (newNode.Else != null && newNode.Else.Statement is not BlockSyntax && newNode.Else.Statement is not IfStatementSyntax)
            {
                newNode = newNode.WithElse(newNode.Else.WithStatement(SyntaxFactory.Block(newNode.Else.Statement).WithAdditionalAnnotations(Formatter.Annotation)));
            }

            return newNode;
        }
    }

    private class ModernGuardRewriter : CSharpSyntaxRewriter
    {
        public bool ChangesMade
        {
            get; private set;
        }

        public override SyntaxNode? VisitIfStatement(IfStatementSyntax node)
        {
            var throwStmt = node.Statement is ThrowStatementSyntax t ? t :
                            node.Statement is BlockSyntax b && b.Statements.Count == 1 && b.Statements[0] is ThrowStatementSyntax t2 ? t2 : null;

            if (throwStmt != null && throwStmt.Expression is ObjectCreationExpressionSyntax oce)
            {
                var type = oce.Type.ToString();
                var args = oce.ArgumentList?.Arguments;
                var varName = args?.FirstOrDefault()?.Expression.ToString().Replace("nameof(", "").Replace(")", "") ?? "";

                if (type == "ArgumentNullException" && node.Condition is BinaryExpressionSyntax be && be.IsKind(SyntaxKind.EqualsExpression) && be.Right.IsKind(SyntaxKind.NullLiteralExpression))
                {
                    ChangesMade = true;
                    return SyntaxFactory.ExpressionStatement(SyntaxFactory.InvocationExpression(
                        SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName("ArgumentNullException"), SyntaxFactory.IdentifierName("ThrowIfNull")),
                        SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(SyntaxFactory.IdentifierName(varName)))))).WithTriviaFrom(node).WithAdditionalAnnotations(Formatter.Annotation);
                }

                if (type == "ArgumentOutOfRangeException" && node.Condition is BinaryExpressionSyntax be2)
                {
                    string? helper = be2.Kind() switch
                    {
                        SyntaxKind.LessThanExpression when be2.Right.ToString() == "0" => "ThrowIfNegative",
                        SyntaxKind.LessThanOrEqualExpression when be2.Right.ToString() == "0" => "ThrowIfNegativeOrZero",
                        SyntaxKind.EqualsExpression when be2.Right.ToString() == "0" => "ThrowIfZero",
                        SyntaxKind.GreaterThanExpression => "ThrowIfGreaterThan",
                        SyntaxKind.GreaterThanOrEqualExpression => "ThrowIfGreaterThanOrEqual",
                        SyntaxKind.LessThanExpression => "ThrowIfLessThan",
                        SyntaxKind.LessThanOrEqualExpression => "ThrowIfLessThanOrEqual",
                        _ => null
                    };

                    if (helper != null)
                    {
                        ChangesMade = true;
                        var argName = be2.Left.ToString();
                        var argsList = new List<ArgumentSyntax> { SyntaxFactory.Argument(SyntaxFactory.IdentifierName(argName)) };
                        if (helper.Contains("Greater") || helper.Contains("Less"))
                        {
                            argsList.Add(SyntaxFactory.Argument(be2.Right));
                        }

                        return SyntaxFactory.ExpressionStatement(SyntaxFactory.InvocationExpression(
                            SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName("ArgumentOutOfRangeException"), SyntaxFactory.IdentifierName(helper)),
                            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(argsList)))).WithTriviaFrom(node).WithAdditionalAnnotations(Formatter.Annotation);
                    }
                }

                if (type == "ArgumentException" && node.Condition is InvocationExpressionSyntax ies && ies.Expression.ToString().Contains("IsNullOrEmpty"))
                {
                    ChangesMade = true;
                    var argName = ies.ArgumentList.Arguments.FirstOrDefault()?.Expression.ToString() ?? varName;
                    return SyntaxFactory.ExpressionStatement(SyntaxFactory.InvocationExpression(
                        SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName("ArgumentException"), SyntaxFactory.IdentifierName("ThrowIfNullOrEmpty")),
                        SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(SyntaxFactory.IdentifierName(argName)))))).WithTriviaFrom(node).WithAdditionalAnnotations(Formatter.Annotation);
                }
            }
            return base.VisitIfStatement(node);
        }
    }

    private class PatternMatchingRewriter : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitIfStatement(IfStatementSyntax node)
        {
            if (node.Condition is BinaryExpressionSyntax be && be.IsKind(SyntaxKind.IsExpression))
            {
                var block = node.Statement as BlockSyntax;
                if (block != null && block.Statements.Count > 0)
                {
                    var first = block.Statements[0] as LocalDeclarationStatementSyntax;
                    if (first != null && first.Declaration.Variables.Count == 1)
                    {
                        var variable = first.Declaration.Variables[0];
                        if (variable.Initializer?.Value is CastExpressionSyntax cast && cast.Type.ToString() == be.Right.ToString() && cast.Expression.ToString() == be.Left.ToString())
                        {
                            var newCondition = SyntaxFactory.IsPatternExpression(be.Left, SyntaxFactory.DeclarationPattern((TypeSyntax)be.Right, SyntaxFactory.SingleVariableDesignation(variable.Identifier)));
                            var newBlock = block.WithStatements(block.Statements.RemoveAt(0));
                            return node.WithCondition(newCondition).WithStatement(newBlock).WithAdditionalAnnotations(Formatter.Annotation);
                        }
                    }
                }
            }
            return base.VisitIfStatement(node);
        }
    }
}
