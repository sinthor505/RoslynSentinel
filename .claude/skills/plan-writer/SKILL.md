---
name: plan-writer
description: Checks and slicing rules for writing a plan doc (docs/current/plans/plan_<slug>.md) that a dispatcher can run without repairing it - verified names, contract-skeleton first step for new code, slices sized to implementer tiers, runnable Done-when, lane and tool per slice. Load before writing or reworking a plan, or brief a plan-writing subagent with this file's path.
---

# Writing a plan a dispatcher can run as written

The shape (sections, step fields, slicing comment) is `docs/current/templates/plan.md`; follow it.
This skill adds the checks a template cannot express. Every mistake left in a plan is paid once per
slice by a Haiku implementer, so fix it here.

A plan that moves an area into its own project (a split out of `Common` or any project): copy the step
template and checklists in `docs/current/references/reference_splitting_functionality_out_of_common.md`.

## 1. Verify every name

- Each file path, type, member and signature the plan names: confirm it exists with `Search`
  (`mode: symbol` or a declaration-kind mode) or `GetFileOutline`. A name that will be created by the
  plan is marked `(new)`.
- Quote existing signatures as they are in source, not from memory or another doc. This applies to
  names quoted in the Decision log too, not only in the steps.
- Existence is not usability. For each thing a step uses, also confirm:
  - it is accessible from where the step uses it (`internal` helper reused from another project, a
    private member behind a keep-mode move);
  - the test project that needs it references the project that holds it (`Tests.Server` cannot see
    `Tests.Harness`; a fixture lives where the unit-test projects can reach it);
  - the tool a step names is active in the stated mode or toolset, and has the parameter under test
    (`Member` has no `validateOnApply`; `ApplyDiff` needs a mode not on the default eval surface);
  - each new path is not git-ignored (`git check-ignore`, e.g. `*.json`);
  - for a changed contract, count or output shape: the tests that assert the old behaviour are in the
    step's Files (`Search(mode: references)` over the test projects).
- For a change to an existing member, measure its blast radius (`InspectSymbol(aspect: blastRadius)` or
  `Search(mode: references)`) and put the count in the step; a large count makes it a sweep or a
  migration-first sequence (new member beside the old, `[Obsolete("Use X")]`, callers in slices).

## 2. Contract skeleton first (new code)

When the plan adds new types or members that reference each other, Step 1 lands them as a skeleton in
one compile-green write: types, fields, properties, and every method with its final signature and a
body of `throw new NotImplementedException(); // TODO: implement (Step <n>)`. The server rejects only
errors an edit introduces, so once the skeleton is in, bodies, callers and tests can be written in any
order and in parallel lanes, with no co-dependent edit ordering.

- One write per file (`CreateFile`/`WriteFile` for a new file, one `batchEdits` call for an existing
  one), definitions before users. Name that call in the step.
- Signatures in the skeleton are the contract the later slices rely on. A signature you are unsure of
  goes in "Risks and open decisions" with the slices that depend on it.
- A new `[McpServerTool]` attribute goes on only when the body is implemented (discovery registers it); that
  and the class's `ToolClassRegistry.ModeToToolClasses` entry are their own later step.
- The last step searches for leftover stubs (`Search(mode: text, query: "NotImplementedException")`
  over the plan's files) and fails if any remain. Stubs compile and build clean, so nothing else
  catches them.
- Not for a single-slice change, or for edits to existing code (use migration-first there).

## 3. Size each slice

- Read `.claude/implementer-tiers.json` and size each slice to the current depth (`D`) or sweep (`S`)
  tier: files, edits, call sites, projects. Over the limit: split it, or mark it `implementer-senior`.
- Per slice, state the lane (`implementer`, `implementer-sweep`, `implementer-senior`, `test-writer`)
  and, for a sweep, the exact call-site-updating tool call (`RenameSymbol`, `ChangeSignature`,
  `MethodSignature`) or the repeated `ReplaceSnippet` batch pattern.
- Slices meant to run as a pair do not depend on each other; disjoint files preferred, a shared file only
  under `dispatch-implementer`, "Which slices can pair". A pair names who
  builds (one `Build`/`RunTest` at a time: the lanes edit, the dispatcher builds once). A pair whose tests
  reference the sibling's new members needs a skeleton step first.
- Put a per-step table in the plan's Execution rules: step, files, edits, call sites, projects, tier
  limit, lane. A count over the limit is split or marked `implementer-senior`.
- Order steps so no intermediate commit leaves a behaviour window (a token-match step before the
  re-indent step it needs); a step that cannot compile alone is merged or preceded by a skeleton.
- A step that needs calendar time or a host that may be busy is marked out-of-run.
- Each step carries a **Defaults** line: ties go to the lower-risk option; a budget is raised to
  measured + N; counts go by distinct path unless stated; behaviour the step does not specify is a
  RESCOPE, not an extra.

## 3a. Effort scale (shared by all skills and questions)

One scale, in this repo's units, not hours. Every plan step carries one tag; so do options in an
owner question (in the option label, e.g. `Arm-conditional text [S] (Recommended)`) and TODO.md
entries (trailing `; effort S`).
- **S**: a direct edit (up to ~3 edits in 2 files) or one implementer slice.
- **M**: several slices or one `implementer-senior` job, within one session.
- **L**: an orchestrator batch or more than one session; the approach is known.
- **DS**: needs a design session (`plan-design`) before it can be sized. A state, not a fourth size;
  it is replaced by S/M/L once designed. (Not `D`, which reads as implementer tier `D1`; not `P`/`PL`,
  which read as parked or an existing plan.)

Omit the tag when options cost the same or the choice is wording or preference. When an option defers
work, show both parts: `[S now, M later]`.

## 4. Done when is a call

Write each "Done when" as something the implementer can run: `Build` 0 errors (name the level when it
matters), or a named diagnostic gone. Tests are named (class and method) for the dispatcher to run;
implementers never run tests.

## 5. Before handing over

- Every step has Files, Depends on (the real prerequisite), Effect, Change, Done when, Defaults, lane,
  and an effort tag (section 3a).
- Every tool route a step relies on has a probe record (`plan-design` phase 4, "Tool probes"), and every
  cap, threshold or budget cites its source and, for a schema or description change, its character delta
  against the budget test headroom.
- The plan carries a "Run mode" line (recommended mode and why; template) and, where another session or
  plan overlaps, the owning session, held files and baseline pin.
- Open questions are in "Risks and open decisions" with options and a recommendation, not routed around.
- DTO additions follow the `dto-conventions` skill (reuse or a NEW-DTO justification in the step).
- A new MCP tool step lists both parts (CLAUDE.md, Architecture): its class in a `Tools.*` project and the class's
  `ToolClassRegistry.ModeToToolClasses` entry.
