# Plan: <what will be implemented, in one line>

**Status:** <DRAFT | APPROVED | IN PROGRESS | IMPLEMENTED> <YYYY-MM-DD>. <One sentence; commit hashes once built.>

**Worktree:** <..\RoslynSentinel-wt-<slug>; omit the line to work in main. Rules:
references/reference_autonomous_run_conventions.md, "Worktree runs".>

**Part of:** <[parent plan or proposal](link), and which part of it this is. Omit the line if none; rules in
`references/reference_next_steps_block.md`.>

## Problem
<!-- What is wrong and the evidence. Link the proposal/design doc if one exists. -->

## Original intent
<!-- Only the owner changes this section; the direction checks compare against it.
     Goal, non-goals, hard requirements (must hold) apart from aims (nice to have), why the work is wanted,
     and the parent's target state (link, one sentence). Say which parts of this plan are interim, and the
     phase that replaces them. -->

## Decision
<!-- The chosen approach, stated up front. Each answer: date, the choice in words, one line of why. -->

## Anchors
<!-- Verified facts the steps rely on, one row each; no line numbers. Kinds, Expect forms and the verify
     script: plan-writer skill, section 1a. -->

| Kind | Target | Expect |
| --- | --- | --- |
| symbol | `M:Namespace.Type.Member(System.String)` | exists; public |
| type | `Namespace.Type` | exists; visible to test project X |
| path | `src/Project/NewFile.cs` | absent (new); not git-ignored |
| tool | `Search.mode` | parameter exists; on toolset X |
| refs | `M:Namespace.Type.Member(System.String)` | 12 |
| snippet | `src/Project/File.cs`: `exact text` | 1 match |
| slice | Step 2: 3 files, 4 edits, 1 project | within tier D1 |
| probe | `MoveMember` on a static member | probe record: Decision 2026-12-19 |
| number | 1700 lines in `File.cs` | `(Get-Content File.cs).Count` |

## Execution rules
<!-- Rules that apply to every step: build gates, test baselines, tooling constraints. Omit if none.
     Run mode: <Batched | Direct>, one line of why. Batched is the default; Direct only for a small plan
     that needs no supervision (implement-plan, phase 3).
     Overlap (when another session or plan touches the same area): owning session, files it holds, how
     each baseline is pinned (a commit or checkout, never a HOLD message).
     Sizing table (plan-writer, section 3): step, files, edits, call sites, projects, tier limit, lane. -->

Run mode: <Batched | Direct - why>.

## Steps
<!-- One sub-heading per step, in order. Definitions before the call sites that use them.
     Slice for parallel lanes (two implementing agents at most; they share bin/obj):
     - Depends on the real prerequisite, not the previous step: a step needing only an earlier helper can pair with
       its siblings right after it.
     - A sweep over many sites: make the inventory Step 1 and derive the slice map from it.
     - Slices meant to run as a pair do not depend on each other; disjoint files preferred (a shared file only for
       different members, one commit). A large file with many sites gets a prep slice that adds shared factories, so the sites become one mechanical sweep rather than many sequential slices.
     - New tests go in per-slice test files; update shared pinned assertions in one slice.
     - A separate test step depends only on the slice it tests and pairs with the next independent slice
       ("Pairs with: Step N+1"), so tests for one slice are written while the next is implemented.
     - Mark each slice text-neutral (new members with no callers, consumer fixes) or behaviour-changing (wire text,
       output shape) and schedule text-neutral slices first, so a hold (another plan's A/B baseline, a review)
       does not idle the run. This is an ordering tip: never shape a design to stay text-neutral. Name any cross-plan baseline dependency in Risks.
     - New types/members that reference each other: Step 1 is a compile-green contract skeleton (final signatures,
       `throw new NotImplementedException(); // TODO: implement (Step n)` bodies); the last step finds no stubs left.
     Checks before handing over (verified names, tier sizing, lane per slice): the plan-writer skill. -->

### Step 1 - <name>
- Files: <paths>
- Depends on: <step numbers, or none>
- Effect: <text-neutral | behaviour-changing: what a caller or model sees differently>
- Change: <what, concretely>
- Done when: <verifiable condition, e.g. Build 0 errors, named test passes>
- Defaults: <tie-break and extras rule, e.g. lower-risk option on a tie; a budget raised to measured + N; unspecified behaviour is a RESCOPE>
- Effort: <S | M | L | DS; scale in the plan-writer skill, section 3a>
<!-- Test, eval or LIVE step: state the outcome classes it reports (ideal vs limit, one named class per outcome),
     not just pass/fail. See reference_model_eval_procedure.md, "Scoring design". -->

## Out of scope
<!-- Deliberately excluded. -->

## Risks and open decisions
<!-- Anything unverified. Do not route around an open question; flag it. -->
