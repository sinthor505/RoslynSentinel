using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Services.Core.Navigation;

/// <summary>The recovery pass of a text search with no visible hit: counts relaxed candidates and reports one verified retry.</summary>
public static class ZeroHitRecovery
{
    // Spelled as the caller of Search(mode: text) writes it; the recovery pass's own parameter is called pattern.
    private const string SearchQueryInput = "query";

    // Recovery pass (empty visible result only): at most this many relaxed candidates are counted,
    // each capped per project, so the extra scan stays cheap. Relaxed hits are never returned.
    private const int RecoveryCandidateLimit = 6;
    private const int RecoveryCountCapPerProject = 1000;

    // Kind: 0 = same pattern with fileGlob dropped, 1 = dotted-name prefix (Foo.Bar.Baz -> Foo.Bar, Foo),
    // 2 = one alternative of a '|' alternation. Candidates are literal case-insensitive substrings.
    // An empty list means there is nothing to relax (no fileGlob, no dotted name, no '|'), and the
    // recovery pass is skipped entirely.
    private static List<(string Text, bool DropGlob, int Kind)> BuildRelaxationCandidates(string pattern, string? fileGlob, bool globMatchedAnyDocument)
    {
        var candidates = new List<(string Text, bool DropGlob, int Kind)>();
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return candidates;
        }

        var hasGlob = !string.IsNullOrEmpty(fileGlob);
        if (hasGlob)
        {
            candidates.Add((pattern, true, 0));
        }

        // Glob-kept candidates cannot hit when the glob matched no document at all.
        var globKeptCanHit = !hasGlob || globMatchedAnyDocument;
        if (globKeptCanHit && Regex.IsMatch(pattern, @"^\w+(\.\w+)+$"))
        {
            var segments = pattern.Split('.');
            for (var length = segments.Length - 1; length >= 1; length--)
            {
                candidates.Add((string.Join(".", segments.Take(length)), false, 1));
            }
        }

        if (globKeptCanHit && pattern.Contains('|'))
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { pattern };
            foreach (var alternative in pattern.Split('|').Select(a => a.Trim()).Where(a => a.Length > 0))
            {
                if (seen.Add(alternative))
                {
                    candidates.Add((alternative, false, 2));
                }
            }
        }

        return candidates.Take(RecoveryCandidateLimit).ToList();
    }

    private static string FormatRecoveryCount(IReadOnlyDictionary<string, int> perProject)
    {
        var sum = perProject.Values.Sum();
        return perProject.Values.Any(c => c >= RecoveryCountCapPerProject) ? $"{sum}+" : sum.ToString();
    }

    private static List<KeyValuePair<string, int>> TopRecoveryProjects(IReadOnlyDictionary<string, int> perProject)
    => perProject.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Take(3).ToList();

    // Runs only when a text search has no visible hit: ONE extra flattened parallel pass counts literal
    // case-insensitive substring hits (no regex) for the relaxed candidates, split into visible and
    // hidden test-project hits and per project. The result is advice text only - relaxed matches are
    // never returned as hits. Returns null when there is nothing to relax or no candidate hit anything.
    internal static async Task<(string Text, RetryInputsHint Retry)?> BuildRecoveryHintAsync(
        IReadOnlyList<(Document Document, string ProjectName, bool IsTest)> documents,
        string pattern, string? fileGlob, bool includeTests, bool effectiveIncludeTests,
        int globMatchedDocCount, string? solutionRoot, CancellationToken cancellationToken)
    {
        var candidates = BuildRelaxationCandidates(pattern, fileGlob, globMatchedDocCount > 0);
        if (candidates.Count == 0)
        {
            return null;
        }

        var hasGlob = !string.IsNullOrEmpty(fileGlob);
        var visible = candidates.Select(_ => new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase)).ToArray();
        var inTests = candidates.Select(_ => new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase)).ToArray();
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Environment.ProcessorCount, TaskScheduler = TaskScheduler.Default };

        await Parallel.ForEachAsync(documents, options, async (item, ct) =>
        {
            var (document, projectName, isTest) = item;
            var globOk = !hasGlob || SearchGlob.Matches(new FilePathWrapper(document.FilePath ?? "", solutionRoot), fileGlob!);
            var active = new List<int>();
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].DropGlob || globOk)
                {
                    active.Add(i);
                }
            }

            if (active.Count == 0)
            {
                return;
            }

            var text = await document.GetTextAsync(ct);
            var counts = new int[candidates.Count];
            foreach (var line in text.ToString().Split('\n'))
            {
                foreach (var i in active)
                {
                    if (line.IndexOf(candidates[i].Text, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        counts[i]++;
                    }
                }
            }

            foreach (var i in active)
            {
                var added = Math.Min(counts[i], RecoveryCountCapPerProject);
                if (added == 0)
                {
                    continue;
                }

                // Candidates that keep the glob share the main pass's view rule; a glob-dropped candidate
                // no longer has the glob naming a test project, so only the includeTests argument counts.
                var hiddenDoc = isTest && !(candidates[i].DropGlob ? includeTests : effectiveIncludeTests);
                (hiddenDoc ? inTests[i] : visible[i]).AddOrUpdate(projectName, added, (_, existing) => Math.Min(RecoveryCountCapPerProject, existing + added));
            }
        });

        var entries = new List<string>();
        for (var i = 0; i < candidates.Count; i++)
        {
            var visibleCount = visible[i].Values.Sum();
            var testCount = inTests[i].Values.Sum();
            if (visibleCount == 0 && testCount == 0)
            {
                continue;
            }

            var label = candidates[i].DropGlob ? $"the same pattern outside fileGlob '{fileGlob}'" : $"'{candidates[i].Text}'";
            string Top(ConcurrentDictionary<string, int> d) => string.Join(", ", TopRecoveryProjects(d).Select(kv => $"{kv.Key} {kv.Value}{(kv.Value >= RecoveryCountCapPerProject ? "+" : string.Empty)}"));
            if (visibleCount > 0)
            {
                var entry = $"{FormatRecoveryCount(visible[i])} for {label} ({Top(visible[i])})";
                if (testCount > 0)
                {
                    entry += $", plus {FormatRecoveryCount(inTests[i])} in test projects ({Top(inTests[i])}; hidden because includeTests is false)";
                }
                entries.Add(entry);
            }
            else
            {
                entries.Add($"{FormatRecoveryCount(inTests[i])} in test projects for {label} ({Top(inTests[i])}; hidden because includeTests is false)");
            }
        }

        if (entries.Count == 0)
        {
            return null;
        }

        // Suggestion: prefer candidates with visible hits, glob-dropped first, then the longest dotted prefix
        // (most specific), then the alternative with the most hits; fall back to test-project-only candidates.
        int? Pick(Func<int, bool> hasHits)
        {
            var ranked = Enumerable.Range(0, candidates.Count)
                .Where(hasHits)
                .OrderBy(i => candidates[i].Kind)
                .ThenBy(i => candidates[i].Kind == 2 ? -(visible[i].Values.Sum() + inTests[i].Values.Sum()) : i)
                .ToList();
            return ranked.Count > 0 ? ranked[0] : null;
        }

        var fromTestsOnly = false;
        var pick = Pick(i => visible[i].Count > 0);
        if (pick == null)
        {
            pick = Pick(i => inTests[i].Count > 0);
            fromTestsOnly = true;
        }

        // The relaxed counts above ran against the documents, so the repeated call is verified to hit: it is reported as a fact for Rendering.
        // A project-directory glob alternative is not offered: only one ready call is reported.
        var chosen = candidates[pick!.Value];
        var set = new Dictionary<string, string>();
        var remove = new List<string>();
        if (chosen.DropGlob)
        {
            remove.Add("fileGlob");
        }
        else
        {
            set[SearchQueryInput] = chosen.Text;
        }

        if (fromTestsOnly)
        {
            set["includeTests"] = "true";
        }

        return ($"0 matches for '{pattern}'; {string.Join("; ", entries)}.", new RetryInputsHint(set, remove));
    }
}
