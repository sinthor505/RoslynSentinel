using System.Globalization;
using System.Text;

using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Core.SnippetMatching
{
    /// <summary>
    /// Turns a failed <see cref="SnippetMatchResult"/> into a <see cref="ToolException"/> whose text always carries the
    /// file's own copy-ready candidates (slice 3b of the whitespace-tolerance proposal, "Candidates in every failure"),
    /// so a weak model recovers on its next turn by copying text instead of reconstructing it.
    /// <list type="bullet">
    /// <item><b>NoMatch</b>: the tiers and case mode probed, the snippet echoed with visible whitespace, then the ranked
    /// closest windows as the file's literal lines, or the explicit statement that nothing close exists.</item>
    /// <item><b>MatchedLooserThanRequested</b>: each near-match as the file's literal lines plus the structured
    /// differences as plain statements; never presented as applied.</item>
    /// <item><b>Ambiguous / StillAmbiguous</b>: every candidate in file order with its literal lines and the values that
    /// select it, the filter trail when selectors ran.</item>
    /// <item><b>SelectorMismatch / AdjacentLineMismatch</b>: the candidates the filter removed, with selecting values.</item>
    /// <item><b>InvalidDisambiguator</b>: which selector is malformed and why.</item>
    /// </list>
    /// Rules: candidate lines are the file's text verbatim in a fenced block with nothing added to them; candidates are
    /// ranked or in file order before any truncation and the omitted count is stated; the message never exceeds
    /// <see cref="MaxMessageChars"/> (only the best-ranked candidate is ever shortened); output is deterministic, and
    /// everything the formatter itself writes is ASCII (the file's own lines are reproduced verbatim). No paths, stack
    /// traces or exception text are included.
    /// </summary>
    public static class SnippetErrorFormatter
    {
        /// <summary>Upper bound on the length of a message: the successor to ContextHelper's 2000-character diagnosis cap, sized for whole candidates.</summary>
        internal const int MaxMessageChars = 6000;

        /// <summary>Most lines of the snippet echoed back in a no-match message.</summary>
        internal const int MaxEchoLines = 8;

        private const int MaxEchoLineChars = 100;
        private const int MaxDifferenceTextChars = 80;
        private const int MaxDifferencesListed = 8;
        private const int MaxParameterEchoChars = 200;
        private const int FooterReserveChars = 450;
        private const int MinFirstCandidateChars = 400;

        private sealed record Candidate(string Heading, IReadOnlyList<string> Notes, IReadOnlyList<string> Lines);

        /// <summary>
        /// Builds the exception for a failed result. Throws <see cref="InvalidOperationException"/> for
        /// <see cref="SnippetMatchOutcome.Matched"/> (a success has no error), like the removed legacy ContextErrorBuilder.
        /// </summary>
        /// <param name="result">The failed result from <see cref="SnippetResolver"/>.</param>
        /// <param name="sourceText">The text the lookup ran against; the source of every candidate line.</param>
        /// <param name="snippet">The snippet exactly as the caller sent it (echoed in a no-match message).</param>
        /// <param name="snippetLabel">The caller's parameter name for the snippet (for example oldContent or contextSnippet), used in the wording.</param>
        /// <param name="memberNameAt">Maps a character offset to its enclosing member name, to name each candidate's member; optional.</param>
        /// <param name="selectorsSupported">True when the calling tool accepts matchLine (and withinMember); changes the advice and adds matchLine to each candidate.</param>
        /// <param name="adjacentLinesSupported">True when the calling tool still accepts lineBefore/lineAfter; false (ReplaceSnippet) keeps them out of the advice, candidate values and tie notes.</param>
        public static ToolException Build(
            SnippetMatchResult result, SourceText sourceText, string snippet, string snippetLabel,
            Func<int, string?>? memberNameAt = null, bool selectorsSupported = false, bool adjacentLinesSupported = true)
        {
            ArgumentNullException.ThrowIfNull(result);
            ArgumentNullException.ThrowIfNull(sourceText);
            ArgumentNullException.ThrowIfNull(snippet);
            ArgumentNullException.ThrowIfNull(snippetLabel);

            switch (result.Outcome)
            {
                case SnippetMatchOutcome.NoMatch:
                    return BuildNoMatch(result, sourceText, snippet, snippetLabel);

                case SnippetMatchOutcome.MatchedLooserThanRequested:
                    return BuildLooser(result, snippetLabel);

                case SnippetMatchOutcome.Ambiguous:
                    return BuildAmbiguous(result, sourceText, snippetLabel, memberNameAt, selectorsSupported, adjacentLinesSupported, stillAmbiguous: false);

                case SnippetMatchOutcome.StillAmbiguous:
                case SnippetMatchOutcome.TrueTie:
                    return BuildAmbiguous(result, sourceText, snippetLabel, memberNameAt, selectorsSupported, adjacentLinesSupported, stillAmbiguous: true);

                case SnippetMatchOutcome.SelectorMismatch:
                    return BuildSelectorMismatch(result, sourceText, snippetLabel, memberNameAt, selectorsSupported, adjacentLinesSupported);

                case SnippetMatchOutcome.AdjacentLineMismatch:
                    return BuildAdjacentLineMismatch(result, sourceText, snippetLabel, memberNameAt, selectorsSupported, adjacentLinesSupported);

                case SnippetMatchOutcome.InvalidDisambiguator:
                    return BuildInvalidDisambiguator(result, selectorsSupported, adjacentLinesSupported);

                case SnippetMatchOutcome.Matched:
                    throw new InvalidOperationException(
                        "SnippetMatchOutcome.Matched is a success outcome; there is no error to build for it.");

                default:
                    throw new ArgumentOutOfRangeException(nameof(result), result.Outcome, "Unhandled SnippetMatchOutcome.");
            }
        }

        // The typed facts a snippet failure carries; Rendering turns them into the tool-call advice.
        private static IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> FactsFor(bool editContentNoMatch, bool truncated)
        {
            var facts = new List<RoslynSentinel.Common.EngineHints.IEngineHint>();
            if (editContentNoMatch)
            {
                facts.Add(new SnippetHint(SnippetHintKey.EditContentNoMatch));
            }

            if (truncated)
            {
                facts.Add(new SnippetHint(SnippetHintKey.CandidateTruncated));
            }

            return facts;
        }

        /// <summary>Projects a lookup result onto its wire-safe shape.</summary>
        public static SnippetFailureDetail ToFailureDetail(SnippetMatchResult result)
        {
            return new SnippetFailureDetail(
                result.Outcome.ToString(),
                result.RequestedTolerance.ToString(),
                result.RequestedCaseMode.ToString(),
                result.TiersProbed.Select(tier => tier.ToString()).ToList(),
                result.ClosestWindows,
                result.ClosestWindowTotalCount,
                result.NearMatchTotalCount,
                result.FilterTrail,
                result.CandidatesBeforeSelectors,
                result.CandidatesAfterSelectors,
                result.InvalidParameterName,
                result.InvalidParameterValue);
        }

        // ---- NoMatch ----

        private static ToolNotFoundException BuildNoMatch(SnippetMatchResult result, SourceText sourceText, string snippet, string label)
        {
            if (string.IsNullOrWhiteSpace(snippet))
            {
                return new ToolNotFoundException(
                    $"{label} is empty or whitespace only, so there is nothing to look for and nothing was searched. " +
                    $"No candidates exist: the file's windows are scored against the text of {label}, and it has none.", missingTargetKind: MissingTargetKinds.Snippet, snippet: SnippetErrorFormatter.ToFailureDetail(result));
            }

            var sb = new StringBuilder();

            // Transcription diagnoses come first: they name the likely cause outright, so a weak model does not spend
            // turns guessing at line endings or encoding.
            var escapedQuotes = DescribeEscapedQuotes(result, snippet, label);
            if (escapedQuotes is not null)
            {
                sb.Append(escapedQuotes).Append('\n');
            }

            var literalEscapes = escapedQuotes is null ? DescribeLiteralEscapeSequences(result, sourceText, snippet, label) : null;
            if (literalEscapes is not null)
            {
                sb.Append(literalEscapes).Append('\n');
            }

            var markup = DescribeToolMarkup(result, snippet, label);
            if (markup is not null)
            {
                sb.Append(markup).Append('\n');
            }

            sb.Append($"{label} was not found: it matches nothing at any whitespace tolerance probed.");
            sb.Append('\n').Append(DescribeProbe(result));

            // An escaped-quote diagnosis already names the differing lines; a first-difference line would only repeat it.
            // The literal-escape diagnosis names only the sequences, not the line, so the first difference is kept with it.
            var firstDifference = escapedQuotes is null ? DescribeFirstDifference(result, snippet, label) : null;
            if (firstDifference is not null)
            {
                sb.Append('\n').Append(firstDifference);
            }

            sb.Append('\n').Append(DescribeEcho(snippet, label));

            if (result.ClosestWindows.Count == 0)
            {
                sb.Append('\n').Append(
                    $"No candidates: no window of the file reaches a similarity of {SnippetCandidateFinder.MinClosestWindowScore.ToString("0.00", CultureInfo.InvariantCulture)} " +
                    $"to your {label}, so there is no close text to show. " +
                    (literalEscapes is null
                        ? "The text does not appear in the file that was searched."
                        : "Unescaping its literal escape sequences gives text that matches or nearly matches the file."));
                return new ToolNotFoundException(sb.ToString(), missingTargetKind: MissingTargetKinds.Snippet, snippet: SnippetErrorFormatter.ToFailureDetail(result))
                {
                    Facts = FactsFor(label == "oldContent", truncated: false),
                };
            }

            sb.Append('\n').Append(
                $"Closest windows in the file, best first (the file's own text, as written in the file):");
            var candidates = result.ClosestWindows
                .Select((w, i) => new Candidate(
                    $"Window {i + 1} (starts at line {w.StartLine}, score {w.Score.ToString("0.00", CultureInfo.InvariantCulture)}):",
                    Array.Empty<string>(), w.ActualLines))
                .ToList();
            ListCandidates(sb, candidates, result.ClosestWindowTotalCount, "window(s)", out var truncated);
            return new ToolNotFoundException(sb.ToString(), missingTargetKind: MissingTargetKinds.Snippet, snippet: SnippetErrorFormatter.ToFailureDetail(result))
            {
                Facts = FactsFor(label == "oldContent", truncated),
            };
        }

        // ---- MatchedLooserThanRequested ----

        // TODO: AmbiguityAdvice still orders the caller,
        // and the escaped-quote, literal-escape and tool-markup diagnoses ("Send real newlines", "remove ..."); reword them as facts
        // and options in a later slice (outside inventory rows C6a-C6e).
        private static ToolMatchedLooserTierException BuildLooser(SnippetMatchResult result, string label)
        {
            var tier = result.NearMatches is [var firstNear, ..] ? firstNear.LowestTier : result.RequestedTolerance;
            var sb = new StringBuilder();
            sb.Append($"{label} matched only at a looser whitespace tolerance than this call accepts: it matches at {tier}, ");
            sb.Append($"but this call requires {result.RequestedTolerance}. The near-match was NOT used and nothing was applied.");
            sb.Append('\n').Append($"The file's own text for each near-match is shown below; sent unchanged as {label}, it matches at {result.RequestedTolerance}.");
            sb.Append('\n').Append(DescribeProbe(result));

            var total = Math.Max(result.NearMatchTotalCount, result.NearMatches.Count);
            var candidates = new List<Candidate>();
            for (var i = 0; i < result.NearMatches.Count; i++)
            {
                var near = result.NearMatches[i];
                var notes = new List<string>();
                // A LineEnding difference is not why the call was rejected when the requested tier already tolerates it
                // (ReplaceSnippet requests IgnoreLineEndings), so it is left out of the listing.
                var differences = near.Differences
                    .Where(d => !(d.Kind == SnippetDifferenceKind.LineEnding && result.RequestedTolerance >= WhitespaceTolerance.IgnoreLineEndings))
                    .ToList();
                if (differences.Count == 0)
                {
                    notes.Add($"- no per-line whitespace difference could be isolated; the file's text below matches your {label} at {near.LowestTier}.");
                }
                else
                {
                    foreach (var difference in differences.Take(MaxDifferencesListed))
                    {
                        notes.Add("- " + DescribeDifference(difference));
                    }

                    if (differences.Count > MaxDifferencesListed)
                    {
                        notes.Add($"- ({differences.Count - MaxDifferencesListed} more difference(s) not listed)");
                    }
                }

                notes.Add("File text at this location:");
                candidates.Add(new Candidate(
                    $"Near-match {i + 1} of {total} (starts at line {near.StartLine}, matches at {near.LowestTier}); differences from your {label}:",
                    notes, near.ActualLines));
            }

            ListCandidates(sb, candidates, total, "near-match(es)", out var truncated);
            return new ToolMatchedLooserTierException(sb.ToString()) { Facts = FactsFor(false, truncated) };
        }

        private static string DescribeDifference(SnippetDifference d)
        {
            var where = d.FileLine > 0 ? $" (file line {d.FileLine})" : string.Empty;
            var prefix = $"line {d.Line}: ";
            switch (d.Kind)
            {
                case SnippetDifferenceKind.LeadingWhitespace:
                    return $"{prefix}file has {DescribeWhitespace(d.Got, "leading")}, snippet has {DescribeWhitespace(d.Expected, "leading")}{where}";
                case SnippetDifferenceKind.TrailingWhitespace:
                    return $"{prefix}file has {DescribeWhitespace(d.Got, "trailing")}, snippet has {DescribeWhitespace(d.Expected, "trailing")}{where}";
                case SnippetDifferenceKind.LineEnding:
                    return $"{prefix}the file ends this line with {d.Got}, the snippet has {d.Expected}{where}";
                case SnippetDifferenceKind.InteriorWhitespace:
                    return $"{prefix}whitespace inside the line differs: file has \"{Quote(d.Got, MaxDifferenceTextChars)}\", " +
                           $"snippet has \"{Quote(d.Expected, MaxDifferenceTextChars)}\"{where}";
                default:
                    return $"{prefix}{d.Kind}{where}";
            }
        }

        private static string DescribeWhitespace(string whitespace, string position)
        {
            if (whitespace.Length == 0)
            {
                return "none";
            }

            var spaces = whitespace.Count(c => c == ' ');
            var tabs = whitespace.Count(c => c == '\t');
            var other = whitespace.Length - spaces - tabs;
            var parts = new List<string>();
            if (spaces > 0)
            {
                parts.Add($"{spaces} {position} {(spaces == 1 ? "space" : "spaces")}");
            }

            if (tabs > 0)
            {
                parts.Add($"{tabs} {position} {(tabs == 1 ? "tab" : "tabs")}");
            }

            if (other > 0)
            {
                parts.Add($"{other} other {position} whitespace {(other == 1 ? "character" : "characters")}");
            }

            return string.Join(" and ", parts);
        }

        // ---- Ambiguous family ----

        private static ToolAmbiguousMatchException BuildAmbiguous(
            SnippetMatchResult result, SourceText sourceText, string label, Func<int, string?>? memberNameAt,
            bool selectorsSupported, bool adjacentLinesSupported, bool stillAmbiguous)
        {
            var matches = result.Matches;
            var candidates = DescribeMatches(sourceText, matches, memberNameAt, selectorsSupported, adjacentLinesSupported, out var anyMember, out var before, out var after);
            var sb = new StringBuilder();
            if (stillAmbiguous)
            {
                sb.Append($"{label} is still ambiguous: {matches.Count} matches remain after the selectors you supplied.");
                AppendTrail(sb, result);
                sb.Append('\n').Append("Narrow it further: ").Append(AmbiguityAdvice(label, selectorsSupported, adjacentLinesSupported, anyMember));
            }
            else
            {
                var tier = matches is [var first, ..] ? first.Tier.ToString() : result.RequestedTolerance.ToString();
                sb.Append($"{label} is ambiguous: it matches {matches.Count} places in the file (at {tier}). Select one: ");
                sb.Append(AmbiguityAdvice(label, selectorsSupported, adjacentLinesSupported, anyMember));
            }

            sb.Append('\n').Append("Candidates in file order (the file's own text, with the values that select each):");
            var listed = ListCandidates(sb, candidates, matches.Count, "candidate(s)", out var truncated);
            AppendTieNote(sb, label, selectorsSupported, adjacentLinesSupported, before, after, listed);
            return new ToolAmbiguousMatchException(sb.ToString(), snippet: SnippetErrorFormatter.ToFailureDetail(result)) { Facts = FactsFor(false, truncated) };
        }

        private static string AmbiguityAdvice(string label, bool selectorsSupported, bool adjacentLinesSupported, bool anyMember)
        {
            // TODO: parameter-name advice belongs in Rendering
            var member = anyMember ? " (and withinMember where listed)" : string.Empty;
            if (!adjacentLinesSupported)
            {
                return $"pass matchLine{member} copied from one candidate below, or widen {label} with a neighbouring line.";
            }

            if (!selectorsSupported)
            {
                return $"pass lineBefore and/or lineAfter copied verbatim from one candidate below, or widen {label} so it matches one place only.";
            }

            return $"pass matchLine{member} copied from one candidate below, optionally with lineBefore/lineAfter, or widen {label} so it matches one place only.";
        }

        private static ToolNotFoundException BuildSelectorMismatch(
            SnippetMatchResult result, SourceText sourceText, string label, Func<int, string?>? memberNameAt, bool selectorsSupported, bool adjacentLinesSupported)
        {
            var matches = result.PreFilterMatches;
            var supplied = SuppliedSelectors(result, "matchLine", "withinMember");
            var candidates = DescribeMatches(sourceText, matches, memberNameAt, selectorsSupported, adjacentLinesSupported, out _, out var before, out var after);
            var sb = new StringBuilder();
            sb.Append($"{label} was found ({matches.Count} match(es)), but not at the {supplied} you supplied; nothing was located.");
            AppendTrail(sb, result);
            sb.Append('\n').Append(
                $"Candidates in file order (the file's own text, with the matchLine/withinMember values that select each):");
            var listed = ListCandidates(sb, candidates, matches.Count, "candidate(s)", out var truncated);
            AppendTieNote(sb, label, selectorsSupported, adjacentLinesSupported, before, after, listed);
            return new ToolNotFoundException(sb.ToString(), missingTargetKind: MissingTargetKinds.Snippet, snippet: SnippetErrorFormatter.ToFailureDetail(result)) { Facts = FactsFor(false, truncated) };
        }

        private static ToolNotFoundException BuildAdjacentLineMismatch(
            SnippetMatchResult result, SourceText sourceText, string label, Func<int, string?>? memberNameAt, bool selectorsSupported, bool adjacentLinesSupported)
        {
            var matches = result.SelectorSurvivors.Count > 0 ? result.SelectorSurvivors : result.PreFilterMatches;
            var supplied = SuppliedSelectors(result, "lineBefore", "lineAfter");
            var candidates = DescribeMatches(sourceText, matches, memberNameAt, selectorsSupported, adjacentLinesSupported, out _, out var before, out var after);
            var sb = new StringBuilder();
            sb.Append($"{label} was found ({matches.Count} match(es)), but not next to the {supplied} you supplied; nothing was located. ");
            sb.Append("lineBefore/lineAfter must be the single real line immediately before/after the match.");
            if (!adjacentLinesSupported)
            {
                sb.Append($" lineBefore/lineAfter are deprecated for this tool; matchLine or a wider {label} selects a match instead.");
            }

            AppendTrail(sb, result);
            sb.Append('\n').Append(
                $"Candidates in file order (the file's own text, with the {(adjacentLinesSupported ? "lineBefore/lineAfter values that select each" : "matchLine value that selects each")}):");
            var listed = ListCandidates(sb, candidates, matches.Count, "candidate(s)", out var truncated);
            AppendTieNote(sb, label, selectorsSupported, adjacentLinesSupported, before, after, listed);
            return new ToolNotFoundException(sb.ToString(), missingTargetKind: MissingTargetKinds.Snippet, snippet: SnippetErrorFormatter.ToFailureDetail(result)) { Facts = FactsFor(false, truncated) };
        }

        private static string SuppliedSelectors(SnippetMatchResult result, params string[] names)
        {
            var supplied = result.FilterTrail.Select(s => s.Selector).Where(n => names.Contains(n, StringComparer.Ordinal)).ToList();
            return string.Join("/", supplied.Count > 0 ? supplied : names.ToList());
        }

        private static void AppendTrail(StringBuilder sb, SnippetMatchResult result)
        {
            if (result.FilterTrail.Count == 0)
            {
                return;
            }

            sb.Append('\n').Append(
                $"Selectors applied ({result.CandidatesBeforeSelectors} candidate(s) before selectors): " +
                string.Join(", ", result.FilterTrail.Select(s => $"{s.Selector} removed {s.Removed}")) + ".");
        }

        private static List<Candidate> DescribeMatches(
            SourceText sourceText, IReadOnlyList<SnippetMatch> matches, Func<int, string?>? memberNameAt, bool selectorsSupported, bool adjacentLinesSupported,
            out bool anyWithinMember, out List<string> beforeValues, out List<string> afterValues)
        {
            string? MemberOf(SnippetMatch m) => memberNameAt?.Invoke(SnippetSelectorFilter.FirstNonWhitespacePosition(sourceText, m));

            // A member name only separates a match when no other candidate is in a member of that name.
            var members = matches.Select(MemberOf).ToList();
            var uniqueMembers = selectorsSupported && memberNameAt != null
                ? members.Where(n => !string.IsNullOrEmpty(n)).GroupBy(n => n!, StringComparer.Ordinal)
                    .Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            anyWithinMember = uniqueMembers.Count > 0;

            beforeValues = new List<string>();
            afterValues = new List<string>();
            var candidates = new List<Candidate>();
            for (var i = 0; i < matches.Count; i++)
            {
                var match = matches[i];
                var firstLine = sourceText.Lines.GetLinePosition(match.Start).Line;
                var lastLine = sourceText.Lines.GetLinePosition(Math.Max(match.Start, match.Start + match.Length - 1)).Line;
                var lines = new List<string>();
                for (var l = firstLine; l <= lastLine; l++)
                {
                    lines.Add(sourceText.Lines[l].ToString());
                }

                var before = firstLine > 0 ? sourceText.Lines[firstLine - 1].ToString().Trim() : "(start of file)";
                var after = lastLine < sourceText.Lines.Count - 1 ? sourceText.Lines[lastLine + 1].ToString().Trim() : "(end of file)";
                beforeValues.Add(before);
                afterValues.Add(after);

                var member = members[i];
                var inMember = string.IsNullOrEmpty(member) ? string.Empty : $", in {member}";
                var span = firstLine == lastLine ? $"line {firstLine + 1}" : $"lines {firstLine + 1}-{lastLine + 1}";
                var selectors = new StringBuilder();
                if (selectorsSupported)
                {
                    var anchorLine = sourceText.Lines.GetLinePosition(SnippetSelectorFilter.FirstNonWhitespacePosition(sourceText, match)).Line + 1;
                    if (!string.IsNullOrEmpty(member) && uniqueMembers.Contains(member))
                    {
                        selectors.Append($"withinMember=\"{member}\" ");
                    }

                    selectors.Append($"matchLine={anchorLine} ");
                }

                if (adjacentLinesSupported)
                {
                    selectors.Append($"lineBefore=\"{before}\" lineAfter=\"{after}\"");
                }

                candidates.Add(new Candidate(
                    $"Candidate {i + 1} of {matches.Count} ({span}{inMember}):", new[] { selectors.ToString().TrimEnd() }, lines));
            }

            return candidates;
        }

        private static void AppendTieNote(
            StringBuilder sb, string label, bool selectorsSupported, bool adjacentLinesSupported, List<string> before, List<string> after, int listed)
        {
            if (!adjacentLinesSupported)
            {
                return;
            }

            var groups = Enumerable.Range(0, Math.Min(listed, before.Count))
                .GroupBy(i => (before[i], after[i])).Where(g => g.Count() > 1);
            foreach (var group in groups)
            {
                var numbers = string.Join(" and ", group.Select(i => i + 1));
                sb.Append('\n').Append(
                    $"Candidates {numbers} have identical surrounding lines, so lineBefore/lineAfter cannot tell them apart. " +
                    (selectorsSupported
                        ? $"Use matchLine (and withinMember where listed), or widen {label}."
                        : $"Widen {label} with distinguishing text, or use a different tool."));
            }
        }

        // ---- InvalidDisambiguator ----

        // TODO: C6f: an invalid selector is an InvalidArgument condition (a malformed matchLine/lineBefore/lineAfter), not a lookup miss;
        // it is returned as ToolNotFoundException, so the caller sees the NotFound code. Reclassify when the codes are revisited.
        private static ToolNotFoundException BuildInvalidDisambiguator(SnippetMatchResult result, bool selectorsSupported, bool adjacentLinesSupported)
        {
            var name = result.InvalidParameterName ?? "selector";
            var value = Quote(result.InvalidParameterValue ?? string.Empty, MaxParameterEchoChars);
            switch (name)
            {
                case "lineBefore":
                case "lineAfter":
                    var direction = name == "lineAfter" ? "after" : "before";
                    return new ToolNotFoundException(
                        $"Invalid argument: {name} must be a single line, but the supplied value spans multiple lines: \"{value}\". " +
                        $"Pass only the one real source line immediately {direction} the match (the nearest distinguishing line, not a multi-line block).", missingTargetKind: MissingTargetKinds.Snippet, snippet: SnippetErrorFormatter.ToFailureDetail(result));

                case "withinMember":
                    var alternative = !adjacentLinesSupported ? "matchLine" : selectorsSupported ? "matchLine, lineBefore or lineAfter" : "lineBefore or lineAfter";
                    return new ToolNotFoundException(
                        $"Invalid argument: withinMember (\"{value}\") cannot be applied here because member names cannot be resolved for this lookup. " +
                        $"Remove withinMember and narrow with {alternative} instead.", missingTargetKind: MissingTargetKinds.Snippet, snippet: SnippetErrorFormatter.ToFailureDetail(result));

                default:
                    return new ToolNotFoundException(
                        $"Invalid argument: {name} (\"{value}\") is not a usable selector value for this lookup. Remove it or correct it.", missingTargetKind: MissingTargetKinds.Snippet, snippet: SnippetErrorFormatter.ToFailureDetail(result));
            }
        }

        // ---- NoMatch transcription diagnoses ----

        /// <summary>A closest window at or above this score is close enough that one differing line is the likely cause.</summary>
        private const double FirstDifferenceMinScore = 0.9;

        // The snippet's lines as the matchers see them (fully blank leading and trailing lines dropped), each with its
        // 1-based line number in the snippet as received (the numbering DescribeEcho uses).
        private static List<(string Text, int Line)> ContentLines(string snippet)
        {
            var parts = SplitForEcho(snippet);
            var first = 0;
            var last = parts.Count - 1;
            while (first <= last && string.IsNullOrWhiteSpace(parts[first].Text))
            {
                first++;
            }

            while (last >= first && string.IsNullOrWhiteSpace(parts[last].Text))
            {
                last--;
            }

            var lines = new List<(string, int)>();
            for (var i = first; i <= last; i++)
            {
                lines.Add((parts[i].Text, i + 1));
            }

            return lines;
        }

        // Same equality the closest-window scoring uses (SnippetCandidateFinder.Normalize): trimmed, whitespace collapsed,
        // upper-cased under case-insensitive matching.
        private static string NormalizeForCompare(string line, SnippetCaseMode caseMode)
        {
            var collapsed = System.Text.RegularExpressions.Regex.Replace(line.Trim(), @"\s+", " ");
            return caseMode == SnippetCaseMode.CaseInsensitive ? collapsed.ToUpperInvariant() : collapsed;
        }

        private static bool SameLines(IReadOnlyList<string> yours, IReadOnlyList<string> file, SnippetCaseMode caseMode)
        {
            if (yours.Count != file.Count)
            {
                return false;
            }

            for (var i = 0; i < yours.Count; i++)
            {
                if (NormalizeForCompare(yours[i], caseMode) != NormalizeForCompare(file[i], caseMode))
                {
                    return false;
                }
            }

            return true;
        }

        // Replaces a backslash-quote pair with the quote and, when asked, a doubled backslash with one backslash.
        private static string Unescape(string line, bool includeBackslashes, ref bool sawQuote, ref bool sawBackslash)
        {
            var sb = new StringBuilder(line.Length);
            for (var i = 0; i < line.Length; i++)
            {
                if (line[i] == '\\' && i + 1 < line.Length && (line[i + 1] == '"' || (includeBackslashes && line[i + 1] == '\\')))
                {
                    if (line[i + 1] == '"')
                    {
                        sawQuote = true;
                    }
                    else
                    {
                        sawBackslash = true;
                    }

                    sb.Append(line[i + 1]);
                    i++;
                }
                else
                {
                    sb.Append(line[i]);
                }
            }

            return sb.ToString();
        }

        // When removing backslash escapes (quotes first, then quotes and doubled backslashes) makes the snippet equal one
        // of the closest windows, the model sent the text JSON- or source-escaped. Null when that is not the cause.
        private static string? DescribeEscapedQuotes(SnippetMatchResult result, string snippet, string label)
        {
            var content = ContentLines(snippet);
            if (content.Count == 0 || result.ClosestWindows.Count == 0)
            {
                return null;
            }

            foreach (var includeBackslashes in new[] { false, true })
            {
                var sawQuote = false;
                var sawBackslash = false;
                var unescaped = new List<string>(content.Count);
                var changedCount = 0;
                var firstChangedLine = 0;
                foreach (var (text, line) in content)
                {
                    var plain = Unescape(text, includeBackslashes, ref sawQuote, ref sawBackslash);
                    if (!string.Equals(plain, text, StringComparison.Ordinal))
                    {
                        changedCount++;
                        if (firstChangedLine == 0)
                        {
                            firstChangedLine = line;
                        }
                    }

                    unescaped.Add(plain);
                }

                if (changedCount == 0 || !result.ClosestWindows.Any(w => SameLines(unescaped, w.ActualLines, result.RequestedCaseMode)))
                {
                    continue;
                }

                var newContentNote = label == "oldContent"
                    ? " newContent is written to the file as sent, so escapes in it end up in the code."
                    : string.Empty;
                // TODO: The model reads this text and the file JSON-encoded, so "plain quotes (\")" arrives as (\") and the file's line as .\"; - the example shows the escaped form as the plain one (thinking smoke 192447 T8-T13: reasoning "has \"; instead of \";", oldContent kept .\"; on the line); name the characters instead of showing them, or give the corrected line in a form that survives JSON encoding
                var what = (sawQuote, sawBackslash) switch
                {
                    (true, true) => "backslash-escaped quotes (\\\") and doubled backslashes (\\\\) where the file has plain quotes (\") and single backslashes (\\)",
                    (true, false) => "backslash-escaped quotes (\\\") where the file has plain quotes (\")",
                    _ => "doubled backslashes (\\\\) where the file has single backslashes (\\)",
                };
                return $"Your {label} contains {what}: {changedCount} line(s), first at line {firstChangedLine} of {label}. With those escapes removed, {label} matches the file.{newContentNote}";
            }

            return null;
        }

        // A model that copied JSON-escaped text sends backslash-r, backslash-n, backslash-t or backslash-quote as literal
        // characters. Null unless the snippet has such a sequence and the unescaped text matches the file (or nearly does).
        // Also null when the snippet already has real newlines, or when a literal sequence occurs in the file's best-matching
        // window: then the sequence is the file's own text (for example Split('\n')), not a JSON-escaping slip.
        private static string? DescribeLiteralEscapeSequences(SnippetMatchResult result, SourceText sourceText, string snippet, string label)
        {
            if (snippet.Trim('\r', '\n').Contains('\n'))
            {
                return null;
            }

            var found = new List<string>();
            if (snippet.Contains("\\r\\n", StringComparison.Ordinal))
            {
                found.Add("\\r\\n");
            }
            else if (snippet.Contains("\\r", StringComparison.Ordinal))
            {
                found.Add("\\r");
            }

            if (snippet.Contains("\\n", StringComparison.Ordinal) && !found.Contains("\\r\\n"))
            {
                found.Add("\\n");
            }

            if (snippet.Contains("\\t", StringComparison.Ordinal))
            {
                found.Add("\\t");
            }

            if (snippet.Contains("\\\"", StringComparison.Ordinal))
            {
                found.Add("\\\"");
            }

            if (found.Count == 0)
            {
                return null;
            }

            if (result.ClosestWindows.Count > 0
                && found.Any(sequence => result.ClosestWindows[0].ActualLines.Any(l => l.Contains(sequence, StringComparison.Ordinal))))
            {
                return null;
            }

            var unescaped = snippet
                .Replace("\\r\\n", "\n", StringComparison.Ordinal)
                .Replace("\\n", "\n", StringComparison.Ordinal)
                .Replace("\\r", "\n", StringComparison.Ordinal)
                .Replace("\\t", "\t", StringComparison.Ordinal)
                .Replace("\\\"", "\"", StringComparison.Ordinal);
            var resolved = SnippetResolver.Resolve(sourceText, unescaped, WhitespaceTolerance.IgnoreAllWhitespace, SnippetCaseMode.CaseSensitive);
            var matches = resolved.Outcome != SnippetMatchOutcome.NoMatch
                || (resolved.ClosestWindows.Count > 0 && resolved.ClosestWindows[0].Score >= 0.8);
            if (!matches)
            {
                return null;
            }

            var newContentNote = label == "oldContent"
                ? " newContent is written to the file as sent, so escapes in it end up in the code."
                : string.Empty;
            return $"Your {label} contains literal escape sequences such as \\n (backslash then n) copied from JSON-escaped text: found {string.Join(", ", found)}. The file has real newlines, tabs and plain quotes in their place.{newContentNote}";
        }

        private static string? DescribeToolMarkup(SnippetMatchResult result, string snippet, string label)
        {
            // Only reported when the file's own closest text does not contain the marker (this repo's sources mention them).
            var marker = ToolCallMarkup.FindLeaked(
                snippet, m => result.ClosestWindows.Any(w => w.ActualLines.Any(l => l.Contains(m, StringComparison.Ordinal))));
            return marker is null ? null : $"Your {label} contains tool-call markup '{marker}' that is not part of the file; remove it.";
        }

        // For a close best window, names the first snippet line that differs from the file's line at the same position,
        // so a one-character transcription slip in a long snippet is visible even though the echo shows only a few lines.
        private static string? DescribeFirstDifference(SnippetMatchResult result, string snippet, string label)
        {
            if (result.ClosestWindows.Count == 0 || result.ClosestWindows[0].Score < FirstDifferenceMinScore)
            {
                return null;
            }

            var best = result.ClosestWindows[0];
            var content = ContentLines(snippet);
            for (var i = 0; i < content.Count; i++)
            {
                var (yours, line) = content[i];
                if (i >= best.ActualLines.Count)
                {
                    return $"First difference at line {line} of your {label}: yours [{Quote(yours, MaxEchoLineChars)}] / the file ends before this line.";
                }

                var file = best.ActualLines[i];
                if (NormalizeForCompare(yours, result.RequestedCaseMode) == NormalizeForCompare(file, result.RequestedCaseMode))
                {
                    continue;
                }

                // Long lines: start both excerpts just before the first differing character so it stays in view.
                var prefix = 0;
                var shorter = Math.Min(yours.Length, file.Length);
                while (prefix < shorter && yours[prefix] == file[prefix])
                {
                    prefix++;
                }

                var from = prefix > MaxEchoLineChars / 2 ? prefix - 20 : 0;
                var lead = from > 0 ? "..." : string.Empty;
                var yoursShown = lead + Quote(yours.Substring(Math.Min(from, yours.Length)), MaxEchoLineChars);
                var fileShown = lead + Quote(file.Substring(Math.Min(from, file.Length)), MaxEchoLineChars);
                return $"First difference at line {line} of your {label} (file line {best.StartLine + i}): yours [{yoursShown}] / file [{fileShown}]";
            }

            return null;
        }

        // ---- shared rendering ----

        private static string DescribeProbe(SnippetMatchResult result)
        {
            var tiers = result.TiersProbed.Count == 0 ? "not recorded" : string.Join(", ", result.TiersProbed);
            var caseMode = result.RequestedCaseMode == SnippetCaseMode.CaseInsensitive ? "case-insensitive" : "case-sensitive";
            var text = $"Probed tiers (strictest first): {tiers}. Requested tolerance: {result.RequestedTolerance}. Case mode: {caseMode}.";
            if (result.LinesExamined > 0)
            {
                text += $" Examined {result.LinesExamined} file line(s) and scored {result.WindowsExamined} window(s).";
            }

            return text;
        }

        // The snippet as received, with whitespace made visible: each line between [ and ], escapes for tab, CR, LF,
        // backslash and non-ASCII characters, and the line break after each line. Capped in lines and in characters per line.
        private static string DescribeEcho(string snippet, string label)
        {
            var parts = SplitForEcho(snippet);
            var sb = new StringBuilder();
            sb.Append($"{label} as received ({parts.Count} line(s), {snippet.Length} char(s)). Each line is shown between [ and ]; ");
            sb.Append("escapes: \\t tab, \\r CR, \\n LF, \\\\ backslash, \\uXXXX other non-ASCII; spaces are literal:");
            for (var i = 0; i < parts.Count && i < MaxEchoLines; i++)
            {
                var (text, ending) = parts[i];
                var shown = text.Length > MaxEchoLineChars ? text.Substring(0, MaxEchoLineChars) : text;
                var more = text.Length > MaxEchoLineChars ? $"...(+{text.Length - MaxEchoLineChars} chars)" : string.Empty;
                var endingText = ending.Length == 0 ? "(end)" : Visible(ending);
                sb.Append('\n').Append($"  {i + 1}: [{Visible(shown)}{more}] {endingText}");
            }

            if (parts.Count > MaxEchoLines)
            {
                sb.Append('\n').Append($"  ... {parts.Count - MaxEchoLines} more line(s) not shown");
            }

            return sb.ToString();
        }

        private static List<(string Text, string Ending)> SplitForEcho(string text)
        {
            var parts = new List<(string, string)>();
            var start = 0;
            var i = 0;
            while (i < text.Length)
            {
                var c = text[i];
                if (c == '\r' || c == '\n')
                {
                    var length = c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                    parts.Add((text.Substring(start, i - start), text.Substring(i, length)));
                    i += length;
                    start = i;
                }
                else
                {
                    i++;
                }
            }

            if (start < text.Length)
            {
                parts.Add((text.Substring(start), string.Empty));
            }

            return parts;
        }

        private static string Quote(string text, int maxChars)
        {
            var shown = text.Length > maxChars ? text.Substring(0, maxChars) : text;
            var more = text.Length > maxChars ? $"...(+{text.Length - maxChars} chars)" : string.Empty;
            return Visible(shown) + more;
        }

        private static string Visible(string text)
        {
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                switch (c)
                {
                    case '\t':
                        sb.Append("\\t");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    default:
                        if (c < 32 || c > 126)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }

                        break;
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Appends the candidates in their given order (already ranked or in file order) while they fit the message budget,
        /// then a sentence naming how many were omitted. The first candidate is always shown, shortened only if it alone
        /// exceeds the budget. Returns how many candidates were listed.
        /// </summary>
        private static int ListCandidates(StringBuilder sb, IReadOnlyList<Candidate> candidates, int totalCount, string noun, out bool truncated)
        {
            truncated = false;
            var budget = Math.Max(0, MaxMessageChars - sb.Length - FooterReserveChars);
            var listed = 0;
            foreach (var candidate in candidates)
            {
                var full = RenderCandidate(candidate, int.MaxValue, out _);
                if (full.Length + 1 <= budget)
                {
                    sb.Append('\n').Append(full);
                    budget -= full.Length + 1;
                    listed++;
                    continue;
                }

                if (listed == 0)
                {
                    sb.Append('\n').Append(RenderCandidate(candidate, Math.Max(budget, MinFirstCandidateChars), out truncated));
                    listed++;
                }

                break;
            }

            var omitted = Math.Max(totalCount, candidates.Count) - listed;
            if (omitted > 0)
            {
                sb.Append('\n').Append($"({omitted} more {noun} omitted to keep this message short.)");
            }

            return listed;
        }

        private static string RenderCandidate(Candidate candidate, int maxChars, out bool truncated)
        {
            truncated = false;
            var sb = new StringBuilder();
            sb.Append(candidate.Heading);
            foreach (var note in candidate.Notes)
            {
                sb.Append("\n  ").Append(note);
            }

            var fence = FenceFor(candidate.Lines);
            sb.Append('\n').Append(fence);
            var remaining = maxChars == int.MaxValue ? int.MaxValue : maxChars - sb.Length - fence.Length - 120;
            var shown = 0;
            foreach (var line in candidate.Lines)
            {
                if (remaining != int.MaxValue && line.Length + 1 > remaining)
                {
                    if (shown == 0)
                    {
                        sb.Append('\n').Append(line.AsSpan(0, Math.Min(line.Length, Math.Max(remaining, 40)))).Append(" (line truncated)");
                        shown++;
                    }

                    break;
                }

                sb.Append('\n').Append(line);
                if (remaining != int.MaxValue)
                {
                    remaining -= line.Length + 1;
                }

                shown++;
            }

            sb.Append('\n').Append(fence);
            if (shown < candidate.Lines.Count)
            {
                truncated = true;
                sb.Append('\n').Append($"({candidate.Lines.Count - shown} more line(s) of this candidate not shown)");
            }

            return sb.ToString();
        }

        // A fence longer than any backtick run in the lines, so a candidate that itself contains a fence cannot close it early.
        private static string FenceFor(IReadOnlyList<string> lines)
        {
            var fence = "```";
            while (lines.Any(l => l.Contains(fence, StringComparison.Ordinal)))
            {
                fence += "`";
            }

            return fence;
        }
    }
}
