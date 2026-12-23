# Finding: implement-plan sessions ask questions that planning could have settled

**Status:** IMPLEMENTED 2026-11-29 (closed in the 2026-12-23 doc cleanup). All 9 recommendations were committed in d2c917459 (2026-11-29); the suggested re-check after about ten sessions was not recorded.

Earlier status: APPLIED 2026-11-29, uncommitted. All 9 recommendations applied to `implement-plan`, `plan-design`, `plan-writer`, `templates/plan.md` and `reference_autonomous_run_conventions.md`; the owner also made Batched the default run mode (Direct only for a small plan needing no supervision). Effect not yet measured: re-run this analysis after about 10 further `implement-plan` sessions.

## Context

All 50 sessions in this repo's transcripts that invoked `implement-plan` (of 228; 2026-11-09 to
2026-11-30 UTC) were reduced to digests (AskUserQuestion calls with answers, assistant questions,
subagent NEED-ADVICE / ESCALATE / TOOL-GAP / BLOCKED / RESCOPE reports) by a script, then classified by
six Sonnet agents against the `plan-design` categories (owner decision, investigation, probe,
implementer default) plus plan defect, emergent (tool, peer, environment), run-start prompt and routine
approval. Each record is one question, decision request or subagent stop. Orchestrator and implementer
stops are included.

Spot-checked (see "Spot-check" below): 14 records against full transcripts. Digests clip long ask and
answer text, so some classifications (confidence L in the agents' reports) are guesses and counts are
lower bounds. "Cost" figures are timestamp gaps, inflated when the owner was away. The `plan-design`
skill was committed 2026-11-24 22:58 -07:00 (`8d2d22d2`); phase 2 grounding of definitions, phase 3
hypothesis questions and the phase 8 prompt-vs-grader check came on 2026-11-28 (`08cdfc30`).

## What is broken

**461 records, 279 (61%) classified preventable by planning; treat that as an upper bound (the spot-check supports roughly 60-70% of those claims, so about 35-40% of all records).** Split by whether the session started
before or after `plan-design` existed:

| Group | Sessions | Records | Preventable |
| --- | --- | --- | --- |
| Started before the skill (before 2026-11-25 05:58 UTC) | 32 | 366 | 234 (64%) |
| After the skill, plan had no readiness entry or was invoked from a proposal (`09b11edd` readiness not checked) | 4 (`e29dad14`, `bfd618cf`, `428bd469`, `09b11edd`) | 43 | 32 (74%) |
| After the skill, plan settled (11 confirmed readiness entry, 3 reported "no open decisions") | 14 | 52 | 13 (25%) |

Reading: most of the volume predates the skill, which already targets these gaps; the settled-plan
group shows the skill works (14 sessions, 13 preventable records, mostly small). Two things remain:
(1) a plan can still reach `implement-plan` without the gate (`e29dad14`: 10 of 12 records preventable,
settled in one run-start turn on a 13-risk plan), and (2) the gaps below that the current skill text
does not cover. The 13 residual records in settled plans are the best evidence for (2).

Gap types, ranked by records and cost. Session ids are the first 8 characters.

1. **Owner decisions still open at run start** (the largest group; `48b7eae9` 16 open O-questions,
   `e29dad14` Q1-Q10, `2f044b2e` D1-D4, `bfd618cf`, `5c116a38`, `39b0d524`, `0cbf9302`). `2f044b2e`: the
   owner dismissed the dialog and Phase B was dropped. Often accepted "as recommended", so cheap when the
   owner is present, but 10-60 min of design chat when not (`0cbf9302` F1 about 1 h; `bfd618cf` R2 5
   dialogs, 33 min, five different answers).
2. **Named tools and routes never run before the run** (`57ef891a`, `e29dad14`, `bfbb19a0`, `55d7c3f6`,
   `7918919b`, `48b7eae9`, `d9c1c07d`). `SplitProjectByFolder` reports "Moved 32 files" while moving
   none; keep-mode `MoveMember` writes `this._x.Member` for static members (14 x CS0026); a "caller-neutral"
   widening produced 176 compile errors; the sentinel replace retyped `ILogger<Source>` and the run sat idle
   about 11 h (`55d7c3f6`, owner away); `--blame-hang` leaves an empty TRX plus a 323 MB dump.
3. **Name checks that confirm existence but not usability** (`54f9e71b` internal patch classes, test
   project cannot see `ToolSurfaceGolden`; `a5320411` Member has no `validateOnApply`, ApplyDiff not on the
   eval surface; `a43a2312` `*.json` is git-ignored; `09b11edd` `CreateProvider` is `internal`;
   `e29dad14` `ModifyModifier` not in the claude-lean toolset; `a5320411`/`bfbb19a0`/`0cbf9302` tests that
   pin counts or the old contract: `Count == 4`, `Findings.Count`, 12 CSV assertions).
4. **Numbers the design rests on were not measured** (`ce0dc57f`/`3b79208c` turn cap 3 vs observed 6+,
   `790a10e8` writes per run 100-200 vs 2-13, `6632967b` budgets, `f47d9a76` path lengths, `48b7eae9` 54
   refs in 19 files vs 2 planned, `4d5a24ec` characters vs KB budgets).
5. **Schema-budget and ratchet collisions** (`a6ec083a`, `c5972297`, `c3fd6b6a`, `bfd618cf`, `54f9e71b`,
   `ffc3ef16` `McpServerStatus` past the offload cap, `48b7eae9`). Each time: trim or raise, asked mid-run.
6. **Eval plans without an outcome-to-action rule** (`05ca34e2` about 13 of 28 records result-driven, owner
   later "diminishing returns, hours spent"; `a4055b6d`, `2ecef037` stop rule asked after the eval, queue
   run at the wrong sampler; `12583f40` replay validity unproven, about 2 h; `65005b4f` scenario could not
   reach the branch at the host's context size; `51546db3`, `6ba4e20b`). Related: graders that were
   gameable or too narrow (`32c401b5` `using static`, `39b0d524` any-comment pass, `ce0dc57f` "Reverted").
7. **Structural plan defects found by the run-start review** (`39b0d524` Step 2 needs a type Step 3
   creates, `bf366c0e` red window one step early, `4b8d6f99` mapping table inconsistent, `dc99e388`
   rollback and self-heal defects, `a6ec083a` step order, `bfbb19a0` sweep over the D1 limit, `5c116a38`
   25 steps). Calendar- or host-bound steps in a run (`c97fea4f` Steps 13-14).
8. **Implementer extras and tie-breaks returned as questions** (`f47d9a76` two unspecced behaviours,
   `48b7eae9` count by path or document, `6632967b`, `ce0dc57f` ScenarioType, `a4055b6d` join rule).
9. **Owner confusion round-trips** (`39b0d524` x2, `bf366c0e` x2, `4b8d6f99` x2, `ce0dc57f`; 10-30 min
   each): a bare dialog, owner replies "explain in chat with an example". `plan-design` already requires
   write-up first; `implement-plan` phase 2 does not.
10. **Grounding misses** that phase 2 covers on paper: an existing fixture project (`eb1f4d05`), an
    existing test pinning the behaviour (`5c116a38`), a path guard upstream of the new text (`eb1f4d05`), a
    bug already in INBOX rediscovered 24 h later (`a43a2312` -> `51546db3`).

Not plannable (roughly a fifth of records, not tallied; examples only): peers editing the same files or running evals on
the hosts, launcher clone divergence, a `TestSolutionFixture` hang (about 2.5 h), model unloaded, usage
limit, owner ideas mid-run, a hook that did not check Acceptance text. Planning can shorten two of these:
record owner session, held files and the baseline pin at plan time (`ce0dc57f`, `3b79208c`, `a4055b6d`).

Run-start prompts (presence, Direct vs Batched) appear in most sessions (not tallied), 1-98 min each. Not a
planning gap; see proposal 9.

## Root cause

Traced to the skill text (`.claude/skills/<skill>/SKILL.md` as of `08cdfc30`), not to model behaviour.

- `implement-plan` phase 1 treats a plan without a readiness entry as the normal case and settles its
  open decisions itself (phase 2), so a plan that skipped `plan-design` costs the same as before the skill.
- `plan-design` phase 4 probes only hypotheses; nothing requires running each tool a step names, or
  proving an eval scenario can reach the branch it measures. Phase 6 asks for thresholds but not for an
  outcome-to-action table or a number's source. `plan-writer` section 1 checks that a name exists, not
  that it is accessible, visible to the test project, on the active toolset, or that a tool has the
  parameter under test.

## Why it matters

Each preventable question is a round-trip with the owner or a re-brief; the expensive ones are not the
dialogs but the rework they trigger (a slice built on an untested route, a queue run on the wrong
sampler, an enforcement design thrown away). In the `e29dad14` run alone, two probe-class
failures (`MoveMember` keep-mode, `MoveType outerScope`) changed Step 8.

## Recommendation

Ranked by leverage. All are skill-text changes; effort tags per `plan-writer` 3a. None applied.

1. **Gate [S].** `implement-plan` phase 1: a plan with no `Readiness (plan-design)` entry, or a proposal
   with open design questions, stops with a proposal to run `plan-design` (owner can override, recorded in
   the tracker). Open-question threshold: more than 3 owner decisions after the review does the same.
   Evidence: `e29dad14`, `bfd618cf`, `48b7eae9`, `2f044b2e`.
2. **Probe the named tools [S].** `plan-design` phase 4 (and phase 8 reviewer brief): every tool or
   route a step relies on is run once, dry-run or throwaway worktree, on a representative target; record
   request, result and date in the Decision entry. Add the toolset check: each tool in a lane's brief is
   active in the stated mode (`McpServerStatus`). Evidence: gap 2 and `e29dad14` `ModifyModifier`.
3. **plan-writer section 1 usability checks [S].** For each named thing also verify: accessibility
   (`internal` reused from another project), the test project can reference the type, the tool has the
   parameter and the surface lists it, `git check-ignore` on each new path, and for a contract or
   count change the tests asserting the old output (`Search` the member's references in test projects).
   Evidence: gap 3.
4. **Measured numbers [S].** `plan-design` phase 6: every cap, threshold, budget or power target cites a
   command or file output (existing transcripts first). For a schema, description or response-size
   change state the character delta against `ClaudeLeanSchemaBudgetTests` headroom, the other budget and
   ratchet tests touched, and pre-authorize a raise formula (measured + N). Evidence: gaps 4 and 5.
5. **Eval design table [M].** `plan-design` phase 6: add (a) an outcome-to-action table including "result
   uninformative", with an arm and hour budget and a stop rule; (b) a reachability probe: the scenario
   can fire the branch under the host's context and sampler; (c) a validity probe for any new
   measurement instrument (replay, grader), with an "if not faithful, then X" fallback; (d) per grader, a
   verdict-by-example table and one variant per alternative valid solution and per cheap gameable pass;
   (e) how an A/B baseline is pinned (commit or checkout), not a HOLD message. Evidence: gap 6.
6. **Slice and run-shape checks [S].** `plan-writer` section 3: a per-step table of files, edits and
   projects against `implementer-tiers.json`; each pair states who builds; steps needing calendar time or a
   busy host are marked out-of-run; each step carries a "defaults" line (ties to the lower-risk option,
   budgets to measured + N, unspecced behaviour is a RESCOPE, not an extra). Evidence: gaps 7 and 8.
7. **Chat-first for mid-run asks [S].** `implement-plan` phase 2 and mid-run questions: copy the
   `plan-design` "Asking the owner" rule (write-up and examples in chat in a separate turn before the
   dialog). Evidence: gap 9.
8. **Ground searches INBOX and the harness [S].** `plan-design` phase 2: for any measurement the plan
   depends on, search INBOX.md and TODO.md for known defects of its grader and classifier. Evidence:
   `a43a2312` -> `51546db3`.
9. **Run-start inputs [S].** Accept presence and mode as `/implement-plan` arguments, and let a plan state a
   recommended mode, so the run-start prompt is one confirm. Peer overlap: record owner session, held
   files and baseline pin in the plan at design time.

Dispatch-brief hygiene (acceptance lines, NEW-DTO text in the step, test projects the
change can touch) is left out; it belongs to `dispatch-implementer`, not planning, and is left out here.

## Spot-check

14 records (12 claimed preventable, 2 claimed emergent) were checked against full transcripts by one
Sonnet agent (script `planqa\spot\win.py` under the scratch root). All 14 events happened. Of the 12
preventable claims: 7 hold as labelled (`e29dad14` 10:25, `2f044b2e`, `0cbf9302`, `790a10e8`, `3b79208c`,
`54f9e71b`, `a5320411`), 1 is partly right (`bfd618cf` R2), 4 need a different class (`05ca34e2` 21:34 and
`7918919b` 9c: the plan's own smoke check and parity test did their designed job; `55d7c3f6`: the 11 h wait
was the owner choosing Away, the defect was a desk-check miss on the named target; `ffc3ef16` 00:31:
owner-initiated polish after the run). Both emergent claims held (`6ba4e20b`, `a4055b6d`).

Over-claim patterns to discount when reading the totals:
- A plan step doing its designed job (smoke check, parity test, E1 measurement) was counted as a missed probe.
- Owner-initiated redirects and post-run follow-ups (`0cbf9302` F1, `ffc3ef16`, `6ba4e20b`) were counted as
  plan gaps. The digests include planning-phase dialogs (`bfd618cf`, `428bd469`) that are not mid-run.
- P-PROBE was used where reading the source or earlier transcripts was enough (really P-INVESTIGATE).

Where preventability holds, it is almost always a stale assertion in the plan text that existing source or
data contradicted: "100-200 writes per scenario" (actual 2-13), turn caps 3 and 4 (a valid run took 6+),
"Member has `validateOnApply`", a replace design that never desk-checked its named target. That supports
proposals 3, 4 and 2 most strongly; proposal 5 (eval design table) and 7 rest on fewer confirmed records.
Not checked: full option text of every dialog; whether invoke-time plan text differs from the closed
versions the checker read; `0cbf9302` and `54f9e71b` beyond their first dialogs.

## Out of scope

- Peer, environment and tool defects (roughly a fifth of records); they are real but not fixable by planning.
- Reclassifying run-start prompts and routine approvals, which were counted in the totals.

## Per-session table

Start phase: pre or post `plan-design` (2026-11-25 05:58 UTC). Readiness: y = entry confirmed, n =
confirmed absent, ? = not checked. Records = questions classified; Prev = preventable.

| Session | Plan | Phase | Ready | Records | Prev |
| --- | --- | --- | --- | --- | --- |
| 05ca34e2 | error_policy_pointer | pre | n | 28 | 13 |
| 550635f6 | tenchain_batch_f_fixes | pre | n | 13 | 6 |
| e29dad14 | split_member_refactoring_engine | post | n | 12 | 10 |
| c97fea4f | shorten_verification_loop | pre | n | 7 | 6 |
| ffc3ef16 | startup_configuration_registry | post | y | 6 | 2 |
| 4d5a24ec | inline_budget_classes | post | y | 4 | 3 |
| 7c9a5f92 | error_gated_thinking_and_client_reasoning_budget | post | y | 4 | 0 |
| 798ba10e | namespace_first_pilot_hint_machinery | post | y | 3 | 1 |
| eb1f4d05 | not_found_error_orientation | pre | ? | 23 | 13 |
| 57ef891a | isolate_git_area_into_own_project | pre | ? | 14 | 8 |
| bfbb19a0 | document_changeset_type | pre | ? | 11 | 9 |
| 5c116a38 | eval_host_table_and_liveness | pre | ? | 14 | 13 |
| 65005b4f | reasoning_replay_pressure_policy | pre | ? | 6 | 3 |
| 09b11edd | analyzer_rules_replace_features | post | ? | 7 | 3 |
| 0723fc13 | retarget_forwarder_callers_tool | post | y | 2 | 0 |
| ce0dc57f | scenario_eval_followups | pre | n | 19 | 7 |
| 48b7eae9 | tool_experience_journal_fixes | pre | n | 17 | 13 |
| 6632967b | (todo review items, no plan doc) | pre | n | 16 | 8 |
| f47d9a76 | pinned_eval_checkouts | pre | n | 11 | 6 |
| 6ba4e20b | slip_first_scenarios | post | y | 7 | 1 |
| d9c1c07d | modeleval_implementation_scenarios | pre | ? | 4 | 2 |
| 790a10e8 | slip_focused_scenario_variants | post | y | 4 | 1 |
| 55d7c3f6 | extract_class_with_forwarding_members | post | y | 3 | 1 |
| f5589ec5 | nightly_full_test_run | post | ? | 2 | 0 |
| 39b0d524 | modeleval_first_slice_scenario_rework | pre | ? | 13 | 12 |
| 671b8942 | targeted_tool_scenario_evals | pre | ? | 12 | 7 |
| 12583f40 | error_variant_replay | pre | ? | 9 | 6 |
| bf366c0e | member_accepts_multiple_declarations | pre | ? | 7 | 5 |
| 32c401b5 | modeleval_stepped_shipping_kind_scenario | pre | ? | 5 | 3 |
| 4b8d6f99 | remove_engine_result_wrapper | pre | ? | 6 | 5 |
| ee8cb3a9 | outcome_class_contract_aware_classification | post | ? | 3 | 1 |
| 3275d68a | get_file_outline_nesting_filters_signatures | post | ? | 2 | 0 |
| 2f044b2e | server_slip_recovery | pre | ? | 4 | 4 |
| dc99e388 | stale_read_guard_followups | pre | n | 17 | 12 |
| bfd618cf | multi-file MoveFile + namespace (proposal) | post | n | 14 | 11 |
| 428bd469 | error_gated_thinking (proposal) | post | n | 10 | 8 |
| 54f9e71b | tool_surface_controller | pre | n | 12 | 8 |
| a5320411 | modeleval_workflow_contract_phase1 | pre | n | 5 | 4 |
| 3b79208c | scenario_eval_followups | pre | n | 5 | 4 |
| a43a2312 | modeleval_run_review_pipeline | post | y | 6 | 2 |
| 51546db3 | triggered_thinking_reasoning_as_content | post | y | 5 | 1 |
| a3d67120 | split_member_refactoring_engine | post | y | 1 | 0 |
| 7918919b | libgit2sharp_followups | pre | n | 21 | 12 |
| 0cbf9302 | read_ledger_stale_read_guard | pre | n | 15 | 11 |
| a4055b6d | modeleval_lean_tool_surface | pre | n | 16 | 11 |
| 2ecef037 | server_slip_recovery | pre | n | 12 | 8 |
| a6ec083a | replacesnippet_token_equivalent_match_and_reindent | pre | n | 11 | 7 |
| 3e5e7eba | scratch_root_and_repo_hygiene | pre | n | 3 | 2 |
| c5972297 | member_local_function_targets | pre | n | 5 | 4 |
| c3fd6b6a | tab_scoped_toolset_persistence | pre | n | 5 | 2 |

`eb1f4d05` was described to the classifier as 42 asks; its digest holds 14 `AskUserQuestion` calls (about
22 sub-questions), so its records are lower than the raw dialog count. Digests and the extraction script
are under the scratch root, `RoslynSentinel-ScratchDir\planqa\` (not committed).
