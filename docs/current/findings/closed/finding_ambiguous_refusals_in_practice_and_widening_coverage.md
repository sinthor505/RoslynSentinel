# Finding: ambiguous-target refusals are rare, small and mostly symbol overloads; widening or member scope resolves 99.85% of snippet ambiguity

**Status:** CLOSED 2026-12-14 (moved in the 2026-12-24 doc cleanup). Measurement only; it is complete, and each follow-up has its own TODO.md line (retry tokens and lineBefore/lineAfter, both PARKED).

Earlier status: OPEN 2026-12-14. Measurement only; retry tokens not built (see Recommendation), follow-ups in TODO.md.

## Context

A plan-design session on 2026-12-14 considered refusal retry tokens: a short token in a retry call standing for
a pinned candidate or for a large argument the model already sent
([idea_refusal_retry_tokens.md](../../ideas/idea_refusal_retry_tokens.md)). The motivating problems were (1) the
model retyping large bodies on a retry, (2) per-candidate retry rows echoing a large body and pushing a refusal
over the offload threshold, and (3) awkward optional selectors (`lineBefore`/`lineAfter`, line numbers) that
models misuse. Before deciding, the owner asked for two probes. Both are re-runnable from the scratch root; the
scripts are not in the repo.

- **Q16, corpus scan** (`<scratch root>\plan_design_refusal_retry_tokens\q16\run.ps1`, about 20 s): every
  whitespace-normalised window of 1-3 non-blank lines in the repo's 2,247 `.cs` files (907 production, 1,340
  test; bin/obj, worktrees and generated files excluded), with exact member spans from a Roslyn parse.
- **Q17, transcript mining** (`<scratch root>\plan_design_refusal_retry_tokens\q17\run_all.ps1`, about 4 min,
  Python 3): 3,619 Claude Code session transcripts for this project (93,667 RoslynSentinel calls,
  2026-10-14 to 2026-12-15) and 16,664 deduplicated model-eval runs (135,369 calls, Aug to Dec 2026).
  Output: `refusals.csv` (one row per refusal) and `oldcontent.csv` (one row per ReplaceSnippet edit).

## What is broken

Nothing is broken; this records what refusals look like in practice so later designs start from data.

### Q17: refusals in transcripts

Markers: `errorData.errorCode == "Ambiguous"` plus the ambiguity message families (`is ambiguous - N
candidates`, `is declared N times`, `matches N places`, `lastLineText matches N lines`, `has N overloads`).

| Measure | Value |
| --- | --- |
| Ambiguous refusals | 493 (254 Claude, 239 eval); NotFound with candidates 129 |
| Refusal rate, Claude | Search 0.45%, GetMethodSource 2.2%, ReplaceSnippet 0.29% of calls |
| Cause, Claude (254) | same-type overload 137, same name different types 39, type vs member 36, duplicate snippet 28, other 14 |
| Cause, eval (239) | duplicate snippet 136, same name different types 56, same-type overload 45, other 2 |
| Refusal size (chars) | median 1,936, p90 3,074, max 14,046; none over 19,200 or 40,960; 1 offloaded |
| Largest echoed string in candidate rows | median 26, p90 214, max 712 |
| Largest string argument in the refused call | median 69, p90 666, max 4,824 (12,944 in one NotFound `Member` body) |
| Candidates per refusal | median 2, p90 5, max 21 |
| ReplaceSnippet `oldContent`, all 51,893 edits | median 1 line, p90 10, p99 41; 61% one line |

Recovery after an Ambiguous refusal:

| Measure | Claude | Eval |
| --- | --- | --- |
| First same-tool retry resolved | 33% | 39% |
| Resolved including a related call to another tool | 65% | 59% |
| No same-tool retry | 66% | 18% |
| Still failing after 3 retries | 2% | 26% |
| Selector misuse on retry | 0 | 13 lineBefore/lineAfter refused, 18 lineBefore/lineAfter on ReplaceSnippet, 7 identical retries, 20 InvalidArgument |

- The largest refusals (11.6k-14.0k chars) are `Search` listing 7 candidates for one name (partial classes such as
  `PersistentWorkspaceManager`, members such as `ValidateAndApplyAsync`); they echo no bodies. 55% of Claude
  `Search` refusals get no retry at all.
- `GetMethodSource` overload refusals (100 in Claude sessions) are followed by `ReadFile` on the same file in 67
  cases, as the message advises; 85% of those end resolved.
- Claude `ReplaceSnippet` refusals resolve on the first retry 93% of the time (13 of 14), using `matchLine` (22,
  all copied from the refusal) or `withinMember` (21, 18 copied).
- Ready-call rows (`call` in `structuredDetail`, from 2026-11-30, common from 2026-12-11): 7 of 16 Claude retries
  copied a row verbatim; first-retry success 29% with a ready call vs 33% without. Sample too small to show a gain.
- Worst eval cases: `Model_AppliesThreeChainedRefactors/20261123-172838-461` (ReplaceRange, identical retry three
  times, still Ambiguous); `ImplScenario_WidenToReadOnlyDictionary_Step1/20261124-122419-560` (Search
  `contextSnippet` ambiguous, three lineBefore/lineAfter retries, never resolved).

### Q16: how much widening a snippet needs

Non-trivial windows (not only braces, punctuation and bare keywords):

| | n=1 | n=2 | n=3 |
| --- | --- | --- | --- |
| Ambiguous within its file | 30.5% | 20.4% | 12.0% |
| Resolved by member scope alone | 80.2% | 74.3% | 78.7% |
| Minimal file-wide widening e=1 | 61.6% | 64.5% | 58.9% |
| e<=2 | 84.1% | 83.4% | 79.4% |
| Unresolved at e=5 | 2.7% | 3.2% | 4.4% |

- Widening on one side only suffices in all but about 0.4% of resolved cases.
- Unresolved by both routes (file widening up to 5 lines, or member scope plus in-member widening): 361
  occurrences, 0.13-0.16% of ambiguous non-trivial occurrences, nearly all copy-paste
  (`RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs` 117,
  `AdvancedRefactoringNormalizeCharacterizationTests.cs` 81 from string-array fixtures).

## Root cause

Not a defect. Two observations are untraced and listed as follow-ups: why `Search` returns 7 candidates for one
partial-class name, and why `GetMethodSource` refuses overloads instead of returning them (2.2% of its calls).

## Why it matters

- Problem 2 (overflow) is not observed: the offload threshold for an error-only response is 40,960 chars
  (`ToolResultMarshaller.cs:102`, `LargeResultHelper.cs`), and no refusal came within 26,000 chars of it. The
  per-row echo (`CandidateCallRenderer.SelectingCall`, TODO at `Common/Resolution/CandidateCallRenderer.cs:126`)
  is real but rarely large.
- Problem 1 (retyping) is small: the refused call's largest argument has a median of 69 chars.
- Problem 3 (selectors) is real for eval models and absent for Claude. It matches
  [issue_contextsnippet_anchor_parameters.md](../../issues/issue_contextsnippet_anchor_parameters.md). Q16 shows a
  server-chosen, server-verified widened anchor (usually one side, usually 1-2 lines) or member scope can replace
  `lineBefore`/`lineAfter` for 99.85% of snippet ambiguity in this corpus.

## Recommendation

Decided 2026-12-14 (owner): do not build retry tokens or value handles now; the idea is parked in
[idea_refusal_retry_tokens.md](../../ideas/idea_refusal_retry_tokens.md) with the conditions to revisit it.

Follow-ups, each a TODO.md line:
1. Cap large echoed values in `CandidateCallRenderer.SelectingCall` with a placeholder instead of the value
   (the TODO at `CandidateCallRenderer.cs:126`, TODO.md W12). Cheap insurance for the rare large-body case.
2. Use the Q16 numbers when the parked `lineBefore`/`lineAfter` issue is designed: server-widened, verified anchors
   in retry rows instead of caller-composed selectors.
3. Investigate the `Search` partial-class candidate lists (largest refusals, 55% abandoned) and whether
   `GetMethodSource` should return overloads rather than refuse.

Re-run both probes before relying on these numbers after a change to refusal shape or resolver behaviour.

## Out of scope

- Advanced and Experimental tools beyond what the transcripts contained.
- Claude Code truncates stored tool results over about 10k chars; the 5 largest refusal sizes were restored from
  the truncation marker and their echo sizes are lower bounds.
- Cause classes are inferred from message text; recovery is heuristic (a related call shares the file basename
  or symbol name).

## Decisions

- 2026-12-23 (todo review): Q: how to fix Search listing a partial type as separate candidates. Chose: fold the locations of one symbol into one candidate in SymbolNavigationEngine.cs:297-345; same-name different symbols still list, because a partial type is one symbol. Check: a symbol lookup of a type partial over 3 files returns one candidate.
