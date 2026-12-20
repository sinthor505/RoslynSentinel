# Plan: Roadmap Phase 0.3 doc cleanup

**Status:** IMPLEMENTED 2026-12-20. 9bc65f4cc, 9a21b707e, 426b4840e, 1ee4c615e, fb04ce815, c264de076. The filler items below are not part of the steps; TODO.md tracks them.

**Part of:** [the roadmap](../plan_roadmap_layering_and_project_splits.md), Phase 0.3 and Appendices C and D.

## Problem
Stale and missing doc bookkeeping listed by the roadmap.

## Original intent
- **Goal:** close finished docs, give untracked docs a TODO line, fix stale anchors, mark Phase 0.3 done.
- **Non-goals:** code changes in the Phase 0.3 steps; designing Phase 5.5.

## Decision
- 2026-12-20, scope (owner): in the overnight run, with ready TODO items as filler (nothing that needs a model host or
  an owner action).
- 2026-12-20, grounding: the Appendix D "unowned INBOX lines" and the architecture-map "no MCP types" line are already
  handled (no matching line left in `INBOX.md` or `TODO.md`; `reference_architecture_map.md` states a target). Step 7
  records this; no triage step.

- 2026-12-20, Readiness (plan-design): independent review clean at 6376e87bb (two rounds).

## Implementer defaults
- `plan_prebuild_and_idle_stale_server_restart` closes on the logged idle exit (2026-12-20 02:24:07, instance
  `d87a019a-182aa4c4` server log); no log shows the respawn on the new build, and the status line says so.
- `plan_in_memory_test_tier_for_battery`: closed, leftover candidates become one PARKED TODO line.
- Tool roles are dropped (roadmap Decision 2026-12-15), so the tool-role proposal closes as superseded.
- Phase 5.5 is not in this run: it has no design and overlaps area plan 8.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `docs/current/references/reference_splitting_functionality_out_of_common.md` | exists |
| path | `docs/current/plans/plan_prebuild_and_idle_stale_server_restart.md` | exists |
| path | `docs/current/plans/plan_in_memory_test_tier_for_battery.md` | exists |
| path | `docs/current/proposals/proposal_envelope_field_promotion.md` | exists |
| path | `docs/current/proposals/proposal_result_status_and_code_on_the_wire.md` | exists |
| path | `docs/current/proposals/proposal_tool_role_attribute.md` | exists |
| path | `docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md` | exists |

## Execution rules
Run mode: Batched (orchestrator per batch). Docs only; paths below are under `docs/current/`. No build. File moves use
`MoveFile`. A move fixes, in the same commit, every live markdown link to the old path and the moved doc's own relative
links (one folder deeper). "No live link" means no markdown link target resolves to the old path in any doc outside a
`closed/` folder. Steps 5 to 7 start after `plan_move_signature_rename_typed_facts` is closed. Defaults for every step:
change only what the step names; a claim that cannot be verified is left as it is and reported.

## Steps

### Step 1 - Splitting reference anchors
- Files: `references/reference_splitting_functionality_out_of_common.md`
- Depends on: none
- Effect: docs.
- Change: replace `file:line` citations with symbol names, each checked by `Search` (known wrong:
  `ProjectStructureEngine` is `SolutionStructureEngine`; `TestInstanceLauncher` is in `Engines.BuildTest`;
  `GitReaderEnvironmentTests` is in `Tests.Git.ProcessState`). For a non-C# file (`CLAUDE.md`, `.slnx`, `.targets`) keep
  the file name and drop the line number. Cite `CreateProject` and `SplitProjectByFolder` by member name without a class
  (area plan 8 moves them).
- Done when: no `file:line` citation remains; each named C# symbol is found.
- Defaults: the plan's. Lane: implementer.
- Effort: S
- Done: 9bc65f4cc

### Step 2 - Close the idle-restart plan
- Files: `plans/plan_prebuild_and_idle_stale_server_restart.md`, linking docs (includes
  `references/reference_live_server_freshness.md`)
- Depends on: none
- Effect: docs.
- Change: Status IMPLEMENTED with the log line from the plan's defaults; move to `plans/closed/`. Update the plain
  backtick path to this plan in `references/reference_live_server_freshness.md` too.
- Done when: the doc is in `plans/closed/`; no live link points at the old path.
- Defaults: the plan's. Lane: implementer.
- Effort: S
- Done: 9a21b707e

### Step 3 - Close the in-memory test tier plan
- Files: `plans/plan_in_memory_test_tier_for_battery.md`, linking docs (includes
  `proposals/proposal_isolate_heavy_test_areas_by_project.md`)
- Depends on: none
- Effect: docs.
- Change: Status `CLOSED <date>. Core work done; leftover candidates tracked in TODO.md.`; move to `plans/closed/`.
- Done when: the doc is in `plans/closed/`; no live link points at the old path.
- Defaults: the plan's. Lane: implementer.
- Effort: S
- Done: 9a21b707e

### Step 4 - Close three proposals; record the error-code leftovers
- Files: `proposals/proposal_envelope_field_promotion.md`, `proposals/proposal_result_status_and_code_on_the_wire.md`,
  `proposals/proposal_tool_role_attribute.md`, linking docs;
  `proposals/proposal_isolate_heavy_test_areas_by_project.md`;
  `proposals/proposal_throw_typed_exceptions_not_failure_results.md`
- Depends on: 3
- Effect: docs.
- Change: move the first three to `proposals/closed/` (tool roles: Status
  `SUPERSEDED <date>. Tool roles dropped, roadmap Decision 2026-12-15.`). In the isolate proposal say
  `TestProjectDetector` is in `Engines.Core`. In the typed-exceptions proposal add one line: the low-use leftovers of
  `plans/closed/plan_error_codes_follow_cause.md` "Closing check" are parked in TODO.md.
- Done when: the three docs are in `proposals/closed/`; no live link points at the old paths.
- Defaults: the plan's. Lane: implementer.
- Effort: S
- Done: 426b4840e

### Step 5 - TODO lines for untracked docs
- Files: `TODO.md`, the roadmap (read Appendix C)
- Depends on: 3, 4
- Effect: docs.
- Change: one line each, in the file's format, with a link:

| Subject | Status | Section | Effort | Link |
| --- | --- | --- | --- | --- |
| Typed-exceptions leftovers S4, S5, Q4b | OPEN | P2 | M | `proposals/proposal_throw_typed_exceptions_not_failure_results.md` |
| Isolate heavy test areas, Area 3 | OPEN | P3 | M | `proposals/proposal_isolate_heavy_test_areas_by_project.md` |
| RunTest tests-for-members | PARKED | P3 | M | `proposals/proposal_runtest_tests_for_members.md` |
| C# 15 union types for payloads | BLOCKED (.NET 11) | P3 | DS | `proposals/proposal_csharp15_union_types_for_tool_payloads.md` |
| DTO ownership and lineage | BLOCKED (roadmap Phase 6) | P3 | DS | `proposals/proposal_dto_ownership_role_lineage.md` |
| Engine untyped returns left after area plans 6 and 7 | OPEN | P3 | M | `findings/finding_engine_layer_anonymous_and_untyped_returns.md` |
| Core change-cost causes | OPEN | P3 | DS | `findings/finding_core_change_cost_causes_and_non_split_remedies.md` |
| In-memory test tier leftovers | PARKED | P3 | S | `plans/closed/plan_in_memory_test_tier_for_battery.md` |

- PARKED rows carry this text: RunTest tests-for-members, "gated in its proposal; unpark when the gate is met";
  in-memory leftovers, "low value; unpark when `Build`/`RunTest` tests are a measured cost".
- Done when: each doc above, and each other Appendix C doc that is not closed, superseded or a reference doc, is linked
  from `TODO.md`.
- Defaults: a doc already linked gets no second line. Lane: implementer.
- Effort: S
- Done: 1ee4c615e

### Step 6 - Stale TODO entries
- Files: `TODO.md`, `CLOSED.md`
- Depends on: 5
- Effect: docs.
- Change: in the roadmap's TODO line remove "Phase 0.3 doc hygiene,". Move the
  `EnvVarDeclarationGuardTests.Test_Literals_AreDeclared` entry to `CLOSED.md`; evidence:
  `RoslynSentinel.Tests.Harness/TestHarnessSettings.cs` declares `ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE` (check
  it again before closing).
- Done when: neither text is in `TODO.md`.
- Defaults: the plan's. Lane: implementer.
- Effort: S
- Done: fb04ce815

### Step 7 - Roadmap
- Files: the roadmap, `CLOSED.md`
- Depends on: 1 to 6
- Effect: docs.
- Change: mark Phase 0.3 done in Progress and in Steps; in Appendix C set the new paths and states of the docs moved by
  Steps 2 to 4; in Appendix D mark the two 0.3 rows done (see the plan's Decision); add the `CLOSED.md` entry.
- Done when: the roadmap's Progress table and Phase 0.3 text agree.
- Defaults: the plan's. Lane: implementer.
- Effort: S
- Done: c264de076

## Filler after all plans
Not plan steps. After the four plans, one `implementer-senior` dispatch per item, in this order. The brief is the item's
`TODO.md` entry plus its linked doc. Each item: add or update a test, Build 0 errors, touched test projects pass, move
the entry to `CLOSED.md`, one commit. An item that needs a decision the entry does not give is skipped and reported.

| TODO entry | Start at | Effort |
| --- | --- | --- |
| `Candidate` facts from `FileNotFoundMessage.OutsideSolutionComposed` | `Common/NotFound/FileNotFoundMessage.cs`, `FileNotFoundMessageTests.cs` | S |
| RunTest reports `FailFast` as hang timeout | `Engines.BuildTest` `TestRunEngine`, `RunTestRerunAdapterProbeTests` | S |
| `TestInstanceLauncher` unknown `additionalTools` test and text | `TestInstanceLauncher`, `TestInstanceLauncherTests` | S |
| BulkComment checks the model host before seeding | BulkComment path, the SubAgent pre-run check | S |
| Tab state saves tool names only | `ServerStartupHelpers.ApplyStartupToolsets`, `ServerStatusTools` | S |
| Missing write guards | `SemanticReplaceEngine`, `InvocationReplacer`, finding W7 | M |
| GetFileOutline/ListAll/Search skip six member kinds (schema budget raise) | `Engines.Basic/OutlineWalker.cs` | M |
| McpServerStatus single `view` parameter | its proposal | M |

Left out: raise the implementer tier (edits `.claude`, a permission prompt could stall the run); parameter and value
aliases (precondition unverified).
