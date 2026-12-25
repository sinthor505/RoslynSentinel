# Turn PersistentWorkspaceManager into a facade that composes named roles

**Status:** PROPOSED 2026-11-30. Test-double end state DONE 2026-12-25: plans/closed/plan_pwm_test_double_real_hub.md (real manager over an in-memory file system; 3 steps, 6691c96f2, 2af624746, 04206cc80). Drift, status and candidate finding moved off PWM and views marked, DONE 2026-12-24: plans/closed/plan_pwm_extract_drift_status_candidates.md (8 steps, d05bc0c63..b63786f16; PWM is 525 lines). P7 DONE 2026-12-23 (plan closed, Steps 1-8; PWM is 746 lines; interim toward the end state): plans/closed/plan_pwm_p7_write_chokepoint_pipeline.md. P6 APPROVED 2026-12-22 as three plans: P6a plans/closed/plan_pwm_p6_role_helpers.md (kernel lock-root state, `SolutionReader`, `WorkspaceStartupMaintenance`, `DocumentFolder`; DONE 2026-12-22), the watcher plans/closed/plan_pwm_p6_debounced_file_watcher.md (DONE 2026-12-22), and P6b (loader, open-and-swap helper, `StructuralBaselineRecorder`, `ReloadCoordinator`; DONE 2026-12-22 plans/closed/plan_pwm_p6_loader_and_reload_coordinator.md; PWM is 1,743 lines). P5 DONE 2026-12-22: plans/closed/plan_pwm_p5_kernel_dependent_role_interfaces.md (the five interfaces move to `IWorkspaceLoadTracking` and `IEditAttributionState` objects reached through accessors; PWM keeps `IWorkspaceHealthReporter` and `ISolutionCandidateSource`). P4 DONE 2026-12-21: plans/closed/plan_pwm_p4_state_helpers.md (P5-P7 are designed after P4 lands). P3 APPROVED 2026-12-20, narrowed to the kernel and lock API: plans/plan_pwm_p3_workspace_kernel_and_lock_api.md (lock-free reads parked in ideas/idea_lock_free_reads_and_concurrent_call_token.md). P2 done in part 2026-12-18 by plans/closed/plan_pwm_p2_role_interface_removal.md (the three breakers, `IRateLimiter` and `IObservedContentLedger` left PWM and `IWorkspaceManager`; accessors `Breakers`, `RateLimiter`, `ObservedContent`); `IScopedOperationLedger` and `ISymbolResolver` are the follow-up, done 2026-12-18 by plans/closed/plan_pwm_p2_followup_ledger_and_symbol_resolver.md (all 10 steps, commits 02b3a732d..6b16b86ad, plan closed in b9ec8abf1). P0: defects fixed 2026-12-07 (commit 68648939e); regression tests added 2026-12-17 by plans/closed/plan_pwm_p0_regression_tests.md (IMPLEMENTED). Owner adopted the composition model; lock-free reads are parked (P3 is the kernel and lock API only); each phase below needs its own plan-design pass. P1: DONE 2026-11-30, implemented by plans/closed/plan_pwm_di_role_registration.md (commits 03a7f24f, 0b644cd8, 1dbee1ac, 66039949, 2f7847d1, c0feebcc, 58a53a1b, b96800ce, c4ecf846, 0e525dec, 0c244775, 9d3c96f7, d601aa50, ed034dbf, 353b20aa, aa41b309, fd9a9b6a, c697da1e, 7b1e58db, d573f95d, bde6cd51).

## Progress

| Item | State | Effort |
| --- | --- | --- |
| P0 defect fixes and their regression tests | done | S-M |
| P1 DI step zero (`AddPersistentWorkspace`, cast sites to injection) | done | M |
| P2 breakers, `IRateLimiter`, `IObservedContentLedger` off PWM and `IWorkspaceManager` ([plan](../plans/closed/plan_pwm_p2_role_interface_removal.md)) | done 2026-12-18 | L |
| P2 follow-up: `IScopedOperationLedger` and `ISymbolResolver` ([plan](../plans/closed/plan_pwm_p2_followup_ledger_and_symbol_resolver.md)) | done 2026-12-18 (opener logic in `OpenerTrackingLedger`; `SymbolResolver` reached through `Symbols`; accessor `OperationLedger`) | L |
| P3 kernel with lock API ([plan](../plans/closed/plan_pwm_p3_workspace_kernel_and_lock_api.md)); lock-free reads parked ([idea](../ideas/idea_lock_free_reads_and_concurrent_call_token.md)) | IMPLEMENTED, steps 1-3 commits 8ed40c4b0, 7456f689b, ac3ced9df, 2e324da64 (kernel and lock API only; helpers in `Engines.Core.Workspace`; D-Q106 closed) | M |
| P4 state helpers ([plan](../plans/closed/plan_pwm_p4_state_helpers.md)) | done 2026-12-21, commits 9e79f22e6..13783bb08; helpers `DriftList`, `PendingFoldQueue`, `WorkspaceLoadTracker`, `FileBaseline`, `PathKeys` (`ObservedHashLedger` was P2); `FileBaseline` moved `_internalChanges` unchanged as the expected-write registry (retiring it is a follow-up); PWM is 3,187 lines | L |
| P5 kernel-dependent role interfaces ([plan](../plans/closed/plan_pwm_p5_kernel_dependent_role_interfaces.md)) | done 2026-12-22, commits b1003b919..d51d2550c (13 steps); PWM is 3,170 lines and keeps `IWorkspaceHealthReporter` and `ISolutionCandidateSource` until a later phase; hub accessors `LoadTracking` (`IWorkspaceLoadTracking`) and `EditAttribution` (`IEditAttributionState`, type `EditAttributionState`, state only until P7) | M |
| P6a clean cuts: kernel lock-root state, `SolutionReader`, `WorkspaceStartupMaintenance`, `DocumentFolder` ([plan](../plans/closed/plan_pwm_p6_role_helpers.md)) | done 2026-12-22, commits e8f894c87, 0e7e547ed, dde97644a, a9080df99, f7b367943, af67b4ede, a73eb6ae2; the swap stays out of the kernel (P6b), `_failedChangesCache` is P7 | M |
| P6 watcher: `DebouncedFileWatcher` ([plan](../plans/closed/plan_pwm_p6_debounced_file_watcher.md)) | done 2026-12-22, 7 steps, commits f726645b3, c8f978b7d, c42743649, d0a6484fb, eecd50110, d9cb6b874, 10173e6c4, plus 66d09e7a7 (AddRoot Debug log after Dispose) | M |
| P6b loader, open-and-swap helper, `StructuralBaselineRecorder`, `ReloadCoordinator` ([plan](../plans/closed/plan_pwm_p6_loader_and_reload_coordinator.md)) | done 2026-12-22, 7 steps, commits dc858acb4, d6234f373, eaa0a3986, 2bef68bc9, c2fd932bc, 5a1137086, 202df1f28; PWM is 1,743 lines (the fourth helper is owner-accepted; the 300-500 line target waits for P7) | M |
| P7 write chokepoint as a pipeline ([plan](../plans/closed/plan_pwm_p7_write_chokepoint_pipeline.md)) | done 2026-12-23, commits 1f96a2629..87eafab3b (Steps 1-5), cd51ba16b (Step 6), 520971cd91 (Step 7); `WriteChokepoint` holds the chokepoint, `EditAttributionState` the attribution rules; PWM is 746 lines. P7 is interim (Decision Q16): the 300-500 aim is re-checked when the `IWorkspaceHealthReporter`/`ISolutionCandidateSource` plan and the test-double plan are designed. Remaining bulk: those two interfaces, the test seams, and the watcher accept, drift and `LoadSolutionAsync` forwarders pinned by `PersistentWorkspaceManagerApiSnapshotTests` | L |
| After P7: drift, status and candidate finding off PWM, views marked ([plan](../plans/closed/plan_pwm_extract_drift_status_candidates.md)) | done 2026-12-24, commits d05bc0c63..b63786f16 (8 steps); PWM is 525 lines | M |
| After P7: the test double runs the real manager over an in-memory file system ([plan](../plans/closed/plan_pwm_test_double_real_hub.md)) | done 2026-12-25, commits 6691c96f2, 2af624746, 04206cc80 (3 steps) | L |

## Motivation

`RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs` (PWM) is 3,435 lines (measured 2026-12-18; method count: see source), and implements `IDisposable`
plus 10 interfaces (`PersistentWorkspaceManager.cs:47`). `plan_split_persistent_workspace_manager.md` moves the easy
pieces out (about 400 lines); its deferred follow-ups F1-F7 reach about 1,450 lines at best, with the remaining code
split across partial files rather than given boundaries. Line numbers below are from HEAD on 2026-11-30 and shift as
that plan lands.

Why the class resists splitting (from two read-only investigations on 2026-11-30, session e4):

1. **State with no boundary.** `_workspace`, `_solutionLock`, `CurrentSolution`, `_workspaceVersion` and the load
   timestamps are plain fields read and written at about 100 sites; `_workspaceVersion` is passed by `ref` to
   `Interlocked.Increment` at six sites. A helper that needs this state must reach back into the class, which is why
   `MoveMember` and `ExtractClassWithForwarders` refuse the clusters (plan Q13 probe).
2. **Change tracking with mixed roles.** Seven collections look like one mechanism but do five jobs:
   echo admission (`_internalChanges`, `_knownFileHashes`), work queue (`_pendingChanges`), drift visibility list
   (`_externalChanges`), per-agent observed content (`_observedHashes`), encoding and guard state
   (`_knownFileBomPresence`, `_foldRefusedFiles`). Only echo admission is duplicated. The rollout comment at
   `PersistentWorkspaceManager.cs:58-66` calls `_externalChanges` a suppression mechanism, but since the write latch was
   removed (comment at 2449) it is the list `AdminTools` and the Build drift hint read.
3. **Lock rules live in comments.** Order is edge gate -> `_solutionLock` -> OS write lock -> `FilePathLock`; no
   inversion or re-entry was found, but about 12 members assume a held lock with no `Locked` suffix (only
   `SwapInFreshWorkspaceLocked` has one). `_solutionLock` is held across a full MSBuild reload in the debounce (~1822)
   and across OS-lock waits of up to 10 s, so every read through `GetCurrentSolutionAsync` (2124-2146) stalls behind it.
4. **Policy inline in the mechanism.** `ApplyProposedChangesCoreAsync` (2345-3005, ~660 lines) carries the refusal
   guards (halt, stale workspace, ledger, EOL, stale read, fold pending, concurrent edit and others; 11 in total per the
   plan's design review, full list not re-verified here) as one method.
5. **Roles reached by cast, not by DI.** Only `ISolutionProvider`, `IWorkspaceManager` and `IWorkspaceReader` are
   registered, as forwards to the PWM singleton (`RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs:43-45`).
   The other role interfaces are reached by casting the instance (the three `IScopedOperationLedger` casts were replaced by the `OperationLedger` accessor on 2026-12-18; `ISymbolResolver` is reached through `Symbols`; other cast sites: see source): `HaltInfo` from four casts
   (`RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs:865-868`), six `(IWorkspaceReader)_workspaceManager`
   casts (`SymbolRelationshipService.cs:267`, `ForwarderRetargetEngine.cs:24`, `RefactoringStructuralService.cs:101`,
   `CoreRefactoringService.cs:60,83`, `RefactoringSignatureService.cs:200`). Seven sites use
   `as`/`is` (`WholeFileWriteService.cs:924`, `EditAttributionFindings.cs:88`, `WriteRefusal.cs:72`,
   `WorkspaceFileEditService.cs:538,609,705`, `SolutionLoadState.cs:135`): if a role moved to another object they would
   silently return null and disable the feature. Four places resolve the concrete type
   (`ServiceRegistrationExtensionsBasic.cs`, 17 hits; `LargeResultOffloadFilter.cs:27`; `BreakerFilters.cs:94`;
   `ToolResultMarshaller.cs:71`).
6. **Defects found on the way** (INBOX, 2026-11-30 16:32; all fixed 2026-12-07 by `68648939e`, `CLOSED.md:1137-1138`):
   BOM state was never refreshed on write; delete-fold kept the hash baseline; renames ignored the old path; the
   `_pendingChanges` snapshot-then-clear race lost entries; the chokepoint `finally` leaked `_solutionLock` if the lease
   dispose threw. Regression tests: `WorkspaceWatcherFoldTests` (BOM, delete-fold, rename, debounce snapshot) and
   `CrossProcessWriteLockChokepointTests.LeaseDisposeThrows_SolutionLockAndOsLockAreReleased`
   (`plans/closed/plan_pwm_p0_regression_tests.md`).

A prior attempt to consume only the narrow interfaces was abandoned (owner): callers then had to instantiate several
objects or new types implementing a subset of interfaces, and finding which type supplied a capability needed a
cheat-sheet. The design below keeps a single object to construct and to discover from.

## Proposal

### Target shape (decided)

PWM stays the one object a host or test creates. It implements only the workspace API proper and exposes every other
role as a named property:

```csharp
public sealed class PersistentWorkspaceManager
    : IWorkspaceManager, ISolutionProvider, IWorkspaceReader, IWorkspaceMutator, IDisposable
{
    public WorkspaceBreakers Breakers { get; }            // .Manual, .Orientation, .Unrecoverable
    public IScopedOperationLedger OperationLedger { get; }
    public IRateLimiter RateLimiter { get; }
    public ISymbolResolver Symbols { get; }
    public IObservedContentLedger ObservedContent { get; }
    public IWorkspaceLoadTracking LoadTracking { get; }   // reload failure, background reload, edge gate (WorkspaceLoadTracker)
    public IEditAttributionState EditAttribution { get; } // attribution ledger, edit effects (EditAttributionState; also owns the attribution rules since P7)
}
```

- **Construction:** one constructor builds every role. Tests replace one role through an internal overload taking a
  roles record (`defaults with { OperationLedger = fake }`); no subset types.
- **Discovery:** `pwm.` lists every capability. `services.AddPersistentWorkspace()` registers PWM and every role
  interface (`sp => sp.GetRequiredService<PersistentWorkspaceManager>().OperationLedger`, ...); that method is the
  in-code cheat-sheet. Host and test helpers (`Tests.Support.Basic/TestEngines.cs:42`) call the same method.
- **Consumer rule:** production engines and tools inject the narrow interface they need; the hub is for hosts, tests
  and orchestration code. This is a convention, not enforced.
- **Placement:** helpers in `RoslynSentinel.Engines.Core.Workspace` beside PWM (D-Q106 closed; `WorkspaceKernel` is the first),
  `internal` unless a property exposes them (plan Q16).

### Helper rules (decided)

- A helper owns its fields outright and exposes intention-named methods. Passing a shared `readonly` collection into a
  helper constructor is allowed only as a migration slice; the field moves into the helper in a later slice.
- Fields that are reassigned or are value types (`_workspace`, `CurrentSolution`, `_workspaceVersion`, timestamps,
  watcher flags) cannot be shared by reference; they live in `WorkspaceKernel` or in the helper that owns them.
- Tests that reflect on private names get a test seam on the helper in the slice that moves the member. The reflection
  sites on `_knownFileHashes` and `_foldRefusedFiles` are gone (P4). The remaining reflection site is
  `ReloadWorkspaceFromDiskAsync` (`WorkspaceDebounceReloadTests`); the watcher plan removed the `OnDebounceTimerElapsed`
  reflection (the method is now `OnDebounceElapsedAsync`).

### Test doubles (consequence, owner-endorsed 2026-11-30)

`FakeWorkspaceManager` reimplements 13 interfaces by hand, including its own observed-hash ledger
(`RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs:20`); `ObservedContentLedgerFakeParityTests` exists only to keep that
copy in step with production. Once roles are separate objects, a test double holds real roles and fakes only what is
expensive or has side effects:

| Role kind | In a test double |
| --- | --- |
| Pure in-memory state (breakers, scoped ledger, rate limiter, observed ledger, load tracker) | the production object |
| Solution-dependent (`SolutionReader`, symbol resolution) | the production object over a kernel seeded with an in-memory `AdhocWorkspace` solution |
| Disk, timers, OS locks (watcher, chokepoint writes, `FileBaseline` disk reads, cross-process lock) | faked, or the production object behind a file-system seam (P6/P7 add the seam if wanted) |

End state: the double is the real hub built with an in-memory kernel and no watcher, through the roles-record
constructor (`defaults with { OperationLedger = fake }`); `FakeWorkspaceManager` shrinks to a factory or goes away, and
parity tests go away for every shared role. Caveat: tests that relied on a fake's simplification (for example a breaker
that never trips) surface when the real role is used; each is found and fixed in the phase that swaps the role in.

### Phases

Each phase leaves a green, shippable state. Size tags: S, M, L, DS (needs a design session).

**P0 - Defect fixes (S-M, independent).** DONE 2026-12-07 by `68648939e` (all five defects, plus re-baselining structural
hashes after a failed post-write reload). The two untested fixes (pending-queue race, throwing lease dispose) got their regression
tests from `plans/closed/plan_pwm_p0_regression_tests.md`. Remaining gaps, left as is: the BOM refresh covers only files found by the
pre-image read, and the fold's delete branch runs only for `.cs`.

**P1 - DI step zero (M, no PWM change).** Add `AddPersistentWorkspace()` registering all 17 interfaces as forwards to
the singleton. Replace casts with constructor injection in slices, `as`/`is` sites first (they fail silently). Give
`FakeWorkspaceManager` the five interfaces it lacks today (`IWorkspaceReloadFailureProvider`,
`IEditAttributionLedgerProvider`, `IEditEffectIndexProvider`, `IEdgeGateLeaseSource`, `IBackgroundReloadSource`) or a
role property for each. After P1 no consumer depends on PWM implementing a role interface. Done 2026-11-30; left out by decision D6: the 94 READCHOKEPOINT-CAST sites (removed 2026-12-17, 12351fd64..64430748a: only 4 of 16 classes needed a retype), the ledger (P2) and the ValidateAndApplyHelper conversion (follow-up F-P1a, done 2026-11-30 by plans/closed/plan_validate_and_apply_service.md).

**P2 - Roles that are ready now (S-M, public-API exception). DONE IN PART 2026-12-18** by
[plans/closed/plan_pwm_p2_role_interface_removal.md](../plans/closed/plan_pwm_p2_role_interface_removal.md). Done: the
three breakers (`_mutationBreaker`, `_orientationBreaker`, `_unrecoverableBreaker`), `IRateLimiter` (`ToolCallRateLimiter`)
and `IObservedContentLedger` (`ObservedHashLedger`) left PWM and `IWorkspaceManager`; they are reached through the
accessors `Breakers`, `RateLimiter` and `ObservedContent`. That is 5 of the 7 interfaces. Not done in this phase; the follow-up was done 2026-12-18 by plans/closed/plan_pwm_p2_followup_ledger_and_symbol_resolver.md (Steps 1-7). Its original scope:
`IScopedOperationLedger` (`_ledger`; its opener logic moves into its own object first) and `ISymbolResolver`
(`SymbolResolver`; `ResolveFromWireAsync` needs the active tool surface and a solution source). Each needed a design
decision first. `ResolveFromWire` is an `ISolutionProvider` member and `CountLines` is a private chokepoint helper, so
neither belongs to `ISymbolResolver` and neither moves. `WorkspaceBreakers` is a public sealed record in
`RoslynSentinel.Common.CallGuards`. PWM is in `RoslynSentinel.Engines.Core.Workspace`, not Common. The original forwarder
line ranges (3715-3787, 3874-3937) were from HEAD on 2026-11-30.
Breaker cleanup, last in P2 (done 2026-12-18): once no class implements more than one breaker interface (PWM, `IWorkspaceManager` and
`FakeWorkspaceManager` no longer carry them), drop the `new bool IsTripped()` / `new string? StateMessage()`
redeclarations on `IManualCircuitBreaker`, `IAutomaticCircuitBreaker` and `IUnrecoverableBreaker`
(`ICircuitBreaker.cs:21-28, 51-52, 89-90`; they exist only so one class can give each breaker its own body), delete
PWM's throwing `ICircuitBreaker` members and `AmbiguousBreakerView`, and remove the disambiguation casts
(`ServerStatusTools`, `AsyncifyTools`). `Reset()` stays off `ICircuitBreaker` (the unrecoverable breaker keeps no reset
path) and `IAutomaticCircuitBreaker.StateMessage(Func<string, bool>?)` stays.

**P3 - Kernel with lock API (M, DS). IMPLEMENTED 2026-12-20 (steps 1-3, commits 8ed40c4b0, 7456f689b, ac3ced9df, 2e324da64) by
[plans/plan_pwm_p3_workspace_kernel_and_lock_api.md](../plans/closed/plan_pwm_p3_workspace_kernel_and_lock_api.md).** P3 is the kernel and
the lock API only; lock-free reads are parked ([idea](../ideas/idea_lock_free_reads_and_concurrent_call_token.md)). The helpers live in
`RoslynSentinel.Engines.Core.Workspace` (D-Q106 is closed). The chokepoint has no version checks, so the kernel adds none.
`WorkspaceKernel` (internal sealed) owns `_workspace`, `Solution`, version, the in-process semaphore (formerly `_solutionLock`)
and load timestamps (plan deferred Step 6), plus:
- **Lock API.** `EnterWriteAsync(...)` returns a `WorkspaceWriteScope` that holds the semaphore; `AcquireOsLockAsync` on the scope
  takes the OS lock, and disposing the scope releases the OS lock then the semaphore (fixes the unnested `finally`). Members that
  need the lock take the scope as a first parameter, so code without it cannot call them. The scope must survive `await`, so it is
  a class, not a `ref struct`.
- **Reads (no lock-free change).** `GetCurrentSolutionAsync` reads through `ReadAfterWritersAsync`, which still waits for in-flight
  writers and logs a warning (`SlowReadWaitEvent`) when the wait is 250 ms or more. Lock-free reads (owner preference: publish the
  immutable `Solution` with a volatile write and read it without the lock, so reads during a reload see the previous solution) are parked.

**P4 - State helpers (M-L, DS for FileBaseline). DONE 2026-12-21, commits 9e79f22e6..13783bb08, by
[plans/closed/plan_pwm_p4_state_helpers.md](../plans/closed/plan_pwm_p4_state_helpers.md).** Helpers as built, all in `RoslynSentinel.Engines.Core.Workspace`:
- `FileBaseline` (`PersistentWorkspaceManager._fileBaseline`): the former `_knownFileHashes` and `_knownFileBomPresence` as two maps behind one API
  (`RecordHash`, `RecordBom`, `RemoveHash`, `TryGetHash`, `TryGetBom`, `Clear`), plus the expected-write registry that was `_internalChanges`, moved
  unchanged (`ExpectWrite`, `TryGetFreshExpectedWrite`, `PruneExpired`, `EchoWindow` 5 s, an injected `TimeProvider`). It does NOT retire
  `_internalChanges`: the hash gate only sees Changed/Created events and a new file has no baseline until after the write, so the registration before
  the write still covers own deletes and creates; retiring it is a follow-up together with the registry questions of open question 4.
  `RegisterOwnWrites` stays a PWM orchestration of baseline plus drift clear.
- `PendingFoldQueue` (`_pendingFolds`): the former `_pendingChanges`, a set with `Enqueue`, a non-removing `Snapshot`, `Remove` and `Requeue`.
- `DriftList` (`_driftList`): the former `_externalChanges`, a lock-guarded set with `Add`, `Snapshot`, `Clear`, `Remove`.
- `WorkspaceLoadTracker` (`_loadTracker`): load state, reload failure, `_unfoldedFiles`, `_foldRefusedFiles`, `_foldedAtUtc` (reads the kernel).
- `PathKeys.Of(string)`: the one I/O-free route from a string to the `FilePathWrapper` key every helper uses.
- `ObservedHashLedger` was P2 (`_observedLedger`).
- Deviations from the text above: two maps (hash and BOM) behind one API instead of one entry per path (a delete removes the hash and keeps the BOM);
  `RegisterOwnWrites` is not one call (it spans two helpers); `_internalChanges` moved instead of retired. PWM is 3,187 lines after P4.
- Left for P6, each with a `// TODO: P6` marker in PWM: `_failedChangesCache`, `_workspaceLoadErrors`, the watcher flags (`_watcherOverflowed`,
  `_watcherErrored`) and the debounce state (`_debounceRetryCount`, `_foldFailureReloadQueued`).

**P5 - Kernel-dependent role interfaces (M, public-API exception).** Move `IWorkspaceReloadFailureProvider`,
`IBackgroundReloadSource`, `IEdgeGateLeaseSource` to `LoadTracking` and `IEditAttributionLedgerProvider`,
`IEditEffectIndexProvider` to `EditAttribution` (plan deferred Step 13). Done 2026-12-22: PWM is down to the 4 core
interfaces plus `IWorkspaceHealthReporter`, `ISolutionCandidateSource` and `IDisposable` (those two move in a later phase).

**P6 - Role helpers (L, DS for the watcher).** `SolutionReader` (thin, built in P6a), `SolutionLoader` plus
`WorkspaceStartupMaintenance` (plan deferred Step 14; the startup maintenance is P6a, the loader is P6b),
`DebouncedFileWatcher` (plan F2, Q5 still open; done by the watcher plan), `DocumentFolder` (fold-on-read, flush,
in-memory updates; P6a), `ReloadCoordinator` (debounce, reload, open, swap, retry; P6b). The swap stays out of the
kernel: the kernel offers a primitive only, and the swap itself belongs to the P6b open-and-swap helper.
`_failedChangesCache` is P7. `OnFileSystemChanged` reduces to: own echo per `FileBaseline` ->
ignore; else enqueue and add to the drift list. `DocumentFolder` reads the watcher overflow through
`() => _fileWatcher.HasPendingOverflow`; no `Func<bool>` migration marker remains.

**P7 - Write chokepoint as a pipeline (L, DS).** Done 2026-12-23. `WriteChokepoint`
(`Engines.Core.Workspace`) keeps the serialised core: lock order, disk write, rollback, baseline and observed-state
record, in-memory update, version bump; there is no cache invalidation. `ApplyCoreAsync` reads as an ordered list of
named guard methods in the code's phases: pre-lock (halt, workspace stale, opener conflict, ledger block, write/delete
overlap, compile gate), kernel lock (concurrent edit, revalidation after a foreign write, OS lock acquire, where
`WriteLockBusy` is a guard), OS lock (pre-image capture, stale read, fold pending, the EOL pre-pass, BOM record), write
(deletes, write loop, rollback), post-write (observed state, edit attribution, edit effects, in-memory sync, result).
Guards refuse by throwing an internal `WriteRefusedException`, caught once in `ApplyCoreAsync`, so the public result
contract is unchanged. The edit-attribution rules (`FindForeignWritesSince`, `RecordAttributions`, `CommitEffects`) live
on `EditAttributionState`. The order is behaviour and is pinned by `WriteChokepointGuardOrderTests` (plan F3); the
opener conflict has its own code `ScopedLedgerOwnedByOtherAgent`. PWM keeps one-line forwarders
(`ApplyProposedChangesAsync`, `RetryFailedChangesAsync`).

### End state

PWM holds the kernel and the role objects, wires them in its constructor, disposes them in order, implements 4
interfaces as forwarders and keeps one or two short orchestrations. Estimated 300-500 lines (estimate from the member
ranges, not measured).

### Mapping to the current plan's follow-ups

| Plan follow-up | Phase here |
| --- | --- |
| F1 `ExternalChangeTracker`/`FileHashBaseline` | P4 (`FileBaseline`, `DriftList`, `PendingFoldQueue`) |
| F2 `DebouncedFileWatcher` | P6 |
| F3 chokepoint stages, long-method splits | P7, P6 |
| F4 cleanup (`_sessionHalted`, `AllowExactRestoreWhenWorkspaceStale`) | unchanged, any time |
| F5 remove `_compilationCache` | done 2026-12-07 |
| F6 kernel and stateful helpers | P3, P4, P5 |
| F7 partial files | replaced by P6/P7 helpers; not needed |

## Alternatives considered, not pursued

- **Consume only the narrow interfaces, no hub** (tried earlier, abandoned): many objects or subset types to construct,
  no way to find which type supplies a capability.
- **Factory returning several objects or a record of roles:** solves construction, but callers still pass several
  objects around and the `as` casts remain.
- **Same namespace or folder only:** helps browsing, does not answer "which type implements `IFoo`". The folder is kept
  for cohesion; a separate namespace adds little.
- **One helper or one per-file `FileStateStore` holding all change-tracking collections:** atomic per-file updates and
  one path key, but the queue needs drain semantics, the observed ledger is per agent and survives reloads, and
  fold-refused state is cleared with the load tracker; it would recreate a small god class.
- **Shared dictionaries passed into helper constructors as the end state:** two owners of one mutable structure, rules
  still spread; kept only as a migration slice.
- **Partial files only (plan F7):** about 1,450 lines with no new boundaries; superseded by P6/P7.
- **Extend `ExtractClassWithForwarders` first** (plan Q21 option B): parked; it fully handles none of the clusters and
  has one consumer (evidence in the plan's Q21 entry).

## Open questions

1. Property names and grouping on the hub (`Breakers` as one object vs three properties; whether `LoadTracking` and
   `EditAttribution` expose the helper type or narrow interfaces).
2. Whether the hub properties also go on `IWorkspaceManager`, so a consumer holding the interface can reach a role
   without the concrete type. Answered 2026-12-18 the other way: `IWorkspaceManager` carries the accessors `Breakers`, `RateLimiter` and `ObservedContent` until a later phase moves consumers to the narrow role (the original recommendation was no; consumers inject the role).
3. Lock-free reads (parked, see the idea doc): which readers, if any, rely on reading the solution under the write lock for
   consistency with a following write. Not traced.
4. Pre-write registry semantics: multiple writers to one path, writes outside the chokepoint (`CreateProject` uses
   `RegisterOwnWrites`, called from `ProjectSetupEngine.CreateProjectAsync`), registry expiry without a time window. Still open; the registry
   moved unchanged into `FileBaseline` in P4.
5. Whether `PathComparison.Comparer` and `OrdinalIgnoreCase` actually differ on the supported platforms. Answered: they do not;
   `PathComparison.Comparer` is `StringComparer.OrdinalIgnoreCase`.
6. Whether `CompilationWarmupCoordinator.OnSolutionReloaded`/`OnWorkspaceSwapped`, called under `_solutionLock`,
   re-enter the manager. Answered (verified 2026-12-22): warm-up does not re-enter PWM.
7. Test host registrations in `RoslynSentinel.Tests.Server` and the full list of tests typed on the concrete class (31 of
   196 references read). P1 sizing depends on both.
8. Which test seams (`SetTestSolution`, `SetTestSolutionRoot`, `SetTestEditAttributionLedger`, `Add*ForTest`) survive once
   tests can construct helpers directly. Answered in P4: the seams stay on PWM and forward; the reflection sites on the moved fields now use
   internal seams on the helpers (`FileBaselineForTest`, `LoadTrackerForTest`).

## Cost / risk

- **Public API:** P2 and P5 remove interfaces from PWM (P5 removes five; PWM keeps eight interface entries); each needs an explicit owner exception like the plan's F5.
  P1 first makes that removal invisible to consumers.
- **Behaviour changes:** lock-free reads (parked, not part of P3) and retiring `_internalChanges` (a follow-up; P4 moved it unchanged into
  `FileBaseline`) change timing and drift noise. No test pinned `_internalChanges` before P4; P4 added echo-suppression
  tests first (`FileBaselineTests`).
- **Tooling:** the stateful clusters are hand-authored (plan Q13: `MoveMember` refuses them; TOOL-GAP recorded there).
  Expect several `implementer-senior`-sized slices in P3, P4 and P7.
- **Coupling that breaks silently:** the `as`/`is` sites (P1), reflection on field names, the ratchets keyed
  `PersistentWorkspaceManager.cs::<member>` (only `WhitespaceRatchetTests` keys a method, now `WriteChokepoint.cs::WriteFilesAsync`), and the constructor shape used by `ActivatorUtilities` (`TestEngines.cs:53`).
- **Sequencing:** `plan_split_persistent_workspace_manager.md` is closed (IMPLEMENTED 2026-11-30, `plans/closed/`), so the phases
  may start; its follow-ups F1-F4, F6, F7 are tracked in TODO.md. The warm-up plan's hook
  calls move unchanged with their enclosing members.
- **Docs:** (fixed in P4's docs step, 2026-12-21) `reference_file_watcher_and_drift_detection.md` disagreed with the source in four places (watch
  patterns omit `*.props`/`*.targets`; handler order omits the no-baseline branch at 1469-1476; it says the
  persisting-mismatch path is untested, but `FoldPendingGuardTests.cs:428` covers it; the `_knownFileBomPresence`
  comment claims a per-write update); `reference_architecture_map.md` changes with P3 and P7.

## Related

- `docs/current/plans/closed/plan_split_persistent_workspace_manager.md` (easy wins; F1-F7, Q13 probe, Q21 decision)
- `docs/current/plans/plan_background_compilation_warmup.md` (hooks in the ctor, swap and reload paths)
- `docs/current/plans/plan_roadmap_layering_and_project_splits.md` Phase 6 (kernel project below `Common`, D-Q106: closed, the kernel lives in `Engines.Core.Workspace`)
- `docs/current/proposals/closed/proposal_extract_class_with_forwarding_members_tool.md`
- `docs/current/ideas/closed/idea_external_drift_hard_blocker.md:179-189` (origin of the staged hash-gate rollout)
- `docs/current/references/reference_file_watcher_and_drift_detection.md`, `reference_architecture_map.md`
- Commit `68648939e` (the P0 fixes) and `docs/current/plans/closed/plan_pwm_p0_regression_tests.md` (their regression tests)
- Memory: `feedback_common_not_a_junk_drawer`, `project_pwm_composition_redesign_design`
