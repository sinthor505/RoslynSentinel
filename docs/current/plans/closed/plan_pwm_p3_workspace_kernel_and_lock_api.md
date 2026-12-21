# Plan: PersistentWorkspaceManager P3 - WorkspaceKernel with a lock API

**Status:** IMPLEMENTED 2026-12-20. 8ed40c4b0, 7456f689b, ac3ced9df, 2e324da64, docs commit (see git log, `Closes: plan_pwm_p3_workspace_kernel_and_lock_api`). Kernel and lock API for PWM; behaviour-neutral apart from a slow-wait log.

**Part of:** [proposal_pwm_composition_facade.md](../../proposals/proposal_pwm_composition_facade.md), phase P3. P4 to P7 are designed in later sessions, after this plan lands.

## Problem
`PersistentWorkspaceManager` (PWM, over 3,400 lines, one file) holds `_workspace`, `_solutionLock`, `CurrentSolution`,
`_workspaceVersion` and the load timestamps as plain state with no boundary. Lock rules live in comments: several members
assume a held lock and only `SwapInFreshWorkspaceLocked` is named for it. Evidence and context: the proposal,
"Motivation" items 1 and 3, and "P3".

## Original intent
<!-- Only the owner changes this section. Revised 2026-12-20 (Q2, Q15, Q17): lock-free reads left this plan. -->
- **Goal:** move the workspace state that has no boundary today (`_workspace`, `Solution`, version, `_solutionLock`,
  load timestamps) into a `WorkspaceKernel`, and give lock-requiring members a compile-time lock contract.
- **Hard requirements:** each step leaves a green, shippable state; PWM stays the one object a host or test constructs;
  no refusal-code or wire change; reads keep today's behaviour (they wait for in-flight writers); the lock order stays
  edge gate -> `_solutionLock` -> OS write lock -> `FilePathLock`; the write scope survives `await` (class or plain
  struct, not a `ref struct`).
- **Aims:** the lock scope enforces release of `_solutionLock` and the OS lock nested in reverse order by construction
  (P0 `68648939e` already nested the `finally` blocks); a member that needs the lock takes the scope as a parameter, so
  code without it cannot call it; a log line records slow waits on `_solutionLock` in `GetCurrentSolutionAsync` (above
  250 ms), so a real stall leaves evidence.
- **Non-goals:** lock-free reads and any read-intent mechanism (parked in
  [idea_lock_free_reads_and_concurrent_call_token.md](../../ideas/idea_lock_free_reads_and_concurrent_call_token.md), to be
  done only if a stall is observed); the state helpers (P4), moving role interfaces (P5), role helpers and watcher (P6),
  the write pipeline (P7).
- **Why:** state with no boundary blocks tool-driven extraction (`MoveMember` refuses the clusters), lock rules live
  in comments, and P4 to P7 need the kernel.
- **Parent target state:** PWM holds the kernel and role objects, wires them in its constructor and implements 4
  interfaces as forwarders (proposal, "End state"). P3 is the kernel and lock layer of that end state.

## Decision
- 2026-12-20: Q1, scope is P3 only; P4 to P7 get their own plan-design sessions after P3 lands (owner).
- 2026-12-20: Q2, Original intent corrected: the nested-release aim reads "enforced by construction" and the D-Q106
  kernel-project non-goal is dropped, closed 2026-12-15 (owner, option A).
- 2026-12-20: Q3, Q4, Q13, Q14 investigated lock-free reads and how a call declares read intent. Results are kept in the
  idea doc; none of them changes this plan.
- 2026-12-20: Q15, lock-free reads and read intent leave this plan (owner, option A).
- 2026-12-20: Q16 (read seam shape) withdrawn. Q17: P3 is the kernel and lock API only, reads keep today's behaviour,
  plus the 250 ms slow-wait log line (owner). Reason: no stall has been observed, at most 2 slices run in parallel, and
  the lock-free design reaches across services, enums and the chokepoint.
- 2026-12-20: implementer defaults (decided by the planner, no external users):
  - Q6: `WorkspaceKernel` and `WorkspaceWriteScope` are `internal sealed` in `RoslynSentinel.Engines.Core.Workspace`, held
    privately by PWM (closed P2 precedent; CLAUDE.md: not top-level Common). `_workspace` and `_workspaceVersion` reads
    become `_kernel.Workspace` and `_kernel.Version`; `CurrentSolution` stays public and forwards to the kernel.
  - Q7: the scope takes the OS lock on request (`AcquireOsLockAsync`), can release it early (`ReleaseOsLockAsync`, so
    paths that drop the OS lock before the semaphore keep doing so) and releases in reverse order on dispose.
  - Q8: the scope parameter is first in every signature and goes on the 12 members documented as lock-held (Step 3).
    Helpers reached only from those (`RecordFoldedDocumentBaseline`, `NoteFileFolded`, `RecordUnfoldedFile`),
    `ClearReloadFailure` (called unlocked by tests, its state is volatile) and the watcher setup members (no documented
    lock rule; they move in P6) do not.
  - Q11: `SetTestSolution` publishes through the kernel without a scope, as today. Unlocked test calls to
    `ApplyInMemoryDocumentUpdatesAsync` move to a new internal `ApplyDocumentUpdatesForTestAsync` that enters a scope.
  - Q18: the slow-wait log lives in the kernel read (`ReadAfterWritersAsync`, called only from
    `GetCurrentSolutionAsync`), not in PWM: it adds nothing to a 3,400-line class and is testable without the real
    manager. It logs in a `finally`, so a cancelled wait leaves evidence too.
- 2026-12-20: Q5 probe: `ChangeSignature` adds a new parameter only as optional (`defaultValue` required) and passes
  nothing at callers. An optional first parameter does not compile (CS1737), so Step 3 edits signatures and callers by
  hand (`ReplaceSnippet`).
- 2026-12-20: design review (checklist items 1-7, 14, 15). Item 4: new code is in a new file; PWM shrinks. Item 5,
  performance: a read gains one timestamp pair, a write one scope object; both are negligible against the lock and disk
  I/O, so no benchmark. Item 7: the simplest version moves the fields and renames lock-held members with a `Locked`
  suffix; it gives no compile-time contract, which is an aim, so the scope type stays. No exceptions. Proposal open
  question 6: the warm-up hooks run under the lock and do not re-enter PWM (verified 2026-12-20); unchanged here.
- 2026-12-20: Readiness (plan-design): independent review clean at `10ec86d57` (two rounds; round 2 findings fixed).
  Final direction check: no change of direction from the Original intent.
- 2026-12-20: run settings (owner): away, Batched (batch A = Steps 1-2, batch B = Step 3, then Step 4 in the main
  session). Anchors re-verified at `4a0ed11f2` (12 MATCH); no commit touched the workspace files since `10ec86d57`.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager` | exists; public |
| type | `RoslynSentinel.Engines.Core.Workspace.CrossProcessWriteLock` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WriteLockLease` | exists; public |
| type | `RoslynSentinel.Engines.Core.Workspace.WriteLockAcquireResult` | exists; public |
| path | `RoslynSentinel.Engines.Core.Workspace/WorkspaceKernel.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/WorkspaceKernelTests.cs` | absent (new); not git-ignored |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `private readonly SemaphoreSlim _solutionLock = new(1, 1);` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `private MSBuildWorkspace? _workspace;` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `private volatile int _workspaceVersion = 0;` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `public Solution? CurrentSolution` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `private void RecordStructuralFileHashes(Solution solution)` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `PostWriteFoldOverride ?? ApplyInMemoryDocumentUpdatesAsync` | 1 match |

## Execution rules

Run mode: Batched - Step 3 needs `implementer-senior`, which Direct mode does not allow.

- Every step: `Build` 0 errors, then commit with a `Plan: plan_pwm_p3_workspace_kernel_and_lock_api` trailer.
- Test baseline is 0 failures. The nightly at `9c181047` had one failure
  (`LaunchTestInstance_NoSolutionLoaded_ReturnsStructuredSolutionNotLoadedError`); it is unrelated to these files.
- Behaviour-neutral plan: no refusal text, code or wire shape changes. A step that needs one is a RESCOPE.
- Overlap: `plan_common_phase6a_independent_moves` and `plan_common_phase6b_operation_context_split` (DRAFT on
  2026-12-20, another session) also edit PWM, 6b the `ToolCallContext` references on lines Step 3 touches. No order is
  required: whichever runs second re-reads PWM first. Step 3 does not run while either is editing PWM (check
  `ListAgents` and `Git status`).

| Step | Files | Lane | Pairs with |
| --- | --- | --- | --- |
| 1 | 1 new | implementer | |
| 2 | 1 new test file | test-writer | Step 3 |
| 3 | PWM, 7 test files, 3 comment-only files | implementer-senior | Step 2 |
| 4 | 4 docs | main session | |

## Steps

### Step 1 - kernel and write scope (new, unwired)
- Files: `RoslynSentinel.Engines.Core.Workspace/WorkspaceKernel.cs` (new)
- Depends on: none
- Effect: text-neutral (no callers).
- Change: one `CreateFile` with two `internal sealed` types.

```csharp
internal sealed class WorkspaceKernel : IDisposable
{
    internal static readonly EventId SlowReadWaitEvent = new(1, nameof(SlowReadWaitEvent));
    internal TimeSpan SlowReadWaitThreshold { get; set; } = TimeSpan.FromMilliseconds(250);
    public WorkspaceKernel(ILogger logger);

    public MSBuildWorkspace? Workspace { get; }
    public Solution? Solution { get; }                 // plain property, as today
    public int Version { get; }                        // backed by a volatile int
    public DateTime LastLoadedAt { get; }              // initially DateTime.MinValue
    public DateTime? LastSuccessfulLoadUtc { get; }

    public Task<WorkspaceWriteScope> EnterWriteAsync(CancellationToken cancellationToken);
    public Task<Solution?> ReadAfterWritersAsync(CancellationToken cancellationToken);

    public void SetWorkspace(WorkspaceWriteScope scope, MSBuildWorkspace workspace);
    public void Publish(WorkspaceWriteScope scope, Solution? solution);
    public void BumpVersion(WorkspaceWriteScope scope);                 // Interlocked.Increment
    public void MarkLoadedAt(WorkspaceWriteScope scope, DateTime value);
    public void MarkSuccessfulLoad(WorkspaceWriteScope scope, DateTime utc);
    public void PublishForTest(Solution? solution);    // no scope
    public void Dispose();                             // disposes the semaphore only
}

internal sealed class WorkspaceWriteScope : IAsyncDisposable
{
    public Task<WriteLockAcquireResult> AcquireOsLockAsync(
        string solutionRoot, WriteLockHolder holder, TimeSpan wait, CancellationToken cancellationToken);
    public ValueTask ReleaseOsLockAsync();             // no-op when no lease is held
    public Action? AfterLeaseDisposeForTest { get; set; }
    public ValueTask DisposeAsync();
}
```

  - Every mutator throws `InvalidOperationException` for a disposed scope or a scope of another kernel.
  - `ReadAfterWritersAsync` waits on the semaphore, returns `Solution`, releases. It times only the wait
    (`Stopwatch.GetTimestamp`); in a `finally`, so a cancelled wait also logs, an elapsed time at or above
    `SlowReadWaitThreshold` logs a warning with `SlowReadWaitEvent` and a structured `ElapsedMs`, guarded by
    `IsEnabled`.
  - `AcquireOsLockAsync` calls `CrossProcessWriteLock.AcquireAsync` and keeps the lease when acquired.
  - `DisposeAsync` is idempotent (`Interlocked.Exchange`, as `WriteLockLease` does): inside `try`, dispose a held
    lease, then run `AfterLeaseDisposeForTest` (also when no lease is held, as the chokepoint hook does today); in
    `finally`, release the semaphore, ignoring `ObjectDisposedException`.
- Done when: `Build` 0 errors.
- Defaults: the block above is the contract; extra public or internal members are a RESCOPE. Private details (the
  scope's constructor, its owner and disposed state, private setters behind the getters) are the implementer's.
- Effort: S
- Done: 8ed40c4b0

### Step 2 - kernel tests
- Files: `RoslynSentinel.Tests.Common/WorkspaceKernelTests.cs` (new)
- Depends on: 1
- Effect: tests only.
- Change: the rows of the test table. Temp directory for the OS lock; no solution load, no
  `PersistentWorkspaceManager`.
- Done when: `Build` 0 errors; the dispatcher runs `WorkspaceKernelTests`, all pass.
- Defaults: assert on completion state, exceptions, `EventId` and values, never on message text.
- Effort: S
- Done: 7456f689b

### Step 3 - PWM uses the kernel, lock-held members take the scope
- Files: `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`; the seven test files that call
  `ApplyInMemoryDocumentUpdatesAsync`, 13 calls: `WorkspaceDebounceReloadTests` (two override lambdas),
  `PersistentWorkspaceManagerLinkedFileTests`, `WorkspaceBuildConfigAndFoldTests` (`Tests`, 7 calls with the lambdas),
  `WorkspaceWatcherFoldTests`, `StaleReadGuardTests` (`Tests.Common`, 4), `WorkspaceReloadFailureStatusTests`
  (`Tests.Server`, 1), `StaleReadWriteToolsTests` (`Tests.Tools.Basic`, 1); comment-only edits in
  `CrossProcessWriteLock.cs`,
  `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceMutator.cs` and `IWorkspaceWarmup.cs`
- Depends on: 1
- Effect: behaviour-neutral, except that a read waiting 250 ms or more now logs a warning.
- Change, in two compile-green commits. Signatures and callers are edited by hand (`ReplaceSnippet`), `scope` first.
  - **3a, state and locks.** Delete the fields `_workspace`, `_solutionLock`, `_workspaceVersion`, `_lastLoadedAt`,
    `_lastSuccessfulLoadUtc` and the `CurrentSolution` auto-property; add `private readonly WorkspaceKernel _kernel`,
    built with `_logger`. `CurrentSolution` becomes a public get-only forwarder; `WorkspaceVersion` returns
    `_kernel.Version`; other reads use `_kernel.*`. Nine lock acquisitions change: eight become a scope
    (`LoadSolutionAsync` with its load token, `SyncFileFromDiskIfStaleAsync`, `FlushPendingFoldsAsync`,
    `OnDebounceTimerElapsed` with `CancellationToken.None` and a nullable scope declared outside its `try`,
    `RemoveDocumentByPathAsync`, `ApplyProposedChangesCoreAsync`, `ReloadWorkspaceFromDiskAsync` twice) and
    `GetCurrentSolutionAsync` calls `ReadAfterWritersAsync`. OS lock acquisitions (chokepoint, debounce fold,
    `AcquireFoldOnReadLockAsync`) go through `scope.AcquireOsLockAsync` with the same holder, wait and busy handling;
    where the OS lock is released before the semaphore today, call `ReleaseOsLockAsync` at the same place. The
    chokepoint passes `AfterWriteLeaseDisposeForTest` to the scope and keeps its post-release background reloads after
    an explicit `await scope.DisposeAsync()` (not `await using`). `SetTestSolution` calls `PublishForTest`. In
    `Dispose`, keep the workspace dispose where it is and call `_kernel.Dispose()` where `_solutionLock.Dispose()` is.
    This commit adds the `scope` parameter to the members that mutate kernel state or take the OS lock
    (`SwapInFreshWorkspaceLocked`, `ApplyInMemoryDocumentUpdatesAsync`, `CheckFoldPendingAsync`,
    `AcquireFoldOnReadLockAsync`), changes the `PostWriteFoldOverride` delegate type to match, and adds `internal
    Task<bool> ApplyDocumentUpdatesForTestAsync(List<string>, CancellationToken)` for the 11 unlocked test calls.
  - **3b, the rest of the contract.** Add `WorkspaceWriteScope scope` as the first parameter of
    `CheckConcurrentEditConflict`, `RevalidateAfterForeignWriteAsync`, `RecordEditAttributions`, `CommitEditEffects`,
    `PopulateKnownFileHashes`, `RecordStructuralFileHashes`, `RecordBuildConfigFileHashes` and
    `RebaselineStructuralFileHashesAfterProjectLoadFailure`. Delete the "caller must hold" comments the parameter
    replaces; reword every other comment naming `_solutionLock` (PWM and the three comment-only files) to "the
    workspace write lock".
- Done when: `Build` 0 errors; `Search(mode: text, query: "_solutionLock")` over production projects finds nothing
  outside `WorkspaceKernel.cs`; the dispatcher runs the regression fixtures below and every edited test file's
  fixture, all pass.
- Defaults: preserve statement order exactly (swap: workspace, solution, warm-up hook, timestamp, version bump; releases
  where they are today). An API-snapshot diff means the public surface changed: fix the code, not the snapshot, unless
  the only difference is the removed private setter.
- Effort: M
- Done: ac3ced9df (3a), 2e324da64 (3b). Deviations: `ReloadWorkspaceFromDiskAsync` opens a short `rebaselineScope` for the
  project-load-failure rebaseline; the chokepoint sets `AfterLeaseDisposeForTest` on the scope in its `finally`;
  `OnDebounceTimerElapsed` passes `scope!` (nullable scope declared outside the `try`); `WorkspaceBuildConfigAndFoldTests`
  has 4 plain calls and no lambdas (the 2 lambdas are in `WorkspaceDebounceReloadTests`). Kernel extras accepted as private
  details: `WorkspaceKernel.ReleaseSolutionLock`, `WorkspaceWriteScope.Owner`/`IsDisposed` (internal).

### Step 4 - docs
- Files: `docs/current/references/reference_architecture_map.md`,
  `docs/current/references/reference_file_watcher_and_drift_detection.md`,
  `docs/current/references/reference_code_file_write_paths.md`,
  `docs/current/proposals/proposal_pwm_composition_facade.md`
- Depends on: 3
- Effect: docs only.
- Change: references name `WorkspaceKernel`/`WorkspaceWriteScope` where they name `_solutionLock`. The architecture map's
  lock-order section says the debounce full reload holds the in-process lock across the MSBuild open (only the OS lock
  is not taken). Proposal: P3 text and progress row (kernel and lock API only, lock-free reads parked with a link to the
  idea doc, D-Q106 closed, helpers live in `Engines.Core.Workspace`, the chokepoint has no version checks).
- Done when: `Grep` for `_solutionLock` over `docs/current/references/` finds nothing.
- Defaults: change only the statements this plan makes false or that the grounding found wrong.
- Effort: S
- Done: closing commit (see Status).

## Tests

All engine layer, in-process, kernel only. None runs another process or loads a solution.

| Test (`WorkspaceKernelTests.`) | Behaviour | Passes when |
| --- | --- | --- |
| `EnterWrite_SecondWriter_WaitsUntilFirstDisposes` | writers are exclusive | second task incomplete while the first scope is open, completes after dispose |
| `ReadAfterWriters_OpenScope_WaitsThenReturnsPublishedSolution` | today's read behaviour | incomplete while held; returns the `AdhocWorkspace` solution published inside the scope |
| `DisposeAsync_ReleasesOsLockBeforeSemaphore` | reverse-order release | inside `AfterLeaseDisposeForTest` the OS lock can be acquired and a read is still waiting; both free afterwards |
| `ReleaseOsLock_KeepsSemaphoreHeld` | early release | OS lock acquirable after it, a read still waiting until dispose |
| `DisposeAsync_Twice_ReleasesOnce` | idempotent dispose | a later writer and reader still exclude each other |
| `DisposeAsync_HookThrows_StillReleasesSemaphore` | no leaked lock | exception surfaces; next `EnterWriteAsync` completes |
| `Publish_DisposedScope_Throws` | scope contract | `InvalidOperationException` |
| `Publish_ScopeOfOtherKernel_Throws` | scope contract | `InvalidOperationException` |
| `SlowRead_HeldPastThreshold_LogsEvent` | the wait is measured | threshold 100 ms, scope held 200 ms: one warning with `SlowReadWaitEvent`, `ElapsedMs` >= 100 |
| `SlowRead_CancelledWaitPastThreshold_LogsEvent` | a stall the caller gave up on | read cancelled after 200 ms with threshold 100 ms: `OperationCanceledException` and one event |
| `Read_NoContention_LogsNothing` | no noise | default threshold, no event |

Regression fixtures (unchanged behaviour): `CrossProcessWriteLockChokepointTests`, `FoldPendingGuardTests`,
`WorkspaceWatcherFoldTests`, `FoldOnReadTests`, `StaleReadGuardTests` (`Tests.Common`); `WorkspaceReloadTrackingTests`,
`DebounceFoldWriteLockTests`, `WorkspaceDebounceReloadTests`, `PersistentWorkspaceManagerApiSnapshotTests` (`Tests`).

## Out of scope
P4 to P7 of the proposal. Lock-free reads, read intent and the per-call token (idea doc). Narrowing the lock span of
the debounce reload.

## Risks and open decisions
None open.
