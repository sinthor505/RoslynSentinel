using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic.DeclarationEdit;

// TODO: two unrelated features in one engine: safe delete (SafeDeleteSymbolAsync, about 530 lines) and SyncTypeAndFilenameAsync; split
// SyncTypeAndFilenameAsync out and rename the rest to a safe-delete name
// (docs/current/findings/finding_structural_refinement_engine_mixes_safe_delete_and_sync_type_filename.md).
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
                var detail = MemberRefactoringNotFound.DeclarationDetail("top-level type", targetTypeName, nameof(targetTypeName), topLevelTypes.Select(t => t.Identifier.Text), filePath.ToString());
                var message = detail.Message;
                if (topLevelTypes.Count > 0)
                {
                    message += $" Top-level types declared in '{filePath}': {string.Join(", ", topLevelTypes.Select(t => t.Identifier.Text))}.";
                }

                var declaredNested = root?.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Any(t => t.Parent is BaseTypeDeclarationSyntax && t.Identifier.Text == targetTypeName) == true;
                if (declaredNested)
                {
                    message += $" '{targetTypeName}' is declared in '{filePath}' only as a nested type; this tool syncs the file name with a top-level type.";
                }

                throw new NotFoundException(message, MissingTargetKinds.Type, targetTypeName) { Facts = detail.Facts };
            }
        }
        else
        {
            if (topLevelTypes.Count > 1)
            {
                var text = root!.SyntaxTree.GetText(cancellationToken);
                var described = topLevelTypes.Select(t => RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.DescribeNode(t, t.Identifier.Text, text)).ToList();
                var typed = RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.BuildDeclarationCandidates(described, text, filePath.ToString());
                var names = topLevelTypes.Select(t => t.Identifier.Text).ToList();
                throw new AmbiguousTargetException(
                    $"'{Path.GetFileName(filePath)}' declares {names.Count} top-level types: {string.Join(", ", names)}; the file can be named after only one.",
                    typed)
                {
                    Facts = [new RetryInputsHint(new Dictionary<string, string> { ["targetTypeName"] = names[0] }, [])],
                };
            }

            primaryType = topLevelTypes.FirstInOrderOrDefault();
        }

        if (primaryType == null)
        {
            throw new NotFoundException($"No type declaration found in '{filePath}', so there is no type to name the file after.", MissingTargetKinds.Type)
            {
                Facts = [new ReadTargetHint(filePath.ToString())],
            };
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

        // A position that is on no name lands on the enclosing namespace or compilation unit: that is no symbol, not the namespace.
        var symbol = node is BaseNamespaceDeclarationSyntax or CompilationUnitSyntax
            ? null
            : semanticModel?.GetDeclaredSymbol(node!, cancellationToken) ?? semanticModel?.GetSymbolInfo(node!, cancellationToken).Symbol;
        if (symbol == null)
        {
            throw MemberRefactoringNotFound.Unresolved(MissingTargetKinds.Symbol, $"{line}:{column}", $"No symbol was found at line {line}, column {column} of '{filePath}': the node there ({node?.GetType().Name ?? "none"}) has no declared or referenced symbol.", filePath.ToString());
        }

        RequireDeletableDeclaration(symbol);

        // The position may sit on a usage; remove the symbol's declaration, not the reference node.
        // Several parts: the one whose span contains the position; a position on a usage selects none and is ambiguous.
        var parts = DeclaringPartsInTree(symbol, root!.SyntaxTree, cancellationToken);
        if (parts.Count == 0)
        {
            throw DeclaredElsewhereRefusal(symbol, filePath, cancellationToken);
        }

        var declarationNode = SelectPart(symbol, parts, RoslynSentinel.Engines.Core.Resolution.SingleElement.OrAmbiguous(parts.Where(p => p.FullSpan.Contains(position)), "Symbol", symbol.Name), root.SyntaxTree, filePath);

        var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        var externalLocations = ExternalReferenceLocations(references, symbol, document.FilePath ?? string.Empty);
        if (externalLocations.Count > 0)
        {
            throw StillUsedRefusal(symbol, externalLocations, cancellationToken);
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
            throw new InvalidArgumentException($"Could not parse '{filePath}': syntax root, source text or semantic model is unavailable.");
        }

        var declared = root.DescendantNodes()
            .Where(n => GetDeclaredNodeName(n) == symbolName)
            .ToList();

        // A single-declarator field matches twice (the FieldDeclarationSyntax and its VariableDeclaratorSyntax);
        // count it once, as the declarator that GetDeclaredSymbol resolves.
        var candidates = declared
            .Where(n => n is not FieldDeclarationSyntax { Declaration.Variables: [var onlyDeclarator] } || !declared.Contains(onlyDeclarator))
            .ToList();

        SyntaxNode? target;
        SyntaxNode? selectedPart = null;
        if (string.IsNullOrWhiteSpace(contextSnippet))
        {
            if (candidates.Count <= 1)
            {
                target = RoslynSentinel.Engines.Core.Resolution.SingleElement.OrAmbiguous(candidates, "Symbol", symbolName);
                selectedPart = target;
            }
            else
            {
                var match = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingleWithParts(candidates, "Symbol", symbolName);
                target = match?.Node;
                // A match with several parts has no selected part: the delete reports the parts as ambiguous.
                selectedPart = match is { Parts.Count: 1 } ? target : null;
            }
        }
        else
        {
            target = candidates.Count == 0 ? null : ResolveSnippetOwner(sourceText, candidates, contextSnippet, lineBefore, lineAfter);
            selectedPart = target;
        }

        if (target == null)
        {
            if (candidates.Count == 0)
            {
                throw MemberRefactoringNotFound.Declaration(MissingTargetKinds.Symbol, symbolName, nameof(symbolName), root.DescendantNodes().Select(GetDeclaredNodeName).OfType<string>(), filePath.ToString());
            }

            var startLines = MemberRefactoringNotFound.StartLines(sourceText, candidates);
            throw new NotFoundException(
                $"'{symbolName}' has {candidates.Count} declaration(s) in '{filePath}', starting at line {string.Join(", ", startLines)}, and contextSnippet matched none of them.", MissingTargetKinds.Symbol, symbolName)
            {
                Facts = [new ReadTargetHint(filePath.ToString(), StartLine: startLines.Min())],
            };
        }

        var symbol = semanticModel.GetDeclaredSymbol(target, cancellationToken);
        if (symbol == null)
        {
            throw MemberRefactoringNotFound.Unresolved(MissingTargetKinds.Symbol, symbolName, $"No symbol could be resolved for '{symbolName}' at the matched location of '{filePath}': the matched node ({target.GetType().Name}) is not a declaration that resolves to a symbol.", filePath.ToString());
        }

        // Several parts of one partial type collapse to one match with no selector; the delete then reports them as ambiguous.
        return await SafeDeleteSymbolAsync(filePath, symbol, selectedPart, cancellationToken);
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

        return owners.Count == 1 ? owners.ExactlyOne() : null;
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
        var targetPath = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).FirstInOrderOrDefault()?.FilePath;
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

        return UsageLocationsOf(references, symbol)
            .Where(l => !(l.SourceTree != null
                && string.Equals(l.SourceTree.FilePath, targetFilePath, StringComparison.OrdinalIgnoreCase)
                && ownSpans.Any(s => s.Contains(l.SourceSpan))))
            .ToList();
    }

    /// <summary>
    /// The refusal for a symbol whose declaration is not in the named file. The delete-by-name fact is set only when a
    /// declaration in the other file is one the name lookup selects.
    /// </summary>
    private static TargetIneligibleException DeclaredElsewhereRefusal(ISymbol symbol, FilePathWrapper filePath, CancellationToken cancellationToken)
    {
        var declaration = symbol.DeclaringSyntaxReferences.FirstInOrderOrDefault();
        if (declaration == null)
        {
            return new TargetIneligibleException($"'{symbol.Name}' has no declaration in source, so there is nothing to delete.");
        }

        var declaringPath = declaration.SyntaxTree.FilePath;
        var declaredName = GetDeclaredNodeName(declaration.GetSyntax(cancellationToken));
        var message = $"'{symbol.Name}' is declared in {Path.GetFileName(declaringPath)}, not in '{filePath}'.";
        if (declaredName == null || string.IsNullOrEmpty(declaringPath))
        {
            return new TargetIneligibleException($"{message} A delete by name does not select this kind of declaration.");
        }

        return new TargetIneligibleException(message)
        {
            Facts = [new UnusedSymbolDeleteHint(declaringPath, declaredName)],
        };
    }

    /// <summary>
    /// The refusal for a symbol that still has usages, with the usage search when the symbol has a name that search resolves.
    /// </summary>
    private static TargetIneligibleException StillUsedRefusal(ISymbol symbol, IReadOnlyList<Location> usages, CancellationToken cancellationToken)
    {
        var firstLocations = usages.Take(3)
            .Select(l => $"{Path.GetFileName(l.SourceTree?.FilePath ?? string.Empty)}:{l.GetLineSpan().StartLinePosition.Line + 1}");
        return new TargetIneligibleException($"Symbol '{symbol.Name}' has {usages.Count} usages and cannot be safely deleted. First locations: {string.Join(", ", firstLocations)}.")
        {
            Facts = UsageSearchFacts(symbol, cancellationToken),
        };
    }

    // Empty for a symbol a name search does not resolve: no source declaration, an operator, indexer or explicit implementation.
    internal static IReadOnlyList<IEngineHint> UsageSearchFacts(ISymbol symbol, CancellationToken cancellationToken)
    {
        var declaration = symbol.DeclaringSyntaxReferences.FirstInOrderOrDefault()?.GetSyntax(cancellationToken);
        if (declaration == null || declaration is OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax or IndexerDeclarationSyntax)
        {
            return [];
        }

        // A constructor's usages are found through its type.
        var named = symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } ? symbol.ContainingType : symbol;
        if (named.Name.Contains('.'))
        {
            return [];
        }

        var query = named.Name;
        if (named is IMethodSymbol && declaration is MethodDeclarationSyntax method
            && named.ContainingType.GetMembers(named.Name).OfType<IMethodSymbol>().Count() > 1)
        {
            query = RoslynSentinel.Engines.Core.Resolution.SignatureEntries.SignatureEntryOf(method) ?? query;
        }

        return [new ReferencesSearchHint(query, named.ContainingType?.Name)];
    }

    /// <summary>
    /// The reference locations that are usages of <paramref name="symbol"/>. For an interface member, SymbolFinder also
    /// returns the implementing members and their usages, which removing the interface member does not break, so only the
    /// member's own references are kept. Every other symbol keeps all of them.
    /// </summary>
    internal static IEnumerable<Location> UsageLocationsOf(IEnumerable<ReferencedSymbol> references, ISymbol symbol)
    {
        // A type nested in an interface is not filtered: its `new` usages are reported under its constructor.
        if (symbol.ContainingType?.TypeKind == TypeKind.Interface && symbol is not INamedTypeSymbol)
        {
            references = references.Where(r => IsSameDeclaration(r.Definition, symbol));
        }

        return references.SelectMany(r => r.Locations.Select(l => l.Location));
    }

    // Not symbol equality alone: a linked or multi-targeted file gives one declaration a separate symbol per project, and
    // usages reported under the other project's symbol still block the removal.
    private static bool IsSameDeclaration(ISymbol definition, ISymbol symbol)
    {
        return SymbolEqualityComparer.Default.Equals(definition, symbol)
            || definition.DeclaringSyntaxReferences.Any(d => symbol.DeclaringSyntaxReferences.Any(s =>
                s.Span == d.Span && string.Equals(s.SyntaxTree.FilePath, d.SyntaxTree.FilePath, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The declarations of <paramref name="symbol"/> in <paramref name="tree"/> (the syntax tree of the file the caller named);
    /// declarations in other files are not candidate parts.
    /// </summary>
    private static List<SyntaxNode> DeclaringPartsInTree(ISymbol symbol, SyntaxTree tree, CancellationToken cancellationToken)
    {
        return symbol.DeclaringSyntaxReferences
            .Where(r => r.SyntaxTree == tree
                || (!string.IsNullOrEmpty(tree.FilePath) && string.Equals(r.SyntaxTree.FilePath, tree.FilePath, StringComparison.OrdinalIgnoreCase)))
            .Select(r => r.GetSyntax(cancellationToken))
            .ToList();
    }

    /// <summary>
    /// Picks the one declaration to delete: <paramref name="selectedPart"/> when it is one of <paramref name="parts"/>, the only
    /// part when there is one, and an ambiguity (one row per part, nothing written) when there are several and none is selected.
    /// </summary>
    private static SyntaxNode SelectPart(ISymbol symbol, IReadOnlyList<SyntaxNode> parts, SyntaxNode? selectedPart, SyntaxTree tree, FilePathWrapper filePath)
    {
        if (selectedPart != null && parts.FirstInOrderOrDefault(p => p.Span == selectedPart.Span) is { } selected)
        {
            return selected;
        }

        if (parts.Count == 1)
        {
            return parts[0];
        }

        var text = tree.GetText();
        var described = parts.Select(p => RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.DescribeNode(p, symbol.Name, text)).ToList();
        var rows = RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.BuildDeclarationCandidates(described, text, filePath.ToString());
        var lines = described.Select(d => d.StartLine.ToString(System.Globalization.CultureInfo.InvariantCulture));
        throw new AmbiguousTargetException(
            $"'{symbol.Name}' has {parts.Count} declarations in '{filePath}', starting at line {string.Join(", ", lines)}; exactly one is deleted. {RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.CandidateCallSentence}",
            rows);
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
                throw new TargetIneligibleException($"'{symbol.Name}' resolved to a {symbol.Kind.ToString().ToLowerInvariant()}, not a deletable declaration (type, method, property, field or event). Point line/column at the declaration you want to delete, or pass symbolName.")
                {
                    Facts = [TargetNotFoundHint.From(MissingTargetKinds.Symbol, symbol.Name)],
                };
        }
    }

    /// <summary>
    /// Safe deletes a symbol only if it has no usages in the entire solution (handle-based resolution).
    /// </summary>
    public Task<DocumentEditResult> SafeDeleteSymbolAsync(FilePathWrapper filePath, ISymbol symbol, CancellationToken cancellationToken = default)
    {
        return SafeDeleteSymbolAsync(filePath, symbol, null, cancellationToken);
    }

    /// <summary>
    /// Safe deletes one declaration of a symbol (handle-based resolution). The candidate parts are the symbol's declarations
    /// in the syntax tree of <paramref name="filePath"/>: <paramref name="selectedPart"/> picks one of them, a single part is
    /// deleted as is, and several parts with no selector are an ambiguity (nothing is written).
    /// </summary>
    public async Task<DocumentEditResult> SafeDeleteSymbolAsync(FilePathWrapper filePath, ISymbol symbol, SyntaxNode? selectedPart, CancellationToken cancellationToken = default)
    {
        RequireDeletableDeclaration(symbol);

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException($"Could not get the syntax root of '{filePath}'; the file did not parse.");
        }

        var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        var externalLocations = ExternalReferenceLocations(references, symbol, document.FilePath ?? string.Empty);
        if (externalLocations.Count > 0)
        {
            throw StillUsedRefusal(symbol, externalLocations, cancellationToken);
        }

        var warnings = await FindStringLiteralMatchWarningAsync(solution, symbol, filePath, cancellationToken);

        // The declarations of this symbol in the document; one of them is deleted.
        var parts = DeclaringPartsInTree(symbol, root.SyntaxTree, cancellationToken);
        var node = parts.Count == 0 ? null : SelectPart(symbol, parts, selectedPart, root.SyntaxTree, filePath);

        if (node == null)
        {
            var declaredIn = symbol.DeclaringSyntaxReferences.Select(r => r.SyntaxTree.FilePath).Where(p => !string.IsNullOrEmpty(p)).Distinct(PathComparison.Comparer).ToList();
            var fact = declaredIn.Count == 0
                ? $"Symbol '{symbol.Name}' has no declaration in source, so no declaration of it exists in '{filePath}'."
                : $"No declaration of symbol '{symbol.Name}' was found in '{filePath}'; it is declared in {string.Join(", ", declaredIn)}.";
            throw new NotFoundException(fact, MissingTargetKinds.Symbol, symbol.Name);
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
