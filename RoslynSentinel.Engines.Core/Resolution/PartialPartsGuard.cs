using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>
/// Refuses a partial type whose parts sit in several files where the caller needs one file to write into or read from.
/// Facts only: one candidate row per part (file and line).
/// </summary>
public static class PartialPartsGuard
{
    /// <summary>
    /// Returns the match's node when all its parts share one file (or there is no match); throws ToolAmbiguousMatchException,
    /// one row per part, when the parts are in two or more files.
    /// </summary>
    public static T? RequireOneFile<T>(PartialMatch<T>? match, string kind, string name) where T : SyntaxNode
    {
        if (match is null)
        {
            return null;
        }

        RequireOneFile(match.Parts, kind, name);
        return match.Node;
    }

    /// <summary>Throws ToolAmbiguousMatchException, one row per node, when <paramref name="parts"/> are in two or more files.</summary>
    public static void RequireOneFile<T>(System.Collections.Generic.IReadOnlyList<T> parts, string kind, string name) where T : SyntaxNode
    {
        var files = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var part in parts)
        {
            files.Add(part.SyntaxTree.FilePath ?? string.Empty);
        }

        if (files.Count < 2)
        {
            return;
        }

        var declarations = new System.Collections.Generic.List<(SyntaxNodeCandidate, Microsoft.CodeAnalysis.Text.SourceText, string)>();
        foreach (var part in parts)
        {
            var text = part.SyntaxTree.GetText();
            declarations.Add((SyntaxTargetResolver.DescribeNode(part, name, text), text, part.SyntaxTree.FilePath ?? string.Empty));
        }

        var candidates = SyntaxTargetResolver.BuildDeclarationRows(declarations, System.Linq.Enumerable.Range(0, System.Math.Min(10, declarations.Count)).ToList());
        throw new ToolAmbiguousMatchException($"{kind} '{name}' is a partial type declared in {files.Count} files ({parts.Count} parts).", candidates);
    }
}
