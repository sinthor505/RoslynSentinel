# Plan: PWM P4 - state helpers (DriftList, PendingFoldQueue, WorkspaceLoadTracker, FileBaseline, one path key)

**Status:** IMPLEMENTED 2026-12-21. 9e79f22e6, 3734e91b2, f2de86996, bfe54033e, 3bf291d25, 441751417, f2ccbeeb1, 8dc53410a, f2e1affd3, 3a44e2f65, e7ed71a3e, 13783bb08; PWM 3395 -> 3187 lines. Moves the PWM change-tracking and load state into `DriftList`, `PendingFoldQueue`, `WorkspaceLoadTracker` and `FileBaseline` keyed by `FilePathWrapper`; 12 steps, Batched.

**Part of:** [proposal_pwm_composition_facade.md](../../proposals/proposal_pwm_composition_facade.md), phase P4 (state helpers). P1-P3 are done; P5-P7 are designed later, against the post-P4 code.

## Problem
`PersistentWorkspaceManager` (PWM, `RoslynSentinel.Engines.Core.Workspace`, one 3,396-line file) keeps its
change-tracking and load state as plain collections and fields with no boundary: `_knownFileHashes`,
`_knownFileBomPresence`, `_internalChanges`, `_pendingChanges`, `_externalChanges`, `_unfoldedFiles`,
`_foldRefusedFiles`, `_foldedAtUtc`, `_reloadFailure` and six load-counter fields, touched at about 80 sites. Seven
collections do five jobs; the same file is keyed three ways (`FilePathWrapper`, raw string with
`PathComparison.Comparer`, raw string with `OrdinalIgnoreCase`), which already causes a bug (`RegisterOwnWrites` stores a
hash under `C:\x\Foo.cs` for `C:/x/Foo.cs`, but its `ClearExternalFileChanges` compares the raw spelling and leaves the
drift entry); tests reflect on private fields. Source: P4 in the proposal; P3 gave the kernel these helpers read from.

## Original intent
<!-- DRAFT from the proposal; the owner confirmed scope (P4 only) on 2026-12-21. -->
- **Goal:** move the change-tracking and load state out of PWM into helpers that each own their fields and expose
  intention-named methods: `FileBaseline` (hash and BOM per path, plus the expected-write registry that is today
  `_internalChanges`), `PendingFoldQueue`, `DriftList`, `WorkspaceLoadTracker`, all keyed by one path type.
  (`ObservedHashLedger` was done in P2.)
- **Non-goals:** moving role interfaces off PWM (P5), the watcher, loader, reader, folder and reload helpers (P6), the
  write-chokepoint pipeline (P7), lock-free reads (parked), retiring `_internalChanges` (owner, Q2).
- **Hard requirements:** every step leaves a green build and passing tests; refusal codes and text unchanged; helpers own
  their fields outright; tests that reflect on private field names get an internal seam in the step that moves the field.
- **Aims:** echo-suppression characterization tests before anything moves; PWM shrinks toward the 300-500 line end state.
- **Why:** state with no boundary is why `MoveMember` and `ExtractClassWithForwarders` refuse these clusters and why PWM is
  about 3,400 lines.
- **Parent target state:** PWM is a facade holding the kernel and named role objects and implementing 4 interfaces
  (proposal, "End state"). P4 is an interim step: the helpers are internal fields; P5 adds the hub properties.

## Decision
- 2026-12-21 (owner, Q1): this session designs P4 only; P5-P7 wait for the post-P4 code.
- 2026-12-21 (owner, Q2): `_internalChanges` is moved unchanged into `FileBaseline` (record before write, 5 s window,
  content compare, prune), not retired. Why: no observed problem, and retiring it needs its own design (expiry, multiple
  writers); it stays a follow-up once the helper owns the state and the characterization tests exist.
- 2026-12-21 (owner, Q3): every helper is keyed by `FilePathWrapper` (reuse; canonical separators, case-insensitive).
  Public members still take and return strings. Fixes the `/` vs `\` mismatch between `RegisterOwnWrites` and
  `ClearExternalFileChanges`. Mechanism (decided and reported): no change to `Common`. `FilePathWrapper(path, validated: true)`
  already skips `File.Exists`; a key-only wrapper never reads `Validated`, so one internal static `PathKeys.Of(string)` in
  `Engines.Core.Workspace` is the single I/O-free route for the watcher and every string-to-key conversion in a loop or
  on the watcher thread (the implicit `string -> FilePathWrapper` conversion runs `File.Exists`; use it only where a
  wrapper is already at hand).
- 2026-12-21 (decided and reported, no question): one plan, `FileBaseline` last, build green after every step. No new
  public PWM property (P5 adds the hub properties); public members stay on PWM as forwarders, so the public-surface
  snapshot test stays green. Existing `*ForTest` members stay on PWM and forward; the reflection sites on the moved
  fields (4 on `_knownFileHashes`, 2 on `_foldRefusedFiles`) move to internal seams in the step that moves the field.
  Each helper is internally thread-safe (the watcher and `RegisterOwnWrites` run outside the kernel lock) and takes no
  scope parameter. `DriftList` becomes a lock-guarded set (`GetExternalFileChanges` already de-duplicates; `Clear(paths)`
  no longer drains and re-adds, so a concurrent reader cannot miss a kept entry). `PendingFoldQueue` becomes a set (its
  stored `DateTime` is never read) with a non-removing `Snapshot`, a `Remove` of exactly the snapshotted entries and a
  `Requeue`: `FlushPendingFoldsAsync` and `SyncFileFromDiskIfStaleAsync` snapshot, pass their guards and early returns, and
  remove only after they hold the fold lock; `OnDebounceTimerElapsed` removes right after the snapshot and its test hook
  (before the workspace-null return) and re-adds on failure (an atomic drain would change those orders). `FileBaseline` keeps hash and BOM as two maps behind one API (a delete removes the hash and keeps the
  BOM; the proposal's "one entry per path" is not kept for that reason). `RegisterOwnWrites` stays a PWM orchestration of
  baseline plus drift clear (the proposal's "one call" is not kept: it spans two helpers). The `_internalChanges` tuple value
  becomes a named record and the 5 s window a named `static readonly TimeSpan`. `WorkspaceLoadTracker` holds `_reloadFailure`,
  the three fold sets and the load counters (its own lock stays) and reads the kernel; the edge gate stays where it is
  (P5 moves `IEdgeGateLeaseSource` with `LoadTracking`). No `MoveMember` (it refuses these clusters; closed
  `plan_split_persistent_workspace_manager.md`, Q13): helpers are hand-authored with `CreateFile`, `Member` and
  `ReplaceSnippet`, routine tools on routine targets, so no probe row. Left for P6, each with a `// TODO:` and an
  `INBOX.md` line: `_failedChangesCache`, `_workspaceLoadErrors`, the watcher flags (`_watcherOverflowed`, `_watcherErrored`) and the
  debounce state (`_debounceRetryCount`, `_foldFailureReloadQueued`). The roughly 17 PWM-internal calls to the
  `RecordReloadFailure`/`ClearReloadFailure` forwarders stay (accepted: they keep PWM's size above the end state until P5/P6).
  No contract-skeleton step: the helpers are small independent types, each created with its body in the step that rewires
  PWM, and a test step follows its step instead of pairing with it. Steps 2 and 7 are behaviour-changing (the point of Q3) and
  come after Step 1's characterization tests.
- 2026-12-21 (decided and reported): behaviour changes in this plan, all toward the target state: (1) `/` and `\` spellings
  now match in the drift list, fold sets and baseline (Step 2, 7); (2) `GetExternalFileChanges()` returns canonical
  separators (Step 2); (3) `RecordReloadFailure`'s read-modify-write on `Attempts` becomes atomic (Step 7); (4) the
  `ClearExternalFileChanges(paths)` drain-and-re-add window disappears (Step 2). Proposal open question 4 (registry
  semantics) stays open for the retire follow-up; open question 8 (test seams) is answered: seams stay on PWM and forward.
- 2026-12-21 (design review): checklist 1 (no tuples: `ExpectedWrite` record, `IReadOnlyList<FilePathWrapper>`), 2 (`EchoWindow`
  replaces the three literal 5s: `TotalSeconds < 5` and two `AddSeconds(-5)`; `PathKeys.Of` single route), 3 (reuse
  `FilePathWrapper`, `PathComparison`, `WorkspaceFileContent`; pattern `ObservedHashLedger`), 4 (only new files in
  `Engines.Core.Workspace`; PWM only shrinks), 5 (no public surface change; next change to a state rule touches one helper;
  hot paths - the watcher handler and the chokepoint write loop - keep the same dictionary operations, one lock only in
  `DriftList` and the tracker, so no measurement is added), 6 (no text or wire change), 7 (simplest version = Q2 option A,
  mechanical moves; the enabling change is the characterization tests), 14 and 15 (interim toward the proposal's target;
  no generated lists added) pass. The reflection count is 6 field sites, not 7 (the proposal's 7 includes the method
  site `ReloadWorkspaceFromDiskAsync`, which does not move).

- 2026-12-21 Readiness (plan-design): independent review clean at 46531a048 (three reviewers over three rounds: steps 1-6, steps 7-12 and the whole-plan seams; round 3 left two mechanical items, both fixed; `Verify-PlanAnchors.ps1` 29 MATCH).
- 2026-12-21 Final direction check: no change of direction. The plan stays inside P4 of the proposal; deviations from the proposal's P4 text (two maps instead of one entry per path, `RegisterOwnWrites` stays an orchestration, `_internalChanges` moved instead of retired) are recorded above.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager` | exists |
| type | `RoslynSentinel.Common.Paths.FilePathWrapper` | exists |
| symbol | `M:RoslynSentinel.Common.Paths.FilePathWrapper.#ctor(System.String,System.String,System.Boolean,RoslynSentinel.Common.Paths.FilePathFailureReason)` | exists; public |
| symbol | `F:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager._internalChanges` | exists; private |
| symbol | `F:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager._knownFileHashes` | exists; private |
| symbol | `F:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager._pendingChanges` | exists; private |
| symbol | `F:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager._externalChanges` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.RaiseFileSystemEventForTest(System.IO.FileSystemEventArgs)` | exists; internal |
| symbol | `P:RoslynSentinel.Common.Paths.FilePathWrapper.Absolute` | exists; public |
| path | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs` | exists |
| path | `RoslynSentinel.Engines.Core.Workspace/ObservedHashLedger.cs` | exists |
| path | `RoslynSentinel.Engines.Core.Workspace/PathKeys.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/DriftList.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/PendingFoldQueue.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/WorkspaceLoadTracker.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/FileBaseline.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/DriftListTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/PendingFoldQueueTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/WorkspaceLoadTrackerTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/FileBaselineTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs` | exists |
| refs | `F:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager._externalChanges` | 7 |
| refs | `F:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager._pendingChanges` | 14 |
| refs | `F:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager._internalChanges` | 10 |
| refs | `F:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager._knownFileHashes` | 13 |
| snippet | `RoslynSentinel.Tests.Services.Basic/CreateFileDeleteFileTests.cs`: `_knownFileHashes` | 5 matches (4 reflection sites plus one comment) |
| snippet | `RoslynSentinel.Tests.Common/FoldPendingGuardTests.cs`: `_foldRefusedFiles` | 3 matches (2 reflection sites plus one comment) |
| number | `(Get-Content RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs).Count` | <= 3400 |

Counts come from the grounding report of 2026-12-21 (HEAD 46531a048); the script re-checks them.

## Execution rules
Run mode: Batched. 12 steps; the 7 `implementer-senior` rewiring steps share one 3,400-line file, so they run
sequentially; only a test step pairs with the next rewiring step.

- One `Build`/`RunTest` at a time. The dispatcher builds and runs tests; lanes edit.
- Baseline pin: HEAD 46531a048 at plan time; at run start record the then-current HEAD hash in the tracker.
- After every rewiring step: `Build` 0 errors, the Tests.Common classes the step names, `WorkspaceDebounceReloadTests` and
  `PersistentWorkspaceManagerApiSnapshotTests` (both in `RoslynSentinel.Tests`). Steps 2, 9, 10 and 12 add the real-watcher
  fixtures that touch `RegisterOwnWrites` and the baseline: `CreateFileDeleteFileTests` (Tests.Services.Basic) and
  `CreateProjectOwnWritesTests` (`[Category("OutOfProcess")]`: run it with `suite: full`). Filters use
  `FullyQualifiedName~A|FullyQualifiedName~B`.
- Never a solution-wide unfiltered test run (nightly covers it).
- A `Search(mode: text)` for a removed field name also matches comments, and a green build does not prove a field is gone:
  the Done-when is "`Search(mode: symbol, query: <field>, containerName: PersistentWorkspaceManager)` finds no declaration" (the helper
  that took the field over may reuse the name) and comments that name it are reworded.
- Each step is behaviour-neutral except where its Effect line says otherwise.
- Overlap: no open plan or peer session edits `PersistentWorkspaceManager.cs` (checked 2026-12-21: `ListAgents` shows three
  idle sessions, Git status clean, no plan IN PROGRESS in this area).
- Tooling: new `.cs` files with `CreateFile`; PWM edits with `Member` and `ReplaceSnippet`.
- Test fixtures: only Step 1 constructs a real `PersistentWorkspaceManager` (the handler and chokepoint are the behaviour
  under test; no fake models them), inside the already-allowed `WorkspaceWatcherFoldTests.cs`, so
  `RealWorkspaceManagerRatchetTests` (exact allow-list, "only shrinks") stays green. Steps 3, 5, 8, 11 test the helpers directly.

Sizing (counts from the grounding report; no step is a call-site sweep, so the sweep tier columns do not apply; the
senior lane has no tier limit in `.claude/implementer-tiers.json`):

| Step | Files | Edits and call sites | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 1 existing test file | 7 new tests | 1 | test-writer |
| 2 | `PathKeys`, `DriftList` (new), PWM, `WorkspaceWatcherFoldTests` | 7 field sites, 1 conversion in `RegisterOwnWrites`, 1 test flipped | 2 | implementer-senior |
| 3 | 1 new test file | 7 tests | 1 | test-writer |
| 4 | 1 new, PWM | 14 sites | 1 | implementer-senior |
| 5 | 1 new test file | 5 tests | 1 | test-writer |
| 6 | 1 new, PWM | 4 members moved, 4 forwarders, 4 call sites | 1 | implementer-senior |
| 7 | tracker, PWM, `FoldPendingGuardTests`, `INBOX.md` | 5 members moved, about 12 field sites, 2 reflection sites, 4 TODO markers | 2 | implementer-senior |
| 8 | 1 new test file | 8 tests | 1 | test-writer |
| 9 | 1 new, PWM, `CreateFileDeleteFileTests` | 19 field sites, 4 reflection sites | 2 | implementer-senior |
| 10 | `FileBaseline`, PWM | 10 references in 6 places | 1 | implementer-senior |
| 11 | 1 new test file | 6 tests | 1 | test-writer |
| 12 | 5 docs, ratchet baselines if red | docs | 1 | implementer-senior (docs only; the dispatcher runs the verification) |

## Tests
Layers per `reference_nunit5_test_conventions.md`: the helpers are engine-layer internals (`Tests.Common` holds their IVT
and `WorkspaceKernelTests`). No test asserts text; asserts are on the drift list, queue and baseline contents, counts and
typed fields. No out-of-process work except the existing real-watcher regression fixtures.

| Test | Step | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- |
| `ChokepointDelete_ThenDeletedEvent_IsNotDrift` | 1 | real PWM, `NewManager`, event seam | `GetExternalFileChanges()` | empty (only `_internalChanges` decides this case: the hash gate sees Changed/Created only) |
| `ExternalDelete_ThenDeletedEvent_IsDrift` | 1 | same | list | contains the path |
| `ChokepointWrite_ThenChangedEvent_IsNotDrift` | 1 | same | list | empty (hash gate) |
| `ExternalEdit_ThenChangedEvent_IsDrift` | 1 | same; `RegisterOwnWrites` first, then a different on-disk content | list | contains the path |
| `ChokepointDelete_ThenCreatedEventWithNewContent_IsDrift` | 1 | same | list | contains the path (content differs from the `""` sentinel) |
| `ChokepointDelete_TwoDeletedEvents_BothSuppressed` | 1 | same | list | empty after both events (entries are never consumed on read) |
| `RegisterOwnWrites_ForwardSlashSpelling_LeavesDriftEntry` | 1 | same; seed drift with the backslash spelling | list | today: still contains the path (Step 2 flips it to "cleared" and renames it) |
| `Add_IsCaseAndSeparatorInsensitive` | 3 | `DriftList` direct | `Snapshot()` | one entry after adding `a.cs` and `A.CS` |
| `Snapshot_ReturnsBackslashSpelling` | 3 | direct | `Snapshot()` | the entry added as `C:/x/Foo.cs` reads back as `C:\x\Foo.cs` |
| `RemovePaths_ForwardSlashSpelling_RemovesBackslashEntry` | 3 | direct | `Snapshot()` | empty (the Q3 fix) |
| `RemovePaths_KeepsOtherEntries`, `Clear_EmptiesTheList` | 3 | direct | `Snapshot()` | only the unlisted entries / empty |
| `Snapshot_DuringRemovePaths_NeverMissesAKeptEntry` | 3 | direct; reader loop of fixed N against a `Remove` loop (probabilistic guard: it cannot fail against the lock-guarded set and may fail against drain-and-re-add) | kept entry in every snapshot | all N snapshots contain it |
| `PathKeys_Of_NonexistentPath_HasValidatedTrue` | 3 | direct | `Validated` | true for a path that does not exist (proves `File.Exists` did not run) |
| `Enqueue_IsIdempotentAndCaseInsensitive` | 5 | `PendingFoldQueue` direct | `Snapshot()` | one entry |
| `Snapshot_DoesNotRemove`, `Remove_WhenEntryAlreadyGone_IsANoOp` | 5 | direct | `Snapshot()` / `IsEmpty` | unchanged / no exception |
| `Remove_OnlySnapshottedEntries_LaterEnqueueStays` | 5 | direct; deterministic: enqueue between `Snapshot` and `Remove` | `Contains` | the later entry is still queued |
| `Requeue_RestoresRemovedEntries` | 5 | direct | `Snapshot()` | the removed entries are back |
| `BeginEnd_UpdatesLoadStateAndStatus`, `WaitForLoad_CompletesWhenTrackingEnds`, `BackgroundReload_CountsInProgressThenZero` | 8 | tracker over a `WorkspaceKernel` as `WorkspaceKernelTests` builds one | `LoadState`, status, in-progress flag, the wait task | in progress then terminal; wait completes; flag true then false |
| `RecordReloadFailure_ConcurrentCalls_CountsEveryAttempt` | 8 | same | `ReloadFailure.Attempts` | equals the number of parallel calls |
| `ClearReloadFailure_AlsoClearsUnfoldedAndFoldRefused`, `NoteFileFolded_ClearsUnfolded_AndFailureOnlyWhenTriggerMatches`, `UnfoldedFile_RecordsReloadFailure` | 8 | same | `HasUnfoldedFiles`, `IsFoldRefused`, `ReloadFailure` | cleared / conditionally cleared / recorded |
| `FoldSets_AreSeparatorInsensitive` | 8 | same | `IsFoldRefused` | true for the other spelling |
| `RecordHash_AndRecordBom_AreIndependent`, `RemoveHash_KeepsBom`, `Clear_RemovesBothMaps` | 11 | `FileBaseline` direct | `TryGetHash`, `TryGetBom` | as named |
| `ExpectedWrite_FreshInsideWindow_NotFreshAtOrAfterWindow` | 11 | direct, hand-written `TimeProvider` subclass (precedent `MovingClock` in `ToolTelemetryTests`) | `TryGetFreshExpectedWrite` | fresh when age < window, not fresh at the window |
| `PruneExpired_RemovesOnlyEntriesOlderThanWindow` | 11 | same | remaining entries | age exactly the window is neither fresh nor pruned |
| `Keys_AreSeparatorAndCaseInsensitive` | 11 | direct | `TryGetHash` | the other spelling hits |

Not pinned (rare, moved unchanged): the rollback path recording original-or-empty, and the IOException-counts-as-own-write rule
in the watcher; both are covered only by the existing regression fixtures.

Regression (unchanged tests that must stay green): `FoldPendingGuardTests` (2 reflection sites rewritten in Step 7),
`WorkspaceWatcherFoldTests`, `StaleReadGuardTests`, `FoldOnReadTests`, `WorkspaceBuildConfigAndFoldTests`,
`WorkspaceReloadFailureTests`, `WorkspaceStaleRefusalTests`, `WorkspaceDebounceReloadTests`, `WorkspaceReloadTrackingTests`,
`WorkspaceReloadFailureStatusTests` (Tests.Server), `CreateFileDeleteFileTests` (4 reflection sites rewritten in Step 9),
`CreateProjectOwnWritesTests`, `PersistentWorkspaceManagerApiSnapshotTests`, and the ratchets (`RealWorkspaceManagerRatchetTests`,
`PathComparisonRatchetTests`, `FirstMatchRatchetTests`, `WhitespaceRatchetTests`).

## Steps

### Step 1 - Echo-suppression characterization tests
- Files: `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs` (existing; already on the real-PWM allow-list).
- Depends on: none.
- Effect: text-neutral (tests only; they pin today's behaviour, including today's `/` bug, before anything moves).
- Change: add the seven Step 1 tests of the Tests table to `WorkspaceWatcherFoldTests`, reusing its `NewManager(file, text)` (one document)
  and `RaiseFileSystemEventForTest`; asserts on `GetExternalFileChanges()`. Patterns: `ChokepointWrite_KeepsTheBomStateFoundOnDisk`
  (write), `StaleReadGuardTests.UnobservedDelete_SucceedsAndCarriesUnobservedFinding` (delete via `ApplyProposedChangesAsync`
  with `deletePaths`), `DeleteFold_ThenRecreateWithIdenticalContent_EventIsNotDropped` (event). `ExternalEdit_ThenChangedEvent_IsDrift`
  pins the hash-gate branch: `RegisterOwnWrites([file])` first, then write different content, then raise Changed. A flagged
  event arms a 500 ms debounce timer: assert immediately and dispose the manager at the end.
- Done when: `Build` 0 errors; `RunTest` filter `FullyQualifiedName~WorkspaceWatcherFoldTests` passes on unchanged production code;
  `RealWorkspaceManagerRatchetTests` still passes.
- Defaults: a case that cannot be driven without the real watcher is dropped with a one-line note in the report, not mocked.
- Effort: S.
- Done: 9e79f22e6

### Step 2 - PathKeys and DriftList, rewire PWM
- Files: `RoslynSentinel.Engines.Core.Workspace/PathKeys.cs` (new), `DriftList.cs` (new), `PersistentWorkspaceManager.cs`,
  `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs` (flip one test).
- Depends on: Step 1.
- Effect: behaviour-changing, in three named ways: `ClearExternalFileChanges(paths)` and `RegisterOwnWrites` now match
  `C:/x/Foo.cs` to `C:\x\Foo.cs` (the drift entry is cleared); `GetExternalFileChanges()` returns canonical (backslash) separators
  instead of the raw event spelling; no drain-and-re-add window. No wire change.
- Change: `internal static class PathKeys { internal static FilePathWrapper Of(string path) => new(path, validated: true); }` with
  a comment that a key-only wrapper never reads `Validated`. `internal sealed class DriftList`: lock-guarded `HashSet<FilePathWrapper>`
  with `Add(FilePathWrapper)`, `List<string> Snapshot()` (the `Absolute` strings), `Clear()`, `Remove(IReadOnlyCollection<FilePathWrapper> paths)`
  (removes the listed paths, keeps the rest: today's `ClearExternalFileChanges(paths)` semantics). In PWM replace `_externalChanges`
  with a `DriftList` field and rewrite its 7 field sites (`GetExternalFileChanges`, `AddExternalChangeForTest`, `ClearExternalFileChanges()`,
  the two touches inside `ClearExternalFileChanges(paths)`, and the two `Add`s in `OnFileSystemChanged`). Public members keep their
  string signatures and convert with `PathKeys.Of`; `RegisterOwnWrites` converts its paths once and calls `Remove`. Flip and rename
  `RegisterOwnWrites_ForwardSlashSpelling_LeavesDriftEntry` to `..._ClearsDriftEntry` (assert: list empty).
- Done when: `Build` 0 errors; `Search(mode: symbol, query: "_externalChanges")` finds no declaration in PWM; `RunTest` filters `WorkspaceWatcherFoldTests`,
  `StaleReadGuardTests`, `CreateFileDeleteFileTests` (drift tests), `PersistentWorkspaceManagerApiSnapshotTests`, `WorkspaceDebounceReloadTests` pass;
  `CreateProjectOwnWritesTests` with `suite: full` passes (its caller uses `RegisterOwnWrites`).
- Defaults: if `PathComparisonRatchetTests` goes red because a `PathComparison.Comparer` use disappeared, regenerate its baseline
  (the count may only fall); no other ratchet edit. Order of `Snapshot()` is unspecified.
- Effort: M.
- Done: 3734e91b2 (field named `_driftList`)

### Step 3 - DriftList and PathKeys unit tests
- Files: `RoslynSentinel.Tests.Common/DriftListTests.cs` (new).
- Depends on: Step 2. Pairs with: Step 4 (disjoint files).
- Effect: text-neutral.
- Change: the seven Step 3 tests of the Tests table. `Snapshot_DuringRemovePaths_NeverMissesAKeptEntry`: one task calls `Remove` of a
  disjoint path in a loop while the test thread takes N snapshots (fixed N) and asserts the kept entry is in each; it always passes
  against the lock-guarded set and may fail against drain-and-re-add (a probabilistic guard, not a proof). `PathKeys_Of_NonexistentPath_HasValidatedTrue`
  asserts `Validated == true` for a path that does not exist.
- Done when: `RunTest` filter `FullyQualifiedName~DriftListTests` passes.
- Defaults: no timing asserts, fixed iteration counts.
- Effort: S.
- Done: f2de86996

### Step 4 - PendingFoldQueue, rewire PWM
- Files: `PendingFoldQueue.cs` (new), `PersistentWorkspaceManager.cs`.
- Depends on: Step 2. Pairs with: Step 3.
- Effect: text-neutral (the queue becomes a set; the stored `DateTime` was never read).
- Change: `internal sealed class PendingFoldQueue` over `ConcurrentDictionary<FilePathWrapper, byte>`: `Enqueue(FilePathWrapper)` (idempotent),
  `bool IsEmpty`, `bool Contains(FilePathWrapper)`, `IReadOnlyList<FilePathWrapper> Snapshot()` (non-removing),
  `Remove(IEnumerable<FilePathWrapper>)` (removes only the given entries), `Requeue(IEnumerable<FilePathWrapper>)`. Each caller keeps its
  own order: `FlushPendingFoldsAsync` and `SyncFileFromDiskIfStaleAsync` snapshot, pass guards and early returns, then remove after the
  fold lock is held, and re-add on failure or `needsReload`; `OnDebounceTimerElapsed` removes right after the snapshot and
  `AfterPendingSnapshotForTest` (before the workspace-null return) and re-adds at its two failure points. The hook still fires
  between `Snapshot()` and `Remove(...)`; `Sync` removes a single path with `Remove([path])`. The snapshot stays a
  `IReadOnlyList<FilePathWrapper>` for `Remove`/`Requeue`; string consumers (`ApplyInMemoryDocumentUpdatesAsync`,
  `ApplyDocumentUpdatesForTestAsync`, and the `List<string> changes` the debounce handler declares outside its `try`) get
  `snapshot.Select(p => p.Absolute).ToList()` (`RequiresFullReload` and `ClassifyReloadTrigger` already take
  `IEnumerable<string>`/`IReadOnlyList<string>`). Rewrite the 14 sites in `OnFileSystemChanged` (2), `SyncFileFromDiskIfStaleAsync`,
  `FlushPendingFoldsAsync`, `OnDebounceTimerElapsed`, `AddPendingChangeForTest`, `IsPendingChangeForTest`. The two identical
  "enqueue + drift add + timer re-arm" sequences in `OnFileSystemChanged` (the old and the renamed branch) become one private PWM
  method `QueueExternalChange(FilePathWrapper)`.
- Done when: `Build` 0 errors; `Search(mode: symbol, query: "_pendingChanges")` finds no declaration in PWM; `RunTest` filters `FoldOnReadTests`, `WorkspaceWatcherFoldTests`,
  `FoldPendingGuardTests`, `StaleReadGuardTests`, `WorkspaceDebounceReloadTests`, `PersistentWorkspaceManagerApiSnapshotTests` pass.
- Defaults: read each of the 14 sites before editing and keep its order of operations; an unexplained ordering difference is a RESCOPE.
- Effort: M.
- Done: bfe54033e (field named `_pendingFolds`; in `SyncFileFromDiskIfStaleAsync` the `Remove([path])` stays where the old removal was, after the fold lock is released, which is today's order)

### Step 5 - PendingFoldQueue unit tests
- Files: `RoslynSentinel.Tests.Common/PendingFoldQueueTests.cs` (new).
- Depends on: Step 4. Pairs with: Step 6.
- Effect: text-neutral.
- Change: the five tests of the Tests table.
- Done when: `RunTest` filter `FullyQualifiedName~PendingFoldQueueTests` passes.
- Defaults: as Step 3.
- Effort: S.
- Done: 3bf291d25

### Step 6 - WorkspaceLoadTracker part 1: load counters
- Files: `WorkspaceLoadTracker.cs` (new), `PersistentWorkspaceManager.cs`.
- Depends on: Step 4 (same-file sequencing, not a logical dependency). Pairs with: Step 5 (disjoint files).
- Effect: text-neutral.
- Change: `internal sealed class WorkspaceLoadTracker(WorkspaceKernel kernel)` owning `_loadsInProgress`, `_loadStatusSync` (its own `Lock`, not
  the kernel's), `_terminalLoadStatus`, `_loadSignal`, `_lastLoadFailure`, `_backgroundReloadsInProgress`, and the moved members
  `BeginLoadTracking`, `EndLoadTracking`, `RunTrackedBackgroundReload`, `EndBackgroundReloadTracking` (now `internal` on the tracker, PWM
  calls them) and the body of `WaitForLoadAsync`, with today's names and signatures (bodies moved; the tracker reads `kernel.Solution` and the last-successful-load timestamp itself, so the
  `CurrentSolution` branch in `EndBackgroundReloadTracking` moves with it). The public `LoadState`, `SolutionLoadStatus`,
  `BackgroundReloadInProgress`, `WaitForLoadAsync` stay on PWM as one-line forwarders to same-named tracker members that build the same
  values. The 4 PWM call sites of the private members (`LoadSolutionAsync`, `RunTrackedBackgroundReload` callers) call
  `_loadTracker.X`. Begin still runs before `EnterWriteAsync`, never under the kernel lock.
- Done when: `Build` 0 errors; `Search(mode: symbol, query: "_loadsInProgress")` and `"_backgroundReloadsInProgress"` find no declaration in PWM; `RunTest` filters `WorkspaceReloadTrackingTests`
  (Tests), `WorkspaceReloadFailureStatusTests` (Tests.Server), `WorkspaceDebounceReloadTests`, `PersistentWorkspaceManagerApiSnapshotTests` pass.
- Defaults: a forwarder that is not 1:1 with today's body keeps its extra branch in PWM and says so in the report.
- Effort: M.
- Done: 441751417

### Step 7 - WorkspaceLoadTracker part 2: reload failure and fold sets
- Files: `WorkspaceLoadTracker.cs`, `PersistentWorkspaceManager.cs`, `RoslynSentinel.Tests.Common/FoldPendingGuardTests.cs`, `docs/current/INBOX.md`.
- Depends on: Step 6.
- Effect: behaviour-changing in two named ways: `Attempts` increments atomically; the fold sets match `/` and `\` spellings (keyed by
  `FilePathWrapper`). Otherwise text-neutral.
- Change: move `_reloadFailure`, `_unfoldedFiles`, `_foldRefusedFiles`, `_foldedAtUtc` and the members `RecordReloadFailure`,
  `ClearReloadFailure`, `HasUnfoldedFiles`, `RecordUnfoldedFile`, `NoteFileFolded` into the tracker (they stay together:
  `NoteFileFolded` reads the failure's trigger). Every direct use of the four moved fields in PWM (`GetWorkspaceStatus` for `_foldedAtUtc`, `CheckFoldPendingAsync` for
  `_foldRefusedFiles`, `ApplyProposedChangesCoreAsync` for the `_reloadFailure` read, `ClearReloadFailure`'s fold-set clears) becomes a
  tracker call; keys come from `PathKeys.Of` (never the implicit conversion in a loop). `ReloadFailure` forwards. The PWM `internal`
  members `RecordReloadFailure`, `ClearReloadFailure`, `HasUnfoldedFiles` stay as forwarders (tests call them) and the roughly 17
  calls to them inside PWM (`LoadSolutionAsync`, `SwapInFreshWorkspaceLocked`, the debounce handler) are not repointed. The calls to
  `NoteFileFolded` / `RecordUnfoldedFile` in `ApplyInMemoryDocumentUpdatesAsync` call the tracker. Seam: `internal WorkspaceLoadTracker
  LoadTrackerForTest => _loadTracker;` on PWM; `FoldPendingGuardTests.SeedFoldRefused` seeds through
  `LoadTrackerForTest.MarkFoldRefused` and the read site (the cast at the other reflection site) uses `IsFoldRefused`.
  One new private lock in the tracker guards every write of `_reloadFailure` (`RecordReloadFailure`'s `Attempts` read-modify-write,
  `ClearReloadFailure`, `NoteFileFolded`'s conditional clear); reads of `ReloadFailure` stay `Volatile.Read` as today; the lock is never held
  while calling out and is never nested with `_loadStatusSync`. The tracker API adds `MarkFoldRefused(FilePathWrapper)` (production use in
  `CheckFoldPendingAsync` and the test seam), `IsFoldRefused(FilePathWrapper)` and `TryGetFoldedAt(FilePathWrapper, out DateTime)` (the
  `GetWorkspaceStatus` read). Leave `_failedChangesCache`, `_workspaceLoadErrors`, the watcher flags (`_watcherOverflowed`, `_watcherErrored`)
  and the debounce state (`_debounceRetryCount`, `_foldFailureReloadQueued`) in PWM, each with `// TODO: P6 moves this`, and append one
  `INBOX.md` line per TODO (format in its header).
- Done when: `Build` 0 errors; `Search(mode: symbol)` finds no declaration of `_reloadFailure`, `_unfoldedFiles`, `_foldRefusedFiles`, `_foldedAtUtc` in PWM;
  `RunTest` filters `FoldPendingGuardTests`, `WorkspaceReloadFailureTests`, `WorkspaceStaleRefusalTests`, `WorkspaceBuildConfigAndFoldTests`,
  `WorkspaceDebounceReloadTests`, `WorkspaceReloadFailureStatusTests` (Tests.Server), `PersistentWorkspaceManagerApiSnapshotTests` pass.
- Defaults: the lock is a plain `lock` on a private object; if `Attempts` semantics (same trigger only) are unclear, keep today's condition unchanged;
  comments that name the old fields are reworded.
- Effort: M.
- Done: f2ccbeeb1 (one more change than listed: `_foldedAtUtc` is keyed by `FilePathWrapper` like the fold sets; the reload-failure lock is `_reloadFailureSync`)

### Step 8 - WorkspaceLoadTracker unit tests
- Files: `RoslynSentinel.Tests.Common/WorkspaceLoadTrackerTests.cs` (new).
- Depends on: Step 7. Pairs with: Step 9.
- Effect: text-neutral.
- Change: the eight tests of the Tests table; `RecordReloadFailure_ConcurrentCalls_CountsEveryAttempt` calls the same failure N times in
  parallel and asserts `Attempts == N`.
- Done when: `RunTest` filter `FullyQualifiedName~WorkspaceLoadTrackerTests` passes.
- Defaults: build the tracker over a `WorkspaceKernel` the way `WorkspaceKernelTests` does.
- Effort: S.
- Done: 8dc53410a

### Step 9 - FileBaseline part 1: hash and BOM
- Files: `FileBaseline.cs` (new), `PersistentWorkspaceManager.cs`, `RoslynSentinel.Tests.Services.Basic/CreateFileDeleteFileTests.cs`.
- Depends on: Step 7 (same-file sequencing). Pairs with: Step 8 (disjoint files).
- Effect: text-neutral.
- Change: `internal sealed class FileBaseline` owning `_knownFileHashes` and `_knownFileBomPresence` as two maps behind one API:
  `RecordHash(FilePathWrapper, string hash)`, `RecordBom(FilePathWrapper, bool)`, `RemoveHash(FilePathWrapper)` (the delete, delete-fold and rollback
  sites: removes the hash and keeps the BOM), `TryGetHash`, `TryGetBom`, `Clear()` (both maps, as `PopulateKnownFileHashes` does today before it
  refills them with I/O in between), `ClearHashesForTest()` (hash only). Both maps are `ConcurrentDictionary`; as today, a hash and a BOM are
  recorded by separate calls, so there is no cross-map atomicity (no site needs it). Rewire the 13 hash sites and 6 BOM sites: `RegisterOwnWrites`
  (stays an orchestration: baseline plus `DriftList.Remove`), `PopulateKnownFileHashes`, `RecordStructuralFileHashes`, `RecordBuildConfigFileHashes`,
  `RecordFoldedDocumentBaseline`, `RecordEditAttributions` (read), `ApplyInMemoryDocumentUpdatesAsync`, `ApplyProposedChangesCoreAsync` (7 of the
  19: BOM pre-read, delete pass, write loop, encoding read, rollback) and the hash-gate read in `OnFileSystemChanged` (key via `PathKeys.Of(e.FullPath)`). Replace the 4 reflection sites in `CreateFileDeleteFileTests`
  (a hash-only `Clear()` and a missing-key read) with `internal FileBaseline FileBaselineForTest => _fileBaseline;` and `ClearHashesForTest()` / `TryGetHash`.
- Done when: `Build` 0 errors; `Search(mode: symbol)` finds no declaration of `_knownFileHashes` or `_knownFileBomPresence` in PWM; `RunTest` filters `CreateFileDeleteFileTests`,
  `WorkspaceWatcherFoldTests`, `FoldPendingGuardTests`, `WorkspaceDebounceReloadTests`, `PersistentWorkspaceManagerApiSnapshotTests`;
  `CreateProjectOwnWritesTests` with `suite: full`.
- Defaults: a missing BOM entry reads as unknown, exactly as today's `TryGetValue`.
- Effort: M.
- Done: f2e1affd3

### Step 10 - FileBaseline part 2: expected writes (was `_internalChanges`)
- Files: `FileBaseline.cs`, `PersistentWorkspaceManager.cs`.
- Depends on: Step 9.
- Effect: text-neutral.
- Change: add to `FileBaseline`: constructor parameter `TimeProvider? time = null` (default `TimeProvider.System`; the clock behind every
  timestamp), `record ExpectedWrite(DateTime Timestamp, string Content)`, `static readonly TimeSpan EchoWindow = TimeSpan.FromSeconds(5)`,
  `ExpectWrite(FilePathWrapper, string content)` (the chokepoint's record-before-write: `""` for a delete, original-or-empty for a
  rollback), `bool TryGetFreshExpectedWrite(FilePathWrapper, out ExpectedWrite)` (fresh when age < window), `PruneExpired()` (removes entries
  with `Timestamp < now - window`; age exactly the window is neither fresh nor pruned, as today; the clock is `time.GetUtcNow().UtcDateTime`).
  Replace `_internalChanges` and its 10 references (6 places):
  the three chokepoint writes, the watcher read (the suppression decision, including the file read and the IOException-counts-as-own-write rule,
  stays in PWM and uses `TryGetFreshExpectedWrite`; entries are still never consumed), and the two copy-pasted prune loops
  (`ApplyInMemoryDocumentUpdatesAsync`, `SwapInFreshWorkspaceLocked` with `pruneInternalChanges: true`) become one `PruneExpired()` call each.
- Done when: `Build` 0 errors; `Search(mode: symbol, query: "_internalChanges")` finds no declaration in PWM; no `TotalSeconds < 5` or `AddSeconds(-5)` remains in PWM;
  `RunTest` filters `WorkspaceWatcherFoldTests`, `CreateFileDeleteFileTests`, `WorkspaceDebounceReloadTests`, `StaleReadGuardTests`,
  `PersistentWorkspaceManagerApiSnapshotTests`, and the Tests.Ratchets class `PathComparisonRatchetTests`; `CreateProjectOwnWritesTests` with `suite: full`.
- Defaults: preserve today's boundaries exactly; any difference is a RESCOPE. Steps 9 and 10 touch the same chokepoint regions (delete pass,
  write loop, rollback) twice; that is accepted to keep each slice small.
- Effort: M.
- Done: 3a44e2f65 (expected-write keys are `FilePathWrapper`, so `/` and `\` spellings also match; the IOException-counts-as-own-write rule stayed in PWM)

### Step 11 - FileBaseline unit tests
- Files: `RoslynSentinel.Tests.Common/FileBaselineTests.cs` (new).
- Depends on: Step 10. Pairs with: none (Step 12 depends on this step).
- Effect: text-neutral.
- Change: the six Step 11 tests of the Tests table, with a hand-written `TimeProvider` subclass in the file (no sleeps).
- Done when: `RunTest` filter `FullyQualifiedName~FileBaselineTests` passes.
- Defaults: none.
- Effort: S.
- Done: e7ed71a3e

### Step 12 - Docs, ratchets, final verification
- Files: `docs/current/proposals/proposal_pwm_composition_facade.md`, `docs/current/references/reference_file_watcher_and_drift_detection.md`,
  `docs/current/references/reference_architecture_map.md`, `docs/current/references/reference_code_file_write_paths.md`,
  `docs/current/TODO.md`; ratchet baselines only if red.
- Depends on: Steps 10 and 11.
- Effect: text-neutral (docs).
- Change: proposal progress row P4 done with the commit range; corrections: the `RegisterOwnWrites` caller is `ProjectSetupEngine`, open question 5
  answered (`PathComparison.Comparer` is `StringComparer.OrdinalIgnoreCase`), open question 8 answered, the P4 bullet and the Cost/risk bullet that say
  `FileBaseline` retires `_internalChanges` now say it moved unchanged (retire is a follow-up, with the registry questions of open question 4), the
  helper list as built. `reference_file_watcher_and_drift_detection.md`: fix the 7 disagreements found in grounding (watch patterns also include
  `*.props` and `*.targets`; the handler order omits the no-baseline `IsTrackedDocumentUnchangedOnDisk` branch; `_sessionHalted` is gone from PWM; the
  persisting-mismatch path is tested at `FoldPendingGuardTests.PersistingMismatchAfterFold_ProceedsWithWarningFindingNamingForceReload`; the drift
  service is `RoslynSentinel.Services.Basic/FileEdits/ExternalFileDriftService.cs`; `_observedHashes` moved to `ObservedHashLedger` in P2; the project
  path is `RoslynSentinel.Engines.Core.Workspace`) and describe the helpers. Architecture map (about lines 206-207 and 316-319: `_knownFileHashes` is
  described as drift visibility and `_sessionHalted` as dead code; replace with "`FileBaseline` holds the hashes, `DriftList` is the drift list;
  `_sessionHalted` no longer exists") and the write-paths reference (`_foldRefusedFiles`, `_internalChanges` wording): update to the helpers. TODO.md: mark F1 and the F6 part done.
  Verification (run by the dispatcher): `Build` 0 errors; `RunTest` Tests.Common filter
  `FullyQualifiedName~WorkspaceKernelTests|FullyQualifiedName~DriftListTests|FullyQualifiedName~PendingFoldQueueTests|FullyQualifiedName~WorkspaceLoadTrackerTests|FullyQualifiedName~FileBaselineTests|FullyQualifiedName~WorkspaceWatcherFoldTests|FullyQualifiedName~FoldPendingGuardTests|FullyQualifiedName~StaleReadGuardTests|FullyQualifiedName~FoldOnReadTests`;
  Tests.Services.Basic `FullyQualifiedName~CreateFileDeleteFileTests`; `FullyQualifiedName~CreateProjectOwnWritesTests` with `suite: full`; Tests
  `FullyQualifiedName~WorkspaceDebounceReloadTests|FullyQualifiedName~WorkspaceReloadFailureTests|FullyQualifiedName~WorkspaceStaleRefusalTests|FullyQualifiedName~WorkspaceBuildConfigAndFoldTests|FullyQualifiedName~WorkspaceReloadTrackingTests|FullyQualifiedName~PersistentWorkspaceManagerApiSnapshotTests`;
  Tests.Server `FullyQualifiedName~WorkspaceReloadFailureStatusTests`; Tests.Ratchets
  `FullyQualifiedName~RealWorkspaceManagerRatchetTests|FullyQualifiedName~PathComparisonRatchetTests|FullyQualifiedName~FirstMatchRatchetTests|FullyQualifiedName~WhitespaceRatchetTests`.
  Report the PWM line count.
- Done when: the listed runs pass; the PWM line count is recorded in the report and is below 3396.
- Defaults: docs state facts as built; no new design text.
- Effort: M.
- Done: 13783bb08 (verification green: Tests.Common 106, Services.Basic 68, Tests 72, Tests.Server 11, Ratchets 29; PWM 3187 lines)

## Out of scope
- P5-P7; retiring `_internalChanges` (follow-up once the helper exists); `_failedChangesCache`, `_workspaceLoadErrors`, watcher flags
  and debounce counters (P6); the edge gate (P5); lock-free reads; `Common` changes.

## Risks and open decisions
- The helpers' internal thread-safety is the main risk: `RegisterOwnWrites` and the watcher run outside the kernel lock. Each rewiring step names the
  regression tests that exercise it; there is no stress test beyond the concurrency tests in Steps 3, 5 and 8.
- Hypothesis (not run): a watcher event can arrive between `FileIoHelper.WriteAllTextAsync` releasing its path lock and the baseline update;
  `_internalChanges` closes that gap today, which is why Q2 = A keeps it unchanged.
- Not verified: Roslyn's `Document.FilePath` separators on a live solution; keys now canonicalize `/`, so a difference can only add matches.
- `FirstMatchRatchetTests` and `PathComparisonRatchetTests` baselines were not read; Steps 2, 10 and 12 regenerate if red (counts may only fall).
