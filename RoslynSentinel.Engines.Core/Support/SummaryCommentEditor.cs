using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>Adds, removes and reads the XML summary comment of a declaration.</summary>
public class SummaryCommentEditor
{
    private readonly IWorkspaceManager _workspaceManager;

    public SummaryCommentEditor(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public async Task<DocumentEditResult> AddSummaryCommentAsync(FilePathWrapper filePath, string targetName, string summaryText, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containingTypeName = null, CancellationToken cancellationToken = default, PreferredTarget? preferredTarget = null)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        return await AddSummaryCommentCoreAsync(document, filePath, targetName, summaryText, contextSnippet, lineBefore, lineAfter, containingTypeName, cancellationToken, preferredTarget);
    }

    // A name alone does not say whether a class or its same-named constructor was picked, so a successful summary edit
    // reports the resolved declaration's kind and containing type in DocumentEditResult.Message.
    private static string DescribeSummaryTarget(SyntaxNode target, string targetName)
    {
        var kind = target.Kind() switch
        {
            SyntaxKind.ClassDeclaration => "class",
            SyntaxKind.StructDeclaration => "struct",
            SyntaxKind.InterfaceDeclaration => "interface",
            SyntaxKind.RecordDeclaration or SyntaxKind.RecordStructDeclaration => "record",
            SyntaxKind.EnumDeclaration => "enum",
            SyntaxKind.EnumMemberDeclaration => "enum member",
            SyntaxKind.ConstructorDeclaration => "constructor",
            SyntaxKind.MethodDeclaration => "method",
            SyntaxKind.PropertyDeclaration => "property",
            SyntaxKind.FieldDeclaration => "field",
            SyntaxKind.EventDeclaration or SyntaxKind.EventFieldDeclaration => "event",
            SyntaxKind.DelegateDeclaration => "delegate",
            _ => "declaration",
        };
        var containingType = target.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstInOrderOrDefault()?.Identifier.Text;
        return containingType is null ? $"{kind} '{targetName}'" : $"{kind} '{targetName}' in '{containingType}'";
    }

    /// <summary>
    /// Core of <see cref="AddSummaryCommentAsync"/>, factored out to accept a <see cref="Document"/>
    /// directly instead of always resolving one from <c>_workspaceManager.GetSolutionAsync(ReadSource.Committed, ...)</c>.
    /// Lets a caller that's evolving its own local <see cref="Solution"/> fork across multiple edits
    /// (e.g. <c>CommentingEngine</c> commenting several members in the same file before a single
    /// disk write) reuse this logic without each call reading back the workspace's committed state.
    /// </summary>
    public async Task<DocumentEditResult> AddSummaryCommentCoreAsync(Document document, FilePathWrapper filePath, string targetName, string summaryText, string? contextSnippet, string? lineBefore, string? lineAfter, string? containingTypeName, CancellationToken cancellationToken, PreferredTarget? preferredTarget = null)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var target = await ResolveSummaryTargetAsync(document, root, sourceText, targetName, contextSnippet, lineBefore, lineAfter, containingTypeName, preferredTarget, "add", cancellationToken);

        if (target == null)
        {
            throw DeclarationNotFound.NotFound("Cannot edit: target not found.", "declaration", nameof(targetName), targetName, DeclarationNamesIn(root), filePath, MissingTargetKinds.Declaration, targetName);
        }

        // baseIndent is derived first because docText bakes it into every line of the synthetic doc
        // comment (ParseMemberDeclaration has no notion of "the target's real indent" -> whatever
        // whitespace is in the string is exactly what ends up in the parsed trivia).
        var baseIndent = target.GetLeadingTrivia().LastInOrderOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia));
        var indentText = baseIndent != default ? baseIndent.ToFullString() : "";
        var normalizedSummary = NormalizeSummaryText(summaryText);
        var docText = BuildDocCommentText(target, indentText, normalizedSummary, await _workspaceManager.ResolveEolAsync(document, cancellationToken));
        var parsedMember = SyntaxFactory.ParseMemberDeclaration(docText);
        var docTrivia = parsedMember!.GetLeadingTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)).ToList();

        // Keep the target's own real leading trivia that isn't the doc comment itself -> blank-line
        // separators from the previous member and any pre-existing "// planted scenario" line
        // comments -> in their original relative order and indentation, then splice the freshly
        // indented doc comment in immediately before the target's own base indent. A pre-existing
        // XML doc comment is dropped here deliberately: this is an Add operation and replaces
        // whatever summary was already present.
        var keptLeading = target.GetLeadingTrivia()
            .Where(t => !t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            .ToList();
        var rebuiltTrivia = new List<SyntaxTrivia>(keptLeading);
        rebuiltTrivia.AddRange(docTrivia);
        if (baseIndent != default)
        {
            rebuiltTrivia.Add(baseIndent);
        }

        // newTrivia's indentation is already correct by construction (derived from the target's own
        // base indent) -> do NOT run NormalizeWhitespace() on the result: it re-indents the whole tree
        // and, when a SingleLineDocumentationCommentTrivia is immediately followed by a plain
        // SingleLineCommentTrivia at the same level, inserts a spurious extra leading space before
        // the plain comment. Confirmed via a debug dump comparing pre/post-normalize output -> the
        // trivia list built above renders correctly before that call and only gets corrupted by it.
        var newTrivia = SyntaxFactory.TriviaList(rebuiltTrivia);
        var newRoot = root.ReplaceNode(target, target.WithLeadingTrivia(newTrivia));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = DescribeSummaryTarget(target, targetName),
            UpdatedText = newRoot.ToFullString()
        };
    }

    // Mirrors VS/Roslyn's native "///" auto-generate scaffold: <param>/<typeparam> per declared
    // parameter/type-parameter and <returns> when the member has a non-void return type, same as
    // typing "///" above the member would produce -> just with the tag bodies left empty rather than
    // filled in by hand, exactly like the native feature does (see docs history: GitHub Copilot,
    // not base VS, is what fills tag bodies with real prose -> base VS only emits the empty shape).
    // Only MethodDeclarationSyntax/ConstructorDeclarationSyntax carry a ParameterList; other taggable
    // member kinds (property, enum, enum member) fall through to a bare <summary>, same as before.
    private static string BuildDocCommentText(SyntaxNode target, string indentText, string normalizedSummary, string eol)
    {
        SeparatedSyntaxList<ParameterSyntax>? parameters = target switch
        {
            MethodDeclarationSyntax m => m.ParameterList.Parameters,
            ConstructorDeclarationSyntax c => c.ParameterList.Parameters,
            _ => null,
        };
        SeparatedSyntaxList<TypeParameterSyntax>? typeParameters = target is MethodDeclarationSyntax { TypeParameterList: { } tpl } ? tpl.Parameters : null;
        TypeSyntax? returnType = target is MethodDeclarationSyntax methodForReturn ? methodForReturn.ReturnType : null;

        var lines = new List<string> { $"{indentText}/// <summary>", $"{indentText}/// {normalizedSummary}", $"{indentText}/// </summary>" };

        if (typeParameters != null)
        {
            foreach (var tp in typeParameters.Value)
            {
                lines.Add($"{indentText}/// <typeparam name=\"{tp.Identifier.Text}\"></typeparam>");
            }
        }

        if (parameters != null)
        {
            foreach (var p in parameters.Value)
            {
                lines.Add($"{indentText}/// <param name=\"{p.Identifier.Text}\"></param>");
            }
        }

        // "void"/"Task" (no result) get no <returns> -> matches VS's own native behavior, which only
        // emits <returns> for a genuinely non-void, non-plain-Task return type.
        if (returnType != null && returnType is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword }
            && returnType is not IdentifierNameSyntax { Identifier.Text: "Task" })
        {
            lines.Add($"{indentText}/// <returns></returns>");
        }

        lines.Add($"{indentText}void __Dummy__() {{}}");
        // eol is the resolved line ending (IWorkspaceMutator.ResolveEol), not a hard-coded "\n".
        return string.Join(eol, lines);
    }

    // Callers sometimes pass summaryText already shaped as a doc comment (e.g. "/// <summary>...</summary>"
    // or "<summary>...</summary>") instead of plain prose, which would otherwise get wrapped a second time
    // into malformed nested <summary> tags. Strip any such wrapping so the caller's text is always
    // re-wrapped exactly once, regardless of the shape they supplied it in.
    private static string NormalizeSummaryText(string summaryText)
    {
        var lines = summaryText.Replace("\r\n", "\n").Split('\n').Select(line =>
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("///"))
            {
                trimmed = trimmed[3..].TrimStart();
            }

            return trimmed;
        }).Where(line => !line.Equals("<summary>", StringComparison.OrdinalIgnoreCase) && !line.Equals("</summary>", StringComparison.OrdinalIgnoreCase) && line.Length > 0);
        var joined = string.Join(" ", lines).Trim();
        if (joined.StartsWith("<summary>", StringComparison.OrdinalIgnoreCase))
        {
            joined = joined[9..];
        }

        if (joined.EndsWith("</summary>", StringComparison.OrdinalIgnoreCase))
        {
            joined = joined[..^10];
        }

        return joined.Trim();
    }

    public async Task<DocumentEditResult> RemoveSummaryCommentAsync(FilePathWrapper filePath, string targetName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containingTypeName = null, CancellationToken cancellationToken = default, PreferredTarget? preferredTarget = null)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot edit: syntax root not found.");
        }

        var target = await ResolveSummaryTargetAsync(document, root, sourceText, targetName, contextSnippet, lineBefore, lineAfter, containingTypeName, preferredTarget, "remove", cancellationToken);

        if (target == null)
        {
            throw DeclarationNotFound.NotFound("Cannot edit: target not found.", "declaration", nameof(targetName), targetName, DeclarationNamesIn(root), filePath, MissingTargetKinds.Declaration, targetName);
        }

        if (!target.GetLeadingTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.NoCandidatesFound,
                FilePath = filePath,
                Message = "No summary comment present.",
                UpdatedText = root.ToFullString()
            };
        }

        var stripped = target.GetLeadingTrivia().Where(t => !t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)).ToList();
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = DescribeSummaryTarget(target, targetName),
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, target, target.WithLeadingTrivia(SyntaxFactory.TriviaList(stripped)), await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken, RoslynFormattingHelper.TriviaEditIntent.ReplaceLeading)
        };
    }

    public async Task<(EditOutcome Outcome, string? Message, string? SummaryText)> GetSummaryCommentAsync(FilePathWrapper filePath, string targetName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containingTypeName = null, CancellationToken cancellationToken = default, PreferredTarget preferredTarget = PreferredTarget.constructor)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw MemberRefactoringNotFound.Unavailable("syntax root", filePath.ToString());
        }

        var target = await ResolveSummaryTargetAsync(document, root, sourceText, targetName, contextSnippet, lineBefore, lineAfter, containingTypeName, preferredTarget, "view", cancellationToken);

        if (target == null)
        {
            throw DeclarationNotFound.NotFound($"Target '{targetName}' not found in '{filePath}'. Searched: symbols named '{targetName}' in the file.", "declaration", nameof(targetName), targetName, DeclarationNamesIn(root), filePath, MissingTargetKinds.Symbol, targetName);
        }

        var docTrivia = target.GetLeadingTrivia().FirstInOrderOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia));
        if (docTrivia == default)
        {
            return (EditOutcome.NoCandidatesFound, $"No summary comment present on '{targetName}' in '{filePath}'.", null);
        }

        var lines = docTrivia.ToFullString().Split('\n')
            .Select(l => l.Trim().TrimStart('/').Trim())
            .Select(l => l.StartsWith("<summary>", StringComparison.Ordinal) ? l.Substring("<summary>".Length) : l)
            .Select(l => l.EndsWith("</summary>", StringComparison.Ordinal) ? l.Substring(0, l.Length - "</summary>".Length) : l)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        return (EditOutcome.Modified, null, string.Join(" ", lines));
    }

    /// <summary>
    /// Resolves the declaration a summary-comment operation targets. A <paramref name="containingTypeName"/> that holds no declaration of the name
    /// throws NotFound with typed candidates (the container may also name the type itself). For add and remove, <c>preferredTarget: constructor</c>
    /// on a type with no matching constructor throws NotFound (D38). With a preference <see cref="SyntaxTargetResolver.PreferKind"/> narrows; without
    /// one, a type and its own constructor are both candidates (constructors first, so a snippet inside the constructor selects it) and the
    /// result is Ambiguous until a snippet selects one. No implementation-over-interface pick.
    /// </summary>
    private static async Task<SyntaxNode?> ResolveSummaryTargetAsync(Document document, SyntaxNode root, Microsoft.CodeAnalysis.Text.SourceText sourceText, string targetName, string? contextSnippet, string? lineBefore, string? lineAfter, string? containingTypeName, PreferredTarget? preferredTarget, string operation, CancellationToken cancellationToken)
    {
        var filePath = document.FilePath ?? string.Empty;
        var all = SyntaxTargetResolver.ResolveCandidates(root, sourceText, targetName, cancellationToken);
        var candidates = all;
        if (!string.IsNullOrWhiteSpace(containingTypeName) && all.Count > 0)
        {
            candidates = SyntaxTargetResolver.FilterByContainerKeepingNamedType(all, containingTypeName, preferType: preferredTarget == PreferredTarget.@class);
            if (candidates.Count == 0)
            {
                var miss = await SyntaxTargetMessages.DescribeContainerMissAsync(document.Project.Solution, root, sourceText, targetName, containingTypeName, filePath,
                    methodsOnly: false, includeTypeKinds: true, cancellationToken: cancellationToken);
                throw new NotFoundException(miss.Message, MissingTargetKinds.Declaration, targetName, candidates: miss.Candidates) { Facts = miss.Facts };
            }
        }

        if (operation != "view")
        {
            SyntaxTargetResolver.RequireDeclaredConstructor(all, targetName, containingTypeName, preferredTarget);
        }

        if (preferredTarget == PreferredTarget.@class) { SyntaxTargetResolver.RequireTypeForExplicitClass(candidates, sourceText, filePath, targetName); }
        candidates = preferredTarget is { } preferred
            ? SyntaxTargetResolver.PreferKind(candidates, preferred)
            : candidates.OrderBy(c => SyntaxTargetResolver.IsTypeKind(c.Kind) ? 1 : 0).ToList();
        return SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (c, matches, failureMode) => BuildSummaryTargetHint(c, matches, failureMode, targetName), filePath: filePath)?.Node;
    }

    private static string BuildSummaryTargetHint(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode, string targetName)
    {
        var hint = SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode);
        if (failureMode == "ambiguous" && candidates.Any(c => c.Kind == CandidateKind.Constructor) && candidates.Any(c => SyntaxTargetResolver.IsTypeKind(c.Kind)))
        {
            // TODO: candidate selections never carry preferredTarget, so this sentence is the only statement of that selector.
            hint += $" Type '{targetName}' and its constructor both match; preferredTarget: class or preferredTarget: constructor selects one.";
        }

        return hint;
    }

    /// <summary>
    /// Names of the members and enum members declared under <paramref name="root"/>, the candidate pool for a
    /// declaration not-found message (see <see cref="DeclarationNotFound"/>).
    /// </summary>
    private static IEnumerable<string> DeclarationNamesIn(SyntaxNode root)
    {
        return root.DescendantNodes().Select(n => n is EnumMemberDeclarationSyntax em ? em.Identifier.Text : n is MemberDeclarationSyntax md ? SyntaxTargetResolver.GetMemberName(md) : null).OfType<string>();
    }
}
