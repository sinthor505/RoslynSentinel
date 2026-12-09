using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic;

public class StructuralRefinementEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly SentinelConfiguration _config;

    public StructuralRefinementEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
        _config = new SentinelConfiguration();
    }

    public StructuralRefinementEngine(IWorkspaceManager workspaceManager, SentinelConfiguration config)
    {
        _workspaceManager = workspaceManager;
        _config = config;
    }

    /// <summary>
    /// Synchronizes the filename to match a type declared in the file. When <paramref name="targetTypeName"/>
    /// is omitted, the file's one top-level type is used; a file with several top-level types and no
    /// targetTypeName is an ambiguity error listing one candidate per type (nothing is written).
    /// Uses staging mechanism (returns change ID) instead of direct file writes.
    /// </summary>
    public async Task<DocumentEditResult> SyncTypeAndFilenameAsync(FilePathWrapper filePath, string? targetTypeName = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);

        var topLevelTypes = root?.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
            .Where(t => t.Parent is not BaseTypeDeclarationSyntax) // Not nested
            .ToList() ?? [];

        BaseTypeDeclarationSyntax? primaryType;
        if (targetTypeName != null)
        {
            primaryType = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(topLevelTypes.Where(t => t.Identifier.Text == targetTypeName).ToList(), "Type", targetTypeName);
            if (primaryType == null)
            {
                var message = MemberRefactoringNotFound.DeclarationMessage("top-level type", targetTypeName, nameof(targetTypeName), topLevelTypes.Select(t => t.Identifier.Text), filePath.ToString());
                if (topLevelTypes.Count > 0)
                {
                    message += $" Top-level types declared in '{filePath}': {string.Join(", ", topLevelTypes.Select(t => t.Identifier.Text))}.";
                }

                var declaredNested = root?.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Any(t => t.Parent is BaseTypeDeclarationSyntax && t.Identifier.Text == targetTypeName) == true;
                if (declaredNested)
                {
                    message += $" '{targetTypeName}' is declared in '{filePath}' only as a nested type; this tool syncs the file name with a top-level type.";
                }

                throw new ToolNotFoundException(message, MissingTargetKinds.Type, targetTypeName);
            }
        }
        else
        {
            if (topLevelTypes.Count > 1)
            {
                var text = root!.SyntaxTree.GetText();
                var described = topLevelTypes.Select(t => RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.DescribeNode(t, t.Identifier.Text, text)).ToList();
                var typed = RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.BuildDeclarationCandidates(described, text, filePath.ToString());
                var names = topLevelTypes.Select(t => t.Identifier.Text).ToList();
                throw new ToolAmbiguousMatchException(
                    $"'{Path.GetFileName(filePath)}' declares {names.Count} top-level types: {string.Join(", ", names)}. "
                    + $"Next: {ToolCallHint.Call("SyncTypeAndFilename", ("filePath", filePath.ToString()), ("targetTypeName", names[0]))}",
                    typed);
            }

            primaryType = topLevelTypes.FirstOrDefault();
        }

        if (primaryType == null)
        {
            throw new ToolNotFoundException($"No type declaration found in '{filePath}'. Next: {ToolCallHint.Call("ReadFile")} the file to confirm it declares a type.", MissingTargetKinds.Type);
        }

        var expectedName = primaryType.Identifier.Text + ".cs";
        var currentName = Path.GetFileName(filePath);
        var directory = Path.GetDirectoryName(filePath);

        if (expectedName != currentName && directory != null)
        {
            var newPath = Path.Combine(directory, expectedName);
            var sourceText = await document.GetTextAsync(cancellationToken);
            return new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                FilePath = filePath,
                Changes = new DocumentChangeSet { [newPath] = sourceText.ToString() },
                UpdatedText = sourceText.ToString(),
                Message = $"Renaming '{currentName}' to '{expectedName}' to match primary type '{primaryType.Identifier.Text}'."
            };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.AlreadyInTargetState,
            FilePath = filePath,
            Message = "// Filename matches primary type.",
            UpdatedText = root?.ToFullString() ?? ""
        };
    }

    /// <summary>
    /// Safe deletes a symbol only if it has no usages in the entire solution (legacy: line/column-based).
    /// </summary>
    public async Task<DocumentEditResult> SafeDeleteSymbolAsync(FilePathWrapper filePath, int line, int column, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);

        var sourceText = await document.GetTextAsync(cancellationToken);
        var position = sourceText.Lines[line - 1].Start + (column - 1);
        var node = root?.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(position, 0));

        var symbol = semanticModel?.GetDeclaredSymbol(node!, cancellationToken) ?? semanticModel?.GetSymbolInfo(node!, cancellationToken).Symbol;
        if (symbol == null)
        {
            throw MemberRefactoringNotFound.Unresolved(MissingTargetKinds.Symbol, $"{line}:{column}", $"No symbol was found at line {line}, column {column} of '{filePath}': the node there ({node?.GetType().Name ?? "none"}) has no declared or referenced symbol.", filePath.ToString());
        }

        RequireDeletableDeclaration(symbol);

        // The position may sit on a usage; remove the symbol's declaration, not the reference node.
        var declaringReference = symbol.DeclaringSyntaxReferences.FirstOrDefault(r => r.SyntaxTree == root!.SyntaxTree);
        if (declaringReference == null)
        {
            var declaringPath = symbol.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.FilePath ?? string.Empty;
            throw new ToolTargetIneligibleException($"'{symbol.Name}' is declared in {Path.GetFileName(declaringPath)}, not in '{filePath}'. Next: {ToolCallHint.Call("DeleteUnusedSymbol", ("filePath", declaringPath))}");
        }

        var declarationNode = await declaringReference.GetSyntaxAsync(cancellationToken);

        var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        var externalLocations = ExternalReferenceLocations(references, symbol, document.FilePath ?? string.Empty);
        if (externalLocations.Count > 0)
        {
            var firstLocations = externalLocations.Take(3)
                .Select(l => $"{Path.GetFileName(l.SourceTree?.FilePath ?? string.Empty)}:{l.GetLineSpan().StartLinePosition.Line + 1}");
            throw new ToolTargetIneligibleException($"Symbol '{symbol.Name}' has {externalLocations.Count} usages and cannot be safely deleted. First locations: {string.Join(", ", firstLocations)}. Next: {ToolCallHint.Call("Search", ("mode", "references"))} to review them.");
        }

        var warnings = await FindStringLiteralMatchWarningAsync(solution, symbol, filePath, cancellationToken);

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.RemoveNodeAndFormatContainerAsync(document, root!, declarationNode, SyntaxRemoveOptions.KeepUnbalancedDirectives, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
            Warnings = warnings
        };
    }

    /// <summary>
    /// Safe deletes a symbol only if it has no usages in the entire solution (contextSnippet-based
    /// resolution -> an agent-friendly alternative to the line/column overload above, which requires
    /// a column that a caller who only knows a line number has no cheap way to obtain).
    /// </summary>
    public async Task<DocumentEditResult> SafeDeleteSymbolAsync(FilePathWrapper filePath, string symbolName, string? contextSnippet, string? lineBefore, string? lineAfter, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || sourceText == null || semanticModel == null)
        {
            throw new ToolInvalidArgumentException($"Could not parse '{filePath}': syntax root, source text or semantic model is unavailable.");
        }

        var declared = root.DescendantNodes()
            .Where(n => GetDeclaredNodeName(n) == symbolName)
            .ToList();

        // A single-declarator field matches twice (the FieldDeclarationSyntax and its VariableDeclaratorSyntax);
        // count it once, as the declarator that GetDeclaredSymbol resolves.
        var candidates = declared
            .Where(n => n is not FieldDeclarationSyntax f || f.Declaration.Variables.Count != 1 || !declared.Contains(f.Declaration.Variables[0]))
            .ToList();

        SyntaxNode? target;
        if (string.IsNullOrWhiteSpace(contextSnippet))
        {
            if (candidates.Count <= 1)
            {
                target = candidates.FirstOrDefault();
            }
            else
            {
                target = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(candidates, "Symbol", symbolName,
                    retryCall: firstLine => ToolCallHint.Call("DeleteUnusedSymbol", ("filePath", filePath.ToString()), ("symbolName", symbolName), ("contextSnippet", firstLine)));
            }
        }
        else
        {
            target = candidates.Count == 0 ? null : ResolveSnippetOwner(sourceText, candidates, contextSnippet, lineBefore, lineAfter);
        }

        if (target == null)
        {
            if (candidates.Count == 0)
            {
                throw MemberRefactoringNotFound.Declaration(MissingTargetKinds.Symbol, symbolName, nameof(symbolName), root.DescendantNodes().Select(GetDeclaredNodeName).OfType<string>(), filePath.ToString());
            }

            var startLines = MemberRefactoringNotFound.StartLines(sourceText, candidates);
            throw new ToolNotFoundException(
                $"'{symbolName}' has {candidates.Count} declaration(s) in '{filePath}', starting at line {string.Join(", ", startLines)}, and contextSnippet matched none of them. {ToolCallHint.Call("ReadFile", ("filePath", filePath.ToString()), ("startLine", startLines.Min().ToString(System.Globalization.CultureInfo.InvariantCulture)))} reads the first one.", MissingTargetKinds.Symbol, symbolName);
        }

        var symbol = semanticModel.GetDeclaredSymbol(target, cancellationToken);
        if (symbol == null)
        {
            throw MemberRefactoringNotFound.Unresolved(MissingTargetKinds.Symbol, symbolName, $"No symbol could be resolved for '{symbolName}' at the matched location of '{filePath}': the matched node ({target.GetType().Name}) is not a declaration that resolves to a symbol.", filePath.ToString());
        }

        return await SafeDeleteSymbolAsync(filePath, symbol, cancellationToken);
    }

    /// <summary>
    /// Resolves a non-blank contextSnippet to the one candidate that owns its matches. Returns null when no match has an
    /// owner. Throws the snippet resolver's error when the snippet is not found or its matches have several owners.
    /// </summary>
    private static SyntaxNode? ResolveSnippetOwner(SourceText sourceText, IReadOnlyList<SyntaxNode> candidates, string contextSnippet, string? lineBefore, string? lineAfter)
    {
        var result = SnippetLookup.Resolve(sourceText, contextSnippet, lineBefore, lineAfter);
        if (result.Matches.Count == 0)
        {
            SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter);
            return null;
        }

        var owners = new HashSet<SyntaxNode>();
        foreach (var match in result.Matches)
        {
            var owner = FindSnippetMatchOwner(sourceText, candidates, match);
            if (owner != null)
            {
                owners.Add(owner);
            }
        }

        if (owners.Count > 1)
        {
            SnippetLookup.ResolveOrThrow(sourceText, contextSnippet, lineBefore, lineAfter);
        }

        return owners.Count == 1 ? owners.Single() : null;
    }

    /// <summary>
    /// The candidate with the shortest extent that contains the match's first non-whitespace character, or null when none
    /// does. A variable declarator's extent is its declaration's (a field or local statement); other candidates use FullSpan
    /// (doc comment included).
    /// </summary>
    private static SyntaxNode? FindSnippetMatchOwner(SourceText sourceText, IReadOnlyList<SyntaxNode> candidates, SnippetMatch match)
    {
        var matchEnd = match.Start + match.Length;
        var position = match.Start;
        while (position < matchEnd && char.IsWhiteSpace(sourceText[position]))
        {
            position++;
        }

        if (position == matchEnd)
        {
            return null;
        }

        SyntaxNode? owner = null;
        var ownerLength = int.MaxValue;
        foreach (var candidate in candidates)
        {
            var extent = candidate is VariableDeclaratorSyntax declarator
                ? (declarator.Parent?.Parent ?? declarator).FullSpan
                : candidate.FullSpan;
            if (extent.Contains(position) && extent.Length < ownerLength)
            {
                owner = candidate;
                ownerLength = extent.Length;
            }
        }

        return owner;
    }

    private static string? GetDeclaredNodeName(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax m => m.Identifier.Text,
        PropertyDeclarationSyntax p => p.Identifier.Text,
        FieldDeclarationSyntax f => f.Declaration.Variables.Count == 1 ? f.Declaration.Variables[0].Identifier.Text : null,
        VariableDeclaratorSyntax v => v.Identifier.Text,
        BaseTypeDeclarationSyntax t => t.Identifier.Text,
        ConstructorDeclarationSyntax c => c.Identifier.Text,
        EventDeclarationSyntax e => e.Identifier.Text,
        _ => null
    };

    /// <summary>
    /// Scans every document in the solution for string literals whose value equals <paramref name="symbol"/>'s
    /// name -> a likely sign of reflection/<c>nameof</c>-adjacent dynamic usage that <see cref="SymbolFinder"/>
    /// would not catch (ported from the dead <c>BasicRefactoringEngine.SafeDeleteSymbolAsync</c> copy -> see
    /// docs/TODO.md's "Duplicate/dead SafeDeleteSymbolAsync" entry). Non-blocking: returns a single warning
    /// listing every match, or null when nothing matches. The delete is not refused. Literals inside the
    /// symbol's own declaration in the target file are skipped because they are deleted with it.
    /// </summary>
    private static async Task<IReadOnlyList<string>?> FindStringLiteralMatchWarningAsync(Solution solution, ISymbol symbol, FilePathWrapper filePath, CancellationToken cancellationToken)
    {
        var targetPath = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).FirstOrDefault()?.FilePath;
        var locations = new List<string>();

        foreach (var proj in solution.Projects)
        {
            foreach (var doc in proj.Documents)
            {
                var docRoot = await doc.GetSyntaxRootAsync(cancellationToken);
                if (docRoot == null)
                {
                    continue;
                }

                foreach (var literal in docRoot.DescendantNodes().OfType<LiteralExpressionSyntax>())
                {
                    if (!literal.IsKind(SyntaxKind.StringLiteralExpression) || literal.Token.ValueText != symbol.Name)
                    {
                        continue;
                    }

                    var isOwnDeclaration = symbol.DeclaringSyntaxReferences.Any(d =>
                        string.Equals(d.SyntaxTree.FilePath, targetPath, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(doc.FilePath, targetPath, StringComparison.OrdinalIgnoreCase)
                        && d.Span.Contains(literal.SpanStart));
                    if (isOwnDeclaration)
                    {
                        continue;
                    }

                    locations.Add($"{doc.Name}:{literal.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");
                }
            }
        }

        if (locations.Count == 0)
        {
            return null;
        }

        return new List<string>
        {
            $"Symbol '{symbol.Name}' matches a string literal at {string.Join(", ", locations)}. If any of these is reflection or dynamic use, it will fail at runtime after this delete (the compile check cannot catch it); review them."
        };
    }

    /// <summary>
    /// Returns the reference locations of <paramref name="symbol"/> that are not inside its own declaration
    /// in the target file. A type that refers to itself (its constructor, a self-typed member, a recursive
    /// call) is deleted with the declaration, so those locations are not usages that block the delete.
    /// </summary>
    private static List<Location> ExternalReferenceLocations(IEnumerable<ReferencedSymbol> references, ISymbol symbol, string targetFilePath)
    {
        var ownSpans = symbol.DeclaringSyntaxReferences
            .Where(d => string.Equals(d.SyntaxTree.FilePath, targetFilePath, StringComparison.OrdinalIgnoreCase))
            .Select(d => d.Span)
            .ToList();

        return references
            .SelectMany(r => r.Locations.Select(l => l.Location))
            .Where(l => !(l.SourceTree != null
                && string.Equals(l.SourceTree.FilePath, targetFilePath, StringComparison.OrdinalIgnoreCase)
                && ownSpans.Any(s => s.Contains(l.SourceSpan))))
            .ToList();
    }

    /// <summary>
    /// Refuses a delete whose resolved symbol is not a type or member declaration. A position on
    /// <c>namespace X;</c> resolves to the namespace, and the declaration-span exclusion in
    /// <see cref="ExternalReferenceLocations"/> would otherwise let the whole namespace be deleted.
    /// </summary>
    private static void RequireDeletableDeclaration(ISymbol symbol)
    {
        switch (symbol.Kind)
        {
            case SymbolKind.NamedType:
            case SymbolKind.Method:
            case SymbolKind.Property:
            case SymbolKind.Field:
            case SymbolKind.Event:
                return;
            default:
                var searchHint = ToolCallHint.Call("Search", ("mode", "symbol"), ("query", symbol.Name));
                throw new ToolTargetIneligibleException($"'{symbol.Name}' resolved to a {symbol.Kind.ToString().ToLowerInvariant()}, not a deletable declaration (type, method, property, field or event). Point line/column at the declaration you want to delete, or pass symbolName. Next: {searchHint} to find the declaration.");
        }
    }

    /// <summary>
    /// Safe deletes a symbol only if it has no usages in the entire solution (handle-based resolution).
    /// </summary>
    public async Task<DocumentEditResult> SafeDeleteSymbolAsync(FilePathWrapper filePath, ISymbol symbol, CancellationToken cancellationToken = default)
    {
        RequireDeletableDeclaration(symbol);

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new ToolInvalidArgumentException($"Could not get the syntax root of '{filePath}'; the file did not parse.");
        }

        var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        var externalLocations = ExternalReferenceLocations(references, symbol, document.FilePath ?? string.Empty);
        if (externalLocations.Count > 0)
        {
            var firstLocations = externalLocations.Take(3)
                .Select(l => $"{Path.GetFileName(l.SourceTree?.FilePath ?? string.Empty)}:{l.GetLineSpan().StartLinePosition.Line + 1}");
            throw new ToolTargetIneligibleException($"Symbol '{symbol.Name}' has {externalLocations.Count} usages and cannot be safely deleted. First locations: {string.Join(", ", firstLocations)}. Next: {ToolCallHint.Call("Search", ("mode", "references"))} to review them.");
        }

        var warnings = await FindStringLiteralMatchWarningAsync(solution, symbol, filePath, cancellationToken);

        // Find the node that declares this symbol in the document
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (semanticModel == null)
        {
            throw new ToolInvalidArgumentException($"Could not get the semantic model of '{filePath}'; the file did not compile far enough to analyze.");
        }

        var node = root.DescendantNodes().FirstOrDefault(n =>
            SymbolEqualityComparer.Default.Equals(semanticModel.GetDeclaredSymbol(n, cancellationToken), symbol));

        if (node == null)
        {
            var declaredIn = symbol.DeclaringSyntaxReferences.Select(r => r.SyntaxTree.FilePath).Where(p => !string.IsNullOrEmpty(p)).Distinct(PathComparison.Comparer).ToList();
            var fact = declaredIn.Count == 0
                ? $"Symbol '{symbol.Name}' has no declaration in source, so no declaration of it exists in '{filePath}'."
                : $"No declaration of symbol '{symbol.Name}' was found in '{filePath}'; it is declared in {string.Join(", ", declaredIn)}.";
            throw new ToolNotFoundException($"{fact} To locate it, call {ToolCallHint.Call("Search", ("mode", "symbol"), ("query", symbol.Name))}.", MissingTargetKinds.Symbol, symbol.Name);
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.RemoveNodeAndFormatContainerAsync(document, root, node, SyntaxRemoveOptions.KeepUnbalancedDirectives, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken),
            Warnings = warnings
        };
    }
}
