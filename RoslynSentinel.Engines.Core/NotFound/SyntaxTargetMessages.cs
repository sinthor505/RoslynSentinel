using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>
/// Builds the miss and ambiguity messages for <see cref="SyntaxTargetResolver"/> lookups (container not found,
/// container miss detail, overload hints), split out of the resolver; syntax-only and stateless.
/// </summary>
public static class SyntaxTargetMessages
{

    /// <summary>
    /// The message for a container that could not be found, without retry sentences. Each similar declared name carries a <see cref="RetryTargetHint"/> fact, and a miss with no similar name
    /// carries a <see cref="DeclarationNotFoundHint"/> fact.
    /// </summary>
    public static NotFoundText DescribeContainerNotFound(SyntaxNode root, string requestedName)
        => DescribeContainerNotFoundCore(root, requestedName, includeReportOption: true);

    /// <summary>
    /// Shared body of <see cref="DescribeContainerNotFound(SyntaxNode, string)"/>. With
    /// <paramref name="includeReportOption"/> false the "does not exist" sentence is left out, for callers that
    /// append other-file hits (the type then exists).
    /// </summary>
    private static NotFoundText DescribeContainerNotFoundCore(SyntaxNode root, string requestedName, bool includeReportOption)
    {
        var declared = root.DescendantNodes()
            .OfType<BaseTypeDeclarationSyntax>()
            .Select(t => t.Identifier.Text)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var filePath = root.SyntaxTree.FilePath;
        var hasPath = !string.IsNullOrEmpty(filePath);
        var reportOption = includeReportOption
            ? " " + SpeculativeAdvice.Resolve($"A type named '{requestedName}' that no file declares does not exist.")
            : string.Empty;
        var facts = new List<IEngineHint>();

        if (declared.Count == 0)
        {
            if (hasPath)
            {
                facts.Add(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, filePath));
            }

            return new NotFoundText(
                $"No type named '{requestedName}' was found - this file declares no types at all. " +
                "Check the filePath." + reportOption,
                facts);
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
            facts.AddRange(similar.Take(3).Select(name =>
                new RetryTargetHint(new CandidateSelection { Name = name }, FailedValue: requestedName, CorrectedValue: name)));
            return new NotFoundText(
                message + string.Concat(similar.Select(name => $" Did you mean '{name}'?")),
                facts);
        }

        if (hasPath)
        {
            facts.Add(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, filePath));
        }

        return new NotFoundText(message + " No type declared in this file has a similar name." + reportOption, facts);
    }

    /// <summary>
    /// Async form of <see cref="DescribeContainerNotFound(SyntaxNode, string)"/>: the same facts, plus a pointer to up to three
    /// other documents in the solution that declare a type with the same bare name. An other-file hit means the type
    /// exists, so the "does not exist" sentence is then left out.
    /// </summary>
    public static async Task<NotFoundText> DescribeContainerNotFoundAsync(Solution solution, SyntaxNode root, string requestedName, CancellationToken cancellationToken)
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
            return DescribeContainerNotFoundCore(root, requestedName, includeReportOption: true);
        }

        var core = DescribeContainerNotFoundCore(root, requestedName, includeReportOption: false);
        return core with
        {
            Message = core.Message + $" A type named '{bareName}' is declared in {string.Join(", ", hits)}; pass that file's path as filePath.",
        };
    }

    /// <summary>
    /// Fact-based explanation of a strict container miss. The container-not-found text comes first, then the
    /// declarations of the member (or a <see cref="DeclarationNotFoundHint"/>), then a <see cref="ReadTargetHint"/> for the
    /// first declaration. The candidate rows carry their own retry call.
    /// </summary>
    private static NotFoundText DescribeContainerMissCore(
        SyntaxNode root, SourceText sourceText, string memberName, string containerName, string filePath,
        bool methodsOnly, bool includeTypeKinds, NotFoundText? containerNotFound)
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
        var parts = new List<string>();
        var facts = new List<IEngineHint>();

        if (containerExists)
        {
            parts.Add($"Type '{containerName}' declares no {kindWord} named '{memberName}' (searched the whole file '{filePath}'; type arguments optional, case-sensitive).");
        }
        else
        {
            var notFound = containerNotFound ?? DescribeContainerNotFound(root, containerName);
            parts.Add(notFound.Message);
            facts.AddRange(notFound.Facts);
        }

        if (listed.Count > 0)
        {
            var entries = listed.Take(10).Select((c, i) =>
            {
                var label = c.ContainingTypeName is null ? $"(top level) {c.Preview}" : $"{c.ContainingTypeName}.{c.Preview}";
                return $"{i + 1}. {label} - lines {c.StartLine}-{c.EndLine}";
            });
            var more = listed.Count > 10 ? $" (+{listed.Count - 10} more)" : string.Empty;
            parts.Add($"'{memberName}' is declared in: {string.Join("; ", entries)}{more}.");
            facts.Add(new ReadTargetHint(filePath, StartLine: listed[0].StartLine, EndLine: listed[0].EndLine));
        }
        else
        {
            parts.Add($"No type in this file declares '{memberName}'.");
            if (!string.IsNullOrEmpty(filePath))
            {
                facts.Add(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, filePath));
            }
        }

        return new NotFoundText(string.Join(" ", parts), facts, SyntaxTargetResolver.BuildDeclarationCandidates(listed, sourceText, filePath));
    }

    /// <summary>
    /// Async entry point for the fact-based container-miss explanation. When the container is missing from this file, the
    /// not-found facts come from <see cref="DescribeContainerNotFoundAsync"/>; otherwise it is the plain container-miss result.
    /// </summary>
    public static async Task<NotFoundText> DescribeContainerMissAsync(
        Solution solution, SyntaxNode root, SourceText sourceText, string memberName, string containerName, string filePath,
        bool methodsOnly, bool includeTypeKinds = false, CancellationToken cancellationToken = default)
    {
        var containerExists = root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
            .Any(t => SyntaxTargetResolver.IsNamedContainer(t, containerName));
        NotFoundText? containerNotFound = containerExists
            ? null
            : await DescribeContainerNotFoundAsync(solution, root, containerName, cancellationToken);
        return DescribeContainerMissCore(root, sourceText, memberName, containerName, filePath, methodsOnly, includeTypeKinds, containerNotFound);
    }

    /// <summary>
    /// The overload-aware spelling of <see cref="SyntaxTargetResolver.BuildHintForCandidates"/>. The overload that a retry selects is on each candidate row,
    /// so the message is the shared fact sentence; the extra parameters are kept for the callers.
    /// </summary>
    public static string BuildOverloadHintForCandidates(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode, SourceText sourceText, string filePath, string operation, string memberName)
        => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode);

    /// <summary>
    /// The Inline tool's spelling of <see cref="SyntaxTargetResolver.BuildHintForCandidates"/>. The container or snippet that a retry selects is on each
    /// candidate row, so the message is the shared fact sentence; the extra parameters are kept for the callers.
    /// </summary>
    public static string BuildInlineHint(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode, SourceText sourceText, string filePath, string kindWire, string targetName)
        => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode);
}
