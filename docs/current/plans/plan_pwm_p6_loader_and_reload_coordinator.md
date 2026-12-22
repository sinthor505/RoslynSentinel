# Plan: PWM P6b - extract SolutionLoader, the open-and-swap helper and ReloadCoordinator from PersistentWorkspaceManager

**Status:** DRAFT 2026-12-22. plan-design parked after phase 2 (grounding): finish it once the watcher plan is implemented and P6a is implemented or in flight. 4 owner decisions open, 1 re-grounding pass needed.

**Part of:** [PWM composition facade proposal](../proposals/proposal_pwm_composition_facade.md), phase P6, part b. Siblings: P6a [plan_pwm_p6_role_helpers.md](closed/plan_pwm_p6_role_helpers.md)
(APPROVED, commit 09426df7b), the watcher [plan_pwm_p6_debounced_file_watcher.md](closed/plan_pwm_p6_debounced_file_watcher.md) (APPROVED, commit 24b07240d).

## How to finish this draft (for the session that picks it up)
Re-invoke `/plan-design` on this file after the watcher plan's Step 5 is implemented. Then:
1. Re-ground against the new source (the line numbers below are HEAD 24b07240d, before the watcher and P6a land): `OnDebounceElapsedAsync` (renamed), the
   `DebouncedFileWatcher` calls inside it, `SetupWatcher`/`SetupOutOfTreeWatchers`, `DocumentFolder`, the kernel lock-root members.
2. Settle the four owner decisions below (post each as a write-up first; the owner has seen none of them yet).
3. Write the steps (outline at the end), run `scripts/Verify-PlanAnchors.ps1`, run the readiness gate (nine or more steps: reviewer per batch plus a seams
   reviewer), then final direction check and APPROVED.

## Problem
After P6a and the watcher plan, `PersistentWorkspaceManager.cs` (PWM) still holds the explicit load (`LoadSolutionAsync`, five overloads, a main body of
about 228 lines), the open and swap of a fresh MSBuild workspace, the debounce handler (full reload, fold, retry), the background reload after a write,
the load errors, and four structural-hash helpers. Their state (`_workspaceLoadErrors`, `_debounceRetryCount`, `_foldFailureReloadQueued`) has no owner
(`TODO: P6` markers). Source: proposal phase P6; plan_split Q2/Q5 history; grounding 2026-12-22 (below).

## Original intent
Same as P6a (confirmed by the owner 2026-12-22; the parent phase is one intent):
- **Goal:** move the remaining mechanism out of PWM into named role helpers; PWM stays the single object a host or test constructs and keeps wiring and orchestration.
- **Non-goals:** the write chokepoint as a pipeline (P7); lock-free reads (parked); new role interfaces on PWM; behaviour changes (refusal codes, texts, lock order stay identical).
- **Hard requirements:** each helper owns its state outright; lock order edge gate -> kernel lock -> OS write lock -> `FilePathLock` unchanged; reflection-based tests get
  seams on the helpers; Build 0 errors and test baseline 0 failures after every step.
- **Aims:** PWM about 1,500 lines smaller across P6a, the watcher plan and P6b; a file-system seam only if cheap.
- **Parent target state:** PWM holds the kernel and role objects, wires them in its constructor and implements four interfaces as forwarders (about 300-500 lines).
- **Interim here:** the chokepoint (P7) still calls the coordinator through one entry point for its post-write background reloads.

## Decision
- 2026-12-22, inherited from P6a's Decision log: Q2 chose three helpers (`SolutionLoader`, `ReloadCoordinator` and a shared open-and-swap helper; loader and coordinator
  depend on the shared helper, never on each other); lock discipline stays with the callers; the swap is not a kernel operation; `_failedChangesCache` is P7; the five
  `LoadSolutionAsync` overloads and `GetWorkspaceLoadErrors` stay on PWM as forwarders (API snapshot pinned); the public constructor is unchanged.
- 2026-12-22, grounding corrected two premises of that Q2 entry (explorer report, HEAD 24b07240d; see Grounding). It must be restated in the owner's words before APPROVED:
  (a) the explicit load does not use `OpenFreshWorkspaceAsync`; it creates and opens its own MSBuild workspace inline, with a different error handler, a "swap a project-failed
  solution in" rule and "keep the partial solution on a first-load throw". The shared helper therefore covers the swap, `OpenFreshWorkspaceAsync` (the two reloads only), the
  `OpenSolutionOverride` seam and the shared MSBuild property dictionary, not the loader's open.
  (b) the debounce full reload takes no OS lock; `DebounceWait` applies only to the fold branch. The three variants are: explicit load (open inside the kernel scope, no OS lock),
  debounce full reload (open inside the kernel scope, no OS lock, unbounded scope wait), background reload (open outside the lock, brief scope to swap).
- 2026-12-22, decided without asking (report): the reload variants do not run the load's post-load wiring (watcher setup, hash repopulation, maintenance, drift clear); they omit it
  on purpose and P6b keeps it that way. Three hypotheses are filed in INBOX instead of fixed (stale out-of-tree watchers after a reload, unguarded second background reload,
  structural hashes recorded at swap time); the plan's steps leave a `// TODO:` at each spot and change no behaviour.

## Grounding (2026-12-22, explorer at HEAD 24b07240d; pre-watcher, pre-P6a line numbers)
Verified unless marked hypothesis.
- `LoadSolutionAsync`: overloads at 506, 513, 524 (on `IWorkspaceMutator`), 540 (5-arg with trigger kind, PWM only), 546 (main body, 6-arg with `startAfter`, PWM only). Production callers:
  `WorkspaceProjectManagementService.cs:811` (4-arg), `PostStartupActions.cs:44` (6-arg). About 188 test call sites, about 160 of them the 1-arg form; 6-arg in tests only in
  `WorkspaceReloadFailureStatusTests`. `FakeWorkspaceManager` implements the first three only.
- Main body phases (in order): resolve path and record request; timeout CTS; `BeginLoadTracking`; optional `startAfter` wait; take the kernel scope; create the MSBuild workspace
  and failed-handler; open through `OpenSolutionOverride`; failure branches (cancelled, threw with a usable old solution, threw on first load keeping the partial solution, a project failed:
  swap it in anyway); set `SolutionPath`; swap (`prune: false`, `clearReloadFailure: false`); clear edit effects if the solution file changed; `ServerBinaryStaleness.LoadedSolutionDirectory`;
  `SetupWatcher`/`SetupOutOfTreeWatchers`; clear the drift list and `FileMoveMemory`; `PopulateKnownFileHashes`; zero-project throw; success marks; maintenance, warm-up `OnSolutionLoaded`, repo probe;
  release; timeout and general catches record the failure; finally demotes Failed to Loaded if a usable solution remains and calls `EndLoadTracking`.
- Shared structural-hash cluster (four members, used by all variants, placed by no earlier decision): `RecordStructuralFileHashes` (swap), `PopulateKnownFileHashes` (explicit load),
  `RecordBuildConfigFileHashes` (debounce full reload), `RebaselineStructuralFileHashesAfterProjectLoadFailure` (debounce and background catches); about 110 lines; they read `SolutionPath`,
  the solution, `_fileBaseline` and the logger.
- `SwapInFreshWorkspaceLocked(scope, workspace, solution, pruneInternalChanges, clearReloadFailure)`: order is structural hashes, set workspace and publish, warm-up swapped, mark loaded and bump
  version, optional prune, optional mark success plus clear reload failure, dispose the old workspace. Callers: the explicit load, the debounce full reload, the background reload.
- `OnDebounceTimerElapsed` phases: disposed check; scope; snapshot pending and remove; read-and-clear both fault flags (the watcher plan replaces this with `TakeFaults`); no solution: return;
  full-reload branch (open, swap, warm-up reloaded, build-config hashes) or fold branch (OS lock with `DebounceWait`, `ApplyInMemoryDocumentUpdatesAsync`, release); reset retry count; catches
  (one retry via the timer, then record failure and re-baseline on a project-load failure); finally dispose scope. `_foldFailureReloadQueued` is not used here, only in the chokepoint.
- Post-write reloads: the chokepoint's finally calls `RunTrackedBackgroundReload` twice (a fold-failure block guarded by `_foldFailureReloadQueued`, and a `needsFullReload` block with no guard) and
  `ReloadWorkspaceFromDiskAsync` (open outside the lock, brief scope to swap, `RecordReloadFailure(oldWorkspaceKept: true)` on failure, second scope to re-baseline on a project-load failure).
  The coordinator needs one entry point for that finally; the chokepoint itself is P7.
- `_workspaceLoadErrors` (`List<string>`): 4 writes in the loader (clear, handler add, catch add, no-projects add), reads in the loader and unlocked in `GetWorkspaceLoadErrors`
  (`IWorkspaceHealthReporter`; production consumer `WorkspaceHealthMiscService.cs:152`). The reloads never write it, so it always reflects the last explicit load. It belongs to the loader.
- Test seams: `OpenSolutionOverride` 22 code uses in 4 classes (`WorkspaceDebounceReloadTests` 13); reflection on `ReloadWorkspaceFromDiskAsync` at `WorkspaceDebounceReloadTests.cs:298`;
  `DebounceRetryDelayMs` set at 6 sites in 2 classes (needs a PWM forwarder); `PostWriteFoldOverride` (P6a leaves it on PWM); `AfterPendingSnapshotForTest`.
- Tests per variant exist (`WorkspaceReloadFailureStatusTests`, `SolutionLoadStatusTests`, `WorkspaceBrokenProjectReloadTests`, `WorkspaceDebounceReloadTests`, `WorkspaceReloadTrackingTests`,
  `WorkspaceWarmupWiringTests`, `EditEffectSolutionSwitchTests`, `AnalyzerRuleStoreWorkspaceLoadTests`, `DebounceFoldWriteLockTests`).
  Not pinned: that an explicit load or a debounce reload holds the kernel scope while the open is gated, and that the background reload does not; first-load-throws-but-projects-remain.
  A pinning step comes first (P0/P4 approach): gate an open through `OpenSolutionOverride` and check that a second `EnterWriteAsync` waits (explicit load, debounce) or completes (background).
- Related: INBOX 155 and 157 (state holders), 147-148 (`ServerBinaryStaleness`, `ServerActivityTracker` are Common statics the loader keeps using), the three hypotheses filed 2026-12-22.

## Open owner decisions (not yet asked)
- **D1. Shared open-and-swap helper, restated.** With the corrected premises it holds the swap, `OpenFreshWorkspaceAsync`, `OpenSolutionOverride` and the property dictionary; the loader keeps its
  inline open. Options: keep the three-helper shape (recommended: still the cleanest dependency direction, the loader and coordinator both use the swap and the seam); or fold the shared
  helper into the loader and let the coordinator depend on the loader's two primitives (two helpers); or give the explicit load a diagnostic callback and keep-on-throw mode so
  `OpenFreshWorkspaceAsync` serves all three (a larger change with a behaviour risk). Reopens P6a Q2 only in content, not in direction.
- **D2. Home of the four structural-hash members.** Options: a small `StructuralBaselineRecorder` (about 110 lines; kernel, `FileBaseline`, logger; recommended: all three
  variants and two catch blocks use it); inside the open-and-swap helper (the swap already calls the first one, but the other three have nothing to do with opening); stay on PWM (leaves
  about 110 lines and a reach-back into PWM from two helpers).
- **D3. The chokepoint's entry point (P7 boundary).** Options: one coordinator method `RunPostWriteReloads(bool foldFailed, bool needsFullReload)` that takes over both blocks and
  `_foldFailureReloadQueued` unchanged, including the unguarded second block (recommended: no behaviour change, P7 replaces it); or two methods, one per block.
- **D4. Pinning-test scope.** Which of the three lock-discipline pins are added before the move (recommended: all three plus first-load-keeps-partial-solution; effort S each).
Implementer defaults to write into the steps: five overloads stay as PWM forwarders; the loader owns `_workspaceLoadErrors` and PWM keeps `GetWorkspaceLoadErrors` as a forwarder; `DebounceRetryDelayMs`
and `MaxDebounceRetries` move to the coordinator with a PWM forwarder for the internal setter; `OpenSolutionOverride` moves to the shared helper with a PWM forwarder (22 test uses stay unedited);
`AfterPendingSnapshotForTest` stays a PWM seam passed as a delegate; the reflection on `ReloadWorkspaceFromDiskAsync` is replaced by an internal seam on the coordinator; dispose order is preserved
(timer and watchers per the watcher plan, then workspace, then kernel) and commented; the three hypotheses get a `// TODO:` each and no behaviour change.

## Steps (outline only; sizes and files are set when the plan is finished)
1. Pinning tests for the three lock disciplines and first-load-keeps-partial-solution (tests only; before any move).
2. Skeletons of the three (or four, D2) helpers with final signatures (contract skeleton step, `NotImplementedException` bodies, `TODO: implement (Step n)`).
3. Structural-hash helper (D2) moved; PWM forwards.
4. Open-and-swap helper moved (`OpenFreshWorkspaceAsync`, `SwapInFreshWorkspaceLocked`, `OpenSolutionOverride`, property dictionary); PWM callers retargeted.
5. `SolutionLoader`: the five overloads' bodies, the post-load wiring, `_workspaceLoadErrors`; PWM overloads become forwarders.
6. `ReloadCoordinator`: `OnDebounceElapsedAsync`, `ReloadWorkspaceFromDiskAsync`, retry state, the chokepoint entry point (D3); the reflection test moves to the seam.
7. Stub search (no `NotImplementedException` left), docs (proposal, architecture map, watcher reference, INBOX 155/157, TODO.md), verification gates (Build, ratchets, named test classes, PWM line count).

## Out of scope
The watcher (its own plan), P6a's helpers, the write chokepoint (P7: `_failedChangesCache`, the guards), lock-free reads, new role interfaces, retiring `_internalChanges`, fixing the three
hypotheses, a file-system seam, shrinking `FakeWorkspaceManager`.

## Risks and open decisions
- The watcher plan rewrites `OnDebounceTimerElapsed` and `SetupWatcher`/`SetupOutOfTreeWatchers`; P6b must be re-grounded on the landed code, not this report's line numbers.
- P6a and the watcher plan and P6b all edit `PersistentWorkspaceManager.cs`: never concurrently; the later run rebases (agreed with the watcher session 2026-12-22).
- The three explorer hypotheses are unreproduced; none is a P6b blocker.
- `ServerBinaryStaleness.LoadedSolutionDirectory` and `ServerActivityTracker` are Common statics (INBOX 147-148): the loader keeps calling them; no layering change here.
