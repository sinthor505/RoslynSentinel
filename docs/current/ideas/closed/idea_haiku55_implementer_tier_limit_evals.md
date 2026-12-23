# Idea: find Haiku 5.5's real limits and ratchet the implementer tiers

**Status:** CLOSED 2026-12-23. The owner raised the depth tier one step on 2026-12-19 from the implementer ledger instead of running these evals (CLOSED.md entry "Raise the implementer tier one step - resolved (2026-12-23)").

Earlier status: NOT DESIGNED 2026-12-01. Owner: the tier caps reflect Haiku 4.5; Haiku 5.5 does much better and its limits are unexplored.

## What happened

The implementer tier caps (`implementer-tiers.json`, `dispatch-implementer` skill) were sized to Haiku
4.5. They now force work up a tier: the Common family sweep runs every family slice on
implementer-senior because the Haiku sweep tier allows one operation and 8 files
(`plans/closed/plan_common_family_namespace_sweep.md`, "Why senior and not sweep"). The
`enforce-dogfood.ps1` hook also refuses briefs that do not conform to the tiers.

## The actual gap

No measurement of where Haiku 5.5 actually fails, per slice shape, so the caps cannot be raised on
evidence.

## Possible fixes (not decided)

- Eval ladder: replay previously completed plans against a worktree (pinned at the plan's base
  commit), giving the implementer increasingly larger slices of differing shapes until it struggles.
  - Shapes: depth lane (several different edits, few files), breadth lane (one mechanical operation,
    many files), mixed (move + fixups), new-file scaffolding, test writing.
  - Size axes: files, edits/operations, call sites, projects, tool calls.
  - Failure signals: build errors left behind, stuck/looping, hallucinated symbols or tools, false
    completion claims, skipped steps, scope creep. Oracle: the completed plan's real commit diff plus
    `Build`/`RunTest`.
- Raise each tier to the last size that passes reliably (for example 3 of 4 runs), recorded in
  `implementer-tiers.json` with the eval id as evidence.
- Reuse the pinned-checkout and worktree harness (`Invoke-WorktreeTests.ps1`, PlanStepRunner worktrees)
  rather than a new runner; candidate source plans in `plans/closed/` with sliced steps.
- Trade-off: each rung costs real subagent runs; start with the shape the sweep needs (breadth, two
  operations, 20-50 files).

## Related

- `.claude/skills/dispatch-implementer/SKILL.md`, `implementer-tiers.json`
- `plans/closed/plan_common_family_namespace_sweep.md`
- Memory: feedback_eval_focus_slip_axis_not_logic, reference_test_assistance_levels

## Decisions

- 2026-12-19 (todo review): Q: run the replay ladder or raise the tier now? Chose: raise the implementer tier one step now, because the ledger (1,078 December runs) shows no pattern of significant errors; the dispatch-implementer skill gains a watch-and-report rule and monitoring continues. Check: caps raised one tier in .claude/implementer-tiers.json and the skill says to report struggles.
