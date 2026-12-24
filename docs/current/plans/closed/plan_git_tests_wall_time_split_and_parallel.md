# Plan: cut RoslynSentinel.Tests.Git wall time - move process-state fixtures to their own project, parallelize the large fixtures

**Status:** IMPLEMENTED 2026-12-02 (outcome PARTIAL). Part A done (421e47ac, c1001398, 9266fd11, d01139f3, 7d7c0e0e): Test-Parallel wall time 567 s -> 409 s, Tests.Git 9.35 -> 6.44 min. Part B (Steps 7-8) was run and REVERTED (7c3c7de3, fc6107b7, ff4f7d13 reverted by 5732215f): Tests.Git alone went 5m17 -> 9m59 with 34 git timeouts (Step 9 SLOWER). Step 10 skipped.

## Outcome (2026-12-02)

- Step 1 baseline: Tests.Git 9.35 min, 1410 results, serial tail from about 3.4 min before the end.
- Step 6: ProcessState 145 results (128 passed, 17 not executed, 3m12), Tests.Git 1265 (1182 passed, 83 not executed, 5m17), 0 failures, 1410 in all. Under `Test-Parallel.ps1` on a loaded box (peer sessions): attempt 1 invalid (overload, 75 timeouts), attempt 2 Tests.Git 7.86 min and ProcessState 8.11 min, total 495 s.
- Part B: both gates green twice, but one full Tests.Git run took 9m59 (34 failures, all 60 s git timeouts) against 5m17 before: reverted. NUnit finding: under `InstancePerTestCase` instance `[OneTimeSetUp]`/`[OneTimeTearDown]` are rejected ("Only static OneTimeSetUp and OneTimeTearDown are allowed"); `GitWorktreeRepoLocalConfigTests` needed them made static. Matches P2: parallel fixtures run 17-27x slower under saturation, so more concurrent git processes cost more than they gain.
- Step 11 final (`git-wall-step11`, same code as after Part A): total wall 408.6 s (baseline 567 s, -28%); Tests.Git 6.44 min, ProcessState 6.70 min; PARTIAL (under 9, over 6). New critical path: `RoslynSentinel.Tests.Git.ProcessState` (serial, `[NonParallelizable]` fixtures) then `RoslynSentinel.Tests.Git`, both competing with Tools.Basic (6m11) and Server (5m25) for 32 CPUs. Follow-up candidates: trim ProcessState's ProjectReferences, drop `[NonParallelizable]` where the fixture has no process state (`GitInProcessCommitRouteSetupTests`), and cut per-test git spawns; do not add fixture-level parallelism blind.
- Linked-helper note: `MoveFile` warned the linked `CasCommitTestSupport.cs` is seen as Tests.Git-owned (suggested ProjectReference and IVT); build and tests are clean without either.
- Not this plan's: `docs/generated/configuration.md` was stale from the modeleval commit 83e8ba30 (left uncommitted by this run); 11 non-Git failures in the baseline run, 5 or fewer later.

## Problem

`RoslynSentinel.Tests.Git` is the critical path of `scripts/Test-Parallel.ps1`: in the run of 2026-12-01 it took
22:03:41 to 22:12:38 (about 9 min, 1410 results: 1310 passed, 100 not executed) while every other test project
finished by 22:10. Source: `RoslynSentinel-ScratchDir/TestResults/parallel-run/RoslynSentinel.Tests.Git.trx`.
The time is lost in two places (average running tests per 30 s bucket, from the same TRX):

1. **Serial tail, 22:09:09 to 22:12:35 (about 3.4 min, concurrency 1.0).** `GitStageToolParityTests` finished alone
   until 22:09:37; then the `[NonParallelizable]` fixtures run alone, one after another, because they mutate
   process-wide state (`GIT_*`, `HOME`/`USERPROFILE`, libgit2's global config search path). Results (executed):
   `GitReaderEnvironmentTests` 41 (25 executed, 69 s), `GitInProcessCommitRouteTests` 35 (68 s),
   `GitConfigOperationTests` 49 (23 s), `GitHooksGlobalConfigTests` 7, `GitInProcessCommitRouteSetupTests` 3,
   `GitConfigReadParityTests` 8 (7 executed), `GitCasCommitEnvironmentTests` 2 (which ran first and alone, 22:03:41):
   145 results in all, 128 executed and 17 `[Explicit]` not executed (16 + 1). `McpServerStatusGitBackendTests`
   (10 tests, 3 s) and one method (`GitToolsSmokeTests.Git_Pull_Divergent...`, 22:12:35 to 22:12:38) are also serial
   but are NOT process-state fixtures and are not the cause (see Out of scope).
2. **Straggler phase, about 22:05:40 to 22:09:09 (concurrency 20 down to 1; the first 2.5 min peaked near 64 running tests
   on a 32-logical-CPU box, so durations in that phase are inflated by oversubscription and Part B's gain is bounded).** Assembly scope is
   `[Parallelizable(ParallelScope.Fixtures)]` (`RoslynSentinel.Tests.Git/AssemblyInfo.cs:7`): tests inside one fixture
   run one after another, so the biggest fixtures set the pace: `GitStageToolParityTests` 65 tests (350 s of test
   time), `GitCommitSeamParityTests` 68 (322 s), `GitWorktreeRepoLocalConfigTests` 63 (272 s),
   `GitCommitReadsParityTests` 51 (269 s), `GitDiffShowToolParityTests` 50 (231 s), `GitLogToolParityTests` 44 (230 s),
   `GitCommitMessageParityTests` 69 (230 s). Each test builds its own temp repo, so the tests are independent;
   only the fixture-level instance fields (set in `[SetUp]`) stop them running together.

Prior art: `docs/current/plans/closed/plan_full_suite_nightly_and_tail_shard.md` (PARKED) considered running these classes
as a second process (its Q41 asks for a separate project instead) and lists the same helper dependencies. This plan
takes the separate-project route; the parked plan's list of 8 classes is stale (its 8th, `McpServerStatusGitBackendTests`,
is not process-state).

## Decision

- **Part A:** a new test project `RoslynSentinel.Tests.Git.ProcessState` (new) holds the seven process-state fixtures.
  Each test project is its own `dotnet test` process (`scripts/Test-Parallel.ps1:27` globs `RoslynSentinel.Tests*.csproj`,
  so no script edit), so env-var mutation cannot reach other tests, and the 3-minute serial run overlaps the main Git
  project instead of following it.
- **Part B:** the six large fixtures whose tests are independent get
  `[Parallelizable(ParallelScope.All)]` + `[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]` (the pattern
  `GitToolsSmokeTests.cs:20-21` already uses), so their instance fields stop racing. `GitCommitMessageParityTests`
  shares one repo and needs a per-case repo first (last step, optional).
- Helpers shared with staying fixtures are LINKED into the new project (`<Compile Include=... Link=...>`), not copied
  and not lifted into `RoslynSentinel.Tests.Support.Basic` (which has no NUnit reference, and the helpers call
  `Assert`). Implementer default; see Risks.
- Moved fixtures keep their namespace `RoslynSentinel.Tests.Tools.Basic`, so no `using` edits.

### Decision log (plan-design, owner present, 2026-12-02)

- D1 (Q1): separate project `RoslynSentinel.Tests.Git.ProcessState` for the seven classes. This reverses the PARKED plan's D41 (second process, no separate project, 2026-11-27) for those classes. Why: P2 shows the serial tail (179 s of serial work) is the biggest single lever and a second test project overlaps it with no new harness. The PARKED plan's body is not edited; at finalize its `[PARKED] Full-run speed` TODO entry gets a note that this plan supersedes the Tests.Git part.
- D2 (Q2): one plan, Part A (Steps 1-6) then Part B (Steps 7-10) gated on Step 6's measurement.
- D3 (Q3): `GitCommitSeamParityTests` is excluded from Part B (its trace2 window filter matches only the non-unique leaf directory name, `:1063`/`:1107`, and setup git calls write into an open window; the PARKED plan's Q48 excluded it too). Fixing it is a separate follow-up.
- D4 (Q4): targets stay as in Step 11: IDEAL = Tests.Git wall time <= 6 min, PARTIAL = < 9 min (baseline about 9 min). Source: P2 (floor about 4.7 min at the measured saturated rate, Part A alone about 5.5 min).
- D5 (Q5): link the shared helpers (`LeakDetectorSetUp.cs`, `CasCommitTestSupport.cs`, `GitHookTestSupport.cs`, `GitTestProcess.cs`); P1 confirms the project builds and the moved tests pass with the links.
- D7: Readiness (plan-design): independent review clean at 68e47181 (2026-12-02). Round 1 found 8 failures and 9 questions, all fixed; round 2 found 3 stale cross-references, fixed; round 3 found none. Probes: P1 (Part A in a throwaway worktree, 0 build errors, 145 + 1265 = 1410 results, 0 failures) and P2 (serial baseline, 23.6 min vs 9 min parallel). Not probed: `MoveFile` into the new project (Step 4 starts with a `dryRun`, TOOL-GAP on refusal) and editing a linked helper through the MCP tools (Risks).
- D6 (Q6): Part B is gated: after Step 6, if Tests.Git wall time is <= 6 min (IDEAL), Steps 7-10 are skipped and the plan closes after Step 11; above 6 min, Steps 7-10 run (minus `GitCommitSeamParityTests`, D3).

## Execution rules

Run mode: Batched - 11 steps over six projects/areas with build and test gates and two measurement runs; an
orchestrator keeps one `Build`/`RunTest` at a time.

- One `Build`/`RunTest`/`dotnet test` at a time (shared `bin/obj`). Implementers confirm `Build` 0 errors for their slice; every `RunTest` and every `scripts/Test-Parallel.ps1` / `Generate-ArchitectureMap.ps1` run is a dispatcher action, never an implementer's. `RunTest` defaults to `suite: fast`, which skips `[Category("OutOfProcess")]` fixtures (every Git fixture here): every `RunTest` in this plan uses `scope: project`, `scopeName: <project>`, `suite: full`, and checks the executed count is not zero.
- Measurement: each wall-time measurement runs `scripts/Test-Parallel.ps1 -ResultsDirectory <scratch root>\TestResults\git-wall-<step>` (a distinct directory per step: the script deletes its results directory, `Test-Parallel.ps1:24`). The metric is per project, first test start to last test end read from that project's TRX (the same metric as the baseline), not the script's total wall time. No script is added for this: a one-off PowerShell read of the TRX.
- No new C# types are added (a csproj, linked existing files, attribute edits, file moves), so no contract skeleton and
  no stub search. Step 4 (moves) is migration-shaped: the old location empties, nothing is left beside.
- Baseline pin: master at `7cb9b358` for the TRX numbers above; Step 1 re-measures before any edit.
- Commits: slices commit with a `Plan: plan_git_tests_wall_time_split_and_parallel` trailer; the last commit carries `Closes:`. This plan's own first commit also carries `scripts/Invoke-ProjectTests.ps1` (created in this design session, owner-authorized) and the TODO.md entry.
- Overlap: `Git status` (2026-12-02) shows no dirty files in `RoslynSentinel.Tests.Git`; a peer session may still hold other
  files, so re-check `Git status` before each commit and commit only this plan's files (CLAUDE.md "Commits").
  `plan_full_suite_nightly_and_tail_shard.md` (PARKED) overlaps in intent and in Part B (its Steps 6a-6d parallelize 9
  Tests.Git fixtures with the same attribute pair) and its D41 rejected a separate test project (see Q1);
  `plan_shorten_verification_loop.md` (IN PROGRESS) is scoped to Tests.Tools.Basic and Tests.Server serial sites.
  `docs/current/TODO.md:48` (cosmetic GitImpl names in Tests.Git helpers, "do with the next Git-area edit") touches the helper files this plan links; not part of this plan.
- New project name: `RoslynSentinel.Tests.Git.ProcessState` matches the `RoslynSentinel.Tests*` glob and is excluded
  from `Tests.Support.*` handling automatically.
- Count check for Part A: executed + not-executed results across Tests.Git and the new project must equal the
  pre-move total (1410 in the baseline run); `[Category("OutOfProcess")]` fixtures stay excluded from the fast suite.

Sizing (tiers from `.claude/implementer-tiers.json`: depth D1 = 3 files / 10 edits; sweep S3 = 2 ops / 25 files / 100 call sites / 3 projects):

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 baseline | 0 (run) | 0 | 0 | 0 | n/a | dispatcher |
| 2 InternalsVisibleTo | 3 | 3 | 0 | 3 | D1 | implementer |
| 3 scaffold | 3 | 3 | 0 | 1 | D1 | implementer |
| 4 move fixtures | 7 (one `MoveFile` call, 7 pairs) | 1 call | 0 | 2 | S1 | implementer-sweep |
| 5 docs and ratchets | 2 (+ generated doc by the dispatcher) | 2 | 0 | 0 | D1 | implementer + dispatcher |
| 6 verify split and gate | 0 (run) | 0 | 0 | 0 | n/a | dispatcher |
| 7 parallelize 3 | 3 | 6 | 0 | 1 | D1 | implementer |
| 8 parallelize 2 more | 2 | 4 | 0 | 1 | D1 | implementer |
| 9 verify Part B | 0 (run) | 0 | 0 | 0 | n/a | dispatcher |
| 10 message parity per-case repo | 1 | about 5 | 0 | 1 | D1 | implementer (senior if stuck) |
| 11 final measure | 0 (run) | 0 | 0 | 0 | n/a | dispatcher |

## Steps

### Step 1 - Re-measure the baseline
- Files: none (scratch output only).
- Depends on: none.
- Effect: text-neutral.
- Change: first copy `RoslynSentinel-ScratchDir/TestResults/parallel-run/RoslynSentinel.Tests.Git.trx` (the 2026-12-01 baseline) and `.../project-run/RoslynSentinel.Tests.Git.workers1.trx` (the serial reference) to `<scratch root>\TestResults\git-wall-baseline\` (a later `Test-Parallel.ps1` run deletes its own results directory). Then run `scripts/Test-Parallel.ps1 -ResultsDirectory <scratch root>\TestResults\git-wall-step1` (no `-Filter`: full suite) once at HEAD. From `RoslynSentinel.Tests.Git.trx` record in the Progress section of the tracker: total results by outcome, executed count per fixture for the 7 moving and the 6 Part B fixtures (`GitStageToolParityTests`, `GitDiffShowToolParityTests`, `GitLogToolParityTests`, `GitWorktreeRepoLocalConfigTests`, `GitCommitReadsParityTests`, `GitCommitMessageParityTests`), Tests.Git wall time (first start to last end), and the time the serial tail began (first minute with average concurrency 1.0).
- Done when: the numbers are in the tracker; total is within 1410 +/- fixtures added since 7cb9b358 (`Git log 7cb9b358..HEAD` for `RoslynSentinel.Tests.Git/` was empty on 2026-12-02).
- Defaults: if the total differs from 1410, use the new total as the pin; unspecified measurement is a RESCOPE.
- Effort: S

### Step 2 - InternalsVisibleTo for the new project
- Files: `RoslynSentinel.Common/RoslynSentinel.Common.csproj`, `RoslynSentinel.Git/RoslynSentinel.Git.csproj`, `RoslynSentinel.Tools.Basic/RoslynSentinel.Tools.Basic.csproj`.
- Depends on: none.
- Effect: text-neutral.
- Change: beside the existing `<InternalsVisibleTo Include="RoslynSentinel.Tests.Git" />` (Common `:31`, Git `:28`, Tools.Basic `:20`) add `<InternalsVisibleTo Include="RoslynSentinel.Tests.Git.ProcessState" />`. `Engines.Basic` and `Engines.Core` grant nothing to `RoslynSentinel.Tests.Git`, so none is added unless Step 4's Build says otherwise (P1: none was needed).
- Done when: `Build` 0 errors (a grant naming an assembly that does not exist yet is harmless).
- Defaults: add a grant to an Engines project only for a CS0122 the Build reports, and note it in the tracker.
- Effort: S

### Step 3 - Scaffold the new project (compile-green, empty of tests)
- Files: `RoslynSentinel.Tests.Git.ProcessState/RoslynSentinel.Tests.Git.ProcessState.csproj` (new), `RoslynSentinel.Tests.Git.ProcessState/AssemblyInfo.cs` (new), `RoslynSentinel.slnx`.
- Depends on: Step 2 (the linked helpers use `internal` Git types).
- Effect: text-neutral; the project has no tests yet.
- Change:
  - csproj: copy `RoslynSentinel.Tests.Git/RoslynSentinel.Tests.Git.csproj` exactly (same ProjectReferences: Common, Engines.Basic, Git, Tests, Tests.Support.Basic, Tools.Basic; same packages and Usings), then add a `<Compile Include>` link group for the shared helpers and the SetUpFixture from `..\RoslynSentinel.Tests.Git\`: `LeakDetectorSetUp.cs`, `CasCommitTestSupport.cs`, `GitHookTestSupport.cs`, `GitTestProcess.cs`, each with `Link="Linked\<name>"`. Trimming ProjectReferences is a later follow-up, not this step.
  - `AssemblyInfo.cs`: `[assembly: Parallelizable(ParallelScope.Fixtures)]` plus a comment that the fixtures here mutate process state and are individually `[NonParallelizable]`. Create it with `CreateFile`/`WriteFile` (or convert to CRLF): the built-in `Write` tool writes LF and `EolAuditRatchetTests` rejects bare LF in `.cs` (P1).
  - `RoslynSentinel.slnx`: one `<Project Path="RoslynSentinel.Tests.Git.ProcessState/RoslynSentinel.Tests.Git.ProcessState.csproj" />` under the `/Tests/` folder, after the `RoslynSentinel.Tests.Git` entry.
- Done when: `Build` 0 errors for the solution (solution-scope `Build` builds the `.slnx` on disk, so no reload is needed to compile the new project; the linked helper files compile in the new assembly).
- Defaults: link rather than copy; if a linked file pulls in a type not in the new project, link that file too (and list it in the tracker) rather than copy it; the `AssemblyInfo.cs` comment says the fixtures in this project mutate process-wide state and are individually `[NonParallelizable]`; ties go to the lower-risk option.
- Effort: S

### Step 4 - Move the seven process-state fixtures
- Files: `GitCasCommitEnvironmentTests.cs`, `GitConfigOperationTests.cs`, `GitConfigReadParityTests.cs`, `GitHooksGlobalConfigTests.cs`, `GitInProcessCommitRouteTests.cs`, `GitInProcessCommitRouteSetupTests.cs`, `GitReaderEnvironmentTests.cs`, all from `RoslynSentinel.Tests.Git/` to `RoslynSentinel.Tests.Git.ProcessState/` (one `MoveFile` call; the SDK glob picks them up).
- Depends on: Steps 2 and 3.
- Effect: text-neutral (same tests, same namespace, now in a separate test process; test names are unchanged).
- Change: first `LoadSolution(forceReload: true)` so the new project is loaded (`MoveFile` refuses a `.cs` destination in no loaded project, `MoveSetPlanner.cs:170`). Then ONE `MoveFile` call: `namespaceHandling: keep` (required), `addInternalsVisibleTo: false`, `addProjectReferences: false`, and `moves` = seven pairs `{ sourcePath: "RoslynSentinel.Tests.Git/<name>.cs", destinationPath: "RoslynSentinel.Tests.Git.ProcessState/<name>.cs" }` for the seven file names above; run it first with `dryRun: true` and read the reported needs, then repeat without `dryRun`. If the move is refused for a loaded project, report a TOOL-GAP; do not fall back to shell moves. Route record: `MoveFile` was NOT exercised by probe P1 (its brief had it move the files with plain file moves in the throwaway worktree); precedent is the Git split (`plan_isolate_git_area_into_own_project`, commits 88975f2d and b8a7dc82, 30 files moved with `MoveFile`), and the `dryRun` is the in-run probe. New `.cs`/csproj files are written CRLF (EOL ratchet). Nested helper types (`GitConfigOperationTests.ThrowingConfigReaderProxy`, `ThrowingReaderProxy`/`ThrowingLogger` in `GitInProcessCommitRouteTests`) move with their fixture. Keep every `[NonParallelizable]` as is; they run serially inside the new project, which is correct for the fixtures that mutate env. `GitInProcessCommitRouteSetupTests` has no process-state of its own (`:18` says "kept serial like GitInProcessCommitRouteTests"): move it too; dropping its attribute is a follow-up, not this step.
- Done when: `Build` 0 errors for both projects. `GitReaderParityTests.ScriptedReader` is NOT used by the moved fixtures (it stays with `McpServerStatusGitBackendTests`); a CS0103/CS0246 for a helper other than the four linked files means link that file (Step 3 default).
- Defaults: tie goes to leaving a fixture in `RoslynSentinel.Tests.Git` rather than moving a fixture with non-obvious extra dependencies; report it.
- Effort: S

### Step 5 - Documentation, generated map and ratchets
- Files: implementer: `docs/current/references/reference_architecture_map.md` (hand-written project list near `:34-37`), `RoslynSentinel.Tests.Git/AssemblyInfo.cs` (its comment points at fixtures that moved). Dispatcher: `docs/generated/architecture_projects.md` (generated; never hand-edit). `GitCommitRoutePinRatchetTests` scans every `RoslynSentinel.Tests*` directory by text and needs no edit (the moved InProcess fixtures already contain `inProcessCommit` or `InitRepo(`).
- Depends on: Step 4.
- Effect: text-neutral.
- Change: implementer adds the new project line to the reference map and rewords the Tests.Git `AssemblyInfo.cs` comment to say env-mutating fixtures live in `RoslynSentinel.Tests.Git.ProcessState` (CRLF kept). Dispatcher then runs `scripts/Generate-ArchitectureMap.ps1` (it runs three `dotnet test` invocations: architecture, scenario-catalog and configuration-reference freshness) and checks the diff of every generated doc: expected is exactly one new row in `architecture_projects.md` for `RoslynSentinel.Tests.Git.ProcessState` with the same six references as Tests.Git (P1); any other generated-doc change is investigated before committing.
- Done when: `ArchitectureDocFreshnessTests` (in `RoslynSentinel.Tests.Server`, `RunTest scope: project, scopeName: RoslynSentinel.Tests.Server, suite: full`) passes; `Build` 0 errors.
- Defaults: unspecified doc edits are a RESCOPE; do not edit `plan_full_suite_nightly_and_tail_shard.md`.
- Effort: S

### Step 6 - Verify the split (dispatcher, plain calls)
- Files: none.
- Depends on: Steps 4 and 5.
- Effect: text-neutral.
- Change: `RunTest` (`scope: project`, `suite: full`, `timeoutSeconds: 1800`) for `RoslynSentinel.Tests.Git`, then for `RoslynSentinel.Tests.Git.ProcessState`, one at a time. Compare to Step 1. Record each `RunTest` result's `duration` field for the tracker: Tests.Git's is the comparator Step 9 uses. Then `scripts/Test-Parallel.ps1 -ResultsDirectory <scratch root>\TestResults\git-wall-step6` (full) once: the two projects now run at the same time, which no earlier run has done. Record each project's wall time from its TRX (execution rules, Measurement): this is the Part B gate (D6): Tests.Git <= 6 min means skip Steps 7-10, and this run is the final measurement (Step 11).
- Done when (outcome classes):
  - `IDEAL`: both projects green; executed + not-executed across both equals the baseline total; the new project reports 145 results (128 passed, 17 not executed, about 3 min alone) and Tests.Git 1265 (1182 passed, 83 not executed, about 5.3 min alone) - the P1 numbers; `EolAuditRatchetTests` passes.
  - `COUNT-MISMATCH`: totals differ - find the missing fixture (a filter or `OutOfProcess` category mismatch) before continuing.
  - `NEW-FAILURE`: a moved fixture fails in the new project but passed before - most likely a missing `LeakDetectorSetUp` side effect (`RepoQueryProvider.Current` install) or a helper link; fix in this step, do not proceed.
- Defaults: a failure that was in `reference_known_failing_tests.md` before the move stays known.
- Effort: S

### Step 7 - Parallelize the first three large fixtures (Part B, gated: run only if Step 6 measured Tests.Git above 6 min)
- Files: `RoslynSentinel.Tests.Git/GitStageToolParityTests.cs`, `GitDiffShowToolParityTests.cs`, `GitLogToolParityTests.cs`.
- Depends on: Step 6 and its gate (so a Part B flake is not confused with a split problem).
- Effect: text-neutral (test behaviour unchanged; scheduling only).
- Change: add `[Parallelizable(ParallelScope.All)]` and `[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]` to each fixture class (the `GitToolsSmokeTests.cs:20-21` pattern). Before adding, confirm for each: the fixture's `[SetUp]` instance fields (`_root`, `_repo`, `_counter`, `_messageFiles`) are per-test (they are; with a fresh instance per test the `++_counter` / `_messageFiles++` races disappear); an instance `[OneTimeSetUp]`/`[OneTimeTearDown]` is allowed only if it reads and writes only `static` members (a field it sets on the instance is not visible to the per-test instances), otherwise leave the fixture out; and any `static` mutable member is read-only after setup. Read the fixture's header comment first: `GitWorktreeRepoLocalConfigTests.cs:15` and `GitCommitMessageParityTests.cs:12` carry a "KNOWN FLAKE on full/parallel runs" note.
- Done when: `Build` 0 errors; dispatcher: `RunTest` with `scope: project`, `scopeName: RoslynSentinel.Tests.Git`, `suite: full`, `filter: FullyQualifiedName~GitStageToolParityTests|FullyQualifiedName~GitDiffShowToolParityTests|FullyQualifiedName~GitLogToolParityTests` twice in a row, each with the executed count equal to Step 1's executed count for those three fixtures (61 + 49 + 44 on the 2026-12-01 baseline) and 0 failures.
- Defaults: if a fixture has a static mutable member written by tests, do NOT parallelize it; report it and leave it out. A failure that matches a fixture's documented known flake is read against that header before it counts as `FLAKY`. Ties go to the lower-risk option.
- Effort: S

### Step 8 - Parallelize two more large fixtures (Part B, gated like Step 7)
- Files: `RoslynSentinel.Tests.Git/GitWorktreeRepoLocalConfigTests.cs`, `GitCommitReadsParityTests.cs`.
- Depends on: Step 7 (same hazard check; pairs with nothing - one build at a time).
- Effect: text-neutral.
- Change: same attributes and same checks as Step 7. `GitWorktreeRepoLocalConfigTests` has 6 instance fields set in `SetUp` (`_root`, `_repo`, `_wt`, `_firstSha`, `_excludesFile`, `_orderFile`) and 2 static (`:23-30`), and a template built in an instance `[OneTimeSetUp] BuildTemplate` (`:59`) with an instance `[OneTimeTearDown] DeleteTemplate` (`:103`) that touch only statics (`_template`, `_templateFirstSha`), read-only afterwards: the allowed form in Step 7 (highest per-test cost, biggest win). `GitCommitSeamParityTests` is NOT parallelized (D3: its trace2 window filter keys on the non-unique leaf directory name, `:1063` and the `.EndsWith("/" + directoryName ...)` filter at `:1107`).
- Done when: `Build` 0 errors; dispatcher: `RunTest` (`scope: project`, `scopeName: RoslynSentinel.Tests.Git`, `suite: full`, `filter: FullyQualifiedName~GitWorktreeRepoLocalConfigTests|FullyQualifiedName~GitCommitReadsParityTests`) twice in a row, each with the executed count equal to Step 1's (35 + 31 on the 2026-12-01 baseline) and 0 failures.
- Defaults: as Step 7. Leave `GitCommitSeamParityTests` unchanged.
- Effort: S

### Step 9 - Verify Part B (dispatcher, plain calls; gated like Step 7)
- Files: none.
- Depends on: Steps 7 and 8.
- Effect: text-neutral.
- Change: `RunTest` `RoslynSentinel.Tests.Git` (`scope: project`, `suite: full`, `timeoutSeconds: 1800`) three times, one at a time.
- Done when (outcome classes):
  - `IDEAL`: three consecutive green runs, same executed count.
  - `FLAKY`: a test fails in some runs only - revert that fixture's two attributes (record which fixture and the failing test), re-run, continue.
  - `SLOWER`: the project's duration is higher than Step 6's `RunTest`-alone figure for Tests.Git (about 5.3 min in P1; compare like with like, not with the `Test-Parallel` figure) - revert Part B in full and record the measurement (thread-pool or disk saturation from too many git processes at once is the hypothesis).
- Defaults: a revert is a one-fixture revert, not a plan abort.
- Effort: S

### Step 10 - (optional, gated like Step 7) Per-case repo for GitCommitMessageParityTests
- Files: `RoslynSentinel.Tests.Git/GitCommitMessageParityTests.cs`.
- Depends on: Step 9.
- Effect: text-neutral (same assertions, one repo per case).
- Change: today one `_repository` field is built in `[OneTimeSetUp]` (`:17` field, `:19-28`) and removed in `[OneTimeTearDown]` (`:30-37`), and every case commits with `git commit --allow-empty` and reads `HEAD` back from it (`GitCommitMessageTestSupport.CommitWithRealGit`, `:55-63`, `CompareWithGit`), so cases would race on `HEAD`, `index.lock` and the ref lock if run together. Turn the two one-time methods into `[SetUp]`/`[TearDown]` that create and delete a repo per test (`GitCommitMessageTestSupport.NewRepository` is a single `git init` and `CommitWithRealGit` already takes the repository path, so `GitCommitMessageTestSupport.cs` needs no edit), then add the two parallel attributes. `GitCommitMessageParityTests.cs:12` carries a "KNOWN FLAKE on full/parallel runs" note: read it first. 67 executed tests, 230 s of parallel-run test time (47 s serial).
- Done when: `Build` 0 errors; dispatcher: `RunTest` (`scope: project`, `scopeName: RoslynSentinel.Tests.Git`, `suite: full`, `filter: FullyQualifiedName~GitCommitMessageParityTests`) twice in a row, executed count equal to Step 1's (67 on the baseline) and 0 failures.
- Defaults: skip this step if Step 9's measured gain already meets the target in Step 11.
- Effort: M

### Step 11 - Final measurement (dispatcher)
- Files: none.
- Depends on: Step 6, and Step 9 (and 10 if run) when Part B ran.
- Effect: text-neutral.
- Change: if Part B was skipped (D6), Step 6's `Test-Parallel.ps1` run is the final measurement: classify it below and skip this run. Otherwise run `scripts/Test-Parallel.ps1 -ResultsDirectory <scratch root>\TestResults\git-wall-step11` (full) and compare per-project wall time (execution rules, Measurement) with Step 1.
- Done when (outcome classes):
  - `IDEAL`: Tests.Git wall time at most 6 min and no other project slower than before.
  - `PARTIAL`: Tests.Git under 9 min but over 6 min - record the new critical path (likely `RoslynSentinel.Tests.Git.ProcessState` at about 3 min, or the straggler fixture list) for a follow-up; the plan still closes.
  - `NO-GAIN`: no improvement - record the measured concurrency profile and why; do not add further parallelism blind.
- Defaults: close the plan with `Closes:` only for IDEAL or PARTIAL.
- Effort: S

## Design review (checklist `reference_design_review_checklist.md`, 2026-12-02)

1. Named types: pass - no new C# types or DTOs (csproj, links, attributes, file moves).
2. One definition per value: pass - helpers are linked, not copied; the project name appears in the csproj, slnx and three IVT lines (all required by MSBuild, none maintained as a value in code); the `[Parallelizable]` attribute pair is the existing `GitToolsSmokeTests` pattern.
3. Reuse: pass - reuses `GitTestRepo`/`GitTestEnvironment` (already in `Tests.Support.Basic`), links the four Tests.Git helpers, copies the existing test csproj (no shared test props exist: `Directory.Build.props` holds only NuGet audit, satellite-resource and hard-link settings); lifting helpers to Support.Basic rejected (no NUnit there; the helpers call `Assert`).
4. Layering and size: pass - test-only change; no `Common` code added; none of the edited files is near 1500 lines (largest: `GitStageToolParityTests` 1213); PARKED `plan_full_suite_nightly_and_tail_shard.md` overlaps and is superseded for Tests.Git by D1; `plan_shorten_verification_loop` (IN PROGRESS) is scoped to Tests.Tools.Basic and Tests.Server.
5. Blast radius: pass - 7 file moves with no namespace change; no member changes. The next change to this area (another env-mutating fixture) touches one place: put it in `RoslynSentinel.Tests.Git.ProcessState` (the `AssemblyInfo.cs` comments in both projects say so).
6. Structured information: not applicable (no wire or in-process signals).
7. Simplicity: simplest version = Part A only (D2/D6 make Part B conditional). Smaller alternatives rejected: (a) drop `[NonParallelizable]` from the seven fixtures - unsafe, they mutate process state; (b) run the seven classes as a second process of the same project (PARKED D41) - needs new harness code in `Test-Parallel.ps1` and the filter plumbing, where a second project needs only a csproj; (c) pass env per call instead of process-wide - not possible for libgit2's global config search path. The change is not more complex than needed.

## Tests and measurement

No new tests: this plan moves and re-schedules existing ones. Behaviours map to existing checks (checklist items 8-11 are not triggered: no new fixtures, no new out-of-process work).

| Check | Fixture / tool | Asserts | Pass criterion |
| --- | --- | --- | --- |
| Split lost no test | `RunTest` both projects (Step 6) | result counts | Tests.Git 1265 + ProcessState 145 = 1410 results, 0 failures (P1 reference) |
| New files are CRLF | `EolAuditRatchetTests.NoCsFileInTheRepoHasBareLfLineEndings` (Tests.Basic) | no bare LF in `.cs` | passes |
| Git commit-route source ratchet unaffected | `GitCommitRoutePinRatchetTests` (Tests.Git) | text scan of every `RoslynSentinel.Tests*` directory | passes |
| Architecture doc has the new project | `ArchitectureDocFreshnessTests` (Tests.Server) | regenerated content equals committed | passes after Step 5 |
| Wall-time gain | `scripts/Test-Parallel.ps1` (Steps 6, 9, 11) and `scripts/Invoke-ProjectTests.ps1 -TestWorkers 1` for a serial reference | per-project wall time, per-fixture span | outcome classes in Steps 6, 9 and 11 |

Baseline: parallel run 2026-12-01 22:03-22:12 (`parallel-run/RoslynSentinel.Tests.Git.trx`, master `7cb9b358`, about 9 min; 1410 results) and the serial run 2026-12-02 (`project-run/RoslynSentinel.Tests.Git.workers1.trx`, 23.6 min, summed test time 1409 s); Step 1 re-measures. Outcome-to-action: IDEAL (<= 6 min) skips Part B and closes; PARTIAL (6-9 min) runs Part B (D6) then re-measures; NO-GAIN records the profile and stops.

## Out of scope

- `McpServerStatusGitBackendTests` stays `[NonParallelizable]` for now: all 10 tests took 3 s in the baseline run, so it is not the cause. Dropping the attribute is a separate change that should come with a status-bound fix (the slow-probe test takes about 15 s in the IDE; unmeasured cause, `DiscoverAllDeclaredTools` is the leading hypothesis).
- Dropping `[NonParallelizable]` from `GitInProcessCommitRouteSetupTests` or `GitInProcessCommitRouteTests` (`GitCommitSeamParityTests` already runs a trace2 window alongside parallel fixtures, so the exclusivity claim may be stronger than needed; hypothesis, untested).
- The single `[NonParallelizable]` test `GitToolsSmokeTests.Git_Pull_DivergentBranchesWithNoPullConfig_MergesInsteadOfFailingAsync` (`:1381`, sets `GIT_CONFIG_NOSYSTEM`, restored in `finally`): moving one method needs its private helpers; leave it.
- Trimming the new project's ProjectReferences to the minimum.
- Lifting the shared helpers into `RoslynSentinel.Tests.Support.Basic` (needs a NUnit reference or a split of the assert members).
- The 100 not-executed results in the baseline run and the `OutOfProcess` category.

## Risks and open decisions

Open questions (plan-design phase 4; the Status line counts them). Q1-Q6 are settled as D1-D6 in the Decision log above.
- P1 (probe, DONE 2026-12-02 at master `7cb9b358`, throwaway worktree under the scratch root, removed afterwards): Part A as written in Steps 2-5 builds with 0 errors on the first Build (only the 129 existing CS0618 warnings; no duplicate-document warnings; the four linked files were enough; no extra IVT grants; no restore problem). `RunTest` (suite full, run one at a time): `RoslynSentinel.Tests.Git.ProcessState` 145 results = 128 passed + 17 not executed, 0 failed, 3m06s; `RoslynSentinel.Tests.Git` 1265 results = 1182 passed + 83 not executed, 0 failed, 5m21s (so the two projects total 1410 results, 1310 passed, as in the baseline). Ratchets: `RoslynSentinel.Tests.Basic` `RatchetTests` (EolAudit, Layering, TestPlacement, Whitespace) 40 passed, 1 skipped, 0 failed; `GitCommitRoutePinRatchetTests` (in Tests.Git) passed; `ArchitectureDocFreshnessTests` fails only because `docs/generated/architecture_projects.md` lacks the new project row (a one-row diff, fixed by regenerating). Findings: (1) the built-in `Write` tool writes `.cs` with LF; the new `AssemblyInfo.cs` needed CRLF (use `CreateFile`/`WriteFile` or convert). (2) `Build`/`RunTest` `scope=project` resolve names in the loaded solution: the new project is found only after `LoadSolution(forceReload: true)` (already in Step 4). (3) Tests.Git alone, with nothing else running, took 5m21 after the split, so under `Test-Parallel.ps1` (other projects competing) it will likely be above 6 min and the Part B gate (D6) is likely to trigger.
- P2 (probe, DONE 2026-12-02, owner request): serial baseline. Route: new `scripts/Invoke-ProjectTests.ps1 -Project RoslynSentinel.Tests.Git -TestWorkers 1` (`RunTest` cannot pass NUnit runsettings; shell `dotnet test` is hook-blocked; owner authorized the script). Result at master `7cb9b358` plus the plan edits, TRX `RoslynSentinel-ScratchDir/TestResults/project-run/RoslynSentinel.Tests.Git.workers1.trx`: 1310 passed, 1 skipped, wall 1415.6 s (23.6 min), summed test time 1409 s (median test about 1 s), against the parallel run's 540 s wall and 9153 s summed test time. Findings:
  - Parallel is only 2.6x faster than serial on a 32-logical-CPU box. Serial work completed per parallel minute: about 180-350 s in minutes 1-5 (saturated, 5-6x ceiling), 30-60 s per minute in minutes 6-9 (1x, the tail).
  - Contention: ordinary fixtures run 2-8x slower in the parallel run; the `[Parallelizable(ParallelScope.All)]` fixtures run 17-27x slower (22 such fixtures, 220 s of serial work in all, e.g. `GitToolsSmokeTests` 73 s serial vs 1522 s parallel). Worst tests: `Measure_CliPatchVersusLibgit2Patch_MedianOf10` 4.2 s serial vs 93 s parallel; `Commit_WithUntrackedFiles_RepresentativeAsync("listed-non-ascii-and-spaces")` 4.0 vs 84.9; `Scenario09_SubmoduleAsync` 4.0 vs 79.1; the `GitRevertTrailerTests` tests about 2 s vs 45-62 s. Many parallel-run tests take 40-93 s against 60 s git timeouts (flake exposure).
  - Fixtures that gain nothing from parallelism (serial sum = parallel span, by design): `GitReaderEnvironmentTests` 69 s, `GitInProcessCommitRouteTests` 68 s, `GitConfigOperationTests` 24 s; the seven process-state fixtures total 179 s of serial work, which is the whole serial tail.
  - The six Part B fixtures hold 172 + 124 + 112 + 76 + 50 + 48 = 582 s of serial work, but the box is already saturated while they run, so Part B can only fill the low-concurrency window after minute 5; its gain is bounded and it adds more concurrent git processes. The saturated rate (about 300 s of serial work per minute) puts the floor near 4.7 min; Part A alone should reach about 5.5 min.

Settled as implementer defaults (grounding 2026-12-02): `LoadSolution(forceReload)` before the moves; CRLF for new files; the linked set is complete
(`LeakDetectorSetUp` also carries `TestHostAmbientDefaults.Apply()` through its base class); NUnit `[OneTimeSetUp]` under `InstancePerTestCase` is not a design
dependency because `GitWorktreeRepoLocalConfigTests` writes only statics there; method-level `[NonParallelizable]` exclusion is not a design dependency;
two test hosts overlap on a CPU-oversubscribed box (peak about 64 running tests on 32 logical CPUs), so Step 9 and Step 11 keep the `SLOWER` / `NO-GAIN` classes.
Cite `reference_splitting_functionality_out_of_common.md` section 5 and `reference_split_folder_into_new_project_with_movefile.md` for the new-project checklist and the `MoveFile` recipe.

Earlier risk notes:

- **Helper sharing (implementer default: link).** `CasCommitTestSupport` (5 other users plus `GitHookTestSupport`), `GitHookTestSupport` (5 other users plus `GitCommitMessageTestSupport`) and `GitTestProcess` (8 files) are used by both moving and staying fixtures. Options: link the files (chosen: no duplication, no NUnit in Support.Basic, three file links) / copy them (drift) / lift to Support.Basic (needs NUnit there). Recommendation: link. Linked files compile into both assemblies; a signature change is picked up by both.
- **Missing global side effects.** `LeakDetectorSetUp` (global `[SetUpFixture]`) installs `RepoQueryProvider.Current ??= GitReaders.Default` and snapshots the working directory; the new project gets it by link (Step 3). `GitTestRepo` keeps process-wide static state (`EmptyRepoTemplate`, `_templateEnvironmentFingerprint`) that the new process rebuilds; it falls back to `git init` when `HOME` differs. Hypothesis that nothing else global is needed; Step 6 is the check.
- **Linked files in two projects (hypothesis).** The four linked helpers appear as documents in both Roslyn projects; whether the MCP edit tools and the write gate handle an edit to a linked file in both owners is unverified (P1 could not test it in a throwaway worktree). Edit linked helpers rarely; if a tool misbehaves on one, report a TOOL-GAP.
- **Two testhosts, one disk.** The new project and `RoslynSentinel.Tests.Git` now run at the same time, both spawning git; a saturated disk could make timing-sensitive tests slower. Measured in Step 6 and Step 11.
- **Part B hazard checks are by reading, not proof.** The per-fixture analysis that found each fixture independent did not read every test body (`GitCommitSeamParityTests`, `GitWorktreeRepoLocalConfigTests` and `GitCommitReadsParityTests` bodies in particular). Steps 7-9 run each changed fixture repeatedly before it stays.
- **NUnit semantics not verified:** whether a method-level `[NonParallelizable]` inside a parallel fixture excludes other fixtures while it runs; and `[OneTimeSetUp]` under `InstancePerTestCase` (Step 7 allows an instance one-time method only when it touches statics alone; the Step 8/10 "green twice" runs are the check).
- **Coverage of per-fixture wall time is estimated** from one run (2026-12-01); Step 1 re-measures.
- **A new `RoslynSentinel.Tests*` project needs a fresh `dotnet test` project list for any tool that caches one** (`RunTest scope=solution` discovers by solution, `scripts/Invoke-WorktreeTests.ps1` selects slnx projects by default); the slnx entry in Step 3 is what registers it.
