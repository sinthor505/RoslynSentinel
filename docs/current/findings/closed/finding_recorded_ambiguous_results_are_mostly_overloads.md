# Finding: recorded Ambiguous results from name-keyed tools are mostly same-type overloads, and a container selector cannot resolve them

**Status:** CLOSED (closed in the 2026-12-24 doc cleanup). Plan 3 fixed `GetMethodSource` and plan 4 ([plan_resolver_reads_and_ratchet](../../plans/closed/plan_resolver_reads_and_ratchet.md)) fixed the `Search` half.

Earlier status: OPEN 2026-12-09. Plan 3 ([plan_resolver_selector_parameters](../../plans/closed/plan_resolver_selector_parameters.md)) fixed `GetMethodSource`; the `Search` half goes to plan 4.

**Measured 2026-12-14:** transcript-wide follow-up (Claude sessions and evals, 493 refusals, including ReplaceSnippet/ReplaceRange which this finding excludes): [finding_ambiguous_refusals_in_practice_and_widening_coverage](finding_ambiguous_refusals_in_practice_and_widening_coverage.md).

## Context

Probe P2 of the resolver plan 3 design (2026-12-09, `explore-tier2` run at HEAD `fd68f006`). Question: of the Ambiguous results
real callers hit, how many would a `containerName`-style selector have resolved and how many need an overload selector. Sources:
real session transcripts under `C:\Users\Administrator\.claude\projects\c--Users-Administrator-source-repos-RoslynSentinel\`
(256 unique Ambiguous tool results, 236 name-keyed, reduced to 150 distinct cases by collapsing repeats of the same name);
journal `*.calls.jsonl` (volume only, no candidates); eval `agent.log` files under
`..\RoslynSentinel-ScratchDir\ModelTestingResults\` (163 Ambiguous failures, 93 name-keyed, from 5 distinct fixture cases).
Counts are the probe's own parses, not figures from the digests. The recovery figures use a heuristic (the next call within 8
calls that mentions the same target). The class split comes from each message's `structuredDetail` (candidate count against
distinct containing types).

## What is broken

150 distinct real cases:

| Class | Cases | Share | What resolves it |
| --- | --- | --- | --- |
| Overloads in one type (79 plain, plus combined and constructor shapes) | 86 | 57% | a signature or snippet |
| Same name in different types | 38 | 25% | `containerName` |
| Type name against a same-named member | 23 | 15% | a kind or `filePath` selector |
| Snippet text matching 2-3 places | 3 | 2% | `lineBefore` |

By tool (distinct cases): `Search` 93 (34 cross-type, 27 overloads, 23 type-versus-member), `GetMethodSource` 53 (49
overloads, 5 of them constructor sets), `ReadFile` 2, `Member` 1, `ExtractMembers` 1. The same type name in different namespaces
or projects never appeared. In 48 of 105 `GetMethodSource` events a `containerName` was already supplied and could not help. For
`Search`, 18 of 29 overload events already had `containingType`.

Recovery: after 63 of 105 `GetMethodSource` events a `ReadFile` with `startLine`/`endLine` followed within 8 calls (median gap 2,
none of those `ReadFile` calls failed); 16 retried `GetMethodSource` and 13 of them failed again. `Search`: 73 of 126 events
retried `Search`, 33 of them switching to `mode: text`. Evals: ambiguity cleared on the next call in 33 of 33 `ChangeSignature`
retries (each included `contextSnippet`), 23 of 26 `Member` and 19 of 26 `Search` retries; the failures after that were
unrelated (`TargetIneligible`, `ValidationFailed`).

`GetMethodSource` today accepts only a bare identifier for `methodName`
(`WorkspaceReadNavigationService.cs:358`, `GetMethodOrCtorName` at `:1722`); its error offers `containerName` retries only for
types with exactly one candidate and a `ReadFile` line range from the first candidate (`BuildAmbiguousMethodError`, `:254-298`).
`symbolKind` on `Search` is ignored in references mode (journal `2026-11-24_fc4fe313.md:3`).

## Root cause

Narrowing parameters are uneven. `GetMethodSource` has a container and no way to name one overload, and `OverloadAmbiguityHintTests`
pins that a signature inside `memberName` is not matched. Not traced beyond that.

## Why it matters

The caller needs one extra `ReadFile` call per overload ambiguity, and about 1 in 6 retries repeats a selector that cannot help.

## Recommendation

Decided in plan 3: `GetMethodSource` and `ChangeSignature` accept a signature inside `methodName` (`ChangeSignature` also a
`containerName`), and `FindReferences` exposes `containingType`. Open for plan 4: a signature inside `query` and `symbolKind`
honoured for `Search(references/callers)`. Not decided: `GetCallGraph` and the other tools (no real-session case; add per tool
when one bites, per [reference_selector_gap_options](../../references/reference_selector_gap_options.md)).

## Out of scope

`ReplaceSnippet` and `ReplaceRange` (snippet-keyed, 46 and 39 Ambiguous results): text anchors, parent D3. Not checked: recovery
for the `Member`, `ReadFile` and `ExtractMembers` cases; whether partial classes appear in the same-type overload sets.
