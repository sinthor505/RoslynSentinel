# Plan: PWM P6 - extract the file watcher and debounce from PersistentWorkspaceManager into a reusable DebouncedFileWatcher

**Status:** IMPLEMENTED 2026-12-22. f726645b3, c8f978b7d, c42743649, d0a6484fb, eecd50110, d9cb6b874, 10173e6c4 (Step 6 docs), plus 66d09e7a7 (a later AddRoot Debug-log follow-up).

**Part of:** [PWM P6 role helpers](plan_pwm_p6_role_helpers.md) (draft parent, owned by the "Plan-design PWM composition
facade proposal P6" session), the `DebouncedFileWatcher` part; parent proposal
[PWM composition facade](../../proposals/proposal_pwm_composition_facade.md), phase P6.

## Problem
`PersistentWorkspaceManager` (PWM, `RoslynSentinel.Engines.Core.Workspace`, 3,170 lines) still holds the file watcher,
its filters, the trailing-edge debounce timer and the watcher health flags as plain fields and handlers (`// TODO: P6`
markers on `_watcherOverflowed`/`_watcherErrored` and on `_debounceRetryCount`/`_foldFailureReloadQueued`). Source:
proposal phase P6 and [plan_split_persistent_workspace_manager](closed/plan_split_persistent_workspace_manager.md)
follow-up F2, decision Q4 (parameterised watcher, settled 2026-11-30) and question Q5 (event-filter shape, open until
this plan).

## Original intent
Confirmed by the owner 2026-12-22.
- **Goal:** move PWM's watcher mechanism (the `FileSystemWatcher` instances, filters, trailing-edge debounce and the
  watcher health flags) into a reusable, parameterised `DebouncedFileWatcher`; settle Q5 (event-filter shape) and the
  interface to the later `ReloadCoordinator`.
- **Non-goals:** building `ReloadCoordinator` (parent plan); the warm-up plan's trigger; the P7 write chokepoint;
  behaviour changes (refusal codes, texts, lock order stay identical).
- **Hard requirements:** behaviour and lock order identical; pinning tests land before the move; Build 0 errors and
  test baseline 0 failures after every step; no `PersistentWorkspaceManager.cs` edit until the PWM P5 run (`aa569b6f`)
  closes (closed 2026-12-22, see Decision Question 7).
- **Aims:** `OnFileSystemChanged` reduced to "own echo per `FileBaseline` -> ignore; else enqueue and add to the drift
  list"; a file-system seam for tests only if cheap.
- **Settled before this plan:** Q4 (2026-11-30, owner): the watcher is reusable and parameterised (roots, patterns,
  ignored directory names, debounce delay, notify filter, buffer size, injected event filter, batch callback; several
  instances allowed); PWM is its only consumer for now; it is not the warm-up plan's trigger.
- **Why:** PWM resists splitting because its state has no boundary; the watcher is the most self-contained cluster.
- **Parent target state:** PWM holds the kernel and role objects, wires them in its constructor and implements four
  interfaces as forwarders (proposal "End state", about 300-500 lines).
- **Interim:** until the parent plan builds `ReloadCoordinator`, the debounce-elapsed callback, `_debounceRetryCount`
  and `_foldFailureReloadQueued` stay on PWM; the interface below is "proposed" for the parent plan to adopt.
- **Hand-off:** once APPROVED, tell the parent session; it adds a Decision entry and a depends link and leaves the
  watcher steps out of the parent plan.

## Decision
- 2026-12-22 (owner): a separate plan, not a Decision entry in the parent, because the watcher is design-sized, its
  pinning tests can run early, and the parent plan is being designed concurrently in another session.
- 2026-12-22 Question 1 (owner): **thin helper.** `DebouncedFileWatcher` owns the `FileSystemWatcher` set, the pure
  filters (patterns, ignored directory names), rename old-path emission, a latched fault state and the trailing-edge
  timer. The consumer gives it an accept predicate (runs on the watcher thread; true arms the debounce) and a
  payload-free `Func<Task>` debounce-elapsed callback (runs on a pool thread). The batch stays in `PendingFoldQueue`,
  which the read-path folds share. The own-echo gates move out of `OnFileSystemChanged` into a `FileBaseline` method.
  `OnDebounceTimerElapsed` stays on PWM (as an awaitable method) until `ReloadCoordinator` takes it. Why: the
  classification needs workspace state, and the batch has a second consumer. Refines Q4's "batch callback" into an
  elapsed signal with no payload. Rejected: the helper classifies (ties a reusable helper to workspace state); the
  helper owns the batch (the read-path folds would need a second queue).
- 2026-12-22 Question 2 / old Q5 (owner): **typed options record plus accept predicate.** `DebouncedFileWatcherOptions`
  carries the pure data (patterns, also the `FileSystemWatcher.Filters`; ignored directory names; debounce delay; notify
  filter; buffer size; include subdirectories); the predicate carries the stateful gates. PWM's values come from
  `WatcherPathFilters`. A rename emits the old path as `WatchedFileEventKind.RenamedFrom` (watched extension, not
  ignored), then the new path as `Renamed`. Rejected: predicate only (patterns in two places), pattern list only (cannot
  express echo gates).
- 2026-12-22 Question 3 (owner): **the helper owns the overflow and errored flags** as a latched `WatcherFaults` state
  with an atomic take (`TakeFaults`) and an OR-in restore (`RestoreFaults`); `HasPendingOverflow` is the read-path peek.
  `_debounceRetryCount` and `_foldFailureReloadQueued` are proposed for `ReloadCoordinator` and stay on PWM here with
  retargeted `// TODO:` markers. No health or status reader exists for any of the four (grounding), so nothing else changes.
- 2026-12-22 Question 4 (decided, reported to the owner): the helper takes no workspace lock. A private lock guards only
  its root map (Question 10's restart races `AddRoot`/`ClearRoots`/`Dispose`); it is never held across a consumer
  callback and never taken together with a workspace lock, so it is outside the lock order. The elapsed callback takes the
  kernel scope exactly as today, so lock order (edge gate -> kernel lock -> OS write lock -> `FilePathLock`) is
  unchanged. Events during a reload or swap still enqueue and re-arm the timer; the next callback waits on the kernel
  scope. `PWM.Dispose` calls the helper's `Dispose` where it disposes the timer today (timer first, then watchers, both
  before the workspace); the helper never blocks on a running callback (`finding_dispose_waithandle_deadlock`).
- 2026-12-22 Question 5 (decided, reported): the helper takes an optional `TimeProvider` (precedent: `FileBaseline`) and
  uses `TimeProvider.CreateTimer`; PWM passes none (`TimeProvider.System`). Helper tests use `FakeTimeProvider`
  (package `Microsoft.Extensions.TimeProvider.Testing`, added to `RoslynSentinel.Tests.Common` only; not referenced
  anywhere today, and the hand-written `MovingClock` fakes have no timers). The helper exposes internal
  `RaiseEventForTest`/`RaiseErrorForTest`; PWM's reflection on `"OnDebounceTimerElapsed"` is replaced by an awaitable
  internal `RunDebounceElapsedForTestAsync`. No file-system abstraction: one real-watcher smoke test on a temp directory.
  The reflection on `ReloadWorkspaceFromDiskAsync` is untouched (that method is not in scope).
- 2026-12-22 Question 6 (decided, reported): pinning tests before the move: a watcher error makes the next debounce take
  the full-reload path; `FlushPendingFoldsAsync` folds nothing after an overflow; a `bin`/`obj` event is dropped at
  handler level. Step 1.
- 2026-12-22 Question 7 (owner): the P5 run is finished, so PWM source steps have no gate. Doc steps may run any time.
- 2026-12-22 Question 8 (decided, reported; related fixes, listed as behaviour deltas): the fault take is atomic (an
  error between today's read and clear is no longer lost); the helper ignores events and arm calls after `Dispose`
  instead of throwing `ObjectDisposedException` on the watcher thread; the watchers are disposed together with the timer,
  before the workspace (today: after it); an exception escaping the elapsed callback is logged at Error instead of
  crashing the process from an `async void` (today the main paths catch, but the final `catch (Exception)` body itself
  can throw). No refusal code, text or lock
  changes.
- 2026-12-22 Question 9 (investigation): no ratchet keys any moved member; a helper-only test file is outside
  `RealWorkspaceManagerRatchetTests`; pinning tests go in already-allowlisted files. PWM ctor
  `(ILogger<IWorkspaceManager>, IRepoProbe?, SentinelConfiguration?, IWorkspaceWarmup?)` via `ActivatorUtilities`
  stays as is.
- 2026-12-22 Question 10 (owner, folded in): on a watcher error that is not an `InternalBufferOverflowException`, the
  helper disposes and re-creates the watcher for that root (once per error event, under the root-map lock, only if the
  map still holds the watcher that raised the error, so a second error on the same root, a `ClearRoots` or a `Dispose`
  in between skips it); a failed re-create logs at Error with the root and the exception and leaves that root down. An
  error for an unknown root (a test seam with no roots) latches and arms but restarts nothing. Fault latching is unchanged (both bits, full reload as today);
  the existing error log gains the root. Internal `WatcherRestarts` count for tests. Surfacing a down root in status or
  health is out of scope (INBOX line 2026-12-22 02:00). Why: today a non-overflow error leaves the watcher dead until the
  next `LoadSolution`, and drift detection stops silently.
- 2026-12-22 Question 11 (owner, folded in): the out-of-tree root computation in `SetupOutOfTreeWatchers` becomes a pure
  `internal static IReadOnlyList<string> ComputeOutOfTreeRoots(string solutionDirectory, IEnumerable<string> projectDirectories)`
  on `WatcherPathFilters`, with one unit test; the existing Information log per out-of-tree root stays and no new log
  is added. Rename across roots needs no code: two
  watchers report it as Deleted on one and Created on the other, and both paths queue; Step 6 documents it.
- 2026-12-22 Question 12 (tool probe): `Member(operation: replace, dryRun: true)` on `PersistentWorkspaceManager.OnWatcherError`
  resolved the target and reported `no_changes` for identical source (route works on PWM members). `Member` addMember
  (needs `containerName`) and remove, and `CreateFile`, are routine routes used by every PWM P0-P5 step; not probed again.
  `CreateFile` of a new record or enum passes the dto-justification hook with a `DTO-EXEMPT:` reason (Step 2).
- 2026-12-22 Readiness round 1 (independent review, 15 findings, all settled without owner input): Step 1's error pin
  moved to the real-fixture `WorkspaceDebounceReloadTests` (the adhoc fixture has no `Workspace`, so the debounce
  returns before the full-reload branch) and Step 1 split into 1a/1b; `ClearRoots` only in `SetupWatcher`; root-map lock
  and identity check for the restart; corrected site counts (8 flag sites and 3 timer calls in the debounce method, 5
  `Change` calls in PWM); unknown-root error; dispose-order and escaped-exception deltas listed under Question 8; Step 2
  brief gaps (pattern-derived extension set, case-insensitive ignored names, one-int fault bits, async-void timer
  wrapper, `DTO-EXEMPT:`); Step 4 return mapping; Info log kept; Step 5 edit order, expected comment hits, dead catch;
  Step 6 Done-when scoped.
- 2026-12-22 Readiness round 2 (same reviewer, delta): all 15 round-1 findings fixed; 6 new minor findings settled
  without owner input: watcher disposal outside the root-map lock; a `ClearRoots`-then-error assertion (identity check
  stated untested); one `ExtensionsFromPatterns` definition; the `ComputeOutOfTreeRoots` boundary (projection stays in
  PWM); the escaped-exception wording; re-read members before replacing (P6a may have edited them). No round 3: the
  fixes are wording-level.
- 2026-12-22 Readiness (plan-design): independent review clean at 7b6039dae (two rounds; plan untracked until this
  commit).
- 2026-12-22 (coordination with the parent session): its P6a plan moves `FlushPendingFoldsAsync` into `DocumentFolder`
  with a `Func<bool> isWatcherOverflowed` (PWM passes `() => _watcherOverflowed`), moves the lock root into
  `WorkspaceKernel` (one line in `OnDebounceTimerElapsed`) and keeps PWM forwards. The non-destructive peek it needs is
  `HasPendingOverflow`. Whichever plan's PWM step runs second rebases (Execution rules).

## Current design

### Contract (Step 2; `RoslynSentinel.Engines.Core.Workspace`, all `internal`)
```csharp
internal enum WatchedFileEventKind { Changed, Created, Deleted, Renamed, RenamedFrom }
internal readonly record struct WatchedFileEvent(string FullPath, WatchedFileEventKind Kind);
internal readonly record struct WatcherFaults(bool Overflowed, bool Errored);

internal sealed record DebouncedFileWatcherOptions(
    IReadOnlyList<string> Patterns,
    IReadOnlySet<string> IgnoredDirectoryNames,
    TimeSpan Debounce,
    NotifyFilters NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
    int BufferSize = 64 * 1024,
    bool IncludeSubdirectories = true);

internal sealed class DebouncedFileWatcher : IDisposable
{
    internal DebouncedFileWatcher(DebouncedFileWatcherOptions options, Func<WatchedFileEvent, bool> accept,
        Func<Task> onDebounceElapsed, ILogger logger, TimeProvider? time = null);
    internal void AddRoot(string root);              // creates one watcher; throws on failure, caller decides
    internal void ClearRoots();                      // disposes every watcher
    internal IReadOnlyList<string> WatchedRoots { get; } // snapshot under the root-map lock
    internal void Arm();                             // re-arm with options.Debounce (trailing edge)
    internal void Arm(TimeSpan delay);
    internal WatcherFaults TakeFaults();             // atomic read-and-clear
    internal void RestoreFaults(WatcherFaults faults); // OR the given bits back in
    internal bool HasPendingOverflow { get; }
    internal int WatcherRestarts { get; }            // non-overflow errors that re-created a root's watcher
    internal void RaiseEventForTest(FileSystemEventArgs e);
    internal void RaiseErrorForTest(Exception ex, string? root = null); // unknown or null root: latch + arm, no restart
    public void Dispose();                           // non-blocking; later events and Arm calls are ignored
}
```
Event path inside the helper: rename old path (watched extension, not ignored) -> `accept(RenamedFrom)`; then
extension gate, ignored-directory gate (before any I/O), then `accept(event)`; `true` -> `Arm()`. Error event: log the
existing `LogError` text plus the root, latch both faults, `Arm()`; if the exception is not an
`InternalBufferOverflowException`, re-create that root's watcher (Decision Question 10). Timer fire: if not disposed, await `onDebounceElapsed`,
logging any escaped exception.

Internals the contract implies: the extension gate uses a case-insensitive extension set derived once from
`options.Patterns` (every pattern is `*.<ext>`; the ctor throws `ArgumentException` on any other shape, a rare edge);
`IgnoredDirectoryNames` is compared case-insensitively (`WatcherPathFilters` builds it with
`StringComparer.OrdinalIgnoreCase`); the pattern-to-extension derivation has one definition,
`WatcherPathFilters.ExtensionsFromPatterns(IReadOnlyList<string> patterns)`, which the helper uses and which the existing
`IsWatchedExtension(string)` delegates to for the default patterns (it stays; tests call it); faults are one `int` of bit flags (1 overflowed, 2 errored): `TakeFaults` is
`Interlocked.Exchange(ref _faults, 0)`, `RestoreFaults` is `Interlocked.Or`; the root map is
`Dictionary<string, FileSystemWatcher>` (case-insensitive keys) under a private lock that guards only the map: watchers
are created under it, but every `FileSystemWatcher.Dispose` (in `ClearRoots`, `Dispose` and the restart) runs after the
lock is released, on instances taken out of the map; the timer callback is a private
`async void` wrapper with try/catch around the awaited `onDebounceElapsed`.

### PWM after the move (Step 5)
- ctor builds `_fileWatcher` from `WatcherPathFilters` defaults (500 ms debounce) with `AcceptWatcherEvent` and
  `OnDebounceElapsedAsync`.
- `SetupWatcher` calls `ClearRoots` then `AddRoot(solutionDirectory)`; `SetupOutOfTreeWatchers` (runs right after it in
  `LoadSolutionAsync`) keeps its `CurrentSolution is null` return and `Directory.Exists` skip and only calls `AddRoot`
  per root from `ComputeOutOfTreeRoots` (failures keep today's warning and skip).
- `AcceptWatcherEvent`: `RenamedFrom` -> enqueue and drift, true; `FileBaseline.IsOwnWriteEcho(...)` -> false;
  else enqueue and drift, true.
- `OnDebounceElapsedAsync` (was `OnDebounceTimerElapsed`): flags via `TakeFaults`/`RestoreFaults`, timer via `Arm`.
- The overflow read in the fold-on-read guard uses `_fileWatcher.HasPendingOverflow`: in `FlushPendingFoldsAsync` if it
  is still in PWM, or in the `isWatcherOverflowed` delegate PWM passes to `DocumentFolder` if P6a Step 6 ran first.
- Removed fields: `_watcher`, `_outOfTreeWatchers`, `_watcherOverflowed`, `_watcherErrored`, `_debounceTimer`; method
  `OnWatcherError`.

### Proposed interface for `ReloadCoordinator` (parent plan adopts or amends)
The coordinator owns `OnDebounceElapsedAsync`, `_debounceRetryCount`, `MaxDebounceRetries`, `DebounceRetryDelayMs`
and `_foldFailureReloadQueued`. It consumes `DebouncedFileWatcher` through `TakeFaults`, `RestoreFaults`, `Arm()`,
`Arm(TimeSpan)` and `HasPendingOverflow`, and `PendingFoldQueue` for the batch. The accept predicate (echo check,
enqueue, drift) stays with whichever role owns `PendingFoldQueue` and `DriftList`. Out-of-tree root computation goes
with the parent's `SolutionLoader`.

### Left out
`ReloadCoordinator`, the out-of-tree root computation's final home (`SolutionLoader`, parent plan), surfacing a down
root in status or health (INBOX), a file-system abstraction.

### Design review (checklist items 1-7, 14, 15)
1. Named types: `WatchedFileEvent`, `WatchedFileEventKind`, `WatcherFaults`, `DebouncedFileWatcherOptions`; no tuples. Pass.
2. One definition: the 500 ms debounce (two literal sites today) becomes `options.Debounce`; patterns and ignored names
   stay single-sourced in `WatcherPathFilters`; `DebounceRetryDelayMs` unchanged. Pass.
3. Reuse: `PendingFoldQueue`, `DriftList`, `FileBaseline`, `WatcherPathFilters` reused; `TimeProvider` follows the
   `FileBaseline` precedent; no debounce helper or `ITimer` use exists to reuse. Placement next to its siblings in
   `Engines.Core.Workspace` (`Engines.Core` is not referenced from there). Pass.
4. Layering and size: PWM is over 1,500 lines, but every step removes code from it (only test seams are added); the
   parent P6 plan is the only other plan splitting it and is still a draft. `FileBaseline` grows from 87 to about 180
   lines. Pass.
5. Blast radius: `QueueExternalChange` 2 callers (both in `OnFileSystemChanged`; no other path enqueues and arms); flag
   uses 11 plus 2 declarations (8 in the debounce method, 2 in `OnWatcherError`, 1 in `FlushPendingFoldsAsync`); 5
   `Change` calls (3 in the debounce method); one reflection site in tests. Next likely change (a new watched pattern, a different delay) is one edit in `WatcherPathFilters`. Pass.
6. Structured: faults and events are typed; no wire surface. Pass.
7. Simplicity: the simplest version moves the `FileSystemWatcher` set and the timer as-is into a class with PWM
   callbacks and keeps the echo gates in PWM. The chosen design adds only the options record (required by Q4) and the
   echo move into `FileBaseline` (the aim in Original intent), plus the two owner-requested edge fixes (Questions 10
   and 11, about 20 lines and one pure extraction). Pass.
14. Direction: matches the parent target (a role helper PWM wires in its ctor); interim parts named above. Pass.
15. Generated: the plan adds no list, inventory, baseline or tracking record (the four new in-process types are not
   records of that kind). Pass.

## Tests

| Test (class.method) | Layer | Behaviour | Fixture | Asserts | Pass criterion | Step |
| --- | --- | --- | --- | --- | --- | --- |
| `WorkspaceDebounceReloadTests.WatcherError_NextDebounce_RecordsWatcherErrorTrigger` | engine | error -> full-reload path | real `TestSolutionFixture` load as in the class's existing retry-cap test: `OpenSolutionOverride` throws, small `DebounceRetryDelayMs`, `RaiseWatcherErrorForTest`, `WaitUntilAsync`; `[NonParallelizable]` like its siblings | `LoadTrackerForTest.ReloadFailure?.Trigger == WorkspaceReloadTriggerKind.WatcherError`; override called (full-reload branch taken) | green before and after Step 5 | 1a |
| `FoldOnReadTests.FlushPendingFolds_AfterWatcherOverflow_FoldsNothing` | engine | read-path fold skips after overflow | existing `FoldOnReadTests` fixture; a non-structural `.cs` document whose disk text differs from the in-memory text; `AddPendingChangeForTest` + `RaiseWatcherErrorForTest`, then `FlushPendingFoldsAsync` at once (before the 500 ms timer) | `IsPendingChangeForTest(path)` true; document text still the in-memory text | green before and after Step 5 | 1b |
| `WorkspaceWatcherFoldTests.FileSystemEvent_UnderObjDirectory_IsNotQueued` | engine | ignored dir dropped at handler level | `RaiseFileSystemEventForTest(Changed, <root>/obj/X.cs)` | `IsPendingChangeForTest` false; `GetExternalFileChanges()` empty | green before and after Step 5 | 1b |
| `DebouncedFileWatcherTests.AddRoot_TwoRoots_ClearRootsRemovesBoth` | engine | main and out-of-tree roots coexist; `ClearRoots` | two temp directories | `WatchedRoots` has both, then empty | exact list | 3 |
| `DebouncedFileWatcherTests.AcceptedEvents_WithinDebounce_FireElapsedOnce` | engine | coalescing | `FakeTimeProvider` | elapsed count == 1 after 3 events and one `Advance(Debounce)` | exact count | 3 |
| `DebouncedFileWatcherTests.LateEvent_PushesDeadline_TrailingEdge` | engine | trailing edge | `FakeTimeProvider` | not fired at first deadline; fired once after the pushed one | exact count | 3 |
| `DebouncedFileWatcherTests.RejectedEvent_DoesNotArm` | engine | accept false | `FakeTimeProvider` | elapsed count 0 | exact | 3 |
| `DebouncedFileWatcherTests.UnwatchedExtensionOrIgnoredDir_NeverReachesAccept` | engine | pure filters | synthetic events | accept call count 0 | exact | 3 |
| `DebouncedFileWatcherTests.Rename_EmitsRenamedFromThenRenamed` | engine | rename handling (incl. `Foo.cs` -> `Foo.txt`: only `RenamedFrom`) | synthetic `RenamedEventArgs` | accept event list (kind, path) | exact list | 3 |
| `DebouncedFileWatcherTests.Error_LatchesFaults_TakeClears_RestoreOrs` | engine | fault latch | `RaiseErrorForTest` | `TakeFaults()` (true, true) then (false, false); `RestoreFaults` round-trip; `HasPendingOverflow` | exact values | 3 |
| `DebouncedFileWatcherTests.Error_NonOverflow_RecreatesWatcherForRoot` | engine | Question 10 restart | temp directory root, `RaiseErrorForTest(new IOException(), root)`; then `RaiseErrorForTest(new InternalBufferOverflowException(), root)` | `WatcherRestarts` 1 after the IOException, still 1 after the overflow, still 1 after `ClearRoots` plus another IOException on that root; faults latched each time (the same-instance identity check is not drivable through the seam and stays untested) | exact values | 3 |
| `PersistentWorkspaceManagerWatcherPathTests.ComputeOutOfTreeRoots_DedupesToShortestAncestor_SkipsInTree` | engine | Question 11 root computation | pure static, string paths | returned roots list | exact list | 5 |
| `DebouncedFileWatcherTests.AfterDispose_EventsAndArmAreIgnored` | engine | Question 8 fix | synthetic events after `Dispose` | no exception; accept count 0 | no throw | 3 |
| `DebouncedFileWatcherTests.RealWatcher_TempDir_DeliversCsChange` | engine | `FileSystemWatcher` wiring (filters, subdirectories) | temp directory, real watcher, `[NonParallelizable]` | accept receives the path within 5 s | received | 3 |
| `WorkspaceWatcherFoldTests.RaiseEvent_AfterDispose_DoesNotThrow` | engine | Question 8 fix through PWM | existing fixture | no exception | no throw | 5 |

Justification for the real-fixture pin (1a): the adhoc fixture has no `Workspace`, so the debounce returns before the
full-reload branch; only a loaded solution reaches it. Justification for the one real-watcher test: it is the only proof that the options reach `FileSystemWatcher`
(`Filters`, `IncludeSubdirectories`); timing tolerance 5 s, `[NonParallelizable]`
(`finding_test_suite_degradation_under_load.md`). Regression set after Steps 4 and 5 (existing, unchanged):
`WorkspaceWatcherFoldTests`, `WorkspaceDebounceReloadTests`, `WorkspaceBuildConfigAndFoldTests`,
`PersistentWorkspaceManagerWatcherPathTests`, `DebounceFoldWriteLockTests`, `FoldOnReadTests`,
`FileBaselineTests`, `CreateFileDeleteFileTests` (`External*`), `WorkspaceBrokenProjectReloadTests`,
`WorkspaceReloadTrackingTests`, `PersistentWorkspaceManagerApiSnapshotTests`. No baseline numbers: nothing is judged
against a measurement.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.FileBaseline` | exists; internal; visible to RoslynSentinel.Tests.Common |
| type | `RoslynSentinel.Engines.Core.Workspace.WatcherPathFilters` | exists; internal |
| type | `RoslynSentinel.Engines.Core.Workspace.PendingFoldQueue` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.DriftList` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.ReloadTriggerClassifier` | exists |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.OnFileSystemChanged(System.Object,System.IO.FileSystemEventArgs)` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.OnWatcherError(System.Object,System.IO.ErrorEventArgs)` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.OnDebounceTimerElapsed(System.Object)` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.RaiseFileSystemEventForTest(System.IO.FileSystemEventArgs)` | exists; internal |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.FlushPendingFoldsAsync(System.Threading.CancellationToken)` | exists; public |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.IsTrackedDocumentUnchangedOnDisk(System.String)` | exists; private |
| refs | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.QueueExternalChange(RoslynSentinel.Common.Paths.FilePathWrapper)` | 2 |
| type | `RoslynSentinel.Tests.Common.WorkspaceWatcherFoldTests` | exists |
| type | `RoslynSentinel.Tests.Common.FoldOnReadTests` | exists |
| type | `RoslynSentinel.Tests.Common.FileBaselineTests` | exists |
| snippet | `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs`: `.GetMethod("OnDebounceTimerElapsed", BindingFlags.NonPublic \| BindingFlags.Instance)!` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `// TODO: P6 moves this (the debounce state _debounceRetryCount and _foldFailureReloadQueued)` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `_debounceTimer.Change(500, Timeout.Infinite);` | 2 matches |
| path | `RoslynSentinel.Engines.Core.Workspace/DebouncedFileWatcher.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/DebouncedFileWatcherOptions.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/WatchedFileEvent.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/DebouncedFileWatcherTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/RoslynSentinel.Tests.Common.csproj` | exists |
| path | `docs/current/references/reference_file_watcher_and_drift_detection.md` | exists |
| path | `RoslynSentinel.Tests/PersistentWorkspaceManagerWatcherPathTests.cs` | exists |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.SetupOutOfTreeWatchers(System.String)` | exists; private |
| number | `(Get-Content RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs).Count` | <= 3170 |
| probe | `Member` replace on a PWM watcher member | probe record: Decision 2026-12-22 Question 12 |
| type | `RoslynSentinel.Tests.WorkspaceDebounceReloadTests` | exists |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `_debounceTimer.Change(` | 5 matches |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `internal int DebounceRetryDelayMs` | 1 match |
| slice | Step 1a: 2 files, 2 edits | within tier D1 |
| slice | Step 1b: 2 files, 2 edits | within tier D1 |
| slice | Step 3: 2 files, 2 edits | within tier D1 |
| slice | Step 4: 2 files, 2 edits | within tier D1 |

## Execution rules
Run mode: Batched (default); two `implementer-senior` jobs (Steps 2 and 5) carry threading and the main move.

Overlap: the P5 run is closed (owner, 2026-12-22). The parent's P6a plan (`plan_pwm_p6_role_helpers.md`, session
`e1e71bb7`) also edits `PersistentWorkspaceManager.cs`: its Step 2 changes the lock-root line in
`OnDebounceTimerElapsed`, its Step 6 moves `FlushPendingFoldsAsync` into `DocumentFolder`. The two runs never edit PWM
at the same time; whichever PWM-touching step runs second rebases on the first's commit (this plan's Step 5 touches the
overflow read wherever it lives and does not touch the lock-root line). Re-check `Git status` and the latest commits
on `PersistentWorkspaceManager.cs` before Steps 1a, 4 and 5. No baseline numbers are involved.

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1a | 2 | 2 | 0 | 2 | D1 | test-writer |
| 1b | 2 | 2 | 0 | 1 | D1 | test-writer |
| 2 | 4 (3 new) | 4 | 0 | 1 | over D1 (new threading code) | implementer-senior |
| 3 | 2 (1 new) | 2 | 0 | 1 | D1 | test-writer |
| 4 | 2 | 2 | 1 | 1 | D1 | implementer |
| 5 | 4 | about 23 | about 25 | 3 | over D1 | implementer-senior |
| 6 | 3 docs | 3 | 0 | 0 | n/a | main session |

Pairs: Step 1a with Step 2; Step 1b with Step 3 (all disjoint files). Steps 4, 5 and 6 alone.
One `Build`/`RunTest` at a time; the dispatcher builds once per pair.

## Steps

### Step 1a - Error test seam and the full-reload pin
- Files: `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`,
  `RoslynSentinel.Tests/WorkspaceDebounceReloadTests.cs`
- Depends on: none. Pairs with: Step 2.
- Effect: text-neutral (one internal test seam, one test).
- Change: add `internal void RaiseWatcherErrorForTest(Exception ex) => OnWatcherError(this, new ErrorEventArgs(ex));`
  next to `RaiseFileSystemEventForTest` (`Member(operation: addMember, containerName: "PersistentWorkspaceManager",
  insertAfterMemberName: "RaiseFileSystemEventForTest")`). Add `WatcherError_NextDebounce_RecordsWatcherErrorTrigger`
  (Tests table) modelled on the class's existing retry-cap test (real fixture, throwing `OpenSolutionOverride`, small
  `DebounceRetryDelayMs`, `WaitUntilAsync`): the real 500 ms timer drives the debounce; the retry restores the errored
  flag, so the recorded trigger is `WatcherError`.
- Done when: `Build` 0 errors; `WorkspaceDebounceReloadTests.WatcherError_NextDebounce_RecordsWatcherErrorTrigger` passes.
- Defaults: copy the sibling test's fixture and wait helpers; any surprise in what the debounce records is a RESCOPE.
- Effort: S.
- Done: f726645b3

### Step 1b - Fold-on-read and ignored-directory pins
- Files: `RoslynSentinel.Tests.Common/FoldOnReadTests.cs`, `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs`
- Depends on: Step 1a (the seam). Pairs with: Step 3.
- Effect: text-neutral (two tests).
- Change: add `FlushPendingFolds_AfterWatcherOverflow_FoldsNothing` and `FileSystemEvent_UnderObjDirectory_IsNotQueued`
  (Tests table). The flush test writes different text to disk than the in-memory document holds, uses a non-structural
  `.cs` path, and calls `FlushPendingFoldsAsync` right after `RaiseWatcherErrorForTest` (the error also arms the 500 ms
  timer, whose callback returns early on this fixture but would clear the flag).
- Done when: `Build` 0 errors; both tests pass.
- Defaults: reuse each class's existing fixture helpers.
- Effort: S.
- Done: c42743649

### Step 2 - Build `DebouncedFileWatcher` (no callers yet)
- Files: `RoslynSentinel.Engines.Core.Workspace/DebouncedFileWatcher.cs` (new),
  `RoslynSentinel.Engines.Core.Workspace/DebouncedFileWatcherOptions.cs` (new),
  `RoslynSentinel.Engines.Core.Workspace/WatchedFileEvent.cs` (new: `WatchedFileEventKind`, `WatchedFileEvent`,
  `WatcherFaults`), `RoslynSentinel.Engines.Core.Workspace/WatcherPathFilters.cs`
- Depends on: none. Pairs with: Step 1a.
- Effect: text-neutral (new code, no callers).
- Change: implement the contract and the "Internals the contract implies" paragraph in "Current design" (`CreateFile`
  per new file; the dto-justification hook asks for a reason on new records and enums: use `DTO-EXEMPT: internal
  in-process watcher helper types, never on the wire`, see the `dto-conventions` skill). Disposed flag checked in every
  event handler and `Arm`, with `Change` wrapped for `ObjectDisposedException`; `Dispose` sets the flag, disposes the
  timer (non-waiting), takes every watcher out of the map under the root-map lock and disposes them after releasing it; timer from `(time ?? TimeProvider.System).CreateTimer(..., Timeout.InfiniteTimeSpan,
  Timeout.InfiniteTimeSpan)`; the error handler logs the existing text "FileSystemWatcher error - file change
  notifications may have been lost. Forcing a full solution reload." at Error, with the root added as a structured
  `{Root}` argument. `WatcherPathFilters` gains `internal static DebouncedFileWatcherOptions CreateDefaultOptions()`
  (current `WatchedFilePatterns`, the ignored names as a `HashSet<string>(StringComparer.OrdinalIgnoreCase)` built from
  the existing private array, 500 ms), `ExtensionsFromPatterns` (see Current design) and a parameterised
  `IsIgnoredPath(string path, IReadOnlySet<string> ignoredNames)`
  that `IsIgnoredWatcherPath` delegates to (its tests stay as they are). Each watcher's `Error` handler knows its root
  and its own watcher instance (a closure per `AddRoot`). On an exception that is not `InternalBufferOverflowException`,
  after latching and arming: under the root-map lock, if not disposed and the map still maps the root to that same
  instance, re-create it with the same options, store the new one, increment `WatcherRestarts`; dispose the old instance
  after releasing the lock; if re-creating throws, log at Error ("FileSystemWatcher for {Root} could not be restarted; changes under it are not detected until
  the next solution load.") and remove the root. `RaiseErrorForTest(ex, root)` runs the same handler for the root's
  current watcher; for a null or unknown root it latches and arms only.
- Done when: `Build` 0 errors; `Search(mode: text, query: "NotImplementedException", fileGlob: "RoslynSentinel.Engines.Core.Workspace/DebouncedFileWatcher*.cs")` 0 hits.
- Defaults: one type per file except the three small types in `WatchedFileEvent.cs`; anything the contract does not
  state follows today's PWM behaviour; a signature change to the contract is a RESCOPE.
- Effort: M.
- Done: c8f978b7d

### Step 3 - Unit tests for `DebouncedFileWatcher`
- Files: `RoslynSentinel.Tests.Common/DebouncedFileWatcherTests.cs` (new),
  `RoslynSentinel.Tests.Common/RoslynSentinel.Tests.Common.csproj` (add `Microsoft.Extensions.TimeProvider.Testing`)
- Depends on: Step 2. Pairs with: Step 1b.
- Effect: text-neutral.
- Change: the ten `DebouncedFileWatcherTests` rows in the Tests table.
- Done when: `Build` 0 errors; `RunTest` on `DebouncedFileWatcherTests` all pass.
- Defaults: package version = latest stable matching the repo's `Microsoft.Extensions.*` major; the real-watcher test
  uses a directory under the scratch root's temp area and deletes it in `TearDown`.
- Effort: S.
- Done: d0a6484fb

### Step 4 - Move the own-echo gates into `FileBaseline`
- Files: `RoslynSentinel.Engines.Core.Workspace/FileBaseline.cs`,
  `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`
- Depends on: Steps 1a and 1b (pins land first). Runs alone (it edits PWM, as Step 1a does).
- Effect: text-neutral (same gate order, same debug log text).
- Change: add `internal bool IsOwnWriteEcho(string fullPath, WatcherChangeTypes changeType, Func<string, bool> isUnchangedTrackedDocument, ILogger logger)`
  to `FileBaseline`, holding the hash gate and the expected-write gate of `OnFileSystemChanged` (from the
  "Content-hash baseline gate" comment through the end of the `TryGetFreshExpectedWrite` branch, including the
  "Drift hash check" debug log, which uses the passed logger), with `IsTrackedDocumentUnchangedOnDisk` passed as the
  delegate. Mapping: every `return;` in the block becomes `return true;` (an echo: ignore), falling out of the block
  becomes `return false;`, `e.ChangeType` and `e.FullPath` become the parameters, `_fileBaseline.` calls become `this`
  calls. `OnFileSystemChanged` replaces the block with
  `if (_fileBaseline.IsOwnWriteEcho(e.FullPath, e.ChangeType, IsTrackedDocumentUnchangedOnDisk, _logger)) return;`.
  The rename block, the extension and ignored-directory gates, the "Flagging external drift" debug log and
  `QueueExternalChange` stay in PWM.
- Done when: `Build` 0 errors; `WorkspaceWatcherFoldTests`, `FileBaselineTests` pass (the own-write suppression tests
  in `WorkspaceWatcherFoldTests` cover the moved gates; no new test).
- Defaults: comments travel with the code; no reordering of gates.
- Effort: S.
- Done: eecd50110

### Step 5 - Wire PWM to `DebouncedFileWatcher`
- Files: `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`,
  `RoslynSentinel.Engines.Core.Workspace/WatcherPathFilters.cs`,
  `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs`,
  `RoslynSentinel.Tests/PersistentWorkspaceManagerWatcherPathTests.cs`
- Depends on: Steps 2 and 4.
- Effect: behaviour deltas listed in Decision Questions 8 and 10 only.
- Change: as in "PWM after the move". Edit order (each write must compile): (1) add `_fileWatcher`, built in the ctor
  next to `_debounceTimer`, plus `AcceptWatcherEvent`, `OnDebounceElapsedAsync` and `RunDebounceElapsedForTestAsync`
  as new members; (2) rewire the setup, debounce, flush, dispose and test-seam sites; (3) remove the old fields and
  members last (`Member(operation: remove, memberNames: [...])`). In detail:
  - The projection from `CurrentSolution.Projects` (`FilePath` -> directory, non-empty filter) stays in PWM; everything
    from the `GetFullPath`/trim normalisation through the dedupe moves verbatim into
    `WatcherPathFilters.ComputeOutOfTreeRoots(string solutionDirectory, IEnumerable<string> projectDirectories)`
    (Decision Question 11), with `ComputeOutOfTreeRoots_DedupesToShortestAncestor_SkipsInTree` in
    `PersistentWorkspaceManagerWatcherPathTests`.
  - `SetupWatcher` calls `ClearRoots` then `AddRoot`; `SetupOutOfTreeWatchers` only calls `AddRoot` (keep its early
    return, `Directory.Exists` skip, warning on failure and the existing Information log).
  - `OnFileSystemChanged` becomes `private bool AcceptWatcherEvent(WatchedFileEvent e)`: `RenamedFrom` -> queue, true;
    map the kind to `WatcherChangeTypes` for `IsOwnWriteEcho`; echo -> false; else the "Flagging external drift" log,
    queue, true. `QueueExternalChange` no longer arms the timer (its only callers were this handler).
  - `OnDebounceTimerElapsed(object?)` becomes `private async Task OnDebounceElapsedAsync()`. Its 8 flag sites: the 4
    read-and-clear lines become one `var faults = _fileWatcher.TakeFaults();` (locals `overflowed`/`watcherErrored`
    from it); restore of `_watcherErrored` on the busy path and in the retry catch -> `RestoreFaults(new(false, true))`
    (in the retry catch, restore exactly the bits taken); set `_watcherOverflowed = true` -> `RestoreFaults(new(true,
    false))`. Its 3 `Change` calls -> `Arm(TimeSpan.FromMilliseconds(DebounceRetryDelayMs))` (twice) and
    `Arm(TimeSpan.Zero)`; drop the now-dead `ObjectDisposedException` catch around the retry `Change`.
  - The fold-on-read overflow read -> `_fileWatcher.HasPendingOverflow` (wherever it lives; Execution rules).
  - `Dispose` calls `_fileWatcher.Dispose()` where `_debounceTimer.Dispose()` is, drops the watcher disposal, and its
    comment about the non-waiting timer moves to the helper.
  - `RaiseFileSystemEventForTest` -> `_fileWatcher.RaiseEventForTest(e)`; `RaiseWatcherErrorForTest` ->
    `_fileWatcher.RaiseErrorForTest(ex)`.
  - Remove `_watcher`, `_outOfTreeWatchers`, `_watcherOverflowed`, `_watcherErrored`, `_debounceTimer`, `OnWatcherError`
    and the flag `// TODO: P6` marker; retarget the debounce-state marker to
    `// TODO: P6 ReloadCoordinator (parent plan) takes _debounceRetryCount and _foldFailureReloadQueued`.
  - In `WorkspaceWatcherFoldTests`, replace the reflection on `"OnDebounceTimerElapsed"` with
    `await manager.RunDebounceElapsedForTestAsync()` and add `RaiseEvent_AfterDispose_DoesNotThrow`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "_watcherOverflowed|_watcherErrored|_debounceTimer", includeTests: true)`
  0 hits; `Search(mode: text, query: "OnDebounceTimerElapsed", includeTests: true)` hits only the existing comments in
  `CreateFileDeleteFileTests.cs`, `WorkspaceDebounceReloadTests.cs` and `PlanImplementVerifyAgentTests.cs` (history,
  left as is); the regression set (Tests section) and the two new Step 5 tests pass.
- Defaults: re-read every member with `GetMethodSource` immediately before replacing it (P6a may have changed it, e.g.
  the lock-root line in `OnDebounceTimerElapsed`) and keep those lines as found; comments on removed members move to the
  helper where the behaviour now lives; log texts unchanged; any change to lock acquisition is a RESCOPE.
- Effort: M.
- Done: d9cb6b874

### Step 6 - Docs
- Files: `docs/current/references/reference_file_watcher_and_drift_detection.md`,
  `docs/current/references/reference_architecture_map.md` (watcher sections), `docs/current/INBOX.md`
- Depends on: Step 5.
- Effect: text-neutral.
- Change: describe `DebouncedFileWatcher`, the accept/elapsed interface, the fault latch and the non-overflow restart;
  state that a rename across roots arrives as Deleted plus Created and needs no code; fix the stale claims
  (`OnWatcherError` sets both flags; the lock-acquire `TODO` is a `NOTE`). INBOX is append-only: append one line saying
  the watcher-flags line (2026-12-21 16:00) is resolved by this plan and the debounce-state line now targets
  `ReloadCoordinator` (parent plan), for triage to close.
- Done when: neither of the two reference docs names `_watcherOverflowed`, `_watcherErrored` or `_debounceTimer` as a
  current field (other docs, closed plans and the proposal are out of this step).
- Defaults: proposal line ranges are left to the parent plan (it owns the proposal's P6 section).
- Effort: S.
- Done: 10173e6c4

## Out of scope
- `ReloadCoordinator` itself, `SolutionReader`, `SolutionLoader`, `DocumentFolder` (parent plan); P7; lock-free reads.
- Surfacing a down watcher root in status or health (INBOX 2026-12-22 02:00); a file-system abstraction;
  `ReloadWorkspaceFromDiskAsync` and its reflection seam.

## Risks and open decisions
- None open. Watch: the real-watcher smoke test is timing-sensitive under load (5 s tolerance, `[NonParallelizable]`).
- The parent plan may amend the proposed `ReloadCoordinator` interface; Step 5's names (`OnDebounceElapsedAsync`,
  `RunDebounceElapsedForTestAsync`) are then renamed there, not here.

## Grounding (2026-12-22, explore-tier2 at HEAD 98abf0553; parent session's explorer agrees)
- `OnFileSystemChanged` gate order: rename old path queued (bypasses every other gate) -> extension -> ignored dir ->
  hash gate (Changed/Created; `FilePathLock`, `IOException`) -> no-baseline `IsTrackedDocumentUnchangedOnDisk` ->
  `FileBaseline.TryGetFreshExpectedWrite` -> `QueueExternalChange` (enqueue, drift, timer 500 ms).
- `_pendingFolds` is shared by the watcher, the debounce snapshot/requeue and the read-path folds.
- Timer arms: 500 ms twice, `DebounceRetryDelayMs` (3000) twice, 0 once; the old "500 ms in three places" is stale.
- Dispose: `_disposed`, warmup, timer (non-waiting by design), workspace, watchers, kernel.
- Untested before this plan: error/overflow -> full reload, flush skip on overflow, handler-level ignored dirs,
  coalescing, out-of-tree watchers, dispose races.
