# Plan: PWM P6b - extract SolutionLoader, the open-and-swap helper, StructuralBaselineRecorder and ReloadCoordinator from PersistentWorkspaceManager

**Status:** IMPLEMENTED 2026-12-22. All seven steps done (dc858acb4, d6234f373, eaa0a3986, 2bef68bc9, c2fd932bc, 5a1137086, 202df1f28 plus the closing docs commit). PWM landed at 1,743 lines (the plan expected about 1,800).

**Part of:** [PWM composition facade proposal](../../proposals/proposal_pwm_composition_facade.md), phase P6, part b. Siblings (both landed): P6a [plan_pwm_p6_role_helpers.md](plan_pwm_p6_role_helpers.md),
the watcher [plan_pwm_p6_debounced_file_watcher.md](plan_pwm_p6_debounced_file_watcher.md).

## Problem
After P6a and the watcher plan, `PersistentWorkspaceManager.cs` (PWM, 2,526 lines at HEAD a5801010e) still holds the explicit load (`LoadSolutionAsync`, five overloads, a main body of
about 228 lines), the open and swap of a fresh MSBuild workspace, the debounce handler (`OnDebounceElapsedAsync`, about 181 lines), the background reload after a write
(`ReloadWorkspaceFromDiskAsync`), the load errors, four structural-hash helpers and the watcher setup (`SetupWatcher`, `SetupOutOfTreeWatchers`). About 770 lines in all. Their state
(`_workspaceLoadErrors`, `_debounceRetryCount`, `_foldFailureReloadQueued`) has no owner (`TODO: P6` markers). Source: proposal phase P6; plan_split Q2/Q5 history.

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
- 2026-12-22, inherited from P6a's Decision log: Q2 chose three helpers (`SolutionLoader`, `ReloadCoordinator` and a shared open-and-swap helper); lock discipline stays with the
  callers; the swap is not a kernel operation; `_failedChangesCache` is P7; the five `LoadSolutionAsync` overloads and `GetWorkspaceLoadErrors` stay on PWM as forwarders (API snapshot pinned);
  the public constructor is unchanged.
- 2026-12-22, grounding corrected two premises of that Q2 entry and both still hold at HEAD a5801010e:
  (a) the explicit load does not use `OpenFreshWorkspaceAsync`; it creates and opens its own MSBuild workspace inline, with a different error handler, a "swap a project-failed solution in" rule
  and "keep the partial solution on a first-load throw". The shared helper therefore covers the swap, `OpenFreshWorkspaceAsync` (the two reloads only), the `OpenSolutionOverride` seam and the
  shared MSBuild property dictionary, not the loader's open.
  (b) the debounce full reload takes no OS lock; `DebounceWait` applies only to the fold branch. The three variants are: explicit load (open inside the kernel scope, no OS lock, scope wait
  bounded by the load timeout), debounce full reload (open inside the kernel scope, no OS lock, unbounded scope wait), background reload (open outside the lock, brief scope to swap).
- 2026-12-22, decided without asking (report): the reload variants do not run the load's post-load wiring (watcher setup, hash repopulation, maintenance, drift clear); they omit it on purpose
  and P6b keeps it that way. Three hypotheses are filed in INBOX instead of fixed (stale out-of-tree watchers after a reload, unguarded second background reload, structural hashes recorded at
  swap time); Step 7 leaves a `// TODO:` at each spot and changes no behaviour.
- 2026-12-22, plan-design re-grounded at HEAD a5801010e after P6a and the watcher plan landed; the structure holds, only line numbers and a few counts were stale.
- 2026-12-22, D1 (owner chose option A): three helpers kept (`SolutionLoader`, `ReloadCoordinator`, shared open-and-swap helper `WorkspaceOpenAndSwap`); the shared helper holds the swap, `OpenFreshWorkspaceAsync`,
  `OpenSolutionOverride` and the property dictionary, the loader keeps its inline open; loader and coordinator never depend on each other. Why: cleanest dependency direction, no behaviour risk.
- 2026-12-22, D2 (owner chose option A; adds a fourth helper beyond the parent's three): the four structural-hash members move to a new `StructuralBaselineRecorder` (kernel, `FileBaseline`, logger). Why: all three variants and two catch blocks use it.
- 2026-12-22, D3 (owner chose option A): one coordinator method `RunPostWriteReloads(bool foldFailed, bool needsFullReload)` takes both chokepoint blocks and `_foldFailureReloadQueued` unchanged, including the
  unguarded second block. Why: no behaviour change; P7 replaces it.
- 2026-12-22, D4 (owner chose all four): four pins are added before any move (explicit load and debounce full reload hold the kernel scope while the open is gated; background reload does not; first-load-throws
  keeps the partial solution), each effort S, gating via `OpenSolutionOverride` like `ArmGatedReload`. Why: the moves must be provably behaviour-neutral.
- 2026-12-22, Q5 (investigation): no existing test pins first-load-keeps-partial-solution; every throwing `OpenSolutionOverride` lambda in the tests is on a reload after a successful load.
  The new pin therefore needs an arrangement: the override opens the real fixture solution through the workspace (so projects exist) and then throws.
- 2026-12-22, Q9 (probe record): `MoveMember(dryRun: true)` from `PersistentWorkspaceManager` to a new class, two calls, both refused. Call 1: `RecordStructuralFileHashes`,
  `PopulateKnownFileHashes`, `RecordBuildConfigFileHashes`, `RebaselineStructuralFileHashesAfterProjectLoadFailure` -> `StructuralBaselineRecorder` with `oldMember: keepDelegator`:
  TargetIneligible, private `PopulateKnownFileHashes` is still used by `LoadSolutionAsync` (a forwarder cannot be left for a private member). Call 2: `ReloadWorkspaceFromDiskAsync`,
  `OpenFreshWorkspaceAsync`, `SwapInFreshWorkspaceLocked` -> `ReloadCoordinator`: InvalidArgument, bodies use `_kernel`, `_loadTracker`, `_logger`, `_warmup`, `_fileBaseline`, `_disposed`,
  `OpenSolutionOverride`, all also used by staying members. Same outcome as P6a Q5. Decision: the steps are hand-authored (skeleton class with constructor and fields via `CreateFile` in the
  contract-skeleton step, bodies moved with `Member`/`ReplaceSnippet`, PWM members turned into forwarders), as in P4 and P6a; `MoveMember` with `fieldMap` is an unprobed shortcut an
  implementer may try with `dryRun` first, falling back to hand-authoring. Already a recorded TOOL-GAP (plan_split Q13); no new report.
- 2026-12-22, final direction check (owner accepted, parent updated in the same commit): PWM lands at about 1,800 lines (about 9% short of the 1,500-line aim; the 300-500 line target waits
  for P7) and P6b adds a fourth helper beyond the parent's three.
- 2026-12-22, Readiness (plan-design): independent review clean at a5801010e (two rounds; round 2 findings N1-N6 applied; no round 3 needed).
- 2026-12-22, decided without asking (implementer defaults, in the steps): construction cycle watcher <-> coordinator solved with a lambda over `_fileWatcher` as `DocumentFolder` does;
  `SetupWatcher` and `SetupOutOfTreeWatchers` move to `SolutionLoader` (the watcher plan named it their home); the watcher plan's `ReloadCoordinator` interface sketch is adopted and amended
  where the source differs; `OpenFreshWorkspaceAsync` returns a named `OpenedWorkspace` record struct instead of a tuple (checklist item 1; it crosses a helper boundary now); five overloads
  stay as PWM forwarders; the loader owns `_workspaceLoadErrors` and PWM keeps `GetWorkspaceLoadErrors` as a forwarder; `MaxDebounceRetries` and `DebounceRetryDelayMs` move to the coordinator
  with a PWM forwarder for the internal setter; `OpenSolutionOverride` moves to `WorkspaceOpenAndSwap` with a PWM forwarder (23 test uses stay unedited); `AfterPendingSnapshotForTest`
  stays a PWM seam passed to the coordinator as a read-at-call delegate, `PostWriteFoldOverride` stays on PWM untouched (only the chokepoint reads it); the reflection on `ReloadWorkspaceFromDiskAsync` is replaced by an internal seam on the coordinator; dispose order is preserved
  (watcher, then workspace, then kernel) and commented.

### Design review (checklist, 2026-12-22)
1 pass (named `OpenedWorkspace`; the `bool` pair of `RunPostWriteReloads` is two flags, not a tuple). 2 pass (`MaxDebounceRetries`, `DebounceRetryDelayMs` get one home each; the two MSBuild property literals are identical, so the dictionary gets one home in `WorkspaceOpenAndSwap`). 3 pass (reuse `WorkspaceKernel`, `WorkspaceLoadTracker`, `FileBaseline`, `DocumentFolder`, `WatcherPathFilters.ComputeOutOfTreeRoots`; no new shared DTOs).
4 pass (all new files in `Engines.Core.Workspace`, layer `Engines.Core`, each under 400 lines; PWM, over 1500 lines, only shrinks; no `Common` change; no plan in progress touches PWM).
5 pass (forwarders keep every caller; next change to a reload variant touches the coordinator or loader). 6 pass (no wire change, no text matching). 7 below. 8-11 test table below.
12 slice map below. 13 n/a. 14 pass with two recorded differences from the parent text, both owner-chosen (D1 keeps the open-and-swap helper split out of the coordinator, D2 adds `StructuralBaselineRecorder`), and one
shortfall: the Aims line says PWM about 1,500 lines smaller across P6a, the watcher plan and P6b; the measured P6b result (about 1,800) is roughly 9% short of that, and the 300-500 line
target waits for P7. 15 pass (the stub search is a step; no hand-kept list added).
**Item 7, simplest version:** leave the code on PWM and only add the pins. That meets no aim of the parent phase. The chosen design is the smallest that gives each state its owner; the one
extra type (`StructuralBaselineRecorder`) exists because four members serve all three variants, and the alternative (a reach-back into PWM from two helpers) is worse.

## Anchors
Facts the steps rely on (no line numbers).

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceKernel` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceLoadTracker` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.DocumentFolder` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.DebouncedFileWatcher` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.FileBaseline` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WatcherPathFilters` | exists |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.OnDebounceElapsedAsync` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.ReloadWorkspaceFromDiskAsync(System.Threading.CancellationToken)` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.OpenFreshWorkspaceAsync(System.String,System.Threading.CancellationToken)` | exists; private |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.PopulateKnownFileHashes(RoslynSentinel.Engines.Core.Workspace.WorkspaceWriteScope)` | exists |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.RecordStructuralFileHashes(RoslynSentinel.Engines.Core.Workspace.WorkspaceWriteScope,Microsoft.CodeAnalysis.Solution)` | exists |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.SetupOutOfTreeWatchers(System.String)` | exists |
| symbol | `P:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.OpenSolutionOverride` | exists; internal |
| symbol | `P:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.DebounceRetryDelayMs` | exists; internal |
| symbol | `M:RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.RunDebounceElapsedForTestAsync` | exists; internal |
| tool | `MoveMember.dryRun` | parameter exists |
| tool | `MoveMember.fieldMap` | parameter exists |
| probe | `MoveMember` from PWM to a new class | probe record: Decision 2026-12-22 Q9 |
| path | `RoslynSentinel.Engines.Core.Workspace/StructuralBaselineRecorder.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/WorkspaceOpenAndSwap.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/SolutionLoader.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/ReloadCoordinator.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/OpenedWorkspace.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests/WorkspaceLockDisciplineTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests/WorkspaceReloadTrackingTests.cs` | exists |
| path | `RoslynSentinel.Tests/WorkspaceDebounceReloadTests.cs` | exists |
| number | `(Get-Content RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs).Count` | >= 2500 |
| slice | Step 1: 1 files, 4 edits | within tier D1 |
| number | `(Get-Content RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs).Count` | <= 2600 |

## Execution rules
- One `Build`/`RunTest` at a time. After every step: `Build` 0 errors; test baseline 0 failures. Tests run per named class by the dispatcher; implementers do not run tests.
- Every step is text-neutral and behaviour-neutral (refusal codes, texts, lock order unchanged). Moves are hand-authored (Decision Q9). Signatures of moved members are copied verbatim
  from their current PWM declaration; PWM keeps a forwarder only where a caller or test outside the new helper still uses the member (API snapshot `PersistentWorkspaceManagerApiSnapshotTests`).
- PWM is edited by Steps 3-7 in sequence only; never two lanes on it at once. No other plan or session touches it (checked 2026-12-22: tree clean, no plan IN PROGRESS on PWM).
- Lock order and dispose order are comment-pinned where they appear in moved code.

Run mode: Batched, one orchestrator for the whole plan: seven sequential steps all on one file set, a single lane, and Steps 5 and 6 are `implementer-senior` jobs that need supervision.

| Step | Files | Edits | Lane | Tier |
| --- | --- | --- | --- | --- |
| 1 | 1 new test file | 4 tests | test-writer | within limit |
| 2 | 5 new files + PWM | skeleton | implementer-senior | over D1 (6 files) |
| 3 | recorder + PWM | about 10 | implementer-senior | body moves |
| 4 | open-and-swap + PWM + 1 test file | about 10 | implementer-senior | body moves |
| 5 | loader + PWM | about 12 | implementer-senior | M |
| 6 | coordinator + PWM + 1 test file | about 12 | implementer-senior | M |
| 7 | PWM + docs | small | implementer + docs by hand | S |

## Test table
New tests live in `RoslynSentinel.Tests/WorkspaceLockDisciplineTests.cs`, layer engine, fixture: the real `PersistentWorkspaceManager` through `Support.Basic.TestEngines.PersistentWorkspaceManager`
and `SetTestSolutionRoot` to a temp directory, as `WorkspaceReloadTrackingTests` does (heavy fixture justified: the kernel-scope discipline of the real manager is the behaviour under test; a fake
skips it). The open is gated on a `TaskCompletionSource` through `OpenSolutionOverride`; no test asserts elapsed time. A negative check ("the second writer has not completed") uses one
bounded `Task.WhenAny` against a short delay and says so in a comment.

| Test (class.method) | Behaviour | Asserts | Pass criterion |
| --- | --- | --- | --- |
| WorkspaceLockDisciplineTests.ExplicitLoad_OpenGated_SecondWriterWaitsUntilOpenReturns | explicit load holds the kernel scope during the open | a second `ApplyProposedChangesAsync` (a `.cs` write, default token; it waits unbounded on the kernel scope) is not completed while the open is parked on the gate; completes after the gate opens | `IsCompleted` false then true |
| WorkspaceLockDisciplineTests.DebounceFullReload_OpenGated_SecondWriterWaitsUntilOpenReturns | debounce full reload holds the kernel scope during the open | same second writer; the reload is started with `AddPendingChangeForTest(<a .csproj path>)` then `RunDebounceElapsedForTestAsync`, after a real `TestSolutionFixture` load (the handler opens from the workspace's own `CurrentSolution.FilePath`, so a fake-solution load takes the empty-path branch) with the gated override armed after the load; after the gate opens the override calls the default open it captured before arming (`var defaultOpen = manager.OpenSolutionOverride`), so the reload swaps in a real solution | same |
| WorkspaceLockDisciplineTests.BackgroundReload_OpenGated_SecondWriterCompletesWhileOpenIsParked | background reload opens outside the lock | the first write is a `.csproj` write (queues the reload as in `WorkspaceReloadTrackingTests`); the second writer is a `.cs` write, so no second reload is queued; it completes while the open is parked | `IsCompleted` true before the gate opens |
| WorkspaceLockDisciplineTests.FirstLoad_OpenThrowsAfterPartialOpen_KeepsPartialSolutionAndRecordsError | first-load throw keeps the partial solution (the load returns normally) | `ProjectCount` > 0, `SolutionLoadStatus == Loaded`, `LoadTracking.ReloadFailure` non-null with `OldWorkspaceKept == false`, `GetWorkspaceLoadErrors()` non-empty | counts, enum and typed fields, no text |

Existing tests that pin every moved behaviour and must stay green unedited, except the one reflection helper in Step 6: `WorkspaceReloadFailureStatusTests`, `SolutionLoadStatusTests`,
`EditEffectSolutionSwitchTests`, `AnalyzerRuleStoreWorkspaceLoadTests`, `LoadSolutionPathSanitizationTests`, `WorkspaceDebounceReloadTests` (post-write fold failure covers
`RunPostWriteReloads`), `WorkspaceBrokenProjectReloadTests`, `DebounceFoldWriteLockTests`, `WorkspaceReloadTrackingTests`, `WorkspaceWarmupWiringTests`, `WorkspaceWatcherFoldTests`,
`PersistentWorkspaceManagerApiSnapshotTests`, `WorkspaceKernelTests`. Blast radius: 191 `LoadSolutionAsync` call sites (all stay valid through forwarders), 23 `OpenSolutionOverride` uses,
7 `DebounceRetryDelayMs` sets. No tool schema, description or wire change: no schema-budget delta. Baseline: test baseline 0 failures, no measurement and no eval.

## Steps
Slice map: strictly sequential (every step edits PWM; Steps 5 and 6 each need Steps 3 and 4); one lane at a time; no pairs.

### Step 1 - Pinning tests (D4)
- Files: `RoslynSentinel.Tests/WorkspaceLockDisciplineTests.cs` (new)
- Depends on: none
- Effect: text-neutral (tests only)
- Change: write the four tests in the Test table, copying the `ArmGatedReload` gating pattern from `WorkspaceReloadTrackingTests`. The first-load pin makes the override open the real fixture
  solution through the `MSBuildWorkspace` it is given, then throw. Debounce pin: load a real `TestSolutionFixture` (as `WorkspaceDebounceReloadTests` does), arm the gated override after the
  load, queue the `.csproj` with `AddPendingChangeForTest` (not `AddExternalChangeForTest`, which feeds the drift list) and run `RunDebounceElapsedForTestAsync`; do not write the `.csproj`
  on disk (the real watcher would race the test). Second writer: `ApplyProposedChangesAsync` as in the Test table. Mark a test `[NonParallelizable]` with a comment if it uses the real watcher.
- Done when: `Build` 0 errors; the dispatcher runs `WorkspaceLockDisciplineTests` and all four pass on the unmodified PWM (a pin that fails before any move is a RESCOPE, not a test to loosen).
- Defaults: if a pin cannot be arranged cheaply (first-load partial solution), drop only that test, log it in INBOX and continue; unspecified behaviour is a RESCOPE.
- Lane: test-writer. Effort: S.
- Done: dc858acb4 (class-level `[NonParallelizable]`; the background pin uses a temp project, not the fixture; the file was added to the real-PWM ratchet allowlist in 202df1f28)

### Step 2 - Contract skeleton
- Files: `OpenedWorkspace.cs`, `StructuralBaselineRecorder.cs`, `WorkspaceOpenAndSwap.cs`, `SolutionLoader.cs`, `ReloadCoordinator.cs` (all new, `RoslynSentinel.Engines.Core.Workspace`), PWM (construction only)
- Depends on: none (may run after Step 1)
- Effect: text-neutral (new types, no callers)
- Change: one `CreateFile` per new file, definitions first, one compile-green set; all `internal sealed`. Every method has its final signature (copied verbatim from the PWM member it will
  receive, `WorkspaceWriteScope` and `CancellationToken` parameters included) and a body `throw new NotImplementedException(); // TODO: implement (Step n)`.
  - `readonly record struct OpenedWorkspace(MSBuildWorkspace Workspace, Solution Solution)`.
  - `StructuralBaselineRecorder(WorkspaceKernel, FileBaseline, ILogger)`: `PopulateKnownFileHashes`, `RecordStructuralFileHashes`, `RecordBuildConfigFileHashes`,
    `RebaselineStructuralFileHashesAfterProjectLoadFailure`.
  - `WorkspaceOpenAndSwap(...)`: `OpenFreshWorkspaceAsync` (returns `Task<OpenedWorkspace>`), `SwapInFreshWorkspaceLocked`, property `OpenSolutionOverride`, the MSBuild property dictionary.
  - `SolutionLoader(...)`: `LoadSolutionAsync` (the 6-arg main body), `SetupWatcher`, `SetupOutOfTreeWatchers`, `_workspaceLoadErrors` access (`GetWorkspaceLoadErrors`).
  - `ReloadCoordinator(...)`: `OnDebounceElapsedAsync`, `ReloadWorkspaceFromDiskAsync`, `RunPostWriteReloads(bool foldFailed, bool needsFullReload)`, `MaxDebounceRetries`,
    `DebounceRetryDelayMs`, retry state, `_foldFailureReloadQueued`.
  Constructor parameters: exactly the PWM fields the moving bodies read (kernel, load tracker, logger, warm-up, file baseline, recorder, open-and-swap, folder, pending folds (coordinator),
  watcher accessor as a `Func<>` lambda over `_fileWatcher`, disposed check as a `Func<bool>`, startup maintenance, repo probe, drift list, edit attribution for the loader); the implementer
  derives the list from the bodies and records it in the step report. Two known extras for the loader: `BaseRepoDirectory` (a mutable public auto-property on PWM, only read by the
  load; keep it on PWM and give the loader a getter delegate) and `_lastRequestedSolutionPath` (written by the load, read by `GetSolutionCandidates`: the loader owns it and PWM
  forwards the read). PWM constructs the four helpers in its constructor, in dependency order (recorder, open-and-swap, loader, coordinator), before `_fileWatcher`, in fields named
  `_structuralBaseline`, `_openAndSwap`, `_loader`, `_coordinator`, unused until Steps 3-6. The skeleton types are `internal sealed`, except `OpenedWorkspace` (a `readonly record struct`).
- Done when: `Build` 0 errors; each new file contains only its types; no existing test changes.
- Defaults: a constructor parameter list that turns out wrong in a later step is fixed in that step and the skeleton updated in the same commit.
- Lane: implementer-senior (6 files). Effort: S.
- Done: d6234f373

### Step 3 - StructuralBaselineRecorder
- Files: `StructuralBaselineRecorder.cs`, `PersistentWorkspaceManager.cs`
- Depends on: Step 2
- Effect: text-neutral
- Change: move the four members' bodies into the recorder; PWM call sites (`LoadSolutionAsync`, `OnDebounceElapsedAsync`, `ReloadWorkspaceFromDiskAsync`, `SwapInFreshWorkspaceLocked`) call
  `_structuralBaseline.*`; delete the PWM members (no outside user, all private). No `TODO: P6` marker belongs to these members; leave the markers alone.
- Done when: `Build` 0 errors; dispatcher runs `WorkspaceDebounceReloadTests`, `WorkspaceReloadFailureStatusTests`, `WorkspaceLockDisciplineTests`.
- Defaults: keep method order and comments; no behaviour edits (the swap-time hash hypothesis stays a `TODO:` for Step 7).
- Lane: implementer-senior. Effort: S.
- Done: eaa0a3986

### Step 4 - WorkspaceOpenAndSwap
- Files: `WorkspaceOpenAndSwap.cs`, `PersistentWorkspaceManager.cs`, `RoslynSentinel.Tests/WorkspaceReloadTrackingTests.cs` only if a reflection or private use appears (expected: none)
- Depends on: Step 3
- Effect: text-neutral
- Change: move `OpenFreshWorkspaceAsync` (tuple becomes `OpenedWorkspace`), `SwapInFreshWorkspaceLocked`, `OpenSolutionOverride` and the property dictionary into the helper. PWM keeps
  `internal Func<...> OpenSolutionOverride { get => _openAndSwap.OpenSolutionOverride; set => ... }` so the 23 test uses stay unedited. The explicit load, debounce handler and background reload
  call the helper (they still live on PWM until Steps 5-6). The helper exposes the MSBuild property dictionary as one internal member (the two literals are identical: `NuGetAudit=false`,
  `NuGetAuditLevel=critical`); Step 5 makes the loader use it. If a body is found to mutate the dictionary after `MSBuildWorkspace.Create`, pass a copy.
- Done when: `Build` 0 errors; dispatcher runs `WorkspaceReloadTrackingTests`, `WorkspaceWarmupWiringTests`, `WorkspaceDebounceReloadTests`, `WorkspaceLockDisciplineTests`.
- Defaults: lower-risk option on a tie; if the swap's `_warmup` or `_kernel` reach needs a new helper constructor parameter, add it and update the skeleton.
- Lane: implementer-senior. Effort: M.
- Done: 2bef68bc9

### Step 5 - SolutionLoader
- Files: `SolutionLoader.cs`, `PersistentWorkspaceManager.cs`
- Depends on: Steps 3 and 4
- Effect: text-neutral
- Change: move the 6-arg `LoadSolutionAsync` body, `SetupWatcher`, `SetupOutOfTreeWatchers` and `_workspaceLoadErrors` (ownership and `GetWorkspaceLoadErrors` access) into the loader; the five
  PWM overloads become one-line forwarders (the three on `IWorkspaceMutator` plus the 5-arg and 6-arg, signatures unchanged); `GetWorkspaceLoadErrors` stays on PWM as a forwarder
  (`IWorkspaceHealthReporter`, API snapshot). The load keeps its inline open and failure branches verbatim; the `EditEffects.Clear()` rule and the Common statics (`ServerBinaryStaleness`,
  `ServerActivityTracker`, `FileMoveMemory.Shared`) stay as they are. The `TODO: P6` marker on `_workspaceLoadErrors` is deleted with the field; the one on `EditEffects.Clear()` moves
  with the load body and its text is reworded to name the loader ("stays with the load until the edit-effects retirement"). The loader reuses the open-and-swap helper's property dictionary per the Step 4 rule.
- Done when: `Build` 0 errors; dispatcher runs `WorkspaceReloadFailureStatusTests`, `SolutionLoadStatusTests`, `EditEffectSolutionSwitchTests`, `AnalyzerRuleStoreWorkspaceLoadTests`,
  `LoadSolutionPathSanitizationTests`, `WorkspaceLockDisciplineTests`, `PersistentWorkspaceManagerApiSnapshotTests`.
- Defaults: a load-body construct that needs a PWM member not moved yet goes through a `Func<>` passed at construction; a body that cannot move without a behaviour edit is left on PWM with a
  `// TODO:` and reported (RESCOPE if it is the main body).
- Lane: implementer-senior. Effort: M.
- Done: c2fd932bc

### Step 6 - ReloadCoordinator
- Files: `ReloadCoordinator.cs`, `PersistentWorkspaceManager.cs`, `RoslynSentinel.Tests/WorkspaceDebounceReloadTests.cs` (the reflection helper `InvokeReloadFromDiskAsync` only),
  `RoslynSentinel.Tests.Server/WorkspaceBrokenProjectReloadTests.cs` only if its `DebounceRetryDelayMs` sets need the forwarder (expected: none)
- Depends on: Steps 3 and 4 (Step 5 is not a prerequisite; it runs after Step 5 only because PWM edits are sequential)
- Effect: text-neutral
- Change: move `OnDebounceElapsedAsync`, `ReloadWorkspaceFromDiskAsync`, the retry state (`_debounceRetryCount`, `MaxDebounceRetries`, `DebounceRetryDelayMs`) and
  `_foldFailureReloadQueued` into the coordinator; add `RunPostWriteReloads(bool foldFailed, bool needsFullReload)` containing the chokepoint's two `RunTrackedBackgroundReload` blocks
  verbatim (fold-failure block guarded by `_foldFailureReloadQueued`, `needsFullReload` block unguarded) and replace the two blocks in `ApplyProposedChangesCoreAsync` with one call.
  The watcher is built with `coordinator.OnDebounceElapsedAsync` as its handler; the coordinator reaches the watcher through the `Func<DebouncedFileWatcher>` lambda from Step 2.
  PWM keeps `RunDebounceElapsedForTestAsync` (forwards to the coordinator's handler), `AfterPendingSnapshotForTest` (an `Action?` property set after construction and invoked synchronously: the coordinator
  receives a `Func<Action?>` read at each call, not a value) and a `DebounceRetryDelayMs` forwarder. `PostWriteFoldOverride` is used only in the chokepoint body and stays on PWM untouched. The
  reflection test calls a new `internal Task ReloadWorkspaceFromDiskAsync(CancellationToken)` on the coordinator through a new `internal ReloadCoordinator ReloadCoordinatorForTest` property
  on PWM. Dispose order unchanged and commented.
- Done when: `Build` 0 errors; dispatcher runs `WorkspaceDebounceReloadTests`, `WorkspaceBrokenProjectReloadTests`, `DebounceFoldWriteLockTests`, `WorkspaceReloadTrackingTests`,
  `WorkspaceWatcherFoldTests`, `WorkspaceLockDisciplineTests`, `WorkspaceWarmupWiringTests`.
- Defaults: the two chokepoint blocks keep their order and guards exactly; a constructor cycle not solved by the lambda is a RESCOPE.
- Lane: implementer-senior. Effort: M.
- Done: 5a1137086

### Step 7 - Hypothesis TODOs, stub search, docs, gates
- Files: `PersistentWorkspaceManager.cs` or the helper files (TODO comments only), docs: `docs/current/proposals/proposal_pwm_composition_facade.md` (phase P6 row, step table),
  `docs/current/references/reference_architecture_map.md`, `docs/current/references/reference_file_watcher_and_drift_detection.md`, `docs/current/INBOX.md` (the state-holder lines for
  `_workspaceLoadErrors` and the debounce state: find them by text, resolve or retarget), `docs/current/TODO.md`
- Depends on: Steps 1-6
- Effect: text-neutral
- Change: `// TODO:` at the three hypothesis spots (stale out-of-tree watchers after a reload in the coordinator's reload paths; unguarded second background reload in `RunPostWriteReloads`;
  structural hashes recorded at swap time in `WorkspaceOpenAndSwap`; also the `PopulateKnownFileHashes` half of the INBOX hypothesis about the out-of-tree watchers and hashes), each pointing
  at its INBOX line (found by text). `Search(mode: text, query: "NotImplementedException")` over the five new files finds
  nothing. Docs name the new helpers and the PWM line count. Gates: `Build` 0 errors, build warnings against `docs/known-build-warnings.*.txt`, `PersistentWorkspaceManagerApiSnapshotTests`,
  ratchets `FlavorReferenceRatchetTests`, the Step 1-6 test classes, PWM line count recorded (expect 1,800 to 1,850: about 777 moved lines minus forwarders and wiring; above 2,000 is
  reported, not fixed).
- Done when: stub search empty; gates green; PWM line count in the report.
- Defaults: docs wording by hand (non-C# files via Edit); no behaviour edits.
- Lane: implementer (the TODO comments) + dispatcher for docs. Effort: S.
- Done: 202df1f28 (TODOs; four markers: two out-of-tree spots, the unguarded second reload, swap-time hashes) plus the closing docs commit. PWM 1,743 lines; stub search empty; build warnings equal the baseline (CS8620, CS8602); `PersistentWorkspaceManagerApiSnapshotTests` and all ratchets pass.

## Out of scope
The watcher (landed), P6a's helpers, the write chokepoint (P7: `_failedChangesCache`, the guards), lock-free reads, new role interfaces, retiring `_internalChanges`, fixing the three
hypotheses, a file-system seam, shrinking `FakeWorkspaceManager`.

## Risks and open decisions
- Constructor parameter lists of `SolutionLoader`, `ReloadCoordinator` and `WorkspaceOpenAndSwap` are derived from the moving bodies in Step 2, not fixed here; Steps 3-6 depend on them and may
  amend the skeleton in their own commit.
- The watcher <-> coordinator construction cycle rests on the `DocumentFolder` lambda pattern (hypothesis, not probed); a failure is a RESCOPE in Step 6.
- The first-load partial-solution pin may be awkward to arrange (Step 1 default: drop that one test and log it).
- The three explorer hypotheses are unreproduced; none is a P6b blocker.
- `ServerBinaryStaleness.LoadedSolutionDirectory` and `ServerActivityTracker` are Common statics (INBOX entries on `ServerBinaryStaleness`/`ServerActivityTracker`): the loader keeps calling them;
  no layering change here.
- The parent end state is 300-500 lines; this plan lands PWM at about 1,800. The rest is the write chokepoint (P7), the interface forwarders and the remaining test seams; P6b does not
  close that gap and says so (owner decision pending only if P7's own plan does not claim it).
- Direction note: the parent proposal lists three helpers; D2 adds a fourth (`StructuralBaselineRecorder`) and the open-and-swap helper is split out of the coordinator (inherited from P6a Q2).
  Both are recorded above as owner decisions D1, D2 (2026-12-22).
