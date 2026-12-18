# Plan: Regression tests for the two untested P0 fixes in PersistentWorkspaceManager, and close out P0 in the proposal

**Status:** IMPLEMENTED 2026-12-17. Steps 1-3 a6d57e81f, 1213315c3, c7a831b9b; Step 4 in the closing commit. Two test seams in PersistentWorkspaceManager plus regression tests for the debounce-queue race and the throwing lease dispose, and a P0 close-out in the proposal.

**Part of:** [PWM composition facade proposal](../../proposals/proposal_pwm_composition_facade.md), phase P0 (defect fixes).

## Problem

Phase P0 of the proposal says to fix five defects found on 2026-11-30 before restructuring PWM. Grounding on
2026-12-17 found they were all fixed on 2026-12-07 by commit `68648939e` ("Fix workspace manager external-change, lock
release and reload defects", recorded in `CLOSED.md:1137`); the proposal was never updated. Of the five, three have
a regression test (BOM refresh, delete-fold baseline, rename old path: `WorkspaceWatcherFoldTests`). Two do not:

- **D4** (debounce `_pendingChanges` snapshot-then-clear race): the handler (`OnDebounceTimerElapsed`) now removes only
  the snapshotted keys, but no test pins that an entry added between the snapshot and the removal survives. The
  proposal required a failing test first for this hypothesis; the fix landed without one.
- **D5** (chokepoint `finally` releasing locks unnested): `CrossProcessWriteLockChokepointTests.WriteFaultsAfterLockAcquired_BothLocksAreReleased`
  proves release when the write faults, not when `WriteLockLease.DisposeAsync` throws, which is the case the fix targets
  (the lease's `FileStream.DisposeAsync` in `CrossProcessWriteLock.cs` is unguarded).

## Original intent

- **Goal:** pin the two fixed defects with regression tests, and make the proposal and the watcher reference doc
  truthful about P0, so later phases (P1-P7) start from a verified base.
- **Hard requirements:** each new test fails when its fix is reverted (shown once by a throwaway mutation, not
  committed); no behaviour change in PWM beyond two test seams; Build 0 errors; touched fixtures green; ratchet tests
  green.
- **Aims:** keep the seams minimal and in the style of the existing `*ForTest` members.
- **Non-goals:** any restructuring (kernel, helpers, lock API: P3); guarding `CrossProcessWriteLock` dispose;
  closing the remaining D1/D2 gaps the explorer listed (BOM refresh only for files found by the pre-image read;
  non-`.cs` delete-fold); a `FlushPendingFoldsAsync` race test.
- **Why:** the proposal's P0 text is stale and two fixes have no test, so a later move (P4 `PendingFoldQueue`, P3
  nested lock scopes) could silently reintroduce them.
- **Parent target state:** PWM becomes a facade composing named roles ([proposal](../../proposals/proposal_pwm_composition_facade.md)); this plan is not part of that restructuring, only its precondition.

## Decision

- 2026-12-17, owner: P0 as written is obsolete (all five defects fixed in `68648939e`); close it out in the proposal
  and also write this small plan (two test seams in PWM plus two tests) for D4 and D5 (chosen over "mark done, no plan").
  Owner-accepted by that choice: the plan adds two `internal` test seams to production code; the seams, reflection,
  docs scope and the other defaults below are implementer defaults within it.
- 2026-12-17, implementer default: **seams, not reflection on fields.** D4 gets `internal Action? AfterPendingSnapshotForTest`
  invoked in `OnDebounceTimerElapsed` right after `_pendingChanges.Keys.ToList()`; D5 gets
  `internal Action? AfterWriteLeaseDisposeForTest` invoked in the chokepoint `finally` right after
  `writeLease.DisposeAsync()`, inside the same `try` whose inner `finally` releases `_solutionLock`. Both follow the
  existing `AfterWriteLockAcquiredForTest` pattern (`PersistentWorkspaceManager.cs:425`). A hook that throws after a real
  dispose is a faithful stand-in for a dispose that throws, and leaves the OS lock genuinely released.
- 2026-12-17, implementer default: **D4 test drives the private `OnDebounceTimerElapsed` by reflection** (precedent:
  `WorkspaceDebounceReloadTests` reflects on `ReloadWorkspaceFromDiskAsync`), with a manager from
  `TestEngines.PersistentWorkspaceManager` and `SetTestSolution`. The handler is `async void` but with a free
  `_solutionLock` it runs synchronously (a completed `WaitAsync` continues inline), so the assertion can follow the
  call; the mutation check in Step 2 confirms the test is deterministic.
- 2026-12-17, implementer default: **the `FlushPendingFoldsAsync` snapshot (same pattern) gets no hook and no test**
  (low likelihood: it re-adds on failure; the fix there was the same loop). If it bites, add the same hook.
- 2026-12-17, implementer default: **no new test files.** D4 goes in `WorkspaceWatcherFoldTests` (Tests.Common), D5 in
  `CrossProcessWriteLockChokepointTests` (Tests.Common); both already build a real PWM over an `AdhocWorkspace` and are
  on the `RealWorkspaceManagerRatchetTests` allowlist.
- 2026-12-17, implementer default: **docs scope** is the proposal's P0 text, Status line, Motivation item 6, Sequencing
  bullet and Related line, plus the three passages of `reference_file_watcher_and_drift_detection.md` that the fixes made
  stale (rename handling, BOM refresh at write, debounce drains only snapshotted keys). The proposal's other stale line
  anchors and the `Common/` path belong to the phase that re-grounds them.

- 2026-12-17, Readiness (plan-design): independent review at f6cff1e49 found no blocking item; its findings (reflection
  argument array, first-write-completes note, `WaitAsync` timeout in Step 3, mutation wording, the missing BOM and
  `NOT covered` doc passages, Step 4 dependency, fixture-weight line) were fixed in the plan and not re-reviewed (a
  second round costs more than these text fixes catch). Unverified hypotheses left to the implementer, each with a
  stated RESCOPE route: the second write after a completed first write clears every guard (Step 3).

### Design review (checklist)

1 named types: pass (no new types; two `Action?` properties). 2 one definition: pass (no shared values). 3 reuse: the
`*ForTest` seam pattern and both fixtures reused. 4 placement/size: PWM is 3,580 lines (over 1500); the seams must sit
in the class because the snapshot and the lease are private to `OnDebounceTimerElapsed` and the chokepoint; no plan
is splitting it (`plan_split_persistent_workspace_manager` is closed; TODO.md:57 follow-ups are undesigned; the proposal's
later phases move these members unchanged). 5 blast radius: two new members, no callers outside tests; the chokepoint
hot-path cost is one null check on an `Action?` per write (the same cost class as `AfterWriteLockAcquiredForTest`). 6, 13,
15: n/a. 7 simplest: do nothing but mark P0 done (owner chose to add the tests); the seams are the smallest way to make
two nanosecond-window cases deterministic. 8-11: see the test table; in-process, no text asserts. 12: Steps 2 and 3 are
independent and pair; Step 1 comes first.

## Execution rules

Run mode: Batched (owner ruling 2026-12-17, replacing the plan's Direct so the owner can design the next phase in the same chat meanwhile): one batch of Steps 1-3 for an orchestrator, Step 4 (Markdown) by the main session after Steps 2-3.

- One `Build`/`RunTest` at a time. Run only the filtered fixtures named in the steps (no solution-wide run).
- Production C# edits and tests go through the MCP tools (`Member`, `ReplaceSnippet`); Markdown through Edit.
- Ratchets: the edits add no raw formatter call; `WhitespaceRatchetTests.cs:31` keys
  `PersistentWorkspaceManager.cs::ApplyProposedChangesCoreAsync` = 1; run `WhitespaceRatchetTests` after Step 1.
- Overlap: no peer session owns PWM (git status clean 2026-12-17); the baseline is the HEAD at plan start.

| Step | Files | Edits | Call sites | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | PersistentWorkspaceManager.cs | 4 (2 props, 2 invokes) | 0 | Engines.Core.Workspace | implementer |
| 2 | WorkspaceWatcherFoldTests.cs | 1 test | 0 | Tests.Common | implementer / test-writer |
| 3 | CrossProcessWriteLockChokepointTests.cs | 1 test | 0 | Tests.Common | implementer / test-writer |
| 4 | proposal, reference doc (Markdown) | ~9 | 0 | docs | main session (after Steps 2-3) |

## Steps

### Step 1 - Add the two test seams to PersistentWorkspaceManager
- Done: a6d57e81f
- Files: `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`
- Depends on: none
- Effect: text-neutral (no behaviour change; two `internal` members that are null in production).
- Change: next to `AfterWriteLockAcquiredForTest` (line ~425; same multi-line `{ get; set; }` layout) add
  `internal Action? AfterPendingSnapshotForTest` and `internal Action? AfterWriteLeaseDisposeForTest`, each with a one-line
  "Test-only fault injection" comment saying where it runs. In `OnDebounceTimerElapsed`, call
  `AfterPendingSnapshotForTest?.Invoke();` on the line after `changes = _pendingChanges.Keys.ToList();` and before the
  removal loop. In `ApplyProposedChangesCoreAsync`'s outer `finally`, inside the INNER `try` (the one whose own `finally`
  runs `_solutionLock.Release()`) and after the `if (writeLease is not null) { await writeLease.DisposeAsync(); }`
  block, add `AfterWriteLeaseDisposeForTest?.Invoke();` so that a throw still reaches that `Release()`. A throw there
  skips the foldFailed and needsFullReload reloads that follow; that equals a throwing dispose today and is harmless in the test
  (`_workspace` is null).
- Done when: Build 0 errors; `WhitespaceRatchetTests` green; `CrossProcessWriteLockChokepointTests` and `WorkspaceWatcherFoldTests` still green.
- Defaults: names exactly as above; no hook in `FlushPendingFoldsAsync`; anything else is a RESCOPE.
- Effort: S

### Step 2 - Test D4: an entry queued between snapshot and removal survives the debounce handler
- Done: 1213315c3 (mutation check: red with Clear(), green restored)
- Files: `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs`
- Depends on: Step 1. Pairs with: Step 3.
- Effect: text-neutral (test only).
- Change: add `DebounceHandler_PathQueuedAfterSnapshot_StaysQueued`. Build a manager with `NewManager(file, Original)`;
  `AddPendingChangeForTest(snapshotted)`; set `AfterPendingSnapshotForTest = () => manager.AddPendingChangeForTest(late)`;
  invoke `OnDebounceTimerElapsed` by reflection (`GetMethod("OnDebounceTimerElapsed", BindingFlags.NonPublic | BindingFlags.Instance)`,
  `Invoke(manager, new object?[] { null })`; a bare `null` argument array throws `TargetParameterCountException`); assert
  `IsPendingChangeForTest(late)` is true and `IsPendingChangeForTest(snapshotted)` is false. Use two distinct `.cs` paths
  under a temp dir (they need not exist). Comment why reflection is used (private timer callback; the nearest precedent is
  `WorkspaceDebounceReloadTests` in `RoslynSentinel.Tests`, which reflects on `ReloadWorkspaceFromDiskAsync`).
  Why it is synchronous (checked in review): `SetTestSolution` leaves `_workspace` null, `_solutionLock` is a free
  `SemaphoreSlim`, and nothing awaits between `WaitAsync` and the `_workspace == null` return.
- Done when: the test passes. Mutation check, reported in the step's result and not committed: temporarily replace the removal
  loop in `OnDebounceTimerElapsed` with `_pendingChanges.Clear();`, confirm the test fails on the `late` assertion, restore the loop, confirm green.
- Defaults: if the assertion races (the handler did not complete synchronously), add no further hook; report RESCOPE with the observed behaviour.
- Effort: S

### Step 3 - Test D5: a throwing write-lease dispose still releases both locks
- Done: c7a831b9b (mutation check: red with TimeoutException, green restored)
- Files: `RoslynSentinel.Tests.Common/CrossProcessWriteLockChokepointTests.cs`
- Depends on: Step 1. Pairs with: Step 2.
- Effect: text-neutral (test only).
- Change: add `LeaseDisposeThrows_SolutionLockAndOsLockAreReleased`, modelled on `WriteFaultsAfterLockAcquired_BothLocksAreReleased`
  (same `NewTempDir`, `NewManager`, `SetTestSolutionRoot`, `WriteLockOptions`, `AsAgent`, `[CancelAfter(30000)]`): set
  `AfterWriteLeaseDisposeForTest = () => throw new InvalidOperationException("injected dispose fault")`, assert the first
  `ApplyProposedChangesAsync` throws `InvalidOperationException` (via `Assert.ThatAsync`), clear the hook, then a second
  write succeeds (`IsError` false, file contains the second edit). Unlike the sibling test, the FIRST write completes
  before the hook throws (disk and memory hold the first edit), so the second edit replaces the first edit's text. Await
  the second call with `.WaitAsync(TimeSpan.FromSeconds(10))`: the call takes no token, so `[CancelAfter]` alone would not
  end a hang on a leaked `_solutionLock`; a leaked OS lock returns `WriteLockBusy` instead.
- Done when: the test passes. Mutation check, reported and not committed: temporarily replace the inner `try { ... } finally { Release(); }`
  with the plain sequence "dispose, hook, `_solutionLock.Release()`" (no `finally`), confirm the test fails (`TimeoutException`),
  restore, confirm green.
- Defaults: assert structured fields only (`IsError`, exception type, file text), no `.Message` (`docs/known-long-message-pins.txt:95` pins this file at 2).
- Effort: S

### Step 4 - Close out P0 in the proposal and fix the stale reference passages
- Done: closing commit (the one with the Closes trailer)
- Files: `docs/current/proposals/proposal_pwm_composition_facade.md`, `docs/current/references/reference_file_watcher_and_drift_detection.md`
- Depends on: Steps 2 and 3 (it names their tests).
- Effect: text-neutral (docs).
- Change: proposal: Status line gains "P0: DONE 2026-12-07 (commit 68648939e, `CLOSED.md:1137`); regression tests by plans/plan_pwm_p0_regression_tests.md"; the P0 paragraph becomes a short done note; Motivation
  item 6 is rewritten in the past tense with the commit (cite `CLOSED.md:1137-1138`); the Sequencing bullet (line ~243, the one
  non-P0 edit, because P0's own "not blocked" claim rests on it) states `plan_split_persistent_workspace_manager.md` is closed
  (IMPLEMENTED 2026-11-30, `plans/closed/`); the Related INBOX line (~258) is replaced by the commit. Reference doc, four passages:
  (a) lines ~36-37, rename handling (the old path is queued and folded as a delete, which drops its baseline); (b) line ~42, the
  debounce drain (removes only the snapshotted keys, entries added meanwhile stay queued); (c) ADD one sentence in the write
  section: BOM state is re-read from disk before a chokepoint write, and a BOM-only external change is still not reported as drift
  (the hash gate is BOM-blind, by design); (d) lines ~232-233, "NOT covered: release when the write loop itself throws (a
  `// TODO` in the `finally`...)": the TODO is gone and `WriteFaultsAfterLockAcquired_BothLocksAreReleased` plus the Step 3 test
  cover it. Re-read `OnFileSystemChanged`, `OnDebounceTimerElapsed` and the chokepoint before editing; leave other passages alone;
  update its Status date.
- Done when: both docs state the current behaviour; every claim cites a symbol that exists (checked with `Search`).
- Defaults: ASCII only; do not touch the other stale anchors in the proposal (phases re-ground them).
- Effort: S

## Test table

| Test | Layer | Behaviour | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- | --- |
| `WorkspaceWatcherFoldTests.DebounceHandler_PathQueuedAfterSnapshot_StaysQueued` | engine | the debounce handler removes only snapshotted keys | `AdhocWorkspace` + `TestEngines.PersistentWorkspaceManager`, no load, `AfterPendingSnapshotForTest` | `IsPendingChangeForTest(late)` true; `IsPendingChangeForTest(snapshotted)` false | passes; fails when the removal loop is replaced by `Clear()` |
| `CrossProcessWriteLockChokepointTests.LeaseDisposeThrows_SolutionLockAndOsLockAreReleased` | engine | a throw after the lease dispose still releases `_solutionLock` and leaves no OS lock | as the existing test in the file, plus `AfterWriteLeaseDisposeForTest` | first call throws `InvalidOperationException`; second write `IsError` false and file text updated | passes within `CancelAfter`; fails (hangs or `WriteLockBusy`) when the inner `try`/`finally` is removed |

Fixture weight: both tests construct a real `PersistentWorkspaceManager` (over an in-memory `AdhocWorkspace`, no MSBuild load, no
watcher); that is justified because the behaviour under test is PWM's own private handler and chokepoint, so `FakeWorkspaceManager`
cannot stand in. Real temp files only for the D5 write (as its sibling tests). Tests asserting the old
behaviour of changed members: none (the seams are new and null in production).

## Out of scope

- Restructuring PWM (proposal P1-P7); guarding `CrossProcessWriteLock` dispose; the remaining D1/D2 gaps; a `FlushPendingFoldsAsync` race test; the proposal's other stale anchors and the `Common/` path.

## Risks and open decisions

None open. Residual risk: the D4 test relies on `OnDebounceTimerElapsed` completing synchronously when `_solutionLock` is free; Step 2 states the RESCOPE route if it does not.
