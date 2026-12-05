# Plan: Finish the move off PersistentWorkspaceManager in tests (consumers, deferred files, shared fixtures)

**Status:** DRAFT 2026-12-04. plan-design phase 4: 9 decisions recorded (D1-D9); open: Q4, Q5, Q8, Q9, Q11, Q13, Q16, Q18.

## Problem
Remainder of [plan_test_workspace_fake_migration](plan_test_workspace_fake_migration.md) (the source doc; Steps 1-9b
and the Step 10 fake extensions are committed, last `73bb7324`). Left:
- Step 10 consumers: files the fake extensions were meant to unlock.
- Step 8 tail: `MoveFileSetTests.UndoChange_RestoresWholeSetAsync`, two `EditEffectSliceFourTests`, `RunTestTests`.
- Step 9b tail: five Server status files, `ToolParameterAliasTests` host-free table tests.
- "Deferred files": swaps reverted or skipped.
- Step 11 (absolute temp paths in `TestSolutionBuilder`) and Step 12 (shared workspace for disk-backed tests).

Goal: fewer tests pay for a real manager, an MSBuild load or working-directory writes. Success: the same behaviour is
still asserted, 0 failures including repeated parallel runs, touched fixtures measurably faster than a pinned
baseline (under review, Q1). A swap that makes a test pass vacuously is a failure; keeping a file on the real manager
is a valid result.

## Grounding (2026-12-04, HEAD e8a0e6af; explore-tier2, nothing built or run)
Definitions:
- Fake: `FakeWorkspaceManager` + `InMemoryWorkspace` (`RoslynSentinel.Tests/Fakes/`), in-memory solution.
- Test-s: sum of per-test durations in the TRX, inflated by parallel load. Wall: project elapsed time.
- EOL backstop: the real manager normalizes line endings on apply; the fake does not.
- Operation blob: on-disk undo record written on apply (`RoslynSentinel.Common/OperationBlobWriter.cs`).
- Vacuous pass: a test still green on the fake although the behaviour it checks never ran.

Timings (nightly 73bb7324): Tools.Basic 2714 test-s, wall 239 s. Step 12 families 861 test-s over 14 fixtures
(CreateFileDeleteFile 298.8, MoveFileCopyAndObsolete 69, MoveFileSet 64.9, SemanticFindReplaceConstruction 63.1,
NullForgiving 55.5, UndoChange* 152.4, MoveFile 51.2, EolInheritance 46.7, others 59.3). RunTestTests 649. Not in
Step 12 scope: SearchMode 139.8, CreateProjectOwnWrites 97.8, PathCaseLookup 72.6. Most (a)-(c) fixtures 0.1-7 s.

Corrections to the source plan:
- Step 12 classes run `ParallelScope.All` (e.g. `CreateFileDeleteFileTests.cs:20`, `MoveFileTests.cs:13`).
- The five Server status files are blocked by fake breaker members that throw (`ServerStatusTools.cs:176-181`), not
  by the reload-failure provider.
- Leak-guard users left: 5 fixtures (BatteryTwenty, BatteryEighteen, MoveMemberToolCollateralRefusal,
  MoveMemberToolMultiAgentRefusal, BatteryTwentyFour).
- Step 11: bare paths come from two builder overloads; the 2-arg one has 590 call sites in 206 files, only 18 files
  (70 sites) also build a real manager. Bare names are also result keys and inputs (150+ lookups in 19 files,
  1224 `"Test.cs"` literals), so changing the default reaches fake-based tests.
- A `File.Exists` seam is not enough: 72+ direct IO matches in 9 files, no `IFileSystem` seam exists, and it would
  land in `Common` (`PersistentWorkspaceManager` 3568 lines).
- Would pass vacuously on the fake: `BatteryTwentyTests.cs:897`, `ComprehensiveToolTests.cs:130-135`.
- `MoveFileSetTests` has three more seed-then-reload tests (`:399-401`, `:444-445`, `:464`).
- `ToolParameterAliasTests`: only `:266`, `:274`, `:282`, `:606` are host-free (`:323`, `:350`, `:677` need the host).
- A fatal blob-write failure trips the unrecoverable breaker (`OperationBlobHelper.cs:41-48`), which would poison a
  shared manager (trigger likelihood is a hypothesis).
- `TestEngines.CreateProvider` does NOT leak a real manager into role interfaces (source hypothesis refuted).
- Fake gaps: `GetSolutionFolderItems`, `GetHealthComponents`, breaker members, `RecordSearchOutcome`,
  attribution-ledger and edit-effect providers. Breakers, rate limiter, folder-item reader, health builder and path
  resolver are public or visible to the fake, so it can delegate without copying logic.

Hypotheses the design rests on: share of Step 12 test-s that is MSBuild load; a once-loaded solution can be given to
a fresh manager per test; which of the 18 files actually write to disk; the 7 nightly failures are fixed by e8a0e6af.

## Decision
- 2026-12-04 Owner: design the whole remainder (override of the implement-plan gate refused; design first).
- 2026-12-04 D1 (Q1): report both test-s alone (A) and full-suite wall (B). The headline measure is that a
  full-suite run stays close to the individual fixture and project runs instead of degrading: past work sped up
  isolated runs while the full suite barely moved and the same fixtures got much slower inside it. Owner's view:
  heavy manager overhead is made worse by high parallel load (hypothesis, not measured).
- 2026-12-04 D2 (Q2): two plans: cleanup (this doc's leftovers and Step 11) and speed (contention, Step 12).
- 2026-12-04 D3 (Q3): option B, fake members that delegate to the real classes; option C (attribution and
  cancellation behaviour) is a possible follow-up, not in these plans.

Evidence for D1 (nightly 73bb7324):
- Projects appear to run one after another (sum of project walls 958 s, total 991 s), so the inflation there is
  within a project: CreateFileDeleteFile 299 test-s inside a 27 s window.
- In Tools.Basic (wall 239 s) the manager-loading families finish within about the first 70 s; the tail is
  RunTest, Build and git fixtures plus two reload fixtures (to 175-239 s). Making Step 12 fixtures cheaper cannot
  shorten that project's wall directly.
- Tests.Git and Git.ProcessState are 470 of the 991 s.
- No recorded run has these fixtures alone, so inflation is unmeasured (P1, P4).

Existing probe data (roslynsentinel-21, 2026-12-04; commit `3b3b3b11`, which PREDATES this migration, so it is not a
baseline until re-run at HEAD). TRX per project, `summary.json`, `cpu.csv`:
`C:\tmp\rs-testtrees\_results\3b3b3b11-20261204-002237-34844\` (BASE, one project at a time) and
`<scratch>\plan_design_concurrent_runtest\results\` (P1 all 14 at once, P2 same with 4 NUnit workers, P3/P4 cap 4);
script `Run-Probe.ps1` there; summary in `plan_concurrent_runtest_solution_scope.md`.

| Measure (BASE / P1 / P4) | Value |
|---|---|
| Suite wall, s | 1351 / 391 / 432 |
| All test-s | 9989 / 15794 / 14299 |
| Tools.Basic wall, s | 280 / 389 / 380 |
| Tools.Basic test-s | 3144 / 6894 / 6893 |
| Tools.Basic tests over 30 s, RunTestTests excluded | 0 / 48 / 43 |

- The other large projects inflate far less (Git +6 to +18%, Server +19 to +34% test-s).
- In P4 the 43 slow tests (2875 test-s of a 3749 s increase over 243 fixtures) start between t=7 and t=92 s but mostly
  end in a few clusters (t=80-95 s). Many fixtures gain a near-equal +75 to +95 s. This suggests tests blocked on one
  shared thing that releases, not per-test overhead scaling with load (hypothesis; what blocks is unknown).
- MoveFile* and PathCaseLookup rise only 5-15%; CreateFileDeleteFile 290 to 1177, SFR and UndoChange roughly double.
- Only total CPU was recorded; no disk, memory or process-count data, nothing for or against manager involvement.
- roslynsentinel-21 reports the owner described the degradation as seen in `RunTest` scope=solution (about 5 min high
  CPU, then about 10 min low CPU); its plan targets running projects concurrently, cap 4 (confirm via Q12).

Owner profile of a `Tools.Basic` run (2026-12-04, VS CPU Usage,
`<scratch>\Profiler\Report-a7bca1fc0fa041f0.diagsession`, 5:37 under the profiler):
- testhost CPU high for about the first 75 s (owner: machine over 70% there), low until about 1:52, then near idle to
  5:37; Task Manager showed the machine at 5% at about 5:00. Most of the run is waiting, not computing.
- Hot path: `GitBackendWarmup.RunRepoProbeAsync` 734 s self of 2627 total. This is production code, not a test: every
  successful load starts it (`PersistentWorkspaceManager.cs:913`, registered at
  `EngineServiceCollectionExtensionsBasic.cs:50`).
- Unexplained: `TestSolutionFixture` copies live under `%TEMP%`, which is in no repository, so the probe should only
  run `Repository.Discover` and return (`GitBackendWarmup.ProbeRepository`). `Path.Combine` 148 s self and
  `NUnit.Framework.Assume` about 6% suggest misattributed frames (hypothesis). Not verified either way.
- Owner's reading: `Tools.Basic` is dominated by git tests that should move out (Q13).
- Resolved the same day (call tree export): this was an instrumentation session, so times are per-method elapsed
  time including waits, not CPU. The probe's work is `Repository.Discover`, 1.75 s total over 409 calls (about 4 ms,
  no `git` spawn). The 734 s sits in the async method itself and is treated as an accounting artefact (inference);
  P5 dropped. `GitTestRepo.ReadOnDedicatedThread`: 148 s over 1054 calls (git processes run by test setup).
- The `.diagsession` is a zip of binary profiler data; not readable here without VS tooling. Exports work.

Full-run history (`<results>` from 2026-11-12): suite wall 991-1598 s with no upward trend. Git tests left
Tools.Basic for `Tests.Git*` on about 2026-11-25 (Tools.Basic wall about 1200 to 270 s; Git projects 423-697 s,
1410 tests, about half the suite now). The owner's "faster before git was integrated" cannot be tested: the stored
runs start at about the time of the libgit2 work.

Owner direction D4 (2026-12-04): tool classes are now thin wrappers (or being migrated, per the roadmap). Most
tools need only high-level input/output tests; deep tests belong at the engine or service layer, or in the Git
project. This changes the speed plan: thinning or moving tool tests may replace Step 12 workspace sharing (Q14).

Instrumentation profile artefacts (2026-12-04, checked against nightly and probe TRX): the long single-call rows are
not real. Tests the profile shows at 36-176 s take 0.00-0.15 s unprofiled (nearly all assert a thrown exception;
likely the exit is not recorded, inference). Rule: ignore rows whose max equals their total. Real-looking:
`Process.WaitForExit` 527 calls, 74 s, 107 ms minimum (test git setup).

I4 result (2026-12-04, explore-tier2, nothing built or run; per-test table in chat history, classes below).
C = covered below, M = movable down, T = tool-level, U = unsure; test-s are under parallel load.

| Family | Tests C/M/T/U | Test-s C/M/T/U |
|---|---|---|
| CreateFileDeleteFile (56) | 5/13/37/1 | 22/75/193/10 |
| SearchMode (40) | 7/16/17/0 | 32/58/50/0 |
| SemanticFindReplace (37) | 13/14/10/0 | 36/45/40/0 |

- Most of the 133 need no MSBuild load: `SetTestSolution` over a temp dir, or the fake. Exceptions: 7 `External*`
  watcher tests (48 test-s, they call no tool) and `CreateFileTool_ThenMemberAdd`. Not verified by a run.
- Write, delete, create and SemanticFindReplace tools are one-line forwarders (logic in `Services.Basic`);
  `Search` is not (dispatch, validation and error text in `WorkspaceReadNavigationTools.cs`).
- `replaceConstruction` has no engine-level test. Some C rows lose a pass-through assertion if deleted
  (for example `WriteFile_RenamedField_OmitsTypoHint`). Roadmap Phase 5.2b (move `*Service` tests) has no plan yet.

Owner decisions 2026-12-04:
- D5 (Q6, Q14): option B: remove the disk loads from the heavy fixtures, then move the "movable" tests down to engine
  or service tests. Step 12 workspace sharing is dropped.
- D6 (Q15): delete a covered test only where the lower test asserts everything it does.
- D7 (Q12): the success measure uses the run with 4 projects at once.
- D8: find the root cause of the degradation first; it should point to the fix. Owner view: splitting `Tests.Basic`
  and `Tests.Tools.Basic` (over 2700 tests each) into smaller projects would also help diagnosis (Q16, timing).

Stall evidence (existing probe TRX, commit `3b3b3b11`):

| Run | Tools.Basic tests over 30 s | Periods with no test completing (early) |
|---|---|---|
| BASE, one project at a time | 11 (tail only) | none |
| P1, all 14 at once, 40 NUnit workers | 61 | 21 s from t=26, 47 s from t=51 |
| P2, all 14 at once, 4 NUnit workers | 0 | none |
| P3, cap 4 | 12 | none |
| P4, cap 4, longest first | 56 | 40 s from t=24, 17 s from t=65 |

- The whole `Tools.Basic` testhost stops finishing tests; tests that take 0.1 s alone take 42 s. `Tests.Basic` and
  `Tests.Server` show neither slow tests nor gaps in any run. It needs outside load and many NUnit workers, and is
  intermittent (P3 against P4).
- Leading hypothesis: thread-pool starvation from blocking calls on pool threads (not verified). Others: a
  process-wide lock, GC, antivirus on `%TEMP%`.
- No thread-pool settings exist in any project; the machine has 40 logical processors. `dotnet-counters` and
  `dotnet-stack` are not installed.

All measurements, the stall evidence and the I4 test classification are kept in
[finding_test_suite_degradation_under_load](../findings/finding_test_suite_degradation_under_load.md) (read it when
resuming).

Resume state (2026-12-04): experiment done. Root cause: about 20 or more concurrent MSBuild loads in one testhost
exhaust the thread pool through the BuildHost pipe reads (finding, "RESULT"). Q17 settled (D9). History search done
and recorded in the finding. Next: Q16 (project split) and the other open questions. Skill: `plan-design`, phase 4.

- D9 (Q17, 2026-12-04): fix the stall by giving the test processes a higher thread-pool minimum (option A; no
  production change, no cap on concurrent loads).
  - Step 1 of the speed plan: set `<ThreadPoolMinThreads>200</ThreadPoolMinThreads>` for test projects only (one
    conditional property group in the root `Directory.Build.props`/`.targets`, or per test csproj).
  - Unverified: that the property reaches the testhost. The experiment used the environment variable, which also
    reached child processes.
  - Done when: a test in `Tools.Basic` asserts `ThreadPool.GetMinThreads` >= 200 and passes; a run with 4 projects
    at once shows no early period without completions in `Tools.Basic` (compare arms B1/B2: wall 311-324 s, 15-17
    tests >= 30 s).
  - Fallback if the property does not reach the testhost: `ThreadPool.SetMinThreads` in a `[SetUpFixture]`.
  - Done 2026-12-04 (owner: apply now): property reaches the testhost; two verification runs show no freeze
    (finding, "FIX APPLIED AND VERIFIED"). Fallback not needed. Committed `b46a9c7b`.

## Current design
- Speed plan: (1) reproduce and find the cause of the stall at HEAD; (2) fix it; (3) D5 and D6; project splits per
  Q16, along layer lines where possible (roadmap Phase 5.2b).
- Cleanup plan: free swaps, delegating fake members (D3), seed-before-load tails, Step 11 (shape open, Q5).
- Speed plan: judged on in-full versus alone inflation (D1); design waits for P1, P2, P4.

## Execution rules
Overlap:
- roslynsentinel-80 (ran the source plan) is no longer reachable.
- roslynsentinel-90 (2026-12-04): no uncommitted test, `TestSolutionBuilder` or Fakes edits. Its DRAFT
  `plan_scoped_static_options_for_parallel_tests.md` edits LoopLatch, McpServerStatusWireSize and
  ServerStatusSettings, a direct overlap with the Step 9b tail.
- roslynsentinel-21 (2026-12-04): holds no `.cs` file, `RunTestTests.cs` included. Its DRAFT
  `plan_concurrent_runtest_solution_scope.md` replaces one test there and may run test projects 4 at a time, so
  per-project wall times are not comparable across that change.
- `plan_in_memory_test_tier_for_battery.md` (IN PROGRESS) keeps watcher, drift, undo and path-case tests on disk.

## Steps
Not yet.

## Out of scope
- Tests whose subject is the real manager's behaviour (source plan, "Out of scope").
- `RunTestTests` restructuring (roslynsentinel-21's plan).
- Static-option `[NonParallelizable]` fixtures (roslynsentinel-90's Phase 2).

## Risks and open decisions
Owner decisions:
- Q18 whether a speed plan is still wanted after D9, and how large (asked in chat 2026-12-04; decides Q4, Q11).
- Q4 heavy fixtures not classified by I4 (CreateProjectOwnWrites, PathCaseLookup).
- Q13 move the process-spawning (git, build, test-run) fixtures out of `Tools.Basic` (coordinate with
  roslynsentinel-21 and roslynsentinel-5e).
- Q16 where the split of `Tests.Basic` and `Tests.Tools.Basic` lives and when.
- Q5 Step 11 shape (options in the I2/I3 result below). Q8 files shared with roslynsentinel-90's draft. Q9 `RunTestTests` seed-before-load
  edits. Q11 baseline and threshold numbers.
- Closed without a separate answer: Q6, Q7, Q10 (moot, D5 drops workspace sharing), Q12 (D7), Q14 (D5), Q15 (D6),
  Q17 (D9).
Investigations: I1 (done, refuted) container leak. I2, I3 done (below).

I2/I3 result (2026-12-04, explore-tier2 sonnet, HEAD b46a9c7b, traced from source, nothing run):
- 18 files, 70 sites confirmed. Only 2 write bare names into the working directory, 5 tests each:
  `Tools.Advanced/BatteryTwentyFourTests.cs` (helpers `:88,:94`; `Order.cs`, `Caller.cs`) and
  `Tools.Basic/MoveMemberToolCollateralRefusalTests.cs` (`:79`; `Refactor.cs`).
- Absolute document paths alone do not stop the writes: with no solution root, `ResolveFromWire` keeps the tool's
  input relative (`PersistentWorkspaceManager.cs:1700-1704`, `:3373`) and the write lands in the working directory.
  A fix needs a root (`SolutionPath` or solution `FilePath`) as well.
- Options for Step 11: (a) change the builder default (590 sites, insufficient alone); (b) opt in for the 2 writers
  using the existing 3-argument overload plus `SolutionPath` (about 7-8 assertion lines); (c) swap to the fake
  (cheap for Collateral; 3 BatteryTwentyFour tests need disk).
- I3: no factory hides a writer. DI-resolved managers in `Tests.Server` use absolute temp paths.
- Guard users: `MoveMemberToolMultiAgentRefusal` is already on the fake (guard vestigial; `[NonParallelizable]` is for
  a static option). After the 2 writers are fixed the guard calls look removable in all five fixtures.
  `BatteryEighteen` needs the real manager only for 2 health tests (D3 covers them).
Probes: P1 load vs. action time per heavy test, run alone (only if Q18 keeps a speed plan). P3 the 7 nightly
failures at HEAD. P2 (shared solution) and P4 (contention) are no longer needed (D5, D9).
Implementer defaults: no production logic copied into the fake (file stays on the real manager); delegation to real
classes only; a vacuous test gets a structured assert before it is swapped or stays; files whose subject is the real
manager stay (TestFactoryResolve, WorkspaceReload's 5 manager tests, StaleRead*, LoadSolutionPathSanitization);
the swap tool route (`ReplaceSnippet` batch + `UsingDirective`) was proven by the source run.
