using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>
/// Builds, for every candidate of a refused lookup, the selector values verified to pick exactly that candidate. Each lookup
/// supplies the values a candidate could be selected by and a <c>narrow</c> function that applies the lookup's own rules to
/// its whole candidate set.
/// </summary>
public static class CandidateSelectionBuilder
{
    // Bit order is the order the keys are tried in.
    private const int NameKey = 1;
    private const int ContainerKey = 2;
    private const int PreferredTargetKey = 4;
    private const int SymbolKindKey = 8;
    private const int SnippetKey = 16;
    private const int AllKeys = 31;

    /// <summary>
    /// Per candidate (same order), every minimal verified selection: subsets of its values, smallest first, kept only when
    /// <paramref name="narrow"/> returns exactly that candidate and no kept subset is contained in it. A candidate that no
    /// subset picks gets an empty list. <see cref="CandidateSelection.FilePath"/> is not a selector: it goes into every subset.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<CandidateSelection>> Build<T>(
        IReadOnlyList<T> candidates,
        Func<T, CandidateSelection> fullValues,
        Func<CandidateSelection, IReadOnlyList<T>> narrow)
    {
        var comparer = EqualityComparer<T>.Default;
        var result = new List<IReadOnlyList<CandidateSelection>>(candidates.Count);
        foreach (var candidate in candidates)
        {
            var values = fullValues(candidate);
            var present = (values.Name is null ? 0 : NameKey)
                | (values.ContainerName is null ? 0 : ContainerKey)
                | (values.PreferredTarget is null ? 0 : PreferredTargetKey)
                | (values.SymbolKind is null ? 0 : SymbolKindKey)
                | (values.ContextSnippet is null ? 0 : SnippetKey);

            var kept = new List<int>();
            var selections = new List<CandidateSelection>();
            var subsets = Enumerable.Range(1, AllKeys)
                .Where(mask => (mask & present) == mask)
                .OrderBy(mask => System.Numerics.BitOperations.PopCount((uint)mask))
                .ThenBy(mask => mask);
            foreach (var mask in subsets)
            {
                if (kept.Any(smaller => (smaller & mask) == smaller))
                {
                    continue;
                }

                var selection = Subset(values, mask);
                var picked = narrow(selection);
                if (picked.Count == 1 && comparer.Equals(picked[0], candidate))
                {
                    kept.Add(mask);
                    selections.Add(selection);
                }
            }

            result.Add(selections);
        }

        return result;
    }

    /// <summary>
    /// The context snippet for a declaration whose one-line snippet is <paramref name="line"/>: that text when it occurs once
    /// in the file, otherwise the first two-line widening (with the next line, then with the previous line unless that is an
    /// attribute line) that occurs once and that <paramref name="selects"/> accepts, otherwise the one-line text unchanged.
    /// </summary>
    public static string WidenedSnippet(SourceText text, TextSpan line, Func<string, bool> selects)
    {
        var single = text.ToString(line);
        if (SnippetLookup.TryResolve(text, single, null, null, out _, out _))
        {
            return single;
        }

        var index = text.Lines.GetLineFromPosition(line.Start).LineNumber;
        var widened = new List<string>();
        if (index + 1 < text.Lines.Count)
        {
            var next = text.Lines[index + 1];
            if (!string.IsNullOrWhiteSpace(next.ToString()))
            {
                widened.Add(text.ToString(TextSpan.FromBounds(line.Start, next.End)).TrimEnd());
            }
        }

        if (index > 0)
        {
            var previous = text.Lines[index - 1];
            var trimmed = previous.ToString().TrimStart();
            if (trimmed.Length > 0 && trimmed[0] != '[')
            {
                var start = previous.End - trimmed.Length;
                widened.Add(text.ToString(TextSpan.FromBounds(start, line.End)));
            }
        }

        return widened.FirstInOrderOrDefault(s => SnippetLookup.TryResolve(text, s, null, null, out _, out _) && selects(s)) ?? single;
    }

    /// <summary>The span of a line without its indentation and trailing whitespace.</summary>
    public static TextSpan TrimmedLine(SourceText text, int lineIndex)
    {
        var line = text.Lines[lineIndex];
        var content = line.ToString();
        var start = line.Start + content.Length - content.TrimStart().Length;
        return TextSpan.FromBounds(start, Math.Max(start, line.Start + content.TrimEnd().Length));
    }

    private static CandidateSelection Subset(CandidateSelection values, int mask) => new()
    {
        Name = (mask & NameKey) != 0 ? values.Name : null,
        ContainerName = (mask & ContainerKey) != 0 ? values.ContainerName : null,
        PreferredTarget = (mask & PreferredTargetKey) != 0 ? values.PreferredTarget : null,
        SymbolKind = (mask & SymbolKindKey) != 0 ? values.SymbolKind : null,
        ContextSnippet = (mask & SnippetKey) != 0 ? values.ContextSnippet : null,
        FilePath = values.FilePath,
    };
}
