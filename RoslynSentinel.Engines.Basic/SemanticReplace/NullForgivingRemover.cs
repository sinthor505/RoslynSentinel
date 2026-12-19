using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SemanticReplace;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic.SemanticReplace;

/// <summary>
/// Plans the <c>removeNullForgiving</c> operation of SemanticFindReplace: deletes the postfix null-forgiving operator
/// (<c>!</c>) from every expression whose operand binds to one property or field whose declared type is not nullable, so
/// the operator is redundant.
/// </summary>
/// <remarks>
/// The edit removes only the <c>!</c> operator token (not its trivia), so nested forms such as <c>x.P!.Y!</c> and
/// <c>a!!</c> never produce overlapping edits and surrounding text and line endings stay untouched. A member whose type is
/// nullable-annotated (or an unconstrained type parameter, or marked [MaybeNull]) is refused: there the <c>!</c> is not redundant.
/// </remarks>
internal static class NullForgivingRemover
{
    private static string SymbolHint => $"Pass a property or field id such as 'P:Ns.Type.Name' or 'F:Ns.Type.name' (from {ToolCallHint.Call("Search", ("mode", "symbol"))} or {ToolCallHint.Call("Search", ("mode", "property"))}); its declared type must not be nullable.";

    /// <summary>Plans the removal. Zero matching sites is a valid outcome (empty Sites and Changes, no Error).</summary>
    /// <param name="solution">Solution to walk.</param>
    /// <param name="symbolDocCommentId">docCommentId of the property or field whose null-forgiving uses are removed.</param>
    /// <param name="projectFilter">Optional project names (comma or semicolon separated); null or empty means all projects.</param>
    /// <param name="fileFilter">Optional glob ('*', '**', '?') on the solution-relative path with '/' separators; a glob without '/' matches the bare file name. Null or empty means all files.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Sites (Role NullForgiving), a per-file full new text dictionary, and an error for a refused operation.</returns>
    public static async Task<SemanticReplaceOutcome> PlanAsync(Solution solution, string symbolDocCommentId, string? projectFilter, string? fileFilter, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(symbolDocCommentId))
        {
            return Fail(FailureCode.InvalidArgument, $"symbol cannot be empty. {SymbolHint}");
        }

        var filter = ConstructionReplacer.ParseProjectFilter(projectFilter);
        var unknownFilter = ConstructionReplacer.UnknownProjectFilterMessage(solution, filter);
        if (unknownFilter is not null)
        {
            return Fail(FailureCode.InvalidArgument, unknownFilter);
        }

        // Several declarations of one id (two projects declaring the same name) throw AmbiguousTargetException unless projectFilter selects one.
        var targetDecl = await ConstructionReplacer.ResolveDeclarationAsync(solution, symbolDocCommentId, filter, name => RetryCall(symbolDocCommentId, name, fileFilter), ct);
        var targetSymbol = targetDecl?.Symbol;
        if (targetDecl is null || targetSymbol is null)
        {
            var unresolved = await SymbolWireResolver.DescribeUnresolvedAsync(solution, symbolDocCommentId, ct);
            return Fail(FailureCode.NotFound, $"symbol: docCommentId '{symbolDocCommentId}' resolves to no symbol in any project of the loaded solution. {unresolved.Message}", unresolved.Facts);
        }

        var memberType = targetSymbol switch
        {
            IPropertySymbol property => property.Type,
            IFieldSymbol field => field.Type,
            _ => null,
        };
        if (memberType is null)
        {
            return Fail(FailureCode.InvalidArgument, $"symbol: '{symbolDocCommentId}' resolves to a {targetSymbol.Kind.ToString().ToLowerInvariant()}, not a property or field. {SymbolHint}");
        }

        var refusal = GetRedundancyRefusal(targetSymbol, memberType);
        if (refusal is not null)
        {
            return Fail(FailureCode.TargetIneligible, $"symbol: '{targetSymbol.ToDisplayString()}' {refusal} Nothing was changed. Pass a member whose declared type is non-nullable, or remove the '!' by hand where it really is redundant.");
        }

        var targetId = targetSymbol.OriginalDefinition.GetDocumentationCommentId() ?? symbolDocCommentId;

        Regex? fileRegex = null;
        var matchBareName = false;
        if (!string.IsNullOrWhiteSpace(fileFilter))
        {
            var glob = fileFilter.Trim().Replace('\\', '/');
            matchBareName = !glob.Contains('/');
            try
            {
                fileRegex = BuildGlobRegex(glob);
            }
            catch (ArgumentException)
            {
                return Fail(FailureCode.InvalidArgument, $"fileFilter: '{fileFilter}' is not a usable glob. Use '*', '**' and '?' on the solution-relative path, for example 'RoslynSentinel.Tests.Basic/Foo*.cs' or 'Foo.cs'.");
            }
        }

        var solutionDirectory = string.IsNullOrEmpty(solution.FilePath) ? null : Path.GetDirectoryName(solution.FilePath);

        var sites = new List<SemanticReplaceSite>();
        var editsByFile = new Dictionary<string, List<TextSpan>>(StringComparer.Ordinal);
        var textByFile = new Dictionary<string, SourceText>(StringComparer.Ordinal);
        var seen = new HashSet<(string Path, int Start)>();

        foreach (var project in solution.Projects)
        {
            ct.ThrowIfCancellationRequested();
            if (filter is not null && !filter.Contains(project.Name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var compilation = await project.GetCompilationAsync(ct);
            if (compilation is null || !targetDecl.SeenFromProjects.Contains(project.Name, StringComparer.Ordinal))
            {
                // The project does not see the chosen declaration, so it cannot reference it.
                continue;
            }

            var targetHere = ConstructionReplacer.SymbolOf(targetDecl, targetId, compilation);
            if (targetHere is null)
            {
                continue;
            }

            foreach (var document in project.Documents)
            {
                if (document.FilePath is null)
                {
                    continue;
                }

                if (fileRegex is not null && !fileRegex.IsMatch(matchBareName ? Path.GetFileName(document.FilePath) : ToSolutionRelativePath(document.FilePath, solutionDirectory)))
                {
                    continue;
                }

                var root = await document.GetSyntaxRootAsync(ct);
                if (root is null)
                {
                    continue;
                }

                var suppressions = root.DescendantNodes()
                    .OfType<PostfixUnaryExpressionSyntax>()
                    .Where(n => n.IsKind(SyntaxKind.SuppressNullableWarningExpression))
                    .ToList();
                if (suppressions.Count == 0)
                {
                    continue;
                }

                var model = await document.GetSemanticModelAsync(ct);
                if (model is null)
                {
                    continue;
                }

                var text = await document.GetTextAsync(ct);
                foreach (var node in suppressions)
                {
                    var bound = GetBoundMember(model, node.Operand, ct);
                    if (bound is null || !SymbolEqualityComparer.Default.Equals(bound.OriginalDefinition, targetHere.OriginalDefinition))
                    {
                        continue;
                    }

                    var operatorSpan = node.OperatorToken.Span;
                    if (!seen.Add((document.FilePath, operatorSpan.Start)))
                    {
                        continue;
                    }

                    var line = text.Lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
                    var before = node.ToString();
                    var after = before.Remove(operatorSpan.Start - node.SpanStart, operatorSpan.Length);
                    sites.Add(new SemanticReplaceSite(document.FilePath, line, SemanticReplaceRole.NullForgiving, before, after, null));
                    if (!editsByFile.TryGetValue(document.FilePath, out var fileEdits))
                    {
                        fileEdits = [];
                        editsByFile[document.FilePath] = fileEdits;
                        textByFile[document.FilePath] = text;
                    }

                    fileEdits.Add(operatorSpan);
                }
            }
        }

        var changes = new DocumentChangeSet();
        foreach (var (path, fileEdits) in editsByFile)
        {
            var result = textByFile[path].ToString();
            foreach (var span in fileEdits.OrderByDescending(s => s.Start))
            {
                result = result.Remove(span.Start, span.Length);
            }

            changes[path] = result;
        }

        sites = sites.OrderBy(s => s.FilePath, StringComparer.Ordinal).ThenBy(s => s.Line).ToList();
        return new SemanticReplaceOutcome(sites, changes, null);
    }

    // The calling tool's own call with only the symbol id corrected; preview so the retry writes nothing.
    private static string RetryCall(string symbolId, string? projectFilter, string? fileFilter)
    {
        var pairs = new List<(string Name, string Value)> { ("operation", "removeNullForgiving"), ("symbol", symbolId), ("mode", "preview") };
        if (!string.IsNullOrWhiteSpace(projectFilter))
        {
            pairs.Add(("projectFilter", projectFilter));
        }

        if (!string.IsNullOrWhiteSpace(fileFilter))
        {
            pairs.Add(("fileFilter", fileFilter));
        }

        return ToolCallHint.Call("SemanticFindReplace", pairs.ToArray());
    }

    private static SemanticReplaceOutcome Fail(string code, string message, IReadOnlyList<IEngineHint>? facts = null) =>
    new(new List<SemanticReplaceSite>(), new DocumentChangeSet(), new ResultError(code, $"SemanticFindReplace removeNullForgiving: {message}") { Facts = facts ?? [] });

    /// <summary>Translates a glob ('*' within a segment, '**' across segments, '?' one non-separator character) into an anchored, case-insensitive regex.</summary>
    private static Regex BuildGlobRegex(string glob)
    {
        var pattern = new StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*')
            {
                if (i + 1 < glob.Length && glob[i + 1] == '*')
                {
                    i++;
                    if (i + 1 < glob.Length && glob[i + 1] == '/')
                    {
                        // '**/' also matches zero directories.
                        i++;
                        pattern.Append("(?:.*/)?");
                    }
                    else
                    {
                        pattern.Append(".*");
                    }
                }
                else
                {
                    pattern.Append("[^/]*");
                }
            }
            else if (c == '?')
            {
                pattern.Append("[^/]");
            }
            else
            {
                pattern.Append(Regex.Escape(c.ToString()));
            }
        }

        pattern.Append('$');
        return new Regex(pattern.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static string ToSolutionRelativePath(string filePath, string? solutionDirectory)
    {
        if (solutionDirectory is not null)
        {
            var relative = Path.GetRelativePath(solutionDirectory, filePath);
            if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            {
                return relative.Replace('\\', '/');
            }
        }

        return filePath.Replace('\\', '/');
    }

    /// <summary>
    /// Binds the member an operand of '!' ends in: strips parentheses and nested '!', follows a conditional access to its
    /// WhenNotNull part, and binds the name of an identifier, member access or member binding (<c>x?.P</c>).
    /// </summary>
    private static ISymbol? GetBoundMember(SemanticModel model, ExpressionSyntax operand, CancellationToken ct)
    {
        var current = operand;
        while (true)
        {
            switch (current)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    current = parenthesized.Expression;
                    break;
                case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    current = postfix.Operand;
                    break;
                case ConditionalAccessExpressionSyntax conditional:
                    current = conditional.WhenNotNull;
                    break;
                case IdentifierNameSyntax identifier:
                    return model.GetSymbolInfo(identifier, ct).Symbol;
                case MemberAccessExpressionSyntax memberAccess:
                    return model.GetSymbolInfo(memberAccess.Name, ct).Symbol;
                case MemberBindingExpressionSyntax memberBinding:
                    return model.GetSymbolInfo(memberBinding.Name, ct).Symbol;
                default:
                    return null;
            }
        }
    }

    /// <summary>Returns why the operator would not be redundant on this member, or null when its type is non-nullable.</summary>
    private static string? GetRedundancyRefusal(ISymbol member, ITypeSymbol type)
    {
        if (type.NullableAnnotation == NullableAnnotation.Annotated)
        {
            return $"has the nullable type '{type.ToDisplayString()}', so a '!' on it is not redundant.";
        }

        if (type is ITypeParameterSymbol typeParameter
            && !typeParameter.HasNotNullConstraint
            && !typeParameter.HasValueTypeConstraint
            && !(typeParameter.HasReferenceTypeConstraint && typeParameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.NotAnnotated))
        {
            return $"has the type parameter type '{type.ToDisplayString()}', which is not constrained to be non-nullable, so a '!' on it is not redundant.";
        }

        if (member.GetAttributes().Any(a => a.AttributeClass?.Name is "MaybeNullAttribute" or "MaybeNullWhenAttribute"))
        {
            return "is marked [MaybeNull], so a '!' on it is not redundant.";
        }

        return null;
    }
}
