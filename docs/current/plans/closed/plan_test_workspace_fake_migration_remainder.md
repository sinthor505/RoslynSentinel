# Plan: Continue the move from PersistentWorkspaceManager to FakeWorkspaceManager in tests

**Status:** IMPLEMENTED 2026-12-05. fe826083..cb31b2fb; 0 failures in two full runs of the 10 projects; one test deferred (a second resolved afterwards).

## Problem
Remainder of [plan_test_workspace_fake_migration](plan_test_workspace_fake_migration.md) (source doc). At HEAD
`b46a9c7b`, 135 test files still construct the real manager (317 text matches). Many only need a solution in memory.

Goal: move those to `FakeWorkspaceManager` (`RoslynSentinel.Tests/Fakes/`) and stop the two test files that write into
the process working directory. Success (D15): the same behaviour is still asserted, 0 failures over two runs; timings
reported, no threshold. A vacuous pass is a failure; keeping a test on the real manager is a valid result.

## Decision
Measurements and the stall investigation:
[finding_test_suite_degradation_under_load](../../findings/closed/finding_test_suite_degradation_under_load.md).
- 2026-12-04 Owner: design the whole remainder (implement-plan gate override refused; design first).
- D1: judge speed work on full-suite runs against isolated runs (superseded for this plan by D15).
- D2: separate cleanup and speed plans (D10 leaves only this one).
- D3: fake members delegate to the real classes; attribution and cancellation behaviour in the fake are not built.
- D4 (owner direction): most tools need only high-level tests; deep tests belong at engine or service layer.
- D5, D6, D7: remove disk loads from heavy fixtures, move tests down, measure with 4 projects at once. Not built here
  (D10); keep as an idea doc.
- D8: find the degradation's root cause first (done).
- D9: test processes get a higher thread-pool minimum. Done, `b46a9c7b`.
- D10: no speed plan; only continue the swaps. Project splits and fixture moves go to the layering roadmap.
- D11: a mixed file with 5 or more swappable tests gets a second manager in the same file; no tests move.
- D12: swap both working-directory writers; delete the test that only checks the leak guard; strengthen vacuous
  asserts; a test a run shows needs disk stays real.
- D13: swap the three shared Server status files here.
- D14: `RunTestTests` is left out.
- D15: success as in Problem.
- D16: no production logic copied into the fake; its rate limiter refuses only when a test turns it on; the attribution
  tests use a test-side provider (no change to the fake); vacuous asserts strengthened before the swap; a file that
  fails after the swap goes back and is listed; non-swap leftovers of the source plan are dropped.
- D17: move path-sanitization tests 1-4 into `SolutionPathResolverTests` (exception to D11's "no tests move").
- 2026-12-05 design review (plan-design phase 5, checklist 1-7 pass, no exceptions):
  - `UnrecoverableBreakerTests` has only 3 swappable tests, under D11's 5: left on the real manager. So the fake's
    local unrecoverable breaker is not replaced.
  - A shared `ReadCommittedTextAsync` extension and one ledger-provider stub live in `Fakes/` (one definition each).
  - Tests that assert a disk write failing (read-only file), operation-blob contents or disk bytes stay real.
  - `BugFixTests` health test stays real (it asserts behaviour with MSBuild registered).
  - Simplest alternative: whole files only, no new fake members (36 files fall to 14). Rejected by D3 and D11.
- Closed by an earlier decision: Q4, Q6, Q7, Q10, Q12-Q18.
- Readiness (plan-design): independent review clean at `e56ea4e6` (2026-12-05).
- 2026-12-05 Owner: approved.

## Current design
- Built: fake members (breakers, search outcome, health, solution folder items, opt-in rate limit, relative
  load-path miss), two test helpers, 36 whole-file swaps, 7 mixed files, D17, guard removal.
- Left out: disk-load rewrites, 72 files whose subject is the real manager, drift simulation, absolute load-path miss,
  `RetryFailedChangesAsync`, cancellation, `RunTestTests`.

## Execution rules
- Run mode: Batched (21 implementer slices over 10 projects).
- Anchors are line numbers at HEAD `fa6e43fa`; `Search` the file before editing.
- Folder and project names differ: `Tests.Basic` = `RoslynSentinel.Tests.Engines.Basic`; `Tests.Advanced` =
  `RoslynSentinel.Tests.Engines.Advanced`; `Tests.Tools.Basic.BuildRunTestTests` =
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest`. All other projects are `RoslynSentinel.<folder>`.
- **Verification.** "Done when" is the implementer's check. "Verify" is the dispatcher's: after the build,
  `RunTest(scope: project, scopeName: <project>, filter: <the named classes>, suite: "full")`. `suite: "full"` is
  required: the default `fast` suite skips `OutOfProcess` classes (the Git and BuildRunTest classes here). Each named
  class must report at least one executed test and no failure. `scripts/Invoke-WorktreeTests.ps1` currently skips
  three projects, so do not use it.
- Swap: `...TestEngines.PersistentWorkspaceManager(...)` -> `FakeWorkspaceManager.ReadWrite()`; retype a
  concrete-typed field or local; add `using RoslynSentinel.Tests.Fakes;` (`UsingDirective`). Where the old call passed
  `solutionPath`, set `SolutionPath` on the fake. Edit route: `ReplaceSnippet` batch (proven by the source plan's run,
  2026-12-04), with `matchLine` on each item when the replaced lines are identical; new and removed members: `Member`
  (routine route, not separately probed).
- Revert-on-failure: a file that fails to compile or has a failing test for a reason the step does not name goes back
  (re-apply the reverse snippet) and is listed under "Deferred files" with the first failure line.
- Commits per slice: `Git(scope: listed)`, trailer `Plan: plan_test_workspace_fake_migration_remainder`.
- Overlap (2026-12-05): no other session holds a file in scope. `plan_error_codes_follow_cause` (IN PROGRESS) names
  `ConvertToAsyncBridgeTests` and `BatteryEighteenTests`; `plan_central_engine_throw_and_lookup_helpers` (DRAFT) may
  touch `BugFixTests`; the build/test isolation plan (DRAFT, on hold) later moves some of these files. Re-check
  `Git(status)` before each slice.

Sites = real-manager constructions replaced. Limits: `.claude/implementer-tiers.json` (D = depth, S = sweep).

| Step | Files | Edits | Sites | Projects | Lane (limit) |
|---|---|---|---|---|---|
| 1 | 0 | 0 | 0 | 10 | dispatcher |
| 2a | 1 | ~11 | 0 | 1 | implementer (D) |
| 2b | 1 | ~8 | 0 | 1 | implementer (D) |
| 3a | 3 | ~10 | 0 | 1 | implementer (D) |
| 3b | 1 | ~2 | 0 | 1 | implementer (D) |
| 4 | 7 | ~14 | 8 | 4 | implementer-sweep (S) |
| 5 | 3 | ~10 | 4 | 2 | implementer (D) |
| 6 | 2 | ~14 | 3 | 2 | implementer (D) |
| 7a | 1 | ~11 | 1 | 1 | implementer (D) |
| 7b | 1 | ~7 | 1 | 1 | implementer (D) |
| 8 | 9 | ~20 | 9 | 3 | implementer-sweep (S) |
| 9 | 4 | ~15 | 7 | 1 | implementer-sweep (S) |
| 10 | 4 | ~12 | 4 | 1 | implementer-sweep (S) |
| 11 | 3 | ~9 | 3 | 3 | implementer (D) |
| 12 | 2 | ~10 | 2 | 2 | implementer (D) |
| 13 | 1 | ~14 | 1 | 1 | implementer (D) |
| 14 | 1 | ~22 | 19 | 1 | implementer-sweep (S) |
| 15 | 3 | ~14 | 3 | 3 | implementer (D) |
| 16 | 1 | ~17 | 1 | 1 | implementer-senior |
| 17 | 1 | ~20 | 1 | 1 | implementer-senior |
| 18 | 2 | ~8 | 0 | 1 | implementer (D) |
| 19 | 3 | ~8 | 0 | 1 | implementer (D) |
| 20 | 0 | 0 | 0 | 10 | dispatcher |

Pairs allowed (disjoint files; the dispatcher builds once): 5+6, 9+10, 11+12, 16+17.

## Steps

### Step 1 - Baseline
- Files: none. Depends on: none. Effect: none. Lane: dispatcher. Effort: S
- Change: `RunTest(scope: project, suite: "full")` for each of RoslynSentinel.Tests, Tests.Engines.Basic,
  Tests.Engines.Advanced, Tests.Asyncify, Tests.Battery.Basic, Tests.Git, Tests.Server, Tests.Tools.Advanced,
  Tests.Tools.Basic, Tests.Tools.Basic.BuildRunTest (all prefixed `RoslynSentinel.`). Record HEAD,
  passed/failed/skipped and duration per project under "Progress".
- Done when: 10 rows recorded.
- Defaults: a baseline failure is recorded by name and not fixed here.

### Step 2a - Fake manual breaker members
- Files: `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`. Depends on: 1. Effect: members that threw now work.
  Lane: implementer. Effort: S
- Change: add a field `new MutationCircuitBreaker(NullLogger.Instance)`; make each of the eight
  `IManualCircuitBreaker` members (throwing at `:322`, `:332-334`, `:367`, `:371-373`) a one-line forward to it, as
  `PersistentWorkspaceManager.cs:3299-3351` does.
- Done when: `Build` 0 errors.
- Defaults: a member that needs more than a forward stays throwing and is reported (RESCOPE).
- Done: fe826083

### Step 2b - Fake automatic breaker members
- Files: `FakeWorkspaceManager.cs`. Depends on: 2a. Effect: as 2a. Lane: implementer. Effort: S
- Change: add a field `new OrientationCircuitBreaker(NullLogger.Instance, OrientationBreakerOptions.TripThreshold)`;
  forward the five `IAutomaticCircuitBreaker` members including `RecordSearchOutcome` (`:374-378`), as
  `PersistentWorkspaceManager.cs:3359-3371` does. Leave the bare `ICircuitBreaker` view (`:369-370`) and the
  unrecoverable breaker (`:380-391`) as they are. Update the class header comment (`:11-15`) and the unrecoverable
  breaker's comment (about `:380`, "unlike the two breakers above").
- Done when: `Build` 0 errors.
- Defaults: as 2a.
- Done: a6f2332f

### Step 3a - Remaining fake members and test helpers
- Files: `FakeWorkspaceManager.cs`; `Fakes/WorkspaceTestReads.cs` (new); `Fakes/StubEditAttributionLedgerProvider.cs`
  (new). Depends on: 2b. Effect: as 2a. Lane: implementer. Effort: S
- Change (namespace of new files: `RoslynSentinel.Tests.Fakes`):
  - `GetHealthComponents()` => `WorkspaceStatusBuilder.BuildHealthComponents()`.
  - `GetSolutionFolderItems()` => `SolutionFolderItemReader.Read(CurrentSolution, SolutionPath)`.
  - `public bool EnforceRateLimits { get; set; }` (new, default false); `CheckRateLimit` (`:323-324`) forwards to a
    `ToolCallRateLimiter` field when true, else returns null. Update the comment at `:323`.
  - `LoadSolutionAsync` (`:362-366`): both short overloads call the 4-argument one with
    `Timeout.InfiniteTimeSpan`; it calls
    `SolutionPathResolver.ResolveSolutionPath(solutionPath, baseRepoDir, BaseRepoDirectory)` and then throws the
    existing `NotImplementedException`.
  - `public static class WorkspaceTestReads` with
    `public static Task<string?> ReadCommittedTextAsync(this IWorkspaceManager manager, string path)`:
    `manager.GetDocumentTextAsync(manager.ResolveFromWire(path), ReadSource.Committed, CancellationToken.None)`.
  - `public sealed class StubEditAttributionLedgerProvider : IEditAttributionLedgerProvider` with
    `public EditAttributionLedger EditAttributions { get; } = new();`.
- Done when: `Build` 0 errors.
- Defaults: none needed beyond RESCOPE.
- Done: 421ede9b

### Step 3b - Rate-limit opt-in tests
- Files: `RoslynSentinel.Tests/FakeWorkspaceManagerRateLimitTests.cs` (new). Depends on: 3a. Effect: two new tests.
  Lane: implementer. Effort: S
- Change: `CheckRateLimit_DefaultOff_NeverRefuses` (two calls `CheckRateLimit("probe", 1)` on `ReadWrite()` both
  return null); `CheckRateLimit_Enforced_RefusesOverLimit` (`EnforceRateLimits = true`; first null, second not null).
- Done when: `Build` 0 errors.
- Verify: RoslynSentinel.Tests, class `FakeWorkspaceManagerRateLimitTests`.
- Defaults: if the limiter does not refuse the second call at limit 1, raise the call count to the limiter's real
  threshold.
- Done: ec4b6958

### Step 4 - Plain swaps
- Files: Tools.Basic `AdminToolsLedgerTests` (`:24`), `AdminToolsTests` (`:28`); Tools.Advanced
  `BasicRefactoringNameMissTests` (`:28`, `:160`); Asyncify `ConvertToAsyncBridgeTests` (`:30`),
  `FlagMigrationCandidateTests` (`:40`); Tests.Basic `MsToolAugmentNormalizeCharacterizationTests` (`:34`, retype
  `:27`), `RefactoringEngineFormatCharacterizationTests` (`:41`, retype `:33`).
- Depends on: 1. Effect: text-neutral. Lane: implementer-sweep. Effort: S
- Change: the swap rule at each site.
- Done when: `Build` 0 errors.
- Verify: those classes in Tests.Tools.Basic, Tests.Tools.Advanced, Tests.Asyncify, Tests.Engines.Basic.
- Defaults: revert-on-failure. `RefactoringEngineFormat` failed on the fake once for an unexplained reason.
- Done: 2fbb5054

### Step 5 - Git and surface-hint swaps
- Files: `Tests.Git/GitStatusRenameHintTests`, `Tests.Git/RepoPathWorktreeTests`,
  `Tests.Tools.Basic/SurfaceAwareHintsBuildTestingTests`.
- Depends on: 1. Effect: text-neutral. Lane: implementer. Effort: S
- Change: RenameHint: retype `:29`, swap `:46`, `:48` becomes `new GitTools(_manager, NullLogger<GitTools>.Instance)`.
  RepoPathWorktree: retype `:31`; `:89` swap plus `SolutionPath = Path.Combine(_main, "App.sln")`; drop the ledger
  argument at `:95-96`. SurfaceAwareHints: swap `:246`, `:264`; drop the `editAttributionLedgerProvider:` argument at
  `:250-251` and `:280-281`.
- Done when: `Build` 0 errors.
- Verify: the three classes (Tests.Git, Tests.Tools.Basic).
- Defaults: revert-on-failure.
- Done: 67988a19

### Step 6 - Swaps with new asserts
- Files: `Tests.Tools.Basic/DeleteFileMissTests`, `Tests.Advanced/MassiveRefactoringTests`.
- Depends on: 3a. Effect: text-neutral. Lane: implementer. Effort: S
- Change: DeleteFileMiss: return type `:33`, swaps `:38`, `:119`; after `:73`, `:93`, `:110` assert
  `manager.WorkspaceVersion` is 0 and `manager.CurrentSolution!.GetDocumentIdsWithFilePath(file)` is not empty; after
  `:129` the version assert only; update the comment at `:13`. MassiveRefactoring: swap `:35`; the disk read at `:215`
  becomes `(await _workspaceManager.ReadCommittedTextAsync(path))!`.
- Done when: `Build` 0 errors.
- Verify: both classes (Tests.Tools.Basic, Tests.Engines.Advanced).
- Defaults: revert-on-failure.
- Done: a5a10722

### Step 7a - BatteryTwentyFourTests (D12)
- Files: `Tests.Tools.Advanced/BatteryTwentyFourTests`. Depends on: 1. Effect: no writes into the working directory;
  one test deleted. Lane: implementer. Effort: S
- Change: swap `:52`; remove `:18-19` and the guard calls `:51`, `:83`; delete test
  `Setup_WipesStaleCrlfOrderCs_ThenMethodSignatureRemoveStillUpdatesCallSite` (`:184`).
  - `UsingDirective_Add_ChangedContentReflectsActualDiffNotFabricatedString`: delete the comment line "Stays on the
    disk-backed tier ..." (`:99`) and the CRLF-working-directory comment (`:111-113`); add an assert that
    `summary.Diff` contains a removed line `-  public int OrderId` (the diff text is the output under test; an empty
    pre-image would have no removed line).
  - `SyncTypeAndFilename_DryRun_NeverDeletesOriginalFileAsync`: assert `result.IsError` is false before the
    `if` (`:226`); replace the two `File.Exists` asserts (`:224-225`) with: committed
    `GetDocumentIdsWithFilePath(oldPath)` not empty and `(newPath)` empty.
  - `SyncTypeAndFilename_RealRename_SucceedsAndRemovesOldDocument`: delete the two `File.Exists` asserts
    (`:258-259`); `:261-262` already assert the documents.
- Done when: `Build` 0 errors.
- Verify: the class twice; `LeakDetectorSetUp` reports no leaked file.
- Defaults: a test of these three that fails on the fake builds its own real manager with a temp `SolutionPath` and
  temp document paths (nothing written into the working directory), keeps its old asserts, and is listed under
  Deferred files.
- Done: 8672d071

### Step 7b - MoveMemberToolCollateralRefusalTests (D12)
- Files: `Tests.Tools.Basic/MoveMemberToolCollateralRefusalTests`. Depends on: 1. Effect: no writes into the working
  directory. Lane: implementer. Effort: S
- Change: swap `:62`; `:282` disk read becomes `await ReadCommittedText(CallerFileName)` (the class's helper `:120`);
  in the skipped-call-site test (about `:300`) assert committed caller text equals `CallerText`; remove `:18-19`,
  `:61`, `:74`.
- Done when: `Build` 0 errors.
- Verify: the class twice; no leaked file.
- Defaults: revert-on-failure.
- Done: 0dd36720

### Step 8 - Status fixtures (breaker members)
- Files: Server `LoopLatchTests` (`:333`), `McpServerStatusWireSizeTests` (`:23`, retype `:18`),
  `ServerStatusCompilationWarmupTests` (`:17`), `ServerStatusSettingsTests` (`:88`), `ToolTelemetryTests` (`:175`);
  Tools.Basic `McpServerStatusOperatingModeTests` (`:18`, retype `:13`), `McpServerStatusToolListingTests` (`:23`,
  retype `:19`), `McpServerStatusToolsetCountTests` (`:22`, retype `:19`); Git `McpServerStatusGitBackendTests`
  (`:25`, retype `:22`).
- Depends on: 2b. Effect: text-neutral. Lane: implementer-sweep. Effort: S
- Change: the swap rule at each site.
- Done when: `Build` 0 errors.
- Verify: the nine classes (Tests.Server, Tests.Tools.Basic, Tests.Git).
- Defaults: revert-on-failure.
- Done: b74407ca

### Step 9 - Search-outcome swaps
- Files (all Tools.Basic): `ReadNavigationRecordsObservedTests` (`:141,159,178,194`, retype `:69,72`),
  `SearchSolutionTextIncludeTestsTests` (`:50`), `SearchSolutionTextRecoveryHintTests` (`:55`),
  `ZeroHitSearchHintToolTests` (`:59`, retype `:57`).
- Depends on: 2b. Effect: text-neutral. Lane: implementer-sweep. Effort: S
- Change: the swap rule at each site; in ZeroHit remove the `SetTestSolutionRoot` call (the root comes from the
  solution's `FilePath`). Update comments that become false: ReadNavigation `:18-23`, ZeroHit `:19-20`, `:34-35`.
- Done when: `Build` 0 errors.
- Verify: the four classes.
- Defaults: revert-on-failure.
- Done: 6228f74f

### Step 10 - Health and rate-limit swaps
- Files (all Tools.Basic): `BatteryEighteenTests` (`:32`), `RealProjectPatternTests` (`:685`), `RegressionTests`
  (`:1174`), `DocumentationToolsTests` (`:462`).
- Depends on: 3a. Effect: text-neutral. Lane: implementer-sweep. Effort: S
- Change: the swap rule at each site; in DocumentationTools set `EnforceRateLimits = true` on that manager. Update
  comments that become false: RealProjectPattern `:684`, Regression `:1173`, DocumentationTools `:459`.
- Done when: `Build` 0 errors.
- Verify: the four classes.
- Defaults: revert-on-failure.
- Done: 8ebee721

### Step 11 - Load-miss and extract-method swaps
- Files: `Tests.Tools.Basic/SolutionPathMissTests` (`:18`), `Tests.Tools.Advanced/ComprehensiveToolTests` (`:70`),
  `Tests.Asyncify/MsToolAugmentExtractMethodMissTests` (`:42`).
- Depends on: 3a. Effect: text-neutral. Lane: implementer. Effort: S
- Change: the swap rule; in `LoadSolution_NonExistentFile_ReturnsErrorResult` (`:131`) add
  `Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound))`; at ExtractMethodMiss `:114`
  replace the disk assert with committed text (`ReadCommittedTextAsync`).
- Done when: `Build` 0 errors.
- Verify: the three classes (Tests.Tools.Basic, Tests.Tools.Advanced, Tests.Asyncify).
- Defaults: revert-on-failure.
- Done: 6a98d081

### Step 12 - Attribution findings swaps
- Files: `Tests.Git/GitStatusAttributionFindingsTests`,
  `Tests.Tools.Basic.BuildRunTestTests/BuildDiagnosticsAttributionFindingsTests`.
- Depends on: 3a. Effect: text-neutral. Lane: implementer. Effort: S
- Change: GitStatus: retype `:25`, swap `:36`; add a `StubEditAttributionLedgerProvider` field, newly created per
  test where the manager is created, and use it at the ledger argument `:38` and the casts `:54`, `:86`.
  BuildDiagnostics (no SetUp): retype `:20`, swap `:47`; create a new stub in the same method and use it at `:52` and
  `:62`.
- Done when: `Build` 0 errors.
- Verify: both classes (Tests.Git, Tests.Tools.Basic.BuildRunTest).
- Defaults: revert-on-failure.
- Done: 9d10cbc7

### Step 13 - BatteryTwentyTests
- Files: `Tests.Tools.Basic/BatteryTwentyTests` (92 cases per the classification pass; SetUp `:41-54`).
- Depends on: 2b, 3a. Effect: text-neutral. Lane: implementer. Effort: S
- Change: move the wiring `:46-53` into `Wire()`; SetUp uses the fake; the cast at `:735` becomes
  `_workspaceManager.SolutionPath`. Add `UseRealManager()` (disposes the fake, builds the real manager, calls
  `Wire()`), called as the first statement, before any `SetSource`, only by
  `RetryFailedChanges_NoFailedChanges_ReturnsResult` (`:1063`). In `LoadSolution_NonExistentPath_ReturnsErrorString`
  (`:895`) add the `ToolErrorCode.NotFound` assert; in `SearchCallersMode_ContainingType_IsNotRejectedAsMisplaced`
  (`:516`) add `Assert.That(result.ErrorData?.ErrorCode, Is.Not.EqualTo(ToolErrorCode.Exception))`.
- Done when: `Build` 0 errors.
- Verify: the class twice.
- Defaults: a test that fails on the fake calls `UseRealManager()` and is listed under Deferred files.
- Done: 3c27916f

### Step 14 - BugFixTests
- Files: `Tests.Advanced/BugFixTests` (19 identical lines: `:41,835,1108,1232,2145,2429,2635,2799,2854,2909,2976,3055,
  3252,3494,4059,4135,4198,4256,4314`; use `matchLine`).
- Depends on: 1. Effect: text-neutral. Lane: implementer-sweep. Effort: S
- Change: swap all 19; `GetHealthComponents_WhenMsBuildLocatorIsRegistered_ReturnsMsBuildFoundTrue` (`:74-83`) builds
  its own `using var` real manager.
- Done when: `Build` 0 errors.
- Verify: Tests.Engines.Advanced (whole project).
- Defaults: a fixture class whose test fails keeps the real manager.
- Done: c3e522b3

### Step 15 - Three small mixed files
- Files: `Tests.Asyncify/MigrationScanResultTests`, `Tests/CompilerErrorLookupHelperTests`,
  `Tests.Basic/MoveTypeToFileTests`.
- Depends on: 1. Effect: text-neutral. Lane: implementer. Effort: S
- Change: MigrationScan: swap `:59`; `T9_GetAsyncMigrationProgress_ForcedException_ReturnsException_DetailNonEmpty`
  (`:437-456`, the fake ignores cancellation) builds its own real manager, calls `SetTestSolution` and wires its own
  `AsyncifyTools` as SetUp does (`:59-90`). CompilerErrorLookupHelper: swap `:28`;
  `DescribeAsync_CancelledToken_PropagatesOperationCanceledException` (about `:1105`) likewise builds its own real
  manager and engine. MoveTypeToFile: swap `:27` only (the CRLF test already builds its own manager at `:226`).
- Done when: `Build` 0 errors.
- Verify: the three classes (Tests.Asyncify, RoslynSentinel.Tests, Tests.Engines.Basic).
- Defaults: revert-on-failure.
- Done: 15840eae

### Step 16 - AsyncBatchEngineFlagOutcomeTests
- Files: `Tests.Asyncify/AsyncBatchEngineFlagOutcomeTests` (SetUp `:45-62`, `SetSource` `:76-83`).
- Depends on: 3a. Effect: positive assertions move from disk text to committed text. Lane: implementer-senior. Effort: S
- Change: SetUp uses the fake. Add `Wire()` (sets `SolutionPath` to the test's temp directory as SetUp does now, and
  builds the engines and tools) and `UseRealManager()` (disposes the fake, builds the real manager, calls `Wire()`).
  The seven write-refused tests (`:85,180,288,348,395,467,528`) call `UseRealManager()` before `SetSource`. In the other eleven replace each disk read with
  `ReadCommittedTextAsync`: direct reads `:127,174,282,601,673,735,787,875,925,978` (only those outside the seven
  real tests) and `:620`, inside helper `AssertUpliftSkippedAsAmbiguousAsync` (`:607`). At `:620` and `:735` assert
  committed text equals `lf` and `WorkspaceVersion` is 0.
- Done when: `Build` 0 errors.
- Verify: the class twice.
- Defaults: a test that fails on the fake goes back to the real manager.
- Done: 97b9c31e

### Step 17 - SentinelAsyncifyToolsTests
- Files: `Tests.Asyncify/SentinelAsyncifyToolsTests` (class `AsyncifyToolsTests`, SetUp `:84-118`, 36 tests).
- Depends on: 2b, 3a. Effect: as Step 16. Lane: implementer-senior. Effort: S
- Change: SetUp uses the fake. Add `Wire()` (sets `SolutionPath` to the test's temp directory as SetUp does at `:91`,
  and builds the engines and tools) and `UseRealManager()` (disposes the fake, builds the real manager, calls
  `Wire()`). Nine tests stay real by calling `UseRealManager()` first: `T21`, `T22`, `T24`,
  `T31`-`T36` (disk bytes, read-only files, operation-blob contents). The other 27 run on the fake: `T1`-`T20`,
  `T23` and `T25`-`T30`. At `:859,993,1018,1041,1065` replace
  `File.ReadAllText == before` with committed text.
- Done when: `Build` 0 errors.
- Verify: the class twice.
- Defaults: a test that fails on the fake goes back to the real manager.
- Done: d2d49922

### Step 18 - Move the path tests (D17)
- Files: `RoslynSentinel.Tests/LoadSolutionPathSanitizationTests`, `RoslynSentinel.Tests/SolutionPathResolverTests`.
- Depends on: 1. Effect: same behaviour asserted one layer down. Lane: implementer. Effort: S
- Change (with `Member` add/remove): move `..._RelativePathWrappedInQuotes_...`, `..._PathWithSurroundingWhitespace_...`,
  `..._BaseRepoDirWrappedInQuotes_...`, `..._BaseRepoDirDoesNotExist_...`; call
  `SolutionPathResolver.ResolveSolutionPath(path, baseRepoDir, null)` with `Assert.Throws`; rename the prefix
  `LoadSolutionAsync_` to `Resolve_`; keep the asserts as they are. The two remaining tests and SetUp stay.
- Done when: `Build` 0 errors.
- Verify: both classes (`LoadSolutionPathSanitizationTests` 2 tests, `SolutionPathResolverTests` 6).
- Defaults: a moved test that cannot fail the same way at resolver level stays where it is.
- Done: 329c4ee7

### Step 19 - Remove obsolete guard calls
- Files: Tools.Basic `BatteryTwentyTests` (`:25-26`, `:44`, `:60`), `BatteryEighteenTests` (`:16-17`, `:30-31`),
  `MoveMemberToolMultiAgentRefusalTests` (`:47`, `:56`).
- Depends on: 7a, 7b, 10, 13. Effect: two classes run in parallel. Lane: implementer. Effort: S
- Change: in the first two remove `[NonParallelizable]`, its comment and the guard calls (BatteryTwenty's comment
  gives shared SetUp fields as the reason; the project runs `ParallelScope.Fixtures` (`AssemblyInfo.cs:8`), so one
  fixture's tests still run one at a time). In MultiAgent remove only the guard calls; keep `[NonParallelizable]`,
  it protects the `AgentOperatingModeOptions` static.
- Done when: `Build` 0 errors.
- Verify: Tests.Tools.Basic (whole project) twice with no leaked-file report.
- Defaults: a parallel-only failure restores the attribute with a comment naming the failure.
- Done: cb31b2fb

### Step 20 - Final verification
- Files: this plan. Depends on: all. Effect: none. Lane: dispatcher. Effort: S
- Change: run the 10 projects of Step 1 twice with `suite: "full"`; record counts and durations next to the baseline;
  recount with `Search(mode: text, includeTests: true, query:
  "TestEngines\.PersistentWorkspaceManager\(|new PersistentWorkspaceManager\(")` (317 at `b46a9c7b`).
- Done when: 0 failures in both runs; each project's test count equals its baseline except Tests.Tools.Advanced
  (one fewer, Step 7a) and RoslynSentinel.Tests (two more, Step 3b).
- Defaults: a count change explained by a commit from outside this plan (`Git` log since the Step 1 HEAD) is recorded
  with the hash; any other count change is a failure.
- Done: two runs, 2026-12-05, HEAD `7b3f185a` plus docs-only commits.

## Tests
New tests: the two of Step 3b. Otherwise existing tests, with their asserts unchanged except where a step adds one. All
use the in-process fake; no test starts a process because of this plan. Pass criterion everywhere: executed and green.

| Behaviour | Test (class.method, or every test of the class) | Asserts |
|---|---|---|
| Manual breaker forwards | the nine classes of Step 8; `MsToolAugmentExtractMethodMissTests` | their existing status fields |
| Search outcome | the four classes of Step 9 | existing result fields |
| Health | `BatteryEighteenTests.GetWorkspaceHealth_NoSolution_ReturnsReport` | existing |
| Folder items | `BatteryTwentyTests.List_SolutionItems_ParsesSolutionFolderFiles` | existing |
| Rate limit off by default / on | `FakeWorkspaceManagerRateLimitTests` (2); `DocumentationToolsTests.ProjectDoc_RateLimited_IsRateLimited` | null / not null; existing |
| Relative load miss | `ComprehensiveToolTests.LoadSolution_NonExistentFile_ReturnsErrorResult`; `BatteryTwentyTests.LoadSolution_NonExistentPath_ReturnsErrorString`; `SolutionPathMissTests` | `ErrorCode` NotFound; existing |
| Ledger stub | the two classes of Step 12 | existing findings |
| D17 | `SolutionPathResolverTests.Resolve_*` | unchanged from the moved tests |
| No working-directory writes | `LeakDetectorSetUp` (Steps 7a, 7b, 19) | no leaked file |

## Out of scope
Disk-load rewrites, `RunTestTests`, tests whose subject is the real manager, static-option `[NonParallelizable]`
fixtures, project splits, D5/D6.

## Classification
2026-12-04, HEAD `b46a9c7b`, static only. Of 135 files: 14 swap as is, 22 need delegating members, 3 need new fake
behaviour, 72 stay real, 13 load from disk, 10 mixed, 1 commented out only. Corrections found on 2026-12-05:
`UnrecoverableBreakerTests` has 3 swappable tests; `SentinelAsyncifyToolsTests` runs 27 on the fake and 9 real; all 11
swappable AsyncBatch tests read from disk; the fake never sets `PostImages`.

## Progress
Step 1 baseline, 2026-12-05, HEAD `19227cc1`, `suite: "full"`:

| Project (`RoslynSentinel.`) | Passed | Failed | Skipped | Duration |
|---|---|---|---|---|
| Tests | 1084 | 0 | 2 | 0m44s |
| Tests.Engines.Basic | 2741 | 0 | 2 | 0m51s |
| Tests.Engines.Advanced | 1405 | 1 | 0 | 0m22s |
| Tests.Asyncify | 151 | 0 | 0 | 0m18s |
| Tests.Battery.Basic | 237 | 0 | 0 | 0m35s |
| Tests.Git | 1182 | 0 | 83 | 5m54s |
| Tests.Server | 1210 | 0 | 34 | 1m55s |
| Tests.Tools.Advanced | 548 | 0 | 0 | 0m38s |
| Tests.Tools.Basic | 2613 | 0 | 2 | 2m33s |
| Tests.Tools.Basic.BuildRunTest | 122 | 0 | 0 | 3m15s |

The one failure, `SolutionWideFunctionalTests.GetComprehensiveHealthReport_Timeout_ShouldReturnPartial`, passed when
run alone (timing flake, not fixed here).

Step 20, 2026-12-05 (same counts in both runs, 0 failures):

| Project (`RoslynSentinel.`) | Passed | Skipped | Run 1 | Run 2 |
|---|---|---|---|---|
| Tests | 1086 | 2 | 27s | 20s |
| Tests.Engines.Basic | 2741 | 2 | 48s | 46s |
| Tests.Engines.Advanced | 1406 | 0 | 19s | 17s |
| Tests.Asyncify | 151 | 0 | 15s | 15s |
| Tests.Battery.Basic | 237 | 0 | 31s | 31s |
| Tests.Git | 1182 | 83 | 5m19s | 5m23s |
| Tests.Server | 1210 | 34 | 1m44s | 1m41s |
| Tests.Tools.Advanced | 547 | 0 | 32s | 30s |
| Tests.Tools.Basic | 2613 | 2 | 2m24s | 2m20s |
| Tests.Tools.Basic.BuildRunTest | 122 | 0 | 3m04s | 3m01s |

Counts match the baseline except Tests (+2, Step 3b) and Tests.Tools.Advanced (-1, Step 7a). Real-manager text
matches: 257 (317 at `b46a9c7b`).

## Deferred files
- Resolved 2026-12-05 (owner: assert that only the using changes): `BatteryTwentyFourTests`' using-add diff test
  (Step 7a) is now `UsingDirective_Add_DiffChangesOnlyTheUsingDirective` and runs on the fake. Its old formatting
  assert had passed only because there was no pre-image.
- Resolved 2026-12-06: `MoveMemberToolCollateralRefusalTests` (Step 7b) lost its disk and working-directory asserts and
  the temp-directory writes; the committed-text asserts carry the check. The leak guard was removed in `8535f3d8`.
- Resolved 2026-12-06: `BatteryTwentyTests.ApplyDiff_Files_Apply_EmptyChanges_ReturnsResult` (Step 13, `3c27916f`) now
  runs on the fake. The summary wording moved to `ApplyChangesResult.BuildSummary`, which the real manager and the
  fake both call, so the real text assert holds on either.

## Risks and open decisions
- No swap has been tried: every verdict is from reading source. Revert-on-failure bounds it.
- The `ErrorCode` NotFound asserts assume the tool maps the resolver's `ToolNotFoundException` to `NotFound`
  (hypothesis; the run decides, and a different code is asserted as found).
- A tripped unrecoverable breaker does not block the fake's apply (the real check is inside the real apply); no
  swapped test relies on it.
- Open questions: none.
