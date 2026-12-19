using RoslynSentinel.Common.WorkspaceManagement;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Advanced;

public class ParameterObjectEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ParameterObjectEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    // Public (not internal) because Engines.Advanced has no InternalsVisibleTo for the test project. It exists so a
    // test can reach the otherwise unreachable null-root branch of IntroduceParameterObjectAsync.
    public static SyntaxNode RequireSyntaxRoot(SyntaxNode? root, string filePath)
    {
        if (root == null)
        {
            throw new InvalidArgumentException($"Could not parse '{filePath}' into a syntax tree, so the parameter object cannot be introduced. " + ToolCallHint.Next("GetDiagnostics", "to check the file is valid C#, then retry.", ("filePath", filePath)));
        }

        return root;
    }

    // True when the record's namespace is not visible from the implementer without a using directive: different
    // namespaces, and the implementer is not nested inside the record's namespace.
    private static bool NamespaceNeedsUsing(INamespaceSymbol implementerNamespace, INamespaceSymbol recordNamespace)
    {
        var implementerName = implementerNamespace.ToDisplayString();
        var recordName = recordNamespace.ToDisplayString();
        return implementerName != recordName && !implementerName.StartsWith(recordName + ".", StringComparison.Ordinal);
    }

    /// <summary>
    /// Rewrites one method declaration (the target or an implementer of it) to take the parameter object: the parameter list
    /// becomes <c>(RecordName request, kept parameters...)</c>, references to the grouped parameters become <c>request.Property</c>,
    /// and a "TODO: Update call sites" comment is added. Parameters are addressed by position, so an implementer that renamed them
    /// maps onto the same record properties.
    /// </summary>
    private static MethodDeclarationSyntax RewriteMethodForParameterObject(MethodDeclarationSyntax method, IReadOnlyList<int> groupedIndices, IReadOnlyList<int> keptIndices, IReadOnlyList<string> propertyNames, string recordName, SyntaxTrivia todoNewLine, SemanticModel? semanticModel = null)
    {
        var parameters = method.ParameterList.Parameters;
        var requestParam = SyntaxFactory.Parameter(SyntaxFactory.Identifier("request")).WithType(SyntaxFactory.ParseTypeName(recordName + " "));
        var newParams = new List<ParameterSyntax>
        {
            requestParam
        };
        newParams.AddRange(keptIndices.Select(i => parameters[i]));
        var newParamList = method.ParameterList.WithParameters(SyntaxFactory.SeparatedList(newParams));
        // Param->property rewrite map: this declaration's own parameter name -> request.<record property>
        var rewriteMap = new Dictionary<string, string>();
        for (var k = 0; k < groupedIndices.Count; k++)
        {
            rewriteMap[parameters[groupedIndices[k]].Identifier.Text] = $"request.{propertyNames[k]}";
        }

        // The method's own symbol (null without a model) decides which identifiers bind to its grouped parameters.
        var methodSymbol = semanticModel?.GetDeclaredSymbol(method);
        var rewriter = new ParamToPropertyRewriter(rewriteMap, semanticModel, methodSymbol, groupedIndices, propertyNames);
        var newMethodNode = method.WithParameterList(newParamList);
        var todoLine = SyntaxFactory.Comment($"// TODO: Update call sites to use {recordName}");
        if (method.Body != null)
        {
            var block = (BlockSyntax)rewriter.Visit(method.Body)!;
            // The TODO rides as leading trivia of the first statement (or of the closing brace when the body is
            // empty): replacing a statement or token would discard the comment trivia.
            if (block.Statements.Count > 0)
            {
                var firstStmt = block.Statements[0];
                var stmtLead = firstStmt.GetLeadingTrivia();
                var todoLead = new List<SyntaxTrivia>();
                if (stmtLead.Count > 0 && stmtLead.Last().IsKind(SyntaxKind.WhitespaceTrivia))
                {
                    todoLead.Add(stmtLead.Last());
                }
                todoLead.Add(todoLine);
                todoLead.Add(todoNewLine);
                var newFirst = firstStmt.WithLeadingTrivia(SyntaxFactory.TriviaList(todoLead).AddRange(stmtLead));
                block = block.WithStatements(block.Statements.Replace(firstStmt, newFirst));
            }
            else
            {
                var closeLead = block.CloseBraceToken.LeadingTrivia;
                var closeIndent = closeLead.Count > 0 && closeLead.Last().IsKind(SyntaxKind.WhitespaceTrivia) ? closeLead.Last().ToString() : string.Empty;
                var closeTodoLead = SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(closeIndent + "    "), todoLine, todoNewLine);
                block = block.WithCloseBraceToken(block.CloseBraceToken.WithLeadingTrivia(closeTodoLead.AddRange(closeLead)));
            }
            newMethodNode = newMethodNode.WithBody(block);
        }
        else if (method.ExpressionBody != null)
        {
            // An expression body has no statement to carry the comment, so the TODO is its own line directly above the
            // declaration (leading trivia of its first token), inserted just before the declaration line's indentation:
            // doc comments and attributes stay above it, and the method's own text keeps its place.
            newMethodNode = newMethodNode.WithExpressionBody((ArrowExpressionClauseSyntax)rewriter.Visit(method.ExpressionBody)!);
            var lead = newMethodNode.GetLeadingTrivia();
            if (lead.Count > 0 && lead.Last().IsKind(SyntaxKind.WhitespaceTrivia))
            {
                var indent = lead.Last();
                newMethodNode = newMethodNode.WithLeadingTrivia(lead.RemoveAt(lead.Count - 1).AddRange(new[] { indent, todoLine, todoNewLine, indent }));
            }
            else
            {
                newMethodNode = newMethodNode.WithLeadingTrivia(lead.AddRange(new[] { todoLine, todoNewLine }));
            }
        }

        return newMethodNode;
    }

    // The document this call named, loaded: solution, document, its syntax root and the document's line-ending trivia.
    private sealed record ParameterObjectDocument(Solution Solution, Document Document, SyntaxNode Root, SyntaxTrivia NewLine);

    // The method this call resolved to, with its symbol and model (both null when the document has no semantic model).
    private sealed record ParameterObjectMethod(MethodDeclarationSyntax Node, IMethodSymbol? Symbol, SemanticModel? SemanticModel);

    private async Task<ParameterObjectDocument> LoadDocumentAsync(FilePathWrapper filePath, CancellationToken cancellationToken)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var newLine = SyntaxFactory.EndOfLine(await _workspaceManager.ResolveEolAsync(document, cancellationToken));
        var root = RequireSyntaxRoot(await document.GetSyntaxRootAsync(cancellationToken), filePath.ToString());
        return new ParameterObjectDocument(solution, document, root, newLine);
    }

    // A method and the interface member it implements are one logical family: collapse each family to its first
    // candidate before deciding whether the name is ambiguous.
    // A class method implementing a constructed interface (I<int>.Run) and the open interface member (I<T>.Run) are one
    // family, so both keys must be the open definition; otherwise the same family gets two keys and is never collapsed.
    private static ISymbol? MethodFamilyKey(IMethodSymbol? symbol)
    {
        if (symbol is null)
        {
            return null;
        }

        if (symbol.ContainingType.TypeKind == TypeKind.Interface)
        {
            return symbol.OriginalDefinition;
        }

        return ImplicitInterfaceMembers(symbol).AnyOneOrDefault()?.OriginalDefinition ?? symbol;
    }

    // Interface members this (non-explicit) method implements by name and signature.
    private static IEnumerable<IMethodSymbol> ImplicitInterfaceMembers(IMethodSymbol symbol) =>
        symbol.ContainingType.AllInterfaces
            .SelectMany(i => i.GetMembers(symbol.Name).OfType<IMethodSymbol>())
            .Where(member => SymbolEqualityComparer.Default.Equals(symbol.ContainingType.FindImplementationForInterfaceMember(member), symbol));

    // Every interface member a class/struct method implements, explicitly or implicitly (open generic definitions).
    private static List<IMethodSymbol> ImplementedInterfaceMembers(IMethodSymbol symbol) =>
        symbol.ExplicitInterfaceImplementations.Concat(ImplicitInterfaceMembers(symbol))
            .Select(member => member.OriginalDefinition)
            .Distinct<IMethodSymbol>(SymbolEqualityComparer.Default)
            .ToList();

    private static async Task<ParameterObjectMethod> ResolveMethodAsync(Document document, SyntaxNode root, FilePathWrapper filePath, string methodName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken)
    {
        var sourceText = await document.GetTextAsync(cancellationToken);
        // Overloads share the name: never take the first one silently. The OrderBy keeps the non-interface
        // declaration first, so an interface + implementation pair still resolves to the implementation.
        var methodMatches = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).OrderBy(m => m.Parent is InterfaceDeclarationSyntax ? 1 : 0).ToList();
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        var familySeen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var representatives = new List<MethodDeclarationSyntax>();
        foreach (var candidate in methodMatches)
        {
            // Without a semantic model the families cannot be told apart, so every declaration stays a candidate.
            var familyKey = semanticModel is null ? null : MethodFamilyKey(semanticModel.GetDeclaredSymbol(candidate, cancellationToken));
            if (familyKey is null || familySeen.Add(familyKey))
            {
                representatives.Add(candidate);
            }
        }
        // One family: keep the class-first ordering, so a bare name resolves to the implementation.
        MethodDeclarationSyntax? methodNode = representatives.Count == 1 ? methodMatches[0] : null;
        if (representatives.Count == 1 && methodMatches.Count > 1 && !string.IsNullOrWhiteSpace(contextSnippet))
        {
            // The family spans an interface and its implementations in this file: a snippet inside one declaration
            // picks that one (inside the interface method it selects the interface-target path, which updates every
            // implementer). A snippet that resolves nowhere, or inside no declaration of the family, is an error.
            MethodDeclarationSyntax? snippetTarget = null;
            if (RoslynSentinel.Engines.Core.SnippetMatching.SnippetLookup.TryResolve(sourceText, contextSnippet, lineBefore, lineAfter, out var familySnippetMatch, out _))
            {
                snippetTarget = methodMatches.ExactlyOneOrDefault(m => m.FullSpan.Contains(familySnippetMatch.Start));
            }

            methodNode = snippetTarget ?? throw new NotFoundException($"contextSnippet is not inside any method named '{methodName}'.", MissingTargetKinds.Method, methodName);
        }
        if (representatives.Count > 1)
        {
            if (string.IsNullOrWhiteSpace(contextSnippet) && string.IsNullOrWhiteSpace(lineBefore) && string.IsNullOrWhiteSpace(lineAfter))
            {
                methodNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(representatives, "Method", methodName,
                    retryCall: firstLine => ToolCallHint.Call("IntroduceParameterObject", ("filePath", filePath.ToString()), ("methodName", methodName), ("contextSnippet", firstLine)));
            }
            else
            {
                var snippetMatch = RoslynSentinel.Engines.Core.SnippetMatching.SnippetLookup.ResolveOrThrow(sourceText, contextSnippet ?? string.Empty, lineBefore, lineAfter);
                var containing = representatives.Where(m => m.FullSpan.Contains(snippetMatch.Start)).ToList();
                if (containing.Count == 0)
                {
                    throw new NotFoundException($"contextSnippet is not inside any method named '{methodName}'.", MissingTargetKinds.Method, methodName);
                }

                methodNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(containing, "Method", methodName);
            }
        }
        if (methodNode == null)
        {
            throw DeclarationNotFound.NotFound("Method not found.", "method", nameof(methodName), methodName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), filePath.ToString(), MissingTargetKinds.Method, methodName);
        }

        // Check if method implements an interface
        IMethodSymbol? methodSymbol = null;
        if (semanticModel != null)
        {
            methodSymbol = semanticModel.GetDeclaredSymbol(methodNode, cancellationToken);
        }

        return new ParameterObjectMethod(methodNode, methodSymbol, semanticModel);
    }

    // Which parameters (by position in the method this call named) go into the record and which stay.
    private sealed record ParameterObjectGrouping(int ParameterCount, List<int> GroupedIndices, List<int> KeptIndices);

    // An interface member the target method implements, with its declaration and the document that holds it.
    private sealed record ParameterObjectEditableMember(IMethodSymbol Member, MethodDeclarationSyntax Declaration, Document Document);

    // The declaration that owns the signature (and the record), its document and, for an interface contract, its symbol.
    private sealed record ParameterObjectContract(IMethodSymbol? Symbol, MethodDeclarationSyntax Target, Document TargetDocument);

    private static ParameterObjectGrouping GroupParameters(MethodDeclarationSyntax methodNode, string methodName, string[]? parameterNames)
    {
        var allParams = methodNode.ParameterList.Parameters.ToList();
        // Separate CancellationToken params from the rest
        var ctParams = allParams.Where(p => p.Type?.ToString().Contains("CancellationToken") == true).ToList();
        var candidateParams = allParams.Where(p => !ctParams.Contains(p)).ToList();
        // Determine which params to group
        List<ParameterSyntax> groupedParams;
        if (parameterNames != null && parameterNames.Length > 0)
        {
            var nameSet = new HashSet<string>(parameterNames, StringComparer.Ordinal);
            // A CancellationToken parameter stays excluded from grouping and is not an unmatched name.
            var unmatchedNames = nameSet.Where(n => !allParams.Any(p => p.Identifier.Text == n)).ToList();
            if (unmatchedNames.Count > 0)
            {
                throw new NotFoundException(
                    $"parameterNames entries matching no parameter of '{methodName}': {string.Join(", ", unmatchedNames.Select(n => $"'{n}'"))}. Parameters: {string.Join(", ", candidateParams.Select(p => $"'{p.Identifier.Text}'"))}.",
                    MissingTargetKinds.Parameter, string.Join(", ", unmatchedNames));
            }

            groupedParams = candidateParams.Where(p => nameSet.Contains(p.Identifier.Text)).ToList();
        }
        else
        {
            groupedParams = candidateParams;
        }

        if (groupedParams.Count == 0)
        {
            throw new TargetIneligibleException("No parameters to group.");
        }

        // The parameters are addressed by POSITION (in the method this call named) so every declaration of the contract, which
        // may rename them, is rewritten the same way: new list = (RecordName request, the non-grouped parameters in order,
        // then the CancellationToken parameters).
        var groupedIndices = groupedParams.Select(p => allParams.IndexOf(p)).ToList();
        var keptIndices = candidateParams.Where(p => !groupedParams.Contains(p)).Concat(ctParams).Select(p => allParams.IndexOf(p)).ToList();
        return new ParameterObjectGrouping(allParams.Count, groupedIndices, keptIndices);
    }

    private static string Describe(IEnumerable<IMethodSymbol> members) => string.Join(", ", members.Select(m => $"{m.ContainingType.ToDisplayString()}.{m.Name}"));

    private static async Task<ParameterObjectContract> ResolveContractAsync(Solution solution, Document document, ParameterObjectMethod method, string methodName, int parameterCount, CancellationToken cancellationToken)
    {
        var methodNode = method.Node;
        var methodSymbol = method.Symbol;
        // The declaration that owns the signature (and, below, the record): the method itself, or - when it implements an
        // interface member - that member, so a class-targeted call is handled as if the interface had been targeted.
        var target = methodNode;
        var targetDocument = document;
        var contractSymbol = methodNode.Parent is InterfaceDeclarationSyntax && methodSymbol?.ExplicitInterfaceImplementations.Length == 0 ? methodSymbol : null;
        if (contractSymbol is null && methodSymbol is not null && methodSymbol.ContainingType.TypeKind != TypeKind.Interface)
        {
            var implemented = ImplementedInterfaceMembers(methodSymbol);
            if (implemented.Count > 0)
            {
                var editable = new List<ParameterObjectEditableMember>();
                var external = new List<IMethodSymbol>();
                foreach (var member in implemented)
                {
                    var found = false;
                    foreach (var reference in member.DeclaringSyntaxReferences)
                    {
                        if (solution.GetDocument(reference.SyntaxTree) is { } declaringDocument
                            && await reference.GetSyntaxAsync(cancellationToken) is MethodDeclarationSyntax declaringSyntax)
                        {
                            editable.Add(new ParameterObjectEditableMember(member, declaringSyntax, declaringDocument));
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                    {
                        external.Add(member);
                    }
                }

                if (external.Count > 0)
                {
                    // Refused before anything is edited: rewriting the implementation would break a contract the tool cannot change.
                    // hint-ok: prose next step naming a different target; there are no arguments to build a call from
                    throw new TargetIneligibleException($"'{methodName}' implements {Describe(external)}, which has no editable declaration in the solution (metadata or a package reference), so its signature cannot be changed and rewriting the method would break that contract. Nothing was changed. Next: call IntroduceParameterObject on a method that is not tied to an external interface member.");
                }

                if (editable.Count > 1)
                {
                    // TODO: introduce a parameter object across several interfaces implemented by one method (each interface and its other implementers would need the same record)
                    // hint-ok: prose next step naming a different target; there are no arguments to build a call from
                    throw new TargetIneligibleException($"'{methodName}' implements members of more than one interface ({Describe(editable.Select(e => e.Member))}); the parameter object would have to change all of them at once, which is not supported. Nothing was changed. Next: call IntroduceParameterObject on one interface method (it updates that interface and its implementers) after decoupling the others, or change the signatures by hand.");
                }

                // Exactly one editable entry here: more than one threw above, and this branch implements at least one.
                if (editable[0].Declaration.ParameterList.Parameters.Count != parameterCount)
                {
                    throw new TargetIneligibleException($"'{methodName}' implements {Describe([editable[0].Member])}, but that declaration has a different parameter count, so the parameters cannot be mapped by position. Nothing was changed.");
                }

                var only = editable[0];
                contractSymbol = only.Member;
                target = only.Declaration;
                targetDocument = only.Document;
            }
        }

        return new ParameterObjectContract(contractSymbol, target, targetDocument);
    }

    private static bool UsesTypeParameter(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol => true,
        IArrayTypeSymbol array => UsesTypeParameter(array.ElementType),
        IPointerTypeSymbol pointer => UsesTypeParameter(pointer.PointedAtType),
        INamedTypeSymbol named => named.TypeArguments.Any(UsesTypeParameter),
        _ => false,
    };

    private static void RefuseGenericContractParameters(MethodDeclarationSyntax target, SemanticModel? targetSemanticModel, IReadOnlyList<int> groupedIndices, CancellationToken cancellationToken)
    {
        // The record takes its property names and types from the declaration that owns the signature (the interface member in
        // a cascade), because the record lives beside it and those types must resolve there.
        // A generic interface member (I<T>.Run(T x)) would yield a record whose property types mention the interface's type
        // parameter, which the record does not declare. Refuse before anything is built or edited.
        var targetSymbol = targetSemanticModel?.GetDeclaredSymbol(target, cancellationToken);
        if (targetSymbol is not null)
        {
            foreach (var i in groupedIndices)
            {
                var parameter = targetSymbol.Parameters[i];
                if (UsesTypeParameter(parameter.Type))
                {
                    throw new TargetIneligibleException($"Cannot group parameter '{parameter.Name}' (type '{parameter.Type.ToDisplayString()}'): its type uses a type parameter of '{targetSymbol.ContainingType.ToDisplayString()}', which the generated record would not declare. Nothing was changed. Next: pass parameterNames that exclude it, or make the type concrete first.");
                }
            }
        }
    }

    // The generated record declaration and the property names of its parameters (capitalized, in grouped order).
    private sealed record ParameterObjectRecord(RecordDeclarationSyntax Declaration, List<string> PropertyNames);

    // A method declaration that takes the record too, with its document and the namespace of its containing type.
    private sealed record ParameterObjectImplementer(MethodDeclarationSyntax Declaration, Document Document, INamespaceSymbol Namespace);

    // The implementers found for the contract, the types without editable source, and the warning for the caller (null when none).
    private sealed record ParameterObjectImplementers(List<ParameterObjectImplementer> Implementers, List<string> WithoutSource, string? Warning);

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s.Substring(1);

    private static ParameterObjectRecord BuildRecord(MethodDeclarationSyntax target, IReadOnlyList<int> groupedIndices, string recordName)
    {
        var targetParams = target.ParameterList.Parameters;
        // Build record properties: capitalize first letter
        var recordParams = groupedIndices.Select(i => SyntaxFactory.Parameter(SyntaxFactory.Identifier(Capitalize(targetParams[i].Identifier.Text))).WithType(targetParams[i].Type!));
        var recordDecl = SyntaxFactory.RecordDeclaration(SyntaxFactory.Token(SyntaxKind.RecordKeyword), SyntaxFactory.Identifier(recordName)).WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword))).WithParameterList(SyntaxFactory.ParameterList(SyntaxFactory.SeparatedList(recordParams))).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
        var propertyNames = groupedIndices.Select(i => Capitalize(targetParams[i].Identifier.Text)).ToList();
        return new ParameterObjectRecord(recordDecl, propertyNames);
    }

    private static async Task<ParameterObjectImplementers> DiscoverImplementersAsync(Solution solution, Document document, IMethodSymbol? contractSymbol, MethodDeclarationSyntax target, ParameterObjectMethod method, int parameterCount, CancellationToken cancellationToken)
    {
        var methodNode = method.Node;
        string? warning = null;

        // Interface contract (targeted directly, or reached from an implementing method): every implementer takes the record
        // too (call sites stay manual).
        var implementers = new List<ParameterObjectImplementer>();
        var withoutSource = new List<string>();
        if (contractSymbol is not null)
        {
            foreach (var implementation in (await SymbolFinder.FindImplementationsAsync(contractSymbol, solution, null, cancellationToken)).OfType<IMethodSymbol>())
            {
                var resolved = false;
                foreach (var reference in implementation.DeclaringSyntaxReferences)
                {
                    if (solution.GetDocument(reference.SyntaxTree) is { } implementerDocument
                        && await reference.GetSyntaxAsync(cancellationToken) is MethodDeclarationSyntax implementerDeclaration
                        && implementerDeclaration.ParameterList.Parameters.Count == parameterCount)
                    {
                        implementers.Add(new ParameterObjectImplementer(implementerDeclaration, implementerDocument, implementation.ContainingType.ContainingNamespace));
                        resolved = true;
                    }
                }

                if (!resolved)
                {
                    withoutSource.Add(implementation.ContainingType.ToDisplayString());
                }
            }

            // The method this call named always takes the record, even if the symbol search did not return it.
            if (!ReferenceEquals(target, methodNode) && !implementers.Any(i => i.Document.Id == document.Id && i.Declaration.Span == methodNode.Span))
            {
                implementers.Add(new ParameterObjectImplementer(methodNode, document, method.Symbol!.ContainingType.ContainingNamespace));
            }

            if (withoutSource.Count > 0)
            {
                warning = $"WARNING: Implementations without editable source in the solution were not updated: {string.Join(", ", withoutSource.Distinct())}. Update them manually.";
            }
            else if (implementers.Count == 0)
            {
                warning = "WARNING: The interface method was updated, but no implementations of it were found in the solution. Update any implementations outside the solution manually.";
            }
        }

        return new ParameterObjectImplementers(implementers, withoutSource, warning);
    }

    // Everything the per-document edit reads: the signature owner, the record and its names, the line ending, the shared
    // annotations, and the implementers grouped by document (the same dictionary instance the caller reports counts from).
    private sealed record ParameterObjectEditContext(
        MethodDeclarationSyntax Target,
        SyntaxAnnotation TargetMarker,
        SyntaxAnnotation EditAnnotation,
        RecordDeclarationSyntax RecordDecl,
        string RecordName,
        List<string> PropertyNames,
        IReadOnlyList<int> GroupedIndices,
        IReadOnlyList<int> KeptIndices,
        SyntaxTrivia NewLine,
        Dictionary<DocumentId, List<ParameterObjectImplementer>> ImplementersByDocument,
        INamespaceSymbol? RecordNamespace);

    // The changed documents (keyed as the caller sees them), the text of the file this call named, and the warning for the caller (null when none).
    private sealed record ParameterObjectAppliedEdits(DocumentChangeSet Changes, string UpdatedText, string? Warning);

    // Group the implementer declarations by document; each document is edited in one pass over its root.
    private static Dictionary<DocumentId, List<ParameterObjectImplementer>> GroupImplementersByDocument(List<ParameterObjectImplementer> implementers)
    {
        return implementers
            .GroupBy(i => i.Document.Id)
            .ToDictionary(g => g.Key, g => g.ToList());
    }

    // The key a changed document goes under: the caller's own path for the document this call named.
    private static FilePathWrapper ChangeKey(Document callDocument, FilePathWrapper filePath, Document changedDocument)
    {
        if (changedDocument.Id == callDocument.Id)
        {
            return filePath;
        }

        return changedDocument.FilePath ?? changedDocument.Name;
    }

    private async Task<string> EditDocumentAsync(ParameterObjectEditContext context, Document editedDocument, SyntaxNode editedRoot, SyntaxNode? targetReplacement, bool appendRecord, CancellationToken cancellationToken)
    {
        var replacements = new Dictionary<SyntaxNode, SyntaxNode>();
        if (targetReplacement != null)
        {
            replacements[context.Target] = targetReplacement;
        }

        var needsUsing = false;
        if (context.ImplementersByDocument.TryGetValue(editedDocument.Id, out var inDocument))
        {
            // editedRoot is this document's own original root, so the implementers bind through its model.
            var editedSemanticModel = await editedDocument.GetSemanticModelAsync(cancellationToken);
            foreach (var implementer in inDocument)
            {
                if (editedRoot.FindNode(implementer.Declaration.Span) is MethodDeclarationSyntax located && !replacements.ContainsKey(located))
                {
                    replacements[located] = RewriteMethodForParameterObject(located, context.GroupedIndices, context.KeptIndices, context.PropertyNames, context.RecordName, context.NewLine, editedSemanticModel).WithAdditionalAnnotations(context.EditAnnotation);
                }

                needsUsing |= context.RecordNamespace is { IsGlobalNamespace: false } && NamespaceNeedsUsing(implementer.Namespace, context.RecordNamespace);
            }
        }

        var editedNewRoot = editedRoot.ReplaceNodes(replacements.Keys, (original, _) => replacements[original]);
        if (appendRecord && editedNewRoot is CompilationUnitSyntax compilationUnit)
        {
            var annotatedRecordDecl = context.RecordDecl.WithAdditionalAnnotations(context.EditAnnotation);
            // The record goes into the namespace that holds the target method (the file's only one in the usual case);
            // a target outside any namespace gets a top-level record.
            var targetNamespace = compilationUnit.GetAnnotatedNodes(context.TargetMarker).ExactlyOneOrDefault()?.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
            editedNewRoot = targetNamespace switch
            {
                NamespaceDeclarationSyntax blockNamespace => compilationUnit.ReplaceNode(blockNamespace, blockNamespace.AddMembers(annotatedRecordDecl)),
                FileScopedNamespaceDeclarationSyntax fileScopedNamespace => compilationUnit.ReplaceNode(fileScopedNamespace, fileScopedNamespace.AddMembers(annotatedRecordDecl)),
                _ => compilationUnit.AddMembers(annotatedRecordDecl)
            };
        }

        if (needsUsing && editedNewRoot is CompilationUnitSyntax unitForUsing)
        {
            var usingName = context.RecordNamespace!.ToDisplayString();
            if (!unitForUsing.DescendantNodes().OfType<UsingDirectiveSyntax>().Any(u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None) && u.Name?.ToString() == usingName))
            {
                // Uses the target document's resolved eol; FormatAnnotatedSpansAsync re-applies each edited document's own line ending.
                var firstUsing = unitForUsing.Usings.Count == 0;
                var directive = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(usingName))
                    .WithTrailingTrivia(firstUsing ? SyntaxFactory.TriviaList(context.NewLine, context.NewLine) : SyntaxFactory.TriviaList(context.NewLine))
                    .WithAdditionalAnnotations(context.EditAnnotation);
                editedNewRoot = unitForUsing.AddUsings(directive);
            }
        }

        var formattedDocument = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(editedDocument, editedNewRoot, await _workspaceManager.ResolveEolAsync(editedDocument, cancellationToken), cancellationToken);
        return (await formattedDocument.GetTextAsync(cancellationToken)).ToString();
    }

    // Edits the target document first, then every other document that holds an implementer. withoutSource is the same list
    // instance the implementer search returned; a document without a syntax root is appended to it and replaces the warning.
    private async Task<ParameterObjectAppliedEdits> ApplyDocumentEditsAsync(ParameterObjectEditContext context, Solution solution, Document document, FilePathWrapper filePath, Document targetDocument, SyntaxNode targetRoot, SyntaxNode targetReplacement, List<string> withoutSource, string? warning, CancellationToken cancellationToken)
    {
        var targetText = await EditDocumentAsync(context, targetDocument, targetRoot, targetReplacement, appendRecord: true, cancellationToken);

        // Every other document that holds an implementer (the target document, which may hold the interface, was handled above, in
        // the same pass).
        var changes = new DocumentChangeSet();
        foreach (var otherDocumentId in context.ImplementersByDocument.Keys.Where(id => id != targetDocument.Id))
        {
            var otherDocument = solution.GetDocument(otherDocumentId)!;
            var otherRoot = await otherDocument.GetSyntaxRootAsync(cancellationToken);
            if (otherRoot is null)
            {
                withoutSource.Add(otherDocument.FilePath ?? otherDocument.Name);
                warning = $"WARNING: Implementations without editable source in the solution were not updated: {string.Join(", ", withoutSource.Distinct())}. Update them manually.";
                continue;
            }

            changes[ChangeKey(document, filePath, otherDocument)] = await EditDocumentAsync(context, otherDocument, otherRoot, null, appendRecord: false, cancellationToken);
        }

        if (changes.Count > 0)
        {
            changes[ChangeKey(document, filePath, targetDocument)] = targetText;
        }

        // UpdatedText is the text of the file this call named (the interface may live in another document).
        var updatedText = targetDocument.Id == document.Id ? targetText : changes[filePath];
        return new ParameterObjectAppliedEdits(changes, updatedText, warning);
    }

    private static DocumentEditResult BuildIntroduceResult(FilePathWrapper filePath, string recordName, int implementerCount, int documentCount, ParameterObjectAppliedEdits applied)
    {
        var updatedNote = implementerCount == 0 ? string.Empty : $" Updated {implementerCount} implementation(s) in {documentCount} file(s).";
        var message = $"Introduced parameter object '{recordName}'.{updatedNote}";
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = applied.Warning is null ? message : $"{message} {applied.Warning}",
            UpdatedText = applied.UpdatedText,
            Changes = applied.Changes
        };
    }

    public async Task<DocumentEditResult> IntroduceParameterObjectAsync(FilePathWrapper filePath, string methodName, string? newTypeName = null, string[]? parameterNames = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadDocumentAsync(filePath, cancellationToken);
        var solution = loaded.Solution;
        var document = loaded.Document;
        var root = loaded.Root;
        var newLine = loaded.NewLine;

        var resolvedMethod = await ResolveMethodAsync(document, root, filePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken);
        var methodNode = resolvedMethod.Node;
        var methodSymbol = resolvedMethod.Symbol;
        var semanticModel = resolvedMethod.SemanticModel;

        var grouping = GroupParameters(methodNode, methodName, parameterNames);
        var groupedIndices = grouping.GroupedIndices;
        var keptIndices = grouping.KeptIndices;

        var contract = await ResolveContractAsync(solution, document, resolvedMethod, methodName, grouping.ParameterCount, cancellationToken);
        var target = contract.Target;
        var targetDocument = contract.TargetDocument;
        var contractSymbol = contract.Symbol;

        var targetRoot = targetDocument.Id == document.Id ? root : await target.SyntaxTree.GetRootAsync(cancellationToken);
        var targetSemanticModel = targetDocument.Id == document.Id ? semanticModel : await targetDocument.GetSemanticModelAsync(cancellationToken);
        RefuseGenericContractParameters(target, targetSemanticModel, groupedIndices, cancellationToken);

        var recordName = newTypeName ?? (methodName + "Parameters");
        var parameterRecord = BuildRecord(target, groupedIndices, recordName);
        var recordDecl = parameterRecord.Declaration;
        var propertyNames = parameterRecord.PropertyNames;
        // Shared annotation for every node introduced/replaced below (the rewritten methods and,
        // further down, the newly-appended record declaration) -> lets the final
        // RoslynFormattingHelper.FormatAnnotatedSpansAsync pass reformat just these edited spans instead of
        // reflowing the whole file, in the document's own line ending.
        var editAnnotation = Formatter.Annotation;
        var targetMarker = new SyntaxAnnotation("IntroduceParameterObject.Target");
        var annotatedNewMethodNode = RewriteMethodForParameterObject(target, groupedIndices, keptIndices, propertyNames, recordName, newLine, targetSemanticModel).WithAdditionalAnnotations(editAnnotation, targetMarker);

        var implementerSearch = await DiscoverImplementersAsync(solution, document, contractSymbol, target, resolvedMethod, grouping.ParameterCount, cancellationToken);
        var implementers = implementerSearch.Implementers;
        var withoutSource = implementerSearch.WithoutSource;
        var warning = implementerSearch.Warning;

        // Group the implementer declarations by document; each document is edited in one pass over its root.
        var implementersByDocument = GroupImplementersByDocument(implementers);
        // The record lives with the declaration that owns the signature (the interface in a cascade), so that is the namespace
        // every other edited document needs a using for.
        var recordNamespace = (contractSymbol ?? methodSymbol)?.ContainingType?.ContainingNamespace;

        var editContext = new ParameterObjectEditContext(target, targetMarker, editAnnotation, recordDecl, recordName, propertyNames, groupedIndices, keptIndices, newLine, implementersByDocument, recordNamespace);
        var applied = await ApplyDocumentEditsAsync(editContext, solution, document, filePath, targetDocument, targetRoot, annotatedNewMethodNode, withoutSource, warning, cancellationToken);
        return BuildIntroduceResult(filePath, recordName, implementers.Count, implementersByDocument.Count, applied);
    }

    private class ParamToPropertyRewriter : CSharpSyntaxRewriter
    {
        private readonly Dictionary<string, string> _map;
        private readonly SemanticModel? _semanticModel;
        private readonly IMethodSymbol? _methodSymbol;
        private readonly Dictionary<int, string> _ordinalMap = new Dictionary<int, string>();

        // With a model, identifiers bind by symbol: only references to the grouped parameters of the rewritten method are
        // replaced. Without one, the name-text map is used and member names, named-argument labels and object initializer
        // targets are skipped.
        public ParamToPropertyRewriter(Dictionary<string, string> map, SemanticModel? semanticModel, IMethodSymbol? methodSymbol, IReadOnlyList<int> groupedIndices, IReadOnlyList<string> propertyNames)
        {
            _map = map;
            _semanticModel = semanticModel;
            _methodSymbol = methodSymbol;
            for (var k = 0; k < groupedIndices.Count; k++)
            {
                _ordinalMap[groupedIndices[k]] = $"request.{propertyNames[k]}";
            }
        }

        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
        {
            // A named-argument label binds to the callee's parameter, so it is never a use of the grouped parameter.
            if (node.Parent is NameColonSyntax)
            {
                return base.VisitIdentifierName(node);
            }

            if (_semanticModel is not null)
            {
                if (_methodSymbol is not null
                    && _semanticModel.GetSymbolInfo(node).Symbol is IParameterSymbol parameter
                    && SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, _methodSymbol)
                    && _ordinalMap.TryGetValue(parameter.Ordinal, out var boundReplacement))
                {
                    return SyntaxFactory.ParseExpression(boundReplacement).WithTriviaFrom(node);
                }

                return base.VisitIdentifierName(node);
            }

            if (IsMemberNameOrInitializerTarget(node))
            {
                return base.VisitIdentifierName(node);
            }

            var name = node.Identifier.Text;
            if (_map.TryGetValue(name, out var replacement))
            {
                return SyntaxFactory.ParseExpression(replacement).WithTriviaFrom(node);
            }

            return base.VisitIdentifierName(node);
        }

        private static bool IsMemberNameOrInitializerTarget(IdentifierNameSyntax node)
        {
            return node.Parent switch
            {
                MemberAccessExpressionSyntax access => access.Name == node,
                MemberBindingExpressionSyntax binding => binding.Name == node,
                AssignmentExpressionSyntax assignment => assignment.Left == node && assignment.Parent is InitializerExpressionSyntax,
                _ => false,
            };
        }
    }
}
