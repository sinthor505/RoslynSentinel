using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Engines.Core.Resolution;

public static class NameTargetLookup
{
    /// <summary>
    /// Resolves a name lookup to one declaration: null when there are no matches (the caller keeps its own not-found message), the match when there is exactly one, and AmbiguousTargetException carrying a candidate row per declaration when there are several.
    /// </summary>
    public static T? RequireSingle<T>(System.Collections.Generic.IReadOnlyList<T> matches, string kind, string name) where T : Microsoft.CodeAnalysis.SyntaxNode
    {
        // NOTE: RequireSingle returns only the first part of a partial type; RequireSingleWithParts returns every part.
        return RequireSingleCore(matches, kind, name, false)?.Node;
    }

    /// <summary>
    /// Resolves a name lookup like RequireSingle, but returns the match with all its partial parts: null when there are no matches, the match (Node plus every collapsed partial part in Parts) when there is exactly one, and AmbiguousTargetException when there are several. Which file or project a part belongs to is the caller's concern (a node's SyntaxTree.FilePath).
    /// </summary>
    public static PartialMatch<T>? RequireSingleWithParts<T>(System.Collections.Generic.IReadOnlyList<T> matches, string kind, string name) where T : Microsoft.CodeAnalysis.SyntaxNode
    {
        return RequireSingleCore(matches, kind, name, false);
    }

    private static PartialMatch<T>? RequireSingleCore<T>(System.Collections.Generic.IReadOnlyList<T> matches, string kind, string name, bool collapseInterfacePair) where T : Microsoft.CodeAnalysis.SyntaxNode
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
    public static T? RequireSinglePreferringInterfacePair<T>(System.Collections.Generic.IReadOnlyList<T> matches, string kind, string name) where T : Microsoft.CodeAnalysis.SyntaxNode
    {
        return RequireSingleCore(matches, kind, name, true)?.Node;
    }

    /// <summary>
    /// Picks one declaration of type T named <paramref name="name"/> under <paramref name="root"/>: matches are the T nodes whose <paramref name="nameOf"/> equals the name (ordinal), then filtered by <paramref name="narrow"/>. One match (after collapsing copies and partial parts) is returned; several go through RequireSingleCore (AmbiguousTargetException with candidate rows). No match throws NotFoundException via MemberRefactoringNotFound.Declaration, listing the names of every T under root. <paramref name="kindLabel"/> is the lower-case kind word; its first letter is upper-cased for the ambiguity message.
    /// </summary>
    public static T RequireDeclared<T>(Microsoft.CodeAnalysis.SyntaxNode? root, string name, Func<T, string?> nameOf, string kindLabel, string paramName,
        RoslynSentinel.Common.Paths.FilePathWrapper filePath, string missingTargetKind, Func<T, bool>? narrow = null, bool preferInterfacePair = false)
        where T : Microsoft.CodeAnalysis.SyntaxNode
    {
        var all = root?.DescendantNodesAndSelf().OfType<T>().ToList() ?? new List<T>();
        var matches = all.Where(n => nameOf(n) == name && (narrow is null || narrow(n))).ToList();
        if (matches.Count == 0)
        {
            throw RoslynSentinel.Engines.Core.NotFound.MemberRefactoringNotFound.Declaration(kindLabel, name, paramName, all.Select(nameOf).OfType<string>(), filePath.ToString(), missingTargetKind);
        }
        return RequireSingleCore(matches, char.ToUpperInvariant(kindLabel[0]) + kindLabel[1..], name, preferInterfacePair)!.Node;
    }

    /// <summary>
    /// Picks the class named <paramref name="className"/> under <paramref name="root"/> (matches filtered by <paramref name="narrow"/>). One match is returned; several throw AmbiguousTargetException with candidate rows; none throws NotFoundException via MemberRefactoringNotFound.Class.
    /// </summary>
    public static Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax RequireClass(Microsoft.CodeAnalysis.SyntaxNode? root, string className, RoslynSentinel.Common.Paths.FilePathWrapper filePath,
        string paramName = "className", Func<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax, bool>? narrow = null)
    {
        var all = root?.DescendantNodesAndSelf().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().ToList() ?? new List<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>();
        var matches = all.Where(c => c.Identifier.Text == className && (narrow is null || narrow(c))).ToList();
        if (matches.Count == 0)
        {
            throw RoslynSentinel.Engines.Core.NotFound.MemberRefactoringNotFound.Class(className, root, filePath.ToString(), paramName);
        }
        return RequireSingleCore(matches, "Class", className, false)!.Node;
    }

    /// <summary>
    /// Picks the method named <paramref name="methodName"/> under <paramref name="scope"/> (matches filtered by <paramref name="narrow"/>). One match is returned; several go through RequireSingleCore, where <paramref name="preferInterfacePair"/> collapses an interface declaration plus its one implementation; none throws NotFoundException via MemberRefactoringNotFound.Method.
    /// </summary>
    public static Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax RequireMethod(Microsoft.CodeAnalysis.SyntaxNode? scope, string methodName, RoslynSentinel.Common.Paths.FilePathWrapper filePath,
        string paramName = "methodName", Func<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax, bool>? narrow = null, bool preferInterfacePair = false)
    {
        var all = scope?.DescendantNodesAndSelf().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().ToList() ?? new List<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>();
        var matches = all.Where(m => m.Identifier.Text == methodName && (narrow is null || narrow(m))).ToList();
        if (matches.Count == 0)
        {
            throw RoslynSentinel.Engines.Core.NotFound.MemberRefactoringNotFound.Method(methodName, scope, filePath.ToString(), paramName);
        }
        return RequireSingleCore(matches, "Method", methodName, preferInterfacePair)!.Node;
    }
}
