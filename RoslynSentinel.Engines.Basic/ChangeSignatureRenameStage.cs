using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Rename;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// The rename half of a signature change: renames run first on the committed solution (through placeholder names, so swaps,
/// chains and reused removed names do not collide), and the planner's texts are composed with the renamed solution after.
/// </summary>
public static class ChangeSignatureRenameStage
{
    // Stands in for each doc comment line the stage removes until ComposeAsync, so every line number reported while planning on
    // the renamed solution is the committed file's line number.
    private const string RemovedDocLine = "/// <!--removed-doc-line-->";

    private static readonly System.Text.RegularExpressions.Regex RemovedDocLines = new(@"^[ \t]*" + RemovedDocLine + @"[ \t]*\r?\n", System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>
    /// Renames the parameters on every declaration of the hierarchy. A rename to the current name is ignored. The result has
    /// no <c>Request</c> when nothing is left to rename, or with an <c>Error</c>. A removed parameter whose name a rename
    /// takes stays under a placeholder in <c>Request.Solution</c> for the planner to remove.
    /// </summary>
    public static async Task<ParameterRenameStageResult> ApplyAsync(ChangeSignatureTarget target, IReadOnlyList<ParameterRename> renames, IReadOnlySet<int> removedIndexes, CancellationToken cancellationToken)
    {
        var parameters = target.Symbol.Parameters;
        var finalNames = new SortedDictionary<int, string>();
        foreach (var rename in renames)
        {
            if (rename.OriginalIndex < 0 || rename.OriginalIndex >= parameters.Length)
            {
                var error = ChangeSignatureMessages.UnknownParameterIndex(target.Symbol.ToDisplayString(), rename.OriginalIndex, parameters.Length);
                return new ParameterRenameStageResult(null, [], error);
            }

            if (rename.NewName != parameters[rename.OriginalIndex].Name)
            {
                finalNames.Add(rename.OriginalIndex, rename.NewName);
            }
        }

        if (finalNames.Count == 0)
        {
            return new ParameterRenameStageResult(null, [], null);
        }

        var solution = target.Solution;
        var projectId = solution.GetProject(target.Symbol.ContainingAssembly, cancellationToken)?.Id
            ?? throw new InvalidOperationException($"No project of the solution declares '{target.Symbol.ToDisplayString()}'.");

        List<IMethodSymbol> declarations = [target.Symbol, .. (await MemberHierarchy.FindAsync(solution, target.Symbol, cancellationToken)).OfType<IMethodSymbol>()];

        // A declaration may name a parameter differently, so a removed name counts as reused when any declaration's does.
        var takenNames = finalNames.Values.Select(name => name.TrimStart('@')).ToHashSet(StringComparer.Ordinal);
        var reusedRemoved = removedIndexes
            .Where(index => !finalNames.ContainsKey(index)
                && declarations.Any(d => index >= 0 && index < d.Parameters.Length && takenNames.Contains(d.Parameters[index].Name)))
            .Order()
            .ToList();

        var prefix = ChangeSignatureRenamedBase.PlaceholderPrefix + Guid.NewGuid().ToString("N")[..8];
        var current = solution;
        var rows = new List<ParameterCounterpart>();
        foreach (var index in finalNames.Keys)
        {
            var cascade = await RenameAsync(current, projectId, target.DocCommentId, index, $"{prefix}_{index}", cancellationToken);
            current = cascade.Solution;
            rows.AddRange(cascade.Counterparts);
        }

        // NOTE: a removed record positional parameter under a placeholder renames its property too; a surviving use of that property would show the placeholder in compile errors.
        var removedPlaceholders = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var index in reusedRemoved)
        {
            var placeholder = $"{prefix}_{index}";
            removedPlaceholders.Add(placeholder, index);
            current = (await RenameAsync(current, projectId, target.DocCommentId, index, placeholder, cancellationToken)).Solution;
        }

        foreach (var (index, name) in finalNames)
        {
            current = (await RenameAsync(current, projectId, target.DocCommentId, index, name, cancellationToken)).Solution;
        }

        if (removedPlaceholders.Count > 0)
        {
            current = await RemoveFromDocCommentsAsync(solution, current, declarations, removedPlaceholders, cancellationToken);
        }

        var oldNames = finalNames.Keys.Concat(reusedRemoved).ToDictionary(index => index, index => parameters[index].Name);

        // A row names a declaration, not a parameter, so renaming several parameters lists each declaration once.
        return new ParameterRenameStageResult(new RenamedSignatureRequest(current, target.DocCommentId, oldNames), rows.Distinct().ToList(), null);
    }

    /// <summary>
    /// Applies the planner's texts to the renamed solution and returns the changes against <paramref name="committed"/>, with
    /// the leftover mentions of every old name that no parameter has now. Names without a mention have no entry.
    /// </summary>
    public static async Task<ComposedSignatureChange> ComposeAsync(Solution committed, RenamedSignatureRequest request, DocumentChangeSet? engineChanges, IReadOnlyCollection<string> newNames, string? solutionRoot, CancellationToken cancellationToken)
    {
        var composed = request.Solution;
        if (engineChanges is not null)
        {
            foreach (var (path, text) in engineChanges)
            {
                var document = DocumentLookup.RequireDocument(composed, path);
                var encoding = (await document.GetTextAsync(cancellationToken)).Encoding;
                composed = LinkedDocuments.WithText(composed, document.FilePath!, SourceText.From(text, encoding)).Solution;
            }
        }

        var changedIds = composed.GetChanges(committed).GetProjectChanges().SelectMany(change => change.GetChangedDocuments()).ToList();
        foreach (var documentId in changedIds)
        {
            var document = composed.GetDocument(documentId)!;
            var text = await document.GetTextAsync(cancellationToken);
            var written = text.ToString();
            var stripped = RemovedDocLines.Replace(written, string.Empty);
            if (stripped != written)
            {
                composed = LinkedDocuments.WithText(composed, document.FilePath!, SourceText.From(stripped, text.Encoding)).Solution;
            }
        }

        var changes = await ExtractionSolutionOps.DiffAsync(committed, composed, solutionRoot, cancellationToken);

        var mentions = new List<RenameMentions>();
        foreach (var oldName in request.OldNames.Values.Where(name => !newNames.Contains(name)))
        {
            var found = await ResidualMentionScanner.ScanAsync(composed, solutionRoot, oldName, isNamespace: false, dropBoundCodeHits: true, cancellationToken);
            if (found.Count > 0)
            {
                mentions.Add(new RenameMentions(oldName, found));
            }
        }

        return new ComposedSignatureChange(changes, mentions);
    }

    // The member is re-resolved on every solution; a parameter rename leaves its documentation comment id unchanged.
    private static async Task<ParameterCascadeRenameResult> RenameAsync(Solution solution, ProjectId projectId, string memberId, int index, string newName, CancellationToken cancellationToken)
    {
        var compilation = await solution.GetProject(projectId)!.GetCompilationAsync(cancellationToken)
            ?? throw new InvalidOperationException("The project declaring the method has no compilation.");
        var method = (IMethodSymbol)DocumentationCommentId.GetSymbolsForDeclarationId(memberId, compilation).Single();
        var options = new SymbolRenameOptions { RenameInComments = false, RenameInStrings = false };
        return await ParameterRenameCascade.RenameWithCounterpartsAsync(solution, method.Parameters[index], newName, options, cancellationToken);
    }

    /// <summary>
    /// For each removed parameter left under a placeholder: deletes its <c>param</c> element and replaces every
    /// <c>paramref</c> to it with <c>&lt;c&gt;</c> and the name that declaration used.
    /// </summary>
    private static async Task<Solution> RemoveFromDocCommentsAsync(Solution original, Solution renamed, IReadOnlyList<IMethodSymbol> declarations, IReadOnlyDictionary<string, int> placeholders, CancellationToken cancellationToken)
    {
        var current = renamed;
        var documentIds = renamed.GetChanges(original).GetProjectChanges().SelectMany(change => change.GetChangedDocuments()).ToList();
        foreach (var documentId in documentIds)
        {
            var document = current.GetDocument(documentId)!;
            var root = await document.GetSyntaxRootAsync(cancellationToken);
            var references = root!.DescendantNodes(descendIntoTrivia: true)
                .OfType<XmlNameAttributeSyntax>()
                .Where(attribute => placeholders.ContainsKey(attribute.Identifier.Identifier.ValueText))
                .ToList();
            if (references.Count == 0)
            {
                continue;
            }

            var model = await document.GetSemanticModelAsync(cancellationToken);
            var text = await document.GetTextAsync(cancellationToken);
            var deletions = new List<TextSpan>();
            var replacements = new List<TextChange>();
            foreach (var attribute in references)
            {
                SyntaxNode element = attribute.Parent is XmlEmptyElementSyntax empty ? empty : attribute.Parent!.Parent!;
                var tag = element is XmlEmptyElementSyntax emptyElement ? emptyElement.Name : ((XmlElementSyntax)element).StartTag.Name;
                if (tag.LocalName.ValueText == "param")
                {
                    deletions.Add(WholeLinesWhenAlone(text, element.Span));
                    continue;
                }

                var index = placeholders[attribute.Identifier.Identifier.ValueText];
                var owner = attribute.FirstAncestorOrSelf<DocumentationCommentTriviaSyntax>()?.ParentTrivia.Token.Parent?.FirstAncestorOrSelf<MemberDeclarationSyntax>();
                var ownerId = owner is null ? null : model!.GetDeclaredSymbol(owner, cancellationToken)?.GetDocumentationCommentId();

                // The target's name serves a comment on a type declaration (a primary constructor's parameters).
                var declaration = declarations.ExactlyOneOrDefault(d => d.GetDocumentationCommentId() == ownerId) ?? declarations[0];
                replacements.Add(new TextChange(element.Span, $"<c>{declaration.Parameters[index].Name}</c>"));
            }

            var changes = deletions.Select(span => new TextChange(span, RemovedLinesFiller(text, span)))
                .Concat(replacements.Where(change => !deletions.Any(span => span.Contains(change.Span))))
                .OrderBy(change => change.Span.Start);
            current = LinkedDocuments.WithText(current, document.FilePath!, text.WithChanges(changes)).Solution;
        }

        return current;
    }

    // One marker line per whole line removed. An element removed from inside a line leaves nothing behind.
    private static string RemovedLinesFiller(SourceText text, TextSpan removed)
    {
        var line = text.Lines.GetLineFromPosition(removed.Start);
        var content = text.ToString(removed);
        if (removed.Start != line.Start || !content.EndsWith('\n'))
        {
            return string.Empty;
        }

        var written = line.ToString();
        var indent = written[..(written.Length - written.TrimStart().Length)];
        var lineEnd = content.EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return string.Concat(Enumerable.Repeat(indent + RemovedDocLine + lineEnd, content.Count(c => c == '\n')));
    }

    // An element that is the only content of its "///" lines goes with those lines.
    internal static TextSpan WholeLinesWhenAlone(SourceText text, TextSpan element)
    {
        var first = text.Lines.GetLineFromPosition(element.Start);
        var last = text.Lines.GetLineFromPosition(element.End);
        var before = text.ToString(TextSpan.FromBounds(first.Start, element.Start)).Trim();
        var after = text.ToString(TextSpan.FromBounds(element.End, last.End)).Trim();
        return before == "///" && after.Length == 0 ? TextSpan.FromBounds(first.Start, last.EndIncludingLineBreak) : element;
    }
}
