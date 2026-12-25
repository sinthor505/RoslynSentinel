# Plan: `RunTest` selects the affected test projects

**Status:** DRAFT 2026-12-12. plan-design phase 4: 6 of 9 questions open (Q2, Q3, Q4, Q5, Q8, Q9).

**Part of:** [proposal_isolate_heavy_test_areas_by_project.md](../proposals/proposal_isolate_heavy_test_areas_by_project.md),
the selection rule (plan B of three; plan A is [plan_session_test_run_policy.md](closed/plan_session_test_run_policy.md)).

## Problem

D2 of plan A tells a session which test projects to run per batch (fast on each test project covering a changed
production project, full on an area project when its area changed). The session works that mapping out by hand.

Prior decision this plan reopens: `plans/closed/plan_shorten_verification_loop.md`, "Decisions (todo review
2026-12-07)": no affected-test selection plan, because fast project runs were 0.1 h of 15.2 h of `RunTest` time.

## Decision

Not yet designed.

### Intake (confirmed by owner 2026-12-12)

- Goal: one `RunTest` call picks the test projects from what changed, runs them per D2, and reports what it picked
  and why.
- Non-goals: test or symbol level selection (`proposals/proposal_runtest_tests_for_members.md`), replacing the
  nightly, plan C (Tests.Git split), proposal Areas 2 and 3.
- It worked: per-batch verification is one call, and no test project that depends on the changed code is left out.

### Decision log

- 2026-12-12 **D1 (Q1): convenience and correctness, design kept small.** Time saved is a bonus, not the pass criterion,
  so the 2026-12-07 gate (no measured time saving) does not block this plan. Owner.

## Grounding (2026-12-12, explore-tier2 plus a csproj reference listing)

- `RunTest`: `Tools.Basic/WorkspaceTools.cs:256-274` -> `WorkspaceBuildTestService.cs:458` -> `TestRunEngine.cs:138`.
  Projects run one after another; no call runs several named projects. One `suite` value per run, filter composed per
  project. `ScopeLevel` (`ToolEnums.cs:100-103`) is shared with Build, GetDiagnostics and other tools.
- Transitive reference closure selects 20 of 20 loaded test projects for `Common`, 19 for `Git`, `Engines.Core`,
  `Engines.Basic`, `Services.Core/Basic`, `Tools.Core/Basic`, 10 for `AgentLoop`, 9 for `Engines/Tools.Advanced`
  (computed by hand, not checked against the Roslyn graph).
- Direct references only is not viable: `Tests.Tools.Basic.BuildRunTest` references only `Services.Basic`,
  `Tests.Support.Basic` and `Tests`, so a `TestRunEngine` change would miss it.
- D2's "covering" is prose only; `scripts/expensive-test-watch-list.json` does not exist. The proposal's "Selection
  rule" is stale (marker and watch list).
- File-reading tests have no reference edge: 30 `[Category("Ratchet")]` files (mainly `Tests.Engines.Basic`,
  `Tests.Server`), plus doc, script and golden readers in `Tests.ModelEval`, `Tests.Harness`, `Tests.Git`, `Tests`.
- No stored "last verified" commit (marker deleted in 258b1edd).
- Hook `enforce-test-scope.ps1:317-319` refuses only scope missing or `solution` with a blank filter.
- Schema budget headroom 283 characters (last on-disk report, age not checked).
- Reuse: `ProjectDependencyGraph` (`Common/ValidationEngine.cs:247-251`), `TestProjectDetector.cs:28`,
  `SolutionProjectLocator.cs:10` (misses linked files), `Common/RepoQuery/RepoQuery.cs:29,36`.
- Overlap: `plan_concurrent_runtest_solution_scope.md` (same run loop, adds a parameter, TODO.md says READY);
  `plan_isolate_build_test_area_into_own_project.md` (DRAFT, moves `TestRunEngine`).

## Steps

Not yet written.

## Out of scope

See Intake.

## Risks and open decisions

- Q2: `affected` in C# (`RunTest`, workspace project graph) or a script. (Plan A's Q8.)
- Q3: which project holds the source-tree ratchets, and whether `affected` always includes it. (Plan A's Q9.)
- Q4: what "changed" is measured against (uncommitted, a given commit, last nightly).
- Q5: selection by project-reference closure or by a covering map. Decides Q3 and reopens the intake's "It worked"
  bullet.
- Q6 (implementer default): suite per selected project follows D2 (fast; full on an area project whose area changed).
- Q7 (low-likelihood edge): `Directory.Build.*`, `global.json`, `.slnx` changed, or an unresolved base ref: refuse,
  naming the cause. No changes: say so and run nothing.
- Q8 (owner): order against the concurrent-run plan and the Build/RunTest isolation plan.
- Q9 (owner, asked 2026-12-12): method-level selection (git diff -> changed members -> caller walk -> tests), extending
  `proposals/proposal_runtest_tests_for_members.md`. Reopens the intake's non-goal and D1 if chosen.
