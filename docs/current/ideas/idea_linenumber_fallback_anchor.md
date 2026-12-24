# Idea: line numbers as a fallback anchor when a snippet does not match

**Status:** NOT DESIGNED 2026-12-08. Owner suggestion of 2026-09-15, moved here from session memory.

## What happened
Snippet-locating edits fail when `oldContent` no longer matches exactly, for example after whitespace
drift since the last read. Raised while drafting
[plan_linebefore_lineafter_single_line_contract.md](../plans/closed/plan_linebefore_lineafter_single_line_contract.md)
and kept separate from it.

## The actual gap
A zero-match or single weak match has no positional signal to narrow a second attempt.

## Possible fixes (not decided)
- Optional `startLineNumber`/`endLineNumber` used only when the match would find zero or one candidate, as
  a search window with a few lines of leeway; never to disambiguate several real matches
  (`lineBefore`/`lineAfter` own that). Trade-off: stale line numbers are a failure mode of their own.
- Report where the closest text first diverges. Shipped since this was raised
  (`SnippetErrorFormatter.cs`, commit e8054025), and `ReplaceRange` (commit 692ac902) edits by position;
  check whether anything is still missing before designing.

## Related
Widening/member-scope coverage data relevant to line-number anchors:
[finding_ambiguous_refusals_in_practice_and_widening_coverage](../findings/closed/finding_ambiguous_refusals_in_practice_and_widening_coverage.md).
Rule for a guard parameter against a known weak-model failure: CLAUDE.md "Agent conduct" (optional or
mode-enabled; mandatory only if free for strong callers).
