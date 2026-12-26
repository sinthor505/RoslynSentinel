using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic.TypeFiles;

public record UsingDirectiveInfo(string Name, bool IsStatic, string? Alias);
/// <summary>Where a residual mention of a renamed symbol sits; precedence is PathLike, then NonSource, then (for .cs) Comment/String/Code.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ResidualBucket
{
    /// <summary>In a .cs file, outside comments and string-like literals.</summary>
    Code,
    /// <summary>In a .cs comment, including structured doc comments.</summary>
    Comment,
    /// <summary>In a .cs string, char, interpolated-string-text, raw-string or utf8 literal token.</summary>
    String,
    /// <summary>Immediately followed by '/' or '\' (a folder or file path); any file type.</summary>
    PathLike,
    /// <summary>In a non-.cs file (project, props, json, md, ps1, sln).</summary>
    NonSource
}
/// <summary>MatchColumn is the 0-based index of the match inside the trimmed <paramref name="LineText"/> (0 when unknown).</summary>
public record ResidualMention(FilePathWrapper FilePath, int LineNumber, string LineText, ResidualBucket Bucket = ResidualBucket.Code, int MatchColumn = 0);
public record RenameSymbolResult(string OldName, string NewName, DocumentChangeSet PendingChanges, string? Error = null, SymbolHandle? UpdatedHandle = null, List<ResidualMention>? ResidualMentions = null) : IOperationResult
{
    /// <summary>The same-position parameters on related members that a parameter rename also covered; empty for every other rename.</summary>
    public IReadOnlyList<ParameterCounterpart> Counterparts { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    // The only Error the rename sets is a refusal (the symbol is not declared in editable source), never an internal fault.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.TargetIneligible : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;

}

// TODO: grab-bag, rename and extraction members belong in Rename/Extraction (proposal_engines_basic_regrouping.md)
public class BasicRefactoringEngine
{
    private readonly ILogger<BasicRefactoringEngine> _logger;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SentinelConfiguration _config;
    public BasicRefactoringEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
        _logger = new NullLogger<BasicRefactoringEngine>();
        _config = new SentinelConfiguration();
    }

    public BasicRefactoringEngine(IWorkspaceManager workspaceManager, ILogger<BasicRefactoringEngine> logger, SentinelConfiguration config)
    {
        _logger = logger;
        _workspaceManager = workspaceManager;
        _config = config;
    }

    // DEAD CODE (owner decision 2026-10-22): FormatDocumentAsync has no production caller; it is kept only for tests.
    // Do not re-investigate, re-raise in reviews, or delete it without the owner's go-ahead.
    public async Task<DocumentEditResult> FormatDocumentAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var formatted = await Formatter.FormatAsync(document, null, cancellationToken);
        var formattedText = (await formatted.GetTextAsync(cancellationToken)).ToString();
        var currentText = (await document.GetTextAsync(cancellationToken)).ToString();
        if (string.Equals(formattedText, currentText, StringComparison.Ordinal))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                UpdatedText = currentText,
                FilePath = filePath
            };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = formattedText
        };
    }

    private async Task<DocumentChangeSet> MoveAllTypesToFilesForDocumentAsync(Document document, CancellationToken cancellationToken = default)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (root == null)
        {
            return new DocumentChangeSet();
        }

        var allTypes = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(t => t.Parent is CompilationUnitSyntax || t.Parent is BaseNamespaceDeclarationSyntax).ToList();
        if (allTypes.Count <= 1)
        {
            return new DocumentChangeSet();
        }

        var fileBaseName = Path.GetFileNameWithoutExtension(document.FilePath ?? document.Name);
        // allTypes[0] is safe: the allTypes.Count <= 1 return above leaves at least two.
        var primaryType = allTypes.FirstInOrderOrDefault(t => t.Identifier.Text == fileBaseName) ?? allTypes[0];
        var typesToMove = allTypes.Where(t => t != primaryType).ToList();
        if (typesToMove.Count == 0)
        {
            return new DocumentChangeSet();
        }

        var changes = new DocumentChangeSet();
        var sourceText = await document.GetTextAsync(cancellationToken);
        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        var sourceDirectory = Path.GetDirectoryName(document.FilePath) ?? "";
        // Refuse before any change is built: two moved types that map to one file would overwrite each other.
        var newPathOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // The trimmed source file keeps the primary type, so a moved type mapping onto it would be lost.
            [document.FilePath ?? document.Name] = primaryType.Identifier.Text,
        };
        foreach (var typeNode in typesToMove)
        {
            var candidatePath = string.IsNullOrEmpty(sourceDirectory) ? $"{typeNode.Identifier.Text}.cs" : Path.Combine(sourceDirectory, $"{typeNode.Identifier.Text}.cs");
            if (newPathOwners.TryGetValue(candidatePath, out var firstTypeName))
            {
                throw new TargetIneligibleException($"Cannot move types: '{firstTypeName}' and '{typeNode.Identifier.Text}' both map to '{candidatePath}'. Nothing was written.");
            }

            newPathOwners[candidatePath] = typeNode.Identifier.Text;
        }

        var updatedRoot = SplitFileRewriter.RemoveOrphanedRegionDirectives(SplitFileRewriter.RemoveTypesKeepingDetachedComments(root, typesToMove, document.Project.ParseOptions));
        // All new files join the trimmed original before any usings are bound, so each moved type is declared exactly once.
        var splitProject = document.WithSyntaxRoot(updatedRoot).Project;
        var splitDocuments = new List<(string Path, DocumentId Id)>();
        foreach (var typeNode in typesToMove)
        {
            var ns = typeNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault();
            var (newRoot, cleanTypeNode) = SplitFileRewriter.BuildSplitFileRoot(root, typeNode);
            if (ns != null)
            {
                var cleanNsName = SyntaxFactory.ParseName(ns.Name.ToString());
                var newNs = ns is FileScopedNamespaceDeclarationSyntax ? (BaseNamespaceDeclarationSyntax)SyntaxFactory.FileScopedNamespaceDeclaration(cleanNsName) : SyntaxFactory.NamespaceDeclaration(cleanNsName);
                newRoot = newRoot.AddMembers(newNs.AddMembers(cleanTypeNode));
            }
            else
            {
                newRoot = newRoot.AddMembers(cleanTypeNode);
            }

            var typeName = typeNode.Identifier.Text;
            var newPath = string.IsNullOrEmpty(sourceDirectory) ? $"{typeName}.cs" : Path.Combine(sourceDirectory, $"{typeName}.cs");
            var addedDocument = splitProject.AddDocument($"{typeName}.cs", newRoot);
            splitProject = addedDocument.Project;
            splitDocuments.Add((newPath, addedDocument.Id));
        }

        foreach (var (newPath, documentId) in splitDocuments)
        {
            var newDoc = await SplitFileRewriter.RemoveUnusedUsingsAsync(splitProject.GetDocument(documentId)!, cancellationToken);
            var formattedNewDoc = await RoslynFormattingHelper.FormatWholeDocumentAsync(newDoc, eol, sourceText, cancellationToken);
            var newText = (await formattedNewDoc.GetTextAsync(cancellationToken)).ToString();
            // The scaffolded file must end with exactly one EOL, in the resolved line ending (the formatter drops it).
            changes[newPath] = newText.EndsWith('\n') ? newText : newText + eol;
        }

        changes[document.FilePath ?? document.Name] = updatedRoot.ToFullString();
        return changes;
    }

    private static ProposedChange ProposeSplit(DocumentChangeSet changes) => new()
    {
        // An empty set means every type already has its own file.
        Outcome = changes.Count == 0 ? EditOutcome.AlreadyInTargetState : EditOutcome.Modified,
        Changes = changes
    };

    public async Task<ProposedChange> MoveAllTypesToFilesAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        return ProposeSplit(await MoveAllTypesToFilesForDocumentAsync(document, cancellationToken));
    }

    public async Task<ProposedChange> MoveAllTypesToFilesInProjectAsync(string projectName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var project = ProjectLookup.FindProject(solution, projectName, ignoreCase: true) ?? throw ProjectLookup.NotFound(projectName, solution);
        var allChanges = new DocumentChangeSet();
        foreach (var document in project.Documents.Where(d => d.FilePath?.EndsWith(".cs") == true))
        {
            foreach (var kvp in await MoveAllTypesToFilesForDocumentAsync(document, cancellationToken))
            {
                allChanges[kvp.Key] = kvp.Value;
            }
        }

        return ProposeSplit(allChanges);
    }

    public async Task<ProposedChange> MoveAllTypesToFilesInSolutionAsync(CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var allChanges = new DocumentChangeSet();
        foreach (var document in solution.Projects.SelectMany(p => p.Documents).Where(d => d.FilePath?.EndsWith(".cs") == true))
        {
            foreach (var kvp in await MoveAllTypesToFilesForDocumentAsync(document, cancellationToken))
            {
                allChanges[kvp.Key] = kvp.Value;
            }
        }

        return ProposeSplit(allChanges);
    }

    public async Task<RenameSymbolResult> RenameSymbolAsync(SymbolHandle handle, ISymbol symbol, string newName, CancellationToken cancellationToken = default, bool renameCounterparts = false)
    {
        static RenameSymbolResult Err(string msg, string n) => new("", n, new DocumentChangeSet(), msg);
        if (!symbol.Locations.Any(l => l.IsInSource))
        {
            return Err("Symbol is not defined in editable source. Rename is not available.", newName);
        }

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var oldName = symbol.Name;
        // A namespace is scanned by its full old qualified name (computed before the rename); everything else by simple name.
        var isNamespaceRename = symbol is INamespaceSymbol;
        var residualScanName = isNamespaceRename ? symbol.ToDisplayString() : oldName;
        // RenameInComments/RenameInStrings are deliberately left false: Roslyn's renamer would
        // otherwise rewrite any comment/string-literal token containing the old identifier as a
        // substring, even when it is not a genuine symbol reference (see
        // docs/current/blockers/blocking_error_renamesymbol_corrupts_unrelated_string_literals.md).
        var renameOptions = new Microsoft.CodeAnalysis.Rename.SymbolRenameOptions
        {
            RenameInComments = false,
            RenameInStrings = false,
        };
        // Placement: the counterpart logic lives in ParameterRenameCascade; this class only dispatches to it.
        Solution updated;
        IReadOnlyList<ParameterCounterpart> counterparts = [];
        if (renameCounterparts && symbol is IParameterSymbol parameter)
        {
            var cascade = await ParameterRenameCascade.RenameWithCounterpartsAsync(solution, parameter, newName, renameOptions, cancellationToken);
            updated = cascade.Solution;
            counterparts = cascade.Counterparts;
        }
        else
        {
            updated = await Microsoft.CodeAnalysis.Rename.Renamer.RenameSymbolAsync(solution, symbol, renameOptions, newName, cancellationToken);
        }

        var pendingChanges = new DocumentChangeSet();
        foreach (var pc in updated.GetChanges(solution).GetProjectChanges())
        {
            foreach (var docId in pc.GetChangedDocuments())
            {
                var newDoc = updated.GetDocument(docId)!;
                var filePth = new FilePathWrapper(newDoc.FilePath ?? newDoc.Name, _workspaceManager.GetSolutionRoot());
                pendingChanges[filePth] = (await newDoc.GetTextAsync(cancellationToken)).ToString();
            }
        }

        // Per-file diffs are not computed here -> the caller (RefactoringStructuralTools.RenameSymbol)
        // gets them from ValidateAndApplyAsync's returnDiff option, which builds them via the
        // canonical DiffEngine.CreateDiff. This used to duplicate that with a second, weaker
        // lockstep diff (ComputeRenameHunks); removed as part of the diff-logic consistency fix
        // (docs/current/codebase-consistency-audit-v1.md #3).
        // A namespace has no declared-symbol node whose token equals newName (its name is a QualifiedName, which
        // GetDeclaredSymbol does not map), so TryResolveUpdatedHandleAsync would always return null; the new id is
        // simply the parent namespace plus the new last segment.
        var updatedHandle = symbol is INamespaceSymbol renamedNamespace
            ? new SymbolHandle(handle.ProjectName, "N:" + (renamedNamespace.ContainingNamespace is { IsGlobalNamespace: false } parentNamespace ? parentNamespace.ToDisplayString() + "." : "") + newName)
            // A symbol without a doc-comment id (parameter, local) has no handle; the token scan would return a same-named neighbour's.
            : symbol.GetDocumentationCommentId() is null
                ? null
                : await TryResolveUpdatedHandleAsync(handle, symbol, solution, updated, newName, cancellationToken);
        var residualMentions = await FindResidualMentionsAsync(solution, updated, symbol, residualScanName, isNamespaceRename, cancellationToken);
        return new RenameSymbolResult(oldName, newName, pendingChanges, null, updatedHandle, residualMentions) { Counterparts = counterparts };
    }

    /// <summary>
    /// Post-rename scan for leftover mentions Roslyn's rename did not rewrite, delegated to
    /// <see cref="ResidualMentionScanner"/>. Scanned: the project .cs documents of <paramref name="updated"/> minus
    /// generated ones (obj/bin/Worktree paths, .g.cs/.g.i.cs/.designer.cs/.AssemblyInfo.cs/.AssemblyAttributes.cs
    /// names, "auto-generated" headers), plus non-source files under the solution root with extension
    /// .csproj, .props, .targets, .json, .md, .ps1, .slnx or .sln (skipping bin, obj, .git, .roslynsentinel,
    /// Worktree and node_modules directories). <paramref name="name"/> is the simple name for a non-namespace
    /// (whole-word match) or the full old qualified name for a namespace (dotted-token match: not the tail of a longer
    /// qualified name, not followed by an identifier char, a following ".Sub" matches). Each mention carries a
    /// <see cref="ResidualBucket"/> (PathLike, NonSource, Comment, String, Code). RenameInComments/RenameInStrings stay
    /// off (see RenameSymbolAsync), so comment and string-literal text is never rewritten by the rename itself.
    /// A local, or a lambda or local-function parameter, cannot be mentioned outside its enclosing member, so only that
    /// member of the declaring document is scanned.
    /// </summary>
    private async Task<List<ResidualMention>> FindResidualMentionsAsync(Solution original, Solution updated, ISymbol symbol, string name, bool isNamespace, CancellationToken cancellationToken)
    {
        var isMemberScoped = symbol is ILocalSymbol
            or IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction } };
        if (isMemberScoped)
        {
            var location = symbol.Locations.First(l => l.IsInSource);
            var originalRoot = await location.SourceTree!.GetRootAsync(cancellationToken);
            var originalMember = originalRoot.FindToken(location.SourceSpan.Start).Parent!.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstInOrder();
            var document = updated.GetDocument(original.GetDocumentId(location.SourceTree)!)!;
            var updatedRoot = (await document.GetSyntaxRootAsync(cancellationToken))!;
            // The member's own start does not move: every rewritten token is inside it. A top-level statement's locals
            // are visible to the other top-level statements, so there the whole file is the scope.
            var scope = originalMember is GlobalStatementSyntax
                ? updatedRoot.FullSpan
                : updatedRoot.FindToken(originalMember.SpanStart).Parent!.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstInOrder().FullSpan;
            return await ResidualMentionScanner.ScanAsync(document, scope, _workspaceManager.GetSolutionRoot(), name, cancellationToken);
        }

        // A method parameter shares its name with unrelated symbols across the solution; code that binds is not a leftover.
        return await ResidualMentionScanner.ScanAsync(updated, _workspaceManager.GetSolutionRoot(), name, isNamespace, dropBoundCodeHits: symbol is IParameterSymbol, cancellationToken);
    }

    private static async Task<SymbolHandle?> TryResolveUpdatedHandleAsync(SymbolHandle handle, ISymbol originalSymbol, Solution originalSolution, Solution updatedSolution, string newName, CancellationToken cancellationToken = default)
    {
        try
        {
            var originalLocation = originalSymbol.Locations.FirstOrDefault(l => l.IsInSource);
            if (originalLocation is null)
            {
                return null;
            }

            // Looked up in the original solution: the renamed document has a new tree, which the old tree does not map to.
            var docId = originalSolution.GetDocumentId(originalLocation.SourceTree!);
            if (docId is null)
            {
                return null;
            }

            var updatedDoc = updatedSolution.GetDocument(docId);
            if (updatedDoc is null)
            {
                return null;
            }

            var updatedRoot = await updatedDoc.GetSyntaxRootAsync(cancellationToken);
            var updatedModel = await updatedDoc.GetSemanticModelAsync(cancellationToken);
            if (updatedRoot is null || updatedModel is null)
            {
                return null;
            }

            // A rename adds and removes no declarations, so the renamed one is the same-numbered node of its syntax kind.
            var originalRoot = await originalLocation.SourceTree!.GetRootAsync(cancellationToken);
            var originalNode = originalRoot.FindToken(originalLocation.SourceSpan.Start).Parent;
            if (originalNode is null)
            {
                return null;
            }

            var ordinal = originalRoot.DescendantNodes().Where(n => n.RawKind == originalNode.RawKind).TakeWhile(n => n != originalNode).Count();
            var renamedNode = updatedRoot.DescendantNodes().Where(n => n.RawKind == originalNode.RawKind).Skip(ordinal).FirstInOrderOrDefault();
            if (renamedNode is null || updatedModel.GetDeclaredSymbol(renamedNode, cancellationToken) is not { } declaredSymbol || declaredSymbol.Name != newName.TrimStart('@'))
            {
                return null;
            }

            var newDocCommentId = declaredSymbol.GetDocumentationCommentId();
            return newDocCommentId is null ? null : new SymbolHandle(handle.ProjectName, newDocCommentId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> ConvertIndexerToMethodAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var indexer = root?.DescendantNodes().OfType<IndexerDeclarationSyntax>().FirstInOrderOrDefault();
        if (indexer == null)
        {
            throw DeclarationNotFound.NoneDeclared("Indexer not found.", "indexer", filePath.ToString(), MissingTargetKinds.Property);
        }

        var blockBody = indexer.AccessorList?.Accessors.ExactlyOneOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration))?.Body;
        var arrowExpr = indexer.ExpressionBody?.Expression ?? indexer.AccessorList?.Accessors.ExactlyOneOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration))?.ExpressionBody?.Expression;
        MethodDeclarationSyntax getter;
        if (blockBody != null)
        {
            getter = SyntaxFactory.MethodDeclaration(indexer.Type, "Get").WithModifiers(indexer.Modifiers).WithParameterList(SyntaxFactory.ParameterList(indexer.ParameterList.Parameters)).WithBody(blockBody);
        }
        else if (arrowExpr != null)
        {
            getter = SyntaxFactory.MethodDeclaration(indexer.Type, "Get").WithModifiers(indexer.Modifiers).WithParameterList(SyntaxFactory.ParameterList(indexer.ParameterList.Parameters)).WithExpressionBody(SyntaxFactory.ArrowExpressionClause(arrowExpr)).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
        }
        else
        {
            throw new TargetIneligibleException("Indexer has no get accessor body or expression body to convert.");
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Indexer converted to method.",
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, indexer, getter, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    [Obsolete("No production caller, and it picks its target by first match. Move it to the shared symbol resolver before use.", DiagnosticId = "RSDEAD001")]
    public async Task<DocumentEditResult> ExtractConstantAsync(FilePathWrapper filePath, string contextSnippet, string constantName, string visibility = "private", string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (await document.GetSyntaxRootAsync(cancellationToken))!;
        var text = await document.GetTextAsync(cancellationToken);
        if (!SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var snippetResult))
        {
            var formatted = SnippetErrorFormatter.Build(snippetResult, text, contextSnippet, "contextSnippet");
            throw new InvalidArgumentException(formatted.Message) { Facts = formatted.Facts };
        }

        var snippetMatch = snippetResult.Matches.ExactlyOne();
        var pos = snippetMatch.Start;

        var node = root.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(pos, snippetMatch!.Length));
        var literal = node.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>().FirstInOrderOrDefault() ?? node.AncestorsAndSelf().OfType<LiteralExpressionSyntax>().FirstInOrderOrDefault();
        if (literal == null)
        {
            throw new TargetIneligibleException("Cannot convert: literal not found.");
        }

        var containingType = literal.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault();
        if (containingType == null)
        {
            throw new TargetIneligibleException("Cannot convert: containing type not found.");
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        TypeSyntax constType;
        if (semanticModel != null)
        {
            var typeInfo = semanticModel.GetTypeInfo(literal, cancellationToken);
            constType = typeInfo.Type != null ? SyntaxFactory.ParseTypeName(typeInfo.Type.ToDisplayString()) : SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ObjectKeyword));
        }
        else
        {
            constType = SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ObjectKeyword));
        }

        var accessMod = visibility switch
        {
            "public" => SyntaxKind.PublicKeyword,
            "protected" => SyntaxKind.ProtectedKeyword,
            "internal" => SyntaxKind.InternalKeyword,
            _ => SyntaxKind.PrivateKeyword
        };
        var constDecl = SyntaxFactory.FieldDeclaration(SyntaxFactory.VariableDeclaration(constType).WithVariables(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.VariableDeclarator(constantName).WithInitializer(SyntaxFactory.EqualsValueClause(literal.WithoutTrivia()))))).WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(accessMod), SyntaxFactory.Token(SyntaxKind.ConstKeyword)));
        var literalValue = literal.Token.Text;
        var allLiterals = containingType.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.Token.Text == literalValue).ToList();
        var trackedRoot = root.TrackNodes(new SyntaxNode[] { containingType }.Concat(allLiterals));
        foreach (var lit in allLiterals)
        {
            var current = trackedRoot.GetCurrentNode(lit)!;
            trackedRoot = trackedRoot.ReplaceNode(current, SyntaxFactory.IdentifierName(constantName).WithTriviaFrom(current));
        }

        var currentType = trackedRoot.GetCurrentNode(containingType)!;
        var newType = currentType.WithMembers(((TypeDeclarationSyntax)currentType).Members.Insert(0, constDecl));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, trackedRoot, currentType, newType, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> ExtractLocalVariableAsync(FilePathWrapper filePath, string contextSnippet, string? newVariableName = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (await document.GetSyntaxRootAsync(cancellationToken))!;
        var text = await document.GetTextAsync(cancellationToken);
        if (!SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var snippetResult))
        {
            var formatted = SnippetErrorFormatter.Build(snippetResult, text, contextSnippet, "contextSnippet");
            // ContextHelper's message ("contextSnippet not found"/"ambiguous (N matches)") is
            // necessarily generic -> ContextHelper only sees raw text offsets, it has no symbolName
            // or declaration list to enumerate the way SyntaxTargetResolver's candidate
            // hint does, and this tool has no name argument at all (it targets an expression by its
            // literal text, not a named declaration) -> so there is no candidate set to report here
            // the way there is for the member/type lookups in SyntaxTargetResolver. Name the calls that show real file
            // content as options (facts and options only, no orders), with the request's filePath prefilled.
            var outline = new RoslynSentinel.Engines.Core.NotFound.DeclarationNotFoundHint(RoslynSentinel.Engines.Core.NotFound.DeclarationNotFoundHintKey.NoSimilarName, filePath.ToString());
            throw new InvalidArgumentException(formatted.Message + " lineBefore/lineAfter (the single line immediately before/after) narrow a match to one place.") { Facts = [.. formatted.Facts ?? [], outline] };
        }

        var snippetMatch = snippetResult.Matches.ExactlyOne();
        var pos = snippetMatch.Start;

        // Find the expression that matches the context snippet - use same logic as IntroduceVariableAsync.
        // Comparison is whitespace-collapsed (not raw-trimmed) so a caller who reproduces the exact
        // expression but with different internal spacing (e.g. around operators) still hits this exact
        // path instead of silently falling through to the ambiguous nearest-enclosing-expression guess
        // below -> that fallback exists for a genuinely partial contextSnippet, not a whitespace variant
        // of a complete one.
        var normalizedSnippet = System.Text.RegularExpressions.Regex.Replace(contextSnippet.Trim(), @"\s+", " ");
        var exactMatch = root.DescendantNodes().OfType<ExpressionSyntax>().Where(e => e.SpanStart == pos && System.Text.RegularExpressions.Regex.Replace(e.ToString().Trim(), @"\s+", " ") == normalizedSnippet).FirstInOrderOrDefault();
        // No nearest-enclosing-expression fallback (D21): a snippet that is only part of an expression is
        // refused, listing the whole expressions that start at the match or enclose its first token, so the
        // caller picks one instead of silently extracting a larger expression than it named.
        var expression = exactMatch;
        if (expression == null)
        {
            var landedLine = text.Lines.GetLineFromPosition(pos).LineNumber + 1;
            var wholeExpressions = root.DescendantNodes().OfType<ExpressionSyntax>().Where(e => e.SpanStart == pos).Concat(root.FindToken(pos).Parent?.AncestorsAndSelf().OfType<ExpressionSyntax>() ?? Enumerable.Empty<ExpressionSyntax>()).Select(e => System.Text.RegularExpressions.Regex.Replace(e.ToString().Trim(), @"\s+", " ")).Where(s => s.Length > 0).Distinct().Take(8).Select(s => "'" + (s.Length > 120 ? s.Substring(0, 120) + "..." : s) + "'").ToList();
            var listing = wholeExpressions.Count == 0 ? "No expression starts at or encloses that position." : "Whole expressions at that position: " + string.Join(", ", wholeExpressions) + ".";
            throw new InvalidArgumentException($"contextSnippet was found at line {landedLine} but is not the full text of one expression (it may be part of an expression, span a statement, or cross an expression boundary). {listing} exactExpressionText takes the full text of exactly one expression.");
        }

        // Find the containing method
        var containingMethod = expression.Ancestors().OfType<MethodDeclarationSyntax>().FirstInOrderOrDefault();
        if (containingMethod == null || containingMethod.Body == null)
        {
            throw new TargetIneligibleException("Cannot convert: containing method not found.");
        }

        // Find the containing statement and block
        var containingStatement = expression.Ancestors().OfType<StatementSyntax>().FirstInOrderOrDefault();
        if (containingStatement == null)
        {
            throw new TargetIneligibleException("Cannot convert: containing statement not found.");
        }

        var containingBlock = containingStatement.Parent as BlockSyntax;
        if (containingBlock == null)
        {
            throw new TargetIneligibleException("Cannot convert: containing block not found.");
        }

        // Skip if expression is already a standalone variable declaration
        if (containingStatement is LocalDeclarationStatementSyntax existingDecl && existingDecl.Declaration.Variables.Count == 1 && existingDecl.Declaration.Variables[0].Initializer?.Value?.IsEquivalentTo(expression) == true)
        {
            var existingName = existingDecl.Declaration.Variables[0].Identifier.Text;
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = $"'{existingName}' is already a local variable - nothing to extract.",
                UpdatedText = text.ToString()
            };
        }

        // Skip if expression has potential side effects (method calls, assignments)
        if (HasSideEffects(expression))
        {
            throw new TargetIneligibleException("Cannot convert: expression has potential side effects.");
        }

        // Generate or validate variable name
        var varName = newVariableName;
        if (string.IsNullOrWhiteSpace(varName))
        {
            var baseName = InferVariableName(expression);
            varName = ContextHelper.GetUniqueVariableName(containingMethod.Body, baseName);
        }
        else
        {
            // Check if provided name conflicts
            varName = ContextHelper.GetUniqueVariableName(containingMethod.Body, varName);
        }

        // Infer type from semantic analysis if possible
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        TypeSyntax? inferredType = null;
        if (semanticModel != null)
        {
            var typeInfo = semanticModel.GetTypeInfo(expression, cancellationToken);
            if (typeInfo.Type != null)
            {
                inferredType = SyntaxFactory.ParseTypeName(typeInfo.Type.ToDisplayString());
            }
        }

        // Create variable declaration with 'var' type
        var varDecl = SyntaxFactory.LocalDeclarationStatement(SyntaxFactory.VariableDeclaration(SyntaxFactory.IdentifierName("var")).WithVariables(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.VariableDeclarator(varName).WithInitializer(SyntaxFactory.EqualsValueClause(expression.WithoutTrivia())))));
        // Handle parenthesized expressions - replace outer parens too if the expression is the sole content
        SyntaxNode nodeToReplace = expression;
        if (expression.Parent is ParenthesizedExpressionSyntax parenParent && parenParent.Expression == expression)
        {
            nodeToReplace = parenParent;
        }

        var varRef = SyntaxFactory.IdentifierName(varName).WithTriviaFrom(nodeToReplace);
        // Track all nodes that need to be replaced
        var trackedRoot = root.TrackNodes(new SyntaxNode[] { nodeToReplace, containingStatement, containingBlock });
        // Replace the expression with variable reference
        var newRoot = trackedRoot.ReplaceNode(trackedRoot.GetCurrentNode(nodeToReplace)!, varRef);
        // Get updated statement and block
        var currentStatement = newRoot.GetCurrentNode(containingStatement)!;
        var currentBlock = newRoot.GetCurrentNode(containingBlock)!;
        // Find the index where we insert the variable declaration
        var idx = currentBlock.Statements.IndexOf(currentStatement);
        if (idx < 0)
        {
            throw new TargetIneligibleException("Cannot convert: statement index not found.");
        }

        // Insert variable declaration before the statement
        var newBlock = currentBlock.WithStatements(currentBlock.Statements.Insert(idx, varDecl));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            ExtractedVariableName = varName,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, newRoot, currentBlock, newBlock, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    private static bool HasSideEffects(ExpressionSyntax expression)
    {
        // Check for method calls, assignments, and other side-effect operations
        var descendants = expression.DescendantNodesAndSelf();
        // Method invocations are risky unless they're property getters
        if (descendants.OfType<InvocationExpressionSyntax>().Any())
        {
            return true;
        }

        // Assignment expressions always have side effects
        if (descendants.OfType<AssignmentExpressionSyntax>().Any())
        {
            return true;
        }

        // Pre/post increment/decrement
        if (descendants.OfType<PostfixUnaryExpressionSyntax>().Any())
        {
            return true;
        }

        if (descendants.OfType<PrefixUnaryExpressionSyntax>().Any(p => p.IsKind(SyntaxKind.PreIncrementExpression) || p.IsKind(SyntaxKind.PreDecrementExpression)))
        {
            return true;
        }

        return false;
    }

    private static string InferVariableName(ExpressionSyntax expression)
    {
        // Try to infer a meaningful variable name from the expression
        return expression switch
        {
            // Binary operations: "x + y" -> "sum", "x * y" -> "product"
            BinaryExpressionSyntax binary => binary.OperatorToken.Kind() switch
            {
                SyntaxKind.PlusToken => "sum",
                SyntaxKind.MinusToken => "difference",
                SyntaxKind.AsteriskToken => "product",
                SyntaxKind.SlashToken => "quotient",
                SyntaxKind.PercentToken => "remainder",
                SyntaxKind.GreaterThanToken or SyntaxKind.LessThanToken or SyntaxKind.GreaterThanEqualsToken or SyntaxKind.LessThanEqualsToken or SyntaxKind.EqualsEqualsToken or SyntaxKind.ExclamationEqualsToken => "comparison",
                SyntaxKind.AmpersandAmpersandToken or SyntaxKind.BarBarToken => "condition",
                _ => "result"
            },
            // Member access: "obj.Property" -> "property"
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.Text.ToLowerInvariant(),
            // Identifier: "x" -> "x"
            IdentifierNameSyntax ident => ident.Identifier.Text,
            // String literals: "..." -> "text" or "str"
            LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.StringLiteralExpression) => "text",
            // Numeric literals
            LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.NumericLiteralExpression) => "value",
            // Default fallback
            _ => "extracted"
        };
    }

    /// <summary>
    /// Annotates the outermost qualified names and member accesses whose symbol lives in <paramref name="namespaceName"/>,
    /// so the Simplifier pass that follows has something to shorten. Names inside using directives are skipped.
    /// </summary>
    private static async Task<Document> AnnotateNamesInAddedNamespaceAsync(Document document, string namespaceName, CancellationToken cancellationToken)
    {
        if (namespaceName.StartsWith("static "))
        {
            return document;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || model == null)
        {
            return document;
        }

        var names = root.DescendantNodes()
            .Where(n => n is QualifiedNameSyntax or MemberAccessExpressionSyntax)
            .Where(n => n.Parent is not (QualifiedNameSyntax or MemberAccessExpressionSyntax))
            .Where(n => !n.Ancestors().OfType<UsingDirectiveSyntax>().Any())
            .Where(n => model.GetSymbolInfo(n, cancellationToken).Symbol?.ContainingNamespace?.ToDisplayString() == namespaceName)
            .ToList();
        if (names.Count == 0)
        {
            return document;
        }

        var annotatedRoot = root.ReplaceNodes(names, (original, _) => original.WithAdditionalAnnotations(Simplifier.Annotation, Formatter.Annotation));
        return document.WithSyntaxRoot(annotatedRoot);
    }

    public async Task<DocumentEditResult> AddUsingDirectiveAsync(FilePathWrapper filePath, string namespaceName, bool simplifyExisting = false, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (CompilationUnitSyntax?)await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        // Idempotency check
        var targetName = namespaceName.StartsWith("static ") ? namespaceName[7..] : namespaceName;
        if (root.Usings.Any(u => u.Name?.ToString() == targetName))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = "Using directive already exists.",
                UpdatedText = root.ToFullString()
            };
        }

        // The resolved line ending (IWorkspaceMutator.ResolveEol), not a hard-coded CRLF.
        var originalText = await document.GetTextAsync(cancellationToken);
        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        UsingDirectiveSyntax newUsing;
        if (namespaceName.StartsWith("static "))
        {
            newUsing = SyntaxFactory.UsingDirective(SyntaxFactory.Token(SyntaxKind.StaticKeyword).WithTrailingTrivia(SyntaxFactory.Space), null, SyntaxFactory.ParseName(namespaceName[7..])).WithTrailingTrivia(SyntaxFactory.EndOfLine(eol));
        }
        else
        {
            newUsing = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(namespaceName)).WithTrailingTrivia(SyntaxFactory.EndOfLine(eol));
        }

        var newRoot = root.AddUsings(newUsing.WithAdditionalAnnotations(Formatter.Annotation));
        var formattedDoc = await RoslynSentinel.Engines.Core.Support.RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, eol, cancellationToken);
        if (simplifyExisting)
        {
            // Semantic-safe shortening of now-redundant fully-qualified names. Names resolving into the added
            // namespace are annotated first, because Simplifier.ReduceAsync only touches annotated nodes. It then
            // consults the semantic model per-node, so it only reduces a qualified name when doing so introduces no
            // ambiguity in this file.
            formattedDoc = await AnnotateNamesInAddedNamespaceAsync(formattedDoc, namespaceName, cancellationToken);
            var reducedDoc = await Simplifier.ReduceAsync(formattedDoc, Simplifier.Annotation, cancellationToken: cancellationToken);
            var simplifiedRoot = await reducedDoc.GetSyntaxRootAsync(cancellationToken);
            // Format only the spans the shortening touched (annotated with Formatter.Annotation by the helper), never the whole file.
            formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(formattedDoc, simplifiedRoot!, eol, cancellationToken);
        }

        // Roslyn's Formatter emits the platform newline for any line break it creates or re-flows, so
        // a file that used one consistent style (e.g. LF on Windows) would come back mixed. When the
        // original was single-style, hold the result to that style; an already-mixed file is left as
        // the formatter produced it rather than rewriting its minority lines.
        var formattedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString();
        if (EolChangeGuard.Count(originalText.ToString()).IsSingleStyle)
        {
            formattedText = EolUtilities.NormalizeEol(formattedText, eol);
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = formattedText
        };
    }

    public async Task<DocumentEditResult> RemoveUsingDirectiveAsync(FilePathWrapper filePath, string namespaceName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (CompilationUnitSyntax?)await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var targetName = namespaceName.StartsWith("static ") ? namespaceName[7..] : namespaceName;
        var isStaticTarget = namespaceName.StartsWith("static ");
        var existing = root.Usings.FirstInOrderOrDefault(u => u.Name?.ToString() == targetName && u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) == isStaticTarget);
        if (existing == null)
        {
            var usingNames = root.Usings.Select(u => (u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) ? "static " : "") + u.Name?.ToString()).OfType<string>().ToList();
            var detail = usingNames.Count == 0
                ? DeclarationNotFound.DescribeNoneDeclared("using directive", filePath)
                : DeclarationNotFound.Describe("using directive", nameof(namespaceName), namespaceName, usingNames, filePath);
            throw new NotFoundException($"Using directive '{namespaceName}' not found. {detail.Message}", MissingTargetKinds.UsingDirective, namespaceName) { Facts = detail.Facts };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.RemoveNodePreservingTriviaAsync(document, root, existing, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken: cancellationToken)
        };
    }

    public async Task<UsingDirectiveViewResult> GetUsingDirectivesAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (CompilationUnitSyntax?)await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            return new UsingDirectiveViewResult([]);
        }

        return new UsingDirectiveViewResult(root.Usings.Select(u => new UsingDirectiveInfo(Name: u.Name?.ToString() ?? "", IsStatic: u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword), Alias: u.Alias?.Name.ToString())).ToList());
    }
}
/// <summary>
/// One entry in the desired end-state parameter list for <see cref="ChangeSignatureEngine.ChangeSignatureAsync"/>.
/// The list's position expresses the new order; an original parameter simply omitted from the list is a removal.
/// </summary>
public abstract record SignatureParameterSpec;

/// <summary>Keep the parameter that was originally at <paramref name="OriginalIndex"/> (0-based), at this new position.</summary>
public sealed record ExistingParameterSpec(int OriginalIndex) : SignatureParameterSpec;

/// <summary>
/// Insert a brand-new parameter at this position. <paramref name="DefaultValueExpression"/> is literal C# source
/// text (e.g. "TimeSpan.FromSeconds(30)"), parsed via SyntaxFactory.ParseExpression, used both as the
/// declaration's default value and as the literal fill-in argument inserted at every existing call site.
/// </summary>
public sealed record NewParameterSpec(string Name, string Type, string DefaultValueExpression) : SignatureParameterSpec;// Added by AddTopLevelType (expected - used for diagnostics)
