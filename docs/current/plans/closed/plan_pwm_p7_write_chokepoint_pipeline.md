# Plan: move the write chokepoint out of PersistentWorkspaceManager into a WriteChokepoint role with ordered guard stages

**Status:** IMPLEMENTED 2026-12-23. 1f96a2629, 006216df7, 698056e91, c7eb0f893, 87eafab3b, cd51ba16b, 520971cd9, c856669db. Eight steps move the write chokepoint into a WriteChokepoint role whose named guard methods, by lock phase, refuse by throwing an internal WriteRefusedException caught once in the core method; ten guard-order pins first; the opener conflict gets its own refusal code.

**Part of:** [proposal_pwm_composition_facade.md](../../proposals/proposal_pwm_composition_facade.md), phase P7 (write chokepoint as a pipeline).

## Problem

`PersistentWorkspaceManager` (PWM, `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`) is 1,743 lines
after P6b. The write chokepoint is its largest remaining block: `ApplyProposedChangesAsync` and
`ApplyProposedChangesCoreAsync` (591 lines in the core method alone) plus `CheckConcurrentEditConflict`,
`RevalidateAfterForeignWriteAsync`, `CommitEditEffects`, `RecordEditAttributions`, the EOL pre-pass
(`ResolveEol`, `ComputeEolPrePass`), `BuildUnobservedTargetFinding`, `CheckFoldPendingAsync`, `Refuse`,
`RereadFacts`, `CountLines` and `RetryFailedChangesAsync` with `_failedChangesCache` (about 950 lines in total).
The refusal guards run in an order that lives only in code position inside one method (proposal, Motivation item 4;
plan follow-up F3 in `plans/closed/plan_split_persistent_workspace_manager.md`).

## Original intent

- **Goal:** PWM no longer holds the write chokepoint; it becomes a role object whose serialised core (lock order,
  version bumps, disk write, baseline record, in-memory update) is preceded by named guard methods in the code's lock
  phases (pre-lock, kernel lock, OS lock) and followed by the post-write records. `_failedChangesCache` and
  `RetryFailedChangesAsync` move with it. (Reworded by the owner 2026-12-22 to match the code's phases.)
- **Non-goals:** new guards; lock-free reads (parked, `ideas/idea_lock_free_reads_and_concurrent_call_token.md`);
  retiring `_internalChanges` (proposal open question 4); moving `IWorkspaceHealthReporter` and
  `ISolutionCandidateSource` off PWM (own plan); the test-double end state (`FakeWorkspaceManager` as the real hub
  over an in-memory kernel; own plan).
- **Hard requirements:** the guard order is pinned by a test before the move; the lock order and release-on-throw
  behaviour hold; every step is green and shippable. Refusal codes, text and guard order may change only for a good
  reason, and each such change is an owner-approved exception in the Decision log.
- **Aims:** PWM near the 300-500 line end state (an aim, not a gate); each guard readable and testable alone.
- **Why:** the 590-line method is the last god-method in PWM, and the guard order is behaviour kept only by code
  position.
- **Parent target state:** PWM is a facade holding the kernel and role objects, implementing 4 interfaces as
  forwarders ([proposal](../../proposals/proposal_pwm_composition_facade.md), "End state").

## Decision

- 2026-12-22 (intake): the two remaining interfaces (`IWorkspaceHealthReporter`, `ISolutionCandidateSource`) and the
  test-double end state are separate plans, not P7. Why: unrelated to the chokepoint; P7 is already DS-sized.
- 2026-12-22 (intake): refusal codes, text and order may change with a good reason, each change an owner-approved
  exception; PWM line count is an aim. Why: owner.
- 2026-12-22, Q2 (grounding, explore-tier2 at b25973b49): the guard inventory, in code order. Pre-lock: activity touch,
  halt (throws `SessionHaltedException`), stale workspace (`WorkspaceStale`), opener conflict and ledger block
  (`ScopedLedgerBlocked`), write/delete overlap (`InvalidArgument`), compile gate (null code; on pass sets
  `OperationContext.MarkGatePassed`). Kernel lock: retry-cache clear for the batch, solution-not-loaded throw, concurrent
  edit and revalidation (`ConcurrentEditRefused`, both log and pass on an exception). OS lock acquire (`WriteLockBusy`).
  Under the OS lock: pre-image capture, stale read (`StaleRead`), fold pending (`FoldPending`; folds in memory and bumps
  the version before refusing), EOL pre-pass (`EolChangeRefused`), BOM re-read. Then deletes, write loop (retry cache on
  failure), rollback, observed create-on-write, `MarkWritten`, edit attributions, edit effects, in-memory sync and
  version bump; `finally` disposes the scope and calls `ReloadCoordinator.RunPostWriteReloads`. 11 `Refuse` sites plus 2
  throws. No refusal fires after the first disk mutation. No warm-up hook and no cache invalidation remain.
- 2026-12-22, Q3 (grounding): every collaborator can be a constructor dependency with no back-reference to PWM (kernel,
  `FileBaseline`, `ObservedHashLedger`, `WorkspaceLoadTracker`, `EditAttributionState`, `EolPrePass`,
  `OpenerTrackingLedger`, `UnrecoverableCircuitBreaker`, `DocumentFolder`, `ReloadCoordinator`, logger); no cycle. The
  three test hooks (`AfterWriteLockAcquiredForTest`, `AfterWriteLeaseDisposeForTest`, `PostWriteFoldOverride`) are read
  at call time.
- 2026-12-22, Q5 (decided, report; accepted by the owner's Goal rewording the same day): the plan uses the code's
  phases: pre-lock, kernel lock, OS lock, write, post-write (still under both locks), after release. Step 8 corrects
  the proposal's P7 paragraph (EOL is under the OS lock, `WriteLockBusy` is a guard, five more pre-lock guards, no
  cache invalidation).
- 2026-12-22, Q6 (investigation, then decided, report): the chokepoint message is the engine text that direct callers
  (`AsyncifyService`, `AsyncBatchEngine`, `CodeAugmentEngine`, ...) surface; `WriteRefusal.TryMap` (services) replaces it
  for StaleRead, FoldPending, WriteLockBusy and null-code results. Shared pieces kept by hand today: the StaleRead
  "Next: ... If refused again, wait a moment ..." tail (PWM and `WriteRefusal.StaleReadError`; the fake drops the last
  sentence) and the fold reason "changing on disk; retry in a moment" (PWM per-file reason and `WriteRefusal`
  FoldPending text; `FoldPendingGuardTests` uses it twice). Choice: Step 2 gives each one definition in a new
  `WriteRefusalText` static class beside `WriteRefusal` (`RoslynSentinel.Common.EditApplication`, the
  `WorkspaceStaleText` pattern), used by the chokepoint, `WriteRefusal`, `FakeWorkspaceManager` and the test. Why:
  checklist item 2. Wire text unchanged; the fake gains the missing sentence (test-only).
- 2026-12-22, Q7 (decided, report): the chokepoint's call to `ReloadCoordinator.RunPostWriteReloads` moves unchanged;
  the unguarded second background reload stays an INBOX hypothesis. P6b D3's "P7 replaces it" meant the call site; no
  problem has been observed, so no behaviour change (owner rule: evidence before a behaviour change).
- 2026-12-22, Q8 (implementer default): the three test hooks stay on PWM and reach the chokepoint as read-at-call
  delegates, the P6b `ReloadCoordinator` pattern (`() => AfterPendingSnapshotForTest`); no test changes.
- 2026-12-22, Q9 (decided, report): the dead `AllowExactRestoreWhenWorkspaceStale` branch (const `false`) is removed in
  the move (plan follow-up F4, behaviour-neutral).
- 2026-12-22, Q10 (decided, report): the `WorkspaceWriteScope scope` parameters that look unused stay: they are P3's
  compile-time proof that the caller holds the lock.
- 2026-12-22, Q13 (route, from prior probe records): hand-authored moves (skeleton by `CreateFile`, bodies by
  `Member`/`ReplaceSnippet`, PWM members turned into forwarders), lane `implementer-senior`, as in P6a and P6b.
  Evidence: `MoveMember(dryRun: true)` from PWM to a new class refused both calls on 2026-12-22
  (`plans/closed/plan_pwm_p6_loader_and_reload_coordinator.md` Q9, `plans/closed/plan_pwm_p6_role_helpers.md` Q5);
  the same route landed P6b the same day. No new probe. `ExtractMethod` (gated) was considered for Step 6 and not
  relied on: the guards are early-return blocks whose extraction needs a nullable-result rewrite at each call, which
  is a hand edit either way; an implementer may still use it for a block without early returns (after Q22, a guard
  block whose `return Refuse(...)` was first turned into a `throw` in place has none).
- 2026-12-22, Q1 (owner chose B, reconfirmed after a detailed B/C/C' comparison): a new `internal sealed
  WriteChokepoint` in `Engines.Core.Workspace` whose core method reads as the ordered guard list grouped by phase; each
  guard is a named method returning `ApplyChangesResult?` (null = pass). Data that gates a phase (`WorkspaceWriteScope`,
  pre-images, contents to write) is passed as parameters or an `out` parameter, so the compiler checks the data flow;
  the write steps fill one `DiskWriteResult` (Q21); `WriteAttempt` is the remaining per-call working state (request,
  validation report, findings, `missingBeforeWrite`, the in-memory sync flags). PWM's `ApplyProposedChangesAsync` and
  `RetryFailedChangesAsync` become forwarders to the chokepoint; `ResolveEol` stays a PWM forwarder to `_eolPrePass`
  (PWM keeps `_eolPrePass` for `EolModeOverride`). Why: meets the "each guard readable" aim and keeps P3's lock proof;
  a stage interface (C) has one consumer, loses compile-checked data flow and the scope proof, and failed checklist
  item 7. Converting a B guard to a class later stays mechanical. (Guard shape revised by Q22: guards throw
  `WriteRefusedException` instead of returning `ApplyChangesResult?`, so contents to write become a return value, not an
  `out` parameter.)
- 2026-12-22, Q4 (owner chose B1): the edit-attribution rules move to `EditAttributionState`: `FindForeignWritesSince`
  (the conflict query, returns `ForeignWrite` facts), `RecordAttributions` and `CommitEffects` (the post-write records,
  from the `DiskWriteResult`). `WriteChokepoint` maps facts to refusals and keeps the compile, `Refuse`, `RereadFacts`,
  `DescribeWriter`, the `exactRestore`/context pre-checks and the log-and-pass catches (`EditAttributionState` has no
  logger). Revalidation calls the existing `EditAttributionLedger.LatestForeignSince` through `EditAttributions`; no
  wrapper (it is already an intention-named query). Why: a helper owns its fields and their rules; the proposal marked
  `EditAttributionState` "state only until P7".
- 2026-12-22, Q11 (test design; revised after readiness round 1 and Q20): `WriteChokepointGuardOrderTests` pins ten
  adjacent guard pairs (nine in Step 1, opener conflict before ledger block in Step 3 once the codes differ). Existing
  pins stay (halt before stale read, stale read before fold pending, compile gate before `WriteLockBusy`). Not
  pinnable: fold pending before EOL, because the EOL refusal is unreachable from public input
  (`EolWritePolicy.TryComputeContentToWrite` normalizes the whole content with `NormalizeEol` and then checks it is one
  style; its refusal branch is commented "Unreachable with the current NormalizeEol; guards against a future
  regression"), so Step 6 moves that guard text-for-text. A pair the listed seams cannot trigger is skipped and
  reported, no production seam added.
- 2026-12-22, Q12 (decided, report): no guard-order or behaviour change beyond Q20. Candidates seen, none with an
  observed problem: the revalidation compile runs under the kernel semaphore; the retry cache is cleared for the batch
  before the in-lock guards; attribution and effects run before the in-memory sync. Why: owner rule; no evidence of
  harm.
- 2026-12-22, Q14 (decided, report): the two `ConcurrentEditRefused` texts end with policy ("stop and report to your
  dispatcher with a line starting MULTI-AGENT: ...", relied on by `.claude/skills/dispatch-implementer/SKILL.md`),
  against the tool-text rule "facts and options only". Not changed in P7; Step 6 leaves a `// TODO:` at both texts.
  Owner, 2026-12-22: the fix is its own follow-up, option A: the writer becomes a typed `IEngineHint` (path, agent id,
  agent type, tool, time, reason), the policy sentence is dropped from the `ConcurrentEditRefused` texts (the two
  chokepoint guards and `WorkspaceFileEditService.UndoConcurrentEditConflict`; the readiness review also lists
  `OpenerTrackingLedger.OpenerConflict` and `ScopedLedgerOperatingModeTests` asserting it, so the follow-up covers every
  copy), and the `MULTI-AGENT:` rule moves into the dispatch-implementer brief. Step 8 adds the `TODO.md` entry. P7 adds
  no new copy of the sentence, so checklist item 2 is not an exception here; the follow-up removes the copies.
- 2026-12-22, Q15 (readiness round 1, decided, report; revised by Q21): DTO rules. `WriteRequest` (Request),
  `ForeignWrite` (plain noun) and `DiskWriteResult` (Result) are new. `WriteAttempt` is per-call working state, not a DTO
  (`DTO-EXEMPT`). `WriteRequest` keeps `Progress` although the moved body never reads it (verbatim move; `// TODO:` in
  Step 5 to drop it with the interface parameter). Justification blocks are in Step 4.
- 2026-12-22, Q16 (readiness round 1, decided, report): P7 is interim toward the parent end state. After Step 5 PWM is
  about 800 lines (the aim is 300-500). The rest: `IWorkspaceHealthReporter`/`ISolutionCandidateSource` and their status
  members (own plan), the test seams (test-double plan), and the watcher accept, drift and `LoadSolutionAsync` forwarders
  (pinned by `PersistentWorkspaceManagerApiSnapshotTests`). Step 8 records the measured count in the proposal's
  Progress table; the 300-500 estimate is re-checked when those two plans are designed.
- 2026-12-22, Q17 (readiness round 1, decided, report): the simplest alternative, keeping the 11 parameters with no
  `WriteRequest`, was rejected: every guard method and `WriteAttempt` would carry up to 11 parameters, and the PWM
  forwarder already has to pass all of them once.
- 2026-12-22, Q18 (readiness round 1, decided, report): hot path. P7 adds one `WriteRequest`, one `WriteAttempt` and one
  `DiskWriteResult` allocation per write and about 20 direct method calls; no I/O, no lock change. After Q22 a refused
  write also throws and catches one exception (tens of microseconds); refusals are not the hot path. Against a write that
  does disk I/O and an optional compile this is negligible, so no performance check is added.
- 2026-12-22, Q19 (owner-approved exception to the hard requirement "guard order pinned by a test before the move";
  narrowed by Q20, owner kept it after the options "test hook" and "turn the refusal into an invariant throw" were
  shown): one adjacent pair stays unpinned, fold pending before EOL (EOL refusal unreachable from public input). It is
  covered by Step 6's mechanical check (every `Refuse(...)` argument list and the guard call order compared before and
  after) and the text-for-text move. Why: pinning it needs a production test hook for a branch that cannot run.
- 2026-12-22, Q20 (owner chose option A; owner-approved exception to "refusal codes unchanged"): the opener conflict
  gets its own code `FailureCode.ScopedLedgerOwnedByOtherAgent`; the per-target ledger block keeps `ScopedLedgerBlocked`
  (Step 3). Why: the remedies differ (opener conflict: another agent owns the scoped operation ledger, wait or
  coordinate; ledger block: this agent's open operation does not track the target, close it or pick a tracked file),
  and the split makes the opener-before-ledger order pinnable. Blast radius measured 2026-12-22: the one opener `Refuse`
  site; `ScopedLedgerOperatingModeTests` (2 asserts); no production code switches on `ScopedLedgerBlocked`
  (`WriteRefusal.TryMap` maps it through its default branch); no reflection test over `FailureCode`; the wire goldens
  (`A.ReplaceSnippet.ledgerBlocked.txt`, `Shape.A.ReplaceSnippet.ledgerBlocked.txt`) cover the per-target block and stay.
- 2026-12-22, Q21 (owner chose the `DiskWriteResult` variant): the write steps (deletes, write loop, rollback) fill one
  `internal sealed class DiskWriteResult` (`Succeeded`, `NoOp`, `Failed`, `RolledBack`, `RollbackFailed`, `PostImages`,
  `CreatedFiles`), a real output of the disk-write phase, instead of loose locals or `WriteAttempt` members.
  `RecordAttributions` and `CommitEffects` take it (plus delete paths and pre-images); the purpose-built
  `WriteAttributionRequest` is dropped. Why: every type is then a genuine input or output, and the name says what the
  data is.
- 2026-12-22, Q22 (owner chose throw; reopens the guard shape of Q1): guards inside `WriteChokepoint` refuse by throwing
  an internal `WriteRefusedException(ApplyChangesResult result)`, caught once at the top of `ApplyCoreAsync` and returned,
  so the public contract is unchanged; halt keeps throwing `SessionHaltedException` (escapes). The two log-and-pass
  `catch (Exception)` blocks in the concurrent-edit check and revalidation get `when (ex is not WriteRefusedException)`;
  both fail open on any bug today, so Step 6 adds a `// TODO:` there and an INBOX line (not changed in P7). Step 6's
  mechanical check compares the `throw` sites instead of `Refuse(...)` calls. Why: null-as-pass lets a guard pass by
  accident, and a throw cannot; the earlier reasons for returning were change cost, not robustness. If Q23 later makes
  the public call throw, the boundary catch is deleted and nothing else changes. Applied on 2026-12-22 (Q24, Q25):
  Steps 4, 6, 7, the Tests table and Risks; Step 8 adds the Q23 entry.
- 2026-12-22, Q23 (owner: own plan, not P7): `ApplyChangesResult` derives its outcome (`IsCompileRejection`, `Code` from
  `IsError`/`RefusalCode`/`ValidationResult`; an OS failure gets `WriteFailed` only by elimination) and many callers branch
  on `RefusalCode` directly. Follow-up plan: a stored, always-set outcome and code built by factories (leaning) or a
  public throw for refusals. Owner idea to evaluate there: callers declare batch intent (all-or-nothing vs partial
  success), as an overload parameter or `ApplyProposedChangesBatchAsync`, so the result-or-throw behaviour follows the
  declared intent; the existing `rollbackOnPartialFailure` parameter is the only batch signal today. Step 8 adds the
  TODO.md entry.
- 2026-12-22, Q24 (review of Q22 against the source at b25973b49, decided, report): Q22 holds as recorded.
  - Swallow risk: of the `catch` blocks in `ApplyProposedChangesCoreAsync` and its guard helpers, only the two named
    in Q22 wrap a refusal (`CheckConcurrentEditConflict`, `RevalidateAfterForeignWriteAsync`, both
    `catch (Exception ex) when (ex is not OperationCanceledException)`). The others (pre-image read, delete loop, the
    debug formatter, write loop, rollback, post-write fold, `CommitEditEffects`, `RecordEditAttributions`) wrap no
    guard; `CheckFoldPendingAsync` has no catch; the main `try` has only a `finally`.
  - The filter keeps today's fail-open on a bug in building the refusal (`DescribeWriter`, `RereadFacts`); moving the
    throw out of the `try` would turn that into a failed write, a behaviour change, so the filter is used.
  - Lock release and order: the boundary catch wraps the whole body (pre-lock guards included) outside the existing
    `try`/`finally`, so the scope dispose and `RunPostWriteReloads` run before the catch returns, as they run before
    a `return` completes today.
  - Type: `internal sealed class WriteRefusedException(ApplyChangesResult result) : Exception(...)` in
    `WriteChokepoint.cs`, the `ProjectLoadFailedException` pattern. It deliberately does not derive from
    `SentinelException` (not a tool error; it must never leave `ApplyCoreAsync`). `BroadCatchFamilyFilterTests` scans
    only `Services.*`/`Tools.*` and is not affected.
  - Simplifications Q22 enables, applied in Step 6: the EOL guard returns the contents to write (no `out`); a guard
    block can be turned into a `throw` in place before extraction.
  - Coverage: the guard-order pairs 6-8 fail if either filter is missing (the catch would swallow the refusal and the
    write would run), and every refusal test in the regression set fails if the boundary catch is missing.
- 2026-12-22, Q25 (delta readiness review of Q22-Q24, fresh reviewer, settled, report): the reviewer confirmed Q24's
  catch inventory and the behaviour equivalence line by line. Fixed: Step 6 now gives every guard and core-step
  signature, where `WriteAttempt` is created, what stays inline, and the local-to-member mapping that normalizes the
  Done-when compare; Step 7 says only `RefuseIfConcurrentEdit` keeps the filter; Risks names the fallback coverage if
  pairs 6-7 are skipped; the stale-read guard is `RefuseIfStaleReadAsync` (it awaits). Kept: the name
  `WriteRefusedException` (owner's Q22 name; internal, documented as never leaving `ApplyCoreAsync`; the public
  `WriteRefusal.ToException` produces `EditRefusedException` for tool callers, which this type is not, so neither is
  reused for the other). Not added: a ratchet that every future `catch (Exception)` around a guard carries the filter
  (one class, guarded by the order pins).
- 2026-12-22, Readiness (plan-design): independent review clean at b25973b49 (round 1: 22 findings settled; round 2:
  9 findings settled, Q19 owner-approved; round 3 delta for Q20/Q21: 4 MECH findings fixed, no JUDGE open).
  Verify-PlanAnchors: 52 MATCH, 8 SKIP (probe and slice-tier rows).
- 2026-12-22, Readiness (plan-design, after Q22): delta review clean at bea65e149 (Q25: 2 MECH, 4 JUDGE, 5 SELF
  findings settled, none for the owner). Verify-PlanAnchors: 55 MATCH, 8 SKIP.

## Current design

- Built: `WriteChokepoint` (core method listing the guards by phase; named guard methods that throw the internal
  `WriteRefusedException`, caught once in the core method and returned as the result; retry cache and
  `RetryFailedChangesAsync`); `WriteRequest`, `WriteAttempt`, `DiskWriteResult`; `EditAttributionState` fact methods with
  `ForeignWrite`; `WriteRefusalText`; `FailureCode.ScopedLedgerOwnedByOtherAgent`; PWM forwarders; ten new order pins.
- Left out: stage interface; other order or behaviour changes; the two PWM interfaces; the test-double end state; the
  MULTI-AGENT text fix (own follow-up); a public throw or stored outcome on `ApplyChangesResult` (Q23, own plan).
- Exceptions: Q19 (EOL pair unpinned, covered by a mechanical order check); Q20 (new refusal code for the opener
  conflict).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs` | exists |
| number | `(Get-Content RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs).Count` | 1742 |
| path | `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/EditAttributionFacts.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Common/EditApplication/WriteRefusalText.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/WriteChokepointGuardOrderTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core.Workspace/EditAttributionState.cs` | exists |
| path | `RoslynSentinel.Tests.Common/EditAttributionStateTests.cs` | exists |
| path | `RoslynSentinel.Common/EditApplication/WriteRefusal.cs` | exists |
| path | `RoslynSentinel.Common/ResultContract.cs` | exists |
| path | `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs` | exists |
| path | `RoslynSentinel.Tests.Common/FoldPendingGuardTests.cs` | exists |
| path | `RoslynSentinel.Tests/WorkspaceStaleRefusalTests.cs` | exists |
| path | `RoslynSentinel.Tests.Battery.Basic/ScopedLedgerOperatingModeTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/WhitespaceRatchetTests.cs` | exists |
| path | `docs/current/plans/plan_common_phase6c_hub_families_move.md` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.ReloadCoordinator` | exists; internal (pattern for the new role) |
| type | `RoslynSentinel.Engines.Core.Workspace.EditAttributionState` | exists; internal |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceKernel` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceWriteScope` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.FileBaseline` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.ObservedHashLedger` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceLoadTracker` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.EolPrePass` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.OpenerTrackingLedger` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.UnrecoverableCircuitBreaker` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.DocumentFolder` | exists |
| type | `RoslynSentinel.Common.EditApplication.ApplyChangesResult` | exists; public record |
| type | `RoslynSentinel.Common.EditApplication.WriteRefusal` | exists; public static |
| type | `RoslynSentinel.Common.OperationLedger.EditAttributionLedger` | exists |
| type | `RoslynSentinel.Common.OperationLedger.EditAttribution` | exists; record without a path field |
| symbol | `M:RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator.ApplyProposedChangesAsync(System.Collections.Generic.Dictionary{RoslynSentinel.Common.Paths.FilePathWrapper,System.String},System.Int32,System.Boolean,System.Boolean,System.IProgress{RoslynSentinel.Common.Data.EngineProgress},System.Threading.CancellationToken,System.Collections.Generic.IReadOnlyCollection{RoslynSentinel.Common.Paths.FilePathWrapper},System.Boolean,System.String,RoslynSentinel.Common.WorkspaceManagement.StaleReadPolicy,System.Boolean)` | exists; public |
| snippet | `RoslynSentinel.Common/ResultContract.cs`: `public const string ScopedLedgerBlocked = "ScopedLedgerBlocked";` | 1 match |
| snippet | `RoslynSentinel.Common/ResultContract.cs`: `ScopedLedgerOwnedByOtherAgent` | 0 matches |
| snippet | `RoslynSentinel.Tests.Battery.Basic/ScopedLedgerOperatingModeTests.cs`: `Is.EqualTo(FailureCode.ScopedLedgerBlocked)` | 2 matches |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `FailureCode.ScopedLedgerBlocked,` | 2 matches |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `private async Task<ApplyChangesResult> ApplyProposedChangesCoreAsync(` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `// TODO: P7 moves this` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `// TODO: P7 - state is on EditAttributionState; guard logic needs Refuse and RereadFacts` | 4 matches |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `_coordinator = new ReloadCoordinator(` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `stop and report to your dispatcher with a line starting MULTI-AGENT:` | 2 matches |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `AllowExactRestoreWhenWorkspaceStale` | 3 matches |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `CommitEditEffects(scope, succeeded, noOp, failed.Count == 0);` | 1 match |
| snippet | `RoslynSentinel.Tests/WorkspaceStaleRefusalTests.cs`: `StaleWorkspace_ExactRestoreWrite_IsRefusedWhileExemptionIsOff` | 1 match |
| snippet | `RoslynSentinel.Common/EditApplication/WriteRefusal.cs`: `is changing on disk; retry in a moment. Nothing was written.` | 1 match |
| snippet | `RoslynSentinel.Common/EditApplication/WriteRefusal.cs`: `Next: re-read the changed file(s), then repeat the edit against the fresh content. If refused again, wait a moment (the server may still be syncing an external change).` | 1 match |
| snippet | `RoslynSentinel.Tests.Common/FoldPendingGuardTests.cs`: `changing on disk; retry in a moment` | 2 matches |
| snippet | `RoslynSentinel.Tests.Ratchets/WhitespaceRatchetTests.cs`: `["RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs::ApplyProposedChangesCoreAsync"] = 1,` | 1 match |
| snippet | `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs`: `"Behaviour inside the real write chokepoint: locks, lease, rollback, attribution, effects, ledger, halt, stale refusal"` | 1 match |
| refs | `M:RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator.ApplyProposedChangesAsync(System.Collections.Generic.Dictionary{RoslynSentinel.Common.Paths.FilePathWrapper,System.String},System.Int32,System.Boolean,System.Boolean,System.IProgress{RoslynSentinel.Common.Data.EngineProgress},System.Threading.CancellationToken,System.Collections.Generic.IReadOnlyCollection{RoslynSentinel.Common.Paths.FilePathWrapper},System.Boolean,System.String,RoslynSentinel.Common.WorkspaceManagement.StaleReadPolicy,System.Boolean)` | 47 (production, including the PWM retry self-call) |
| refs | `M:RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator.RetryFailedChangesAsync(System.Collections.Generic.List{System.String},System.Int32,System.Threading.CancellationToken)` | 2 |
| probe | hand-authored move route (`CreateFile`, `Member`, `ReplaceSnippet`) | probe record: Decision Q13 |
| slice | Step 1: 2 files, 10 edits, 2 projects | test-writer |
| slice | Step 2: 5 files, 9 edits, 4 projects | implementer-senior |
| slice | Step 3: 4 files, 6 edits, 4 projects | implementer-senior |
| slice | Step 4: 4 files, 7 edits, 1 project | implementer-senior |
| slice | Step 5: 4 files, about 22 member moves, 3 projects | implementer-senior |
| slice | Step 6: 3 files, about 13 refusal sites turned into throws, about 20 method extractions, 2 projects | implementer-senior |
| snippet | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`: `catch (Exception ex) when (ex is not OperationCanceledException)` | 4 matches (pre-image read, formatter, concurrent edit, revalidation; Q24) |
| snippet | `RoslynSentinel.Common/WorkspaceManagement/WorkspaceReloadFailure.cs`: `internal sealed class ProjectLoadFailedException(string message) : Exception(message);` | 1 match (pattern for `WriteRefusedException`) |
| path | `docs/current/proposals/proposal_throw_typed_exceptions_not_failure_results.md` | exists (Q23 follow-up context) |
| slice | Step 7: 3 files, 12 edits, 2 projects | implementer-senior |

## Execution rules

Run mode: Batched (one orchestrator, one lane, steps in order). Why: eight steps, three `implementer-senior` moves in
one 1,743-line file; same shape as P6b. No pairs: Steps 2-7 all touch PWM or `WriteChokepoint`, and Step 1 must pass on
unchanged production code before anything else lands.

- `Build` 0 errors before every commit; warnings compared with `docs/known-build-warnings.*.txt` (Step 4 adds none:
  the skeleton assigns every constructor parameter to a field and initializes every non-nullable member).
- One `Build`/`RunTest` at a time; the dispatcher runs every test (lanes do not run tests, except the test-writer in
  Step 1 running its own new class).
- Chokepoint regression set (run after Steps 2, 3, 5, 6 and 7): every test file in the `RealWorkspaceManagerRatchetTests`
  `AllowedGroups` group "Behaviour inside the real write chokepoint: locks, lease, rollback, attribution, effects,
  ledger, halt, stale refusal" (the ratchet file is the generator of this list), plus `WriteChokepointGuardOrderTests`,
  `FoldPendingGuardTests`, `StaleReadGuardTests`, `StaleReadLedgerRefreshTests`, `EolChokepointConversionTests`,
  `WriteChokepointGuardrailTests`, `WriteRefusalTests`, `EditAttributionStateTests`, `WriteFailureToolTests`,
  `FileToolHintRenderingTests`, and the ratchets `WhitespaceRatchetTests`, `RealWorkspaceManagerRatchetTests`,
  `PersistentWorkspaceManagerApiSnapshotTests`. Baseline: all green at b25973b49.
- Overlap: no plan in progress touches PWM; no dirty file in `Engines.Core.Workspace` at b25973b49.
  `plans/plan_common_phase6c_hub_families_move.md` (roadmap Phase 6c, designed by the "Roadmap layering and project
  splits" session) moves `RoslynSentinel.Common/EditApplication` into an engine project and names this plan's
  `WriteRefusalText.cs` and `WriteRefusal.cs` as an overlap. Either order works (6c, Risk 2: whichever lands second
  re-checks); the 6c session prefers to run after P7 (message 2026-12-22). If 6c lands first, Step 2 creates
  `WriteRefusalText` in the folder and namespace where `WriteRefusal` then lives (it must sit with its consumer
  `WriteRefusal`). No baseline depends on the order.

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 2 | 10 | 0 | 2 | test lane | test-writer |
| 2 | 5 | 9 | 0 | 4 | over D1 files | implementer-senior |
| 3 | 4 | 6 | 1 | 4 | over D1 files | implementer-senior |
| 4 | 4 | 7 | 1 (PWM ctor) | 1 | skeleton | implementer-senior |
| 5 | 4 | about 22 moves | 0 (forwarders) | 3 | over D1 edits | implementer-senior |
| 6 | 3 | about 13 throws, about 20 extractions | 0 | 2 | over D1 edits | implementer-senior |
| 7 | 3 | 12 | 3 | 2 | over D1 edits | implementer-senior |
| 8 | docs | - | - | - | - | dispatcher |

## Steps

### Step 1 - Pin the guard order (tests only)
- Done: 1f96a2629
- Files: `RoslynSentinel.Tests.Common/WriteChokepointGuardOrderTests.cs` (new),
  `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs` (add the new file to the `AllowedGroups` group
  "Behaviour inside the real write chokepoint: locks, lease, rollback, attribution, effects, ledger, halt, stale refusal").
- Depends on: none. Runs first and alone.
- Effect: text-neutral (tests only).
- Change: one `[Test]` per pair; each sets up both conditions on one `ApplyProposedChangesAsync` call and asserts which
  outcome wins:
  1. `HaltedAndWorkspaceStale_ThrowsSessionHalted` (asserts `SessionHaltedException`).
  2. `WorkspaceStaleAndLedgerBlocked_RefusesWorkspaceStale` (`RefusalCode == FailureCode.WorkspaceStale`).
  3. `LedgerBlockedAndWriteDeleteOverlap_RefusesScopedLedgerBlocked`.
  4. `WriteDeleteOverlapAndCompileError_RefusesInvalidArgument`.
  5. `CompileErrorAndConcurrentEdit_RefusesCompileRejection` (`IsCompileRejection`, code null).
  6. `ConcurrentEditAndForeignWriteBreaksBuild_RefusesConcurrentEditWithoutValidationResult` (`ConcurrentEditRefused`
     and `ValidationResult` null; revalidation's refusal carries one).
  7. `ForeignWriteBreaksBuildAndWriteLockBusy_RefusesConcurrentEditWithValidationResult`.
  8. `ConcurrentEditAndWriteLockBusy_RefusesConcurrentEdit`.
  9. `WriteLockBusyAndStaleRead_RefusesWriteLockBusy`.
  Pairs 6 and 7: the call runs with `validateChanges` false under an `OperationContext` that has `MarkGatePassed` and a
  foreign edit attribution entry after `StartSeq`, so the pre-lock compile gate does not refuse first.
  Seams (internal PWM members reachable from `RoslynSentinel.Tests.Common`; cited tests live in `Tests.Common`,
  `Tests.Battery.Basic` and `RoslynSentinel.Tests`): halt `Breakers.Unrecoverable.Trip` (`StaleReadGuardTests`); stale
  workspace `LoadTrackerForTest.RecordReloadFailure` (`WorkspaceStaleRefusalTests`); ledger block: copy the
  `OpenLedgerTrackingFile` helper (`ScopedOperationLedgerRefusalTests`); lock busy: `SetTestSolutionRoot`,
  `WriteLockOptions` and a second lease (`CrossProcessWriteLockChokepointTests`); concurrent edit: an
  `OperationContext` plus the edit attribution ledger (`EditAttributionConflictRefusalTests`); revalidation
  (`EditAttributionRevalidationTests`); stale read: the observed-content ledger (`StaleReadGuardTests`). Fixture: the
  real PWM through `TestEngines` plus `SetTestSolution`, as those tests do (the chokepoint is the behaviour under
  test). Opener before ledger block is added in Step 3; fold pending before EOL is not pinnable (Decision Q11, Q19).
- Done when: `Build` 0 errors; the dispatcher runs `WriteChokepointGuardOrderTests` on unchanged production code and
  every written test passes.
- Defaults: assert structured fields only (`RefusalCode`, `IsCompileRejection`, `ValidationResult`, exception type); a
  pair the listed seams cannot trigger is not written, and the report lists it with the reason (no production seam);
  disk work uses the scratch root. Stuck: escalate to `test-writer-senior`.
- Lane: test-writer. Effort: M.

### Step 2 - One definition for the shared refusal text
- Done: 006216df7
- Files: `RoslynSentinel.Common/EditApplication/WriteRefusalText.cs` (new),
  `RoslynSentinel.Common/EditApplication/WriteRefusal.cs`,
  `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`,
  `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`, `RoslynSentinel.Tests.Common/FoldPendingGuardTests.cs`;
  conditionally `docs/known-long-message-pins.txt` (Defaults).
- Depends on: Step 1.
- Effect: text-neutral on the wire; the fake's StaleRead message gains the "If refused again, wait a moment ..."
  sentence (test-only).
- Change: `public static class WriteRefusalText` in `RoslynSentinel.Common.EditApplication` with
  `public const string StaleReadNext = "Next: re-read the changed file(s), then repeat the edit against the fresh content. If refused again, wait a moment (the server may still be syncing an external change).";`
  and `public const string FoldPendingReason = "changing on disk; retry in a moment";`, each with a `/// <summary>`.
  Use them in PWM's StaleRead `Refuse` text and the fold per-file reason in `CheckFoldPendingAsync`, in
  `WriteRefusal.StaleReadError` and `WriteRefusal.FoldPendingError`, and in the fake's StaleRead message. In
  `FoldPendingGuardTests` replace both literals (the fixture input and the `Does.Contain` assert) with
  `WriteRefusalText.FoldPendingReason` (the assert becomes `Does.Contain(WriteRefusalText.FoldPendingReason)`).
- Done when: `Build` 0 errors; `FoldPendingGuardTests`, `StaleReadGuardTests`, `WriteRefusalTests` pass;
  `Search(mode: text, query: "changing on disk; retry in a moment", includeTests: true)` finds only `WriteRefusalText.cs`.
- Defaults: the composed strings stay byte-identical to today (interpolation around the constants); any other text
  difference is a RESCOPE. If the long-message ratchet reports `docs/known-long-message-pins.txt` dropping for
  `FoldPendingGuardTests.cs`, lower the pin to the measured count as the ratchet instructs.
- Lane: implementer-senior (5 files). Effort: S.

### Step 3 - Own refusal code for the opener conflict
- Done: 698056e91
- Files: `RoslynSentinel.Common/ResultContract.cs`, `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`,
  `RoslynSentinel.Tests.Battery.Basic/ScopedLedgerOperatingModeTests.cs`,
  `RoslynSentinel.Tests.Common/WriteChokepointGuardOrderTests.cs`.
- Depends on: Step 2.
- Effect: behaviour-changing (owner-approved, Decision Q20): an opener conflict (the scoped operation ledger was opened
  by another agent) is refused with `ScopedLedgerOwnedByOtherAgent` instead of `ScopedLedgerBlocked`. The refusal text
  (`$"Refused - {openerConflict}"`) carries no code and is unchanged. The per-target ledger block is unchanged.
- Change: in `FailureCode` add, next to `ScopedLedgerBlocked`, `public const string ScopedLedgerOwnedByOtherAgent =
  "ScopedLedgerOwnedByOtherAgent";` with a `/// <summary>`: the write path refused a change because the scoped operation
  ledger was opened by a different agent; nothing was written; the message names the opener; distinct from
  `ScopedLedgerBlocked` (this agent's open ledger does not track the target). Add the reverse "Distinct from" note to
  `ScopedLedgerBlocked`'s summary. Use the new code at the opener-conflict `Refuse` in `ApplyProposedChangesCoreAsync`
  (the `openerConflict` branch). In `ScopedLedgerOperatingModeTests`, test
  `SingleAgent_TryOpen_Opens_AndRecordsOpener_ThenOtherAgentWriteIsRefusedAsync`, change both
  `Is.EqualTo(FailureCode.ScopedLedgerBlocked)` asserts (on `unrelatedResult` and `trackedResult`; both are opener-branch
  refusals) to the new code; its `Does.Contain("MULTI-AGENT:")` asserts stay. Add to `WriteChokepointGuardOrderTests`:
  `OpenerConflictAndLedgerBlocked_RefusesScopedLedgerOwnedByOtherAgent`.
- Done when: `Build` 0 errors; `ScopedLedgerOperatingModeTests`, `WriteChokepointGuardOrderTests`, the chokepoint
  regression set pass.
- Defaults: a test that asserts `ScopedLedgerBlocked` for a result the opener branch produced changes to the new code
  and is listed in the report; a per-target ledger-block assert never changes; refusal text is otherwise unchanged.
- Lane: implementer-senior (4 files in 4 projects). Effort: S.

### Step 4 - Contract skeleton
- Done: c7eb0f893
- Files: `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs` (new; `WriteChokepoint`, `WriteRequest`,
  `WriteAttempt`, `DiskWriteResult`), `RoslynSentinel.Engines.Core.Workspace/EditAttributionFacts.cs` (new;
  `ForeignWrite`), `RoslynSentinel.Engines.Core.Workspace/EditAttributionState.cs` (three stub methods),
  `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs` (construct and hold `_chokepoint`).
- Depends on: Step 3.
- Effect: text-neutral (new members, no callers except the constructor).
- Change, final signatures; method bodies `throw new NotImplementedException(); // TODO: implement (Step n)`:
  - `internal sealed record WriteRequest(Dictionary<FilePathWrapper, string> Changes, int RetryCount, bool ValidateChanges, bool RollbackOnPartialFailure, IProgress<EngineProgress>? Progress, IReadOnlyCollection<FilePathWrapper> DeletePaths, bool ExactRestore, string? OperationLabel, StaleReadPolicy StaleReadPolicy, bool Verbatim);`
  - `internal sealed class WriteAttempt(WriteRequest request)` with `internal WriteRequest Request { get; } = request;`,
    `internal DiagnosticReport? ValidationReport { get; set; }`, `internal List<FilePathWrapper> UnobservedTargets { get; } = [];`,
    `internal List<OtherDataItem> FoldFindings { get; } = [];`, `internal IReadOnlyList<OtherDataItem> EolFindings { get; set; } = [];`
    (Step 6 adds `MissingBeforeWrite`, `NeedsFullReload`, `FoldFailed`, `WorkspaceInSync`).
  - `internal sealed class DiskWriteResult` with `internal List<string> Succeeded { get; } = [];`,
    `internal List<string> NoOp { get; } = [];`, `internal Dictionary<FilePathWrapper, string> Failed { get; } = [];`,
    `internal List<string> RolledBack { get; } = [];`, `internal List<string> RollbackFailed { get; } = [];`,
    `internal Dictionary<string, string?> PostImages { get; } = new(StringComparer.OrdinalIgnoreCase);`,
    `internal List<string> CreatedFiles { get; } = [];` (the types and comparer of today's locals of the same names).
  - `internal sealed class WriteChokepoint` with a primary constructor
    `(WorkspaceKernel kernel, FileBaseline fileBaseline, ObservedHashLedger observedLedger, WorkspaceLoadTracker loadTracker, EditAttributionState editAttribution, EolPrePass eolPrePass, OpenerTrackingLedger ledger, UnrecoverableCircuitBreaker unrecoverableBreaker, DocumentFolder folder, ReloadCoordinator coordinator, Func<Action?> afterWriteLockAcquired, Func<Action?> afterWriteLeaseDispose, Func<Func<WorkspaceWriteScope, List<string>, CancellationToken, Task<bool>>?> postWriteFoldOverride, ILogger logger)`
    whose every parameter is assigned to a `private readonly` field (`private readonly WorkspaceKernel _kernel = kernel;`
    and so on; the `ReloadCoordinator` pattern, no CS9113), plus
    `internal Task<ApplyChangesResult> ApplyAsync(WriteRequest request, CancellationToken cancellationToken)` and
    `internal Task<ApplyChangesResult> RetryFailedChangesAsync(List<string>? specificFiles, int retryCount, CancellationToken cancellationToken)` (both Step 5).
  - In `WriteChokepoint.cs`:
    `internal sealed class WriteRefusedException(ApplyChangesResult result) : Exception("The write chokepoint refused the change; the refusal is in Result.")`
    with `internal ApplyChangesResult Result { get; } = result;` and a `/// <summary>`: control flow inside
    `WriteChokepoint` only (Decision Q22, Q24); caught in `ApplyCoreAsync` and never thrown past it; deliberately not a
    `SentinelException`. Pattern: `ProjectLoadFailedException` (`RoslynSentinel.Common/WorkspaceManagement/WorkspaceReloadFailure.cs`).
  - `internal sealed record ForeignWrite(string Path, EditAttribution Writer);`
  - On `EditAttributionState` (all Step 7):
    `internal IReadOnlyList<ForeignWrite> FindForeignWritesSince(IEnumerable<string> targets, string agentId, long startSeq)`,
    `internal void RecordAttributions(DiskWriteResult write, IReadOnlyCollection<FilePathWrapper> deletePaths, IReadOnlyDictionary<string, string?> preImages, OperationContext? context, Func<string, string?> hashAfter)`,
    `internal void CommitEffects(DiskWriteResult write, OperationContext? context)`.
  - PWM constructor: `_chokepoint = new WriteChokepoint(...)` right after `_coordinator` is built, passing the existing
    fields, `() => AfterWriteLockAcquiredForTest`, `() => AfterWriteLeaseDisposeForTest`, `() => PostWriteFoldOverride`
    and `logger`; field `private readonly WriteChokepoint _chokepoint;`.
  - Usings the files need: `RoslynSentinel.Common.Data` (`EngineProgress`), `RoslynSentinel.Common.WorkspaceManagement`
    (`StaleReadPolicy`), `RoslynSentinel.Common.BuildModel` (`DiagnosticReport`), `RoslynSentinel.Common`
    (`OtherDataItem`), `RoslynSentinel.Common.CallContext` (`OperationContext`), `RoslynSentinel.Common.OperationLedger`
    (`EditAttribution`), `RoslynSentinel.Common.Paths` (`FilePathWrapper`), `RoslynSentinel.Common.EditApplication`
    (`ApplyChangesResult`), `Microsoft.Extensions.Logging`.
  - `reason` text for the type-creating calls (dto-conventions sections 2 and 7):
    - `NEW-DTO: WriteRequest (Request, Engines.Core.Workspace)` / `Evaluated: ApplyChangesResult - output, not input;
      IWorkspaceMutator.ApplyProposedChangesAsync parameters - no type exists` / `Wire impact: none`.
    - `NEW-DTO: DiskWriteResult (Result, Engines.Core.Workspace)` / `Evaluated: ApplyChangesResult - the wire result
      built later from it plus refusal fields and findings; EditAttribution - one ledger entry` / `Wire impact: none`.
    - `NEW-DTO: ForeignWrite (Item, Engines.Core.Workspace)` / `Evaluated: EditAttribution - no path field` /
      `Wire impact: none`.
    - `DTO-EXEMPT: WriteAttempt is per-call mutable working state of WriteChokepoint, never returned or serialized`.
    - `DTO-EXEMPT: WriteRefusedException is an internal control-flow exception, caught inside WriteChokepoint`.
- Done when: `Build` 0 errors and no new warnings; `PersistentWorkspaceManagerApiSnapshotTests` passes.
- Defaults: one `CreateFile` per new file, one `batchEdits` call per existing file; a signature that does not compile as
  written is a RESCOPE, not a silent change.
- Lane: implementer-senior. Effort: S.

### Step 5 - Move the chokepoint into WriteChokepoint (verbatim)
- Done: 87eafab3b
- Files: `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs`,
  `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`,
  `RoslynSentinel.Tests.Ratchets/WhitespaceRatchetTests.cs`, `RoslynSentinel.Tests/WorkspaceStaleRefusalTests.cs`.
- Depends on: Steps 1, 4.
- Effect: text-neutral (behaviour-neutral move).
- Change:
  - Move into `WriteChokepoint`: the body of `ApplyProposedChangesAsync` (lease wait, finding append, pending-effects
    drop) as `ApplyAsync`; `ApplyProposedChangesCoreAsync` as `private async Task<ApplyChangesResult>
    ApplyCoreAsync(WriteRequest request, CancellationToken cancellationToken)`, whose body starts by binding the
    request to the original local names (`var changes = request.Changes; ... var deletePaths = request.DeletePaths;`,
    replacing `deletePaths ??= []`, which the PWM forwarder now does when building the request) and is otherwise
    unchanged; `CheckConcurrentEditConflict`, `DescribeWriter`, `RevalidateAfterForeignWriteAsync`,
    `CommitEditEffects`, `RecordEditAttributions`, `ComputeEolPrePass`, `BuildUnobservedTargetFinding`,
    `CheckFoldPendingAsync`, `Refuse`, `MaxRereadFacts`, `RereadFacts`, `CountLines` (its only caller is the debug
    formatter block); `RetryFailedChangesAsync` body (it calls the chokepoint's own `ApplyAsync`, building a
    `WriteRequest` the way the PWM forwarder does; it still passes no cancellation token, as today, with
    `// TODO: RetryFailedChangesAsync does not pass its cancellation token to the apply call`); `_failedChangesCache`
    (drop its `// TODO: P7 moves this`). Add `// TODO: WriteRequest.Progress is never read; drop it with the
    IWorkspaceMutator parameter` on `WriteRequest`.
  - Collaborator mapping, the only allowed body changes: `CurrentSolution` -> `_kernel.Solution`, `SolutionPath` ->
    `_kernel.SolutionPath`, `WriteLockOptions` -> `_kernel.WriteLockOptions`, `TryGetObservedHash`/
    `RefreshObservedForWriter`/`RemoveObservedForAllAgents` -> the same calls on `_observedLedger`,
    `ApplyInMemoryDocumentUpdatesAsync` -> `_folder.ApplyInMemoryDocumentUpdatesAsync`, `AfterWriteLockAcquiredForTest`
    -> `_afterWriteLockAcquired()`, `AfterWriteLeaseDisposeForTest` -> `_afterWriteLeaseDispose()`,
    `PostWriteFoldOverride` -> `_postWriteFoldOverride()`, PWM fields `_x` -> the chokepoint's `_x`; plus the request
    binding replacing `deletePaths ??= []` and the removed `!(exactRestore && AllowExactRestoreWhenWorkspaceStale)`
    condition (below).
  - Remove the dead `AllowExactRestoreWhenWorkspaceStale` branch (`!(exactRestore && ...)` becomes no condition on
    `exactRestore`), the const with the last paragraph of the comment block above it (the 4 lines starting "While the
    workspace is stale"; the registry and hash-baseline paragraphs above stay) and the clause naming it in the
    stale-workspace guard comment; in `WorkspaceStaleRefusalTests` drop the comment line naming the const and rename
    `StaleWorkspace_ExactRestoreWrite_IsRefusedWhileExemptionIsOff` to `StaleWorkspace_ExactRestoreWrite_IsRefused`
    (`RenameSymbol`); update the PWM comment that names `ApplyProposedChangesCoreAsync`.
  - PWM keeps one-line forwarders: `ApplyProposedChangesAsync` (builds `WriteRequest`, `deletePaths ?? []`),
    `RetryFailedChangesAsync`; `ResolveEol` stays as it is. Delete PWM's private `RefreshObservedForWriter` and
    `RemoveObservedForAllAgents` (no caller left); keep `TryGetObservedHash` (test callers).
  - `WhitespaceRatchetTests` key -> `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs::ApplyCoreAsync` (count 1).
- Done when: `Build` 0 errors; chokepoint regression set passes; `PersistentWorkspaceManagerApiSnapshotTests` passes;
  equivalence check: the dispatcher compares each moved member with its body at the Step 4 commit (`Git(operation:
  show)`), whitespace normalized and with the mapping above applied, using a scratch script under
  `<scratch root>\plan_pwm_p7\Compare-MovedBodies.ps1` (not committed); zero unexplained differences. Report the PWM
  line count (expected about 800).
- Defaults: a member with another PWM caller stays on PWM and is reported; lock order, `finally` order and the
  `RunPostWriteReloads` call are byte-identical; any difference outside the mapping is a RESCOPE.
- Lane: implementer-senior. Effort: M.

### Step 6 - Core method as the guard list, named guard methods
- Done: cd51ba16b
- Files: `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs`, `RoslynSentinel.Tests.Ratchets/WhitespaceRatchetTests.cs`,
  `docs/current/INBOX.md` (one line).
- Depends on: Step 5.
- Effect: text-neutral (behaviour-neutral restructuring; the order pins guard the order).
- Change, part 1, refusals throw (Decision Q22, Q24):
  - Every refusal site in `ApplyCoreAsync` and its guard helpers (each `return Refuse(...)`, and each
    `return conflict;`/`return revalidation;`/`return foldRefusal;` pass-through) becomes
    `throw new WriteRefusedException(Refuse(...))`, or the helper throws and its caller just calls it. Halt keeps
    throwing `SessionHaltedException`; the solution-not-loaded throw is unchanged.
  - Wrap the whole body of `ApplyCoreAsync` (pre-lock guards included, outside the existing `try`/`finally`) in
    `try { ... } catch (WriteRefusedException refused) { return refused.Result; }`; no other catch of it.
  - The two log-and-pass catches in `CheckConcurrentEditConflict` and `RevalidateAfterForeignWriteAsync` become
    `catch (Exception ex) when (ex is not OperationCanceledException and not WriteRefusedException)`; add at each
    `// TODO: fails open on any bug (logs and lets the write through); decide fail-closed` and one matching INBOX line.
  - Doing this first, in place, leaves blocks without early returns, so part 2 can extract them (`ExtractMethod` if
    active, or by hand).
- Change, part 2, split `ApplyCoreAsync` so it reads as the guard list by phase (the flow reviewed with the owner
  2026-12-22), with a section comment per phase. All are `private` instance methods of `WriteChokepoint`; `attempt` is
  the `WriteAttempt`, `ct` the cancellation token; a guard that needs a request value reads `attempt.Request.X` (it may
  bind it to a local of the old name inside the method). A condition that today wraps a guard call (`!exactRestore`, the
  `staleReadPolicy` check, `lockRoot is not null`) moves into the guard as an early `return`.
  - pre-lock: `void ThrowIfHalted()`, `void RefuseIfWorkspaceStale(attempt)`, `void RefuseIfOpenerConflict(attempt)`,
    `void RefuseIfLedgerBlocks(attempt)`, `void RefuseIfWriteDeleteOverlap(attempt)`,
    `Task RefuseIfCompileFailsAsync(attempt, ct)` (sets `attempt.ValidationReport`, calls `MarkGatePassed` on pass);
  - kernel lock: `void RefuseIfConcurrentEdit(scope, attempt)` (renamed `CheckConcurrentEditConflict`),
    `Task RefuseIfForeignWriteBreaksBuildAsync(scope, attempt, ct)` (renamed `RevalidateAfterForeignWriteAsync`),
    `Task AcquireOsLockOrRefuseAsync(scope, attempt, ct)` (the whole `lockRoot` block, including
    `_afterWriteLockAcquired()?.Invoke()`; returns nothing);
  - OS lock: `Task<Dictionary<string, string?>> CapturePreImagesAsync(attempt, ct)` (fills
    `attempt.MissingBeforeWrite`), `Task RefuseIfStaleReadAsync(attempt, preImages, ct)` (it awaits `GetTextAsync`;
    fills `attempt.UnobservedTargets`), `Task RefuseIfFoldPendingAsync(scope, attempt, preImages, ct)` (renamed
    `CheckFoldPendingAsync`; fills `attempt.FoldFindings`),
    `Dictionary<string, string> ComputeContentsToWriteOrRefuse(attempt, preImages)` (returns the contents to write, sets
    `attempt.EolFindings`; refusal moved text-for-text: unreachable today, Decision Q11), `void RecordBomState(attempt,
    preImages)`;
  - write, each filling one `DiskWriteResult write` created just before the deletes:
    `Task ApplyDeletesAsync(attempt, write, ct)`, `Task WriteFilesAsync(attempt, preImages, contentsToWrite, write, ct)`
    (the write loop with the debug `Formatter.Format` call and the `_failedChangesCache` writes),
    `Task RollbackAsync(attempt, preImages, write, ct)` (the rollback block as it is, including any retry-cache update);
  - post-write: `void RecordObservedState(attempt, write)` (observed create-on-write, then `MarkWritten`),
    `void RecordWrite(scope, attempt, preImages, write)` (calls `RecordEditAttributions` then `CommitEditEffects`, each
    keeping its own log-and-pass catch, now reading `write`; the `CommitEditEffects` call becomes
    `CommitEditEffects(scope, write.Succeeded, write.NoOp, write.Failed.Count == 0)` and `RecordEditAttributions` reads
    `write.Succeeded`/`write.NoOp`/`write.PostImages` the same way), `Task SyncInMemoryAsync(scope, attempt, write)`
    (sets `attempt.NeedsFullReload`, `attempt.WorkspaceInSync`, `attempt.FoldFailed`),
    `ApplyChangesResult BuildResult(attempt, preImages, write)`.
  Stay inline in `ApplyCoreAsync`: creating `attempt` (first statement, before the boundary `try`, so the `finally`
  reads `attempt.FoldFailed` and `attempt.NeedsFullReload`), the activity touch, `EnterWriteAsync`, the retry-cache
  clear for the batch, the `try`/`finally` with the scope dispose and `RunPostWriteReloads`, and the
  solution-not-loaded throw. Exact parameter types follow the locals they replace; a different parameter list that
  compiles and keeps the call order is fine and is reported.
  Local-to-member mapping (also the normalization table for the Done-when compare): `changes`, `deletePaths`,
  `exactRestore`, `operationLabel`, `staleReadPolicy`, `verbatim`, ... -> `attempt.Request.<PascalCase>`;
  `validationReport` -> `attempt.ValidationReport`; `unobservedTargets`, `foldFindings`, `eolFindings`,
  `missingBeforeWrite`, `needsFullReload`, `foldFailed`, `workspaceInSync` -> `attempt.<PascalCase>` (Step 6 adds the
  last four to `WriteAttempt` with the locals' types); `succeeded`, `noOp`, `failed`, `rolledBack`, `rollbackFailed`,
  `postImages`, `createdFiles` -> `write.<PascalCase>`; no tuples. Add
  `// TODO: ConcurrentEditRefused text carries dispatcher policy (MULTI-AGENT line); move it to the dispatch brief` at
  both `ConcurrentEditRefused` texts. `WhitespaceRatchetTests` key ->
  `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs::WriteFilesAsync`.
- Done when: `Build` 0 errors; chokepoint regression set passes (all `WriteChokepointGuardOrderTests` included);
  mechanical check for the guard no test pins: the dispatcher extends the Step 5 compare script to list, before
  (Step 5 commit) and after, every `Refuse(...)` argument list (before: in `return Refuse(...)`; after: in
  `throw new WriteRefusedException(Refuse(...))`) and the order of guard and core-step calls, normalized by the
  local-to-member mapping above, and finds no difference other than the renames above; it also confirms `catch (WriteRefusedException` appears exactly once and both
  log-and-pass filters name `WriteRefusedException`; report the `ApplyCoreAsync` line count (aim about 100-120).
- Defaults: names as listed; a core step over about 80 lines may be split further and the split reported (then the
  ratchet key follows the method holding `Formatter.Format`); the call order of guards and core steps is unchanged; a
  guard whose extraction would change behaviour stays inline and is reported; a refusal found inside any other
  `catch (Exception)` block than the two named is a RESCOPE (Q24 found none).
- Lane: implementer-senior. Effort: M.

### Step 7 - Edit-attribution rules on EditAttributionState
- Done: 520971cd9
- Files: `RoslynSentinel.Engines.Core.Workspace/EditAttributionState.cs`,
  `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs`, `RoslynSentinel.Tests.Common/EditAttributionStateTests.cs`.
- Depends on: Step 6.
- Effect: text-neutral (behaviour-neutral move).
- Change: implement the three methods from the bodies of the chokepoint's `RefuseIfConcurrentEdit` (the `GetLatest`
  loop: skip null, `Seq <= startSeq`, null agent, same agent; return `ForeignWrite(path, latest)` per hit, in target
  order), `RecordEditAttributions` (skip no-op; Delete for delete paths; Create when the pre-image is null, else
  Write; `hashAfter(path)`) and `CommitEditEffects` (wrote = `write.Failed.Count == 0` and a succeeded file that is not
  no-op, the call-site expression after Step 6; null context returns; not wrote -> `TakePendingEffects`; else
  `CommitPendingEffects(EditEffects)`). `RefuseIfConcurrentEdit` and `RecordWrite` call them and keep their
  `exactRestore` and context pre-checks, `Refuse`, `DescribeWriter`, `RereadFacts` and their own log-and-pass
  try/catch (`RefuseIfConcurrentEdit` keeps its `WriteRefusedException` filter from Step 6; the attribution and
  effects catches wrap no refusal, have no such filter and stay separate); the chokepoint passes
  `path => _fileBaseline.TryGetHash(path, out var hash) ? hash : null`. Delete the chokepoint's now-empty
  `RecordEditAttributions` and `CommitEditEffects` if `RecordWrite` calls the state directly. Remove all four
  `// TODO: P7 - state is on EditAttributionState ...` markers. Update the `EditAttributionState` class doc ("holds no
  guard logic ... until P7") to say it owns the attribution rules. Add tests to `EditAttributionStateTests`:
  `FindForeignWritesSince_ReturnsOnlyOtherAgentsAfterStartSeq`, `RecordAttributions_SkipsNoOpAndLabelsCreateWriteDelete`,
  `CommitEffects_DropsPendingEffectsWhenNothingWasWritten`.
- Done when: `Build` 0 errors; the three new tests and the chokepoint regression set pass.
- Defaults: the new methods hold no lock and catch nothing; tests assert ledger entries (`Op`, `HashAfter`, count) and
  index contents, not text.
- Lane: implementer-senior. Effort: S.

### Step 8 - Docs, stub search and close
- Done: c856669db
- Files: `docs/current/proposals/proposal_pwm_composition_facade.md` (P7 paragraph: the code's phases, `WriteLockBusy`,
  no cache invalidation, `EditAttributionState` owns the attribution rules; Progress row with the measured PWM line
  count and the interim note of Decision Q16; Status), `docs/current/references/reference_architecture_map.md` (the
  "guard methods stay in PWM until P7" sentence and the "Write chokepoint" section),
  `docs/current/references/reference_code_file_write_paths.md` (steps naming PWM chokepoint members and
  `_failedChangesCache`), `docs/current/references/reference_file_watcher_and_drift_detection.md` (the
  `_failedChangesCache` marker sentence), `docs/current/ideas/idea_lock_free_reads_and_concurrent_call_token.md` and
  `docs/current/proposals/proposal_cross_session_write_journal.md` (references to moved members),
  `docs/current/INBOX.md` (one line correcting the 2026-12-22 13:00 `_failedChangesCache` line),
  `docs/current/TODO.md` (P7 line; new entry "typed writer hint for ConcurrentEditRefused, MULTI-AGENT rule into the
  dispatch brief" per Decision Q14, effort S-M; new `[DS]` entry "ApplyChangesResult outcome redesign: stored, always-set
  outcome and code via factories or a public throw for refusals; evaluate caller-declared batch intent" per Decision
  Q23, linking this plan and `proposals/proposal_throw_typed_exceptions_not_failure_results.md`), this plan.
- Depends on: Steps 1-7.
- Effect: docs only.
- Change: as listed; `Search(mode: text, query: "NotImplementedException")` over `WriteChokepoint.cs`,
  `EditAttributionState.cs`, `EditAttributionFacts.cs` finds nothing; close the plan with `ProjectDoc` (`action: close`).
- Done when: the stub search is empty; `Git(status)` shows no files other than the ones listed in this step.
- Defaults: doc text states the code's current shape; no line numbers; dated findings docs are left as written.
- Lane: dispatcher. Effort: S.

## Tests

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `WriteChokepointGuardOrderTests` (9 methods in Step 1, the tenth in Step 3) | engine | adjacent guard order | real PWM via `TestEngines` (the chokepoint is the behaviour; same fixture as the chokepoint regression set) | `RefusalCode`, `IsCompileRejection`, `ValidationResult`, exception type | green on unchanged code (Step 1) and after Steps 3, 5, 6, 7 |
| `WriteChokepointGuardOrderTests.OpenerConflictAndLedgerBlocked_RefusesScopedLedgerOwnedByOtherAgent` | engine | opener conflict has its own code and wins over the ledger block | as above | `RefusalCode == FailureCode.ScopedLedgerOwnedByOtherAgent` | green from Step 3 |
| `ScopedLedgerOperatingModeTests` (changed asserts) | engine | opener conflict code | as today | `RefusalCode` | green |
| `EditAttributionStateTests.FindForeignWritesSince_ReturnsOnlyOtherAgentsAfterStartSeq` | engine | conflict query rules | in-memory `EditAttributionLedger` | returned paths and writers | green |
| `EditAttributionStateTests.RecordAttributions_SkipsNoOpAndLabelsCreateWriteDelete` | engine | attribution record rules | in-memory ledger, a `DiskWriteResult` | entry count, `Op`, `HashAfter` | green |
| `EditAttributionStateTests.CommitEffects_DropsPendingEffectsWhenNothingWasWritten` | engine | effect commit rule | in-memory `EditEffectIndex`, `OperationContext`, a `DiskWriteResult` | index contents | green |
| `FoldPendingGuardTests` (changed literals) | engine | fold reason single source | as today | `Does.Contain(WriteRefusalText.FoldPendingReason)` | green |
| Chokepoint regression set (Execution rules) | engine/service | everything else unchanged; after Step 6 also that no `WriteRefusedException` escapes (every refusal test gets a result, not an exception) and that the two log-and-pass filters let the refusal through (guard-order pairs 6-8) | as today | as today | green after Steps 2, 3, 5, 6, 7 |

No baseline run: nothing is judged against a measured number (performance: Decision Q18). No out-of-process work.

## Out of scope

- `IWorkspaceHealthReporter` and `ISolutionCandidateSource` off PWM (own plan).
- `FakeWorkspaceManager` as the real hub; parity-test removal (own plan).
- Retiring `_internalChanges`; lock-free reads.
- Other guard-order or behaviour changes (Q12); the MULTI-AGENT text (Q14, own follow-up).
- Cancellation versus rollback (`// TODO:` markers in the write loop), the hard-coded 500 ms write retry delay,
  `SolutionFilePath()` markers, the unguarded second background reload (INBOX).

## Risks and open decisions

- Step 1 pairs 6 and 7 (revalidation) need a foreign write between the compile gate and the lock; if the
  `EditAttributionRevalidationTests` setup cannot combine it with the other condition, the pair is skipped and reported
  (Defaults). The Step 6 filter coverage then rests on `EditAttributionConflictRefusalTests` and
  `EditAttributionRevalidationTests` in the regression set (a swallowed refusal lets the write through and fails them).
- Steps 5 and 6 are large hand moves in one file; the order pins, the regression set and the Step 5 and 6 mechanical
  checks are the guard.
