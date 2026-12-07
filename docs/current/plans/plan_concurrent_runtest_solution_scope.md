# Plan: Run test projects concurrently in RunTest (scope=solution) and keep the TRX files

**Status:** DRAFT 2026-12-07. plan-design: the open owner questions (Q3, Q14, Q21/Q25, Q28) are answered, see "Decisions (todo review 2026-12-07)"; Steps TBD; probes P1-P4 done.

## Problem

`RunTest` with no project scope (the full or fast suite over the solution) takes about 25 minutes, and every
orchestrator batch that verifies with it pays that (owner screenshot 2026-12-03: batch D took 50 min against about
25 min of slices; the difference is RunTest).

Evidence:
- `TestRunEngine.RunAsync` runs the test projects one after another: `foreach (var (name, path) in targets) { await
  RunOneProjectAsync(...) }` (`RoslynSentinel.Engines.Basic/TestRunEngine.cs:225-229`). Each `dotnet test <project>`
  also builds (no `--no-build`, `:567`).
- So every project's serial tail is paid in full and back to back. Nightly full run `6fb63306-20261203-060002-31556`
  (also sequential, 1247 s; `scripts\Get-TestRunTimings.ps1 -Run 6fb63306-20261203 -View Projects`): Tests.Git wall
  292 s, Tests.Tools.Basic 264 s (159 s at concurrency <= 1), Tests.Server 253 s (232 s at concurrency <= 1),
  Tests.Git.ProcessState 176 s (all serial), Tests.Harness 50 s (all serial); the other 8 projects about 110 s together.
  About 650 s of the run has at most one test running: the low-CPU tail the owner sees in Task Manager (one busy test
  thread is 2.5 % of this 40-logical-CPU box).
- `RunTest` deletes each project's TRX after parsing (`TestRunEngine.cs:710`), so the runs agents actually wait on
  leave no timing data. Earlier timing work measured the worktree/nightly runner (and the fast tier in parallel, see
  `plan_shorten_verification_loop.md`), not this path; that is why measured wins did not show up in RunTest.

Goal: scope=solution wall time close to the longest single project (estimate 5-6 min instead of about 25) with
unchanged result counts and failure reporting, and every RunTest run leaving its TRX files for
`Get-TestRunTimings.ps1`.

Non-goals: making individual serial fixtures parallel (follow-up, driven by the CPU measurement script
`scripts/Measure-TestRun.ps1`, separate plan); changing the nightly/worktree runner.

## Decision

- D1 (Q1, 2026-12-04): build once through a gate-free core extracted from `BuildEngine.RunFullBuildAsync`
  (parameters: incremental or not, timeout, artifacts path), called by the Build tool path and by RunTest under its
  already-held lease. Why: one build invocation and one error parser (checklist item 3). Builds the loaded solution
  (the worktree's solution for a worktree run).
- D2 (Q2, 2026-12-04): runtime control is an optional RunTest tool parameter, not a startup setting; callers never
  need it. Shape (owner suggestion): `sequential: bool = false`; the concurrency cap itself stays internal, set from
  the Q25 probe. Final shape confirmed in Q28.
- D4 (Q4, 2026-12-04): one run folder per RunTest call, in the layout `Get-TestRunTimings.ps1` reads:
  `<scratch>\TestRuns\runtest\<commit8>-<yyyyMMdd>-<HHmmss>-<pid>\<project>.trx` plus `summary.json`; newest 30 runs
  kept.
- D26 (Q26, 2026-12-04): the RunTest result gains a `resultsDirectory` string field naming that folder.
- D27 (Q27, 2026-12-04): a failed build-once runs no tests and returns a new `TestRunOutcome.BuildFailed` with the
  build errors as structured entries from the shared build core's parser.
- Probes Q24 and Q25 approved by the owner 2026-12-04. Pinned commit 3b3b3b11 (worktree
  `<scratch>\plan_design_concurrent_runtest\wt`, branch `probe/concurrent-runtest`; script `Run-Probe.ps1` beside it).
  Held until roslynsentinel-15 finishes its full-suite run at the same commit (it has git-timeout-sensitive tests).
- Q24 settled (probe P1, 2026-12-04, 3b3b3b11): `dotnet build RoslynSentinel.slnx --nologo -nodeReuse:false
  --disable-build-servers -p:ArtifactsPath=<wt>\.roslynsentinel\build\probe` once (67 s), then per test project
  `dotnet test <proj> --no-build --nologo -v quiet -p:ArtifactsPath=<same> --logger trx;LogFileName=<run dir>\<proj>.trx
  --blame-hang --blame-hang-dump-type none --blame-hang-timeout 595s`, all 14 at once: every project's total and
  passed count equals the sequential baseline `C:\tmp\rs-testtrees\_results\3b3b3b11-20261204-002237-34844` (1442 s,
  13 projects; ModelEval not in the baseline). The route works.
- P1 (all 14 at once, NUnit default workers): build 67 s + tests 395 s = 462 s vs 1442 s sequential. Last to finish:
  Server 352 s (253 s alone), Git 371 s (292), Git.ProcessState 390 s (176), Tools.Basic 395 s (264). Failures: the
  5 known at this commit (Splice_LfFileWithoutBom..., 3x Enter_SymbolTool..., ParseHideTools...) plus 5 contention
  failures absent from the baseline: Tests.Git `SubdirectoryAndLinkedWorktree_RunTheHookInTheirOwnWorkTreeRoot`
  (marker file locked), Tools.Basic 3x "git ...: stdout/stderr did not reach EOF within 10s after the process exited"
  (`ChangeUnderServerSource_IsDirty`, `Scan_ClosedFolderDoc_IsInClosedAndNeverACandidate`,
  `RemovedOutsideServer_GitNote`) and `RunAsync_RootExitsWhileGrandchildHoldsPipe_ReturnsAfterDrainGraceWithExitCode`;
  plus ModelEval `ArmHiddenTools_ReturnsAFreshCaseInsensitiveSetPerCall` (no baseline). Results:
  `<scratch>\plan_design_concurrent_runtest\results\P1-uncapped\`.
- P1 CPU (30 s buckets, `cpu.csv`): about 100 % from test second ~20 to ~170 (oversubscribed), then a ~200 s tail
  at 10-38 % while the four long projects finish their serial stretches.
- P2 (all 14 at once, `-- NUnit.NumberOfTestWorkers=4`, no build): tests 564 s (slower than P1's 395 s); CPU never
  saturated (peak bucket 83 %, mostly 30-50 %). Zero contention failures: only the 5 known plus the ModelEval one.
  Git.ProcessState 307 s, Server 315 s, but Git 514 s and Tools.Basic 564 s: a 4-worker cap starves the two
  parallel-heavy projects (Tests.Git has 4466 s of test time). Results: `results\P2-uncapped-w4\`.
- P3 (cap 4, NUnit default workers; the intended longest-first order did NOT apply because `pwsh -File` passed the
  list as one string, so this is cap 4 in name order): tests 474 s; zero contention failures (5 known + ModelEval).
  Tools.Basic started at 171 s and finished last at 474 s; Server started 122 s, ended 435 s. CPU 100 % only in
  the 30-90 s buckets, tail from ~270 s at 7-43 %. Results: `results\P3-cap4-lpt\` (label is misleading).
- P4 (cap 4, longest-first order applied: Tools.Basic, Git, Server, Git.ProcessState first): tests 435 s; zero
  contention failures. The four long projects ran 0-384 s together; CPU 95-99 % for the first 150 s, then 15-35 %
  from 180 s to 360 s while the 10 short projects waited in the queue for a slot (they ran 326-435 s). A count cap
  leaves the CPU idle during the long projects' serial stretches. Results: `results\P4-cap4-lpt\`.
- Probe summary (3b3b3b11, full suite, tests only; build once 67 s on top):

  | Run | Concurrency | Tests wall | Contention failures |
  | --- | --- | --- | --- |
  | baseline (nightly-style sequential, build once) | 1 | 1442 s total incl. build | 0 |
  | P1 | all 14, default NUnit workers | 395 s | 5 |
  | P2 | all 14, 4 NUnit workers each | 564 s | 0 |
  | P3 | 4, name order | 474 s | 0 |
  | P4 | 4, longest first | 435 s | 0 |

  Floor: the longest project's serial chain (Server, Git.ProcessState: 250-370 s under load). Box released to the
  peers 2026-12-04 after P4.
- Q3 (owner, 2026-12-04): ordering must not encode knowledge of one solution in the tool. Open: no ordering vs
  history-based ordering (generic, learned from the tool's own kept runs); decided after Q25 (if starting every
  project at once is as fast as a capped longest-first run, ordering is moot).

## Decisions (todo review 2026-12-07)

These answer Q3, Q14, Q21/Q25 and Q28. Where "Current design" below differs, this section wins.

- **Cap (Q21/Q25):** all projects run at once, with the default NUnit worker count. Supersedes the recorded recommendation of an
  internal cap of 4 projects.
- **Ordering (Q3):** none.
- **Acceptance (Q14):** concurrent wall time <= 50% of sequential, the same counts, and no extra failures after failed tests are
  rerun alone. Supersedes the recorded threshold of at most 1 extra failure per concurrent run.
- **Fallback (Q28):** `sequential` is a bool.
- **Auto-rerun:** failed tests are rerun alone, one project at a time; the rerun is skipped above about 20 failures. A test that
  passes on rerun counts as passed and is listed under `passedOnRerun`.
- **Context:** all-at-once is the P1 configuration, which had 5 contention failures in its run (see "Decision"). The two git
  timeout flakes (`DocTrailerEngineTests`, `ServerBinaryStalenessGitTests`) are handled with this plan.
- **Next:** write the Steps.

## Current design (2026-12-04, before the probes)

Built:
- `BuildEngine` gains a gate-free core (incremental flag, timeout, artifacts path; returns `BuildResult`);
  `RunFullBuildAsync` keeps its gate and calls the core with today's values (text-neutral for the Build tool).
- A generic capped runner in Engines.Basic: runs a delegate per item with at most N in flight, returns results in
  input order, cancels the rest and rethrows on caller cancellation. Tested in-process.
- A results store in Engines.Basic: creates `<ScratchRoot.Resolve(solution dir)>\TestRuns\runtest\<commit8>-<date>-
  <time>-<pid>\`, writes `summary.json` in the `Get-TestRunTimings.ps1` layout, prunes to the newest 30.
- `TestRunEngine.RunAsync` (scope=solution and project alike): build once through the core under the held lease
  (`BuildFailed` + `BuildErrors` on failure, no tests run), then `dotnet test --no-build` per project through the
  capped runner, each TRX written into the run folder and kept; results sorted by project name before aggregation;
  a per-project exception becomes that project's `RunError`. `sequential: true` = cap 1, same path.
- `TestRunResult` gains `ResultsDirectory` and `BuildErrors`; `TestRunOutcome` gains `BuildFailed`.
- RunTest tool gains `sequential` (bool, default false); description text updated (no "one after another").

Left out: fixture-level parallelism, the CPU measurement script, the nightly/worktree runners, a startup setting.

Probe-based recommendations (2026-12-04, awaiting the owner):
- Q25/Q21: internal cap 4 projects, NUnit worker count left at its default (a 4-worker limit starved Tests.Git and
  Tools.Basic: P2 564 s; all 14 at once was fastest, 395 s, but had 5 contention failures per run).
- Q3: no ordering in v1 (name order, stateless: P3 474 s, 0 contention failures). History-based longest-first saved
  39 s more (P4 435 s, 8 %) at the cost of state kept between runs: a possible follow-up, not v1.
- Q14 (proposed thresholds): acceptance on the live server at the implementing commit, RunTest full suite, 2 runs
  with `sequential: false` and 1 with `sequential: true`: concurrent wall <= 50 % of sequential, the same total and
  passed counts per project, and at most 1 failure per concurrent run that the sequential run does not have.
- A count cap leaves CPU idle during the long projects' serial stretches (P4 CPU 15-35 % from 180-360 s); a
  CPU-aware launcher would fill it but is out of v1 (complexity; revisit with the measurement script).
- scope=project builds the project once through the same core (one path); implementer default.

## Execution rules

Run mode: TBD.

## Steps

TBD (phase 7).

## Out of scope

- Converting `[NonParallelizable]` fixtures (about 270 attributes across the test projects) to parallel.
- `scripts/Measure-TestRun.ps1` (CPU sampling joined with the TRX timeline): separate follow-up.
- The nightly and worktree runners (`scripts/Invoke-NightlyFullRun.ps1`, `scripts/Invoke-WorktreeTests.ps1`).

## Grounding (phase 2, 2026-12-04, HEAD 8be9d42e)

- Sequential loop is now `TestRunEngine.cs:234-238` (gate acquired `:224`, lease held for the whole run). No
  `--no-build` (`:567`). TRX deleted in a `finally` (`:710`). File 786 lines, `Engines.Basic`.
- "About 25 min" is the owner's observation; the measured sequential full figure is the nightly 1247 s (about 21 min,
  which already runs `--no-build` after one build). RunTest adds a build inside each `dotnet test`.
- Prior art: `scripts/Test-Parallel.ps1` (build once, unthrottled concurrent `dotnet test --no-build`, TRX per project
  under the scratch root) and `scripts/Invoke-WorktreeTests.ps1 -Parallel` (`:311,353,408-417`; build with
  `-nodeReuse:false --disable-build-servers`). Measured: fast suite parallel 258-294 s vs sequential 548-563 s, equal
  failure sets (`plan_shorten_verification_loop.md:436-443`); one full parallel run 853 s vs 1519/1934 s sequential,
  1 contention flake (`plan_full_suite_nightly_and_tail_shard.md` Q24). The worktree script help warns that full
  parallel makes the OutOfProcess build-timeout fixtures time out more (`Invoke-WorktreeTests.ps1:81`). Tests.Git
  fixture-level parallelism was reverted as slower (34 git timeouts, `plans/closed/plan_git_tests_wall_time_split_and_parallel.md`).
  NUnit worker cap `NUnit.NumberOfTestWorkers = max(2, cpu/4)` was probed and works (D53 of the parked plan).
- Cross-project shared state: none found that needs a lock. Env and libgit2 search-path changes are per testhost;
  ProcessState never writes the real global git config; no fixed ports or named mutexes; fixed temp dir names are
  distinct per project. The real risk is CPU contention (timeouts), not shared state.
- `BuildEngine.RunFullBuildAsync` (`BuildEngine.cs:240`) takes the gate itself (`:335`, not re-entrant), forces
  `--no-incremental` (`:366`) and a hardcoded 5-minute timeout; it cannot be called under RunTest's lease as is.
- `ApplyArtifactsPath` (`BuildIsolation.cs:68`) gives one artifacts dir per server instance; per-project output
  subfolders under it. `--no-build` with `ArtifactsPath` has no precedent in the repo (tool probe needed).
- Order-dependent result fields: targets `OrderBy(Name)` (`:179`), `projectSummaries` (`:279`), stdout/stderr tail
  join (`:290-294`), failure-group tie order and `ExampleRef` (`:253-263`), `Take(maxDetails)` (`:272`).
- `RunOneProjectAsync` claims never to throw but lets cancellation, `Win32Exception` and a malformed TRX escape.
- No in-process seam: `ChildProcessCapture` static, `RunOneProjectAsync` private static, no process-runner interface.
  Every RunTest scope=solution test uses ContosoOrders with exactly one test project.
- `RunTestTests.RunTest_TrxTempFile_DeletedAfterCallAsync` (`RunTestTests.cs:442`) pins TRX deletion in `%TEMP%`.
- `Get-TestRunTimings.ps1` lists only run dirs that contain `summary.json` (`:81-91`).
- `timeoutSeconds` (default 600, `WorkspaceTools.cs:266`) is per project and today covers build + test.
- Overlap: `plan_isolate_build_test_area_into_own_project.md` (on hold) would move `TestRunEngine`, `BuildEngine`,
  `BuildIsolation` into `Engines.BuildTest`. No dirty files in the touched area.
- Description text that says "one after another" / "still builds every test project": `WorkspaceTools.cs:~262-266`,
  `ToolParams.cs:17`, `docs/generated/architecture_tools.md:133`.

Names for the steps (verified 2026-12-04):
- `BuildEngine.RunFullBuildAsync(ct, maxDetails, useScratchDir, level, scope, scopeName, isCallable, repoRoot)`
  (`BuildEngine.cs:240-447`): gate at `:335`, args `build <target> --nologo -v quiet --no-incremental` (`:361-368`),
  `ApplyArtifactsPath` only for the throwaway level (`:373`), pins stripped (`:380`), hardcoded 5 min timeout
  (`:387`, `ToolTimedOutException` `:394`), `ParseDiagnostics(stdout)` (public static `:139`). Callers:
  `WorkspaceBuildTestService.cs:99,457`, `WorkspaceHealthMiscService.cs:202`, `TestInstanceLauncher.cs:323`, about 20
  test call sites in Tests.Tools.Basic.
- `BuildResult` (`Common/BuildModel/BuildResult.cs:7-45`) carries `Errors`/`Warnings` as `List<DiagnosticInfo>`
  (`Common/BuildModel/DiagnosticReport.cs:55-67`): reused for D27's structured build errors.
- `TestRunEngine.RunAsync(scope, scopeName, filter, resultsType, maxDetails, timeoutSeconds, summary, useScratchDir,
  environment, suite, repoRoot, ct)` (`:121-325`); `TestRunResult` positional record (`:51-70`, ends with `Suite`,
  `FullSuiteStale`, `WorktreeCommit`). The wire result is the same record via `TestRunResultProjector.Project`
  (`Engines.Basic/TestRunResultProjector.cs`), wrapped by `WorkspaceBuildTestService.RunTest` (`:512-604`, engine
  call `~:534`). Tool: `WorkspaceTools.RunTestTool` (`:255-273`), description `ToolParams.RunTestDescription`.
- HEAD for the run folder name: `RepoWorktrees.ReadHeadCommit(worktreeRoot)` (`Git/RepoWorktrees.cs:134-145`,
  never throws, null when unknown).
- Pure TestRunEngine tests live in Tests.Basic (`RunTestBlameHangTests`, `TestRunOutcomeTests`,
  `TestRunEngineTrxOutputTests`); `InternalsVisibleTo` Tests.Basic and Tests.Tools.Basic (Engines.Basic csproj
  `:25-26`).
- `TestRunOutcome` pins: `ResultStatusTests.TestRunOutcome_AllValues_AreCoveredByTheStatusRows`
  (`Tests.Basic/ResultStatusTests.cs:831-838`, exact five values) and the status mapping rows (`:845-900`);
  `TestRunOutcomeTests.Outcome_SerializesAsStringAndTheOldBoolFieldsAreGone` (`:106-116`). D27 updates both.

## Risks and open decisions

Question inventory (phase 3; numbers fixed for the session):

Owner decisions:
- Q1 Build-once route: own `dotnet build` call inside TestRunEngine under the held lease, or a gate-free core
  extracted from `BuildEngine`; what it builds (solution vs test projects); build failure reporting.
- Q2 Concurrency cap: default value and surface (constant, startup setting, parameter). Includes Q15.
- Q3 Scheduling order source: previous run's kept timings, hand list, or none.
- Q4 TRX retention: location and layout (Get-TestRunTimings-compatible run dir with `summary.json`?), pruning.
- Q14 Measurement thresholds: what result adopts concurrency as the default.
- Q15 Sequential fallback: merged into Q2 (cap 1 = sequential).
- Q21 NUnit worker cap per testhost (`NUnit.NumberOfTestWorkers`) to limit oversubscription when projects overlap.

Investigations (done 2026-12-04):
- Q20 Tests.ModelEval is selected today (`RoslynSentinel.slnx:20`, csproj `:33` references Microsoft.NET.Test.Sdk;
  `TestRunEngine.cs:177`); live fixtures are `[Explicit]` or `Assert.Ignore`. Implementer default: target selection
  unchanged (it stays in the run; its timing joins the Q3 history).
- Q22 Inside the server `ScratchRoot.Resolve()` with no argument throws unless `ROSLYNSENTINEL_SCRATCH_ROOT` or
  `ROSLYNSENTINEL_REPO_ROOT` is set (`ScratchRoot.cs:20-33`, `RepoRootLocator.cs:19-48`; the launcher
  `scripts/roslynsentinel-mcp-launch.ps1` starts the exe from `RoslynSentinelInstances\builds\<sha8>\Advanced\` and
  sets neither). Implementer default: `ScratchRoot.Resolve(<loaded solution's directory>)` (env var still wins); for a
  worktree run, still the loaded (main) solution's directory.
- Q23 `TestRunOutcome` (`TestRunOutcome.cs:6-22`): Passed, TestsFailed, NoTestsMatched, TimedOut, RunError; no
  build member, by design (build failure inside `dotnet test` = no TRX = RunError; compiler errors only in the
  stdout tail). Raises Q27.

Owner decisions (new):
- Q26 Add a `resultsDirectory` string field to the RunTest result so callers find the kept TRX files.
- Q27 Build-once failure reporting: a new `TestRunOutcome.BuildFailed` with structured build errors, or `RunError`
  with the build errors in Detail.

Probes (need owner OK; they load the box for minutes):
- Q24 Tool probe: `dotnet build` once + concurrent `dotnet test --no-build -p:ArtifactsPath=<dir>` per project works
  (TRX per project, counts equal to sequential).
- Q25 Cap probe: full suite at cap 4 vs uncapped (and with Q21 worker cap), wall and contention timeouts.

Implementer defaults (settled unless the owner objects):
- Q5 Results re-sorted by project name after all complete, so every order-dependent field matches today's output.
- Q6 Build gets `timeoutSeconds` as its own timeout; each project's test run keeps `timeoutSeconds` and the
  `--blame-hang` timeout as today.
- Q7 A per-project exception (Win32, malformed TRX) becomes that project's `RunError` result, siblings continue;
  caller cancellation cancels every child (linked token) and rethrows.
- Q8 Settled by grounding: no cross-project lock needed.
- Q9 scope=solution only (scope=project is one project).
- Q10 Fast and full suites share the path.
- Q11 The lease stays held for build + all projects; no change to BuildGate.
- Q12 Worktree runs use the same path; artifacts dir already per worktree.
- Q13 Build with `-nodeReuse:false --disable-build-servers` and `MSBUILDDISABLENODEREUSE=1` on every child (as the
  worktree script).
- Q16 Scheduler extracted as a generic capped runner taking a delegate, in Engines.Basic next to TestRunEngine
  (only user), tested in-process with a fake delegate.
- Q17 `RunTest_TrxTempFile_DeletedAfterCallAsync` replaced by a test of the Q4 retention behaviour.
- Q18 Description text updated (phase 6 states the schema-budget delta).
- Q19 Proceed despite the on-hold build-test isolation plan; it moves the result later.
