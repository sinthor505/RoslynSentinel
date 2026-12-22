# Plan: PWM P6a - extract SolutionReader, WorkspaceStartupMaintenance and DocumentFolder; move the lock-root state into the kernel

**Status:** IMPLEMENTED 2026-12-22. e8f894c87, 0e7e547ed, dde97644a, a9080df99, f7b367943, af67b4ede, a73eb6ae2, 2234a08bb, plus the Step 9 bookkeeping commit. Nine steps: kernel lock-root state, `SolutionReader`, `WorkspaceStartupMaintenance`, `DocumentFolder`, tests, docs.

**Part of:** [PWM composition facade proposal](../../proposals/proposal_pwm_composition_facade.md), phase P6 (after P5, before P7). This
is P6a, the clean cuts. P6b (loader, open-and-swap helper, reload coordinator) is `plan_pwm_p6_loader_and_reload_coordinator.md`
(not yet written; waits for the watcher plan). The watcher helper is [plan_pwm_p6_debounced_file_watcher.md](plan_pwm_p6_debounced_file_watcher.md)
(peer session `3f5f2ce7`). This file keeps the name `plan_pwm_p6_role_helpers.md` so the watcher plan's link stays valid.

## Problem
`PersistentWorkspaceManager` (PWM, `RoslynSentinel.Engines.Core.Workspace`) is about 3,170 lines. Three clusters in it have no
boundary but are cleanly separable today: the solution read members (`SolutionReader`), the four post-load maintenance members
(`WorkspaceStartupMaintenance`), and fold-on-read, flush and in-memory document updates (`DocumentFolder`). `DocumentFolder`
and the chokepoint also share the lock-root state (`SolutionPath`, test root, `WriteLockOptions`), which has no owner. Source:
proposal phase P6; grounding 2026-12-22 (explorer reports, HEAD 98abf0553).

## Original intent
Confirmed by the owner 2026-12-22.
- **Goal:** move the remaining mechanism out of PWM into named role helpers (`SolutionReader`, `SolutionLoader` plus
  `WorkspaceStartupMaintenance`, `DebouncedFileWatcher`, `DocumentFolder`, `ReloadCoordinator`). PWM stays the single
  object a host or test constructs and keeps wiring and orchestration.
- **Non-goals:** the write chokepoint as a pipeline (P7); lock-free reads (parked); new role interfaces on PWM;
  behaviour changes (refusal codes, texts, lock order stay identical).
- **Hard requirements:** each helper owns its state outright (P4 leftovers leave PWM); lock order edge gate ->
  kernel lock -> OS write lock -> `FilePathLock` unchanged; reflection-based tests get seams on the helpers; Build
  0 errors and test baseline 0 failures after every step.
- **Aims:** PWM about 1,500 lines smaller; `OnFileSystemChanged` reduced to "own echo per `FileBaseline` -> ignore;
  else enqueue and add to the drift list"; a file-system seam for tests only if cheap.
- **Why:** PWM resists splitting because state has no boundary (proposal Motivation 1-4); P6 gives the watcher, loader
  and reload loop boundaries so P7 can restructure the chokepoint.
- **Parent target state:** PWM holds the kernel and role objects, wires them in its constructor and implements four
  interfaces as forwarders (proposal "End state", about 300-500 lines).
- **Interim in this plan:** `DocumentFolder` reads the watcher overflow flag through a `Func<bool>` until the watcher
  plan's helper exists (replaced in P6b or the watcher plan's PWM step).

## Decision
- 2026-12-22, Q1: P6 is two plans designed in this session, the clean one first. P6a (this file) can run as soon as it is
  approved. P6b (`plan_pwm_p6_loader_and_reload_coordinator.md`: loader, open-and-swap helper, reload coordinator, docs)
  waits for the watcher plan's interface to be APPROVED. Why: P6b's design depends on the watcher plan's outcome, P6a's does
  not. This file keeps its name (the watcher plan links to it); the title says P6a. `WorkspaceStartupMaintenance` is separated from
  `SolutionLoader` (the proposal pairs them) because it is a clean cut with no state of its own.
- 2026-12-22, watcher hand-off: the watcher helper is designed and APPROVED in
  [plan_pwm_p6_debounced_file_watcher.md](plan_pwm_p6_debounced_file_watcher.md) (commit 24b07240d); this plan contains no watcher steps and
  P6b depends on it. Its final interface for the `ReloadCoordinator`: `DebouncedFileWatcher(options, Func<WatchedFileEvent,bool> accept,
  Func<Task> onDebounceElapsed, ILogger, TimeProvider?)` with `AddRoot`/`ClearRoots`/`WatchedRoots`, `Arm()`/`Arm(TimeSpan)`,
  `TakeFaults()`/`RestoreFaults(WatcherFaults)`, non-destructive `HasPendingOverflow`, `WatcherRestarts`. The elapsed callback carries no payload
  (the batch stays in `PendingFoldQueue`). The coordinator owns `OnDebounceElapsedAsync` (renamed from `OnDebounceTimerElapsed`),
  `_debounceRetryCount`, `MaxDebounceRetries`, `DebounceRetryDelayMs`, `_foldFailureReloadQueued`; the accept predicate stays with the owner of
  `PendingFoldQueue` and the drift list; the out-of-tree roots come from the pure `WatcherPathFilters.ComputeOutOfTreeRoots` (the loader's
  side). This plan's Step 6 `Func<bool>` becomes `() => _fileWatcher.HasPendingOverflow` in the watcher plan's Step 5. Run order agreed with that
  session: the two runs never edit `PersistentWorkspaceManager.cs` at the same time; whichever PWM-touching step runs second re-reads each
  member and rebases (the watcher's Step 5 leaves the lock-root lines of this plan's Step 2 alone).
- 2026-12-22, Q2 (P6b, recorded here for the record): three helpers: `SolutionLoader`, `ReloadCoordinator` and a shared
  open-and-swap helper (holds the open, `SwapInFreshWorkspaceLocked` and the `OpenSolutionOverride` seam; kernel, baseline,
  tracker and warm-up as constructor dependencies). Loader and coordinator each depend on it, never on each other. Lock
  discipline stays with the callers. Why: cleanest dependency direction, about 100 lines more than two helpers. Unchecked
  premise: whether the background reload needs post-load wiring (hash population); P6b grounding checks it.
- 2026-12-22, Q3: extract `SolutionReader` (internal sealed; kernel, load tracker; owns `DefaultLoadTimeout`). PWM keeps
  `ISolutionProvider` and `IWorkspaceReader` members as one-line forwarders (API snapshot pinned); `SymbolResolver` is built
  over the reader instead of calling back into PWM; `FakeWorkspaceManager` is not moved onto it in P6. Why: the parent target
  state lists it and it removes the circular constructor lambda.
- 2026-12-22, Q4: `WorkspaceKernel` holds the shared lock-root state: `SolutionPath`, the test root override,
  `WriteLockOptions`, `SolutionRoot()` and `WriteLockRoot()`; `WorkspaceWriteScope.AcquireOsLockAsync` takes the root from the
  kernel. PWM forwards `SolutionPath` (an `ISolutionProvider` member), `GetSolutionRoot`, `SetTestSolutionRoot` and
  `WriteLockOptions`, so no caller outside PWM changes. Why: the root keys the OS lock the kernel's scope already takes, and
  helpers then need only the kernel. Measured radius 2026-12-22: `SolutionPath` 11 uses in PWM plus about 10 test setters on a real PWM, `GetSolutionRoot` 81
  production uses through the interface, `WriteLockOptions` 3 reads and about 12 test assignments, `SetTestSolutionRoot` 12 test
  calls, `AcquireOsLockAsync` 3 production and 2 test calls; all but the last stay behind PWM forwarders.
- 2026-12-22, Q5 (probe record): `MoveMember(dryRun: true)` from `PersistentWorkspaceManager` to a new class refuses both
  clean clusters. Call 1: `SweepLargeResultsInBackground`, `SweepRuntimeStateInBackground`, `AttachAnalyzerRuleStore`,
  `SeedEditEffectsInBackground` -> `WorkspaceStartupMaintenance`: InvalidArgument, bodies use `_analyzerRuleConfig`,
  `_editAttribution`, `_logger`, which staying members also use. Call 2: `ApplyInMemoryDocumentUpdatesAsync`,
  `RecordFoldedDocumentBaseline` -> `DocumentFolder`: InvalidArgument, uses `_fileBaseline`, `_kernel`, `_loadTracker`,
  `_logger`, all used by staying members. Decision: the steps are hand-authored (new class with constructor and fields via
  `CreateFile`, bodies moved with `Member`/`ReplaceSnippet`, PWM members turned into forwarders), as in P4. `MoveMember` with
  `fieldMap` mapping PWM fields onto same-named fields of an existing target class is an unprobed shortcut: an implementer may
  try it with `dryRun` first and falls back to hand-authoring. TOOL-GAP already recorded in plan_split Q13.
- 2026-12-22, Q6 (investigation): no ratchet is keyed to the Workspace folder's file list. The pattern scans over every production
  `.cs` (newline literals, EOL, path comparison, bare file writes, first-match, applied-change construction) cover new
  files automatically; moved code already passes them in PWM. The only PWM-keyed entry is `WhitespaceRatchetTests`
  `PersistentWorkspaceManager.cs::ApplyProposedChangesCoreAsync` (not moved in P6a). `RealWorkspaceManagerRatchetTests` counts
  test files that name `PersistentWorkspaceManager`; tests that build a helper over a `WorkspaceKernel` are not counted.
- 2026-12-22, decided without asking (report): the swap stays out of the kernel (it touches baseline, tracker and warm-up;
  P6b); `_failedChangesCache` belongs to P7 (Step 6 retargets its marker); the three reload variants keep their lock
  disciplines; public `IWorkspaceMutator` members, `ISolutionProvider`/`IWorkspaceReader` members and the public constructor stay
  on PWM (forwarders, snapshot-pinned); `ApplyInMemoryDocumentUpdatesAsync`, `ApplyDocumentUpdatesForTestAsync` and
  `PostWriteFoldOverride` stay on PWM as internal seams; no file-system seam in P6; the PWM reflection sites
  (`OnDebounceTimerElapsed`, `ReloadWorkspaceFromDiskAsync`) are not P6a's (watcher plan and P6b).
- 2026-12-22, final direction check: the owner accepted all six differences from the proposal and the original intent: the swap
  stays out of the kernel; `_failedChangesCache` goes to P7; the kernel holds the lock-root state; `WorkspaceStartupMaintenance` is
  split from `SolutionLoader`; PWM shrinks by about 500 lines here (the rest of the roughly 1,500 aim comes with P6b and the watcher
  plan); the reflection-seam aim moves to the watcher plan and P6b. No drift.
- 2026-12-22, Readiness (plan-design): independent review clean at 24b07240d. Round 1 (three reviewers: steps 1-4, steps 5-9, seams) found
  mechanical and judgement items, all fixed in the plan; round 2 delta review found only mechanical items (a stale site count, a stale
  overlap sentence, a missing Step 9 file, a stale grep list, missing anchors), fixed afterwards without a third round; the anchors
  script reports 51 MATCH and 1 SKIP (the probe row, covered by Decision Q5).
- 2026-12-22, Q7 (design review, item 7): the simplest version of this plan is "move only the three clusters and leave the
  lock-root state on PWM with `Func<string?>` delegates". It was rejected in Q4: every helper would reach back into the class,
  which is what P6 ends. What would enable it: nothing small; the kernel already owns the lock API. The chosen design is the
  simplest that gives `DocumentFolder` and the chokepoint one owner for the root.

## Current design
- **Built:** kernel gains the lock-root state (Steps 1-2); `SolutionReader` (Steps 3-4); `WorkspaceStartupMaintenance` (Step 5);
  `DocumentFolder` (Steps 6-7); docs and bookkeeping (Steps 8-9). All new types are `internal sealed` in
  `RoslynSentinel.Engines.Core.Workspace`, wired in the PWM constructor, with PWM members left as one-line forwarders where an
  interface, the API snapshot or a test pins them.
- **Left out:** loader, open-and-swap helper, reload coordinator (P6b); watcher (its own plan); `_failedChangesCache` (P7);
  `FakeWorkspaceManager` shrink; file-system seam.
- **Exceptions:** `DocumentFolder` takes `Func<bool> isWatcherOverflowed` for one non-destructive read of `_watcherOverflowed`
  until the watcher helper exists; recorded in the Risks section.
- Expected result: PWM loses about 500 lines (reader about 125, maintenance about 100, folder about 280, lock-root members
  about 40, minus forwarders); estimate from the explorer's line ranges, not measured.

## Design review (checklist 1-7, 14, 15)
1. Named types: pass. New types `SolutionReader`, `WorkspaceStartupMaintenance`, `DocumentFolder`; no tuples; no DTOs.
2. One definition per shared value: pass for the root. Root precedence (`TestSolutionRoot`, then solution file path, then `SolutionPath`) is
   defined once in the kernel; it was defined in PWM (`WriteLockRoot`, `GetSolutionRoot`). Wait budgets stay in `WriteLockOptions`. Not
   covered: the expression `CurrentSolution?.FilePath ?? SolutionPath` (the file path, not the directory) is still written by hand in
   `ApplyProposedChangesCoreAsync` and `CheckFoldPendingAsync` (2 sites after Step 2); a kernel `SolutionFilePath()` is a P6b or P7 follow-up (`// TODO:` added in Step 2).
3. Reuse: pass. Uses existing `WorkspaceKernel`, `WorkspaceLoadTracker`, `FileBaseline`, `PendingFoldQueue`, `PathKeys`,
   `SymbolResolver`, `DocumentLookup`; nothing new is shared across projects. Placement beside PWM (D-Q106).
4. Layering and size: pass with justification. PWM is over 1,500 lines; every step only removes code from it. Nothing goes to
   `Common`. Plans touching PWM: P5 is closed (7b6039dae); the watcher plan is APPROVED (24b07240d) and shares
   `PersistentWorkspaceManager.cs` with this one: never edited concurrently, the second run rebases (see Overlap).
5. Blast radius: pass. Measured in the Q4 entry; forwarders keep every caller unchanged. The next change to "where the lock root
   comes from" touches one place (the kernel). Hot path: `GetCurrentSolutionAsync` and `AcquireOsLockAsync` gain one call
   through another object; no new lock, no new allocation per call (a reader field is created once); performance check:
   none beyond the existing `SlowReadWaitEvent` tests.
6. Structured information: pass. No new text, errors or wire shape.
7. Simplicity: answered in Decision Q7.
14. Direction: pass with listed differences from the proposal's text: swap not a kernel operation (P6b), `_failedChangesCache` is
   P7, `SolutionReader` is thin, the proposal's stale line ranges and reflection sites (Step 8 fixes the doc).
15. Generated, not hand-maintained: pass. No new list or baseline; the API snapshot test already pins the public surface.

## Test table
| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `WorkspaceKernelTests.WriteLockRoot_PrecedenceIsTestRootThenSolutionFileThenSolutionPath` | engine | root precedence | kernel, in-memory solution with a file path | `WriteLockRoot()` and `SolutionRoot()` strings (path of the directory) | each of three states returns the expected directory |
| `WorkspaceKernelTests.WriteLockRoot_NoSolutionAndNoPath_IsNull` | engine | no root, no OS lock | kernel only | `WriteLockRoot()` is null | null |
| `WorkspaceKernelTests.AcquireOsLockAsync_NoLockRoot_Throws` | engine | scope refuses when no root | kernel, scope | `InvalidOperationException` | thrown |
| `WorkspaceKernelTests.DisposeAsync_ReleasesOsLockBeforeSemaphore`, `ReleaseOsLock_KeepsSemaphoreHeld` (existing, retargeted) | engine | OS lock via kernel root | kernel, temp dir as `TestSolutionRoot` | unchanged asserts | pass |
| `SolutionReaderTests.GetCurrentSolutionAsync_AfterPublish_ReturnsPublishedSolution` | engine | reader returns the kernel solution | kernel + tracker + in-memory solution | solution identity | same instance |
| `SolutionReaderTests.GetDocumentTextAsync_KnownDocument_ReturnsText` | engine | document text | same | text value | equals source text |
| `SolutionReaderTests.ResolveFromWire_RelativePath_ResolvesAgainstSolutionRoot` | engine | wire path resolution | kernel with solution file path | resolved path | equals combined path |
| `DocumentFolderTests.FlushPendingFolds_WatcherOverflowed_LeavesQueueUntouched` | engine | overflow leaves queue for the debounce handler | kernel + queue + tracker + baseline, solution published, `isWatcherOverflowed` returns true | `Snapshot().Count`, `Contains(key)` | count 1 and key present |
| `DocumentFolderTests.FlushPendingFolds_NoSolution_LeavesQueueUntouched` | engine | no solution leaves queue | same, nothing published, `isWatcherOverflowed` returns false | `Snapshot().Count`, `Contains(key)` | count 1 and key present |

Pins that already exist (run before and after each step, no change expected): Step 2 `CrossProcessWriteLockChokepointTests`,
`FoldOnReadTests`, `DebounceFoldWriteLockTests`; Step 3 `SolutionLoadStatusTests`, `WorkspaceReloadTrackingTests`,
`LoadSolutionWaitTests`, `PersistentWorkspaceManagerApiSnapshotTests`; Step 5 `AnalyzerRuleStoreWorkspaceLoadTests`,
`LargeResultLoadSweepTests`, `EditEffectSolutionSwitchTests`; Step 6 `FoldOnReadTests`, `FoldPendingGuardTests`,
`StaleReadGuardTests`, `WorkspaceBuildConfigAndFoldTests`, `WorkspaceDebounceReloadTests`, `WorkspaceWatcherFoldTests`,
`PersistentWorkspaceManagerLinkedFileTests`, the API snapshot. Fixtures are in-process (kernel over `AdhocWorkspace`, copied
from `WorkspaceKernelTests`); the existing pins use the real PWM and are not new. No out-of-process work.

Baseline: test baseline 0 failures (CLAUDE.md); the filtered classes above run green at HEAD before Step 1 (Step 1 first runs them).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceKernel` | exists; internal |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceWriteScope` | exists |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.WorkspaceWriteScope.AcquireOsLockAsync(System.String,RoslynSentinel.Engines.Core.Workspace.WriteLockHolder,System.TimeSpan,System.Threading.CancellationToken)` | exists; public |
| refs | `M:RoslynSentinel.Engines.Core.Workspace.WorkspaceWriteScope.AcquireOsLockAsync(System.String,RoslynSentinel.Engines.Core.Workspace.WriteLockHolder,System.TimeSpan,System.Threading.CancellationToken)` | 3 |
| symbol | `P:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.SolutionPath` | exists; public |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.GetSolutionRoot` | exists; public |
| symbol | `P:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.WriteLockOptions` | exists; internal |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.SetTestSolutionRoot(System.String)` | exists; internal |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.GetCurrentSolutionAsync(System.Threading.CancellationToken)` | exists; public |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.FlushPendingFoldsAsync(System.Threading.CancellationToken)` | exists; public |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.SweepLargeResultsInBackground(System.String)` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.SeedEditEffectsInBackground(System.String)` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.ApplyInMemoryDocumentUpdatesAsync(RoslynSentinel.Engines.Core.Workspace.WorkspaceWriteScope,System.Collections.Generic.List{System.String},System.Threading.CancellationToken)` | exists; internal |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `_symbolResolver = new SymbolResolver(ct => GetSolutionAsync(ReadSource.Committed, ct));` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `private string? WriteLockRoot() => _testSolutionRoot ?? GetSolutionRoot();` | 1 match |
| path | `RoslynSentinel.Engines.Core.Workspace/SolutionReader.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/WorkspaceStartupMaintenance.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/DocumentFolder.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/SolutionReaderTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/DocumentFolderTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/WorkspaceKernelTests.cs` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceLoadTracker` | exists; internal |
| type | `RoslynSentinel.Engines.Core.Workspace.PendingFoldQueue` | exists; internal |
| type | `RoslynSentinel.Engines.Core.Workspace.FileBaseline` | exists; internal |
| type | `RoslynSentinel.Engines.Core.Workspace.PathKeys` | exists; internal |
| type | `RoslynSentinel.Engines.Core.Workspace.CrossProcessWriteLockOptions` | exists; public |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.WorkspaceKernel.PublishForTest(Microsoft.CodeAnalysis.Solution)` | exists; public |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.ResolveFromWire(System.String)` | exists; public |
| symbol | `P:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.DefaultLoadTimeout` | exists; public |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.SweepRuntimeStateInBackground(System.String)` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.AttachAnalyzerRuleStore(System.String)` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.RecordFoldedDocumentBaseline(System.String,System.String)` | exists; private |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `TODO: P6 - seeding moves with the reload logic out of PWM` | 1 match |
| path | `docs/current/proposals/proposal_pwm_composition_facade.md` | exists |
| path | `docs/current/references/reference_architecture_map.md` | exists |
| path | `docs/current/references/reference_file_watcher_and_drift_detection.md` | exists |
| path | `docs/current/plans/plan_pwm_p6_debounced_file_watcher.md` | exists |
| tool | `MoveMember.dryRun` | parameter exists |
| tool | `MoveMember.fieldMap` | parameter exists |
| probe | `MoveMember` from PWM to a new class | probe record: Decision 2026-12-22 Q5 |
| number | `(Get-Content RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs).Count` | <= 3200 |
| slice | Step 1: 2 files, 8 edits | within tier D1 |
| slice | Step 2: 3 files, 15 edits | within tier D1 |
| slice | Step 3: 2 files, 9 edits | within tier D1 |
| slice | Step 4: 1 file, 3 edits | within tier D1 |
| slice | Step 5: 2 files, 10 edits | within tier D1 |
| slice | Step 6: 2 files, 9 edits | within tier D1 |
| slice | Step 7: 1 file, 2 edits | within tier D1 |
| slice | Step 8: 3 files, 6 edits | within tier D1 |
| slice | Step 9: 3 files, 4 edits | within tier D1 |
| type | `RoslynSentinel.Engines.Core.Workspace.EditAttributionState` | exists |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.AcquireFoldOnReadLockAsync(RoslynSentinel.Engines.Core.Workspace.WorkspaceWriteScope,System.Threading.CancellationToken)` | exists; private |

## Execution rules
Run mode: Batched. Nine steps, most edit the one large file `PersistentWorkspaceManager.cs` and run one `Build` at a time, so an
orchestrator per batch is the right size.

Overlap and baseline pin:
- PWM P5 is closed (commit 7b6039dae); baseline for this plan: HEAD 7b6039dae or later with `PersistentWorkspaceManager.cs`,
  `WorkspaceKernel.cs` and `WorkspaceKernelTests.cs` clean in `Git(status)`. P5's close already edited the proposal, the architecture
  map and `TODO.md`; Step 8 edits their current text.
- The watcher plan (`plan_pwm_p6_debounced_file_watcher.md`, session `3f5f2ce7`) edits `PersistentWorkspaceManager.cs` too. Agreed with that
  session 2026-12-22: the two runs never edit `PersistentWorkspaceManager.cs` at the same time; whichever PWM-touching step runs second
  rebases on the other's commits. Its Step 5 rewires the overflow read (this plan's Step 6 `Func<bool>` argument) and does not touch the lock-root
  lines Step 2 changes. Its contract names `DebouncedFileWatcher.HasPendingOverflow`, which replaces the `Func<bool>` later.
- Both plans edit `reference_architecture_map.md` and `reference_file_watcher_and_drift_detection.md` in their docs steps: re-read the file
  and edit the current text. Another session may hold uncommitted lines in `docs/current/INBOX.md` (modified at design time); Step 9 edits it
  in place and commits only its own lines.
- Files this plan edits: `WorkspaceKernel.cs`, `PersistentWorkspaceManager.cs`, `WorkspaceKernelTests.cs`, three new helper files,
  two new test files, three docs, `TODO.md`, `INBOX.md`.
- `// TODO:` for P6b/P7 work already exists in PWM; do not remove a `TODO: P6` marker for the watcher, debounce or loader state.

Rules for every step: hand-authored moves (Decision Q5); bodies move unchanged except for the field-to-dependency renames named in the
step; no text, error code or lock-order change; `Build` 0 errors after the step; the dispatcher runs the step's named tests, one
`RunTest` at a time. New code is ASCII only; use `PathComparison.Comparer`, no literal newlines, no bare file writes (ratchets).

Sizing (tiers from `.claude/implementer-tiers.json`; D1 = 3 files, 15 edits):

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 2 | 8 | 0 | 2 | D1 | implementer |
| 2 | 3 | 15 | 5 | 2 | D1 (at the cap) | implementer |
| 3 | 2 | 9 | 1 | 1 | D1 | implementer |
| 4 | 1 | 3 | 0 | 1 | D1 | test-writer |
| 5 | 2 | 10 | 4 | 1 | D1 | implementer |
| 6 | 2 | 9 | 5 | 1 | D1 (large bodies) | implementer-senior |
| 7 | 1 | 2 | 0 | 1 | D1 | test-writer |
| 8 | 3 | 6 | 0 | 0 | docs | main session or implementer |
| 9 | 3 | 4 | 0 | 0 | docs | dispatcher |

Slice map: Steps 1-2 first (contract for Steps 3 and 6). Pairs: Step 4 (new test file) with Step 5 (PWM edits); Step 7 (new test file)
with Step 8 (docs). Steps 3, 5, 6 edit different members of `PersistentWorkspaceManager.cs` and run in sequence.

## Steps

### Step 1 - Kernel lock-root members and their tests
- Done: e8f894c87
- Files: `RoslynSentinel.Engines.Core.Workspace/WorkspaceKernel.cs`, `RoslynSentinel.Tests.Common/WorkspaceKernelTests.cs`
- Depends on: none
- Effect: text-neutral (new members, no callers yet)
- Change: add to `WorkspaceKernel`: `public string? SolutionPath { get; set; }`; `internal string? TestSolutionRoot { get; set; }`;
  `internal CrossProcessWriteLockOptions WriteLockOptions { get; set; } = new();`; `public string? SolutionRoot()` with the exact
  body of `PersistentWorkspaceManager.GetSolutionRoot` but reading `Solution?.FilePath ?? SolutionPath`;
  `internal string? WriteLockRoot() => TestSolutionRoot ?? SolutionRoot();`. Add the two kernel tests from the test table
  (`WriteLockRoot_PrecedenceIsTestRootThenSolutionFileThenSolutionPath`, `WriteLockRoot_NoSolutionAndNoPath_IsNull`; the Throws test is
  Step 2). Fixture: `new WorkspaceKernel(NullLogger.Instance)` (the existing tests' `RecordingLogger` is a private nested class); a solution that
  carries a file path is built with `new AdhocWorkspace().AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), filePath: <abs .sln path>))`
  and published with `kernel.PublishForTest(solution)` (precedent `FoldPendingGuardTests`, `SolutionInfo.Create(..., filePath:)`).
  The precedence test asserts the three states in turn: only `SolutionPath` set; solution file path published as well; `TestSolutionRoot` set as well.
- Done when: `Build` 0 errors; `RunTest` on `WorkspaceKernelTests` passes including the two new tests.
- Defaults: members are added beside the existing ones; XML summary on each; a doubt about the null case follows the current PWM body (RESCOPE if it conflicts).
- Effort: S

### Step 2 - Route the scope and PWM through the kernel's lock root
- Done: 0e7e547ed
- Files: `RoslynSentinel.Engines.Core.Workspace/WorkspaceKernel.cs`, `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`, `RoslynSentinel.Tests.Common/WorkspaceKernelTests.cs`
- Depends on: Step 1
- Effect: text-neutral
- Change: (a) `WorkspaceWriteScope.AcquireOsLockAsync` becomes `(WriteLockHolder holder, TimeSpan wait, CancellationToken cancellationToken)`;
  it reads `_owner.WriteLockRoot()` and, after its existing disposed and already-held checks, throws `InvalidOperationException` when that is
  null (callers guard on null first, as today). Accepted nuance: the root is now read twice (guard, then scope) instead of once; both reads
  happen with the kernel lock held, so a concurrent change of `SolutionPath` or `TestSolutionRoot` is not a realistic race.
  (b) PWM: `SolutionPath` becomes a property forwarding to `_kernel.SolutionPath`; `GetSolutionRoot()` returns `_kernel.SolutionRoot()`;
  `SetTestSolutionRoot` sets `_kernel.TestSolutionRoot`; `WriteLockOptions` forwards to `_kernel.WriteLockOptions`; delete the field
  `_testSolutionRoot` and the method `WriteLockRoot()`. (c) The three callers (`OnDebounceTimerElapsed`, `AcquireFoldOnReadLockAsync`,
  `ApplyProposedChangesCoreAsync`) use `_kernel.WriteLockRoot()` for their null guard and drop the root argument of `AcquireOsLockAsync`.
  (d) The two existing kernel tests that call `AcquireOsLockAsync(root, ...)` set `kernel.TestSolutionRoot = root` and call the new
  signature; add `AcquireOsLockAsync_NoLockRoot_Throws`.
- Done when: `Build` 0 errors; `RunTest` passes for `WorkspaceKernelTests`, `CrossProcessWriteLockChokepointTests`, `FoldOnReadTests`
  (project `RoslynSentinel.Tests.Common`) and `DebounceFoldWriteLockTests` (project `RoslynSentinel.Tests`). The several tests that set
  `SolutionPath` on a real PWM (about 8 in Engines.Advanced and Asyncify tests) pin the forwarder; they are not edited.
- Defaults: leave `// TODO: kernel SolutionFilePath() would replace this hand-written CurrentSolution?.FilePath ?? SolutionPath` at the two PWM sites
  that still write that expression, in `ApplyProposedChangesCoreAsync` and `CheckFoldPendingAsync` (P6b or P7); all PWM forwarders keep their current accessibility; `Search(mode: references, includeTests: true)` on `AcquireOsLockAsync` (3 production sites in PWM
  plus 2 in `WorkspaceKernelTests`) is the completeness check; `SetTestSolutionRoot` keeps its 12 test callers through the forwarder; nothing outside PWM and `WorkspaceKernelTests` changes.
- Effort: M

### Step 3 - SolutionReader
- Done: dde97644a
- Files: `RoslynSentinel.Engines.Core.Workspace/SolutionReader.cs` (new), `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`
- Depends on: Step 2 (the reader uses `WorkspaceKernel.SolutionRoot()`, which reads `kernel.SolutionPath`; only Step 2 makes PWM write through to it)
- Effect: text-neutral
- Change: create `internal sealed class SolutionReader(WorkspaceKernel kernel, WorkspaceLoadTracker loadTracker)` with
  `public TimeSpan DefaultLoadTimeout { get; set; } = SolutionLoadWait.DefaultTimeout;` and the bodies of `GetCurrentSolutionAsync`,
  `GetSolutionAsync`, `GetDocumentTextAsync`, `GetDocumentAsync`, `GetDocumentsAsync` and `ResolveFromWire`, moved unchanged except that
  `_kernel` becomes `kernel`, `CurrentSolution` becomes `kernel.Solution`, PWM's `SolutionLoadStatus`/`WaitForLoadAsync`/`LoadState`/`LoadTracking`
  members become the same calls on `loadTracker` (PWM's members already forward there; a missing tracker member is a RESCOPE), and
  `GetSolutionRoot()` / `this.GetSolutionRoot()` becomes `kernel.SolutionRoot()`.
  In PWM: those six members become one-line forwards with identical signatures; `DefaultLoadTimeout` stays a public property whose getter and
  setter forward to the reader (`LoadSolutionAsync` and test factories use it); add `_reader`, created in the constructor right after
  `_loadTracker` and before the `SymbolResolver`; change the resolver line to `new SymbolResolver(ct => _reader.GetSolutionAsync(ReadSource.Committed, ct))`.
- Done when: `Build` 0 errors; `RunTest` passes for `SolutionLoadStatusTests`, `WorkspaceReloadTrackingTests`, `PersistentWorkspaceManagerApiSnapshotTests`
  (project `RoslynSentinel.Tests`) and `LoadSolutionWaitTests` (project `RoslynSentinel.Tests.Services.Basic`).
- Defaults: ties go to keeping the PWM member (forwarder); `DocumentLookup` stays in Common; `ResolveFromWire`'s synchronous wait is not changed.
- Effort: M

### Step 4 - SolutionReader tests
- Done: a9080df99
- Files: `RoslynSentinel.Tests.Common/SolutionReaderTests.cs` (new)
- Depends on: Step 3. Pairs with: Step 5 (disjoint files; the dispatcher builds once).
- Effect: text-neutral
- Change: add the three `SolutionReaderTests` rows from the test table over `new WorkspaceKernel(NullLogger.Instance)`, published with
  `kernel.PublishForTest(solution)`, and `new WorkspaceLoadTracker(kernel)`. For the document-text row the solution is
  `new AdhocWorkspace().AddSolution(SolutionInfo.Create(id, VersionStamp.Create(), filePath: <abs .sln path>))`, a project, and a document added
  with an absolute file path (`AddDocument(name, text, null, absPath)`), looked up with `new FilePathWrapper(absPath)` (the lookup matches on
  `GetDocumentIdsWithFilePath`). For the `ResolveFromWire` row use the solution's file path (or `kernel.SolutionPath`) and a relative wire path.
- Done when: `Build` 0 errors (verified at the single build the dispatcher runs for this pair); the three tests pass.
- Defaults: assert on returned values, never message text; NUnit 5, await async asserts.
- Effort: S

### Step 5 - WorkspaceStartupMaintenance
- Done: f7b367943
- Files: `RoslynSentinel.Engines.Core.Workspace/WorkspaceStartupMaintenance.cs` (new), `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`
- Depends on: sequenced after Step 3 (same file, and both edit the PWM constructor); no code dependency
- Effect: text-neutral
- Change: create `internal sealed class WorkspaceStartupMaintenance(ILogger<IWorkspaceManager> logger, SentinelConfiguration? analyzerRuleConfig, EditAttributionState editAttribution)`
  with internal methods `SweepLargeResultsInBackground(string? solutionRoot)`, `SweepRuntimeStateInBackground(string? solutionRoot)`,
  `AttachAnalyzerRuleStore(string? solutionRoot)`, `SeedEditEffectsInBackground(string? solutionRoot)`: bodies moved unchanged from PWM
  (`_logger` -> `logger`, `_analyzerRuleConfig` -> `analyzerRuleConfig`, `_editAttribution.EditEffects` -> `editAttribution.EditEffects`).
  In PWM: delete the four private methods, add `_startupMaintenance` created in the constructor body right after `_analyzerRuleConfig` is
  assigned (`_editAttribution` is a field initializer and already exists), and change only the call target of the four calls in
  `LoadSolutionAsync` (same order, same `GetSolutionRoot()` argument); the `_warmup.OnSolutionLoaded` statement and the comments between
  them stay where they are. Remove the `TODO: P6 - seeding moves with the reload logic out of PWM` marker (done). The XML comments of the
  four methods move with them.
- Done when: `Build` 0 errors; `RunTest` passes for `AnalyzerRuleStoreWorkspaceLoadTests` (`RoslynSentinel.Tests.Common`),
  `LargeResultLoadSweepTests` and `EditEffectSolutionSwitchTests` (`RoslynSentinel.Tests`).
- Defaults: keep method names (text-neutral); the exact type name of the edit-attribution state is whatever `_editAttribution` is declared as.
- Effort: M

### Step 6 - DocumentFolder
- Done: af67b4ede
- Files: `RoslynSentinel.Engines.Core.Workspace/DocumentFolder.cs` (new), `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`
- Depends on: Step 2 (kernel lock root), Step 5 (sequence on the shared file)
- Effect: text-neutral
- Change: create `internal sealed class DocumentFolder(WorkspaceKernel kernel, PendingFoldQueue pendingFolds, WorkspaceLoadTracker loadTracker, FileBaseline fileBaseline, Func<bool> isWatcherOverflowed, ILogger<IWorkspaceManager> logger)`
  holding the bodies of `SyncFileFromDiskIfStaleAsync`, `FlushPendingFoldsAsync`, `RemoveDocumentByPathAsync`, `ApplyInMemoryDocumentUpdatesAsync`
  (internal, keeps its `WorkspaceWriteScope` first parameter), `RecordFoldedDocumentBaseline` (private) and `AcquireFoldOnReadLockAsync` (private),
  moved unchanged except: `_kernel` -> `kernel`, `CurrentSolution` -> `kernel.Solution`, `_watcherOverflowed` -> `isWatcherOverflowed()`,
  `_kernel.WriteLockRoot()` (after Step 2) -> `kernel.WriteLockRoot()`, `WriteLockOptions` (PWM forwarder) -> `kernel.WriteLockOptions`, `_pendingFolds`, `_loadTracker`,
  `_fileBaseline`, `_logger` -> the constructor parameters. In PWM: `SyncFileFromDiskIfStaleAsync`, `FlushPendingFoldsAsync` and
  `RemoveDocumentByPathAsync` become one-line forwards (identical signatures); `ApplyInMemoryDocumentUpdatesAsync` stays as an internal
  one-line forward (the chokepoint, `OnDebounceTimerElapsed`, `CheckFoldPendingAsync` and `WorkspaceDebounceReloadTests` call it);
  `ApplyDocumentUpdatesForTestAsync` and `PostWriteFoldOverride` are untouched except that the forward is used; add `_folder`
  created in the constructor body right after `_loadTracker` is assigned (`_kernel` is assigned just above it; `_pendingFolds` and `_fileBaseline` are field initializers),
  with `() => _watcherOverflowed`; put `// TODO: P6 - replace the Func<bool> with the watcher helper's HasPendingOverflow when the watcher plan
  lands` at that argument. The lock-rule comment blocks above the moved bodies move with them; the PWM forwarders keep a one-line summary.
  Retarget the `_failedChangesCache` marker `TODO: P6` to `TODO: P7`.
- Done when: `Build` 0 errors; `RunTest` passes for `FoldOnReadTests`, `FoldPendingGuardTests`, `StaleReadGuardTests`,
  `WorkspaceWatcherFoldTests` (`RoslynSentinel.Tests.Common`), `WorkspaceBuildConfigAndFoldTests`, `WorkspaceDebounceReloadTests`,
  `PersistentWorkspaceManagerLinkedFileTests`, `PersistentWorkspaceManagerApiSnapshotTests` (`RoslynSentinel.Tests`; a class that lives in
  another project is run in that project: `Search(mode: symbol)` finds it).
- Defaults: if a moved body uses a member not listed (for example a static helper), reference it directly (statics move nothing); a
  PWM instance member needed by a moved body that is neither listed nor on the kernel is a RESCOPE, not an extra constructor parameter.
- Effort: M (senior lane: about 280 lines, hand-authored)

### Step 7 - DocumentFolder tests
- Done: a73eb6ae2
- Files: `RoslynSentinel.Tests.Common/DocumentFolderTests.cs` (new)
- Depends on: Step 6. Pairs with: Step 8 (docs).
- Effect: text-neutral
- Change: add the two `DocumentFolderTests` rows. Fixture: `new WorkspaceKernel(NullLogger.Instance)`, `new PendingFoldQueue()`,
  `new WorkspaceLoadTracker(kernel)`, `new FileBaseline()`, logger `NullLogger<IWorkspaceManager>.Instance`. Row 1 publishes an in-memory solution
  (`kernel.PublishForTest`) and passes `() => true`; row 2 publishes nothing and passes `() => false`. Each enqueues one key built with
  `PathKeys.Of(<absolute path>)` (the path need not exist: the flush returns before reading it), calls `FlushPendingFoldsAsync`, and asserts
  `Snapshot().Count == 1` and `Contains(key)` on the queue.
- Done when: `Build` 0 errors (verified at the single build the dispatcher runs for this pair); both tests pass.
- Defaults: no disk writes.
- Effort: S

### Step 8 - Docs
- Done: 2234a08bb
- Files: `docs/current/proposals/proposal_pwm_composition_facade.md`, `docs/current/references/reference_architecture_map.md`, `docs/current/references/reference_file_watcher_and_drift_detection.md`
- Depends on: Step 6. Pairs with: Step 7.
- Effect: text-neutral
- Change: edit the current text of each doc (the P5 close already edited the proposal and the architecture map; read them first).
  Proposal: the Progress table gets a P6a row (done, this plan, commits through Step 6; Step 9 adds Step 7's) and P6b / watcher rows (open); in
  the P6 paragraph: the swap stays out of the kernel (a primitive only; the swap itself belongs to the P6b open-and-swap helper),
  `_failedChangesCache` is P7, `SolutionReader` is thin and built here, the P6 line ranges (`2009-2197`, `927-1245`, `1277-1541`) removed; in "Helper rules":
  the reflection sites on `_knownFileHashes` and `_foldRefusedFiles` are gone (P4), the remaining sites are `OnDebounceTimerElapsed` and
  `ReloadWorkspaceFromDiskAsync`; in "Cost / risk": the ratchet keys `FirstMatchRatchetTests.cs:150` and `PathComparisonRatchetTests.cs:207` do not
  exist (only `WhitespaceRatchetTests` keys `ApplyProposedChangesCoreAsync`); open question 6 is answered (warm-up does not re-enter PWM,
  verified 2026-12-22). Architecture map: the PWM description and helper list gain `SolutionReader`, `WorkspaceStartupMaintenance`,
  `DocumentFolder` and the kernel's lock-root state. Watcher reference: its helper and field table and the fold-on-read section name
  `DocumentFolder` for the moved members.
- Done when: every symbol the three docs name as moved exists (`Search(mode: symbol)`); a text search of the proposal for `2009-2197`,
  `927-1245`, `1277-1541`, `FirstMatchRatchetTests.cs:150`, `PathComparisonRatchetTests.cs:207`, `CreateFileDeleteFileTests.cs:494`,
  `FoldPendingGuardTests.cs:393` and `_knownFileHashes` in the "Helper rules" reflection bullet finds nothing; no line numbers added.
- Defaults: change only statements this plan made false; ASCII only. The watcher plan's docs step edits the architecture map and the watcher
  reference too: whichever step runs second re-reads the file and edits the current text, never overwrites it.
- Effort: S

### Step 9 - Verification gates and bookkeeping (dispatcher)
- Done: (this commit)
- Files: `docs/current/TODO.md`, `docs/current/INBOX.md`, `docs/current/proposals/proposal_pwm_composition_facade.md`
- Depends on: Steps 1-8
- Effect: text-neutral
- Change: run `Build`; run `RunTest` on `RoslynSentinel.Tests.Ratchets` (whole project) and the classes named in Steps 2-7; confirm the PWM line
  count is at most 2800 (`(Get-Content RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs).Count`; HEAD 7b6039dae has 3169, the
  estimate is about 500 lines fewer, 2800 leaves slack for forwarders); `Search(mode: text, query: "TODO: P6")` over PWM lists only watcher,
  debounce, loader and load-error markers (the marker at the EditEffects clear in `LoadSolutionAsync` and the new `Func<bool>` marker
  from Step 6 are expected survivors); update the `TODO.md` PWM split follow-ups entry (P6a done, P6b and watcher open); in `INBOX.md` re-cite
  without a line number the entry that cites `PersistentWorkspaceManager.cs:127`, reword the entry that calls `_failedChangesCache` a P6 state
  holder (now P7), and add Step 7's commit hash to the proposal Progress row.
- Done when: all of the above pass; baseline 0 failures. `INBOX.md` is a shared append file (another session may have uncommitted lines): edit the
  current file, never assume it is clean, and if another session has uncommitted lines in it, stage only this plan's lines
  (`Git(operation: stage, paths: ..., lineRange` or `hunkIds)`) before committing.
- Defaults: a failing ratchet is fixed in the new file (not baselined) unless the rule is wrong for it; then RESCOPE.
- Effort: S

## Out of scope
- P6b: `SolutionLoader`, the open-and-swap helper, `ReloadCoordinator`, `_workspaceLoadErrors`, the debounce and retry state.
- The watcher helper (its own plan), P7 (write chokepoint, `_failedChangesCache`), lock-free reads, new role interfaces,
  retiring `_internalChanges`, a file-system seam, shrinking `FakeWorkspaceManager`.

## Risks and open decisions
- No open owner questions.
- `DocumentFolder` reads `_watcherOverflowed` through a `Func<bool>`: a migration slice (helper rule: shared state by delegate only until
  the owner exists). The watcher session was told it needs a non-destructive overflow peek.
- Steps 3, 5 and 6 are sized from the explorer's line ranges; if a moved body needs a PWM member beyond the listed dependencies, the
  step is a RESCOPE and the missing dependency becomes a constructor parameter in a follow-up edit (never a `PersistentWorkspaceManager` reference).
- `ResolveFromWire` has many callers; it stays a PWM forwarder, so none change.
- Not covered by a new test (accepted, text-neutral moves with existing pins): `WorkspaceStartupMaintenance` (pinned through
  `LoadSolutionAsync` by `AnalyzerRuleStoreWorkspaceLoadTests`, `LargeResultLoadSweepTests`, `EditEffectSolutionSwitchTests`), the `WriteLockOptions`
  forwarding (pinned by `CrossProcessWriteLockChokepointTests`, about 12 assignments), and `SolutionPath` reaching `SolutionRoot()` (pinned by
  the tests that set `SolutionPath` on a real PWM).
- Deviations from the proposal text and the intent that Step 8 and this log record: `_failedChangesCache` goes to P7, not P6; the swap is not a
  kernel operation; the kernel holds the lock-root state; `WorkspaceStartupMaintenance` is separated from `SolutionLoader` (clean cut); PWM shrinks
  by about 500 lines here, the rest of the roughly 1,500 aim comes with P6b and the watcher plan; reflection seams on helpers belong to P6b and the watcher plan.
  The owner accepts or rejects these in the final direction check before APPROVED.
