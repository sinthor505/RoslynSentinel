---
name: implement-plan
description: Review a plan or proposal under docs/current/, settle its open decisions with the owner, then drive it to the end - Batched mode (orchestrator per batch) by default, Direct mode (main session dispatches implementers) only for a small plan that needs no supervision - committing each slice with Plan/Closes trailers, tracking progress in a compaction-proof tracker, and closing the plan when done. Use when the user says "review and implement <plan>", "implement <plan/proposal path>" or asks to drive a plan or proposal to completion.
---

# Implement a plan

Phases 1-3 are interactive (owner present); phases 4-6 drive the plan to the end. Read
`docs/current/references/reference_autonomous_run_conventions.md` first: standing rulings,
live-window steps, tracker, dispatch modes, failures and summary are defined there. Plan doc rules
(Status line, `Plan:`/`Closes:` trailers, `plans/closed/`) are in `docs/current/templates/README.md`.
CLAUDE.md applies throughout.

## 1. Locate and review

- Resolve the doc from the name or path (`plans/plan_<slug>.md`, `proposals/proposal_<slug>.md`;
  `Glob` on `docs/current/**/*<name>*.md`; built-in tools are fine for Markdown). Several matches:
  ask which.
- **Gate (before the review).** Stop and propose `plan-design` in a fresh chat (give the command,
  `reference_next_steps_block.md`), stating how many owner decisions are open, when the doc is a proposal with open design questions, a plan with no
  `Readiness (plan-design)` Decision entry, or a plan whose "Risks and open decisions" holds more than 3
  owner decisions. Without the gate a run pays for the missing design in mid-run questions and rework.
  The owner may override; record it as an owner ruling in the tracker, then phase 2 settles them.
- **Proposal with no open design questions and no steps:** dispatch `design-doc-scribe` to draft
  `plans/plan_<slug>.md` from `templates/plan.md`, linking the proposal, and to follow
  `.claude/skills/plan-writer/SKILL.md`. Show the owner the step list before reviewing.
- **Plan with a `Readiness (plan-design)` Decision entry:** it is already settled. The review below
  shrinks to staleness: commits since the recorded hash that touch the plan's files, the plan's Anchors
  rows still valid (the script run below), overlapping work (the plan's recorded owning session, held files and baseline
  pin, and any plan or session that started in the same area since). Nothing stale: skip phase 2
  except the presence and mode question.
- Run `scripts/Verify-PlanAnchors.ps1 -Plan <plan path>` first: it is the drift check on the plan's
  Anchors rows and counts (`plan-writer` skill, section 1a). Fix or RESCOPE every MISS/CHANGED row
  before the review below; SKIP rows go to the review.
- Dispatch `explore-tier2` (`model: sonnet` for a plan over ~6 steps or crossing projects) to review
  the plan against the current source. The script covers existence, usability and counts; the review
  keeps status, well-formedness, rules, size and open questions. Per step, at most 6 lines:
  - status: done already (`Git` log for `Plan: <id>` trailers, and the code), or not started;
  - well-formed: concrete "Done when", definitions before call sites, one-way layering;
  - rules it touches: DTO conventions (`dto-conventions` skill), the two things a new MCP tool needs (its class in a `Tools.*` project and its name in a shipped toolset file, `Server.Advanced/ToolSurface/Shipped/`),
    a new `[McpServerToolType]` (live check only via `LaunchTestInstance` this session), live-window steps;
  - size: fits implementer tier D1 or S0 (`.claude/implementer-tiers.json`), or needs `implementer-senior`;
  - parallel-ready (the "Steps" comment in `templates/plan.md`): real prerequisites, independent pairs
    (disjoint files preferred), text-neutral vs behaviour-changing; propose the two-lane slice map and the text-neutral-first order,
    pairing each separate test step with the following independent slice (`dispatch-implementer`, "Pipeline");
  - new code: a contract-skeleton first step and a closing stub sweep (`plan-writer` skill, section 2);
  - design rules: `docs/current/references/reference_design_review_checklist.md`, citing the step that fails;
  - open questions, each with options and a recommendation.
  Also: another plan or session that needs a baseline before this plan's behaviour changes (an A/B eval)?
  Agree the hold point up front. Also: is another session working on it (Status IN PROGRESS by someone else, recent `Plan:` commits,
  dirty files in the plan's areas)? If so, stop and ask.

## 2. Settle

- Open decisions = the plan's "Risks and open decisions" plus the review's questions. Ask them with
  `AskUserQuestion`, up to 4 per call, recommended option first, previews for code-shape choices,
  effort tag in each option label (S/M/L/DS, `plan-writer` skill, section 3a).
- **Ask or decide, and how:** `reference_askuserquestion_conventions.md`. It also applies to every question
  asked mid-run.
- Record each answer as a dated entry in the plan's `## Decision` section. A decision too big to
  settle now is deferred with the steps that depend on it (mark them in the plan).
- **Presence and mode, asked once, in one dialog call, only for what is missing.** The invoke line may
  carry them (`/implement-plan <plan> away batched`); the plan's "Run mode" line (see
  `templates/plan.md`) is the recommended mode. Question: **will the owner be present during the run?**
  Present: mid-run decisions are asked with a recommendation. Away: they are deferred (reference,
  "Standing rulings"). Mode: phase 3.
- Set the Status line to `APPROVED <date>. <one sentence>` and commit the doc changes
  (`Git` scope `listed`, `Plan: <id>` trailer).

## 3. Choose the mode (propose, owner confirms)

- **Batched is the default.** Batches are consecutive steps sharing a code area; one orchestrator
  per batch, one batch at a time; inside a batch, up to two independent slices run in parallel
  (`dispatch-implementer`, "Concurrent C# dispatches"). Propose it unless every Direct condition below holds.
- **Direct only when the plan is small and needs no supervision:** 4 or fewer steps, each within D1 or
  S0, none needing a senior, and none of: a live eval or a model host, a step waiting on a hold or on
  another session or plan, an open or deferred decision, a step spanning calendar time. The main
  session dispatches implementers step by step (reference, "Dispatch modes"). Say which Direct
  condition fails when proposing Batched for a plan with 4 or fewer steps.

## 4. Tracker (write before the first dispatch)

Per the reference, `<kind>_<slug>` = `plan_<slug>`. The Status table has one row per plan step; Ref
is the step heading. Owner rulings include the mode and the presence answer. Each row also carries
the step's estimated effort tag (from the plan; the review's size if the plan has none) and, once
done, the actual size by the same scale (slices dispatched, senior needed, sessions spanned).

Worktree run (the plan's `Worktree:` line, or `worktree` on the invoke line): do "Worktree runs", Start,
in the reference before writing the tracker. This skill is the instruction to call `EnterWorktree` and
`ExitWorktree`.

## 5. Execute (in plan step order)

- Each slice commits with a `Plan: <id>` trailer above `Co-Authored-By` (put this in every brief).
- After each Direct step or each batch: update the tracker, mark the step in the plan doc
  (`- Done: <hash>`), update its Status line to `IN PROGRESS <date>. Steps <n-m> done (<hashes>).`,
  and commit the doc. Run tests per the reference.
- Every progress update to the owner leads with done/total, remaining, time so far and a rough time
  left, e.g. "13 of 28 slices done, 15 remaining; ~2 h so far, ~3 h left (about 10 min/slice)". Log
  each batch's duration (`duration_ms` from its notification) in the tracker and estimate from it.
- Server source changed and a step needs a live check: default `Build` (0 errors), commit, restart your own
  idle instance (a restart builds committed HEAD itself; no `fullBuild`), `LoadSolution`, check
  `lastLaunch.servedSha`, then check (`reference_live_server_freshness.md`).
- **Mid-run decisions:** follow "Mid-run decisions" in the reference (what to decide and report, what to ask,
  what never to do). Put it in every orchestrator brief.
- A step blocked by a deferred decision or a blocker: continue with steps that do not depend on it;
  stop when only dependent steps remain.
- A step that turns out larger than the review said: split it into compile-green slices (new member
  beside the old, `[Obsolete]`, `// TODO:` for the rest, per CLAUDE.md) rather than one big dispatch;
  note the split in the plan.
- Worktree run: run the check before each dispatch and commit, put `Checkout:` in each brief, and land
  after each tested batch (reference, "Worktree runs").

## 6. Close

- **Direction check** (format: `reference_askuserquestion_conventions.md`): compare what was built with the
  plan's "Original intent" and the parent's target state. One line if they match; the plan stays open if
  the owner has to settle a difference.
- Verification runs: `reference_autonomous_run_conventions.md`, "Which tests to run".
- **All steps done:** Status `IMPLEMENTED <date>. <hashes>`; move the plan to `plans/closed/` and fix
  relative links; update the source proposal's Status line; close the plan's TODO.md entry with
  `scripts/Close-TodoItem.ps1`; the final commit carries `Closes: <id>`. Worktree run: land first; move
  the plan, close the TODO entry and make the final commit in main, then do the reference's Close.
- **Not all done:** Status stays `IN PROGRESS` with what is left and why; shrink its TODO.md line to
  match; deferred decisions go to the plan's "Risks and open decisions" as well as the tracker.
- Close the `project_` memory; final message per the reference's end-of-run summary, plus the plan's
  final Status line and one line of estimate vs actual (e.g. "est 3S 2M, actual 2S 3M; Step 4 S->M").
- Follow the plan's `Part of:` chain, update each parent's `## Progress` table in the closing commit (done
  or not), and end the final message with the next-step commands and those tables
  (`docs/current/references/reference_next_steps_block.md`). A run that stops early ends the same way.
