# Plan: Result envelope steps 0 and 1 - wire goldens, and failures no longer reported as success (roadmap Phase 4.1e)

**Status:** IMPLEMENTED 2026-12-06. bfadd7d6, d5f46577, 5435236d, f7beca16, 59b2fb36, efba339d, 8ef63737, 45fe9156, 7e4718ca, 9ab6243f; full suite of 9ab6243f: 13255 passed, 0 failed, 178 skipped.

## Problem

Steps 0 and 1 of section 5 (D60) of
[proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md);
background in [finding_result_pipeline_accreted_wire_concerns.md](../../findings/closed/finding_result_pipeline_accreted_wire_concerns.md).

- Step 0: the later steps change what reaches the wire one key or one path at a time. Nothing pins today's complete
  responses through the real call filters and the real marshaller, so an unintended wire change would go unseen.
- Step 1: four paths return `isError:false` although the operation failed. `ApplyDiff`, `ApplyUnifiedDiff` and the shared
  `ReplaceSnippet`/`ReplaceRange` apply tail fall through to success when the write was refused, `WriteRefusal.TryMap`
  does not map it and there is no `ValidationResult` (`WholeFileWriteService.cs:1385, 1528`,
  `WorkspaceFileEditService.cs:1623`); `generate_to_string_safe` returns a failed `MsAugmentResult` as `SuccessData`
  (`CodeTransformTools.cs:1375`).

Goal: committed goldens that fail on any unlisted wire change, and the four paths return `isError:true` with a specific
code. "It worked": build green, 0 failing tests, the goldens recorded before step 1 change only where the plan lists it.

Non-goals (step numbers of the proposal): central `workspaceVersion` (step 2), the tool-method wrapper (step 3), the plain-text
refusals (step 4), the other `isError` rules (step 5), any change to filters, marshaller or serializer options, timing measurement (the Q10 probe
of the superseded draft belongs to step 8).

## Decision

Log (dated entries; one per settled question):

- 2026-12-06, Q-scope (owner): steps 0 and 1 in one plan; goal, non-goals and "it worked" as stated in "Problem".
- 2026-12-06, Q1 (owner, B "shared mapper"): `WriteRefusal.TryMap` maps every failed write except a compile rejection
  (`RefusalCode is null` with `ValidationResult.IsError` true). Its 9 call sites are fixed without an edit; CreateFile and
  UndoChange get a call to it. Wider than row 1 of D60: WriteFile, CreateFile, DeleteFile and DeleteUnusedSymbol return the specific
  code instead of `Exception`, and the false "introduces new compiler errors" heading goes. Why: one definition of "what
  kind of write failure is this" instead of the same check at each tool.
- 2026-12-06, Q2 (owner, A): new constant `ToolErrorCode.WriteFailed` for a file that could not be written or deleted.
- 2026-12-06, Q3 (owner, A): that error names the file and the operating system's reason (the exception's message text, no
  type and no stack trace). Owner-approved exception to the CLAUDE.md rule on raw exceptions in errors.
- 2026-12-06, Q4 (owner, A): an error means nothing was written. The shared ReplaceSnippet tail and the multi-file mode of
  ApplyDiff pass the existing `rollbackOnPartialFailure: true`; if the rollback itself fails, the error names the files
  left changed.
- 2026-12-06, consequences of Q1-Q4 from a source read (no owner decision; checked against the source, not yet run):
  - The rule lives once, as a `[JsonIgnore]` property on `ApplyChangesResult` (name default `IsCompileRejection`: `IsError`, no
    `RefusalCode`, `ValidationResult.IsError`). `TryMap` and `ApplyChangesResult.Code` (`:57`) both use it, so `Code` gives
    `WriteFailed` for a failed disk write even when a passing report is attached.
  - UndoChange already has an "error, nothing was reverted" branch after its compile-rejection check
    (`WorkspaceFileEditService.cs:496, 526`). It uses the new property in that check instead of calling `TryMap`, which keeps
    its own wording.
  - Q4 covers two more multi-file writes: the rename lift (`WorkspaceFileEditService.cs:1399`) and the near-miss corrector
    (`NearMissAutoCorrector.cs:74`). The corrector returns null when its write fails, so a partial write there is followed by the
    original "change not applied" error.
  - A failed rollback is only logged and `succeeded` is cleared (`PersistentWorkspaceManager.cs:2452-2486`), so no caller can
    name the files left changed. `ApplyChangesResult` needs one more `[JsonIgnore]` list for them, filled in that catch block.
- 2026-12-06, Q5 (probe, scratch worktree of HEAD, `EnvelopeProbeQ5RealToolGoldenTests`, saved with its outputs under
  `<scratch>\plan_design_envelope_goldens\`): real tools and refusal bodies can be captured repeatably. 39 calls per suite
  through the 16-filter pipeline and the real marshaller, 2 processes with 4 suites each: every case is identical after
  normalizing. With echo off most cases are identical without it. Real tools on `FakeWorkspaceManager` with an in-memory
  solution: ReadFile, GetFileOutline, GetMethodSource, Search (text, symbol, method), LocateSymbol, ListAll,
  SuggestTypePlacement, ReplaceSnippet, GetLargeResult. Also captured: argument validation, both breaker refusals,
  configuration halt, stale and halt stamps, a thrown exception, offloaded, capped and paged results.
  - Normalize: solution directory, path separator, `resultId` and file guid, offload timestamp, `changeId` (JSON key and
    message text), `toolCallId` (echo on). Regexes are in the probe file.
  - Pin: `Program.isFreshStartup` false, `ROSLYNSENTINEL_RESULT_MARSHALLER=on`, `StartupSettings.LastReport` (set and reset);
    assert `ErrorPolicyOptions.Mode` Off, `WirePathOptions.Enabled` true, `NearMissRecorder.IsActive` false.
  - Size: about 115 lines of harness plus 55 of cases; about 9 s for the first suite in a process, 2 s after that.
  - Not shown by any captured case: `hints`. Not run: error policy, loop latch, near-miss filter, Tasks path.
  - ReplaceSnippet blocked by the scoped operation ledger returned `isError:false` in the envelope and the protocol result,
    with `isError:true` and `refusalCode` only inside `replacementResult`. This is the defect of step 1, measured.
- 2026-12-06, Q6 (owner, B): about 40 goldens: refusals, stamps and test-only tools (one of them sets `hints`) plus the 9 real
  tools of the Q5 probe. Echo off, except for about three cases.
- 2026-12-06, Q12 (owner): goldens keep the real message text, and the text may change: whoever rewords a covered message
  regenerates the files, and the diff shows the new wording. Owner-approved exception to checklist item 11 (no text asserts). Why:
  storing responses as they are is the simplest harness.
- 2026-12-06, wording principle (owner; amends D61 of the proposal): existing wording does not have to be reproduced exactly when
  that complicates the design; a clean design comes first. In this plan `TryMap` uses one message form for all codes and does not
  copy the wording of each caller. Recorded in the proposal as D63.
- 2026-12-06, codes first (owner; D64 of the proposal): a text check this plan breaks becomes a check on the code or field. The
  ratchet test that counts text checks is built separately, ahead of step 3 of the proposal (owner, 2026-12-06), not here.
- 2026-12-06, Q13 (owner, A): RetryFailedChanges reports a failed retry as an error. Context (owner): the tool dates from the time when
  edits were held in memory and applied by hand; since the server writes directly to disk it is not used, but it may be again if
  the server offers in-memory edits or edits that span several calls. So it is fixed and kept, not extended and not removed.
- 2026-12-06, Q14 (owner, A): when an edit is rolled back, its failed files leave the retry cache; the caller repeats the edit.
- 2026-12-06, design review (checklist items 1-7): pass, with the two approved exceptions (Q3, Q12).
  1 named types: one record and one enum for the files of a failed write (round 1 corrections below); two members on `ApplyChangesResult`, one constant. 2 one definition: the compile-rejection rule is
  `ApplyChangesResult.IsCompileRejection`; the code is a constant. 3 reuse: `TryMap`, its ten-file list helper pattern and
  `rollbackOnPartialFailure` exist; no new helper. 4 placement: the edits in `Common` extend types that already live there
  (`WriteRefusal`, `ApplyChangesResult`, `ToolErrorCode`); the three classes over 1500 lines only get small edits inside existing members, and
  two of them lose code. 5 next change: a new refusal code needs no tool edit, because `TryMap` maps unknown codes. 6 structured:
  the code is typed, and so are the files, their state and the reason (`WriteFailureFile`); the message repeats them for the reader. 7 simplest version: option A of Q1 (three local
  checks); not chosen because it keeps the false compiler-error message and the copied check.
- 2026-12-06, readiness round 1 corrections (no owner decision):
  - "Step n" means a step of this plan; "proposal step n" means section 5 of the proposal.
  - The update switch is declared in `TestHarnessSettings` like the other `ROSLYNSENTINEL_UPDATE_*` names (`EnvVarDeclarationGuardTests`).
  - UndoChange does call `TryMap`, directly after the apply, as Q1 says; its own "Nothing was reverted" branch goes (wording principle).
    This replaces the "keeps its own wording" consequence above.
  - The facts of a failed write are typed (checklist item 6, D64): `ResultError.StructuredDetail` always holds one `WriteFailureFile` per file.
    NEW-DTO: WriteFailureFile (Item, Common). Evaluated: `BatchEditFailure` - keyed by batch index, no file state; `DiffHunkFailure` - hunk-shaped;
    `ChangedFile` - carries file text. Wire impact: entries in `structuredDetail` of a `WriteFailed` error. Its text member is named `Detail` because
    `WirePathRewriter.MessageKeys` makes paths inside `detail` relative, and an operating system message can contain the full path.
  - No-op files are in `SucceededFiles` and in the rollback loop (`PersistentWorkspaceManager.cs:2339-2347, 2454`); they are never reported as written or as
    left changed.
  - Q14 also holds when the rollback itself fails for a file: the retry cache is cleared, because a retry would not complete the edit either; the error
    names the files left changed.
  - RetryFailedChanges writes without the compile gate, so it cannot return a compile rejection.
  - A write refused after another agent's write (`PersistentWorkspaceManager.cs:2743`) loses the full diagnostic list and the near-miss correction; its summary names the
    writer and the first error. Intended: the cause is the other write.
- 2026-12-06, Readiness (plan-design): independent review clean at b1d71f0f (round 3 verdict "ready"; working tree with this plan on top of that
  commit). Nothing was built or run in the review.

## Current design

- Built: every failed write that is not a compile rejection becomes an error with its own code through `WriteRefusal.TryMap`
  (Q1), `WriteFailed` with file and reason (Q2, Q3), rollback of a partial multi-file write (Q4);
  `generate_to_string_safe` failures become errors (Q11); about 40 goldens of complete responses, real tools included (Q6).
- Left out: other `isError` rules (step 5 of D60).
- Exceptions: the operating system's reason in `WriteFailed` (Q3); message text in the goldens (Q12, checklist item 11).
- Still open: none.

## Execution rules

Run mode: Batched - 11 steps over four production projects (Common, Services.Basic, Engines.Basic, Tools.Experimental) and their tests. Batches: A = Steps 1-2, B = Steps 3-9, C = Steps 10-11.

- Every step ends with `Build` (0 errors) and the named tests green; no test fails after any commit. For a pair, the dispatcher builds and tests once.
- Steps 5 and 6 are two briefs, each within D1, and one commit: the dispatcher commits after both are done and the tests of Step 6 pass. After Step 5 alone a rolled-back batch is still reported as success, and after Step 6 alone a half-written one
  would lose its `changeId`.
- Pairs: 4 with 9, 7 with 8.
- Goldens are recorded by Steps 1-2 before any production change. After that a golden changes only in a step that lists it.
- D64: a text check that a step breaks becomes a check on the code or field.
- Overlap: no other plan holds these files (2026-12-06). Re-check with `Git status` and `ListAgents` before Step 3, because the three large
  services are popular targets.

| Step | Files | Edits | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 2 new test files, 1, 1 generated doc, 3 goldens | new + 1 | Tests.Server, Tests.Harness | - | test-writer |
| 2 | the 2 test files, about 39 goldens | 2 | Tests.Server | - | test-writer |
| 3 | 3 | 5 | Common, Tests.Basic | D1 | implementer |
| 4 | 2 | 6 | Common, Tests.Basic | D1 | implementer |
| 5 | 3 | 4 | Services.Basic, Engines.Basic | D1 | implementer |
| 6 | 3, 1 golden | 8 | Common, Tests.Basic | D1 | implementer |
| 7 | 2 | 6 | Services.Basic | D1 | implementer |
| 8 | 1 | 6 | Services.Basic | D1 | implementer |
| 9 | 3 | 6 | Tools.Experimental, Engines.Basic, Tests.Server | D1 | implementer |
| 10 | 1 new test file, 5 | new + 6 | Tests.Tools.Basic, Tests.Basic, Tests | - | test-writer |
| 11 | docs | - | - | - | main session |

## Tests

| Test (class.method) | Behaviour | Fixture | Asserts, pass criterion |
| --- | --- | --- | --- |
| `WireGoldenTests.Responses_MatchTheGoldens` (new, Tests.Server) | Q6: complete responses | paired pipes, real filters and marshaller, `FakeWorkspaceManager` | normalized text equals the file, per case (Q12 exception) |
| `WireGoldenTests.EveryGoldenFile_HasACase` (new) | no orphan golden | none | file names equal case names |
| `ResultStatusTests.ApplyChangesResult_ErrorWithoutRefusalOrValidation_CodeIsWriteFailed` (renamed) | Q2 | none | `Code == ToolErrorCode.WriteFailed` |
| `ResultStatusTests.ApplyChangesResult_FailedWriteWithPassingReport_IsNotACompileRejection` (new) | Q1 rule | none | `IsCompileRejection` false, `Code == WriteFailed` |
| `ApplyPostImagesTests.RolledBackBatch_IsNotRetried` (new) | Q14 | real manager, temp directory, read-only second file (existing seam) | the read-only flag is cleared first, then `RetryFailedChangesAsync` leaves both files with their old text |
| `ApplyPostImagesTests.RollbackFails_NamesTheFileLeftChanged` (new) | Q4 | same, plus a lock (Step 4) | `RollbackFailedFiles` holds exactly the first file |
| `WriteRefusalTests.OtherRefusalCode_KeepsItsCode` (was `UnmappedRefusalCode_ReturnsFalseAndNullError`) | Q1 | none | true, `ErrorCode == EolChangeRefused` |
| `WriteRefusalTests.FailedWrite_IsWriteFailedWithTypedFiles` (was `ErrorWithoutRefusalCode_ReturnsFalseAndNullError`) | Q2 | none | true, code; one `WriteFailureFile` with path, `NotWritten` and the reason |
| `WriteRefusalTests.FailedWrite_FilesLeftChanged_AreTyped` (new, cases: rollback failed, written without rollback, no-op file) | Q4 | none | states `NotRestored` and `Written`; the no-op file is absent |
| `WriteRefusalTests.FailedWrite_MessageNamesFileAndReason` (new, `[Category("MessageTextSubject")]`: a message builder is under test) | Q3 | none | the message contains the file name and the reason given to the result |
| `WriteRefusalTests.CompileRejection_ReturnsFalse` (new) | Q1 | none | false |
| `MsToolAugmentGenerateToStringMissTests`, the two type-miss cases | Q11 | existing fake fixture | `IsError` true, `ErrorCode == NotFound`, `SuccessData` null |
| `NearMissAutoCorrectEngineTests` and `ReplaceSnippetRenameLiftTests` (project `RoslynSentinel.Tests`), one assert each in an existing success case | Q4 at the corrector and the rename lift | existing in-memory workspace | the fake's `LastRollbackOnPartialFailure` is true |
| `UndoChangeTests.UndoChange_FileCannotBeWritten_IsWriteFailedAsync` (new) | Q1 for UndoChange | existing `TestSolutionFixture` (the undo blob needs a solution root) | `WriteFailed`; the file keeps its text |
| `WriteFailureToolTests` (new, Tests.Tools.Basic), list in Step 10 | Q1-Q4, Q13 at tool level | real manager on a temp directory: the fake cannot fail a disk write | code, `IsError`, file content on disk |

No new test starts another process, except that `TestSolutionFixture` loads a small solution from disk as its neighbours do.

## Steps

### Step 1 - Golden harness
- Files: `RoslynSentinel.Tests.Server/WireGoldens/WireGoldenRig.cs` (new), `RoslynSentinel.Tests.Server/WireGoldens/WireGoldenTests.cs` (new),
  `RoslynSentinel.Tests.Harness/TestHarnessSettings.cs`, `docs/generated/configuration.md` (regenerated),
  `RoslynSentinel.Tests.Server/Resources/Golden/wire/*.txt` (3 new)
- Depends on: none
- Effect: tests and one generated doc
- Change: port the probe
  `C:\Users\Administrator\source\repos\RoslynSentinel-ScratchDir\plan_design_envelope_goldens\probe_EnvelopeProbeQ5RealToolGoldenTests.cs` (read it first).
  `WireGoldenRig`: `StartAsync`, `CallAsync`, dispose and the normalizer. `WireGoldenTests`: the fixture, its comparison and the three cases of the probe's rig `Stale`.
  One golden per case, named `<Rig>.<Case>.txt` (`Stale.ReadFile` in rig `Stale` becomes `Stale.ReadFile.txt`): first line `isError=<protocol flag>`, then the content
  blocks, separated by a line `<<BLOCK>>`. Files are found through `RepoRootLocator.Find(AppContext.BaseDirectory)`; nothing is embedded. The comparison normalizes
  CRLF to LF. A missing golden fails the test. `EveryGoldenFile_HasACase` fails on a file without a case.
  Update switch: `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS`, a private constant in the fixture (as in `ArchitectureDocFreshnessTests.cs:10`) and a setting
  `UpdateWireGoldensSetting` in `TestHarnessSettings` beside the other update settings; regenerate `configuration.md` with
  `scripts/Generate-ArchitectureMap.ps1`. With the switch on, the test writes the files and then fails with "goldens rewritten"; run it with
  `RunTest(environment: ...)`.
- Done when: `Build` 0 errors; `WireGoldenTests` passes twice in a row without the switch; `EnvVarDeclarationGuardTests`, `ConfigurationReferenceFreshnessTests` and the
  `Ratchet` category pass.
- Defaults: the fixture is `[NonParallelizable]` with a `// writes <member>` comment; every write of an environment variable or static is in the fixture, not in the rig
  (`ProcessStateWriteRatchetTests`). It sets and restores `ROSLYNSENTINEL_RESULT_MARSHALLER` and `StartupSettings`, sets `Program.isFreshStartup` to false and asserts the three
  defaults of Q5. The solution directory is a fresh temp directory. The obsolete mode overload of `AddRoslynSentinelToolsBasic` is used as the neighbouring tests do. A case
  that cannot be normalized is a RESCOPE.
- Lane: test-writer
- Effort: M
- Done: bfadd7d6

### Step 2 - All golden cases
- Files: the two files of Step 1 in `WireGoldens/`, more `Resources/Golden/wire/*.txt`
- Depends on: Step 1
- Effect: tests only
- Change: add the probe's other rigs with the same rig names, case names and call order: `A` (real tools, then the ledger, argument validation and thrown cases), `Halt`, `Orient`,
  `Config` and `Big`. Add to rig `A`, after the thrown cases, a call of a new test-only tool `GoldenHint` (static class `WireGoldenHintTool` in `WireGoldenRig.cs`, registered in the same
  `McpToolSchemaPatcher.CreateSentinelTool` loop as the probe's `GoldenThrowTool`), which returns `IsError = false`, `SuccessData = "ok"` and
  `Hints = [new ResponseHint(ResponseHintKind.Caveat, "golden hint")]`. Echo is off; a second, small run with echo on captures `ReadFile.range`, `Thrown.GoldenThrow` and
  `Halt.SearchRefused` as `Echo.<Case>.txt`. A case name with characters that a file name cannot hold is shortened (`Thrown.RenderFactProbe`).
- Done when: `WireGoldenTests` and the `Ratchet` category pass; `A.ReplaceSnippet.ledgerBlocked.txt` shows `"isError":false` (the defect, before Step 6).
- Defaults: as Step 1.
- Lane: test-writer
- Effort: M
- Done: d5f46577

### Step 3 - The rule and the code
- Files: `RoslynSentinel.Common/ApplyChangesResult.cs`, `RoslynSentinel.Common/SentinelCallToolResult.cs`, `RoslynSentinel.Tests.Basic/ResultStatusTests.cs`
- Depends on: none
- Placement: both types already live in `Common`; the members belong to them
- Effect: behaviour-changing: the format-document tool and the write tools behind `ValidateAndApplyService` report `WriteFailed` for a failed disk write
- Change: `public const string WriteFailed = "WriteFailed";` after `WriteLockBusy` (doc: the operating system refused to write or delete a file;
  distinct from `Exception` and `ValidationFailed`). On `ApplyChangesResult`: `[JsonIgnore] public bool IsCompileRejection => IsError && RefusalCode is null
  && ValidationResult is { IsError: true };`; `Code` becomes `IsError ? RefusalCode ?? (IsCompileRejection ? ToolErrorCode.ValidationFailed :
  ToolErrorCode.WriteFailed) : null`, with its doc comment; a last optional parameter `[property: JsonIgnore] IReadOnlyList<string>? RollbackFailedFiles = null`,
  documented as "files changed by this call whose restore failed; no-op files are not listed". Rename and change the one `ResultStatusTests` case and add the new one.
- Done when: `Build` 0 errors; `ResultStatusTests` passes.
- Defaults: no other member changes; `Status` keeps mapping the new code to `Failed`.
- Lane: implementer
- Effort: S
- Done: 5435236d

### Step 4 - Rollback facts and the retry cache
- Files: `RoslynSentinel.Common/PersistentWorkspaceManager.cs`, `RoslynSentinel.Tests.Basic/ApplyPostImagesTests.cs`
- Depends on: Step 3. Pairs with: Step 9
- Placement: the rollback block is in this class (3564 lines); the edit adds about 6 lines inside it
- Effect: behaviour-changing: a retry after a rolled-back edit finds nothing
- Change: in the rollback block of `ApplyProposedChangesCoreAsync` (`if (rollbackOnPartialFailure && failed.Count > 0 && succeeded.Count > 0)`): collect the file
  in a `rollbackFailed` list in the existing catch unless it is in `noOp`, remove every key of `failed` from `_failedChangesCache`, and pass the list to the final
  `new ApplyChangesResult(...)` as `RollbackFailedFiles` (null when empty). Add the two tests. Rollback failure in a test: two files; the second is held open with
  `FileShare.Read`, so its write retries every 500 ms; when the first file's text has changed on disk, the test sets it read-only, and the restore fails. The polling read opens the file with `FileShare.ReadWrite` and ignores an `IOException`.
- Done when: `Build` 0 errors; `ApplyPostImagesTests` passes.
- Defaults: if that test cannot be made reliable in three runs, drop it, keep `WriteRefusalTests.FailedWrite_FilesLeftChanged_AreTyped`, and leave a `// TODO` at the catch. No
  production test hook is added.
- Lane: implementer
- Effort: S
- Done: f7beca16

### Step 5 - Multi-file edits roll back
- Files: `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`, `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`,
  `RoslynSentinel.Engines.Basic/NearMissAutoCorrector.cs`
- Depends on: Step 4
- Effect: behaviour-changing: a multi-file edit that fails on one file restores the others
- Change: add `rollbackOnPartialFailure: true` to four `ApplyProposedChangesAsync` calls: `ApplyEditTailAsync`, `TryLiftRenameAsync`, the `changesetFormat=files` branch of
  `ApplyDiffTool`, and `NearMissAutoCorrector.TryAutoCorrectAsync`.
- Done when: `Build` 0 errors; `StaleReadWriteToolsTests`, `ReplaceSnippetRenameLiftTests` and `NearMissAutoCorrectEngineTests` pass. Committed together with Step 6.
- Defaults: single-file calls stay as they are. The asserts on the flag are in Step 10.
- Lane: implementer
- Effort: S
- Done: efba339d

### Step 6 - The shared mapper maps every failed write
- Files: `RoslynSentinel.Common/WriteRefusal.cs`, `RoslynSentinel.Common/ValidateAndApplyService.cs`, `RoslynSentinel.Tests.Basic/WriteRefusalTests.cs`,
  golden `A.ReplaceSnippet.ledgerBlocked.txt`
- Depends on: Steps 2, 3, 5 (after Step 5, so no commit returns an error for a half-written edit)
- Effect: behaviour-changing, the core of the plan: ReplaceSnippet, ReplaceRange, ApplyDiff and ApplyUnifiedDiff return `isError:true` for every refused or failed write;
  WriteFile, DeleteFile and DeleteUnusedSymbol return the specific code; no failed write is called a compiler error. A write refused because another
  agent's write broke it (`PersistentWorkspaceManager.cs:2743`) returns `ConcurrentEditRefused` instead of a compile rejection.
- Placement: `WriteRefusal` is the existing mapper in `Common`; the new record and enum are its output and go into the same file
- Change: `TryMap` returns false only for `!result.IsError || result.IsCompileRejection`. The three existing cases stay. Any other non-null code:
  `new ResultError(result.RefusalCode, $"{toolName}: {result.Summary}")`. `RefusalCode` null: new private `WriteFailedError(toolName, result)`:
  - In `WriteRefusal.cs`: `[JsonConverter(typeof(JsonStringEnumConverter))] public enum WriteFailureFileState { NotWritten, Written, NotRestored }` (the attribute
    as on the enums in `OperationOutcome.cs`, so the wire has the name and not a number) and
    `public sealed record WriteFailureFile(string FilePath, WriteFailureFileState State, string? Detail);` (the `NEW-DTO:` block of the Decision log goes into the `reason` of the call).
  - Entries, in this order: each `FailedFiles` pair as `NotWritten` with its reason; each `RollbackFailedFiles` path as `NotRestored`; each `SucceededFiles` path that is not in `NoOpFiles` as
    `Written`; `Detail` is null for the last two. All entries go to `StructuredDetail`, for any count.
  - Message: `"{toolName}: {n} file(s) could not be changed on disk: {path} ({reason}); {path} ({reason})."` for the `NotWritten` entries, at most `MaxListedFiles`, then `"; and {k} more"` as in
    `StaleReadError`. Then exactly one of: `" These files were changed and could not be restored: {paths joined with ', '}."` when there is a `NotRestored` entry;
    `" These files were written: {paths}."` when there is a `Written` entry; `" Nothing was written."` otherwise.
  In `ValidateAndApplyService` the two fallback arms after `TryMap` go; its refusal text gains the tool name in front. Update `WriteRefusalTests` as in the test table (2 changed, 3 new);
  regenerate the golden.
- Done when: `Build` 0 errors; `WriteRefusalTests`, `ValidateAndApplyServiceTests`, `WireGoldenTests` and the `Ratchet` category pass; the golden diff is that one file, now `"isError":true` with
  `"errorCode":"ScopedLedgerBlocked"`.
- Defaults: one message form for all tools (wording principle). Any other golden that changes is a RESCOPE.
- Lane: implementer; the dispatcher regenerates the golden
- Effort: S
- Done: efba339d

### Step 7 - Dead fallbacks in the whole-file and project services
- Files: `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`, `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs`
- Depends on: Step 6. Pairs with: Step 8
- Effect: none (unreachable code)
- Change: delete the `if (result.IsError)` branches behind the compile-rejection branch in `WriteFileTool` and `ApplyDiffTool` (files format) and behind `TryMap` in
  `DeleteFileTool`; delete the two `// TODO a non-mapped, non-validation refusal` comments; in `ApplyAndRespondAsync` (DeleteUnusedSymbol) keep only the compile-rejection wording and code.
- Done when: `Build` 0 errors; `StaleReadWriteToolsTests` and `CreateFileDeleteFileTests` pass.
- Defaults: the `result.IsError && result.ValidationResult != null` checks stay (they give the compiler the non-null report).
- Lane: implementer
- Effort: S
- Done: 8ef63737

### Step 8 - CreateFile, UndoChange and RetryFailedChanges
- Files: `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`
- Depends on: Step 6. Pairs with: Step 7
- Effect: behaviour-changing: CreateFile returns the specific code; UndoChange no longer calls a failed write a compile refusal; a failed retry is an error
- Change: all three call `WriteRefusal.TryMap("<tool>", result, out var refusal, WriteRefusal.LedgerOf(_editAttributionLedgerProvider))` as `ApplyEditTailAsync` does. `CreateFile`: directly after the
  apply; the trailing `if (result.IsError)` branch goes. `UndoChange`: directly after the apply, before the compile-rejection check, which stays; the later `if (revertResult.IsError)` branch
  ("Nothing was reverted.") and the loop that copies `revertResult.FailedFiles` into `failed` go (both run only for an error). The `failed` list itself stays: the success text
  reports files outside the solution root from it. The branch's comment about returning before `RecordUndo` moves to the new return. `RetryFailedChanges`: keep
  the result in a variable and map it before the success return. Delete the `// TODO a non-mapped, non-validation refusal` comment in `ApplyEditTailAsync`.
- Done when: `Build` 0 errors; `CreateFileDeleteFileTests`, `UndoChangeTests`, `UndoChangeConcurrentEditTests`, `UndoChangeCreatedAndValidationTests` and `BatteryTwentyTests` pass.
- Defaults: RetryFailedChanges gets nothing else (Q13).
- Lane: implementer
- Effort: S
- Done: 45fe9156

### Step 9 - generate_to_string_safe
- Files: `RoslynSentinel.Tools.Experimental/CodeTransformTools.cs`, `RoslynSentinel.Engines.Basic/MsToolAugmentEngine.cs`,
  `RoslynSentinel.Tests.Server/MsToolAugmentGenerateToStringMissTests.cs`
- Depends on: Step 3. Pairs with: Step 4
- Effect: behaviour-changing: a failed `generate_to_string_safe` is `isError:true` with `NotFound` or `TargetIneligible`; the sort-usings tool
  reports `WriteFailed` instead of `Exception` for a failed disk write
- Change: in the `generate_to_string_safe` case, when `result.IsError`, return `ErrorData = new ResultError(result.ErrorCode ?? ToolErrorCode.Exception, result.Error ??
  "generate_to_string_safe failed.")` with `IsError = true`; delete the TODO. `MsToolAugmentEngine.cs:634`: `RefusalCode ?? ToolErrorCode.Exception` becomes the result's
  `Code!`. Change `AssertFailedResult` and its two callers; correct the class comment.
- Done when: `Build` 0 errors; `MsToolAugmentGenerateToStringMissTests` and `CodeTransformToolsOutcomeTests` pass.
- Defaults: `GeneratorFailure` is not used (its hint does not fit).
- Lane: implementer
- Effort: S
- Done: 59b2fb36

### Step 10 - Tool-level tests of failed writes
- Files: `RoslynSentinel.Tests.Tools.Basic/WriteFailureToolTests.cs` (new), `RoslynSentinel.Tests.Tools.Basic/UndoChangeTests.cs`, `RoslynSentinel.Tests.Basic/RealWorkspaceManagerRatchetTests.cs` (one
  `AllowedGroups` entry), `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`, `RoslynSentinel.Tests/NearMissAutoCorrectEngineTests.cs`, `RoslynSentinel.Tests/ReplaceSnippetRenameLiftTests.cs`
- Depends on: Steps 7, 8
- Effect: tests only
- Change:
  - `WriteFailureToolTests`, modelled on `StaleReadWriteToolsTests` (`NewTempDir`, `NewManager`, `TestTools.WholeFileWriteTools`), with a `NewManager` that takes two documents. Cases: a ledger-blocked
    ReplaceSnippet, ApplyDiff (diff format), ApplyUnifiedDiff, WriteFile and CreateFile each give `IsError` and `ScopedLedgerBlocked`; ReplaceSnippet on a read-only file gives `WriteFailed`, with
    `validateOnApply` true and false; a ReplaceSnippet batch and an ApplyDiff in files format, each with a read-only second file, give `WriteFailed`, and the first file has its old text;
    RetryFailedChanges after a failed single-file write, with the file still read-only, gives `WriteFailed`. The ledger is opened on the real manager as in
    `UndoChangeConcurrentEditTests.Undo_RefusedByOpenScopedLedger_ReturnsErrorAndSkipsRecordUndo`, with an entry for another file.
  - `UndoChangeTests.UndoChange_FileCannotBeWritten_IsWriteFailedAsync`: as `UndoChange_NewestChange_StillRevertsToPreApplyTextAsync` with one blob, the target set read-only before the undo.
  - `FakeWorkspaceManager`: `public bool? LastRollbackOnPartialFailure { get; private set; }`, set at the start of `ApplyProposedChangesAsync`; assert it is true in
    `AutoCorrectOn_UniqueNearMiss_WritesTheCorrectedTextAndReturnsTheFindingsAsync` and `FlagOn_DeclarationOnlyMethodRename_IsLiftedAndTheCallerIsUpdated`.
- Done when: `Build` 0 errors; the four test classes, `RealWorkspaceManagerRatchetTests` and the `Ratchet` category pass.
- Defaults: each test clears the read-only flag in `finally`. The documents compile without references beyond what `StaleReadWriteToolsTests.NewManager` gives; if the compile gate rejects them, add the
  core library reference in the helper. The ratchet entry joins the group of `StaleReadWriteToolsTests.cs`.
- Lane: test-writer
- Effort: M
- Done: 7e4718ca

### Step 11 - Docs and acceptance
- Files: `docs/current/references/reference_code_file_write_paths.md` (lines 59-62, 84-87), `docs/current/references/reference_file_watcher_and_drift_detection.md`
  (lines 125-139), `docs/current/references/reference_architecture_map.md` (lines 261-262, the `TryMap` codes), `docs/current/references/reference_tool_response_pipeline.md` (one
  paragraph on the goldens and their update switch), the proposal's section 5 (steps 0 and 1 done)
- Depends on: Step 10
- Effect: none
- Change: describe the new `TryMap` rule, `WriteFailed`, rollback and the retry cache; then run the full fast suite.
- Done when: the fast suite has 0 failures; `Search(mode: text, query: "non-mapped, non-validation refusal")` returns nothing; after a server restart
  `lastLaunch.servedSha` in `McpServerStatus` is the committed HEAD.
- Defaults: no live write failure is staged (it would need a read-only file in the repo; the tool tests and goldens run the real code). No eval. The changed paths are rare failures, and section 7 of the proposal asks for an eval only with the status rules of its step 5.
- Lane: main session
- Effort: S
- Done: 9ab6243f (the restarted server reports servedSha 521452b6, not HEAD: only tests and docs changed after it, and it is not stale)

## Out of scope

See the non-goals above.

## Risks and open decisions

Numbers are fixed. Class: OD owner decision, PRB probe, DEF implementer default.

Group A (step 1, what a refused or failed write returns):

- Q1-Q4 SETTLED (Decision log).

Group B (step 0, goldens):

- Q5 SETTLED (Decision log).
- Q6, Q12 SETTLED (Decision log).
- Q13, Q14 SETTLED (Decision log).
- Q7 DEF: exact body text, one `.txt` file per case in `RoslynSentinel.Tests.Server/Resources/Golden/wire/` (`.json` in that
  subfolder is git-ignored, `.gitignore:10`; the files are read from the source tree, so the csproj does not change). Exact text pins key order and escaping.
- Q8 DEF: goldens are rewritten only by an explicit opt-in; a changed golden is reviewed in the step that lists it.
- Q9 DEF: the fixture is `[NonParallelizable]` with a `// writes <member>` comment; it pins `Program.isFreshStartup` to false.
- Q10 DEF: `launchWarning` and `isServerBinaryStale` are not in the goldens (both are null outside a server process); step 2 of the
  proposal tests them with its own seam.
- Q11 DEF: `generate_to_string_safe` maps a failure as its siblings do: `new ResultError(result.ErrorCode ??
  ToolErrorCode.Exception, result.Error ?? ...)`, not `GeneratorFailure`, whose hint does not fit. The two cases of
  `MsToolAugmentGenerateToStringMissTests` that pin the old behaviour change with it.

## Grounding (2026-12-06, explore-tier2 plus direct reads)

- A compile rejection is exactly `RefusalCode is null` with `ValidationResult.IsError` true
  (`PersistentWorkspaceManager.cs:2102-2111`). A passing report stays attached to later failures (`:2275`, `:2571`).
- `WriteRefusal.TryMap` (`Common/WriteRefusal.cs:15`) maps `StaleRead`, `FoldPending` and `WriteLockBusy` only. 9 production
  call sites; two tests pin "unmapped returns false" (`WriteRefusalTests`: `UnmappedRefusalCode_ReturnsFalseAndNullError`,
  `ErrorWithoutRefusalCode_ReturnsFalseAndNullError`).
- Reported as success today: `WorkspaceStale`, `ScopedLedgerBlocked` and `ConcurrentEditRefused` without a report; with
  `validateOnApply: false` also `EolChangeRefused` and a failed disk write.
- With `validateOnApply: true` (the default) `EolChangeRefused` and a failed disk write carry a passing report, so the check
  `IsError && ValidationResult != null` sends them to the compile-rejection branch: an error, but headed "introduces new
  compiler errors". Same check in WriteFile, CreateFile, ApplyDiff, ApplyUnifiedDiff, ReplaceSnippet and UndoChange.
- A failed disk write has no `RefusalCode`, the summary "Applied changes to 0 file(s) successfully (0 delete(s)). 1
  failures." and the reason only in `FailedFiles`.
- The near-miss corrector returns only a successful apply (`NearMissAutoCorrector.cs:76-83`), so its second write cannot be an
  unmapped refusal. The rename-lift result is mapped at `WorkspaceFileEditService.cs:1651` with the same gaps.
- "Open decision 9" was settled on 2026-11-09 as "leave the TODO" (`closed/plan_stale_read_guard_followups.md:106-111`);
  D60 step 1 of the proposal, approved 2026-12-06, replaces it.
- `FakeWorkspaceManager` can produce `ScopedLedgerBlocked` and `StaleRead`; the other refusals need a real manager
  (`StaleReadWriteToolsTests` is the model).
- `ApplyDiff` and `ApplyUnifiedDiff` are not active on the design session's tool surface (2026-12-06); ReplaceSnippet is.
- Only `ValidateAndApplyService.cs:169` and UndoChange (`WorkspaceFileEditService.cs:495`) pass `rollbackOnPartialFailure: true`.

Sizing pass (2026-12-06, explore-tier2):

- Tests that change: `ResultStatusTests.ApplyChangesResult_ErrorWithoutRefusalOrValidation_CodeIsException`, the two `WriteRefusalTests`
  named above and the two `GenerateToString_*` type-miss cases of `MsToolAugmentGenerateToStringMissTests`. No test checks the
  wording of a failed write, and before this plan no test makes a tool's write fail.
- Dead after Q1: the fallback branches behind `TryMap` in `ValidateAndApplyService.cs:179-182`, `WholeFileWriteService.cs` (WriteFile about
  `:108`, DeleteFile about `:184`, ApplyDiff `:1256`), CreateFile (`WorkspaceFileEditService.cs:2731`, once it calls `TryMap`) and
  `WorkspaceProjectManagementService.cs:1024-1028`.
- `MsToolAugmentEngine.cs:634` uses `RefusalCode ?? Exception`; it changes to `Code` so both writers of that engine report `WriteFailed`.
- AsyncifyTools and CommentingTools also treat any attached report as a compile rejection (`AsyncifyTools.cs:1552, 2142, 2181, 2327, 2691,
  2854`, `CommentingTools.cs:331`). Not in this plan; step 5 of the proposal (Asyncify family).
- `ToolErrorCode` (`SentinelCallToolResult.cs:78-247`) is a list of string constants; an unknown code maps to `ResultStatus.Failed`
  (`IResultStatus.cs:56-65`), which fits `WriteFailed`. No table or test lists all codes.
- A failed write in a test: a read-only second file on a real manager (`ApplyPostImagesTests.cs:220`). A new test file that uses the real
  manager needs an `AllowedGroups` entry in `RealWorkspaceManagerRatchetTests`; `StaleReadWriteToolsTests` already has one. No seam makes
  a rollback fail.
- Goldens can be read from the source tree through `RepoRootLocator`, so nothing is embedded. Comparisons normalize CRLF. Precedent for
  an update switch: `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN`, `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS`; `RunTest` has an `environment` parameter.
