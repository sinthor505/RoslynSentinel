# Plan: make a failed write throw, so a returned write result means success

**Status:** IMPLEMENTED 2026-12-24 (approved the same day). A failed or partial write throws and a returned write result means success, in 27 compile-green steps (1-22: 30296bdff, d464b597c, f5714bf13, 75f90728c, 2341db53d, 698e9ee97, 0ae93ff53, 815100d28, a0d65b21b, f90d4b21d, a3cca65f3, b4fec4a64 + 71a4fbfac, 7fe6c0f4a, 866a6f7cc, 5d4e3e1dc, ff680f903, a900278d9 + afe2efd72, 14b56632c, e34c5ba45, fdad50944, 42af61eee, 2049db3e0; 23: fbac8ffed, 24: b1814f93a, 25: fa0f0e421, 26: 26ed40e56, 27: 8159b6661 + 1e8a4a635). As built: Step 23 also fills `Failure.FailedFiles` on a collateral-change refusal and makes `WriteRefusal.Map` public; Step 27 also removes `WriteFailure.From` and the `ThrowIfFailed` test in `WriteFailureTests`; Step 27 also drops the unused `_editAttributionLedgerProvider` of `WholeFileWriteService` and `CoreRefactoringService` and corrects the `NoOpFiles` doc comment (a duplicate edit's files are not in `SucceededFiles`); Step 23 also removes the `WriteValidatedAsync` line from the engine return-shape baseline, Step 24 also the `[Obsolete]` on the implementers' old members, and Step 27's `WriteRefusal.ThrowIfFailed` does not exist.

## Problem

`ApplyChangesResult` (`RoslynSentinel.Common/EditApplication/ApplyChangesResult.cs`) does not say what happened to a
write. `Code` is derived from `IsError`, `RefusalCode` and `ValidationResult`, so a disk failure gets `WriteFailed`
only by elimination; `Status` is derived through `ResultStatusExtensions.FromFlag`, so a partial write reports the
same status as a total failure.

This has a live effect (grounding, 0ef7a247c): `WriteChokepoint.BuildResult` attaches the passing validation report
to a disk failure, and `AsyncifyService` and `CommentingService` read `ValidationResult != null` as "compile
rejected", so they report a disk failure as a compile failure.

Sources: Decision Q23 of [plan_pwm_p7_write_chokepoint_pipeline](plan_pwm_p7_write_chokepoint_pipeline.md);
[proposal_throw_typed_exceptions_not_failure_results](../../proposals/proposal_throw_typed_exceptions_not_failure_results.md);
the `TODO.md` entry "`ApplyChangesResult` outcome redesign".

## Original intent

Accepted by the owner 2026-12-23.

- **Goal:** a caller can tell what happened to a write (applied, no-op, refused, compile-rejected, disk failure,
  partial) from something set explicitly.
- **Non-goals:** new guards or refusal codes; changes to guard order or locking; the rest of the exceptions migration
  (S4 leftovers, S5, Q4b); the `PersistentWorkspaceManager` composition work.
- **Hard requirements:** no path can build a result without a definite outcome and code; a failure cannot be read as
  success by a caller that forgets to check; no information is lost (failed files, diagnostics, images, facts).
- **Aims:** callers stop branching on `RefusalCode`. (The aim about the parked "Services rebuild engine returned
  failures into exceptions" sites was dropped by the owner 2026-12-23.)
- **It worked if:** adding a new way for a write to fail takes one edit that sets outcome and code, and no caller has
  to reconstruct either.
- **Parent target state** (the exceptions proposal): failures throw, results carry successful or legitimately empty
  outcomes, and a partly applied change stays a result. The mechanism for this type is Q1.

## Decision

- 2026-12-23 (intake): the intent above is accepted; caller-declared batch intent stays in this plan as a question (Q2)
  and is built only if a measured caller needs it. Why: owner.
- 2026-12-23, Q1 (owner chose B): the apply call throws when the disk is unchanged and the request was not honoured
  (guard refusal, compile rejection, fully failed or fully rolled back write); the exception carries code, failed files,
  diagnostics and facts. Why: a forgotten check fails loudly; matches the parent target state and P7 Q22. Evidence:
  46 call sites, none ignores a failure today.
- 2026-12-23, Q2 (owner): caller-declared batch intent is a follow-up, not part of this plan.
- 2026-12-23, Q4 (owner): the aim about the parked rebuild sites is dropped; that `TODO.md` entry stays parked.
- 2026-12-23, D8 (implementer default): migration-first. The throwing member goes beside the old one, the old one is
  marked `[Obsolete("Use ...")]` so CS0618 lists the callers still to move, and it is removed last.
- 2026-12-23, D9 (Q5): replaced by D15.
- 2026-12-23, D10 (Q6, decided, report): the exception derives from `SentinelException`. A write that changed nothing
  is an `EditRefusedException` kind; that type's contract ("nothing was written") keeps it from carrying a partial write.
- 2026-12-23, D11 (Q7, implementer default): each per-item site catches the write exception explicitly, ahead of any
  generic catch, and records the item as failed. Three `AsyncifyService` cleanup sites would otherwise claim success,
  and four loops would lose the record of earlier writes.
- 2026-12-23, Q3 (owner): a partly applied write throws too. A returned result means the whole request landed
  (applied or no-op). The error members (`IsError`, `FailedFiles`, `RefusalCode`, `Code`, the rollback lists) leave
  `ApplyChangesResult`; the per-file list (`WriteFailureFile`) moves to the exception. Why: only this meets "a failure
  cannot be read as success". Amends the parent proposal for disk failures only; deliberately skipped call sites stay
  results.
- 2026-12-23, D12 (decided, report): the partial-write exception also carries the pre-images, post-images and created
  files in process (never on the wire). Why: the hard requirement names images, though no caller reads them on a
  failure today.
- 2026-12-24, Q8 (owner chose B): `ValidateAndApplyService` throws for every failure (write failure, compile
  rejection, pre-check refusal); `ApplyOutcome` loses `Error` and `Validation` and is success-only. Why: owner; a
  returned value then always means success.
- 2026-12-24, D13 (implementer default): the service keeps what it adds today (operation name, attribution findings) and
  throws it, so code and text do not change for the 54 callers that rethrow. A compile rejection's exception carries
  the `DiagnosticReport` (`MoveMember` reads it). A partial write (failed rollback) keeps the partial-write exception
  type. Migration as in D8, reusing `ApplyOutcome`.
- 2026-12-24, D14 (implementer default): the callers that rewrite, mask, retry, loop or return the error keep today's
  behaviour with a filtered `catch`.
- 2026-12-24, D15 (implementer default, replaces D9): the new write member takes the caller's operation label and builds
  the exception's message with the existing `WriteRefusal` wording, so no message moves into a translator and the sites
  that call `WriteRefusal.TryMap` today keep their text. Services and engines still hard-code no tool name.
- 2026-12-24, D16 (implementer default): contract in `RoslynSentinel.Common.EditApplication`:
  `WriteRejectedException : EditRefusedException` (nothing written), `PartialWriteException : SentinelException`, both
  `IWriteFailure`, both carrying one `WriteFailure` record. `ToolErrorDetail.ToResultError` copies `OtherData` from the
  partial one too. New members `WriteChangesAsync` and `RetryWriteAsync` on `IWorkspaceMutator` (implementers:
  `PersistentWorkspaceManager`, `FakeWorkspaceManager`) call the old ones and throw; a later step moves the throw into
  the chokepoint and removes the old members and error fields.
- 2026-12-24, owner (approved after review round 1): `ApplyChangesResult.IsError` stays as
  `[Obsolete] public bool IsError => false;` instead of being removed. Why: the compiler then lists every remaining
  read without a build break; `plan_operation_success_contract` removes it when the type moves to `IOperationSuccess`.
  Amends the member list in Q3.
- 2026-12-24, D18 (implementer default): the `WriteFailure` record carries everything a failed result holds today,
  including the rollback lists, workspace-sync flags, workspace version and chokepoint findings, so nothing is lost. A
  direct write failure puts the findings on the wire (`otherData`); the service path keeps today's wire content.
- 2026-12-24, D19 (implementer default): the guards keep throwing the internal `WriteRefusedException`. Their catch
  blocks swallow every other exception and let the write proceed, so a write exception thrown inside them would turn a
  refusal into a silent write.
- 2026-12-24, D20 (implementer default): `ValidationResult` stays on the success result (it is on the wire today).
- 2026-12-24, D21 (implementer default): a caller message that says nothing was written must not be used for a
  `PartialWriteException`.
- 2026-12-24, D22 (CLAUDE.md, "untested functionality can wait"): no test for a partial write reaching `MoveMember`.
- 2026-12-24, direction check: goal, non-goals and hard requirements match the steps. The aim "callers stop branching
  on `RefusalCode`" is only partly met: `CommentingService` and `AsyncifyService` still choose text by
  `Failure.RefusalCode` or `Failure.Diagnostics` (D14). No caller reconstructs the outcome or code.
- 2026-12-24, Readiness (plan-design): independent review clean at 2a8ca292f (round 2 findings applied).

## Grounding facts (0ef7a247c)

- 46 call sites of `ApplyProposedChangesAsync`/`RetryFailedChangesAsync`: 12 turn a failure into an exception, 4 return
  it, 29 record it per item in a batch, 1 drops it (`NearMissAutoCorrector`, auto-correct retry). None discards the
  result or skips `IsError`.
- Only two sites branch on a specific code (`ValidateAndApplyService`: `ConcurrentEditRefused`; `WriteRefusal.TryMap`);
  every other `RefusalCode` read is null or non-null.
- `rollbackOnPartialFailure: true` at 6 sites, all atomic edits; no explicit `false`. The Commenting seed,
  `AddCancellationTokenCore`, `FlagMigrationCandidatesCore` and `RunFlagPhaseAsync` take the default and then say
  nothing was written (confirmed in review round 1).
- `ResultStatus` has `PartialSuccess`, which is not an error status. There is no `PartialFailure`.
- Producers: `WriteChokepoint` (refusal factory, `BuildResult`), `FakeWorkspaceManager`; `with` copies only add data.
  Two duplicate-edit no-ops in `WorkspaceFileEditService` leave `NoOpFiles` unset.
- The type is itself the wire result of WriteFile, DeleteFile, ApplyDiff, ApplyUnifiedDiff, CreateFile,
  RetryFailedChanges and (nested) ReplaceSnippet. No golden pins `refusalCode`, `code` or `status`.
- Files over 1500 lines among consumers: `AsyncifyService`, `WorkspaceFileEditService`, `AsyncBatchEngine`.
- The Basic write tools already throw on a compile rejection (`WriteFile` checked: `EditImpactGate.RejectionAsync`,
  after the near-miss try), so their wire shape does not change. Near-miss recovery reads a returned compile rejection.
- 2026-12-24, probe: `ReplaceSnippet` `action: validate`, two identical rethrow statements in
  `AdvancedRefactoringService.cs` deleted in one batch by `matchLine` (lines 88 and 104): 0 diagnostics, nothing
  written. A snippet whose second-line indentation differs from the site is rejected with the candidate lines.

## Current design

- A write either returns (the whole request landed) or throws `IWriteFailure`: `WriteRejectedException` (nothing
  changed) or `PartialWriteException` (some files changed). Both carry a `WriteFailure` record.
- `ValidateAndApplyService` behaves the same; `ApplyOutcome` is success-only.
- The message is built where the write is called, from the caller's operation label (D15).
- `ApplyChangesResult` loses its failure members; `IsError` stays, obsolete and always false; `ValidationResult` stays.
- Callers move in slices; the old names survive.
- Left out: caller-declared batch intent (follow-up); the parked engine-result rebuild sites.
- Direction check 2026-12-24: Q8 widens the work to `ApplyOutcome`. Related growth, same parent target; not one of the
  excluded migration items.

Design review 2026-12-24 (checklist items 1-7, 14, 15): all pass. Per-item catches add lines to `AsyncifyService` and
`AsyncBatchEngine` (both over 1500), so record a failed write through the shared `IWriteFailure` shape.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Common.EditApplication.ApplyChangesResult` | exists; public record |
| type | `RoslynSentinel.Engines.Core.EditApplication.ApplyOutcome` | exists; public record |
| type | `RoslynSentinel.Engines.Core.EditApplication.ValidateAndApplyService` | exists; public class |
| type | `RoslynSentinel.Common.EditApplication.WriteRefusal` | exists; public static |
| type | `RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator` | exists; public interface |
| type | `RoslynSentinel.Common.ErrorVocabulary.EditRefusedException` | exists; public |
| type | `RoslynSentinel.Common.ErrorVocabulary.SentinelException` | exists; public abstract |
| path | `RoslynSentinel.Common/EditApplication/WriteFailureExceptions.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Common/WriteFailureTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/Resources/Golden/wire/A.ReplaceSnippet.success.txt` | exists |
| path | `RoslynSentinel.Tests/ReplaceSnippetDuplicateApplyTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/ExceptionFamilyShapeTests.cs` | exists |
| path | `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs` | exists |
| path | `RoslynSentinel.Tests.Common/AppliedChangeSummaryFromTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Advanced/StaleReadCodeAugmentEngineTests.cs` | exists |
| snippet | `RoslynSentinel.Tests.Ratchets/StaleReadPolicyRatchetTests.cs`: `private const string ApplyMethodName = "ApplyProposedChangesAsync";` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs`: `private ApplyChangesResult BuildResult(` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs`: `catch (WriteRefusedException refused)` | 1 match |
| snippet | `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs`: `return leaseWait is { } waitResult ? waitResult.AppendFindingTo(applied) : applied;` | 1 match |
| snippet | `RoslynSentinel.Common/IResultStatus.cs`: `status is not (ResultStatus.Success or ResultStatus.AlreadyInState or ResultStatus.PartialSuccess);` | 1 match |
| snippet | `RoslynSentinel.Common/EditApplication/WriteRefusal.cs`: `public static EditRefusedException ToException(ResultError error) =>` | 1 match |
| snippet | `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`: `"RoslynSentinel.Engines.Core.EditApplication.ApplyOutcome.Error"` | 1 match |
| slice | Step 3: 1 files, 3 edits | within tier D0 |
| slice | Step 5: 1 files, 23 call sites, 1 projects, 2 operations | within tier S1 |
| slice | Step 6: 1 files, 18 call sites, 1 projects, 2 operations | within tier S1 |
| slice | Step 7: 5 files, 17 call sites, 2 projects, 2 operations | within tier S1 |
| slice | Step 10: 2 files, 6 edits | within tier D0 |
| slice | Step 13: 2 files, 8 edits | within tier D0 |
| slice | Step 14: 1 files, 8 edits | within tier D0 |
| slice | Step 25: 40 files, 130 call sites, 8 projects, 1 operations | within tier S3 |

## Execution rules

Run mode: Batched - 27 steps across nine projects, with paired lanes and a test-writer lane.

- One `Build` or `RunTest` at a time; in a pair the lanes edit and the dispatcher builds once.
- Every commit builds with 0 errors, checked with the `Build` tool. CS0618 warnings are expected (old members between
  steps 2 and 25, `IsError` after step 27); do not suppress them.
- **Interim names.** `WriteChangesAsync`, `RetryWriteAsync` (`IWorkspaceMutator`) and `WriteValidatedAsync`
  (`ValidateAndApplyService`) exist only until steps 23 to 25, which return to today's names. Success-path callers
  never change.
- **Moving a caller: keep every branch.** `var r = await Apply(); if (r.IsError) { A }` becomes a `try` around that one
  call with `catch (Exception ex) when (ex is IWriteFailure)` holding `A`. One `try` per apply call, so the statements
  after `A` (including a second cleanup write) still run as today. Inside `A`: `r.X` becomes
  `((IWriteFailure)ex).Failure.X`; `r.Code` becomes `ErrorCode`; `r.IsCompileRejection` and "`ValidationResult` is
  set" become `Failure.Diagnostics is not null`; `r.Summary` becomes `Failure.Summary`, never `ex.Message` (which
  carries the label prefix).
- A generic catch that would otherwise receive a write failure excludes it, unless today it already receives that
  failure as a throw; then keep that flow and read `Failure.Summary` there.
- **Partial writes.** Where a moved caller's text says nothing was written, a `PartialWriteException` gets a text saying
  the write was partial, listing `Failure.SucceededFiles` without the `Failure.NoOpFiles` entries, and
  `Failure.RollbackFailedFiles` (D21).
- Adding a prefix or findings to a failure: `throw ((IWriteFailure)ex).With(messagePrefix, addOtherData);`. The type
  and the `WriteFailure` are kept. The prefix lands in front of the message's `Write:` label (and a disk failure keeps
  its per-file text); that text change is accepted.
- Defaults for every step: keep today's message text and codes where the exception can carry them; the lower-risk
  option on a tie; unspecified behaviour is a RESCOPE.
- Regression net for the moved callers (they assert the wire result and must stay unchanged):
  `WriteFailureToolTests`, `UndoChangeConcurrentEditTests`, `AsyncifyToolsTests`, `StaleReadAsyncifyTests`,
  `AsyncBatchEngineFlagOutcomeTests`, `NearMissAutoCorrectTests`, `NearMissRejectionTests`.

Overlap: see "Risks and open decisions".

| Step | Files | Sites or edits | Lane | Limit | Pairs with |
| --- | --- | --- | --- | --- | --- |
| 1 exception contract | 4 | - | implementer-senior | - | - |
| 2 mutator members | 5 | - | implementer-senior | - | - |
| 3 `WriteValidatedAsync` | 1 | 3 edits | implementer | D0 | - |
| 4 contract tests | 3 | - | test-writer | - | 5 |
| 5 `AdvancedRefactoringService` | 1 | 23 sites | implementer-sweep | S1 | 4 |
| 6 `RefactoringStructuralService` | 1 | 18 sites | implementer-sweep | S1 | 7 |
| 7 five smaller files | 5 | 17 sites | implementer-sweep | S1 | 6 |
| 8 `CoreRefactoringService` | 1 | - | implementer-senior | - | 14 |
| 9 move and crefs paths | 4 | - | implementer-senior | - | 10 |
| 10 category apply, code transform | 2 | 6 edits | implementer | D0 | 9 |
| 11 write tools | 1 | 5 applies | implementer-senior | - | 15 |
| 12 file edit service | 2 | 6 applies | implementer-senior | - | 16 |
| 13 near-miss, augment engine | 2 | 8 edits | implementer | D0 | - |
| 14 commenting | 1 | 8 edits | implementer | D0 | 8 |
| 15 batch engine | 1 | 11 applies | implementer-senior | - | 11 |
| 16 asyncify, part 1 | 1 | 9 applies | implementer-senior | - | 12 |
| 17 asyncify, part 2 | 1 | 9 applies | implementer-senior | - | 19 |
| 18 per-item behaviour tests | 4 | - | test-writer | - | - |
| 19 guard fixtures | 7 | 34 tests | test-writer | - | 17 |
| 20 other `Tests.Common` | 5 | 12 tests | test-writer | - | 21 |
| 21 `Tests` and `Battery.Basic` | 8 | 11 tests, 1 helper | test-writer | - | 20 |
| 22 `ApplyOutcome.Error` asserts | 8 | 9 tests, 2 helpers | test-writer | - | - |
| 23 service throws | - | - | implementer-senior | - | alone |
| 24 chokepoint throws | 5 | - | implementer-senior | - | alone |
| 25 return to today's names | ~40 | ~130 sites | implementer-sweep | S3 | alone |
| 26 drop success-side failure asserts | - | - | test-writer | - | - |
| 27 remove failure members | - | - | implementer-senior | - | alone |

## Steps

### Step 1 - exception contract
- Files: `RoslynSentinel.Common/EditApplication/WriteFailureExceptions.cs` (new),
  `RoslynSentinel.Common/EditApplication/WriteRefusal.cs`, `RoslynSentinel.Common/ToolErrorDetail.cs`,
  `RoslynSentinel.Tests.Server/ExceptionFamilyShapeTests.cs`
- Depends on: none
- Effect: text-neutral (no callers).
- Change:
  - `record WriteFailure(string Summary, Dictionary<FilePathWrapper, string> FailedFiles, string? RefusalCode = null,
    IReadOnlyList<string>? SucceededFiles = null, IReadOnlyList<string>? NoOpFiles = null,
    IReadOnlyList<string>? RolledBackFiles = null, IReadOnlyList<string>? RollbackFailedFiles = null,
    DiagnosticReport? Diagnostics = null, IReadOnlyDictionary<string, string?>? PreImages = null,
    IReadOnlyDictionary<string, string?>? PostImages = null, IReadOnlyList<string>? CreatedFiles = null,
    List<OtherDataItem>? OtherData = null, bool WorkspaceInSync = false, bool NeedsFullReload = false,
    int WorkspaceVersion = 0, DiagnosticReport? RefusalReport = null)` with
    `IReadOnlyList<IEngineHint> Facts { get; init; } = [];`. `Diagnostics` is set only for a compile rejection (what
    `IsCompileRejection` tests today), never for a disk failure or a refusal. A refusal that holds a report today (the
    foreign-write refusal) puts it in `RefusalReport` (D18).
    NEW-DTO: WriteFailure (Item, Common.EditApplication). Evaluated: `ApplyChangesResult` - means success after step 27;
    `ResultError` - no file lists, diagnostics or images. Wire impact: none.
  - `interface IWriteFailure { string ErrorCode { get; } WriteFailure Failure { get; }
    Exception With(string? messagePrefix = null, IReadOnlyList<OtherDataItem>? addOtherData = null); }`. `With` returns
    a copy of the same type.
  - `WriteRejectedException : EditRefusedException, IWriteFailure` - nothing was written. Constructed from a
    `ResultError` (message, code, detail, `StructuredDetail`, `OtherData`, facts) and a `WriteFailure`.
  - `PartialWriteException : SentinelException, IWriteFailure` - same construction, plus
    `IReadOnlyList<WriteFailureFile> Files` and `OtherData`.
  - `static class WriteFailureExceptions`: `Create(WriteFailure, string? operationLabel, EditAttributionLedger?)` and
    `ThrowIfFailed(ApplyChangesResult, ...)` (no-op on success). Message, code, `StructuredDetail` and facts come from
    `WriteRefusal` (label, or `Write` when null); `OtherData` is `Failure.OtherData`. A compile rejection gets code
    `FailureCode.ValidationFailed` and `"{label}: {Summary}"`. Partial means `SucceededFiles` holds a file that is not
    in `NoOpFiles`, or `RollbackFailedFiles` is not empty (a rollback clears `SucceededFiles`).
  - `WriteRefusal`: the four private builders take a `WriteFailure`; `TryMap` converts and keeps its signature.
  - `ToolErrorDetail.ToResultError` copies `OtherData` from `PartialWriteException` as it does for
    `EditRefusedException`.
  - `ExceptionFamilyShapeTests`: add `PartialWriteException` to `DirectChildNames`.
- Done when: `Build` 0 errors; `ExceptionFamilyShapeTests` passes.
- Effort: S

### Step 2 - throwing members on the workspace mutator
- Files: `RoslynSentinel.Common/WorkspaceManagement/IWorkspaceMutator.cs`,
  `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`,
  `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`,
  `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`,
  `RoslynSentinel.Tests.Ratchets/StaleReadPolicyRatchetTests.cs`
- Depends on: 1
- Effect: text-neutral.
- Change: add `WriteChangesAsync` (signature of `ApplyProposedChangesAsync`) and `RetryWriteAsync` (signature of
  `RetryFailedChangesAsync` plus a last parameter `string? operationLabel = null`). Each calls the old member, passing
  every argument by name (including `staleReadPolicy:`), then `WriteFailureExceptions.ThrowIfFailed` with
  `operationLabel` and the manager's attribution ledger (`WriteRefusal.LedgerOf(EditAttribution)` in the real manager).
  Mark the old interface members `[Obsolete]`. Add the two members to the API snapshot. The stale-read ratchet matches
  both `ApplyProposedChangesAsync` and `WriteChangesAsync`, so moved calls stay checked.
- Done when: `Build` 0 errors; `PersistentWorkspaceManagerApiSnapshotTests` and `StaleReadPolicyRatchetTests` pass.
- Effort: S

### Step 3 - throwing member on the validate-and-apply service
- Files: `RoslynSentinel.Engines.Core/EditApplication/ValidateAndApplyService.cs`
- Depends on: 1
- Effect: text-neutral.
- Change: move the body into a private method with a `throwOnFailure` flag; `ValidateAndApplyAsync` calls it with
  false, the new `WriteValidatedAsync` (same parameters) with true. Where the body returns an error it then throws the
  exception built from that `ResultError` and a `WriteFailure`: `PartialWriteException` when the failed write left
  files changed (the step 1 rule), else `WriteRejectedException`. The `WriteFailure` comes from the failed
  `ApplyChangesResult`; for an error with no apply behind it (pre-check, pre-image read, gate rejection) it holds the
  error message as `Summary`, no failed files, and `Diagnostics` for a compile rejection.
  Mark `ValidateAndApplyAsync` `[Obsolete]`.
- Done when: `Build` 0 errors; `LayerReturnShapeRatchetTests` passes.
- Effort: S

### Step 4 - tests for the contract
- Files: `RoslynSentinel.Tests.Common/WriteFailureTests.cs` (new),
  `RoslynSentinel.Tests.Common/ToolErrorDetailEditRefusedTests.cs`, `RoslynSentinel.Tests/ValidateAndApplyServiceTests.cs`
- Depends on: 1, 3
- Effect: tests only.
- Change: the step 4 rows of the test table.
- Done when: `Build` 0 errors; the three fixtures pass.
- Effort: S

### Step 5 - `AdvancedRefactoringService`
- Files: `RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs`
- Depends on: 3
- Effect: text-neutral.
- Change: the private wrapper `ValidateAndApplyAsync` calls `WriteValidatedAsync`; delete the 23
  `if (x.Error is not null) throw WriteRefusal.ToException(x.Error);` statements with `ReplaceSnippet` batches. The
  statement in `IntroduceSymbolTool` that throws from `constResult` (an engine result) stays. Batch rules: at most 20
  edits per call; identical statements need `matchLine` per item (the line of the `if` in the unedited file); copy each
  statement with its indentation (sites nested deeper need their own snippet text).
- Done when: `Build` 0 errors; no `.Error` read on an `ApplyOutcome` left in the file.
- Effort: S

### Step 6 - `RefactoringStructuralService`
- Files: `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`
- Depends on: 3
- Effect: text-neutral.
- Change: as step 5 (wrapper, 17 statements, same batch rules).
- Done when: `Build` 0 errors; no `.Error` read on an `ApplyOutcome` left in the file.
- Effort: S

### Step 7 - extraction, signature, named-argument, find-replace and generation files
- Files: `RoslynSentinel.Services.Basic/Refactoring/RefactoringExtractionDocsService.cs`,
  `RefactoringSignatureService.cs`, `NamedArgumentsService.cs`, `SemanticFindReplaceService.cs` (same folder),
  `RoslynSentinel.Tools.Advanced/GenerationTools.cs`
- Depends on: 3
- Effect: text-neutral.
- Change: switch the three private wrappers and the two direct calls (`NamedArgumentsTool`,
  `SemanticFindReplaceTool`) to `WriteValidatedAsync`; delete the 10 rethrows and `GenerationTools`'
  `throw new ResultErrorException(apply.Error)` with its guard. Same batch rules as step 5.
- Done when: `Build` 0 errors; no `.Error` read on an `ApplyOutcome` left in the five files;
  `ResultErrorExceptionRatchetTests` passes.
- Effort: S

### Step 8 - `CoreRefactoringService`
- Files: `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`
- Depends on: 3
- Effect: behaviour-changing only in that a partial write is no longer masked in `MoveMember`.
- Change: the wrapper and `ChangeNamespaceTool`'s direct call use `WriteValidatedAsync`. `ChangeSignatureTool`,
  `MoveAllTypesToFilesCore`, `ExtractClassWithForwardersTool`, `RetargetForwarderCallersTool`: delete the rethrow.
  `MoveMemberTool`: `catch (WriteRejectedException ex)` holding the whole decision tree that follows the apply today,
  in today's order (collateral and EOL refusals; then pending ledger entries; then skipped call sites; then the raw
  error, remapped only when `callSiteFixups` is non-empty). Where it reads `outcome.Error` use the `ResultError` that
  `ToolErrorDetail.ToResultError(ex, ...)` returns; diagnostics come from `ex.Failure.Diagnostics`. An error returned
  as it is today is rethrown with `throw;`. `PartialWriteException` is not caught there.
  `MoveMemberWithForwardingAsync` catches `SentinelException` and says the move stays applied: add
  `catch (PartialWriteException) { throw; }` ahead of it. `ChangeNamespaceTool` keeps its text prefix on a compile
  rejection with `With`. `ApplyAndRespondAsync` is step 12.
- Done when: `Build` 0 errors.
- Effort: M

### Step 9 - move paths and cref qualification
- Files: `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`, `FileEdits/MoveFileCopyAndObsolete.cs`,
  `Refactoring/QualifyCrefsService.cs`, `Refactoring/QualifyCrefsReport.cs`
- Depends on: 3
- Effect: text-neutral.
- Change:
  - `ApplyMoveAsync` calls `WriteValidatedAsync`.
  - `ApplyWithEdgeGateAsync` keeps every retry condition and fact it has today. Each attempt's failure (the caught
    `IWriteFailure`, or a `WriteRejectedException` built where it returns a failed outcome today: lock busy, gate
    rejection with `Diagnostics`) is held in a local, and the conditions (`ConcurrentEditRefused`; a gate rejection or
    an apply error after the committed solution moved) are evaluated on it as they are on `outcome.Error` today. After
    the last attempt it throws that failure with the `WorkspaceChangedDuringGate` fact added as today.
  - `MoveFileTool` adds today's missing-edge and `WorkspaceChangedDuringGate` gate findings to every failure
    (`With(messagePrefix, addOtherData)`); `MoveFileCopyAndObsolete.RunAsync` adds its prefix the same way.
  - `QualifyCrefsService.QualifyProjectAsync`: an inner `catch` for `IWriteFailure` around the write keeps the
    counters and empties the file list; `QualifyCrefsProjectRun` gains `ResultError? Error`, filled with
    `ToolErrorDetail.ToResultError(ex, ...)`, which the generic catch also uses, and `QualifyCrefsReport.ToOutcome`
    reads it instead of `Apply.Error`.
- Done when: `Build` 0 errors; `MoveFileProjectEdgeTests` passes.
- Effort: M

### Step 10 - category apply and code transform
- Files: `RoslynSentinel.Engines.Basic/TestCategoryApplyEngine.cs`,
  `RoslynSentinel.Tools.Experimental/CodeTransformTools.cs`
- Depends on: 3
- Effect: text-neutral.
- Change: both call `WriteValidatedAsync`. `ApplyProjectAsync` records a caught `IWriteFailure` in the project result
  with `ToolErrorDetail.ToResultError(ex, ...)`, so later projects still run. `ApplyMethodCodeTransform` returns the
  same error result it returns today from a `catch` placed ahead of its generic catches.
- Done when: `Build` 0 errors.
- Effort: S

### Step 11 - the write tools
- Files: `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`
- Depends on: 2, 9
- Effect: behaviour-changing on the wire: a failed write may gain `otherData` notes (D18); label wording also reaches
  the OS-lock and line-ending messages.
- Change: `WriteFileTool`, `DeleteFileTool`, `ApplyDiffTool` (2 applies), `ApplyUnifiedDiffTool` call
  `WriteChangesAsync` with the tool name as `operationLabel`; drop the `TryMap` blocks. The near-miss try and
  `EditImpactGate.RejectionAsync` move into `catch (WriteRejectedException ex) when (ex.Failure.Diagnostics is not null)`.
- Done when: `Build` 0 errors; `WriteFailureToolTests` and `NearMissAutoCorrectTests` pass.
- Effort: M

### Step 12 - file edit service and unused-symbol delete
- Files: `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`
- Depends on: 2, 8
- Effect: behaviour-changing: a duplicate edit reports its files in `noOpFiles`; a failed write may gain `otherData`.
- Change: `UndoChange`, `TryLiftRenameAsync`, `ApplyEditTailAsync`, `CreateFile` use `WriteChangesAsync`,
  `RetryFailedChanges` uses `RetryWriteAsync`, each with its tool name as label. Compile-rejection handling moves into
  `catch (WriteRejectedException ex) when (ex.Failure.Diagnostics is not null)`.
  `TryLiftRenameAsync` gains a tool-name parameter. When its apply is rejected it still returns a `RenameLiftOutcome`
  with the merged changes and verdicts, holding the caught exception where it holds the failed result today, and
  `ApplyEditTailAsync` builds the rejection from it; a null result keeps meaning "rename refused".
  `ReplaceSnippet` and `ReplaceSnippetBatch` set `NoOpFiles` on the duplicate-edit result.
  `ApplyAndRespondAsync` builds its compile-rejection message from the caught exception.
- Done when: `Build` 0 errors; `WriteFailureToolTests`, `UndoChangeConcurrentEditTests` and
  `ReplaceSnippetDuplicateApplyTests` pass.
- Effort: M

### Step 13 - near-miss corrector and augment engine
- Files: `RoslynSentinel.Engines.Basic/NearMissAutoCorrector.cs`, `RoslynSentinel.Engines.Advanced/CodeAugmentEngine.cs`
- Depends on: 2
- Effect: text-neutral.
- Change: `TryAutoCorrectAsync` uses `WriteChangesAsync` and handles `IWriteFailure` as it handles `IsError` today,
  with `// TODO: a refused corrected apply is dropped without a note` and one INBOX line.
  `SortAndDeduplicateUsingsAsync` and `FormatDocumentSafeAsync` use `WriteChangesAsync`; their `catch` returns the same
  failed result they return today (same prefix, code and file-resolution finding).
- Done when: `Build` 0 errors; `NearMissAutoCorrectEngineTests` and `StaleReadCodeAugmentEngineTests` pass unchanged.
- Effort: S

### Step 14 - commenting service
- Files: `RoslynSentinel.Services.Advanced/Refactoring/CommentingService.cs`
- Depends on: 2
- Effect: behaviour-changing (D5, D21): a disk failure is no longer reported as a compile failure; a partial seed write
  is reported as partial.
- Change: both applies in `RunAsync` use `WriteChangesAsync`. Seed: the `catch` returns the same abort result with
  `FailureCode = ex.ErrorCode`; the compile-rejection text is used when `Failure.Diagnostics is not null`, otherwise
  the text of today's `RefusalCode != null` branch. Per file: `reason` is "write refused: ..." when
  `Failure.RefusalCode` is set, "apply validation failed (n diagnostic(s))" when `Failure.Diagnostics` is set, else
  "apply failed"; the loop records the failed sites and continues.
- Done when: `Build` 0 errors.
- Effort: S

### Step 15 - batch engine
- Files: `RoslynSentinel.Engines.Advanced/AsyncBatchEngine.cs`
- Depends on: 2
- Effect: text-neutral.
- Change: the 11 applies (`RunBridgeBatchAsync` 7, `RunUpliftBatchAsync` 1,
  `PropagateCancellationTokenBatchAsync` 2, `FlagBridgeCandidateForReviewAsync` 1) use `WriteChangesAsync`; each
  records what its `IsError` branch records today. A code is printed only when `Failure.RefusalCode` is set, as now.
- Done when: `Build` 0 errors; `AsyncBatchEngineFlagOutcomeTests` passes.
- Effort: M

### Step 16 - `AsyncifyService`, bridge, cancellation-token, flag and extract phases
- Files: `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`
- Depends on: 2
- Effect: behaviour-changing (D5, D21).
- Change: the applies in `ClearAsyncMigrationCandidateFlagsTool`, `BridgeAsyncMethodsCore`,
  `AddCancellationTokenCore`, `FlagMigrationCandidatesCore`, `RunHandlerExtractPhaseAsync`, `RunFlagPhaseAsync` use
  `WriteChangesAsync` under the caller rule. `ClearAsyncMigrationCandidateFlagsTool` rethrows with its own prefix
  (`With`); `BridgeAsyncMethodsCore` keeps its three branches. `DescribeRefusedApply` takes `IWriteFailure` and treats
  `Failure.Diagnostics is null` as it treats `RefusalCode != null || ValidationResult == null` today; keep the old
  overload for step 17. The partial-write text applies to `AddCancellationTokenCore`, `FlagMigrationCandidatesCore` and
  `RunFlagPhaseAsync`.
- Done when: `Build` 0 errors.
- Effort: M

### Step 17 - `AsyncifyService`, handler phases
- Files: `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`
- Depends on: 16
- Effect: behaviour-changing (D5).
- Change: the applies in `RunHandlerToAsyncBridgePhaseAsync`, `RunHandlerConvertPhaseAsync` (6),
  `HandlerToAsyncCore`, `HandlerExtractCore` use `WriteChangesAsync` under the caller rule. Each of the five cleanup
  applies gets its own `try`, so a refused flag removal still sets its note and the `NeedsManualReview` write still
  runs; `CleanupFailureNote` takes the failure instead of an `ApplyChangesResult`. Where a failed apply is thrown today
  into a generic catch that writes the message into source and cleans up, the write exception goes to that same catch,
  which uses `Failure.Summary` and keeps the `Failure.Diagnostics is null` test. Remove the old `DescribeRefusedApply`
  overload.
- Done when: `Build` 0 errors; `AsyncifyToolsTests` and `StaleReadAsyncifyTests` pass.
- Effort: M

### Step 18 - per-item behaviour tests
- Files: `RoslynSentinel.Tests.Engines.Advanced/StaleReadCommentingTests.cs`,
  `RoslynSentinel.Tests.Asyncify/AsyncBatchEngineFlagOutcomeTests.cs`,
  `RoslynSentinel.Tests.Asyncify/SentinelAsyncifyToolsTests.cs`, `RoslynSentinel.Tests/ReplaceSnippetDuplicateApplyTests.cs`
- Depends on: 12, 14, 15, 17
- Effect: tests only.
- Change: the step 18 rows of the test table.
- Done when: the four fixtures pass.
- Effort: M

### Step 19 - move the guard fixtures to the throwing members
- Files: in `RoslynSentinel.Tests.Common`: `WriteChokepointGuardOrderTests.cs` (9), `StaleReadGuardTests.cs` (8),
  `StaleReadLedgerRefreshTests.cs` (4), `FoldPendingGuardTests.cs` (5 or 6), `CrossProcessWriteLockChokepointTests.cs`
  (3), `EditAttributionConflictRefusalTests.cs` (3), `EditAttributionRevalidationTests.cs` (2)
- Depends on: 2, 3
- Effect: tests only.
- Change: each test that asserts a failed write calls `WriteChangesAsync` (or `RetryWriteAsync`,
  `WriteValidatedAsync`) and asserts the exception type, `ErrorCode` and `Failure` members. Success-path calls stay.
  In `WriteChokepointGuardOrderTests`, a `ValidationResult` null or not-null assert on a refusal (it tells the two
  `ConcurrentEditRefused` guards apart) becomes the same assert on `Failure.RefusalReport`.
  The counts are estimates; every failure-asserting test in these files moves.
- Done when: the seven fixtures pass.
- Effort: M

### Step 20 - move the other `Tests.Common` failure tests
- Files: in `RoslynSentinel.Tests.Common`: `ApplyPostImagesTests.cs` (4), `EditEffectChokepointTests.cs` (3),
  `EditAttributionRecordingTests.cs` (2), `EolChokepointConversionTests.cs` (2), `ApplyDeleteValidationTests.cs` (1)
- Depends on: 2
- Effect: tests only.
- Change: as step 19. `ApplyPostImagesTests` also asserts the images in `PartialWriteException.Failure` (D12).
- Done when: the five fixtures pass.
- Effort: S

### Step 21 - move the `Tests` and `Battery.Basic` failure tests
- Files: `RoslynSentinel.Tests/WorkspaceStaleRefusalTests.cs` (3), `WorkspaceDebounceReloadTests.cs` (2),
  `WorkspaceBuildConfigAndFoldTests.cs` (1), `NearMissAutoCorrectEngineTests.cs` (helper `RejectedAsync`);
  `RoslynSentinel.Tests.Battery.Basic/ScopedLedgerOperatingModeTests.cs` (1),
  `ScopedOperationLedgerRefusalTests.cs` (2), `ScopedOperationLedgerBlockingTests.cs` (1),
  `PreviewInstanceMoveCallSitesTests.cs` (1)
- Depends on: 2, 13
- Effect: tests only.
- Change: as step 19.
- Done when: the eight fixtures pass.
- Effort: S

### Step 22 - move the `ApplyOutcome.Error` assertions
- Files: `RoslynSentinel.Tests/ValidateAndApplyServiceTests.cs` (2), `RoslynSentinel.Tests/EditImpactGateWiringTests.cs`
  (helper `RejectRenameThroughHelperAsync`);
  `RoslynSentinel.Tests.Battery.Basic/MoveMemberCollateralTripwireGuardFiresTests.cs` (helper
  `AssertGuardFiresOnNormalizedSourceAsync`);
  `RoslynSentinel.Tests.Engines.Basic/EditAttributionFindingsSurfaceTests.cs` (2),
  `WriteChokepointGuardrailTests.cs` (2); `RoslynSentinel.Tests.Services.Basic/ValidateAndApplyGuardTests.cs` (1),
  `MoveFileCopyAndObsoleteTests.cs` (1), `SemanticFindReplaceToolTests.cs` (1)
- Depends on: 3, 4
- Effect: tests only.
- Change: call `WriteValidatedAsync` and assert the thrown exception; `Error.Facts`, `Error.OtherData` and
  `Error.StructuredDetail` assertions read the exception. `MoveMemberCollateralTripwireGuardFiresTests`, where it
  asserts the code is not `CollateralChangeRefused`: the call succeeds, or throws with another `ErrorCode`.
  `EditAttributionFindingsSurfaceTests`, where it wraps `outcome.Error` in an envelope: use
  `ToolErrorDetail.ToResultError(ex, ...)`.
- Done when: the eight fixtures pass.
- Effort: S

### Step 23 - the service throws; `ApplyOutcome` is success-only
- Files: `RoslynSentinel.Engines.Core/EditApplication/ValidateAndApplyService.cs`, `ApplyOutcome.cs`,
  `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`,
  `RoslynSentinel.Tests.Common/AppliedChangeSummaryFromTests.cs` (positional `new ApplyOutcome(` calls), every caller of
  `WriteValidatedAsync`, and every test the build reports for a removed member
- Depends on: 4-10, 19, 22
- Effect: text-neutral.
- Change: drop the `throwOnFailure` flag; `ValidateAndApplyAsync` always throws. It writes through `WriteChangesAsync`
  under the caller rule, builds the same error it builds today (`Failure` supplies what it read from the result; no
  attribution findings for `ConcurrentEditRefused`) and throws it, keeping `PartialWriteException` for a partial write.
  Retarget every `.WriteValidatedAsync(` call (production and tests) to `ValidateAndApplyAsync(`, delete
  `WriteValidatedAsync` and the `[Obsolete]`. Remove `Error` and `Validation` from `ApplyOutcome`, the success-side
  `Error` assertions, and the `ApplyOutcome.Error` allowlist line. `ApplyOutcome` then implements `IOperationSuccess`
  (in place of `IHasFacts` if it has it), and the return-shape baselines are rewritten: this clears the last
  `named-no-root` line of `Engines.Core` ([plan_result_root_on_named_dtos](plan_result_root_on_named_dtos.md), Decision).
- Done when: `Build` 0 errors; no `WriteValidatedAsync` left (`Search` text, tests included);
  `OperationResultCodeSweepTests`, `ValidateAndApplyServiceTests` and `AppliedChangeSummaryFromTests` pass.
- Effort: M

### Step 24 - the chokepoint and the fake throw
- Files: `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs`, `PersistentWorkspaceManager.cs`, the file that
  declares `AppendFindingTo` (edge-gate lease wait), `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`,
  `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`
- Depends on: 11-18, 20, 21, 23
- Effect: text-neutral; `ApplyProposedChangesAsync` now throws as `WriteChangesAsync` does.
- Change: first confirm no production caller of the old members handles a returned failure (`Search` mode callers).
  - **Do not make any guard, or anything a guard calls inside its `try`, throw a write exception** (D19): the catch
    blocks in `RefuseIfConcurrentEdit` and `RefuseIfForeignWriteBreaksBuildAsync` log and let the write proceed.
  - `Refuse` returns a `WriteFailure` (same parameters; its `validationResult` goes to `Diagnostics` for a compile
    rejection, else to `RefusalReport`) and `WriteRefusedException` carries it. The guard catch filters do not change.
  - `ApplyCoreAsync`: `catch (WriteRefusedException refused)` throws
    `WriteFailureExceptions.Create(refused.Failure, label, ledger)` with the chokepoint's attribution ledger.
  - `BuildResult`: when a write or delete failed, build the `WriteFailure` and throw the same way; else return.
  - `ApplyAsync`: a lease-wait finding is added to a thrown failure too (`With(addOtherData:)`).
  - The label for the message is the apply's operation label. The retry passes its new `operationLabel` as a separate
    argument for the message only, not into the `WriteRequest`. Its not-found path throws the same way.
  - `ApplyProposedChangesAsync` and `RetryFailedChangesAsync` (which gains `string? operationLabel = null` last) hold
    the real bodies and lose `[Obsolete]`; `WriteChangesAsync` and `RetryWriteAsync` become plain forwarders to them,
    passing `staleReadPolicy:` by name. Update the API snapshot.
  - The fake's three failure sites throw through `WriteFailureExceptions.Create`.
- Done when: `Build` 0 errors; the `Tests.Common`, `Tests`, `Tests.Services.Basic` and `Tests.Battery.Basic` projects
  and the regression-net fixtures of the Execution rules pass, run one at a time.
- Effort: M

### Step 25 - return to today's names
- Files: every file that `Search` text `\.(WriteChangesAsync|RetryWriteAsync)\(` lists (tests included), then
  `IWorkspaceMutator.cs`, `PersistentWorkspaceManager.cs`, `FakeWorkspaceManager.cs`,
  `PersistentWorkspaceManagerApiSnapshotTests.cs`, `StaleReadPolicyRatchetTests.cs`
- Depends on: 24
- Effect: text-neutral.
- Change: one operation, per file a `ReplaceSnippet` batch: `.WriteChangesAsync(` to `.ApplyProposedChangesAsync(`
  and `.RetryWriteAsync(` to `.RetryFailedChangesAsync(` (both names exist with the same parameters, so every file
  compiles on its own). Then delete the two forwarders from the interface and both implementers, remove them from the
  API snapshot, and drop `WriteChangesAsync` from the ratchet.
- Done when: `Build` 0 errors; no `WriteChangesAsync` or `RetryWriteAsync` left (`Search` text, tests included);
  `PersistentWorkspaceManagerApiSnapshotTests` and `StaleReadPolicyRatchetTests` pass.
- Effort: S

### Step 26 - drop success-side failure asserts
- Files: test files that `Search` text `\.(FailedFiles|RefusalCode|RolledBackFiles|RollbackFailedFiles|IsCompileRejection)\b`
  (`includeTests: true`) lists on an `ApplyChangesResult` (94 test hits at review time, many gone after steps 19-21)
- Depends on: 24
- Effect: tests only.
- Change: every remaining read is on a successful result (failures throw). Delete the assert; a test left with no
  assert asserts what the write did (`SucceededFiles` or the file content). Reads on other types stay.
  Type-level failure tests of `ApplyChangesResult` (`WriteRefusalTests`, `ResultStatusTests`) are step 27.
- Done when: `Build` 0 errors; the touched fixtures pass.
- Effort: M

### Step 27 - `ApplyChangesResult` means success
- Files: `RoslynSentinel.Common/EditApplication/ApplyChangesResult.cs`, `WriteRefusal.cs`, `WriteFailureExceptions.cs`;
  every `new ApplyChangesResult(` site (the chokepoint, the fake, `WorkspaceFileEditService`, `FactCarrierTests`,
  `GitStatusRenameHintMultiPairTests`, `OperationBlobWriterTests`, `WriteRefusalHintWireTests`); tests
  `WriteRefusalTests`, `ResultStatusTests`, `FoldPendingGuardTests`, `CrossProcessWriteLockTests`,
  `WholeFileApplyResultShapeTests`, `PayloadWorkspaceVersionTests`, `OperationResultCodeSweepTests`; golden
  `A.ReplaceSnippet.success.txt`; `scripts/build.ps1`
- Depends on: 25, 26
- Effect: behaviour-changing on the wire: successful write results lose `failedFiles`, `rolledBackFiles` and
  `refusalCode`.
- Change:
  - Remove `FailedFiles`, `RefusalCode`, `RolledBackFiles`, `RollbackFailedFiles`, `IsCompileRejection`, `Code` and
    `Message`, and the `IsError` constructor parameter. Keep `ValidationResult` (D20).
  - Add `[Obsolete("A returned write result means success")]`, `[JsonIgnore]`, `public bool IsError => false;`;
    `Status => ResultStatus.Success`. Existing `IsError` reads stay and warn.
  - Remove `WriteRefusal.TryMap`, `WriteRefusal.ThrowIfFailed` and `WriteFailureExceptions.ThrowIfFailed`; keep
    `ToException`. Type-level failure tests call `WriteFailureExceptions.Create` or are deleted where the type can no
    longer express the case.
  - Add `ApplyChangesResult` to `SuccessOnlyTypes` in `OperationResultCodeSweepTests` (or meet whatever that test
    requires by then).
  - `scripts/build.ps1`: CS0618 lines are counted and printed, not treated as new warnings (skip if
    `plan_operation_success_contract` already did this).
  - Check `SweepConstructionSitesScenario` (`Tests.ModelEval`) for a reference to the removed `FailedFiles`
    parameter; update it if so. Run no eval.
- Done when: `Build` 0 errors; the listed test fixtures and `WireGoldenTests` pass; no `NotImplementedException` added
  by this plan is left.
- Effort: M

## Test table (phase 6)

No baseline run or eval: nothing is judged against a number (test baseline is 0 failures). No tool description or
parameter changes. Wire: failed writes keep code and text; they may gain `otherData`; success results lose the empty
error keys (step 27); some Asyncify and Commenting reason texts change for disk and partial failures.

| Test (class, project) | Behaviour | Fixture | Pass criterion | Step |
| --- | --- | --- | --- | --- |
| `WriteFailureTests` (new, Tests.Common) refused, compile rejected, disk failure, partial, success | D16 shapes; disk failure has no `Diagnostics` (D5) | hand-built records | type, `ErrorCode`, `Failure` members | 4 |
| `WriteFailureTests` `With` | type and `Failure` kept, prefix and findings added | hand-built records | type, message prefix, `OtherData` | 4 |
| `ToolErrorDetailEditRefusedTests` partial write | findings and file states survive translation | none | `OtherData`, `StructuredDetail` entries | 4 |
| `ValidateAndApplyServiceTests` rejection, write failure | Q8, D13 | the fake's own failed results (compile rejection; open-ledger or `StaleRead` refusal), never `ApplyException`, which bypasses the mapping; `OtherData` needs a service built with an attribution ledger | type, code, `Diagnostics`, `OtherData` | 4 |
| `ReplaceSnippetDuplicateApplyTests` duplicate edit, single and batch | D6 | existing | `NoOpFiles` set | 18 |
| `StaleReadCommentingTests` disk failure mid-run | D11: earlier sites stay recorded | real, read-only file | failed-site rows and counts | 18 |
| `AsyncBatchEngineFlagOutcomeTests` write failure | D11: a write-failure skip, not a precondition skip | real, read-only file | outcome enum and write-failure reason | 18 |
| `AsyncifyToolsTests` write failure | D5 and D11: not "compile", no success claim | real, read-only file | item status and code | 18 |
| `ApplyPostImagesTests` partial | partial write carries images (D12) | real manager, read-only file | exception type, images, per-file state | 20 |
| `NearMissAutoCorrectEngineTests` (existing) | recovery still runs on a compile rejection | existing | unchanged asserts | 13, 21 |
| `StaleReadCodeAugmentEngineTests` (existing) | augment methods return the same failure | existing | unchanged asserts | 13 |

A partial write not being masked in `MoveMember` has no test (D22). Real-manager tests are needed where noted because
only a disk write can fail there.

## Out of scope

See the non-goals in "Original intent".

## Risks and open decisions

Open:

- None.

Facts behind Q8 (investigation 2026-12-23): `ApplyOutcome` holds a `ResultError`, never the write result. The service
writes with `rollbackOnPartialFailure: true`, so a partial write reaches it only when the rollback fails. 62 production
outcome-handling sites, all handle `Error`: 54 rethrow it unchanged; 8 wrap, rewrite or mask it.

Test inventory (2026-12-24, agent report, partly from call-site previews): 57 direct failed apply or retry methods
(`Tests.Common` 45, of which 33 or 34 guard fixtures; `Tests` 7; `Battery.Basic` 5). One golden pins a success-shape
error key: `A.ReplaceSnippet.success.txt` (`failedFiles`; its `isError` belongs to the envelope), updated by step 27.
The fake's `RetryFailedChangesAsync` throws `NotImplementedException`.

Facts behind Q3: partial writes come from the multi-file `rollbackOnPartialFailure: false` calls (Asyncify, Commenting,
retry) or a failed rollback. A rollback clears `SucceededFiles`, `PostImages` and `CreatedFiles` even when a restore
failed (INBOX line).

Implementer defaults and edges:

- D17. `[Obsolete]` on the old members lasts until step 23 or 24; the old names are the ones that survive, so success-path
  callers never move.
- D5. The compile-rejection proxy sites are fixed in this plan (it is what the goal is for).
- D6. The duplicate-edit no-ops report the no-op outcome.
- E7. `NearMissAutoCorrector` dropping a refused corrected apply: low likelihood, left as is with a `// TODO:`.

Overlap (re-ground the named steps if the other lands first):

- [plan_operation_success_contract](plan_operation_success_contract.md) (done 2026-12-24; steps 1 and 4:
  e3fe0f663): `IOperationSuccess` replaces `IOperationResult`; it counts implementers in
  `OperationResultCodeSweepTests`, edits `ExceptionFamilyShapeTests` and `scripts/build.ps1` (steps 1, 23, 27).
  `ApplyChangesResult` moving to the new interface is not part of this plan.
- [plan_tests_assert_dtos_testcall_retires](../plan_tests_assert_dtos_testcall_retires.md) (DRAFT): rewrites `IsError`
  and `ErrorData` asserts by script (steps 19-22, 26).
- [plan_result_root_on_named_dtos](plan_result_root_on_named_dtos.md) (done 2026-12-24): its steps 8 and 9 made the
  namespace planner and caller rewrite throw, touching `CoreRefactoringService.cs`, `WholeFileWriteService.cs` and
  `OperationResultCodeSweepTests.cs` (steps 8, 23). Those are not write failures; `IWriteFailure` catches skip them.
- PWM drift/status extraction run: touches `PersistentWorkspaceManager.cs`, `FakeWorkspaceManager.cs` and the API
  snapshot test (steps 2, 24, 25); its step 3 landed at e682e9f84.
- [plan_pwm_test_double_real_hub](../plan_pwm_test_double_real_hub.md) (DRAFT): its Q1 is how the fake handles writes.
- [plan_per_operation_engine_result_types](../plan_per_operation_engine_result_types.md) (DRAFT): shares
  `RefactoringToolHelpers.cs` and three `Refactoring*Service.cs` files; its Q5 touches the status contract.
- [plan_otherdata_payload_pruning](../plan_otherdata_payload_pruning.md) (DRAFT): `ApplyChangesResult.OtherData`.
- [plan_result_return_shape_ratchets](plan_result_return_shape_ratchets.md) (landed, 92de8328d): a step that
  adds, renames or retypes a public `*Engine`/`*Service` method updates `docs/known-engine-return-shapes.txt` or
  `docs/known-service-return-shapes.txt`.
- Roadmap 6c (done 2026-12-24) keeps `ApplyChangesResult`, `WriteRefusal` and `IWorkspaceMutator` in `Common` and moved
  `ApplyOutcome` and `ValidateAndApplyService` to `Engines.Core`. Its ratchet lists every file left in the hub folders of
  `Common`: step 1 adds a line for `WriteFailureExceptions.cs` to `docs/known-common-hub-stayers.txt` (held by `WriteRefusal`).
- [design_result_taxonomy](../../design/design_result_taxonomy.md): rule 1 (a failure throws) agrees with Q1 and Q3.
