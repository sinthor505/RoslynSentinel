# Plan: Run test projects concurrently in RunTest (scope=solution), rerun failures alone, keep the TRX files

**Status:** IN PROGRESS 2026-12-14: Steps 1-11 implemented and committed (291ed448a is a separate item; plan commits 101a5604d to ecded3dc5). Open: Step 12 (needs the owner's one-shot `.roslynsentinel/allow-full-run` approval for each of its three solution-wide unfiltered runs) and Step 13 (closes after `ACCEPT`). Approved 2026-12-14 (owner: re-ground, approve, run to the end). Q3, Q14, Q21/Q25 and Q28 are answered (see "Decisions (todo review 2026-12-07)"); probes P1-P4 done. Read "Re-grounding (2026-12-14)" first: it wins over Design, Specification and Steps where they differ.

## Re-grounding (2026-12-14, HEAD 13136169f)

- Engine files are in `RoslynSentinel.Engines.BuildTest` (not `Engines.Basic`): `TestRunEngine.cs` (`RunAsync` about `:143`,
  sequential loop about `:261`, `ProjectTestSummary` `:29`, `TestRunResult` `:61`, `RunOneProjectAsync` about `:612`, temp
  TRX path `:626`, TRX delete in the `finally`, `ParseTrx` about `:806`), `BuildEngine.cs` (`RunFullBuildAsync` about
  `:208-406`), `TestRunFileStore.cs`, `TestRunResultProjector.cs`, `TestRunOutcome.cs`. Internals are visible to
  Tests.Engines.Basic, Tests.Tools.Basic and Tests.Tools.Basic.BuildRunTest. Pure engine tests are in
  `RoslynSentinel.Tests.Engines.Basic`.
- **D4 and D26 are replaced.** The run folder is `TestRunFileStore`'s `.roslynsentinel/testruns/<runId>/` and the result
  field is `runFiles`. No `resultsDirectory`, no `TestRunResultsStore.cs`, no "newest 30" (retention is
  `RuntimeStateRetention.SweepTestRuns`, age and size).
- **TRX files are kept** (implementer call): `<project>.trx` is written straight into the run folder and not deleted,
  rerun TRX files into `rerun\`, and `TestRunFileStore` writes `summary.json` in the Step 5 shape, so
  `scripts/Get-TestRunTimings.ps1 -ResultsRoot <solution>\.roslynsentinel\testruns` reads the runs. When the run folder
  cannot be created, the TRX goes to `%TEMP%` and is deleted as today.
- **Step 1** shrinks to: `TestRerun.cs`, `TestProjectScheduler.cs`, `RerunPass`/`RerunState`, `TestCaseResult.TestId`
  (`[JsonIgnore]`; `ClassName`, `ProjectName` already exist), `TestRunResult` init properties `PassedOnRerun`,
  `RerunState`, `RerunNote`, `BuildErrors` (omitted from JSON when null), `MaxFailuresForRerun`, `bool sequential` on
  `RunAsync`. `ParseTrx` already sets `ClassName`; Step 3 adds `TestId`.
- **Step 5** shrinks to the scheduler plus `summary.json` and TRX paths in `TestRunFileStore`. The store is written from
  concurrent project runs after Step 9: its console-log list and `FailureCause` must be thread-safe.
- **Step 6 and 11 holds are released** (tree clean 2026-12-14).
- **Step 12** needs three solution-wide unfiltered runs, which a session may not start without the owner's one-shot
  `.roslynsentinel/allow-full-run` approval per run (`enforce-test-scope.ps1`, CLAUDE.md "Verification").
- Steps 7-13 line numbers in the old text are stale; locate by symbol.

**Superseded in part (2026-12-12):** [plan_build_runtest_result_dtos.md](closed/plan_build_runtest_result_dtos.md), implemented first
(its D5, D35). This plan's D4 run folder and D26 `resultsDirectory` field are replaced by
`.roslynsentinel/testruns/<runId>/` and `runFiles`, and its Step 7 uses the one-envelope-slot result shape. Whether TRX
files are also kept there is this plan's call. Re-ground its anchors before running it.

**Moved (2026-12-13):** the `Engines.Basic` build/test files this plan anchors on are now in `RoslynSentinel.Engines.BuildTest`
([plan_isolate_build_test_area_into_own_project.md](closed/plan_isolate_build_test_area_into_own_project.md)).

## Problem

`RunTest` with no project scope (the full or fast suite over the solution) takes about 25 minutes, and every
orchestrator batch that verifies with it pays that (owner screenshot 2026-12-03: batch D took 50 min against about
25 min of slices; the difference is RunTest).

Evidence:
- `TestRunEngine.RunAsync` runs the test projects one after another: `foreach (var (name, path) in targets)` around
  `RunOneProjectAsync` (`RoslynSentinel.Engines.Basic/TestRunEngine.cs:234-238`). Each `dotnet test <project>`
  also builds (no `--no-build`, `:567`).
- So every project's serial tail is paid in full and back to back. Nightly full run `6fb63306-20261203-060002-31556`
  (also sequential, 1247 s; `scripts\Get-TestRunTimings.ps1 -Run 6fb63306-20261203 -View Projects`): Tests.Git wall
  292 s, Tests.Tools.Basic 264 s (159 s at concurrency <= 1), Tests.Server 253 s (232 s at concurrency <= 1),
  Tests.Git.ProcessState 176 s (all serial), Tests.Harness 50 s (all serial); the other 8 projects about 110 s together.
  About 650 s of the run has at most one test running: the low-CPU tail the owner sees in Task Manager (one busy test
  thread is 2.5 % of this 40-logical-CPU box).
- `RunTest` deletes each project's TRX after parsing (`TestRunEngine.cs:710`), so the runs agents actually wait on
  leave no timing data and no record of a flake. Earlier timing work measured the worktree/nightly runner, not this
  path; that is why measured wins did not show up in RunTest.

Goal: scope=solution wall time close to the longest single project (estimate 5-8 min instead of about 25) with
unchanged result counts and failure reporting, and every RunTest run leaving its TRX files for
`Get-TestRunTimings.ps1`.

Non-goals: making individual serial fixtures parallel (follow-up, driven by the CPU measurement script
`scripts/Measure-TestRun.ps1`, separate plan); changing the nightly/worktree runner.

## Decision

- D1 (Q1, 2026-12-04): build once through a gate-free core extracted from `BuildEngine.RunFullBuildAsync`
  (parameters: incremental or not, timeout, artifacts path), called by the Build tool path and by RunTest under its
  already-held lease. Why: one build invocation and one error parser. Builds the loaded solution (the worktree's
  solution for a worktree run).
- D2 (Q2, 2026-12-04): runtime control is an optional RunTest tool parameter, not a startup setting; callers never
  need it. Shape: `sequential: bool = false`. (Its "cap stays internal" half is superseded: there is no cap, below.)
- D4 (Q4, 2026-12-04): one run folder per RunTest call, in the layout `Get-TestRunTimings.ps1` reads:
  `<scratch>\TestRuns\runtest\<commit8>-<yyyyMMdd>-<HHmmss>-<pid>\<project>.trx` plus `summary.json`; newest 30 runs
  kept.
- D26 (Q26, 2026-12-04): the RunTest result gains a `resultsDirectory` string field naming that folder.
- D27 (Q27, 2026-12-04): a failed build-once runs no tests and returns a new `TestRunOutcome.BuildFailed` with the
  build errors as structured entries from the shared build core's parser.
- Probes Q24 and Q25 approved by the owner 2026-12-04. Pinned commit 3b3b3b11 (worktree
  `<scratch>\plan_design_concurrent_runtest\wt`, branch `probe/concurrent-runtest`; script `Run-Probe.ps1` beside it).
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

  Floor: the longest project's serial chain (Server, Git.ProcessState: 250-370 s under load).
- Q3 (owner, 2026-12-04): ordering must not encode knowledge of one solution in the tool. Answered 2026-12-07: no
  ordering.

## Decisions (todo review 2026-12-07)

These answer Q3, Q14, Q21/Q25 and Q28.

- **Cap (Q21/Q25):** all projects run at once, with the default NUnit worker count. Supersedes the recorded recommendation of an
  internal cap of 4 projects.
- **Ordering (Q3):** none.
- **Acceptance (Q14):** concurrent wall time <= 50% of sequential, the same counts, and no extra failures after failed tests are
  rerun alone. Supersedes the recorded threshold of at most 1 extra failure per concurrent run.
- **Fallback (Q28):** `sequential` is a bool.
- **Auto-rerun:** failed tests are rerun alone, one project at a time; the rerun is skipped above about 20 failures. A test that
  passes on rerun counts as passed and is listed under `passedOnRerun`.
- **Rerun scope (owner, 2026-12-07):** the rerun also applies to `scope=project` and filtered runs, with no opt-out, and is
  skipped only above 20 failures.
- **Context:** all-at-once is the P1 configuration, which had 5 contention failures in its run (see "Decision"). The two git
  timeout flakes (`DocTrailerEngineTests`, `ServerBinaryStalenessGitTests`) are handled with this plan.
- **Todo review (2026-12-12):** re-ground the anchors (Steps 4 and 5 predate Phase 4.2), then mark the plan APPROVED and run
  it, after plan_build_runtest_result_dtos.
- 2026-12-18 (todo review): Q: how to finish Step 12 (three unfiltered runs)? Chose: run them on host 112 so this box stays free (Sync-RemoteHost.ps1 plus the ssh MCP server; the numbers are 112's and the allow-full-run approval route there is checked first), otherwise schedule at an idle time such as 07:00 on this box. Check: three runs recorded in Step 12.

## Design (rewritten 2026-12-07)

Replaces "Current design (2026-12-04, before the probes)" and "Probe-based recommendations". Superseded items from
those: the capped runner and the internal cap of 4 projects (Q16, Q25/Q21), the proposed "at most 1 extra failure per
concurrent run" threshold (Q14).

Built:
- `BuildEngine` gains a gate-free core; `RunFullBuildAsync` keeps its gate and calls it with today's values
  (text-neutral for the Build tool).
- `TestRunEngine.RunAsync` (scope=solution and scope=project, one path): build once under the held lease, then
  `dotnet test --no-build` per project, all projects at once (`sequential: true` = one at a time), each TRX written
  into the run folder and kept, results in project-name order.
- After the first pass, failed tests are rerun with a filter, one project at a time, same lease.
- A results store in Engines.Basic creates the run folder, writes `summary.json`, prunes to the newest 30.
- `TestRunResult` gains `resultsDirectory`, `passedOnRerun`, `rerunState`, `rerunNote`, `buildErrors`;
  `TestRunOutcome` gains `BuildFailed`; RunTest gains `sequential`.

Left out: fixture-level parallelism, the CPU measurement script, the nightly/worktree runners, a startup setting, a
way to turn the rerun off.

## Specification

### (a) Rerun filter and row matching

What the TRX holds (P1 result files; `ParseTrx`, `TestRunEngine.cs:733-775`, reads only `testName` today):
- `UnitTestResult/@testName` is the adapter's display name, NOT qualified: `Splice_LfFileWithoutBom_KeepsLfAndIsIdempotent`,
  `MapKind_ReturnsExpectedTargetKind("NotFound","block",null)`, `Basic / no args / claude-lean`,
  `RepoLocalSetting_core.safecrlf=true`. `testName` attributes reach 2,779 characters (XML-escaped).
- The class is only in `TestDefinitions/UnitTest[@id]/TestMethod/@className`, joined by `testId`. A parameterized
  fixture's arguments are part of it: `RoslynSentinel.Tests.ModelEval.ShippingKindStepVariantGoldenTests(UsingStatic)`.
- Several rows can share one `testId` (identical display names): 16 such ids in Tests.Server and 23 in Tests.

Rule: **over-select by method or class, then match rows exactly.** No test argument or display text is ever put into the
filter. Reason: no escaping, no length problem, and extra rows are harmless because only the original failures are
looked up.

Term for one failed row (`TestRerun.Term`):
1. `cls` = the row's class name; none -> no term.
2. `classBase` = `cls` cut at the first `(` or `<`. Any character other than letter, digit, `_`, `.`, `+` -> no term.
3. `name` = `testName`, with a leading `cls + "."` removed (xUnit display names are qualified).
4. `methodBase` = `name` cut at the first `(`.
5. If `cls` had no `(`/`<` and `methodBase` is non-empty letters, digits and `_` only:
   `FullyQualifiedName~{classBase}.{methodBase}`. Otherwise `FullyQualifiedName~{classBase}`.

Project filter (`TestRerun.ComposeFilter`): distinct terms joined with `|`; when the first run had an effective filter
(`TestSuiteFilter.Compose(filter, suite)` for NUnit projects, else `filter`), the result is `(effective)&(terms)`.
Reason: the rerun can never select outside what the first run was asked to run.

Escaping: VSTest filter syntax treats `\ ( ) & | = ! ~` as special inside a value (backslash escape), and commas in
generic names need `%2C` (Microsoft Learn, "Run selected unit tests"; not re-fetched while writing). The design does
not depend on this: term values contain only `[letters digits _ . +]`. How `dotnet test` forwards `,` `;` `"` `%`
through MSBuild is likewise never exercised.

Length: at most 20 terms (threshold below) of roughly 300 characters each, about 6 KB, against the Windows
CreateProcess limit of 32,767. No batching and no response file.

Matching (`TestRerun.Apply`): key = `testId` + `testName` (class name + `testName` when `testId` is missing). A key
passed on rerun when the rerun has at least one row for it, at least as many rows as the first run had for that key,
and every one of them is `Passed`. Anything else (failed, skipped, not executed, absent) leaves the first-run failure
in place. Reason: a doubtful match must never turn a failure green. A test whose name changes between runs (random or
temp-path arguments) therefore stays failed.

Alternatives that lost: exact `FullyQualifiedName=` per case (escaping, MSBuild forwarding unverified, 20 names of up
to 2.7 KB exceed the command-line limit); NUnit `Where` clause (NUnit only; the tool also runs xUnit, e.g. the
ContosoOrders sample); one `dotnet test` per failed test (up to 20 process starts).

Adapter behaviour that source cannot establish (NUnit3TestAdapter 6.4.0 has `ExplicitMode`, `UseNUnitFilter` and
`AssemblySelectLimit` settings; its package README documents none of them) is probed in Step 2.

### (b) Threshold

- `public const int MaxFailuresForRerun = 20;` on `TestRunEngine` (new).
- Compared with the run's total `FailedCount` after the first pass: rerun is skipped when
  `failedCount > MaxFailuresForRerun`. 20 failures are rerun; 21 are not. Reason: the owner's "above about 20".
- Skipped: counts, outcome and rows are the first run's; `passedOnRerun` is absent; `rerunState` = `OverLimit`;
  `rerunNote` = "Failed tests were not rerun: {n} tests failed, more than the limit of 20."; the same sentence is
  appended to `statusMessage`.

### (c) Result shape

`passedOnRerun` is `List<RerunPass>?` on `TestRunResult` (null when none; at most 20 entries):

```
NEW-DTO: RerunPass (Item, Engines.Basic.TestRun)
Evaluated: TestCaseResult - no project or class name, its TestName is the unqualified display name and it carries stack
  and output fields that are always empty here; GroupedCountSummary - counts per failure signature, no per-test identity
Wire impact: new tool output field(s)
```

`public record RerunPass(string ProjectName, string TestName, string? FirstRunMessage);` where `TestName` is qualified
(`TestRerun.QualifiedName`: `{class}.{testName}`, or `testName` when already qualified) and `FirstRunMessage` is the
first line of the first-run error (the projector cuts it to 150 characters).

Also new on `TestRunResult`: `string? ResultsDirectory`, `RerunState? RerunState` (new enum `Completed`, `OverLimit`,
`Incomplete`; null when nothing failed), `string? RerunNote`, `[property: ResultRecords] List<DiagnosticInfo>?
BuildErrors`. Reason for `RerunState`: tests and callers need a typed signal, not message text.
`TestCaseResult` is extended (not replaced) with `[JsonIgnore] ClassName` and `[JsonIgnore] TestId`: no wire change.

What a passed-on-rerun test changes:
- Its row becomes `Outcome = Passed` with error, stack and output null; the first-run message lives in `passedOnRerun`.
- `PassedCount` +1, `FailedCount` -1; `TotalCount` and `SkippedCount` unchanged. Per-project summaries the same.
- Project outcome is recomputed: `TestsFailed` while any failure remains; else `RunError` when the first run had a
  fixture TearDown failure entry (`ParseFixtureTearDownFailures`), with a detail saying so; else `Passed`.
  `ExitCode` becomes 0 only for `Passed`. The run outcome is `AggregateOutcome` over the recomputed projects.
- `FailureSummary`, `Results`, `OmittedResultCount`, `listSummary` and the detached `fullResults` are derived from
  the updated rows, so they need no special case. `FullTestMarkerStore.RecordRun` records the updated counts.
- `summary.json`: per project, counts and `failures[]` are the updated values (the run's verdict) and a
  `passedOnRerun: [{test, message}]` array keeps the flake record; top level gains `rerunState`.
  `<project>.trx` stays the first-run evidence.

`rerunState` = `Incomplete` (and `rerunNote` names each case) when a project with failures was not eligible, its rerun
did not complete, a failed test had no filter term, or a failed key had no rerun row.

### (d) `sequential: true`

The rerun behaves identically (same threshold, one project at a time). Reason: acceptance compares the two modes'
final counts, and nothing in `RunOneProjectAsync` depends on how the first pass was scheduled.

### (e) What is rerun, and interactions

| First-run result | Rerun | Reason |
| --- | --- | --- |
| Project `TestsFailed` | yes | named failed rows exist |
| Project `RunError` (no TRX, host crash, blame hang, exit != 0 with 0 failed) | no | the TRX is missing or partial; passing rows could not make the project complete |
| Project `TimedOut` | no | no rows (`TestRunEngine.cs:621-636`) |
| Build failure (`BuildFailed`) or build timeout (`TimedOut`) | no | no test ran |
| Fixture TearDown failure only | no | not a test row |

Other projects that are eligible are still rerun when one project errored or timed out; the run outcome stays
`RunError`/`TimedOut`. A crash must classify as `RunError` (blame prints the "test running when the crash occurred"
marker that `ParseHungTestName` reads, `:406`); Step 2 verifies it.

- `filter`, `suite`: ANDed into the rerun filter (a).
- `scope=project`: same path, same rule.
- `repoPath` (worktree): rerun uses the same mapped project paths and artifacts directory; the run folder's commit is
  the worktree HEAD; the folder stays under the loaded solution's scratch root (Q22).
- `timeoutSeconds`: the build gets it once, every project run and every rerun gets it separately (Q6).
- Cancellation: kills the running children (`ChildProcessCapture`) and rethrows; no result; the run folder has no
  `summary.json`, so `Get-TestRunTimings.ps1` ignores it and pruning removes it by age.
- `environment`: applied to the build, the first pass and the rerun (today it reaches build and test alike).
- Rerun TRX files go to `<run folder>\rerun\<project>.trx`. `Get-TestRunTimings.ps1` reads `<project>.trx` by name
  (`:187-189`) and `*.trx` in the run folder only, not recursively (`:197`), so reruns are kept and never double
  counted. No script change.

### (f) The two git timeout flakes

- `DocTrailerEngineTests.Scan_ClosesTrailerMakesClosureCandidate_PlanOnlyDoesNot` (marker at
  `Tests.Tools.Basic/DocTrailerEngineTests.cs:84`) and
  `ServerBinaryStalenessGitTests.EvaluateGit_InTheNormalEnvironment_IsServedByLibgit2NotTheCliFallback` (marker at
  `ServerBinaryStalenessGitTests.cs:154`): both say "failed once with a git timeout in a full Solution-flavor run
  (2026-12-04), passed alone".
- Records: `TODO.md` lines 61-62 (punchlist #12 moved the git timeouts to this entry); no `CLOSED.md` entry; the
  earlier fix is in `issues/closed/issue_process_spawn_test_flake.md`. P1 shows the same class failing under
  all-at-once load (`Scan_ClosedFolderDoc_IsInClosedAndNeverACandidate`, `GitTestRepo`'s 10 s EOF grace,
  `Tests.Support.Basic/GitTestRepo.cs:18, 254`). No TRX of the two original failures was found; the run
  `3760249e-20261204-001501-44820` under `c:\tmp\rs-testtrees\_results` is a passing filtered rerun of them.
- Verdict: **rerun alone covers them; no code step.** Both are ordinary failed rows in `[Category("OutOfProcess")]`
  fixtures (full suite only), so they are eligible and listed in `passedOnRerun` when the rerun passes. The
  process-wide counters the staleness test asserts are fresh in a rerun that selects only that method. Step 13
  turns the two `TODO: flaky` markers into plain comments. A failure that survives the rerun is a new finding.

## Execution rules

Run mode: Batched. 13 steps, several lanes, and a central engine change that needs supervision.

- **Held files (as of 2026-12-07):** another session holds the `ResultStatusTests` files,
  `RoslynSentinel.Tests.Harness/ToolSurfaceGolden/` and the `RoslynSentinel.Tests.Server` wire goldens. Step 6
  (`Tests.Basic/ResultStatusTests.cs`) and Step 11 (Harness goldens) wait for its release; confirm with the session
  or the owner before starting either. Steps 1-5 touch none of them. Steps 7-10 depend on Step 6.
- **Overlap:** `plan_result_envelope_status_rules.md` Step 11 was in flight at grounding time (untracked
  `Services.Basic/Navigation/ZeroHitEvidence.cs`); its source files do not intersect this plan's. The roadmap's
  Build/RunTest move (`plan_isolate_build_test_area_into_own_project.md`) must not start while this plan is open;
  check before Step 1 (Q19: this plan goes first).
- **Order:** Step 8 (rerun) lands before Step 9 (concurrency), so no commit runs projects concurrently without it.
- Implementers stop at `Build` 0 errors; the dispatcher runs the named tests (`suite: full` for OutOfProcess fixtures,
  ratchets included). This plan touches RunTest and Build, so a full run is required at the end.
- The running server does not change until commit and restart; check `lastLaunch.servedSha`.
- Tests assert typed fields (`Outcome`, `RerunState`, `ToolErrorCode`, counts), not message sentences.
- New file writes go through `FileIoHelper` (`BareFileWriteRatchetTests`).
- Commits carry `Plan: plan_concurrent_runtest_solution_scope`; the last carries `Closes:`.

Sizing (current tiers: depth D1 = 3 files, 15 edits, 1 acceptance, 35 tool calls):

| Step | Files | Edits | Call sites | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 skeleton | 5 | about 8 | 0 | 1 | implementer-senior |
| 2 adapter probe | 2 new | - | 0 | 1 | test-writer |
| 3 rerun logic + TRX | 2 | about 5 | 0 | 1 | implementer D1 (tests: test-writer) |
| 4 build core | 1 | about 3 | 0 (signature kept) | 1 | implementer D1 |
| 5 store + scheduler | 2 | about 5 | 0 | 1 | implementer D1 (tests: test-writer) |
| 6 BuildFailed | 3 | about 7 | 0 | 2 | implementer D1 |
| 7 build once + run folder | 5 | about 20 | 1 | 3 | implementer-senior |
| 8 auto-rerun | 1 | about 6 | 0 | 1 | implementer-senior (tests: test-writer) |
| 9 concurrency | 1 | about 3 | 0 | 1 | implementer D1 |
| 10 result text | 2 | about 5 | 0 | 2 | implementer D1 (tests: test-writer) |
| 11 `sequential` parameter | 3 + goldens | about 7 | 1 | 3 | implementer D1; goldens by dispatcher |
| 12 live acceptance | 0 | 0 | 0 | 0 | dispatcher, out-of-run |
| 13 close | 2 + docs | about 6 | 0 | 1 | main session |

Pairs: 2 with 4; 3 with 5; the Step 8 tests with Step 9. The lanes edit, the dispatcher builds once per pair.

## Steps

### Step 1 - Contract skeleton
- Files: `Engines.Basic/TestRunEngine.cs`; new `Engines.Basic/RerunPass.cs`, `TestRerun.cs`, `TestRunResultsStore.cs`,
  `TestProjectScheduler.cs`.
- Depends on: none
- Effect: text-neutral (new members with no behaviour; the new result fields are null).
- Change (one `WriteFile`/`CreateFile` per new file, then one `batchEdits` call on the engine):
  - `RerunPass.cs`: `public record RerunPass(string ProjectName, string TestName, string? FirstRunMessage);` and
    `public enum RerunState { Completed, OverLimit, Incomplete }` (NEW-DTO block in Specification (c)).
  - `TestRunEngine.cs`: init properties `[JsonIgnore] public string? ClassName` and `[JsonIgnore] public string? TestId`
    on `TestCaseResult`; trailing optional parameters on `TestRunResult` in this order: `ResultsDirectory`,
    `PassedOnRerun`, `RerunState`, `RerunNote`, `[property: ResultRecords] BuildErrors`;
    `public const int MaxFailuresForRerun = 20;`; `bool sequential = false` on `RunAsync` just before
    `cancellationToken` (3 callers, all pass `cancellationToken` by name).
  - `TestRerun.cs`, `public static class TestRerun`: `string? Term(TestCaseResult row)`;
    `string? ComposeFilter(IEnumerable<TestCaseResult> failedRows, string? effectiveFilter)`;
    `string QualifiedName(TestCaseResult row)`;
    `TestRunResult Apply(string projectName, TestRunResult first, IReadOnlyList<TestCaseResult> rerunRows,
    List<RerunPass> passedOnRerun, out int unmatchedFailures)`.
  - `TestProjectScheduler.cs`, `internal static class`: `Task<TResult[]> RunAllAsync<TItem, TResult>(IReadOnlyList<TItem>
    items, bool sequential, Func<TItem, CancellationToken, Task<TResult>> runOne, CancellationToken cancellationToken)`.
  - `TestRunResultsStore.cs`, `internal static class`: `const int RunsKept = 30`;
    `string CreateRunDirectory(string loadedSolutionDirectory, string? headCommit, DateTime utcNow)`;
    `Task WriteSummaryAsync(string runDirectory, string? headCommit, string effectiveFilter, TestSuite suite,
    bool parallel, int seconds, IReadOnlyDictionary<string, TestRunResult> projects,
    IReadOnlyList<RerunPass> passedOnRerun, RerunState? rerunState, CancellationToken cancellationToken)`;
    `void Prune(string runsRoot, string keepDirectory)`.
  - Bodies: `throw new NotImplementedException(); // TODO: implement (Step n)` (TestRerun: 3; the other two: 5).
- Done when: `Build` 0 errors. Dispatcher: `TestRunOutcomeTests`, `TestRunResultProjectorTests`.
- Defaults: signatures are fixed; a slice that needs one changed replies `RESCOPE:`.
- Effort: S

### Step 2 - Probe the adapter's filter behaviour (kept as a regression test)
- Files: new `Tests.Tools.Basic.BuildRunTestTests/GeneratedNUnitProject.cs` (DTO-EXEMPT test helper) and
  `RunTestRerunAdapterProbeTests.cs`.
- Depends on: none
- Effect: tests only.
- Change: follow `RunTestRejectedFilterEndToEndTests` (generated project under `%TEMP%`, restore from the NuGet cache,
  `[NonParallelizable]`, `[Category("OutOfProcess")]`), with `NUnit3TestAdapter` 6.4.0, NUnit 5.0.0, Test SDK 18.12.0.
  The project has failing tests of every shape: plain; `[TestCase("a,b",1)]`; a string argument holding
  `\ ( ) & | = ! ~ ; " %`; `TestName =` override; `SetName("{m}(LF)")`; `SetName("a.b=c")`; `SetName("x / y z")`; two
  cases with the same `TestName`; `TestCaseSource`; a `[TestFixture("x")][TestFixture("y")]` class; a nested class; a
  method with one normal and one `Explicit = true` case; an `[Explicit]` test in a failing class; a test that calls
  `Environment.FailFast` only when an environment variable is set. Run `dotnet test` through `ChildProcessCapture` with
  `TestRunEngine.BlameHangArguments`, read the TRX directly (`testId`, `testName`, `className`), and pass
  hand-written literal terms following Specification (a) (not `TestRerun`, which is still a stub).
- Outcome classes (one assertion each; record the observed class in this plan under the step):
  - `FILTER-OK`: every first-run failure is selected and executed by its term, alone and composed as
    `(TestCategory!=OutOfProcess)&(...)`. -> proceed.
  - `FILTER-MISS(shape)`: a shape is not selected. -> that shape uses the class term; if the class term also misses,
    it has no term (stays failed, `Incomplete`). Update Specification (a) before Step 3.
  - `EXPLICIT-SKIPPED`: explicit cases and tests are not executed by a term. -> proceed.
  - `EXPLICIT-RUN`: they are executed. -> `ComposeFilter` for NUnit projects always appends
    `&TestCategory!=RoslynSentinelNoSuchCategory` (the composition that `TestSuiteFilter.AllSkippedNote` records as
    leaving `[Explicit]` unselected); re-probe with it. If still executed: stop and ask the owner (a rerun could start
    a live-model test).
  - `ID-STABLE` / `ID-UNSTABLE`: `testId` + `testName` equal across runs. Unstable -> the key is class + `testName`.
  - `CRASH-IS-RUNERROR`: the crash run prints "The test running when the crash occurred:". Otherwise
    `CRASH-IS-TESTSFAILED` -> Step 8 also excludes a project whose output tails contain "test run was aborted"
    (record the text actually printed).
- Done when: `Build` 0 errors. Dispatcher: `RunTest(scope: project, scopeName:
  "RoslynSentinel.Tests.Tools.Basic.BuildRunTest", filter: "FullyQualifiedName~RunTestRerunAdapterProbeTests",
  suite: full)`.
- Defaults: the assertions state the ideal class; a limit class changes the assertion and this plan together.
- Effort: M

Observed 2026-12-14 (`RunTestRerunAdapterProbeTests`, adapter 6.4.0, 5 passed):
- `FILTER-OK`: every shape's term selected and executed its failures, alone and composed with
  `(TestCategory!=OutOfProcess)&(...)`, including the method term for a `TestName = "Duplicate"` override.
- `EXPLICIT-SKIPPED`: no `[Explicit]` test or case ran under any method or class term; no extra category clause needed.
- `ID-STABLE`: `testId`, `testName` and class name equal across runs.
- `CRASH-IS-RUNERROR`, not reliably: when the testhost had 5 s to report before `FailFast`, the marker named the
  crashing test (hung is set, so `RunError`). Without the delay the marker named the test BEFORE the crash and the TRX
  had no failed row, and a crash in the only test printed no marker ("All tests finished running"). Every crash run
  printed "The active test run was aborted" and "Test Run Aborted.".
- Changes for later steps: Specification (a) needs none. Step 8 should still not rerun a project whose full stdout or
  stderr contains "The active test run was aborted" (the marker is timing-dependent; check the full streams, because a
  long crash stack can push the line out of the 'tails'). Set that as a flag in `RunOneProjectAsync`.

### Step 3 - Rerun logic and TRX class names
- Files: `Engines.Basic/TestRerun.cs`, `TestRunEngine.cs` (`ParseTrx`).
- Depends on: 1, 2
- Effect: text-neutral.
- Change: implement `Term`, `ComposeFilter`, `QualifiedName`, `Apply` exactly as Specification (a) and (c), adjusted by
  the Step 2 classes. `ParseTrx` joins `UnitTestResult/@testId` to `TestDefinitions/UnitTest/@id` and sets
  `ClassName` (from `TestMethod/@className`) and `TestId`. Tests (test-writer, new `Tests.Basic/TestRerunTests.cs`):
  one `Term` case per shape in (a); `ComposeFilter` with and without effective filter, deduplication, no terms -> null;
  `Apply`: pass, fail again, skipped, missing row, duplicate keys with one failing, teardown entry -> `RunError`,
  counts and exit code; `ParseTrx` sets class and id.
- Done when: `Build` 0 errors. Dispatcher: `TestRerunTests`, `TestRunEngineTrxOutputTests`.
- Defaults: a doubtful match keeps the failure.
- Effort: M

### Step 4 - Gate-free build core
- Files: `Engines.Basic/BuildEngine.cs`.
- Depends on: none
- Effect: text-neutral.
- Change: move `RunFullBuildAsync`'s code from the argument list to the `BuildResult` construction into
  `internal static async Task<BuildResult> RunDotnetBuildAsync(string buildTargetPath, string workingDirectory,
  List<string> builtProjectNames, BuildVerifyLevel usedLevel, bool incremental, string? artifactsSolutionDirectory,
  IReadOnlyList<string> extraArguments, IReadOnlyDictionary<string, string?>? extraEnvironment, TimeSpan timeout,
  DateTime startUtc, CancellationToken cancellationToken)`. It takes no gate. `--no-incremental` only when
  `incremental` is false; `ApplyArtifactsPath` only when the directory is non-null; MSBuild pins removed, then
  `extraEnvironment` applied; the timeout message prints `{timeout.TotalMinutes:0.##} minutes`. `RunFullBuildAsync`
  keeps its checks, probe and gate and calls it with `incremental: false`, 5 minutes, no extras.
- Done when: `Build` 0 errors. Dispatcher: `BuildEngineTests`, `BuildCascadeFixtureTests` (`suite: full`).
- Defaults: no message or argument change for the Build tool.
- Effort: S

### Step 5 - Results store and scheduler
- Files: `Engines.Basic/TestRunResultsStore.cs`, `TestProjectScheduler.cs`.
- Depends on: 1
- Effect: text-neutral.
- Change:
  - `CreateRunDirectory`: `<ScratchRoot.TestRunsRoot(loadedSolutionDirectory)>\runtest\<commit8>-<yyyyMMdd>-<HHmmss>-<pid>`
    (`00000000` when the commit is unknown; append `-2`, `-3` if it exists). If resolving or creating fails, use the
    same layout under `%TEMP%\RoslynSentinel-ScratchDir`.
  - `WriteSummaryAsync`: a `JsonObject` with `commit`, `filter`, `suite`, `parallel`, `seconds`, `rerunState`,
    `projects[]` of `project`, `total`, `passed`, `failed`, `skipped`, `failures[]` (`test` = `testName`, `message` =
    first line), `passedOnRerun[]`, `note` (the project's `Detail`), `exitCode`. `filter` is the effective filter or
    `""`, as the script runners write it, so `Test-FullRun` and `Get-RunSuite` classify correctly. Written with
    `FileIoHelper.WriteAllTextAsync`. An IO failure is swallowed.
  - `Prune`: keep the `RunsKept` newest directories by creation time, never delete `keepDirectory`, ignore delete
    failures.
  - `RunAllAsync`: `sequential` awaits one at a time; otherwise starts all and `Task.WhenAll`; results in input order;
    cancellation propagates.
  - Tests (test-writer, new `Tests.Basic/TestRunResultsStoreTests.cs`): folder name and suffix; summary property names;
    prune keeps 30 and the current one; scheduler: all in flight at once (completion sources), one at a time when
    sequential, input order, cancellation. A test that sets `ROSLYNSENTINEL_SCRATCH_ROOT` is `[NonParallelizable]`.
- Done when: `Build` 0 errors. Dispatcher: `TestRunResultsStoreTests`.
- Defaults: bookkeeping never fails a test run.
- Effort: S

### Step 6 - `TestRunOutcome.BuildFailed` (waits for the ResultStatusTests release)
- Files: `Engines.Basic/TestRunOutcome.cs`, `TestRunEngine.cs`, `Tests.Basic/ResultStatusTests.cs`.
- Depends on: 1
- Effect: text-neutral (nothing produces the value yet).
- Change: add the value last and rewrite the enum's "No BuildFailed value" comment (`TestRunOutcome.cs:3-5`).
  `TestRunResult.RanToCompletion` excludes it; `TestRunResult.Code` and `ProjectTestSummary.Code` map it to
  `ToolErrorCode.BuildFailed`. In `ResultStatusTests` add it to
  `TestRunOutcome_AllValues_AreCoveredByTheStatusRows` (about `:913`) and a `TestCase` row
  (`true, ToolErrorCode.BuildFailed, ResultStatus.Failed, false`) on the result and project-summary tests.
- Done when: `Build` 0 errors. Dispatcher: `ResultStatusTests`, `TestRunOutcomeTests`.
- Defaults: check `ResultStatusTests` line numbers again; the file is held and may have moved.
- Effort: S

### Step 7 - Build once, keep the TRX files (still sequential)
- Files: `Engines.Basic/TestRunEngine.cs`, `Services.Basic/BuildTest/WorkspaceBuildTestService.cs`,
  `Tests.Tools.Basic.BuildRunTestTests/RunTestTests.cs`, `RunTestMsBuildPinStripTests.cs`, new `ScratchRootSetUp.cs`
  in the same test project.
- Depends on: 4, 5, 6
- Effect: behaviour-changing: one build then `--no-build`; build failures report `BuildFailed` with `buildErrors`; the
  result carries `resultsDirectory`; TRX files are kept.
- Change:
  - Targets: drop duplicate project paths (a multi-targeted project would write one TRX twice).
  - Under the lease, call `BuildEngine.RunDotnetBuildAsync`: target = the solution (scope=solution) or the project
    (scope=project), each target project in turn when a worktree has no solution file; `incremental: true`; artifacts
    directory = `artifactsSolutionDirectory`; arguments `-nodeReuse:false --disable-build-servers`; environment
    `MSBUILDDISABLENODEREUSE=1` then the caller's `environment`; timeout `timeoutSeconds`.
  - `ToolTimedOutException` from it -> a `TimedOut` result with that message, no tests.
  - Build failed -> `BuildFailed`: zero counts, build tails, `BuildErrors` = its errors, no run folder, `Detail` = "The
    build failed with {n} error(s); no test ran." plus the file-lock text (`DetectFileLock`) or, for a silent exit,
    the SDK-handshake sentences of `NoTrxDetail` (move them to a shared private string).
  - Run folder after a successful build (`RepoWorktrees.ReadHeadCommit(repoRoot ?? solution directory)`).
    `RunOneProjectAsync` takes the TRX path and the effective filter, adds `--no-build` and
    `MSBUILDDISABLENODEREUSE=1`; delete the `finally` that removes the TRX.
  - After aggregation: `WriteSummaryAsync`, `Prune`, set `ResultsDirectory`.
  - Service: a `BuildFailed` result returns `IsError`, `ErrorData` code `ToolErrorCode.BuildFailed` with `Detail`,
    `SuccessData` = the projected result, before the generic incomplete branch.
  - Tests: replace `RunTest_TrxTempFile_DeletedAfterCallAsync` (`RunTestTests.cs:441-460`) with a test that
    `ResultsDirectory` holds `ContosoOrders.Tests.trx` and `summary.json`;
    `RunTest_ProjectFailsToBuild_StatusMessageNamesProjectAndCauseAsync` asserts `BuildFailed`, code `BuildFailed`,
    non-empty `BuildErrors`, no test rows; `RunAsync_WithTheSameBreakingPinsInTheCallerEnvironment_...` asserts
    `BuildFailed` (reply `RESCOPE:` if the build survives those values). `ScratchRootSetUp`: a global-namespace
    `[SetUpFixture]` pointing `ROSLYNSENTINEL_SCRATCH_ROOT` at a temp folder, so fixture runs never prune real ones.
- Done when: `Build` 0 errors. Dispatcher: `RunTest(scope: project, scopeName:
  "RoslynSentinel.Tests.Tools.Basic.BuildRunTest", suite: full)`.
- Defaults: any other existing test that changes outcome is a `RESCOPE:`.
- Effort: M

### Step 8 - Rerun failed tests
- Files: `Engines.Basic/TestRunEngine.cs`.
- Depends on: 3, 7
- Effect: behaviour-changing: flaky failures become passes listed in `passedOnRerun`.
- Change: after the first pass, still under the lease, implement Specification (b), (c), (e): over the limit ->
  `OverLimit`; otherwise, per project in name order with `FailedCount > 0`: not `TestsFailed` -> note; compose the
  filter (note when null); run it with TRX `<run folder>\rerun\<project>.trx`; not `RanToCompletion` -> note;
  else `TestRerun.Apply`, noting `unmatchedFailures > 0`. Aggregate counts, summary, rows and project summaries from
  the updated per-project results; pass the passes and state to `WriteSummaryAsync`.
  Tests (test-writer, new `RunTestRerunEndToEndTests.cs` using `GeneratedNUnitProject`): a fail-once test (marker file
  path passed in `environment`) plus an always-failing one -> counts, `PassedOnRerun` names only the first,
  `RerunState` `Completed`, `rerun\*.trx` and `summary.json` content; 21 failing cases -> `OverLimit`, no `rerun`
  folder; 20 -> rerun; all flaky -> outcome `Passed`, `ExitCode` 0; a failing `TestCase` with arguments and a
  parameterized fixture are matched.
- Done when: `Build` 0 errors. Dispatcher: `RunTestRerunEndToEndTests`, `RunTestTests` (`suite: full`).
- Defaults: any exception in the rerun phase other than cancellation leaves the first-run result and sets `Incomplete`.
- Effort: M

### Step 9 - Run the projects at once
- Files: `Engines.Basic/TestRunEngine.cs`.
- Depends on: 8
- Effect: behaviour-changing: scope=solution runs all test projects concurrently.
- Change: replace the sequential loop with `TestProjectScheduler.RunAllAsync(targets, sequential, ...)`. Around each
  project run, an exception other than `OperationCanceledException` becomes that project's `RunError` with
  `Detail` = type name plus `WorkspaceReloadCause.Sanitize(message)` (Q7; today `Win32Exception` and a malformed TRX
  escape). `summary.json` `parallel` = `!sequential && targets.Count > 1`. The rerun stays one project at a time.
  Update the `RunAsync` doc comment.
- Done when: `Build` 0 errors. Dispatcher: the BuildRunTest project, `suite: full`.
- Defaults: no cap, no ordering, no NUnit worker setting.
- Effort: S

### Step 10 - Say it in the result text
- Files: `Services.Basic/BuildTest/WorkspaceBuildTestService.cs`, `Engines.Basic/TestRunResultProjector.cs`.
- Depends on: 8
- Effect: behaviour-changing: status text, the re-run hint and `listSummary` grouping.
- Change: `SummarizeTestRun` appends "{n} test(s) failed in the first run and passed when rerun alone (counted as
  passed; see passedOnRerun)." and `RerunNote` when present. The projector cuts `FirstRunMessage` to 150 characters.
  Two adjacent defects the class name now fixes: the re-run hint builds `FullyQualifiedName~{testName}` (`:202`),
  which is an invalid filter for any name with arguments - use `TestRerun.Term(row)`, falling back to the name cut at
  `(`; `TestClassOf` (`:249-261`) assumes qualified names and groups NUnit rows by test name - return `ClassName`
  when set. Tests (test-writer): `RunTestTests` summary cases and `TestRunResultProjectorTests`.
- Done when: `Build` 0 errors. Dispatcher: `RunTestTests`, `TestRunResultProjectorTests`.
- Defaults: no other wording changes.
- Effort: S

### Step 11 - `sequential` parameter and description (waits for the Harness golden release)
- Files: `Tools.Basic/WorkspaceTools.cs:255-273`, `Common/ToolParams.cs:17-18`,
  `Services.Basic/BuildTest/WorkspaceBuildTestService.cs:512`; goldens below.
- Depends on: 9, 10
- Effect: behaviour-changing: schema and description.
- Change: `[Description("true = run the test projects one at a time. Default false: all at once.")] bool sequential =
  false` after `repoPath`, passed through the service to `RunAsync`. Exact texts:
  - `scope`: "solution (default) runs every test project, all at once; project runs only the project named in
    scopeName; file is not supported."
  - `filter`: "Passed to `dotnet test --filter`. With scope=solution it still builds the whole solution; prefer
    scope=project with scopeName."
  - `timeoutSeconds`: "Seconds for the build and for each test project (default 600); one over it is terminated and
    the result is marked incomplete."
  - `RunTestDescription`: keep every existing sentence; append "Failed tests are rerun alone (skipped above 20
    failures); those that pass count as passed and are listed in passedOnRerun. resultsDirectory holds the TRX files."
- Generated and pinned files:
  - `Tests.Harness/ToolSurfaceGolden/` (held): `_catalog.json` and `basic-claude-lean`, `basic-mode-Refactor+Workspace`,
    `basic-mode-all`, `claude-lean+subagenteval`, `claude-lean-exclude-AdminTools`, `include-WorkspaceTools`,
    `mode-Claude`, `mode-Workspace`, `mode-Workspace-hide-Git-ReadFile`, `mode-Workspace-include-DeclarationTools`,
    `mode-all-advanced`, `mode-claude-lean`, `planstep-default-include`, `subagent-child`, `transcript-replay` (`.txt`).
  - `Tests.ModelEval/ToolSurfaceGolden/`: `_catalog.json` and all 13 `eval-*.txt`. The eval tool surface changes, so
    record it in any open A/B baseline.
  - Regenerate both with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` in `environment` on `ToolSurfaceParityTests`
    and `EvalToolSurfaceParityTests` (update mode fails by design, also on rerun), review the diff (only RunTest lines
    change), run again without it.
  - Schema budget (`ClaudeLeanSchemaBudgetTests`): 49,963 of 51,000 on 2026-12-07 (headroom 1,037, report under
    `.roslynsentinel/schema-sizes/`); this step adds about 290 characters; RunTest goes from 2,965 to about 3,255 of
    the 5,000 per-tool limit. No budget raise expected.
  - `docs/generated/architecture_tools.md`: unchanged, because its row holds only the first description sentence.
    `docs/generated/toolsets/*.txt` (names only) and `configuration.md` (no new setting): unchanged.
  - `Tests.Server` wire goldens: none mentions RunTest; unchanged.
  - Old text quoted in `Tests.ModelEval/ResumeTranscripts/` and `Tests.ErrorVariants/TestData/` is recorded history:
    leave it.
- Done when: `Build` 0 errors. Dispatcher: `ToolSurfaceParityTests`, `EvalToolSurfaceParityTests`,
  `ClaudeLeanSchemaBudgetTests`, `ArchitectureDocFreshnessTests`.
- Defaults: if a budget test fails, raise to the measured value and say so in the commit.
- Effort: S

### Step 12 - Live acceptance (out-of-run: needs an idle box)
- Files: none (record the numbers in this plan).
- Depends on: 11
- Effect: none.
- Change: commit, restart the server, check `servedSha`; confirm with `ListAgents` that no other session is building.
  At one commit: `RunTest(suite: full)` twice and `RunTest(suite: full, sequential: true)` once. Compare the result
  duration (build included), per-project total and passed counts, final failed names and `passedOnRerun`. Then
  `pwsh -NoProfile -File scripts\Get-TestRunTimings.ps1 -ResultsRoot <parent of resultsDirectory> -Last 3 -View Projects`
  and check its totals equal the results' (no double counting).
- Outcome classes:
  - `ACCEPT`: both concurrent runs <= 50% of the sequential duration, same per-project totals and passed counts, no
    final failure the sequential run lacks.
  - `SLOW`: over 50%. Record per-project timings; owner decides.
  - `COUNT-DRIFT`: totals differ. Find the cause before closing.
  - `EXTRA-FAILURE`: a failure survives the rerun. Read `rerun\<project>.trx`: failed again = contention or a real
    defect (finding); passed there but still listed = matching defect (fix Step 3).
  - `TIMEOUT`: a project hit `timeoutSeconds` under load. Record it and ask the owner about the default.
  - `OVER-LIMIT`: more than 20 first-run failures. Fix them and repeat.
- Done when: the class is recorded here with the three run folder names.
- Defaults: raw numbers over averages.
- Progress 2026-12-14 (smoke only, not the acceptance): server restarted on ecded3dc5; `RunTest(scope: solution,
  filter: TestCategory=Ratchet, suite: full)` ran all 20 test projects at once: 228 tests, 226 passed, 2 skipped, 0
  failed, 132 s including the build (second run with the build cached: 47 s). The run folder holds one `<project>.trx` per
  project, `summary.json` and `results.json`; `scripts/Get-TestRunTimings.ps1 -ResultsRoot <solution>\.roslynsentinel\testruns -Last 1
  -View Projects` reads it. The `sequential` parameter was not exercised live (the client's tool schema predates the
  restart; engine path covered by `TestProjectSchedulerTests`). Still to do: the three unfiltered full runs at one commit
  (owner approves each with `.roslynsentinel/allow-full-run`, idle box), then the class and run folder names here.
- Effort: M

### Step 13 - Close
- Files: `Tests.Tools.Basic/DocTrailerEngineTests.cs:84`, `ServerBinaryStalenessGitTests.cs:154`;
  `docs/generated/todo_markers.md` (`scripts/Get-TodoMarkers.ps1`); `TODO.md`, `CLOSED.md`; this plan.
- Depends on: 12 = `ACCEPT`
- Effect: comments and docs.
- Change: turn the two `// TODO: flaky:` lines into plain comments ("fails under full-suite load; RunTest reruns it
  alone"). `Search(mode: text, query: "NotImplementedException")` over the plan's files finds none. Move the TODO
  entry "Concurrent RunTest solution scope" to `CLOSED.md`; check whether the acceptance runs also satisfy the
  "Flaky and load-sensitive tests" entry (three full runs with 0 failures). Move this plan to `plans/closed/`.
- Done when: `Build` 0 errors; a full `RunTest` has 0 failures; warnings compared with `docs/known-build-warnings.*.txt`.
- Defaults: no code changes beyond the two comments.
- Effort: S

## Tests

What must be covered for the change to count as verified (reviewer checks each row exists):

| Test (class) | Path covered | Pass |
| --- | --- | --- |
| `RunTestRerunAdapterProbeTests` (2) | real adapter: every name shape, explicit, test id, crash | classes recorded |
| `TestRerunTests` (3) | term, filter, matching, merged counts and outcome; TRX class join | all pass |
| `TestRunResultsStoreTests` (5) | folder, summary shape, prune; concurrent, sequential, cancel | all pass |
| `ResultStatusTests` (6) | `BuildFailed` status mapping | all pass |
| `RunTestTests`, `RunTestMsBuildPinStripTests` (7) | real engine: build once, `--no-build`, kept TRX, build failure | all pass |
| `RunTestRerunEndToEndTests` (8) | real engine rerun: pass, fail again, 20/21 limit, parameterized | all pass |
| `RunTestTests`, `TestRunResultProjectorTests` (10) | text, hint, truncation | all pass |
| Step 12 | several real test projects at once (no unit fixture has more than one) | `ACCEPT` |

## Out of scope

- Converting `[NonParallelizable]` fixtures (about 270 attributes across the test projects) to parallel.
- `scripts/Measure-TestRun.ps1` (CPU sampling joined with the TRX timeline): separate follow-up.
- The nightly and worktree runners (`scripts/Invoke-NightlyFullRun.ps1`, `scripts/Invoke-WorktreeTests.ps1`).
- Showing `passedOnRerun` in `Get-TestRunTimings.ps1` views.

## Risks and open decisions

No open question blocks the steps. Choices made while writing them, for the owner to overrule:
- "Rerun alone" is by method (by class for parameterized fixtures and unusual names), not by single case, so a few
  passing siblings run too. Recommendation: keep.
- The rerun also applies to scope=project and filtered runs, with no opt-out. A red focused run pays for a second
  pass. Recommendation: keep one rule; add an opt-out only if it bites.
- `summary.json` stores post-rerun counts, with the flakes in `passedOnRerun`. Recommendation: keep.
- Added beyond the decisions: `rerunState`, `rerunNote`, and the two hint/grouping fixes in Step 10.

Risks:
- A rerun can hide a real intermittent product bug; `passedOnRerun` and `summary.json` are the only trace.
- A test that repairs its own expected data on first failure would pass on rerun. `ToolSurfaceGolden` does not
  (checked); other golden or baseline tests were not audited.
- P1 predates the BuildRunTest project split (15 test projects now) and its longest project took 395 s against the
  600 s default timeout. Step 12 has a `TIMEOUT` class for it.
- D4's "newest 30" counts focused runs too, so frequent small runs push full runs out of history.
- Building the whole solution once means a non-test project that fails to build now blocks every test (D27); today
  unaffected test projects would still run. A test project excluded from the solution's build would report no TRX.
- Rebase on plan_build_runtest_facts_extraction: `BuildEngine` and `TestRunEngine` lost the two `isCallable` parameters, `TestRunResult` gained `Facts`, and the gate-busy re-wraps now pass `GateBusyDetail`; the signatures to rebase against are in commits 239633fb and 875d747c.

## Grounding refresh (2026-12-07, HEAD caea330b)

Verified against source for the steps; where this differs from the 2026-12-04 grounding below, this wins.
- `TestRunEngine.cs` (786 lines): `TestCaseResult` `:10`, `TestRunResult` `:51` (positional, ends `Suite`,
  `FullSuiteStale`, `WorktreeCommit`; implements `IOperationResult` with `Status`, `Code`, `Message`), `RunAsync`
  `:121`, gate `:224`, loop `:234-238`, `ClassifyOutcome` `:329`, `RunOneProjectAsync` `:549`, TRX temp path `:560`,
  args `:567`, TRX delete `:710`, `ParseTrx` `:733`.
- `ChildProcessCapture` now drains on dedicated `LongRunning` threads (e4c6083a); API unchanged.
- Envelope plan steps 1-10 and 12 are committed: results derive `Status`/`Code`; `ToolErrorCode.TestRunFailed`,
  `TestRunIncomplete`, `BuildFailed` exist.
- RunTest tests moved to the project `RoslynSentinel.Tests.Tools.Basic.BuildRunTest` (folder `...BuildRunTestTests`);
  the pure engine tests' folder `Tests.Basic` builds as `RoslynSentinel.Tests.Engines.Basic`, which
  `Engines.Basic/AssemblyInfo.cs:3` grants internals. BuildRunTest has no internals access.
- Service `RunTest` `WorkspaceBuildTestService.cs:512`, `SummarizeTestRun` `:175`, `IncompleteRunMessage` `:504`;
  tool `WorkspaceTools.cs:255-273`; `RunFullBuildAsync` `BuildEngine.cs:239` (gate `:333`, `--no-incremental` `:366`,
  5-minute timeout `:385`).
- git history: only the latest 60 commits were read; the commit that added the two flaky markers was not traced.

## Grounding (phase 2, 2026-12-04, HEAD 8be9d42e)

- Sequential loop (gate lease held for the whole run), no `--no-build`, TRX deleted in a `finally`. Engines.Basic.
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
- `BuildEngine.RunFullBuildAsync` takes the gate itself (not re-entrant), forces `--no-incremental` and a hardcoded
  5-minute timeout; it cannot be called under RunTest's lease as is.
- `ApplyArtifactsPath` (`BuildIsolation.cs`) gives one artifacts dir per server instance; per-project output
  subfolders under it.
- Order-dependent result fields: targets `OrderBy(Name)`, `projectSummaries`, stdout/stderr tail join, failure-group
  tie order and `ExampleRef`, `Take(maxDetails)`.
- `RunOneProjectAsync` claims never to throw but lets cancellation, `Win32Exception` and a malformed TRX escape.
- No in-process seam: `ChildProcessCapture` static, `RunOneProjectAsync` private static, no process-runner interface.
  Every RunTest scope=solution test uses ContosoOrders with exactly one test project.
- `Get-TestRunTimings.ps1` lists only run dirs that contain `summary.json` (`:81-91`).
- `timeoutSeconds` (default 600) is per project and today covers build + test.
- `BuildResult` (`Common/BuildModel/BuildResult.cs`) carries `Errors`/`Warnings` as `List<DiagnosticInfo>`
  (`Common/BuildModel/DiagnosticReport.cs:55`): reused for D27's structured build errors.
- HEAD for the run folder name: `RepoWorktrees.ReadHeadCommit` (`Git/RepoWorktrees.cs:134`, never throws).

## Question inventory (history; all answered)

- Q1 build-once route: D1. Q2, Q15, Q28 fallback: D2, `sequential` bool. Q3 ordering: none. Q4 retention: D4.
- Q14 acceptance, Q21 worker cap, Q25 cap: "Decisions (todo review 2026-12-07)".
- Q5 results re-sorted by project name: kept (the scheduler returns input order).
- Q6 build gets `timeoutSeconds` as its own timeout. Q7 per-project exception becomes `RunError`. Q8 no cross-project
  lock needed. Q9 superseded: scope=project shares the build-once path. Q10 fast and full share the path. Q11 lease
  held for build and all runs. Q12 worktree runs use the same path. Q13 `-nodeReuse:false --disable-build-servers`
  and `MSBUILDDISABLENODEREUSE=1`.
- Q16 superseded: no capped runner; `TestProjectScheduler` is all-or-one. Q17 the temp-TRX test is replaced (Step 7).
  Q18 description text (Step 11). Q19 proceed before the build-test isolation plan. Q20 Tests.ModelEval stays selected
  (live fixtures are `[Explicit]` or `Assert.Ignore`). Q22 run folder under
  `ScratchRoot.Resolve(<loaded solution directory>)`. Q23 no build member in `TestRunOutcome` today: D27. Q24 probe
  P1. Q26, Q27: D26, D27.
