using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Builds the miss and ambiguity messages for <see cref="SyntaxTargetResolver"/> lookups (container not found,
/// container miss detail, overload hints), split out of the resolver; syntax-only and stateless.
/// </summary>
public static class SyntaxTargetMessages
{
    /// <summary>
    /// Builds the message for a container that could not be found, listing the type names the file
    /// actually declares. Names similar to the requested one come first and get a "Did you mean" retry line.
    /// </summary>
    /// <remarks>
    /// Replaces three identical <c>"// Container not found."</c> literals, which said nothing
    /// actionable and -> being prefixed with <c>//</c> -> read as commented-out code rather than an
    /// error. Listing the available names is the single most useful thing to return here: the
    /// caller's next move is always to pick one, and it also reveals a wrong-file mistake
    /// immediately. Generic spellings resolve, so a listed name can be given back verbatim; see
    /// <see cref="SyntaxTargetResolver.NormalizeTypeName"/>.
    /// </remarks>
    public static string BuildContainerNotFoundMessage(SyntaxNode root, string requestedName)
        => BuildContainerNotFoundMessage(root, requestedName, includeReportOption: true);

    /// <summary>
    /// Shared body of <see cref="SyntaxTargetMessages.BuildContainerNotFoundMessage(SyntaxNode, string)"/>. With
    /// <paramref name="includeReportOption"/> false the "does not exist" sentence is left out, for callers that
    /// append other-file hits (the type then exists).
    /// </summary>
    private static string BuildContainerNotFoundMessage(SyntaxNode root, string requestedName, bool includeReportOption)
    {
        var declared = root.DescendantNodes()
            .OfType<BaseTypeDeclarationSyntax>()
            .Select(t => t.Identifier.Text)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var reportOption = includeReportOption
            ? " " + SpeculativeAdvice.Resolve($"A type named '{requestedName}' that no file declares does not exist.")
            : string.Empty;

        if (declared.Count == 0)
        {
            return $"No type named '{requestedName}' was found - this file declares no types at all. " +
                   "Check the filePath." + reportOption;
        }

        // Similar names first (nearest first), then the rest in source order.
        var similar = NameCandidates.Rank(SyntaxTargetResolver.NormalizeTypeName(requestedName), declared, name => name)
            .Select(r => r.Item)
            .ToList();
        var ordered = similar.Concat(declared.Where(name => !similar.Contains(name, StringComparer.Ordinal))).ToList();
        var shown = ordered.Take(10).ToList();
        var suffix = ordered.Count > shown.Count ? $" (+{ordered.Count - shown.Count} more)" : "";
        var message = $"No type named '{requestedName}' was found in this file. Types declared here: " +
                      $"{string.Join(", ", shown)}{suffix}. Pass one of those as containerName - a type " +
                      "argument list is optional, so both 'Foo' and 'Foo<T>' resolve.";

        if (similar.Count > 0)
        {
            return message + string.Concat(similar.Select(name => $" Did you mean '{name}'? Retry with containerName: '{name}'."));
        }

        var outline = string.IsNullOrEmpty(root.SyntaxTree.FilePath)
            ? string.Empty
            : $" To list the file's types and members, call {ToolCallHint.Call("GetFileOutline", ("filePath", root.SyntaxTree.FilePath))}.";
        return message + " No type declared in this file has a similar name." + outline + reportOption;
    }

    /// <summary>
    /// Async form of <see cref="SyntaxTargetMessages.BuildContainerNotFoundMessage(SyntaxNode, string)"/>: the same message, plus a pointer to up to three
    /// other documents in the solution that declare a type with the same bare name. An other-file hit means the type
    /// exists, so the "does not exist" sentence is then left out.
    /// </summary>
    public static async Task<string> BuildContainerNotFoundMessageAsync(Solution solution, SyntaxNode root, string requestedName, CancellationToken cancellationToken)
    {
        var bareName = SyntaxTargetResolver.NormalizeTypeName(requestedName);
        var localPath = root.SyntaxTree.FilePath;
        var hits = new List<string>();
        foreach (var project in solution.Projects)
        {
            foreach (var document in project.Documents)
            {
                if (hits.Count >= 3)
                {
                    break;
                }

                if (document.FilePath != null && string.Equals(document.FilePath, localPath, PathComparison.Comparison))
                {
                    continue;
                }

                // Cheap text pre-filter: only parse documents that mention the name at all.
                var text = await document.GetTextAsync(cancellationToken);
                if (!text.ToString().Contains(bareName, StringComparison.Ordinal))
                {
                    continue;
                }

                var otherRoot = await document.GetSyntaxRootAsync(cancellationToken);
                var declares = otherRoot != null && otherRoot.DescendantNodes()
                    .OfType<BaseTypeDeclarationSyntax>()
                    .Any(t => t.Identifier.Text == bareName);
                if (declares)
                {
                    hits.Add(document.FilePath ?? document.Name);
                }
            }
        }

        if (hits.Count == 0)
        {
            return BuildContainerNotFoundMessage(root, requestedName, includeReportOption: true);
        }

        return BuildContainerNotFoundMessage(root, requestedName, includeReportOption: false) + $" A type named '{bareName}' is declared in {string.Join(", ", hits)}; pass that file's path as filePath.";
    }

    /// <summary>
    /// Explains a strict container miss: names the types the file declares, where the member lives,
    /// and a retry call per container, plus the exact line range to read. Behind <see cref="BuildContainerMissDetailAsync"/>.
    /// </summary>
    /// <remarks>
    /// <paramref name="retryCallTemplate"/> is the whole call to retry, with placeholders <c>{file}</c>,
    /// <c>{member}</c> and <c>{container}</c>. A top-level declaration drops its container argument.
    /// Never throws for a bad <paramref name="containerName"/>.
    /// When <paramref name="containerNotFoundMessage"/> is supplied it replaces the file-local not-found text;
    /// null keeps <see cref="BuildContainerNotFoundMessage"/>.
    /// </remarks>
    private static (string Message, IReadOnlyList<AmbiguousCandidate> Candidates) BuildContainerMissDetailCore(
        SyntaxNode root, SourceText sourceText, string memberName, string containerName, string filePath,
        string retryCallTemplate, bool methodsOnly, bool includeTypeKinds, string? containerNotFoundMessage)
    {
        var containerExists = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
            .Any(t => SyntaxTargetResolver.IsNamedContainer(t, containerName));

        var listed = SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName);
        if (!includeTypeKinds)
        {
            listed = listed.Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)).ToList();
        }

        if (methodsOnly)
        {
            listed = listed.Where(c => c.Kind is CandidateKind.Method or CandidateKind.Constructor).ToList();
        }

        var kindWord = methodsOnly ? "method or constructor" : includeTypeKinds ? "declaration" : "member";
        var parts = new List<string>
        {
            containerExists
                ? $"Type '{containerName}' declares no {kindWord} named '{memberName}' (searched the whole file '{filePath}'; type arguments optional, case-sensitive)."
                : containerNotFoundMessage ?? BuildContainerNotFoundMessage(root, containerName),
        };

        if (listed.Count > 0)
        {
            var entries = listed.Take(10).Select((c, i) =>
            {
                var label = c.ContainingTypeName is null ? $"(top level) {c.Preview}" : $"{c.ContainingTypeName}.{c.Preview}";
                return $"{i + 1}. {label} - lines {c.StartLine}-{c.EndLine}";
            });
            var more = listed.Count > 10 ? $" (+{listed.Count - 10} more)" : string.Empty;
            parts.Add($"'{memberName}' is declared in: {string.Join("; ", entries)}{more}.");
        }
        else
        {
            parts.Add($"No type in this file declares '{memberName}'; list the file's members with {ToolCallHint.Call("GetFileOutline", ("filePath", filePath))}.");
        }

        string Expand(string container, bool topLevel)
        {
            var text = topLevel
                ? System.Text.RegularExpressions.Regex.Replace(retryCallTemplate, @", \w+: ['""]\{container\}['""]", string.Empty)
                : retryCallTemplate;
            // ToolCallHint renders string values double-quoted with JSON escapes, so escape the substituted values to match.
            var escape = retryCallTemplate.Contains("\"{file}\"");
            string Fit(string value) => escape ? value.Replace("\\", "\\\\").Replace("\"", "\\\"") : value;
            return text.Replace("{file}", Fit(filePath)).Replace("{member}", Fit(memberName)).Replace("{container}", Fit(container));
        }

        if (listed.Count > 0)
        {
            var retries = listed
                .Where(c => c.ContainingTypeName is not null)
                .GroupBy(c => c.ContainingTypeName!)
                .Where(g => g.Count() == 1)
                .Take(3);
            foreach (var group in retries)
            {
                parts.Add($"Retry {Expand(group.Key, false)}.");
            }

            var topLevel = listed.Where(c => c.ContainingTypeName is null).ToList();
            if (topLevel.Count == 1)
            {
                parts.Add($"Retry {Expand(string.Empty, true)}; the declaration is top level, so omit the container.");
            }

            parts.Add($"To read exact lines: {ToolCallHint.Call("ReadFile", ("filePath", filePath), ("startLine", listed[0].StartLine.ToString()), ("endLine", listed[0].EndLine.ToString()))}.");
        }

        return (string.Join(" ", parts), SyntaxTargetResolver.BuildDeclarationCandidates(listed, sourceText, filePath));
    }

    /// <summary>
    /// Async entry point for the strict container-miss explanation. When the container is missing from
    /// this file, the not-found message also names up to three other solution files that declare a type with the
    /// same bare name (via <see cref="BuildContainerNotFoundMessageAsync"/>). Otherwise it is the plain container-miss result.
    /// </summary>
    public static async Task<(string Message, IReadOnlyList<AmbiguousCandidate> Candidates)> BuildContainerMissDetailAsync(
        Solution solution, SyntaxNode root, SourceText sourceText, string memberName, string containerName, string filePath,
        string retryCallTemplate, bool methodsOnly, bool includeTypeKinds = false, CancellationToken cancellationToken = default)
    {
        var containerExists = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
            .Any(t => SyntaxTargetResolver.IsNamedContainer(t, containerName));
        string? containerNotFoundMessage = containerExists
            ? null
            : await BuildContainerNotFoundMessageAsync(solution, root, containerName, cancellationToken);
        return BuildContainerMissDetailCore(root, sourceText, memberName, containerName, filePath, retryCallTemplate, methodsOnly, includeTypeKinds, containerNotFoundMessage);
    }

    /// <summary>
    /// <see cref="SyntaxTargetResolver.BuildHintForCandidates"/> plus, for an "ambiguous" outcome over plain overloads or constructors of one type, the working next
    /// call. Member does not read a signature out of memberName (the lookup compares the bare identifier), so the call it names selects the
    /// overload by passing that overload's declaration line as contextSnippet. Falls back to the plain hint when the candidates are not all
    /// methods/constructors of one type, or no declaration line picks out a single candidate.
    /// </summary>
    public static string BuildOverloadHintForCandidates(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode, SourceText sourceText, string filePath, string operation, string memberName)
    {
        var hint = SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode);
        if (failureMode != "ambiguous" || candidates.Count < 2 || candidates.Any(c => c.Kind == CandidateKind.LocalFunction))
        {
            return hint;
        }

        if (!candidates.All(c => c.Node is MethodDeclarationSyntax or ConstructorDeclarationSyntax) || candidates.Select(c => c.ContainingTypeName).Distinct().Count() != 1)
        {
            return hint;
        }

        // The snippet lookup ignores whitespace and case, so compare the declaration lines the same way.
        var lines = candidates.Select(c => DeclarationLine(c.Node, sourceText)).ToList();
        var squeezed = lines.Select(l => string.Concat(l.Where(ch => !char.IsWhiteSpace(ch))).ToLowerInvariant()).ToList();
        if (squeezed.Any(s => s.Length == 0) || squeezed.Distinct().Count() != squeezed.Count)
        {
            return hint;
        }

        // The first candidate whose line is not contained in another candidate's line (Foo(int a) is inside Foo(int a, int b) only without the closing paren).
        var pick = Enumerable.Range(0, squeezed.Count).FirstOrDefault(i => !squeezed.Where((_, j) => j != i).Any(other => other.Contains(squeezed[i], StringComparison.Ordinal)), -1);
        if (pick < 0)
        {
            return hint;
        }

        var next = ToolCallHint.Next("Member", "to act on that overload; use another candidate's declaration line as contextSnippet for a different one.",
            ("filePath", filePath), ("operation", operation), ("memberName", memberName), ("contextSnippet", lines[pick]));
        return $"{hint} These {candidates.Count} candidates are overloads of '{memberName}' that differ by signature. A signature in memberName is not matched, so select one by passing its declaration line as contextSnippet. {next}";
    }

    /// <summary>
    /// <see cref="SyntaxTargetResolver.BuildHintForCandidates"/> plus, for an "ambiguous" outcome, the working next call of the Inline tool: containerName
    /// when every candidate sits in a differently named type, otherwise the declaration line of a candidate as contextSnippet (when the lines differ and
    /// one is not contained in another). Falls back to the plain hint when neither picks out a single candidate.
    /// </summary>
    public static string BuildInlineHint(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode, SourceText sourceText, string filePath, string kindWire, string targetName)
    {
        var hint = SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode);
        if (failureMode != "ambiguous" || candidates.Count < 2)
        {
            return hint;
        }

        var containers = candidates.Select(c => c.ContainingTypeName).ToList();
        if (containers.All(name => !string.IsNullOrEmpty(name)) && containers.Distinct().Count() == containers.Count)
        {
            var byContainer = ToolCallHint.Next("Inline", "to inline the declaration in that type; use another candidate's type as containerName for a different one.",
                ("filePath", filePath), ("targetName", targetName), ("kind", kindWire), ("containerName", containers[0]!));
            return $"{hint} {byContainer}";
        }

        // The snippet lookup ignores whitespace and case, so compare the declaration lines the same way.
        var lines = candidates.Select(c => InlineDeclarationLine(c.Node, targetName, sourceText)).ToList();
        var squeezed = lines.Select(l => string.Concat(l.Where(ch => !char.IsWhiteSpace(ch))).ToLowerInvariant()).ToList();
        if (squeezed.Any(s => s.Length == 0) || squeezed.Distinct().Count() != squeezed.Count)
        {
            return hint;
        }

        for (var i = 0; i < squeezed.Count; i++)
        {
            var contained = false;
            for (var j = 0; j < squeezed.Count; j++)
            {
                contained |= j != i && squeezed[j].Contains(squeezed[i], StringComparison.Ordinal);
            }

            if (!contained)
            {
                var bySnippet = ToolCallHint.Next("Inline", "to inline that declaration; use another candidate's declaration line as contextSnippet for a different one.",
                    ("filePath", filePath), ("targetName", targetName), ("kind", kindWire), ("contextSnippet", lines[i]));
                return $"{hint} {bySnippet}";
            }
        }

        return hint;
    }

    private static string InlineDeclarationLine(SyntaxNode node, string name, SourceText sourceText)
    {
        SyntaxToken identifier = default;
        switch (node)
        {
            case MethodDeclarationSyntax method:
                identifier = method.Identifier;
                break;
            case VariableDeclaratorSyntax declarator:
                identifier = declarator.Identifier;
                break;
            case FieldDeclarationSyntax or LocalDeclarationStatementSyntax:
                var variables = node is FieldDeclarationSyntax field ? field.Declaration.Variables : ((LocalDeclarationStatementSyntax)node).Declaration.Variables;
                foreach (var variable in variables)
                {
                    if (variable.Identifier.Text == name)
                    {
                        identifier = variable.Identifier;
                    }
                }

                break;
        }

        return identifier == default ? string.Empty : sourceText.Lines.GetLineFromPosition(identifier.SpanStart).ToString().Trim();
    }

    private static string DeclarationLine(SyntaxNode node, SourceText sourceText)
    {
        var identifier = node switch
        {
            MethodDeclarationSyntax m => m.Identifier,
            ConstructorDeclarationSyntax c => c.Identifier,
            _ => default,
        };
        return identifier == default ? string.Empty : sourceText.Lines.GetLineFromPosition(identifier.SpanStart).ToString().Trim();
    }
}
