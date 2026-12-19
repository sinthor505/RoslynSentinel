using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Advanced;

public class StructuralRefactoringEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ValidationEngine? _validationEngine;
    public StructuralRefactoringEngine(IWorkspaceManager workspaceManager, ValidationEngine? validationEngine = null)
    {
        _workspaceManager = workspaceManager;
        _validationEngine = validationEngine;
    }

    /// <summary>
    /// Returns <paramref name="leading"/> with a line break in front, so a member that follows another member is separated
    /// from it by a blank line; leading trivia that already starts with a line break is returned unchanged.
    /// </summary>
    private static SyntaxTriviaList WithBlankLineSeparator(SyntaxTriviaList leading) =>
        leading.Count > 0 && leading[0].IsKind(SyntaxKind.EndOfLineTrivia)
            ? leading
            : leading.Insert(0, SyntaxFactory.CarriageReturnLineFeed);

    public async Task<DocumentEditResult> ConvertAbstractClassToInterfaceAsync(FilePathWrapper filePath, string className, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", className);
        if (classNode != null && classNode.Modifiers.Any(m => m.IsKind(SyntaxKind.AbstractKeyword)))
        {
            // Each member keeps its own outer trivia (blank lines, comments, line break), which dropping the modifiers
            // would otherwise take with it. The interface is a new node: it takes the class's outer trivia and is
            // formatted whole.
            var interfaceMembers = classNode.Members.OfType<MethodDeclarationSyntax>().Select(m => m.WithBody(null).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)).WithModifiers(SyntaxFactory.TokenList()).WithTriviaFrom(m));
            var interfaceNode = SyntaxFactory.InterfaceDeclaration($"I{className}").WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword))).WithMembers(SyntaxFactory.List<MemberDeclarationSyntax>(interfaceMembers))
                .WithTriviaFrom(classNode)
                .WithAdditionalAnnotations(Formatter.Annotation);
            var newRoot = root!.ReplaceNode(classNode, interfaceNode);
            return new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                UpdatedText = await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
                FilePath = filePath
            };
        }

        if (classNode == null)
        {
            throw DeclarationNotFound.NotFound($"Class '{className}' not found in {Path.GetFileName(filePath)}.", "class", nameof(className), className, root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(classDecl => classDecl.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Class, className);
        }

        throw new TargetIneligibleException($"Class '{className}' is not abstract; only an abstract class can be converted to an interface.");
    }

    public async Task<DocumentEditResult> ReplaceConstructorWithFactoryAsync(FilePathWrapper filePath, string className, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", className);
        // A static constructor cannot become a factory. Several instance constructors are ambiguous; contextSnippet picks one.
        var constructors = classNode?.Members.OfType<ConstructorDeclarationSyntax>().Where(c => !c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))).ToList() ?? new System.Collections.Generic.List<ConstructorDeclarationSyntax>();
        if (contextSnippet != null && constructors.Count > 0)
        {
            var position = SnippetLookup.ResolveOrThrow(await document.GetTextAsync(cancellationToken), contextSnippet, lineBefore, lineAfter).Start;
            constructors = constructors.Where(c => c.FullSpan.Contains(position)).ToList();
            if (constructors.Count == 0)
            {
                throw new NotFoundException($"contextSnippet matched outside every instance constructor of class '{className}'.", MissingTargetKinds.Constructor, className);
            }
        }

        var constructor = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(constructors, "Constructor", className);
        if (classNode != null && constructor != null)
        {
            var factoryMethod = SyntaxFactory.MethodDeclaration(SyntaxFactory.ParseTypeName(className), "Create").AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword), SyntaxFactory.Token(SyntaxKind.StaticKeyword)).WithParameterList(constructor.ParameterList).WithBody(SyntaxFactory.Block(SyntaxFactory.ReturnStatement(SyntaxFactory.ObjectCreationExpression(SyntaxFactory.ParseTypeName(className)).WithArgumentList(SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(constructor.ParameterList.Parameters.Select(p => SyntaxFactory.Argument(SyntaxFactory.IdentifierName(p.Identifier)))))))));
            // The new modifier takes over the leading trivia of the first modifier it replaces (or of the identifier when
            // there was none), so the constructor's indentation and comments stay in place.
            var ctorFirstToken = constructor.Modifiers is [var firstModifier, ..] ? firstModifier : constructor.Identifier;
            var privateToken = SyntaxFactory.Token(ctorFirstToken.LeadingTrivia, SyntaxKind.PrivateKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space));
            var ctorWithoutLeadingTrivia = constructor.Modifiers.Count > 0 ? constructor : constructor.WithIdentifier(constructor.Identifier.WithLeadingTrivia());
            var privateCtor = ctorWithoutLeadingTrivia.WithModifiers(SyntaxFactory.TokenList(privateToken));
            // The factory is a whole new member: a blank line before it, a line break after it, and the formatter annotation.
            var annotatedFactory = factoryMethod
                .WithLeadingTrivia(SyntaxFactory.CarriageReturnLineFeed)
                .WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed)
                .WithAdditionalAnnotations(Formatter.Annotation);
            var newClass = classNode.ReplaceNode(constructor, privateCtor).AddMembers(annotatedFactory);
            var newRoot = root!.ReplaceNode(classNode, newClass);
            return new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                UpdatedText = await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
                FilePath = filePath
            };
        }

        if (classNode == null)
        {
            throw DeclarationNotFound.NotFound($"Class '{className}' not found in {Path.GetFileName(filePath)}.", "class", nameof(className), className, root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(classDecl => classDecl.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Class, className);
        }

        // The class is found; the miss is its missing constructor, so the hint lists the classes here that have one.
        var classesWithConstructor = root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Members.OfType<ConstructorDeclarationSyntax>().Any(k => !k.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))).Select(c => c.Identifier.Text).Distinct().ToList() ?? new System.Collections.Generic.List<string>();
        var constructorHint = classesWithConstructor.Count > 0
            ? $" Classes in '{Path.GetFileName(filePath)}' that declare an instance constructor: {string.Join(", ", classesWithConstructor)}."
            : $" No class in '{Path.GetFileName(filePath)}' declares an explicit instance constructor.";
        throw new NotFoundException($"Class '{className}' has no instance constructor to replace with a factory.{constructorHint}", MissingTargetKinds.Constructor, className);
    }

    // ExtractSuperclass is DELIBERATELY left unimplemented (stubbed): it copies only public properties and never
    // rebases the derived class. Low priority.
    // The ExtractMembers tool refuses newType=superclass; the workaround is CreateFile/Member plus ModifyBaseType.
    // Decided 2026-10-22 (docs/current/TODO.md, pinned tool defects entry). Do not re-raise it as a gap in reviews.
    public async Task<DocumentChangeSet> ExtractSuperclassAsync(FilePathWrapper[] filePaths, string[] classNames, string newBaseClassName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var changes = new DocumentChangeSet();
        var firstFile = filePaths[0];
        var document = solution.GetDocumentIdsWithFilePath(firstFile).Select(solution.GetDocument).FirstInOrderOrDefault();
        if (document == null)
        {
            return changes;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == classNames[0]).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", classNames[0]);
        if (classNode == null)
        {
            return changes;
        }

        var properties = classNode.Members.OfType<PropertyDeclarationSyntax>().Where(p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))).ToList();
        var baseClassNode = SyntaxFactory.ClassDeclaration(newBaseClassName).AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword), SyntaxFactory.Token(SyntaxKind.AbstractKeyword)).AddMembers(properties.ToArray());
        var ns = classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        var baseUnit = SyntaxFactory.CompilationUnit().WithUsings(((CompilationUnitSyntax)root!).Usings);
        if (ns != null)
        {
            var newNs = ns is FileScopedNamespaceDeclarationSyntax ? SyntaxFactory.FileScopedNamespaceDeclaration(ns.Name) : (BaseNamespaceDeclarationSyntax)SyntaxFactory.NamespaceDeclaration(ns.Name);
            baseUnit = baseUnit.AddMembers(newNs.AddMembers(baseClassNode));
        }
        else
        {
            baseUnit = baseUnit.AddMembers(baseClassNode);
        }

        // A new file that embeds existing code: only the synthesized structure is formatted; the usings and the copied
        // properties keep their comments, blank lines and spacing.
        changes[Path.Combine(Path.GetDirectoryName(firstFile)!, $"{newBaseClassName}.cs")] = await RoslynFormattingHelper.FormatNewRootKeepingTriviaAsync(document, baseUnit, n => n is not (UsingDirectiveSyntax or PropertyDeclarationSyntax), await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return changes;
    }

    /// <summary>
    /// The members of an inlined class, ready to append to <paramref name="targetClass"/>: each is new in the target and
    /// carries <see cref="Formatter.Annotation"/> (it may sit at another nesting depth there), and the first one is
    /// separated from the target's existing members by a blank line.
    /// </summary>
    private static MemberDeclarationSyntax[] PrepareInlinedMembers(ClassDeclarationSyntax targetClass, SyntaxList<MemberDeclarationSyntax> members) =>
        members.Select((m, i) => (i == 0 && targetClass.Members.Count > 0 ? m.WithLeadingTrivia(WithBlankLineSeparator(m.GetLeadingTrivia())) : m)
            .WithAdditionalAnnotations(Formatter.Annotation)).ToArray();

    /// <summary>
    /// Removal options for a whole declaration: when its outer trivia is only whitespace and line breaks it is removed with
    /// that trivia (so the blank line in front of it does not pile up on its neighbours); when it carries comments or
    /// directives they are kept, as before.
    /// </summary>
    private static SyntaxRemoveOptions RemoveOptionsKeepingComments(SyntaxNode node) =>
        node.GetLeadingTrivia().Concat(node.GetTrailingTrivia()).All(t => t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia))
            ? SyntaxRemoveOptions.KeepNoTrivia
            : SyntaxRemoveOptions.KeepExteriorTrivia;

    /// <summary>
    /// Picks the class an inlined class merges into: the classes of <paramref name="root"/> (minus, when
    /// <paramref name="excludedSource"/> is given, that class and the classes nested in it), narrowed by
    /// <paramref name="targetClassName"/> when given. Several distinct names are ambiguous; never picks by position.
    /// </summary>
    private static ClassDeclarationSyntax ResolveInlineTargetClass(CompilationUnitSyntax? root, ClassDeclarationSyntax? excludedSource, string sourceFilePath, string targetFilePath, string className, string? targetClassName)
    {
        var candidates = root == null
            ? new List<ClassDeclarationSyntax>()
            : root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Where(c => excludedSource == null || (c != excludedSource && !c.Ancestors().Contains(excludedSource)))
                .ToList();
        var allNames = candidates.Select(c => c.Identifier.Text).ToList();
        if (targetClassName != null)
        {
            candidates = candidates.Where(c => string.Equals(c.Identifier.Text, targetClassName, StringComparison.Ordinal)).ToList();
        }

        if (candidates.Count == 0)
        {
            if (targetClassName != null)
            {
                throw DeclarationNotFound.NotFound($"Class '{targetClassName}' not found in '{Path.GetFileName(targetFilePath)}' as a merge target.", "class", nameof(targetClassName), targetClassName, allNames, targetFilePath, MissingTargetKinds.Class, targetClassName);
            }

            throw new TargetIneligibleException(excludedSource != null
                ? $"No target class found in '{Path.GetFileName(sourceFilePath)}' to inline '{className}' into."
                : $"No class found in target file '{Path.GetFileName(targetFilePath)}'.");
        }

        var distinctNames = candidates.Select(c => c.Identifier.Text).Distinct(StringComparer.Ordinal).ToList();
        if (distinctNames.Count > 1)
        {
            var text = root!.SyntaxTree.GetText();
            var described = candidates.Select(c => RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.DescribeNode(c, c.Identifier.Text, text)).ToList();
            var typed = RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.BuildDeclarationCandidates(described, text, targetFilePath);
            throw new AmbiguousTargetException(
                $"'{Path.GetFileName(targetFilePath)}' holds {distinctNames.Count} classes that '{className}' could merge into: {string.Join(", ", distinctNames)}. "
                + $"Next: {ToolCallHint.Call("InlineClass", ("rawSourceFilePath", sourceFilePath), ("rawTargetFilePath", targetFilePath), ("className", className), ("targetClassName", distinctNames[0]))}",
                typed);
        }

        return RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(candidates, "Class", distinctNames[0])!;
    }

    /// <summary>
    /// Inlines a class by moving all its members into the one other class of the target file
    /// (<paramref name="targetClassName"/> names it when the file holds several), then removes the
    /// source class declaration. Also renames all type references to the inlined class across the
    /// solution to point to the target class name. With several candidate classes and no name the
    /// call is ambiguous and never picks one.
    /// </summary>
    public async Task<DocumentChangeSet> InlineClassAsync(string sourceFilePath, string targetFilePath, string className, CancellationToken cancellationToken = default, string? targetClassName = null)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        bool sameFile = string.Equals(Path.GetFullPath(sourceFilePath), Path.GetFullPath(targetFilePath), StringComparison.OrdinalIgnoreCase);
        // Load source document
        var sourceDoc = DocumentLookup.RequireDocument(solution, sourceFilePath);

        var sourceRoot = await sourceDoc.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (sourceRoot == null)
        {
            throw new InvalidArgumentException($"Could not parse '{sourceFilePath}' into a syntax tree, so the class cannot be inlined.");
        }

        var sourceClass = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(sourceRoot.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList(), "Class", className);
        if (sourceClass == null)
        {
            throw DeclarationNotFound.NotFound($"Class '{className}' not found in '{Path.GetFileName(sourceFilePath)}'.", "class", nameof(className), className, sourceRoot.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(classDecl => classDecl.Identifier.Text), sourceFilePath, MissingTargetKinds.Class, className);
        }

        // Capture class symbol BEFORE modification so SymbolFinder can resolve all references
        var semanticModel = await sourceDoc.GetSemanticModelAsync(cancellationToken);
        var classSymbol = semanticModel?.GetDeclaredSymbol(sourceClass, cancellationToken) as INamedTypeSymbol;
        var membersToInline = sourceClass.Members;
        var result = new DocumentChangeSet();
        string resolvedTargetName;
        if (sameFile)
        {
            var targetClass = ResolveInlineTargetClass(sourceRoot, sourceClass, sourceFilePath, sourceFilePath, className, targetClassName);
            resolvedTargetName = targetClass.Identifier.Text;
            var expandedTarget = targetClass.AddMembers(PrepareInlinedMembers(targetClass, membersToInline));
            var intermediate = (CompilationUnitSyntax)sourceRoot.ReplaceNode(targetClass, expandedTarget);
            var classToRemove = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(intermediate.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList(), "Class", className);
            var newRoot = classToRemove != null ? (CompilationUnitSyntax)intermediate.RemoveNode(classToRemove, RemoveOptionsKeepingComments(classToRemove))! : intermediate;
            result[sourceFilePath] = await RoslynFormattingHelper.FormatAnnotatedTextAsync(sourceDoc, newRoot, await _workspaceManager.ResolveEolAsync(sourceDoc, cancellationToken), cancellationToken);
            // Update type references in all other files
            if (classSymbol != null)
            {
                await UpdateTypeReferencesAsync(solution, classSymbol, className, resolvedTargetName, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { sourceFilePath }, result, cancellationToken);
            }
        }
        else
        {
            var targetDoc = DocumentLookup.RequireDocument(solution, targetFilePath);

            var targetRoot = await targetDoc.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
            var targetClass = ResolveInlineTargetClass(targetRoot, null, sourceFilePath, targetFilePath, className, targetClassName);
            resolvedTargetName = targetClass.Identifier.Text;
            var expandedTarget = targetClass.AddMembers(PrepareInlinedMembers(targetClass, membersToInline));
            var newTargetRoot = (CompilationUnitSyntax)targetRoot!.ReplaceNode(targetClass, expandedTarget);
            var newSourceRoot = (CompilationUnitSyntax)sourceRoot.RemoveNode(sourceClass, RemoveOptionsKeepingComments(sourceClass))!;
            result[targetFilePath] = await RoslynFormattingHelper.FormatAnnotatedTextAsync(targetDoc, newTargetRoot, await _workspaceManager.ResolveEolAsync(targetDoc, cancellationToken), cancellationToken);
            result[sourceFilePath] = await RoslynFormattingHelper.FormatAnnotatedTextAsync(sourceDoc, newSourceRoot, await _workspaceManager.ResolveEolAsync(sourceDoc, cancellationToken), cancellationToken);
            // Update type references in all other files
            if (classSymbol != null)
            {
                await UpdateTypeReferencesAsync(solution, classSymbol, className, resolvedTargetName, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { sourceFilePath, targetFilePath }, result, cancellationToken);
            }
        }

        return result;
    }

    private static async Task UpdateTypeReferencesAsync(Solution solution, INamedTypeSymbol classSymbol, string oldName, string newName, HashSet<string> skipPaths, Dictionary<FilePathWrapper, string> result, CancellationToken cancellationToken = default)
    {
        var references = await SymbolFinder.FindReferencesAsync(classSymbol, solution, cancellationToken);
        var byDocument = references.SelectMany(r => r.Locations).Where(l => l.Document.FilePath != null && !skipPaths.Contains(l.Document.FilePath)).GroupBy(l => l.Document.Id).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var (docId, locations) in byDocument)
        {
            var doc = solution.GetDocument(docId);
            if (doc?.FilePath == null)
            {
                continue;
            }

            var docRoot = await doc.GetSyntaxRootAsync(cancellationToken);
            if (docRoot == null)
            {
                continue;
            }

            var spans = locations.Select(l => l.Location.SourceSpan).ToHashSet();
            var nodesToRename = docRoot.DescendantNodes().Where(n => spans.Contains(n.Span)).ToList();
            if (nodesToRename.Count == 0)
            {
                continue;
            }

            var updatedRoot = docRoot.ReplaceNodes(nodesToRename, (original, _) =>
            {
                if (original is IdentifierNameSyntax id && id.Identifier.Text == oldName)
                {
                    return SyntaxFactory.IdentifierName(newName).WithTriviaFrom(id);
                }

                if (original is GenericNameSyntax gen && gen.Identifier.Text == oldName)
                {
                    return gen.WithIdentifier(SyntaxFactory.Identifier(newName).WithTriviaFrom(gen.Identifier));
                }

                return original;
            });
            // A token-for-token rename in which every new token keeps the old one's trivia: the text needs no formatting.
            result[doc.FilePath] = updatedRoot.ToFullString();
        }
    }

    /// <summary>
    /// Dispatches a named micro-refactoring against a specific line in a file.
    /// </summary>
    /// <param name = "refactoringId">One of: type-to-var, remove-unused-local, add-braces, remove-braces, extract-constant</param>
    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> RunMicroRefactoringAsync(FilePathWrapper filePath, string refactoringId, int line, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Source invalid.");
        }

        SyntaxNode? newRoot = refactoringId.ToLowerInvariant() switch
        {
            "type-to-var" => ApplyTypeToVar(root, line),
            "remove-unused-local" => ApplyRemoveLocalAtLine(root, line),
            "add-braces" => ApplyAddBraces(root, line),
            "remove-braces" => ApplyRemoveBraces(root, line),
            "extract-constant" => ApplyExtractConstant(root, line),
            _ => throw new InvalidArgumentException($"Unknown micro-refactoring '{refactoringId}'. " + "Known IDs: type-to-var, remove-unused-local, add-braces, remove-braces, extract-constant.")
        };
        // The Apply* helpers return the original root when they find nothing to change.
        var resultRoot = newRoot ?? root;
        if (string.Equals(resultRoot.ToFullString(), root.ToFullString(), StringComparison.Ordinal))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                UpdatedText = root.ToFullString(),
                FilePath = filePath
            };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            // The Apply* helpers annotate only the nodes they create, so the formatted text carries the change.
            UpdatedText = await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, resultRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    private static SyntaxNode ApplyTypeToVar(SyntaxNode root, int line)
    {
        var target = root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().FirstInOrderOrDefault(n => n.GetLocation().GetLineSpan().StartLinePosition.Line + 1 == line && !n.IsConst && !n.Declaration.Type.IsVar && n.Declaration.Variables.Count == 1 && n.Declaration.Variables[0].Initializer != null);
        if (target == null)
        {
            return root;
        }

        var varType = SyntaxFactory.IdentifierName("var").WithLeadingTrivia(target.Declaration.Type.GetLeadingTrivia()).WithTrailingTrivia(target.Declaration.Type.GetTrailingTrivia());
        return root.ReplaceNode(target, target.WithDeclaration(target.Declaration.WithType(varType)));
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    private static SyntaxNode ApplyRemoveLocalAtLine(SyntaxNode root, int line)
    {
        var target = root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().FirstInOrderOrDefault(n => n.GetLocation().GetLineSpan().StartLinePosition.Line + 1 == line);
        return target == null ? root : (root.RemoveNode(target, SyntaxRemoveOptions.KeepNoTrivia) ?? root);
    }

    /// <summary>
    /// Wraps a braceless body in a block annotated with <see cref="Formatter.Annotation"/>, which places the braces. The
    /// body's trailing trivia (normally the line break) moves to the closing brace, so the next statement keeps its line.
    /// </summary>
    private static BlockSyntax BlockAround(StatementSyntax body) =>
        SyntaxFactory.Block(body.WithoutTrailingTrivia())
            .WithTrailingTrivia(body.GetTrailingTrivia())
            .WithAdditionalAnnotations(Formatter.Annotation);

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    private static SyntaxNode ApplyAddBraces(SyntaxNode root, int line)
    {
        // Find an if/while/for at the target line that has a braceless body
        var target = root.DescendantNodes().Where(n => n.GetLocation().GetLineSpan().StartLinePosition.Line + 1 == line).OfType<StatementSyntax>().FirstInOrderOrDefault(n => n is IfStatementSyntax || n is WhileStatementSyntax || n is ForStatementSyntax || n is ForEachStatementSyntax);
        if (target == null)
        {
            return root;
        }

        SyntaxNode replacement = target switch
        {
            IfStatementSyntax ifs when ifs.Statement is not BlockSyntax => ifs.WithStatement(BlockAround(ifs.Statement)),
            WhileStatementSyntax ws when ws.Statement is not BlockSyntax => ws.WithStatement(BlockAround(ws.Statement)),
            ForStatementSyntax fs when fs.Statement is not BlockSyntax => fs.WithStatement(BlockAround(fs.Statement)),
            ForEachStatementSyntax fes when fes.Statement is not BlockSyntax => fes.WithStatement(BlockAround(fes.Statement)),
            _ => target
        };
        return root.ReplaceNode(target, replacement);
    }

    /// <summary>
    /// The single statement of <paramref name="block"/>, standing in for the block: it takes the closing brace's trailing
    /// trivia (normally the line break) so the next statement keeps its line, and carries <see cref="Formatter.Annotation"/>
    /// so it is indented as an embedded statement.
    /// </summary>
    private static StatementSyntax UnwrapBlock(BlockSyntax block) =>
        block.Statements[0]
            .WithTrailingTrivia(block.GetTrailingTrivia())
            .WithAdditionalAnnotations(Formatter.Annotation);

    /// <summary>
    /// Removes a member declaration with its own trivia (its comments go with it; unbalanced preprocessor directives
    /// stay). When it was the first member of its type, the blank line that separated it from the next member would end up
    /// directly after the opening brace, so that blank line is dropped as well. Everything else keeps its text.
    /// </summary>
    private static SyntaxNode RemoveMemberDeclaration(SyntaxNode root, MemberDeclarationSyntax member)
    {
        if (member.Parent is TypeDeclarationSyntax type && type.Members.Count > 1 && type.Members[0] == member)
        {
            var withoutMember = type.RemoveNode(member, SyntaxRemoveOptions.KeepUnbalancedDirectives)!;
            var first = withoutMember.Members[0];
            var leading = first.GetLeadingTrivia();
            var index = 0;
            while (index < leading.Count && leading[index].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                index++;
            }

            if (index < leading.Count && leading[index].IsKind(SyntaxKind.EndOfLineTrivia))
            {
                withoutMember = withoutMember.ReplaceNode(first, first.WithLeadingTrivia(leading.Skip(index + 1)));
            }

            return root.ReplaceNode(type, withoutMember);
        }

        return root.RemoveNode(member, SyntaxRemoveOptions.KeepUnbalancedDirectives) ?? root;
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    private static SyntaxNode ApplyRemoveBraces(SyntaxNode root, int line)
    {
        // Find an if/while/for at the target line with a single-statement block body
        var target = root.DescendantNodes().Where(n => n.GetLocation().GetLineSpan().StartLinePosition.Line + 1 == line).OfType<StatementSyntax>().FirstInOrderOrDefault(n => n is IfStatementSyntax || n is WhileStatementSyntax || n is ForStatementSyntax || n is ForEachStatementSyntax);
        if (target == null)
        {
            return root;
        }

        SyntaxNode replacement = target switch
        {
            IfStatementSyntax ifs when ifs.Statement is BlockSyntax blk && blk.Statements.Count == 1 => ifs.WithStatement(UnwrapBlock(blk)),
            WhileStatementSyntax ws when ws.Statement is BlockSyntax blk && blk.Statements.Count == 1 => ws.WithStatement(UnwrapBlock(blk)),
            ForStatementSyntax fs when fs.Statement is BlockSyntax blk && blk.Statements.Count == 1 => fs.WithStatement(UnwrapBlock(blk)),
            ForEachStatementSyntax fes when fes.Statement is BlockSyntax blk && blk.Statements.Count == 1 => fes.WithStatement(UnwrapBlock(blk)),
            _ => target
        };
        return root.ReplaceNode(target, replacement);
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    private static SyntaxNode ApplyExtractConstant(SyntaxNode root, int line)
    {
        var literal = root.DescendantNodes().Where(n => n.GetLocation().GetLineSpan().StartLinePosition.Line + 1 == line).OfType<LiteralExpressionSyntax>().FirstInOrderOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression) || l.IsKind(SyntaxKind.NumericLiteralExpression));
        if (literal == null)
        {
            return root;
        }

        // Find enclosing class or struct to inject const field
        var enclosingType = literal.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault();
        if (enclosingType == null)
        {
            return root;
        }

        var typeName = literal.IsKind(SyntaxKind.StringLiteralExpression) ? "string" : "int";
        const string constName = "ExtractedConstant";
        var constDecl = SyntaxFactory.FieldDeclaration(SyntaxFactory.VariableDeclaration(SyntaxFactory.ParseTypeName(typeName), SyntaxFactory.SingletonSeparatedList(SyntaxFactory.VariableDeclarator(constName).WithInitializer(SyntaxFactory.EqualsValueClause(literal))))).WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PrivateKeyword), SyntaxFactory.Token(SyntaxKind.ConstKeyword)));
        var newRoot = root.ReplaceNode(literal, SyntaxFactory.IdentifierName(constName).WithTriviaFrom(literal));
        var newType = newRoot.DescendantNodes().OfType<TypeDeclarationSyntax>().ExactlyOneOrDefault(t => t.Identifier.Text == enclosingType.Identifier.Text);
        if (newType == null)
        {
            return newRoot;
        }

        // The constant is a new first member: a line break after it, the formatter annotation, and a blank line between it
        // and the member that used to come first.
        var members = newType.Members;
        if (members is [var firstMember, ..])
        {
            members = members.Replace(firstMember, firstMember.WithLeadingTrivia(WithBlankLineSeparator(firstMember.GetLeadingTrivia())));
        }

        var annotatedConst = constDecl.WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed).WithAdditionalAnnotations(Formatter.Annotation);
        var updatedType = newType.WithMembers(members.Insert(0, annotatedConst));
        return newRoot.ReplaceNode(newType, updatedType);
    }

    public async Task<DocumentEditResult> InlineFieldAsync(FilePathWrapper filePath, string fieldName, string? containerName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        FieldDeclarationSyntax? field = null;
        var sameNameFieldCount = 0;
        if (root != null)
        {
            var sourceText = await document.GetTextAsync(cancellationToken);
            var sameNameFields = SyntaxTargetResolver.ResolveCandidates(root, sourceText, fieldName, cancellationToken).Where(c => c.Kind == CandidateKind.Field).ToList();
            sameNameFieldCount = sameNameFields.Count;
            var inContainer = SyntaxTargetResolver.FilterByContainingTypeStrict(sameNameFields, containerName);
            field = (FieldDeclarationSyntax?)SyntaxTargetResolver.ResolveBySnippetOrThrow(
                inContainer, sourceText, contextSnippet, lineBefore, lineAfter,
                (hintCandidates, matches, failureMode) => SyntaxTargetMessages.BuildInlineHint(hintCandidates, matches, failureMode, sourceText, document.FilePath ?? filePath.ToString(), "field", fieldName),
                filePath: document.FilePath ?? filePath.ToString())?.Node;
        }
        // If field not found or has no initializer, return error
        if (field == null)
        {
            throw DeclarationNotFound.NotFound($"Field '{fieldName}' not found.", "field", nameof(fieldName), fieldName, root?.DescendantNodes().OfType<FieldDeclarationSyntax>().SelectMany(fieldDecl => fieldDecl.Declaration.Variables).Select(variable => variable.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Field, fieldName);
        }

        RoslynSentinel.Engines.Core.Resolution.MultiVariableFieldGuard.RequireSiblingsKept(field, fieldName, [], filePath.ToString());

        if (field.Declaration.Variables[0].Initializer == null)
        {
            throw new TargetIneligibleException($"Cannot inline field '{fieldName}' without initializer. Field must have a static initializer or initial assignment.");
        }

        var value = field.Declaration.Variables[0].Initializer!.Value;
        // With several same-named fields in the file, only the selected field's own type is rewritten; another type's field of that name is a different symbol.
        var scope = sameNameFieldCount > 1 ? field.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstInOrderOrDefault() : null;
        var trackedRoot = root!.TrackNodes(new SyntaxNode[] { field }.Concat(scope is null ? [] : [scope]));
        var trackedScope = scope is null ? null : trackedRoot.GetCurrentNode(scope);
        var usagesInTracked = (trackedScope ?? trackedRoot).DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => i.Identifier.Text == fieldName).ToList();
        var newRoot = trackedRoot.ReplaceNodes(usagesInTracked, (old, _) => value.WithTriviaFrom(old));
        var newField = newRoot.GetCurrentNode(field);
        if (newField != null)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                FilePath = filePath,
                UpdatedText = await RoslynFormattingHelper.RemoveNodeAndFormatContainerAsync(document, newRoot, newField, SyntaxRemoveOptions.KeepUnbalancedDirectives, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
            };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = newRoot.ToFullString()
        };
    }

    public async Task<DocumentEditResult> InlineParameterAsync(FilePathWrapper filePath, string methodName, string parameterName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        var method = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList() ?? new System.Collections.Generic.List<MethodDeclarationSyntax>(), "Method", methodName);
        if (method == null)
        {
            throw DeclarationNotFound.NotFound($"Method '{methodName}' not found in {Path.GetFileName(filePath)}.", "method", nameof(methodName), methodName, root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Method, methodName);
        }

        if (semanticModel == null)
        {
            throw new InvalidArgumentException("Source invalid.");
        }

        var parameter = method.ParameterList.Parameters.ExactlyOneOrDefault(p => p.Identifier.Text == parameterName);
        if (parameter == null)
        {
            throw DeclarationNotFound.NotFound($"Parameter '{parameterName}' not found in method '{methodName}'.", "parameter", nameof(parameterName), parameterName, method.ParameterList.Parameters.Select(p => p.Identifier.Text), filePath.ToString(), MissingTargetKinds.Parameter, parameterName);
        }

        // NOTE: parameter inlining (bind the constant argument into the body and drop the parameter plus every call-site argument) is not implemented, so it is refused.
        throw new OperationNotImplementedException($"Inline/parameter is not implemented: parameter '{parameterName}' of '{methodName}' was found but the tool cannot inline it yet; the file was not changed.");
    }

    public async Task<DocumentEditResult> ConvertMethodToIndexerAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var method = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList() ?? new System.Collections.Generic.List<MethodDeclarationSyntax>(), "Method", methodName);
        if (method == null)
        {
            throw DeclarationNotFound.NotFound($"Method '{methodName}' not found in {Path.GetFileName(filePath)}.", "method", nameof(methodName), methodName, root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Method, methodName);
        }

        if (method.ParameterList.Parameters is not [var parameter])
        {
            throw new TargetIneligibleException($"Cannot convert '{methodName}' to an indexer - it must have exactly one parameter (has {method.ParameterList.Parameters.Count}).");
        }

        // C# does not support static indexers
        if (method.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
        {
            throw new TargetIneligibleException($"Cannot convert static method '{methodName}' to an indexer - C# does not support static indexers.");
        }

        // Build getter body from block body or expression body
        BlockSyntax getterBody;
        if (method.Body != null)
        {
            getterBody = method.Body;
        }
        else if (method.ExpressionBody != null)
        {
            getterBody = SyntaxFactory.Block(SyntaxFactory.ReturnStatement(method.ExpressionBody.Expression));
        }
        else
        {
            // Abstract/extern methods have no body -> cannot create indexer
            throw new TargetIneligibleException($"Cannot convert '{methodName}' to an indexer - method has no body.");
        }

        // Exclude modifiers that are invalid on indexers (static, abstract, extern, etc.)
        var validModifiers = method.Modifiers.Where(m => !m.IsKind(SyntaxKind.StaticKeyword) && !m.IsKind(SyntaxKind.AbstractKeyword) && !m.IsKind(SyntaxKind.ExternKeyword)).ToArray();
        var indexer = SyntaxFactory.IndexerDeclaration(method.ReturnType).AddModifiers(validModifiers).WithParameterList(SyntaxFactory.BracketedParameterList(SyntaxFactory.SingletonSeparatedList(parameter))).WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.SingletonList(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithBody(getterBody))));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, method, indexer, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> IntroduceFieldAsync(FilePathWrapper filePath, string contextSnippet, string newFieldName, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Source invalid.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        var snippetMatch = SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter);
        var expression = RequireWholeExpression(sourceText, root, snippetMatch, contextSnippet);

        var containingClass = expression.Ancestors().OfType<ClassDeclarationSyntax>().FirstInOrderOrDefault();
        if (containingClass == null)
        {
            throw new NotFoundException("Containing class not found.", MissingTargetKinds.Class);
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        TypeSyntax fieldType;
        if (semanticModel != null)
        {
            var typeInfo = semanticModel.GetTypeInfo(expression, cancellationToken);
            fieldType = typeInfo.Type != null ? SyntaxFactory.ParseTypeName(typeInfo.Type.ToDisplayString()) : SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ObjectKeyword));
        }
        else
        {
            fieldType = SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ObjectKeyword));
        }

        // Check if expression is safe to use as a class field initializer
        // (doesn't reference method parameters or local variables)
        var isInitializerSafe = IsExpressionClassScopeSafe(expression, semanticModel, cancellationToken);
        var variableDeclarator = isInitializerSafe ? SyntaxFactory.VariableDeclarator(newFieldName).WithInitializer(SyntaxFactory.EqualsValueClause(expression.WithoutTrivia())) : SyntaxFactory.VariableDeclarator(newFieldName);
        var fieldDeclaration = SyntaxFactory.FieldDeclaration(SyntaxFactory.VariableDeclaration(fieldType).WithVariables(SyntaxFactory.SingletonSeparatedList(variableDeclarator))).WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PrivateKeyword), SyntaxFactory.Token(SyntaxKind.ReadOnlyKeyword)));
        var fieldRef = SyntaxFactory.IdentifierName(newFieldName).WithTriviaFrom(expression);
        var trackedRoot = root.TrackNodes(new SyntaxNode[] { expression, containingClass });
        var newRoot = trackedRoot.ReplaceNode(trackedRoot.GetCurrentNode(expression)!, fieldRef);
        var currentClass = newRoot.GetCurrentNode(containingClass)!;
        var newClass = currentClass.WithMembers(currentClass.Members.Insert(0, fieldDeclaration));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, newRoot, currentClass, newClass, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    private static bool IsExpressionClassScopeSafe(ExpressionSyntax expression, SemanticModel? semanticModel, CancellationToken cancellationToken = default)
    {
        // Check all identifiers in the expression to see if they reference method parameters or local variables
        var identifiers = expression.DescendantNodes().OfType<IdentifierNameSyntax>();
        if (semanticModel == null)
        {
            // If no semantic model, be conservative and assume it's not safe
            return !identifiers.Any();
        }

        foreach (var identifier in identifiers)
        {
            try
            {
                var symbolInfo = semanticModel.GetSymbolInfo(identifier, cancellationToken);
                var symbol = symbolInfo.Symbol;
                // Check if this identifier refers to a method parameter or local variable
                if (symbol is IParameterSymbol or ILocalSymbol)
                {
                    return false;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // If we can't determine the symbol, be conservative
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The expression whose whole text is the snippet (whitespace collapsed, trailing semicolon ignored) and that starts
    /// at the match. There is no nearest-enclosing fallback: a snippet that is only part of an expression is refused.
    /// </summary>
    private static ExpressionSyntax RequireWholeExpression(Microsoft.CodeAnalysis.Text.SourceText sourceText, SyntaxNode root, SnippetMatch match, string contextSnippet)
    {
        var position = match.Start;
        while (position < sourceText.Length - 1 && char.IsWhiteSpace(sourceText[position]))
        {
            position++;
        }

        static string Collapse(string text) => System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"\s+", " ");
        var wanted = Collapse(contextSnippet.Trim().TrimEnd(';'));
        var atPosition = root.DescendantNodes().OfType<ExpressionSyntax>().Where(e => e.SpanStart == position)
            .Concat(root.FindToken(position).Parent?.AncestorsAndSelf().OfType<ExpressionSyntax>() ?? Enumerable.Empty<ExpressionSyntax>())
            .Where(e => !(e is TypeSyntax type && SyntaxFacts.IsInTypeOnlyContext(type)))
            .Distinct()
            .ToList();
        var exact = atPosition.Where(e => e.SpanStart == position && Collapse(e.ToString()) == wanted).FirstInOrderOrDefault();
        if (exact != null)
        {
            return exact;
        }

        if (atPosition.Count == 0)
        {
            throw new NotFoundException(SnippetNodeKindError.Describe(sourceText, root, match, "expression", "directly contains the whole expression to extract"), MissingTargetKinds.Expression);
        }

        var listing = string.Join(", ", atPosition.Select(e => Collapse(e.ToString())).Distinct().Take(8).Select(s => "'" + (s.Length > 120 ? s.Substring(0, 120) + "..." : s) + "'"));
        var landedLine = sourceText.Lines.GetLineFromPosition(position).LineNumber + 1;
        throw new InvalidArgumentException($"contextSnippet was found at line {landedLine} but is not the full text of one expression (it may be part of an expression, span a statement, or cross an expression boundary). Whole expressions at that position: {listing}. contextSnippet takes the full text of exactly one expression.");
    }

    public async Task<DocumentEditResult> IntroduceParameterAsync(FilePathWrapper filePath, string contextSnippet, string newParamName, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // NOTE: Single-file only -> call sites in other files are not updated.
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Source invalid.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        if (!SnippetLookup.TryResolve(sourceText, contextSnippet, lineBefore, lineAfter, out var paramResult))
        {
            var paramFormatted = SnippetErrorFormatter.Build(paramResult, sourceText, contextSnippet, "contextSnippet");
            throw new NotFoundException(paramFormatted.Message, MissingTargetKinds.Snippet) { Facts = paramFormatted.Facts };
        }

        var paramMatch = paramResult.Matches.ExactlyOne();

        var expression = RequireWholeExpression(sourceText, root, paramMatch, contextSnippet);

        var containingMethod = expression.Ancestors().OfType<MethodDeclarationSyntax>().FirstInOrderOrDefault();
        if (containingMethod == null)
        {
            throw new NotFoundException("Containing method not found.", MissingTargetKinds.Method);
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        TypeSyntax paramType;
        if (semanticModel != null)
        {
            var typeInfo = semanticModel.GetTypeInfo(expression, cancellationToken);
            paramType = typeInfo.Type != null ? SyntaxFactory.ParseTypeName(typeInfo.Type.ToDisplayString()) : SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ObjectKeyword));
        }
        else
        {
            paramType = SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ObjectKeyword));
        }

        var newParameter = SyntaxFactory.Parameter(SyntaxFactory.Identifier(newParamName)).WithType(paramType.WithTrailingTrivia(SyntaxFactory.Space));
        var paramRef = SyntaxFactory.IdentifierName(newParamName).WithTriviaFrom(expression);
        var trackedRoot = root.TrackNodes(new SyntaxNode[] { expression, containingMethod });
        var currentExpression = trackedRoot.GetCurrentNode(expression);
        if (currentExpression == null)
        {
            throw new NotFoundException("Expression not found.", MissingTargetKinds.Expression);
        }

        var newRoot = trackedRoot.ReplaceNode(currentExpression, paramRef);
        var currentMethod = newRoot.GetCurrentNode(containingMethod);
        if (currentMethod == null)
        {
            throw new NotFoundException("Containing method not found.", MissingTargetKinds.Method);
        }

        var updatedMethod = currentMethod.WithParameterList(currentMethod.ParameterList.AddParameters(newParameter));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, newRoot, currentMethod, updatedMethod, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> IntroduceVariableAsync(FilePathWrapper filePath, string contextSnippet, string newVariableName, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Source invalid.");
        }

        var sourceText = await document.GetTextAsync(cancellationToken);
        var snippetMatch = SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter);
        var expression = RequireWholeExpression(sourceText, root, snippetMatch, contextSnippet);
        var containingStatement = expression.Ancestors().OfType<StatementSyntax>().FirstInOrderOrDefault();
        if (containingStatement == null)
        {
            throw new TargetIneligibleException("Expression is not inside a statement, so a local variable cannot be introduced for it.");
        }

        if (containingStatement.Parent is not BlockSyntax block)
        {
            throw new TargetIneligibleException("Statement is not directly inside a block, so a local variable cannot be introduced for it.");
        }

        // If the expression IS the entire initializer of an existing local var declaration, the
        // variable is already introduced -> extracting it would produce `var x = x;` (a duplicate).
        if (containingStatement is LocalDeclarationStatementSyntax existingDecl && existingDecl.Declaration.Variables.Count == 1 && existingDecl.Declaration.Variables[0].Initializer?.Value?.IsEquivalentTo(expression) == true)
        {
            var existingName = existingDecl.Declaration.Variables[0].Identifier.Text;
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = $"'{existingName}' is already a local variable - nothing to introduce.",
                UpdatedText = root.ToFullString()
            };
        }

        var varDecl = SyntaxFactory.LocalDeclarationStatement(SyntaxFactory.VariableDeclaration(SyntaxFactory.IdentifierName("var")).WithVariables(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.VariableDeclarator(newVariableName).WithInitializer(SyntaxFactory.EqualsValueClause(expression.WithoutTrivia())))));
        // If the extracted expression is the sole content of a parenthesized expression,
        // replace the outer parens too -> avoids spurious "(sum) * c" when extracting "a + b"
        // from "(a + b) * c". A bare identifier never needs parens (highest precedence).
        SyntaxNode nodeToReplace = expression;
        if (expression.Parent is ParenthesizedExpressionSyntax parenParent && parenParent.Expression == expression)
        {
            nodeToReplace = parenParent;
        }

        var varRef = SyntaxFactory.IdentifierName(newVariableName).WithTriviaFrom(nodeToReplace);
        var trackedRoot = root.TrackNodes(new SyntaxNode[] { nodeToReplace, containingStatement, block });
        var newRoot = trackedRoot.ReplaceNode(trackedRoot.GetCurrentNode(nodeToReplace)!, varRef);
        var currentStatement = newRoot.GetCurrentNode(containingStatement)!;
        var currentBlock = newRoot.GetCurrentNode(block)!;
        var idx = currentBlock.Statements.IndexOf(currentStatement);
        if (idx < 0)
        {
            throw new NotFoundException("Statement not found in block.", MissingTargetKinds.Statement);
        }

        var newBlock = currentBlock.WithStatements(currentBlock.Statements.Insert(idx, varDecl));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Local variable introduced.",
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, newRoot, currentBlock, newBlock, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> MoveTypeToOuterScopeAsync(FilePathWrapper filePath, string nestedTypeName, bool allowWidenToInternal = false, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Failed to get syntax root.");
        }

        // Find the type: every type kind, enums and delegates included.
        static string? TypeName(MemberDeclarationSyntax member) => member switch
        {
            BaseTypeDeclarationSyntax type => type.Identifier.Text,
            DelegateDeclarationSyntax @delegate => @delegate.Identifier.Text,
            _ => null,
        };
        var declaredTypes = root.DescendantNodes().OfType<MemberDeclarationSyntax>().Where(m => TypeName(m) != null).ToList();
        var nestedType = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(declaredTypes.Where(m => TypeName(m) == nestedTypeName).ToList(), "Type", nestedTypeName);
        if (nestedType == null)
        {
            throw DeclarationNotFound.NotFound($"Type '{nestedTypeName}' not found.", "type", nameof(nestedTypeName), nestedTypeName, declaredTypes.Select(m => TypeName(m)!), filePath.ToString(), MissingTargetKinds.Type, nestedTypeName);
        }

        // Check if type is actually nested (parent is a type, not namespace/file scope)
        var parentType = nestedType.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault();
        if (parentType == null)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = $"ErrorDetails: Type '{nestedTypeName}' is already at outer scope. Cannot move to outer scope.",
                UpdatedText = root.ToFullString()
            };
        }

        // A private or protected nested type cannot be declared at namespace level (CS1527). It is refused by default;
        // with allowWidenToInternal it is widened to internal. A type with no explicit accessibility is left as it is.
        var accessModifiers = nestedType.Modifiers.Where(m => m.IsKind(SyntaxKind.PrivateKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword)).ToList();
        var typeToReAdd = nestedType;
        string? widenedFrom = null;
        if (accessModifiers.Count > 0)
        {
            var originalModifiers = string.Join(" ", accessModifiers.Select(m => m.ValueText));
            if (!allowWidenToInternal)
            {
                throw new TargetIneligibleException($"Nested type '{nestedTypeName}' is declared '{originalModifiers}'; moving it to namespace level would not compile (CS1527). Retry with allowWidenToInternal: true to widen it to 'internal'.");
            }

            // The first access modifier's trivia is kept so the declaration keeps its indentation; the others are dropped.
            // protected internal already carries internal, so no second one is added.
            var needsInternal = !nestedType.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword));
            var widenedModifiers = new List<SyntaxToken>();
            foreach (var modifier in nestedType.Modifiers)
            {
                if (!accessModifiers.Contains(modifier))
                {
                    widenedModifiers.Add(modifier);
                }
                else if (needsInternal)
                {
                    widenedModifiers.Add(SyntaxFactory.Token(modifier.LeadingTrivia, SyntaxKind.InternalKeyword, modifier.TrailingTrivia));
                    needsInternal = false;
                }
            }
            typeToReAdd = nestedType.WithModifiers(SyntaxFactory.TokenList(widenedModifiers));
            widenedFrom = originalModifiers;
        }

        // Type is nested, move it out: to the nearest enclosing namespace, or the compilation unit when there is none.
        // The removal and the re-add must act on the same tree. The container and the type are tracked in the ORIGINAL
        // root so the container can be found again after the removal (a node taken from the original root is not in the
        // trimmed tree, so replacing it there would silently do nothing and the type would be lost).
        SyntaxNode container = nestedType.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault() ?? (SyntaxNode)root;
        var trackedRoot = root.TrackNodes(nestedType, container);
        var trackedNestedType = trackedRoot.GetCurrentNode(nestedType);
        var newRoot = trackedNestedType == null
            ? null
            : trackedRoot.RemoveNode(trackedNestedType, SyntaxRemoveOptions.KeepUnbalancedDirectives);
        var currentContainer = newRoot?.GetCurrentNode(container);
        if (newRoot == null || currentContainer == null)
        {
            throw new NotFoundException($"Failed to remove nested type '{nestedTypeName}'.", MissingTargetKinds.Type, nestedTypeName);
        }

        // Only the re-added type is annotated for formatting.
        var annotatedNestedType = typeToReAdd.WithAdditionalAnnotations(Formatter.Annotation);
        SyntaxNode newContainer = currentContainer switch
        {
            BaseNamespaceDeclarationSyntax baseNs => baseNs.AddMembers(annotatedNestedType),
            CompilationUnitSyntax unit => unit.AddMembers(annotatedNestedType),
            // Intentional deviation: the container is always a namespace or the compilation unit (see above), so this arm is unreachable.
            _ => throw new InvalidOperationException("Unexpected container kind: " + currentContainer.Kind()),
        };

        newRoot = newRoot.ReplaceNode(currentContainer, newContainer);

        var formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = widenedFrom is null ? "// Nested type moved to outer scope." : $"// Nested type moved to outer scope (widened '{widenedFrom}' to 'internal').",
            UpdatedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString()
        };
    }

    public async Task<DocumentChangeSet> ExtractMembersToPartialAsync(FilePathWrapper filePath, string className, string[] memberNames, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        // A missing source file throws NotFoundException (closest real paths in the message) instead of returning an
        // empty change set, which the tool layer would otherwise report as dry_run_ok / no_changes.
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", className);
        if (classNode != null)
        {
            var membersToMove = SelectMembersToMove(classNode, memberNames);
            // Extract namespace
            var namespaceDeclOpt = root?.DescendantNodes().OfType<NamespaceDeclarationSyntax>().FirstInOrderOrDefault();
            var fileScopedNamespaceOpt = root?.DescendantNodes().OfType<FileScopedNamespaceDeclarationSyntax>().AnyOneOrDefault();
            var namespaceName = namespaceDeclOpt?.Name.ToString() ?? fileScopedNamespaceOpt?.Name.ToString();
            // Extract usings
            var usings = root?.ChildNodes().OfType<UsingDirectiveSyntax>().ToList() ?? new List<UsingDirectiveSyntax>();
            // Build new partial class
            var newClassNode = SyntaxFactory.ClassDeclaration(className).WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword), SyntaxFactory.Token(SyntaxKind.PartialKeyword))).WithMembers(SyntaxFactory.List(membersToMove));
            // Build new compilation unit with usings and namespace
            CompilationUnitSyntax newCompilationUnit = SyntaxFactory.CompilationUnit();
            if (usings.Count != 0)
            {
                newCompilationUnit = newCompilationUnit.WithUsings(SyntaxFactory.List(usings));
            }

            if (!string.IsNullOrEmpty(namespaceName))
            {
                // The namespace kind follows the source file: the moved members keep their own indentation, which only
                // fits the new file when the class sits at the same nesting depth as in the source.
                var namespaceDecl = fileScopedNamespaceOpt != null && namespaceDeclOpt == null
                    ? (BaseNamespaceDeclarationSyntax)SyntaxFactory.FileScopedNamespaceDeclaration(SyntaxFactory.ParseName(namespaceName)).WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(newClassNode))
                    : SyntaxFactory.NamespaceDeclaration(SyntaxFactory.ParseName(namespaceName)).WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(newClassNode));
                newCompilationUnit = newCompilationUnit.WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(namespaceDecl));
            }
            else
            {
                newCompilationUnit = newCompilationUnit.WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(newClassNode));
            }

            // A new file that embeds existing code: the using directives and the moved members (with their comments) are
            // left byte-exact, only the synthesized namespace and class structure is formatted.
            var formattedCode = await RoslynFormattingHelper.FormatNewRootKeepingTriviaAsync(document, newCompilationUnit, n => n is not (UsingDirectiveSyntax or MemberDeclarationSyntax { Parent: ClassDeclarationSyntax }), await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);

            return new DocumentChangeSet
            {
                {
                    Path.Combine(Path.GetDirectoryName(filePath)!, $"{className}.Partial.cs"),
                    formattedCode
                }
            };
        }

        return new DocumentChangeSet();
    }

    /// <summary>
    /// The complete form of ExtractMembers newType=partial: returns TWO files, the new '{Class}.Partial.cs' and the source file
    /// rewritten with the moved members removed and 'partial' added to the class (an already-partial class is left as is).
    /// The new file is the one <see cref="ExtractMembersToPartialAsync"/> builds (same member selection, usings, namespace and
    /// formatting), with its declaration aligned to the original class (modifiers, type parameters, constraints) so the two
    /// parts agree. A missing file or class throws NotFoundException, like the single-file method.
    /// </summary>
    public async Task<DocumentChangeSet> ExtractMembersToPartialWithSourceAsync(FilePathWrapper filePath, string className, string[] memberNames, CancellationToken cancellationToken = default)
    {
        var partialFiles = await ExtractMembersToPartialAsync(filePath, className, memberNames, cancellationToken);
        if (partialFiles.Count == 0)
        {
            return partialFiles;
        }

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).AnyOneOrDefault();
        var root = document == null ? null : await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", className);
        if (root == null || classNode == null)
        {
            return new DocumentChangeSet();
        }

        // Source file: the moved members leave (their comments travelled with them into the new file) and the class becomes partial.
        var membersToMove = SelectMembersToMove(classNode, memberNames);
        var rewrittenClass = WithPartialModifier(classNode.RemoveNodes(membersToMove, SyntaxRemoveOptions.KeepNoTrivia)!);
        var rewrittenSource = root.ReplaceNode(classNode, rewrittenClass).ToFullString();

        // New file: align the generated declaration with the original.
        var partialPath = partialFiles.Keys.ExactlyOne();
        var partialRoot = SyntaxFactory.ParseCompilationUnit(partialFiles[partialPath]);
        var generatedPart = partialRoot.DescendantNodes().OfType<ClassDeclarationSyntax>().ExactlyOne(c => c.Identifier.Text == className);
        // document is non-null here (root is null when it is). Only the annotated type parameter list and constraint clauses are formatted.
        var alignedPartialRoot = partialRoot.ReplaceNode(generatedPart, AlignPartialDeclaration(generatedPart, classNode));
        var partialPreImage = document!.WithText(Microsoft.CodeAnalysis.Text.SourceText.From(partialFiles[partialPath], (await document.GetTextAsync(cancellationToken)).Encoding));
        var alignedPartialText = await RoslynFormattingHelper.FormatAnnotatedTextAsync(partialPreImage, alignedPartialRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);

        return new DocumentChangeSet
        {
            { partialPath, alignedPartialText },
            { filePath, rewrittenSource }
        };
    }

    // The members ExtractMembers newType=partial moves: the methods and properties named in memberNames. Shared by
    // ExtractMembersToPartialAsync (builds the new file) and ExtractMembersToPartialWithSourceAsync (removes them from the source).
    // Each entry is a bare name or a signature such as "Save(int)", resolved by MemberSelection exactly as MoveMember does: a bare
    // name of an overloaded method is refused as Ambiguous (candidates printed as copyable signatures), an entry matching nothing
    // is refused as NotFound, and either refusal happens before anything is written. Only methods and properties are
    // selectable here, so fields and nested types are not offered and are reported as not found.
    private static List<MemberDeclarationSyntax> SelectMembersToMove(ClassDeclarationSyntax classNode, string[] memberNames)
    {
        var extractable = classNode.Members.Where(m => m is MethodDeclarationSyntax or PropertyDeclarationSyntax);
        return MemberSelection.SelectMembers(extractable, memberNames, classNode.Identifier.Text, "ExtractMembers", "extract", classNode.SyntaxTree.FilePath);
    }

    // Returns the class with the 'partial' modifier added directly before the 'class' keyword (the only position C# accepts);
    // an already-partial class is returned unchanged, and every existing modifier is kept.
    private static ClassDeclarationSyntax WithPartialModifier(ClassDeclarationSyntax classNode)
    {
        if (classNode.Modifiers.Any(SyntaxKind.PartialKeyword))
        {
            return classNode;
        }

        if (classNode.Modifiers.Count > 0)
        {
            return classNode.AddModifiers(SyntaxFactory.Token(SyntaxKind.PartialKeyword).WithTrailingTrivia(SyntaxFactory.Space));
        }

        // No modifiers yet: the indentation (leading trivia) of the 'class' keyword moves onto the new first token.
        var classKeyword = classNode.Keyword;
        return classNode
            .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PartialKeyword).WithLeadingTrivia(classKeyword.LeadingTrivia).WithTrailingTrivia(SyntaxFactory.Space)))
            .WithKeyword(classKeyword.WithLeadingTrivia(SyntaxFactory.TriviaList()));
    }

    // Makes the generated 'public partial class X' part agree with the original declaration: the modifiers (accessibility,
    // static/abstract/sealed, plus 'partial'), the type parameter list and the constraint clauses. Without this a generic or
    // non-public class gets a mismatching second part (CS0260/CS0262/CS0264). The base list is deliberately not copied: the
    // original part keeps it. The type parameter list and the constraint clauses are copied with their own trivia (attributes and
    // comments inside them, comments after them) and annotated with Formatter.Annotation, so the caller formats just them
    // (RoslynFormattingHelper.FormatAnnotatedTextAsync); the generated trivia around them is kept.
    private static ClassDeclarationSyntax AlignPartialDeclaration(ClassDeclarationSyntax generatedPart, ClassDeclarationSyntax originalClass)
    {
        var originalModifiers = WithPartialModifier(originalClass).Modifiers;
        var firstLeading = generatedPart.Modifiers.Count > 0 ? generatedPart.Modifiers[0].LeadingTrivia : generatedPart.Keyword.LeadingTrivia;
        var modifierTokens = originalModifiers
            .Select((m, i) => m.WithoutTrivia().WithLeadingTrivia(i == 0 ? firstLeading : SyntaxFactory.TriviaList()).WithTrailingTrivia(SyntaxFactory.Space))
            .ToList();
        var aligned = generatedPart
            .WithModifiers(SyntaxFactory.TokenList(modifierTokens))
            .WithKeyword(generatedPart.Keyword.WithLeadingTrivia(SyntaxFactory.TriviaList()));

        if (originalClass.TypeParameterList is not { } typeParameters)
        {
            return aligned;
        }

        // Whatever followed the identifier in the generated part (normally the line break before '{') now follows the header's last token.
        var headerEnd = generatedPart.Identifier.TrailingTrivia;
        var constraintClauses = originalClass.ConstraintClauses
            .Select((c, i) => AlignHeaderElement(c, i == originalClass.ConstraintClauses.Count - 1 ? headerEnd : SyntaxFactory.TriviaList(SyntaxFactory.Space)))
            .ToList();
        var typeParameterList = AlignHeaderElement(typeParameters, constraintClauses.Count == 0 ? headerEnd : SyntaxFactory.TriviaList(SyntaxFactory.Space));
        return aligned
            .WithIdentifier(aligned.Identifier.WithTrailingTrivia(SyntaxFactory.TriviaList()))
            .WithTypeParameterList(typeParameterList)
            .WithConstraintClauses(SyntaxFactory.List(constraintClauses));
    }

    // Copies a type parameter list or constraint clause into the generated header with everything inside it intact (attributes,
    // comments, their spacing) and marks it for the formatter. Only its two edges are touched: the leading trivia of its first
    // token is dropped unless it carries a comment, and the trivia after its last token becomes 'separator' unless it carries a
    // comment (then the comment is kept, and a line break is added after it only when the kept trivia does not already end in one).
    private static T AlignHeaderElement<T>(T element, SyntaxTriviaList separator)
        where T : SyntaxNode
    {
        var first = element.GetFirstToken();
        var last = element.GetLastToken();
        return element
            .ReplaceTokens(new[] { first, last }.Distinct(), (original, rewritten) =>
            {
                var result = rewritten;
                if (original == first)
                {
                    result = result.WithLeadingTrivia(original.LeadingTrivia.Any(IsCommentOrDirective) ? original.LeadingTrivia : SyntaxFactory.TriviaList());
                }

                if (original == last)
                {
                    var trailing = original.TrailingTrivia;
                    var keepsComment = trailing.Any(IsCommentOrDirective);
                    var endsWithLineBreak = trailing.Count > 0 && trailing[^1].IsKind(SyntaxKind.EndOfLineTrivia);
                    result = result.WithTrailingTrivia(!keepsComment ? separator : endsWithLineBreak ? trailing : trailing.AddRange(separator));
                }

                return result;
            })
            .WithAdditionalAnnotations(Microsoft.CodeAnalysis.Formatting.Formatter.Annotation);
    }

    private static bool IsCommentOrDirective(SyntaxTrivia trivia) => !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia);
    public async Task<DocumentEditResult> ConvertExpressionBodyAsync(FilePathWrapper filePath, string memberName, string direction, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (await document.GetSyntaxRootAsync(cancellationToken))!;
        var text = await document.GetTextAsync(cancellationToken);
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, text, memberName, cancellationToken).Where(c => c.Kind is CandidateKind.Method or CandidateKind.Property or CandidateKind.Constructor).ToList();
        MemberDeclarationSyntax? target;
        string? snippetWarning;
        #pragma warning disable CS0618 // D32: code-transform tools keep the single-candidate shortcut
        var resolved = SyntaxTargetResolver.ResolveBySnippetTrustingSingleCandidate(candidates, text, contextSnippet, lineBefore, lineAfter, (c, m, mode) => SyntaxTargetResolver.BuildHintForCandidates(c, m, mode), filePath: document.FilePath ?? string.Empty);
#pragma warning restore CS0618
        target = resolved.Candidate?.Node as MemberDeclarationSyntax;
        snippetWarning = resolved.Warning;

        if (target == null)
        {
            throw DeclarationNotFound.NotFound($"Member '{memberName}' not found in '{Path.GetFileName(filePath)}'.", "member", nameof(memberName), memberName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text).Concat(root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Select(p => p.Identifier.Text)).Concat(root.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Select(c => c.Identifier.Text)), filePath.ToString(), MissingTargetKinds.Member, memberName);
        }

        SyntaxNode newTarget;
        bool toExpression = direction switch
        {
            "ToExpression" or "ToExpressionBody" => true,
            "ToBlock" or "ToBlockBody" => false,
            _ => throw new InvalidArgumentException($"Unknown direction '{direction}' for convert_expression_body. Valid values: \"ToExpression\", \"ToBlock\"."),
        };
        if (toExpression)
        {
            if (target is MethodDeclarationSyntax meth && meth.Body != null)
            {
                var stmts = meth.Body.Statements;
                if (stmts is [ReturnStatementSyntax ret] && ret.Expression != null)
                {
                    newTarget = meth.WithBody(null).WithExpressionBody(SyntaxFactory.ArrowExpressionClause(ret.Expression)).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
                }
                else
                {
                    throw new TargetIneligibleException($"Cannot convert '{memberName}' to expression body: method body has {stmts.Count} statement(s); only single-return methods can be converted.");
                }
            }
            else if (target is PropertyDeclarationSyntax prop && prop.AccessorList != null)
            {
                var getter = prop.AccessorList.Accessors.ExactlyOneOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration));
                if (getter?.Body is { Statements: [ReturnStatementSyntax pret] } && pret.Expression != null)
                {
                    newTarget = prop.WithAccessorList(null).WithExpressionBody(SyntaxFactory.ArrowExpressionClause(pret.Expression)).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
                }
                else
                {
                    throw new TargetIneligibleException($"Cannot convert '{memberName}' to expression body: property getter does not contain a simple return statement.");
                }
            }
            else
            {
                throw new TargetIneligibleException($"Cannot convert '{memberName}' to expression body: member has no block body or is already an expression body.");
            }
        }
        else // ToBlockBody
        {
            if (target is MethodDeclarationSyntax methExpr && methExpr.ExpressionBody != null)
            {
                var returnType = methExpr.ReturnType.ToString().Trim();
                StatementSyntax stmt = returnType == "void" ? SyntaxFactory.ExpressionStatement(methExpr.ExpressionBody.Expression) : (StatementSyntax)SyntaxFactory.ReturnStatement(methExpr.ExpressionBody.Expression);
                newTarget = methExpr.WithExpressionBody(null).WithSemicolonToken(default).WithBody(SyntaxFactory.Block(stmt));
            }
            else if (target is PropertyDeclarationSyntax propExpr && propExpr.ExpressionBody != null)
            {
                var getter = SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithBody(SyntaxFactory.Block(SyntaxFactory.ReturnStatement(propExpr.ExpressionBody.Expression)));
                newTarget = propExpr.WithExpressionBody(null).WithSemicolonToken(default).WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.SingletonList(getter)));
            }
            else
            {
                throw new TargetIneligibleException($"Cannot convert '{memberName}' to block body: member has no expression body (already a block body or not a method/property).");
            }
        }

        var newRoot = root.ReplaceNode(target, newTarget.WithAdditionalAnnotations(Formatter.Annotation));
        var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = (await formatted.GetTextAsync(cancellationToken)).ToString(),
            Warnings = snippetWarning == null ? null : new[] { snippetWarning }
        };
    }

    /// <summary>
    /// Refuses (before any change set is built) the method shapes whose call sites cannot be inlined by plain
    /// argument substitution: extension, generic and async methods, and ref/out/in, params or optional parameters.
    /// </summary>
    private static void ThrowIfInlineMethodIneligible(IMethodSymbol methodSymbol)
    {
        var name = methodSymbol.Name;
        if (methodSymbol.IsExtensionMethod)
        {
            throw new TargetIneligibleException($"Cannot inline '{name}': extension methods are not supported (the receiver is bound to the first parameter).");
        }

        if (methodSymbol.IsGenericMethod)
        {
            throw new TargetIneligibleException($"Cannot inline '{name}': generic methods are not supported (type arguments are not substituted).");
        }

        if (methodSymbol.IsAsync)
        {
            throw new TargetIneligibleException($"Cannot inline '{name}': async methods are not supported.");
        }

        foreach (var parameter in methodSymbol.Parameters)
        {
            if (parameter.RefKind != RefKind.None)
            {
                throw new TargetIneligibleException($"Cannot inline '{name}': parameter '{parameter.Name}' is a {parameter.RefKind} parameter, which cannot be replaced by an argument expression.");
            }

            if (parameter.IsParams)
            {
                throw new TargetIneligibleException($"Cannot inline '{name}': parameter '{parameter.Name}' is a params array.");
            }

            if (parameter.IsOptional)
            {
                throw new TargetIneligibleException($"Cannot inline '{name}': parameter '{parameter.Name}' is optional (its default value would have to be substituted).");
            }
        }
    }

    /// <summary>
    /// Builds the per-call-site expression: the method's expression with each parameter reference replaced by the
    /// call's argument (parenthesized unless it is already a primary expression). Arguments are read from the
    /// rewritten invocation so a nested inlined call inside an argument is carried over.
    /// </summary>
    private static ExpressionSyntax SubstituteInlinedArguments(
        ExpressionSyntax template,
        IReadOnlyDictionary<IdentifierNameSyntax, int> parameterOrdinalById,
        IReadOnlyDictionary<int, int> argumentIndexByOrdinal,
        InvocationExpressionSyntax rewrittenInvocation,
        IReadOnlyDictionary<SimpleNameSyntax, SyntaxAnnotation>? nameAnnotations = null)
    {
        if (parameterOrdinalById.Count == 0 && (nameAnnotations == null || nameAnnotations.Count == 0))
        {
            return template;
        }

        var nodesToReplace = parameterOrdinalById.Keys.Cast<SimpleNameSyntax>()
            .Concat(nameAnnotations?.Keys ?? Enumerable.Empty<SimpleNameSyntax>())
            .ToList();
        return template.ReplaceNodes(nodesToReplace, (reference, rewritten) =>
        {
            if (reference is not IdentifierNameSyntax parameterReference || !parameterOrdinalById.TryGetValue(parameterReference, out var ordinal))
            {
                return rewritten.WithAdditionalAnnotations(nameAnnotations![reference]);
            }

            var argument = rewrittenInvocation.ArgumentList.Arguments[argumentIndexByOrdinal[ordinal]].Expression;
            var needsParentheses = argument is not (IdentifierNameSyntax or LiteralExpressionSyntax or MemberAccessExpressionSyntax
                or InvocationExpressionSyntax or ElementAccessExpressionSyntax or ThisExpressionSyntax or ParenthesizedExpressionSyntax);
            return needsParentheses
                ? SyntaxFactory.ParenthesizedExpression(argument.WithoutTrivia()).WithTriviaFrom(parameterReference)
                : argument.WithTriviaFrom(parameterReference);
        });
    }

    /// <summary>
    /// Analyses the inlined method's expression (bound in the DEFINING document) for the names that are not the
    /// method's own parameters. <c>Names</c> are the names that must keep their meaning at every call site (the
    /// leftmost name of a chain, an unqualified name, <c>this.X</c> and reduced extension-method names).
    /// <c>QualifiedMembers</c> are members reached through a qualifier or initializer: they bind through that
    /// qualifier, so only their accessibility is checked. <c>ThisDependency</c> names the first thing that needs
    /// the defining instance (an instance member by implicit <c>this</c>, or <c>this</c>/<c>base</c> itself), else null.
    /// Locals, range variables, lambda parameters and discards declared inside the template are skipped.
    /// </summary>
    private static (Dictionary<SimpleNameSyntax, ISymbol> Names, List<ISymbol> QualifiedMembers, string? ThisDependency) CollectInlineTemplateNames(
        ExpressionSyntax template,
        SemanticModel model,
        IMethodSymbol methodSymbol,
        IReadOnlyDictionary<IdentifierNameSyntax, int> parameterOrdinalById,
        CancellationToken cancellationToken)
    {
        var names = new Dictionary<SimpleNameSyntax, ISymbol>();
        var qualifiedMembers = new List<ISymbol>();
        var thisDependency = template.DescendantNodesAndSelf().Any(n => n is ThisExpressionSyntax or BaseExpressionSyntax) ? "this" : null;

        foreach (var name in template.DescendantNodesAndSelf().OfType<SimpleNameSyntax>())
        {
            if (name is IdentifierNameSyntax identifier && (identifier.IsVar || parameterOrdinalById.ContainsKey(identifier)))
            {
                continue;
            }

            var symbol = model.GetSymbolInfo(name, cancellationToken).Symbol;
            if (symbol == null || symbol is ILocalSymbol or IRangeVariableSymbol or ILabelSymbol or IDiscardSymbol or IAliasSymbol)
            {
                continue;
            }

            if (symbol is IParameterSymbol parameterSymbol
                && (SymbolEqualityComparer.Default.Equals(parameterSymbol.ContainingSymbol, methodSymbol)
                    || parameterSymbol.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == template.SyntaxTree && template.Span.Contains(r.Span))
                    || name.Parent is NameColonSyntax))
            {
                continue; // the method's own parameter, a lambda parameter, or the parameter name of a named argument
            }

            var isReducedExtension = symbol is IMethodSymbol { ReducedFrom: not null };
            var isQualified = !isReducedExtension && name.Parent switch
            {
                MemberAccessExpressionSyntax access => access.Name == name && access.Expression is not (ThisExpressionSyntax or BaseExpressionSyntax),
                MemberBindingExpressionSyntax => true,
                QualifiedNameSyntax qualifiedName => qualifiedName.Right == name,
                AliasQualifiedNameSyntax aliasQualified => aliasQualified.Name == name,
                NameColonSyntax or NameEqualsSyntax => true,
                AssignmentExpressionSyntax assignment => assignment.Left == name
                    && assignment.Parent is InitializerExpressionSyntax initializer && initializer.IsKind(SyntaxKind.ObjectInitializerExpression),
                _ => false,
            };

            if (isQualified)
            {
                qualifiedMembers.Add(symbol);
                continue;
            }

            names[name] = symbol;
            var isInstanceMember = symbol switch
            {
                IFieldSymbol field => !field.IsStatic && !field.IsConst,
                IPropertySymbol property => !property.IsStatic,
                IMethodSymbol method => !method.IsStatic && method.ReducedFrom == null && method.MethodKind == MethodKind.Ordinary,
                IEventSymbol @event => !@event.IsStatic,
                IParameterSymbol => true, // a captured parameter of a primary constructor
                _ => false,
            };
            if (thisDependency == null && isInstanceMember)
            {
                thisDependency = symbol.Name;
            }
        }

        return (names, qualifiedMembers, thisDependency);
    }

    /// <summary>
    /// Refuses a call site where inlining would silently change what the expression means. The call's receiver is
    /// dropped by inlining, so (a) a template that needs the defining instance requires an implicit or <c>this</c>
    /// receiver, and any other receiver must be a plain name or member chain (no side effects to drop); (b) every
    /// member the template uses must be accessible at the call site; (c) every name must re-bind to the same symbol
    /// there (speculative binding of the substituted expression at the call's position; if that is unavailable the
    /// site is refused rather than guessed).
    /// </summary>
    private static void ThrowIfInlinedNamesDoNotRebind(
        string methodName,
        ExpressionSyntax template,
        IReadOnlyDictionary<IdentifierNameSyntax, int> parameterOrdinalById,
        IReadOnlyDictionary<SimpleNameSyntax, ISymbol> names,
        IReadOnlyList<ISymbol> qualifiedMembers,
        string? thisDependency,
        InvocationExpressionSyntax invocation,
        IReadOnlyDictionary<int, int> argumentIndexByOrdinal,
        SemanticModel callSiteModel,
        string callSiteFileName)
    {
        TargetIneligibleException Refuse(string referredName, string reason) =>
            new($"Cannot inline '{methodName}': in '{callSiteFileName}' the expression refers to '{referredName}', which does not mean the same thing at this call site ({reason}); inlining would silently change what the code does, so make the member accessible or inline this call by hand.");

        static bool IsPlainReceiver(ExpressionSyntax expression) => expression switch
        {
            SimpleNameSyntax or ThisExpressionSyntax or BaseExpressionSyntax or PredefinedTypeSyntax => true,
            MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) => IsPlainReceiver(access.Expression),
            _ => false,
        };

        static ISymbol Canonical(ISymbol symbol) => (symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced : symbol).OriginalDefinition;

        var receiver = (invocation.Expression as MemberAccessExpressionSyntax)?.Expression;
        if (receiver != null && receiver is not ThisExpressionSyntax)
        {
            if (thisDependency != null)
            {
                throw Refuse(thisDependency, "instance member of another instance");
            }

            if (!IsPlainReceiver(receiver))
            {
                throw new TargetIneligibleException($"Cannot inline '{methodName}': a call in '{callSiteFileName}' has the receiver '{receiver}', which is not a plain name or member chain; inlining drops the receiver, and with it any side effects it has.");
            }
        }

        var position = invocation.SpanStart;
        foreach (var symbol in names.Values.Concat(qualifiedMembers))
        {
            var target = symbol is IMethodSymbol { ReducedFrom: { } reducedFrom } ? reducedFrom : symbol;
            if (target.Kind is SymbolKind.NamedType or SymbolKind.Field or SymbolKind.Property or SymbolKind.Method or SymbolKind.Event
                && !callSiteModel.IsAccessible(position, target))
            {
                throw Refuse(symbol.Name, "inaccessible");
            }
        }

        if (names.Count == 0)
        {
            return;
        }

        const string annotationKind = "RoslynSentinel.InlineMethod.TemplateName";
        var ordered = names.Keys.ToList();
        var annotations = new Dictionary<SimpleNameSyntax, SyntaxAnnotation>();
        for (var i = 0; i < ordered.Count; i++)
        {
            annotations[ordered[i]] = new SyntaxAnnotation(annotationKind, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        // Which speculative root can be bound depends on where the call sits: a statement inside a body, an arrow
        // body, or a field/property initializer. Try each; if none binds, refuse rather than guess.
        var substituted = SubstituteInlinedArguments(template, parameterOrdinalById, argumentIndexByOrdinal, invocation, annotations);
        var statement = SyntaxFactory.ExpressionStatement(SyntaxFactory.AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, SyntaxFactory.IdentifierName("_"), substituted));
        var arrowBody = SyntaxFactory.ArrowExpressionClause(substituted);
        var initializer = SyntaxFactory.EqualsValueClause(substituted);
        SyntaxNode? boundRoot = null;
        SemanticModel? speculativeModel;
        if (callSiteModel.TryGetSpeculativeSemanticModel(position, statement, out speculativeModel) && speculativeModel != null)
        {
            boundRoot = statement;
        }
        else if (callSiteModel.TryGetSpeculativeSemanticModel(position, arrowBody, out speculativeModel) && speculativeModel != null)
        {
            boundRoot = arrowBody;
        }
        else if (callSiteModel.TryGetSpeculativeSemanticModel(position, initializer, out speculativeModel) && speculativeModel != null)
        {
            boundRoot = initializer;
        }

        if (boundRoot == null || speculativeModel == null)
        {
            throw Refuse(names.Values.FirstInOrder().Name, "its binding could not be verified at this call site");
        }

        foreach (var node in boundRoot.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var annotation = node.GetAnnotations(annotationKind).FirstInOrderOrDefault();
            if (annotation?.Data == null)
            {
                continue;
            }

            var expected = names[ordered[int.Parse(annotation.Data, System.Globalization.CultureInfo.InvariantCulture)]];
            var info = speculativeModel.GetSymbolInfo(node);
            if (info.Symbol == null)
            {
                throw Refuse(expected.Name, info.CandidateReason == CandidateReason.Inaccessible ? "inaccessible" : "not in scope");
            }

            if (!SymbolEqualityComparer.Default.Equals(Canonical(expected), Canonical(info.Symbol)))
            {
                throw Refuse(expected.Name, "binds to a different member");
            }
        }
    }

    /// <summary>
    /// Wraps the inlined expression in parentheses (outer trivia is applied by the caller) when it is not primary
    /// and the call it replaces sits where precedence could change its meaning. No wrap in statement-like slots
    /// (argument, initializer, arrow body, return, expression statement, assignment right-hand side, interpolation,
    /// parentheses) nor for a same-operator binary expression that is the LEFT operand of a binary parent
    /// (left associativity keeps <c>a + b + c</c> meaning <c>(a + b) + c</c>).
    /// </summary>
    private static ExpressionSyntax ParenthesizeInlinedExpressionForContext(ExpressionSyntax inlined, InvocationExpressionSyntax original)
    {
        if (inlined is IdentifierNameSyntax or LiteralExpressionSyntax or InvocationExpressionSyntax or MemberAccessExpressionSyntax
            or ElementAccessExpressionSyntax or ThisExpressionSyntax or ParenthesizedExpressionSyntax)
        {
            return inlined;
        }

        var parent = original.Parent;
        var noWrap = parent is ArgumentSyntax or EqualsValueClauseSyntax or ArrowExpressionClauseSyntax or ReturnStatementSyntax
                or ExpressionStatementSyntax or InterpolationSyntax or ParenthesizedExpressionSyntax
            || (parent is AssignmentExpressionSyntax assignment && assignment.Right == original)
            || (parent is BinaryExpressionSyntax binary && binary.Left == original && inlined is BinaryExpressionSyntax inlinedBinary && inlinedBinary.Kind() == binary.Kind());
        return noWrap ? inlined : SyntaxFactory.ParenthesizedExpression(inlined.WithoutTrivia());
    }

    /// <summary>
    /// Inlines a simple method (expression-body or single-return-statement) by replacing ALL call sites
    /// solution-wide with the method's expression, then removing the method declaration.
    /// Returns a dictionary of filePath->updatedContent for every affected file.
    /// </summary>
    public async Task<DocumentChangeSet> InlineMethodAsync(FilePathWrapper filePath, string methodName, string? containerName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException($"Failed to get syntax root for '{filePath}'.");
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        var inContainer = SyntaxTargetResolver.FilterByContainingTypeStrict(
            SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken).Where(c => c.Kind == CandidateKind.Method).ToList(), containerName);
        // An interface declaration has no body to inline; narrow to the concrete declarations when any exist.
        var inlinable = inContainer.Where(c => c.Node.Parent is not InterfaceDeclarationSyntax).ToList();
        var candidates = inlinable.Count > 0 ? inlinable : inContainer;
        if (candidates.Count == 0 || semanticModel == null)
        {
            var containerNote = candidates.Count == 0 && !string.IsNullOrWhiteSpace(containerName) && root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == methodName)
                ? $" It is declared in the file, but not in container '{containerName}'."
                : string.Empty;
            var detail = candidates.Count == 0 ? DeclarationNotFound.Describe("method", nameof(methodName), methodName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), filePath.ToString()) : null;
            throw new NotFoundException($"Method '{methodName}' not found in '{filePath}'." + containerNote + (detail is null ? string.Empty : " " + detail.Message), MissingTargetKinds.Method, methodName) { Facts = detail?.Facts ?? [] };
        }

        var method = (MethodDeclarationSyntax)SyntaxTargetResolver.ResolveBySnippetOrThrow(
            candidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (hintCandidates, matches, failureMode) => SyntaxTargetMessages.BuildInlineHint(hintCandidates, matches, failureMode, sourceText, document.FilePath ?? filePath.ToString(), "method", methodName),
            filePath: document.FilePath ?? filePath.ToString())!.Node;

        ExpressionSyntax? expressionToInline = null;
        if (method.ExpressionBody != null)
        {
            expressionToInline = method.ExpressionBody.Expression;
        }
        else if (method.Body?.Statements.Count == 1 && method.Body.Statements[0] is ReturnStatementSyntax ret)
        {
            expressionToInline = ret.Expression;
        }

        if (expressionToInline == null)
        {
            throw new TargetIneligibleException($"Cannot inline '{methodName}': only expression-body or single-return-statement methods are supported. This method has a complex body with multiple statements.");
        }

        var methodSymbol = semanticModel.GetDeclaredSymbol(method, cancellationToken);
        if (methodSymbol == null)
        {
            throw new InvalidArgumentException($"Cannot inline '{methodName}': failed to resolve semantic symbol.");
        }

        ThrowIfInlineMethodIneligible(methodSymbol);

        // Parameter references inside the template, bound with the DEFINING document's model (ordinal of the parameter they name).
        var expressionTemplate = expressionToInline; // capture once
        var parameterOrdinalById = new Dictionary<IdentifierNameSyntax, int>();
        foreach (var identifier in expressionTemplate.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (semanticModel.GetSymbolInfo(identifier, cancellationToken).Symbol is IParameterSymbol parameter
                && SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, methodSymbol))
            {
                parameterOrdinalById[identifier] = parameter.Ordinal;
            }
        }

        // The template's other names (fields, statics, types needing a using...) as bound in the defining document; every call site must see them mean the same thing.
        var (templateNames, qualifiedTemplateMembers, thisDependency) = CollectInlineTemplateNames(expressionTemplate, semanticModel, methodSymbol, parameterOrdinalById, cancellationToken);

        // Find ALL references across the solution grouped by document
        var references = await SymbolFinder.FindReferencesAsync(methodSymbol, solution, cancellationToken);
        var byDocument = references.SelectMany(r => r.Locations).Where(l => l.Document.FilePath != null).GroupBy(l => l.Document.Id).ToDictionary(g => g.Key, g => g.ToList());
        var updatedRoots = new Dictionary<DocumentId, SyntaxNode>();

        // Pass 1: plan every call site (invocation -> argument index per parameter ordinal) and refuse before any change set exists.
        var plannedSites = new Dictionary<DocumentId, List<(InvocationExpressionSyntax Invocation, Dictionary<int, int> ArgumentIndexByOrdinal)>>();
        foreach (var (docId, locations) in byDocument)
        {
            var doc = solution.GetDocument(docId);
            if (doc?.FilePath == null)
            {
                continue;
            }

            var docRoot = await doc.GetSyntaxRootAsync(cancellationToken);
            var docModel = await doc.GetSemanticModelAsync(cancellationToken);
            if (docRoot == null || docModel == null)
            {
                continue;
            }

            var sites = new List<(InvocationExpressionSyntax Invocation, Dictionary<int, int> ArgumentIndexByOrdinal)>();
            foreach (var location in locations)
            {
                var token = docRoot.FindToken(location.Location.SourceSpan.Start);
                var referenceNode = token.Parent;
                if (referenceNode == null || referenceNode.IsPartOfStructuredTrivia())
                {
                    continue; // e.g. a cref in a doc comment: nothing to replace
                }

                // A reference must be the callee of an invocation of this very method; method groups, nameof and
                // conditional access (a?.M(x)) cannot be replaced by the expression.
                var invocation = referenceNode.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstInOrderOrDefault();
                if (invocation == null
                    || !invocation.Expression.Span.Contains(token.Span)
                    || invocation.Expression is MemberBindingExpressionSyntax
                    || docModel.GetOperation(invocation, cancellationToken) is not Microsoft.CodeAnalysis.Operations.IInvocationOperation invocationOperation
                    || !SymbolEqualityComparer.Default.Equals(invocationOperation.TargetMethod.OriginalDefinition, methodSymbol))
                {
                    throw new TargetIneligibleException($"Cannot inline '{methodName}': a reference to it in '{Path.GetFileName(doc.FilePath)}' is not a plain call (method group, nameof or conditional access).");
                }

                var argumentIndexByOrdinal = new Dictionary<int, int>();
                foreach (var argument in invocationOperation.Arguments)
                {
                    if (argument.ArgumentKind != Microsoft.CodeAnalysis.Operations.ArgumentKind.Explicit
                        || argument.Parameter == null
                        || argument.Syntax is not ArgumentSyntax argumentSyntax)
                    {
                        throw new TargetIneligibleException($"Cannot inline '{methodName}': a call in '{Path.GetFileName(doc.FilePath)}' passes an argument that is not an explicit argument.");
                    }

                    argumentIndexByOrdinal[argument.Parameter.Ordinal] = invocation.ArgumentList.Arguments.IndexOf(argumentSyntax);
                }

                // Only identifiers and literals may be duplicated or dropped; any other argument could change side effects or cost.
                foreach (var parameter in methodSymbol.Parameters)
                {
                    if (!argumentIndexByOrdinal.TryGetValue(parameter.Ordinal, out var argumentIndex) || argumentIndex < 0)
                    {
                        throw new TargetIneligibleException($"Cannot inline '{methodName}': a call in '{Path.GetFileName(doc.FilePath)}' has no argument for parameter '{parameter.Name}'.");
                    }

                    var useCount = parameterOrdinalById.Values.Count(ordinal => ordinal == parameter.Ordinal);
                    var argumentExpression = invocation.ArgumentList.Arguments[argumentIndex].Expression;
                    if (useCount != 1 && argumentExpression is not (IdentifierNameSyntax or LiteralExpressionSyntax))
                    {
                        throw new TargetIneligibleException($"Cannot inline '{methodName}': parameter '{parameter.Name}' is used {useCount} times in the method but a call in '{Path.GetFileName(doc.FilePath)}' passes the non-trivial argument '{argumentExpression}'; only an identifier or literal argument can be duplicated or dropped.");
                    }
                }

                if (sites.All(s => s.Invocation != invocation))
                {
                    ThrowIfInlinedNamesDoNotRebind(methodName, expressionTemplate, parameterOrdinalById, templateNames, qualifiedTemplateMembers, thisDependency, invocation, argumentIndexByOrdinal, docModel, Path.GetFileName(doc.FilePath));
                    sites.Add((invocation, argumentIndexByOrdinal));
                }
            }

            if (sites.Count > 0)
            {
                plannedSites[docId] = sites;
            }
        }

        // Pass 2: replace each call with the per-site expression (Pass 1 already refused any site where the template's names would not keep their meaning).
        foreach (var (docId, sites) in plannedSites)
        {
            var docRoot = await solution.GetDocument(docId)!.GetSyntaxRootAsync(cancellationToken);
            var siteByInvocation = sites.ToDictionary(s => s.Invocation, s => s.ArgumentIndexByOrdinal);

            // The inlined expression is the only changed node and the only one formatted; the rest of the file keeps its text.
            updatedRoots[docId] = docRoot!.ReplaceNodes(
                sites.Select(s => s.Invocation),
                (original, rewritten) => ParenthesizeInlinedExpressionForContext(
                        SubstituteInlinedArguments(expressionTemplate, parameterOrdinalById, siteByInvocation[original], rewritten), original)
                    .WithTriviaFrom(original).WithAdditionalAnnotations(Formatter.Annotation));
        }

        // Remove the method declaration from the defining document, on top of its inlined call sites when it has any.
        // Call-site replacement adds no method declarations, so the resolved method's ordinal among the document's methods is stable.
        var methodOrdinal = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToList().IndexOf(method);
        var definingRoot = updatedRoots.TryGetValue(document.Id, out var inlinedDefiningRoot) ? inlinedDefiningRoot : root;
        var methodToRemove = definingRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().ElementAtOrDefault(methodOrdinal);
        if (methodToRemove != null)
        {
            updatedRoots[document.Id] = RemoveMemberDeclaration(definingRoot, methodToRemove);
        }

        var result = new DocumentChangeSet();
        foreach (var (docId, updatedRoot) in updatedRoots)
        {
            var doc = solution.GetDocument(docId)!;
            result[doc.FilePath!] = await RoslynFormattingHelper.FormatAnnotatedTextAsync(doc, updatedRoot, await _workspaceManager.ResolveEolAsync(doc, cancellationToken), cancellationToken);
        }

        return result;
    }

    [Obsolete("No production caller. Check how it picks its target before wiring it up.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentChangeSet> ConvertTupleToClassAsync(FilePathWrapper filePath, string methodName, string newClassName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var methodNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList() ?? new System.Collections.Generic.List<MethodDeclarationSyntax>(), "Method", methodName) ?? throw DeclarationNotFound.NotFound($"Method '{methodName}' not found in type.", "method", nameof(methodName), methodName, root?.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Method, methodName);
        if (methodNode.ReturnType is not TupleTypeSyntax tupleType)
        {
            throw new TargetIneligibleException("Method does not return a named tuple.");
        }

        var properties = new List<PropertyDeclarationSyntax>();
        foreach (var element in tupleType.Elements)
        {
            var name = element.Identifier.Text;
            if (string.IsNullOrEmpty(name))
            {
                name = "Item" + (properties.Count + 1);
            }

            var prop = SyntaxFactory.PropertyDeclaration(element.Type, char.ToUpper(name[0]) + name.Substring(1)).AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword)).AddAccessorListAccessors(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)), SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)));
            properties.Add(prop);
        }

        var newClass = SyntaxFactory.ClassDeclaration(newClassName).AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword)).AddMembers(properties.ToArray());
        var ns = methodNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        var classRoot = SyntaxFactory.CompilationUnit().WithUsings(root!.Usings);
        if (ns != null)
        {
            var newNs = ns is FileScopedNamespaceDeclarationSyntax ? SyntaxFactory.FileScopedNamespaceDeclaration(ns.Name) : (BaseNamespaceDeclarationSyntax)SyntaxFactory.NamespaceDeclaration(ns.Name);
            classRoot = classRoot.AddMembers(newNs.AddMembers(newClass));
        }
        else
        {
            classRoot = classRoot.AddMembers(newClass);
        }

        // The method keeps its formatting; only the replaced return type is formatted. classRoot is a new file that embeds
        // existing code (the source's using directives and the tuple element types, comments included, such as a trailing
        // comment on a using or "int /* id */ Id"): those nodes are left byte-exact and only the synthesized structure is
        // formatted.
        var newMethodNode = methodNode.WithReturnType(SyntaxFactory.ParseTypeName(newClassName).WithTriviaFrom(methodNode.ReturnType).WithAdditionalAnnotations(Formatter.Annotation));
        var updatedRoot = root.ReplaceNode(methodNode, newMethodNode);
        return new DocumentChangeSet
        {
            {
                filePath,
                await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, updatedRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
            },
            {
                Path.Combine(Path.GetDirectoryName(filePath)!, $"{newClassName}.cs"),
                await RoslynFormattingHelper.FormatNewRootKeepingTriviaAsync(document, classRoot, n => n is not (UsingDirectiveSyntax or TypeSyntax { Parent: PropertyDeclarationSyntax }), await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
            }
        };
    }

    [Obsolete("No production caller. Check how it picks its target before wiring it up.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentChangeSet> ChangePropertyTypeAsync(FilePathWrapper filePath, string className, string propertyName, string newType, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", className);
        var propNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(classNode?.Members.OfType<PropertyDeclarationSyntax>().Where(p => p.Identifier.Text == propertyName).ToList() ?? new System.Collections.Generic.List<PropertyDeclarationSyntax>(), "Property", propertyName);
        if (classNode == null)
        {
            throw DeclarationNotFound.NotFound($"Class '{className}' not found.", "class", nameof(className), className, root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Class, className);
        }
        if (propNode == null)
        {
            throw DeclarationNotFound.NotFound($"Property '{propertyName}' not found in class '{className}'.", "property", nameof(propertyName), propertyName, root?.DescendantNodes().OfType<PropertyDeclarationSyntax>().Select(p => p.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Property, propertyName);
        }

        var newPropNode = propNode.WithType(SyntaxFactory.ParseTypeName(newType).WithTrailingTrivia(SyntaxFactory.Space));
        var newRoot = root!.ReplaceNode(propNode, newPropNode);
        var updatedSolution = solution.WithDocumentSyntaxRoot(document.Id, newRoot);
        var changes = new DocumentChangeSet();
        foreach (var docId in updatedSolution.GetChanges(solution).GetProjectChanges().SelectMany(pc => pc.GetChangedDocuments()))
        {
            var doc = updatedSolution.GetDocument(docId)!;
            var text = await doc.GetTextAsync(cancellationToken);
            changes[doc.FilePath!] = text.ToString();
        }

        return changes;
    }

    /// <summary>
    /// The type text for a property generated from an anonymous-object member: the member's semantic type, written relative
    /// to the position of the anonymous expression (the new file repeats the source's usings and namespace), or "object"
    /// when the type is unknown or cannot be named in a new file (error, anonymous, type parameter, void, pointer).
    /// </summary>
    private static string AnonymousMemberTypeName(ITypeSymbol? type, SemanticModel? semanticModel, int position)
    {
        return type is null || semanticModel is null || !CanBeDeclared(type) ? "object" : type.ToMinimalDisplayString(semanticModel, position);

        static bool CanBeDeclared(ITypeSymbol symbol) => symbol switch
        {
            IErrorTypeSymbol => false,
            IArrayTypeSymbol array => CanBeDeclared(array.ElementType),
            INamedTypeSymbol named => !named.IsAnonymousType && named.SpecialType != SpecialType.System_Void && named.TypeArguments.All(CanBeDeclared),
            _ => false,
        };
    }

    /// <summary>
    /// The PascalCase property name for an anonymous-object member: the explicit name, else the name the compiler infers
    /// from the initializer (x, this.x, a.b, a?.b), else a positional placeholder (an unnamed non-inferable member is a
    /// compile error in the source anyway).
    /// </summary>
    private static string AnonymousMemberPropertyName(AnonymousObjectMemberDeclaratorSyntax member, int index)
    {
        var name = member.NameEquals?.Name.Identifier.ValueText ?? InferredName(member.Expression) ?? ("Prop" + (index + 1));
        return char.ToUpperInvariant(name[0]) + name.Substring(1);

        static string? InferredName(ExpressionSyntax expression) => expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            ConditionalAccessExpressionSyntax conditional => InferredName(conditional.WhenNotNull),
            _ => null,
        };
    }

    public async Task<DocumentChangeSet> ConvertAnonymousToNamedAsync(FilePathWrapper filePath, string newClassName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        // Only outermost anonymous objects count: one nested inside another converts with its outer one.
        var anonTypes = root?.DescendantNodes().OfType<AnonymousObjectCreationExpressionSyntax>().Where(a => !a.Ancestors().OfType<AnonymousObjectCreationExpressionSyntax>().Any()).ToList() ?? new System.Collections.Generic.List<AnonymousObjectCreationExpressionSyntax>();
        if (anonTypes.Count > 1)
        {
            // NOTE: several anonymous objects are refused because the tool has no parameter that selects one.
            var lines = string.Join(", ", anonTypes.Select(a => a.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
            throw new AmbiguousTargetException($"{Path.GetFileName(filePath)} holds {anonTypes.Count} anonymous object creations (lines {lines}); ConvertAnonymousToNamed takes no parameter that selects one, so nothing was changed.");
        }

        var anonType = anonTypes.FirstInOrderOrDefault() ?? throw new NotFoundException("Anonymous type not found.", MissingTargetKinds.Expression);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);

        // One property per member, typed from the member's initializer (object only when the type cannot be named in a new
        // file), and the matching "Name = expression" assignment for the object initializer that replaces the anonymous one.
        var properties = new List<PropertyDeclarationSyntax>();
        var initializerItems = new List<SyntaxNodeOrToken>();
        for (var i = 0; i < anonType.Initializers.Count; i++)
        {
            var member = anonType.Initializers[i];
            var propertyName = AnonymousMemberPropertyName(member, i);
            var typeName = AnonymousMemberTypeName(semanticModel?.GetTypeInfo(member.Expression, cancellationToken).Type, semanticModel, anonType.SpanStart);
            properties.Add(SyntaxFactory.PropertyDeclaration(SyntaxFactory.ParseTypeName(typeName), propertyName).AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword)).AddAccessorListAccessors(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)), SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken))));

            // The member's own trivia (comments, line breaks) moves onto the assignment.
            ExpressionSyntax assignment;
            if (member.NameEquals is { } nameEquals)
            {
                assignment = SyntaxFactory.AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, SyntaxFactory.IdentifierName(SyntaxFactory.Identifier(propertyName).WithTriviaFrom(nameEquals.Name.Identifier)), nameEquals.EqualsToken, member.Expression);
            }
            else
            {
                assignment = SyntaxFactory.AssignmentExpression(
                    SyntaxKind.SimpleAssignmentExpression,
                    SyntaxFactory.IdentifierName(SyntaxFactory.Identifier(propertyName).WithLeadingTrivia(member.Expression.GetLeadingTrivia()).WithTrailingTrivia(SyntaxFactory.Space)),
                    SyntaxFactory.Token(SyntaxKind.EqualsToken).WithTrailingTrivia(SyntaxFactory.Space),
                    member.Expression.WithLeadingTrivia(SyntaxTriviaList.Empty));
            }

            initializerItems.Add(assignment);
            if (i < anonType.Initializers.SeparatorCount)
            {
                initializerItems.Add(anonType.Initializers.GetSeparator(i));
            }
        }

        var newClass = SyntaxFactory.ClassDeclaration(newClassName).AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword)).AddMembers(properties.ToArray());

        // new { ... } -> new ClassName { ... }: the braces, separators and surrounding trivia of the anonymous expression are
        // kept; the class name takes the trailing trivia of the "new" keyword so a brace on the next line stays there.
        var initializer = SyntaxFactory.InitializerExpression(SyntaxKind.ObjectInitializerExpression, anonType.OpenBraceToken, SyntaxFactory.SeparatedList<ExpressionSyntax>(initializerItems), anonType.CloseBraceToken);
        var typeNameSyntax = SyntaxFactory.IdentifierName(SyntaxFactory.Identifier(newClassName)).WithTrailingTrivia(anonType.NewKeyword.TrailingTrivia).WithAdditionalAnnotations(Formatter.Annotation);
        var creation = SyntaxFactory.ObjectCreationExpression(anonType.NewKeyword.WithTrailingTrivia(SyntaxFactory.Space), typeNameSyntax, null, initializer);
        var updatedRoot = root!.ReplaceNode(anonType, creation);

        // The new file repeats the source's usings and namespace so the type names written relative to the anonymous
        // expression resolve the same way in it.
        var ns = anonType.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
        var classRoot = SyntaxFactory.CompilationUnit().WithUsings(root.Usings);
        if (ns != null)
        {
            var newNs = ns is FileScopedNamespaceDeclarationSyntax ? SyntaxFactory.FileScopedNamespaceDeclaration(ns.Name) : (BaseNamespaceDeclarationSyntax)SyntaxFactory.NamespaceDeclaration(ns.Name);
            classRoot = classRoot.AddMembers(newNs.AddMembers(newClass));
        }
        else
        {
            classRoot = classRoot.AddMembers(newClass);
        }

        return new DocumentChangeSet
        {
            {
                filePath,
                await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, updatedRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
            },
            {
                Path.Combine(Path.GetDirectoryName(filePath)!, $"{newClassName}.cs"),
                await RoslynFormattingHelper.FormatNewRootKeepingTriviaAsync(document, classRoot, n => n is not UsingDirectiveSyntax, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
            }
        };
    }
}