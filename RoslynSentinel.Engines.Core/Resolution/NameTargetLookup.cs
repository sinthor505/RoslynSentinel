using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Engines.Core.Resolution;

public static class NameTargetLookup
{
    /// <summary>
    /// Resolves a name lookup to one declaration: null when there are no matches (the caller keeps its own not-found message), the match when there is exactly one, and AmbiguousTargetException carrying a candidate row per declaration when there are several.
    /// </summary>
    /// <param name="retryCall">Unused: the retry call of each candidate is rendered on its row at the tool boundary.</param>
    public static T? RequireSingle<T>(System.Collections.Generic.IReadOnlyList<T> matches, string kind, string name, System.Func<string, string>? retryCall = null) where T : Microsoft.CodeAnalysis.SyntaxNode
    {
        // TODO: other Basic callers keep "first part" (plan_resolver_write_residue design review item 5)
        return RequireSingleCore(matches, kind, name, retryCall, false)?.Node;
    }

    /// <summary>
    /// Resolves a name lookup like RequireSingle, but returns the match with all its partial parts: null when there are no matches, the match (Node plus every collapsed partial part in Parts) when there is exactly one, and AmbiguousTargetException when there are several. Which file or project a part belongs to is the caller's concern (a node's SyntaxTree.FilePath).
    /// </summary>
    /// <param name="retryCall">Unused: the retry call of each candidate is rendered on its row at the tool boundary.</param>
    public static PartialMatch<T>? RequireSingleWithParts<T>(System.Collections.Generic.IReadOnlyList<T> matches, string kind, string name, System.Func<string, string>? retryCall = null) where T : Microsoft.CodeAnalysis.SyntaxNode
    {
        return RequireSingleCore(matches, kind, name, retryCall, false);
    }

    private static PartialMatch<T>? RequireSingleCore<T>(System.Collections.Generic.IReadOnlyList<T> matches, string kind, string name, System.Func<string, string>? retryCall, bool collapseInterfacePair) where T : Microsoft.CodeAnalysis.SyntaxNode
    {
        // A multi-target build loads one file into several projects, so one declaration can appear once per project; keep one copy of each.
        var distinct = new System.Collections.Generic.List<T>();
        foreach (var candidate in matches)
        {
            var isCopy = distinct.Any(kept =>
                !string.IsNullOrEmpty(kept.SyntaxTree.FilePath)
                && string.Equals(kept.SyntaxTree.FilePath, candidate.SyntaxTree.FilePath, System.StringComparison.OrdinalIgnoreCase)
                && kept.Span.Equals(candidate.Span));
            if (!isCopy) { distinct.Add(candidate); }
        }
        // Partial declarations of one type are one candidate; two projects each declaring a same-named partial in the same namespace are a rare accepted miss.
        var partsByKey = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<T>>();
        var collapsed = new System.Collections.Generic.List<T>();
        var partsOfCollapsed = new System.Collections.Generic.List<System.Collections.Generic.List<T>>();
        foreach (var candidate in distinct)
        {
            if (candidate is not Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax type
                || !type.Modifiers.Any(m => m.RawKind == (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.PartialKeyword))
            {
                collapsed.Add(candidate);
                partsOfCollapsed.Add(new System.Collections.Generic.List<T> { candidate });
                continue;
            }
            var partialKey = type.Kind() + "|" + type.Identifier.Text + "|" + (type.TypeParameterList?.Parameters.Count ?? 0) + "|"
                + string.Join(".", type.Ancestors().Select(a => a is Microsoft.CodeAnalysis.CSharp.Syntax.BaseNamespaceDeclarationSyntax ns ? ns.Name.ToString()
                    : a is Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax outer ? outer.Identifier.Text
                    : null).Where(s => s != null));
            if (partsByKey.TryGetValue(partialKey, out var knownParts))
            {
                knownParts.Add(candidate);
                continue;
            }
            var parts = new System.Collections.Generic.List<T> { candidate };
            partsByKey[partialKey] = parts;
            collapsed.Add(candidate);
            partsOfCollapsed.Add(parts);
        }
        matches = collapsed;
        if (matches.Count == 0) { return null; }
        if (matches is [var only] && partsOfCollapsed is [var onlyParts]) { return new PartialMatch<T>(only, onlyParts); }
        // An interface declaration plus its one implementation is one logical member, not ambiguity.
        var interfaceMembers = matches.Where(m => m.Parent is Microsoft.CodeAnalysis.CSharp.Syntax.InterfaceDeclarationSyntax).ToList();
        if (collapseInterfacePair && interfaceMembers.Count <= 1 && matches.Count - interfaceMembers.Count <= 1) { return new PartialMatch<T>(matches[0], partsOfCollapsed[0]); }
        var descriptions = matches.Select(m =>
        {
            var path = string.IsNullOrEmpty(m.SyntaxTree.FilePath) ? "<unknown>" : m.SyntaxTree.FilePath;
            var line = m.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            var firstLine = m.ToString().Split('\n')[0].Trim();
            var snippet = firstLine.Length > 80 ? string.Concat(firstLine.AsSpan(0, 80), "...") : firstLine;
            return $"{path}:{line} `{snippet}`";
        });
        // TODO: 'next' is never used and retryCall only feeds it; remove both (and the retryCall parameters)
        var next = retryCall is null
            ? "Next: narrow the target with contextSnippet or a containing type when the tool accepts one."
            : $"Next: retry with a line copied from the intended declaration, e.g. {retryCall(matches[0].ToString().Split('\n')[0].Trim())}";
        var declarations = matches.Select(m =>
        {
            var text = m.SyntaxTree.GetText();
            return (SyntaxTargetResolver.DescribeNode(m, name, text), text, m.SyntaxTree.FilePath);
        }).ToList();
        var candidates = SyntaxTargetResolver.BuildDeclarationRows(declarations, System.Linq.Enumerable.Range(0, System.Math.Min(10, declarations.Count)).ToList());
        throw new AmbiguousTargetException($"{kind} {SyntaxTargetResolver.AmbiguityMessage(name, matches.Count)}", candidates);
    }

    // Prefer RequireSingle: this keeps the interface-or-implementation pick for callers without a selector.
    // Not [Obsolete]: FirstMatchRatchetTests counts the calls.
    public static T? RequireSinglePreferringInterfacePair<T>(System.Collections.Generic.IReadOnlyList<T> matches, string kind, string name, System.Func<string, string>? retryCall = null) where T : Microsoft.CodeAnalysis.SyntaxNode
    {
        return RequireSingleCore(matches, kind, name, retryCall, true)?.Node;
    }
}
