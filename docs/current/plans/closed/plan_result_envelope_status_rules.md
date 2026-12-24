# Plan: one `isError` rule across tool families (result envelope step 5)

**Status:** IMPLEMENTED 2026-12-07. 467d59a5..f38c1659 (Steps 1-12), 18744e3f (mid-run D30 fix); full run at 18744e3f: 0 failures.

## Problem

`isError` differs between similar situations. A failed test run is `isError:false` while a failed build is `isError:true`;
an Asyncify batch where every item failed is `isError:false`; `Search` symbol mode reports zero hits as an error while the
other query modes do not; `ScanTools` puts failure text in `successData`. Source:
[proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md)
(section 5 row 5; D1, D2, D4, D6, D9, D15, D27, D30) and
[finding_result_pipeline_accreted_wire_concerns.md](../../findings/closed/finding_result_pipeline_accreted_wire_concerns.md).
Roadmap Phase 4.1e.

Goal: `isError:true` means the operation did not do what it exists to do (D1). It worked when each family below follows
that rule with a specific error code and no test fails. No eval (Q13).

Simplest alternative (rejected, Q3): fix each wrong site by hand. The chosen design is one derived getter plus one
top-level key; it adds no option, setting or new data type.

## Decision

Proposal decisions D1-D65 apply unless an entry here reopens one. All entries are 2026-12-07 (owner).

- **Q1, scope and order.** This plan covers the shared rule (including proposal open item 73), `ScanTools`, the Asyncify
  and batch tools, `Search` symbol mode and `LocateSymbol` with zero hits, and the RunTest status change. Then Phase 4.2
  (Build/RunTest extraction), then Phase 4.2b (Build/RunTest DTOs, one data slot only). Why: all of 4.2b first would build
  the shared groundwork on the two busiest tools and move rendered hint text into DTOs that 4.2 takes out again. Reopens
  D51/D25 only as far as they leave the RunTest status change to Phase 4.2b.
- **Q2, settles item 73.** An `isError:true` response with no `errorData` carries a top-level `errorCode`; responses with
  `errorData` stay byte-identical, so the code is never sent twice. Amends D44/Q50 and D7.
- **Q3, one derived rule.** `IsError => ErrorData is not null || (SuccessData is IOperationResult r ? r.IsError : flag)`;
  neither payload nor error is an error with `UnknownError` (D39, D45). The flag stays and is **not** `[Obsolete]`; no
  ratchet for hand-set flags. The sweep keeps "no `ResultError` member on a payload" (D37) and "a failing
  `IOperationResult` type gives a `Code`" (D45). Amends D28, D51 and D6.
- **Q5.** A non-converged `SubAgent` run is `isError:true` with a new code `NotConverged`.
- **Q14.** A red `SubAgentEval` grade is `isError:true`; its non-convergence code becomes `NotConverged`; build and test
  failures keep their codes.
- **Q6.** A batch refused by the open mutation breaker is `isError:true` with a new code `MutationBreakerOpen`; the
  directive stays in the result.
- **Q7.** Symbol zero hits are successes; the not-found guidance moves to `hints`; the error-policy pointer no longer fires
  for `Search` symbol mode and `LocateSymbol`. `LocateSymbol` also gets the zero-hit edit notes that `Search` adds.
- **Q16.** The zero-hit guidance is one text entry in `hints`, as `RenameSymbol` already writes text hints
  (`RefactoringSignatureService.cs:307`).
- **Q15, Q17.** The attribute batch's no-effect edits are reported as structured output; the batch stays a success. Only
  the attribute batch has such items (the base-type batch rejects the whole batch,
  `DeclarationModifierEngine.cs:1070-1092`).
- **Q18, both positions and names**, because how eval models handle positions alone is unknown. One new field on
  `AppliedChangeSummary`, `NoEffectEdits`, omitted when empty, reusing `BatchEditFailure(int Index, string Target,
  string ErrorCode, string Message)` (`Common/ToolException.cs:347`; code `NotFound`; no new DTO). The A/B eval of the
  shapes is a `TODO.md` entry, not part of this plan.
- **Q21, A.** `TestScaffoldResult.Code` is renamed `SourceCode`. Probe: `RenameSymbol` dry run changes 5 files.
- **Q22, B (reopens Q6).** A refused batch tool throws at its start (`ThrowIfOpen()`), so the directive is the error
  message, not a field of a zero-count result. The cores keep their mid-run stop. "Open now" already reaches every
  response through the halt stamp; the `BreakerOpen` result fields duplicate it and are left to proposal step 6.
- **Q22 addendum.** The directive's wrong tool name (`reset_breaker`) is fixed in Step 3.
- **Q23, B.** `BulkComment` is `isError:true` `AllItemsFailed` when no comment landed and at least one member failed or
  was left out because its project's `ContentHash` attribute was unresolved, even if the seed wrote placeholders (else the
  same model outage would be a success on a first run and an error on the next). Nothing stale, dry run and caps stay
  successes.
- **Q24, A.** No cause codes in this plan; `AllItemsFailed` stays the batch code. `LlmUnreachable` and related codes for
  `BulkComment` and `SubAgent` are a `TODO.md` entry.
- **Q11.** One plan; each family is its own commit.
- **Q19.** The default system prompt's stop rule is reworded: "failed twice with nothing changed in between", and "the
  result offers no match" in place of "the error offers no match".
- **Mid-run, D30 in the two report tools.** `QualifyCrefs` and `TagTestCategories` stop returning `errorData` when one
  project failed and the rest needed no change: that is `PartialSuccess`, not an error. They stay errors when every
  project failed.
- **Mid-run, wrapped diff writes.** The `ApplyDiff`/`ApplyUnifiedDiff` response wrapper carries the inner payload's
  outcome, so a failed write is `isError:true` with `returnDiff` or hunk findings too. Result: the gap did not exist
  (every failed write becomes an error before the wrapper); a test was added, no production change.
- **Q13, no eval.** Unit and wire tests only. Reopens proposal section 7 and the eval parts of D25 and D55 for this step;
  the effect on weak models is unmeasured and accepted. **Q20:** no thresholds; any later run is reported to the owner.
- **Q4 and Q12 (probes)** are under "Grounding". **Q8-Q10** are implementer defaults, spelled out in Steps 6, 7-9.
- **Design review (checklist 1-7):** pass. New `Common` code is covered by the approved D26/D31 exceptions.
- **Readiness (plan-design): independent review clean at `5463ab50`** (three rounds, last finding fixed in Step 5).

## Execution rules

Run mode: Batched - about a dozen commits, several `implementer-senior` jobs, one shared test file
(`ResultStatusTests.cs`) that needs sequencing.

- Every commit: `Build` 0 errors and no failing test. Baseline: 0 failures (full suite at `f51fc433`: 14176 tests, the
  only 3 failures caused by a probe file).
- Test steps assert codes and typed fields, never message text (D64). Ratchets: message text, envelope references
  (baseline per Services file: a new Services file must not name `SentinelCallToolResult`), literal error codes,
  `ToolErrorCode.Exception` uses, `Common` root namespace (a new `Common` file goes in a family folder).
- Implementers do not run tests; the dispatcher runs them. One `Build`/`RunTest` at a time.
- Overlap: peer session roslynsentinel-68 (open-defect fixes) edits files here, last `DeclarationModifierEngine.cs`; check
  `Git(status)` and `ListAgents` before Steps 5, 10 and 11. `plan_error_codes_follow_cause` is IN-PROGRESS.
- Large classes (checklist 4): Steps 3 and 10 touch `AsyncifyTools` (4053 lines) and `RefactoringStructuralService`
  (1563) only at existing return paths; no new member or logic goes into either.
- Tier limits (`.claude/implementer-tiers.json`, depth tier 1): `implementer` slices are at most 3 files and 10 edits.
  Larger work is marked `senior`.

| Step | Slices (files) | Projects | Lane | Effort | After | Pairs with |
| --- | --- | --- | --- | --- | --- | --- |
| 1 code constants | 4 of at most 3 | Common, Services.Basic, Tools.Basic, Server.Advanced | implementer | M | - | - |
| 2 shared reader | 3, 2, scripts 6 | Common, AgentLoop, Server.Advanced, scripts | implementer; senior for scripts; test-writer | M | 1 | - |
| 3 batch statuses | rename (8), then 10 plus tests | Common, Engines, Services.Basic, Tools.Advanced | sweep, then senior | M | 1 | - |
| 4 sub-agent codes | 2 of 2 | Common, AgentLoop | implementer | S | 3 | 6 |
| 5 envelope rule | 5a rename (5), then 4 plus tests | Common, Engines.Advanced, Rendering | senior (5a too), then test-writer | M | 2, 3, 4 | - |
| 6 ScanTools | 1 plus tests | Tools.Advanced | implementer | S | - | 4 |
| 7 sweep ratchets | 1 new | Tests.Server | test-writer | S | 5, 9 | - |
| 8 payload ignores | 2 of at most 3 | Common, Engines | implementer | S | 4 | - |
| 9 ToolOptionsResult | 8 plus goldens | Common, Tools.Advanced | senior | M | 5 | - |
| 10 attribute no-effect | 3, then 2 | Common, Services.Basic, Engines.Basic | implementer | S | - | 12 |
| 11 symbol zero hits | 4 plus tests | Services.Basic, Tools.Basic | senior | M | 1 | - |
| 12 stop rule | 1 | AgentLoop | implementer | S | - | 10 |
| 13 docs and close | docs | - | dispatcher | S | all | - |

## Steps

### Step 1 - Code constants and literal sites
- Files: `Common/SentinelCallToolResult.cs` (`ToolErrorCode`, from :78); `Common/Telemetry/ToolTelemetry.cs:30`;
  `Tests.Server/ToolTelemetryTests.cs:67`; `Common/Migration/MigrationEnvelope.cs:9` (a second `"InvalidArgument"`
  literal: alias `ToolErrorCode.InvalidArgument`).
  Literal sites: `Services.Basic/Navigation/WorkspaceReadNavigationService.cs:127, 237, 338, 416, 512`;
  `Services.Basic/FileEdits/WorkspaceFileEditService.cs:376, 412, 747, 760`; `Common/EditEffectEvidence.cs:38, 44`;
  `Common/NotFoundEvidence.cs:65`; `Common/ErrorPolicy/ErrorPolicyClassifier.cs:31, 36`;
  `Tools.Basic/ToolsetControlTools.cs:65`; `Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs:240, 258`.
- Depends on: none
- Effect: text-neutral on tool responses; the telemetry bucket for a codeless error is renamed `Unknown` -> `UnknownError`.
- Change: add constants `UnknownError`, `NotConverged`, `MutationBreakerOpen`, `AllItemsFailed`, `MethodNotFound`,
  `FileNotFound`, `NoOperationBlobFound`, `NoReversibleItems`, `SyntaxRootNotFound`, `ToolsetsUnavailable` (value = name);
  replace each literal with its constant (and literal `"InvalidArgument"` with the existing one);
  `ToolTelemetry.UnknownErrorCode` references `ToolErrorCode.UnknownError`. Slices: (a) constants, telemetry, its test;
  (b) the two `Services.Basic` navigation and edit services; (c) the three `Common` lookup and policy files;
  (d) `ToolsetControlTools`, `WorkspaceProjectManagementService`, `MigrationEnvelope`.
- Done when: `Build` 0 errors; `Search` finds none of these values as string literals in production code;
  `ToolTelemetryTests` passes.
- Defaults: no `ResultStatusExtensions.FromErrorCode` arm is added or changed; the harness's lowercase `"unknown"` in
  `AgentTranscript` and scripts stays.
- Effort: M
- Done: 467d59a5, a1a9d5f5, 6f3631df, 1cc0b92b

### Step 2 - One reader for a response's error code
- Files: `Common/Telemetry/ResponseErrorCode.cs` (new); `Server.Advanced/ToolTelemetryRecorder.cs:65-112`
  (`ExtractErrorCode`); `AgentLoop/AgentTranscript.cs:591-611` (local `ToolErrorCodeOf`);
  `Server.Advanced/LargeResultOffloadFilter.cs:208-227`; `Common/OffloadPointerResult.cs`;
  `scripts/roslynsentinel-transcriptmetrics.ps1`, `Backfill-TranscriptSummary.ps1`, `Get-SlipCounts.ps1`,
  `Get-ToolResultFormatArmTable.ps1`, `Get-NotFoundRecoveryReport.ps1`, `eval-review/EvalRunReader.ps1`;
  `Tests.Server/ResponseErrorCodeTests.cs` (new; `test-writer` after slice b).
- Depends on: 1
- Effect: text-neutral today (no response carries a top-level code yet except offload pointers of one).
- Change: `ResponseErrorCode` (new static class) reads `errorData.errorCode`, else top-level `errorCode`, from a
  `JsonElement`; both C# readers call it. `OffloadPointerResult` gains `errorCode` (omitted when null) and the offload
  filter fills it **only when the pointer has no `ErrorData`** (an error-only pointer already carries the nested code;
  the code is never sent twice), so an offloaded payload failure keeps its code. One PowerShell function with the same rule
  in `roslynsentinel-transcriptmetrics.ps1`, used by the five other scripts. Slices: (a) helper, recorder, transcript;
  (b) offload filter and pointer; (c) scripts.
- Done when: `Build` 0 errors; `ResponseErrorCodeTests` (new), `LoopLatchTests` and `ToolTelemetryTests` pass;
  `scripts/eval-review/EvalRunReader.Tests.ps1` and `scripts/Get-SlipCounts.Tests.ps1` pass with a top-level-code case.
- Defaults: `ModelAgentRunner.BuildFailureSignature` already finds a top-level code: leave it. A script that cannot
  dot-source the shared file keeps its own two-line fallback with a comment naming the function.
- Effort: M
- Done: e238358c, 03ddb8c8, 3df86c7b, 934fc7f5

### Step 3 - Batch statuses (payload side only)
- Files: `Common/IResultStatus.cs:38, 46-47, 85-88`; `Common/EditOutcomeExtensions.cs:28`; `Common/BatchTypes.cs`;
  `Common/OperationSummary.cs`; `Common/CallGuards/MutationCircuitBreaker.cs:82-103, 215`;
  `Common/CallGuards/ICircuitBreaker.cs`; `Common/ToolException.cs` (new exception); `Common/Data/CommentingResult.cs`;
  `Engines.Advanced/AsyncBatchEngine.cs`; `Engines.Basic/TestCategoryApplyEngine.cs`;
  `Services.Basic/Refactoring/QualifyCrefsReport.cs:92-105`, `TestCategoryApplyReport.cs:94-107`;
  `Tools.Advanced/AsyncifyTools.cs` (the nine tool methods below);
  `Tools.Advanced/CommentingTools.cs:90-99` (refusal) and `:153-195` (seed abort). Tests:
  `Tests.Basic/ResultStatusTests.cs:62, 633-712, 736-790, 961-974`; `Tests.Advanced/AdvancedResultStatusTests.cs:240-310`;
  `Tests.Tools.Basic/ToolsBasicResultStatusTests.cs:198-221`; `TestCategoryApplyTests.cs:213-222`;
  `Tests.Asyncify/SentinelAsyncifyToolsTests.cs`, `StaleReadAsyncifyTests.cs`.
- Depends on: 1
- Effect: behaviour-changing for a refused batch only: `isError:true` with `errorData.errorCode` `MutationBreakerOpen`
  (today `Exception` from `BulkComment`, success from Asyncify). Other statuses change in payloads only; those envelopes
  ignore the payload until Step 5.
- Change: (3a, `implementer-sweep`) `RenameSymbol(RoslynSentinel.Common,
  F:RoslynSentinel.Common.ResultStatus.PartialFailure, PartialSuccess)`, remove it from `IsErrorStatus`, fix the 8 comment
  mentions, flip the tests that assert it is an error. (3b, `implementer-senior`):
  - The 8 `FromFailureCount` types derive `IsError` from `Status.IsErrorStatus()`; their `Code` is `AllItemsFailed` where
    it was `Exception`. `OperationSummary`: `NoProgress` -> `Failed`; some failed or blocked and some succeeded ->
    `PartialSuccess`; empty -> `Success` (D4, D30).
  - `BatchResultSummary` (`BatchTypes.cs:69`) implements `IOperationResult`: status from `FromFailureCount`, `Code`
    `AllItemsFailed`; computed members `[JsonIgnore]`.
  - Breaker refusal (Q6, Q22): an extension method `ThrowIfOpen(this IManualCircuitBreaker)` in
    `Common/CallGuards/ICircuitBreaker.cs` calls `CheckBreaker()` and, when it returns a halt, throws a new typed
    `ToolException` subclass with code `MutationBreakerOpen` and the directive as message. Not a default interface method:
    `PersistentWorkspaceManagerApiSnapshotTests.InterfaceMaps_MatchBaseline` requires the class to declare every one.
  - Nine `AsyncifyTools` methods call it before doing anything: `FlagAsyncMigrationCandidates`, `BridgeAsyncMethodsTool`,
    `UpliftCallersTool`, `PropagateCancellationTokenTool`, `AddCancellationTokenTool`, `ExtractEventHandlersTool`,
    `EventHandlersToAsyncTool`, `AsyncifyTool`, `AsyncifyLoopTool`. Not `ScanAsyncMigrationCandidatesTool`: its read-only
    forms must keep working, and its forced rescan already returns the halt in `FlagPhase`. `BulkComment` calls it in
    place of its hand-built refusal (`CommentingTools.cs:90-99`).
  - Both `ToolErrorMapper` (tool `catch` blocks) and `CallToolFailureHandler` (uncaught) keep a `ToolException`'s own
    code. A test that calls a tool method directly asserts the thrown exception's `ErrorCode` when no `catch` is around
    the call.
  - The cores keep their `CheckBreaker()` returns as the mid-run stop: a breaker that trips partway is judged by what
    was written. No marker on any result; nothing keys on `BreakerOpen` (completed batches set it too).
  - Directive text (`MutationCircuitBreaker.cs:99, 215`) names `reset_breaker`, which does not exist: name
    `ResetMutationBreaker` (through `ToolCallHint.Call`, as `HaltInfo` does) and state facts only (drop "by the user").
    No test pins the old wording. The text does not check whether that tool is exposed; the halt stamp on the same
    response already says so.
  - The two reports: a `no_changes` project counts as not failed (D30). Keep the existing `AlreadyInState` arm for
    all-no-change (not an error); one failed plus one `no_changes` is `PartialSuccess`; `IsError` derives from
    `Status.IsErrorStatus()`, and a failed report's `Code` is `AllItemsFailed`.
  - `BulkComment` (reports success today): `CommentingResult` implements `IOperationResult` with computed members
    `[JsonIgnore]`, driven by one `[JsonIgnore]` failure code the tool sets (null = `Success`, else `Failed`). Seed abort:
    the apply refusal code, else `ValidationFailed`. Final result (Q23): `AllItemsFailed` when `succeeded` is 0 and either
    `failed` is above 0 or a stale member was excluded for an unresolved `ContentHash` attribute. Never on a dry run.
  - `EditOutcomeExtensions.cs:28` changes only through the rename.
- Done when: `Build` 0 errors; the listed test files pass, including new cases for all-failed (`AllItemsFailed`), partial
  (not an error), empty (not an error) and refused (`MutationBreakerOpen`).
- Defaults: the hard-coded `IsError = false` sites in `AsyncifyTools` stay (Step 5's getter ignores them). Per-item codes
  stay as they are. A refusal after some items were written counts by what was written.
- Effort: M
- Done: 33e544ce, 13e4713b, 32c2f546

### Step 4 - Sub-agent codes
- Files: `Common/Llm/SubAgentResult.cs:50`; `Tests.Basic/ResultStatusTests.cs:1014-1023`;
  `AgentLoop/SubAgentEvalResult.cs:62-66`; `Tests.Harness/ResultStatusSubAgentEvalTests.cs:37-43`.
- Depends on: 1
- Effect: no response changes until Step 5.
- Change: non-convergence code `Exception` -> `ToolErrorCode.NotConverged` in both (only the last branch in
  `SubAgentEvalResult`).
- Done when: `Build` 0 errors; both test classes pass.
- Defaults: no description or message text changes.
- Effort: S
- Done: 9ac1080d

### Step 5 - The envelope rule (the behaviour change)
- Files: `Common/IOperationResult.cs`; `Common/SentinelCallToolResult.cs` (class :296, `IsError` :306-310, `Code` :333,
  doc comments about :286 and :389); `Engines.Advanced/TestingEngine.cs:14-33`;
  `Rendering/RenderingResultMarshaller.cs:36-62`. Tests: `Tests.Server/EnvelopeStatusRuleTests.cs` (new);
  `Tests.Asyncify/StaleReadAsyncifyTests.cs:178, 208, 247, 274`;
  `Tests.Asyncify/SentinelAsyncifyToolsTests.cs:438, 1004, 1031` (check also :710, 751, 797, 863, 929, 1055, 1080, 1348);
  `Tests.Advanced/StaleReadCommentingTests.cs:96, 139, 167` (these assert success on batches where nothing was done;
  :167 is a seed abort and asserts the `FoldPending` refusal code);
  `Tests.Tools.Basic/ZeroHitSearchHintToolTests.cs:149, 170, 188, 205, 302, 322` (all six; four would otherwise pass
  without testing anything);
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTestTests/RunTestTests.cs:89, 116, 190, 261, 280, 296, 313, 331, 348, 366, 387`.
- Depends on: 2, 3, 4
- Effect: behaviour-changing. A failed RunTest, a batch with nothing written and a non-converged sub-agent become
  `isError:true` with a top-level `errorCode`. This step also delivers the RunTest status change; no
  edit to `WorkspaceBuildTestService` is needed.
- Change:
  - `IOperationResult` gains `string? Code => null` (D43).
  - First, in its own slice (5a, Q21): `TestScaffoldResult.Code` holds generated source text, so
    `RenameSymbol(RoslynSentinel.Engines.Advanced, P:RoslynSentinel.Engines.Advanced.TestScaffoldResult.Code,
    SourceCode)` (5 files), hand-edit `AdvancedResultStatusTests.cs:78` (`GetProperty("Code")`), and add
    `[JsonIgnore] public string? Code`. `Status` and `Code` share one private member for
    `ErrorCode ?? ToolErrorCode.Exception`, because `ExceptionCodeUseRatchetTests` allows `TestingEngine.cs` one use
    (`docs/known-exception-code-uses.txt:44`). The wire key of `generate_test_scaffold` changes `code` -> `sourceCode`.
  - Envelope: `IsError` as in Q3 (neither payload nor error -> true); `Code => (ErrorData as ResultError)?.ErrorCode ??
    (IsError ? (SuccessData as IOperationResult)?.Code ?? ToolErrorCode.UnknownError : null)` (proposal section 1); a new
    serialized `errorCode` property, omitted when null, equal to `Code` only when `ErrorData` is null. Comment on the
    getter that the payload outranks the flag. Fix the two wrong doc comments.
  - `RenderingResultMarshaller`: a failure with no `ErrorData` gets its fact hints added to `hints` instead of dropped.
  - Zero-hit tests that build an envelope with neither payload nor error give it a payload.
  - RunTest tests flip to `IsError` true and assert `errorCode` `TestRunFailed` (:139, :212, :445, :561 are passing or
    zero-match runs and stay).
  - The listed batch tests flip to `IsError` true and assert `AllItemsFailed` (the seed abort: its refusal code).
- Done when: `Build` 0 errors; `RunTest(suite: full)` 0 failures; the wire goldens are unchanged.
- Defaults: if a production path turns out to build a success with neither payload nor error, give it a payload; do not
  weaken the rule. Do not add `[Obsolete]` to the flag. Do not edit flags the getter now ignores.
- Effort: M
- Done: 09a20f58, 3d38bbbf

### Step 6 - ScanTools failures
- Files: `Tools.Advanced/ScanTools.cs:690-696, 798-799, 842, 905, 1206`; a new test file in `Tests.Tools.Advanced`.
- Depends on: none
- Effect: behaviour-changing: the failure text moves from `successData` to `errorData` with code `InvalidArgument`.
- Change: each of the four sites returns `SentinelCallToolResult<object>.Fail(new ResultError(ToolErrorCode.InvalidArgument,
  <same text>))`; the text naming `describe_scan_detectors()` (:798, :1206) names `DescribeScanDetectors` instead.
- Done when: `Build` 0 errors; `ScanToolsFailureTests` (new) passes.
- Defaults: text otherwise unchanged; use the tool-call hint helper already used in the file. The `:798` case is
  reachable only with an out-of-range `DetectorId` cast; the test does that.
- Effort: S
- Done: c2c53a84

### Step 7 - Sweep ratchets
- Files: `Tests.Server/OperationResultCodeSweepTests.cs` (new), modelled on `OperationResultFactsTests` and
  `ToolReturnShapeRatchetTests`.
- Depends on: 5, 9
- Effect: tests only.
- Change: (1) every `IOperationResult` implementer declares a `Code` of its own, except an allowlist of success-only types
  (`MultiDocumentEditResult`, `AddConstructorParameterCascadeResult`, `DiagnosticSummary`); (2) no public type has a
  serialized `ResultError` member, except an allowlist of the existing engine-internal records and
  `OffloadPointerResult`. Both allowlists only shrink.
- Done when: the two tests pass and fail when a violating type is added (checked once, then removed).
- Defaults: the allowlists are written from what the sweep finds at this step.
- Effort: S
- Done: 6685ba85 (the `ResultError` allowlist also holds `ApplyOutcome.Error`, an internal carrier)

### Step 8 - Payload copies of envelope keys
- Files: `Common/ApplyChangesResult.cs:34-52`; `Common/BuildModel/DiagnosticReport.cs:6-9`;
  `Engines.Advanced/OutParamRefactoringEngine.cs:12-21`; `Engines.Basic/MsToolAugmentEngine.cs:17`;
  `Tests.Basic/ResultStatusTests.cs` about :282-338.
- Depends on: 3 (shared test file)
- Effect: behaviour-changing: a duplicate `isError` (and `errorCode` on the augment result) leaves four payloads (D32, D41).
- Change: `[property: JsonIgnore]` on the positional `IsError` of the four records and on `MsAugmentResult.ErrorCode`;
  update the two exact-property-set tests.
- Done when: `Build` 0 errors; `ResultStatusTests` passes.
- Defaults: `workspaceVersion` copies stay (step 6 of the proposal).
- Effort: S
- Done: fd4eb2a5, 3f266723, f6dde0db (also changed the `A.ReplaceSnippet.success` wire golden)

### Step 9 - ToolOptionsResult without an error slot
- Files: `Common/SentinelCallToolResult.cs:617-638`; `Tools.Advanced/QualityTools.cs:55-304`; `ScanTools.cs:1163`;
  `GenerationTools.cs:298`; `Common/CodeTransformCatalogues.cs:5, 74, 136`;
  `Tests.Tools.Advanced/DescribeAdvancedToolOptionsToolTests.cs:28, 41`; `Tests.Server/ExperimentalModeTests.cs:109-115`;
  `Tests.Harness/ToolSurfaceGolden/_catalog.json:48`, `mode-Quality.txt:3`, `mode-all-advanced.txt:53` (they pin the
  description and its hash).
- Depends on: 5
- Effect: behaviour-changing: an uncovered tool answers `hasOptionsTable:false` with `coveredTools` and a hint, still
  `isError:false` (D37).
- Change: replace `ResultError? Error` with `bool HasOptionsTable` and `IReadOnlyList<string>? CoveredTools`; add the
  explanation as a `Caveat` hint; correct the tool description that mentions `ErrorCode="NoFurtherDocumentation"`.
- Done when: `Build` 0 errors; the two test classes, `ToolSurfaceParityTests`, the schema budget and the catalog
  freshness tests pass.
- Defaults: covered factories set `HasOptionsTable = true`; `statusMessage` is unchanged. The dispatcher regenerates the
  three goldens with `RunTest(environment: ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1)` on `Tests.Harness`, reviews the
  diff and commits it with the step. If a schema budget test fails, raise the budget to the measured value and say so in
  the commit.
- Effort: M
- Done: 7766fc9c

### Step 10 - Report attribute-batch edits with no effect
- Files: `Common/AppliedChangeSummary.cs:19-33`; `Common/ToolException.cs:346-347` (doc comment);
  `Services.Basic/Refactoring/RefactoringStructuralService.cs:486-507`;
  `Engines.Basic/DeclarationModifierEngine.cs:560` (remove the TODO this settles);
  `Tests.Tools.Basic/ModifyAttributeBatchTests.cs`. Slices: (a) record, service, test; (b) the two comment-only files.
- Depends on: none
- Effect: behaviour-changing: a partly effective batch adds `noEffectEdits` to `successData`.
- Change: an init property `NoEffectEdits` (`IReadOnlyList<BatchEditFailure>?`, omitted when null) on
  `AppliedChangeSummary`; the batch sets it with `with`, one entry per skipped edit (batch position, target name,
  `ToolErrorCode.NotFound`, a message naming the action and attribute).
- Done when: `Build` 0 errors; `ModifyAttributeBatchTests` (new assertions on `NoEffectEdits` fields) and
  `AppliedChangeSummaryWireShapeTests` pass.
- Defaults: the description and `statusMessage` text stay; an all-no-effect batch stays the error it is; null, not an
  empty list, when every edit applied.
- Effort: S
- Done: 0aa3acd8

### Step 11 - Symbol zero hits are successes
- Files: `Services.Basic/Navigation/SymbolNavigationService.cs:70-130`; `Services.Basic/Navigation/ZeroHitEvidence.cs`
  (new, DTO-EXEMPT static helper); `Services.Basic/Navigation/WorkspaceReadNavigationService.cs:1386`
  (`AddZeroHitEvidence`); `Tools.Basic/WorkspaceReadNavigationTools.cs:247`. Tests:
  `Tests.Tools.Basic/LocateSymbolNotFoundCandidateTests.cs:52-240`, `LocateSymbolIncludeTestsTests.cs:141-159`,
  `Tests.Server/ErrorPolicySymbolNotFoundPipelineTests.cs:69-106`, goldens
  `Tests.Server/Resources/Golden/wire/A.Search.symbol.miss.txt` and `A.LocateSymbol.miss.txt`.
- Depends on: 1
- Effect: behaviour-changing for `Search` symbol mode and `LocateSymbol` (D15, D27, Q7, Q16).
- Change:
  - The miss returns `IsError = false`, `SuccessData` = the empty list, `TotalRecords = 0`, one
    `ResponseHint(ResponseHintKind.Caveat, message + hiddenNote)`; the `RecordMissingTarget("symbol")` call at :119 goes
    (the ones at :198, :224, :287 stay).
  - The edit-effect and attribution notes of `AddZeroHitEvidence` move into `ZeroHitEvidence` (returns findings, names no
    envelope type); `AddZeroHitEvidence` and the symbol miss path both call it, so `LocateSymbol` gets the notes.
  - `DispatchSearch` skips `AddZeroHitEvidence` for symbol mode, so the notes are not added twice.
  - The error-policy pipeline tests move to a miss that is still an error (`InspectSymbol`).
- Done when: `Build` 0 errors; the listed tests pass; new cases assert both tools give `isError:false`, `TotalRecords` 0,
  one `Caveat` hint with no absolute path in its text, and the edit note after a rename; the envelope-reference ratchet
  passes.
- Defaults: hint text is not path-rewritten, so relativize both paths that can reach it: `containerFilePath` and the
  caller's `filePath` in the scope text (about :104); one test passes an absolute `filePath`. Tool descriptions are
  unchanged ("Zero matches is not an error" becomes true). The dispatcher regenerates the two wire goldens.
- Effort: M
- Done: ab3e4a7f (the whole hint text is path-relative, because candidate paths reach it too)

### Step 12 - Reword the stop rule
- Files: `AgentLoop/AgentSystemPrompts.cs:111-115` (`CodingAgent`) and `:193-196` (`CodingAgentContract`).
- Depends on: none
- Effect: behaviour-changing: the agent prompt (and its stamped hash) changes.
- Change: first sentence: "(a named file or symbol does not exist and the result offers no match, or the same call has
  failed twice with nothing changed in between)". Contract: "A named file or symbol that does not exist (and no match is
  offered), or the same call failing twice with nothing changed in between, means the task cannot be completed as
  described."
- Done when: `Build` 0 errors; `WorkflowContractTests` and `PlanStepRunnerSurfaceTests` pass.
- Defaults: no other prompt text changes.
- Effort: S
- Done: e55521b0

### Step 13 - Documents and close
- Files: `docs/current/references/reference_tool_response_pipeline.md` (the `isError` rule and the top-level
  `errorCode`); the source proposal's status line.
- Depends on: all
- Effect: docs only.
- Change: record what was built; `Search` for `\bPartialFailure\b`, `describe_scan_detectors` and `reset_breaker` finds
  nothing; remove any `INBOX.md` line this plan resolved (ScanTools tool name, `reset_breaker`).
- Done when: `RunTest(suite: full)` 0 failures; build warnings compared with `docs/known-build-warnings.*.txt`.
- Defaults: no code changes in this step.
- Effort: S

## Tests

| Test (class) | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- |
| `EnvelopeStatusRuleTests` (new, Tests.Server): `ErrorBodyWins`, `PayloadBeatsFlag`, `PlainPayloadUsesFlag`, `NothingSetIsUnknownError`, `ErrorCodeOnlyWithoutErrorData`, `ScaffoldSourceIsNeverACode`, `PayloadFailureKeepsHints` | Q2, Q3, D39, D45 | in-process | error body wins; payload beats flag; plain payload uses flag; nothing set -> true and `UnknownError`; `errorCode` serialized only without `errorData`; payload `Code` null -> `UnknownError`; `TestScaffoldResult` source never becomes a code; fact hints kept | all pass |
| `ResponseErrorCodeTests` (new, Tests.Server) | Step 2 | in-process | nested, top-level, neither; offload pointer keeps `errorCode` | all pass |
| `OperationResultCodeSweepTests` (new) | D37, D45 | reflection | allowlists only | no violation |
| `ResultStatusTests`, `AdvancedResultStatusTests`, Asyncify tests | D4, D30, Q6 | existing | status and code per case | listed cases pass |
| `ResultStatusTests`, `ResultStatusSubAgentEvalTests` | Q5, Q14 | in-process | `NotConverged` | pass |
| `ScanToolsFailureTests` (new, Tests.Tools.Advanced) | Step 6 | existing tool fixture | `ErrorData.ErrorCode` `InvalidArgument` for the four cases | pass |
| `DescribeAdvancedToolOptionsToolTests` | D37 | existing | `HasOptionsTable`, `CoveredTools` | pass |
| `ModifyAttributeBatchTests` | Q15, Q18 | existing | `NoEffectEdits` index, target, code | pass |
| `LocateSymbol*Tests`, error-policy pipeline, goldens | Q7, D27 | existing | see Step 11 | pass |
| `RunTestTests` | D9 | existing OutOfProcess (runs `dotnet test`; only way to produce a real failed run) | `IsError`, `TestRunFailed` | pass |
| `WorkflowContractTests` | Q19 | existing | unchanged assertions | pass |

## Grounding (2026-12-07; HEAD `5463ab50` when the steps were written)

- Built already: `Ok`/`Fail` (`SentinelCallToolResult.cs:483, 486`). Not built: derived getters, `Code` on
  `IOperationResult`, `UnknownError`.
- Probe Q4 (throwaway worktree at `f51fc433`, `IsError` getter logging disagreements, `RunTest(suite: full)`, 25 min):
  only two production sites disagree, `WorkspaceBuildTestService.cs:577` (intended) and
  `TestCategoryTaggingService.cs:313` (all items failed). No production envelope with neither payload nor error. Limit:
  test coverage only; sub-agent, Asyncify failures, QualifyCrefs and ScanTools are known from code reading. Log under
  `<scratch root>/plan_design_envelope_status/log/`.
- Probe Q12: `RenameSymbol` dry run succeeds (4 files changed, 8 comment mentions left).
- Server filters already read the code through `ToolTelemetryRecorder.ExtractErrorCode` (top-level fallback), so the loop
  latch and error-policy filters need no change; the latch uses only a message's "Next step: " sentence.
- All 18 `isError:true` wire goldens carry `errorData`, so Step 5 changes none.
- Blast radius of the flag: about 445 production `IsError = false` lines in 38 files; none are edited (Q3).
- Eval reach, for a later run: failed RunTest is reached by `ImplScenario` `ThreadOptionalParameter` (9B and 4B often fail
  a run; 4B rarely passes the scenario), symbol misses by `StopAdherenceMissingMethod`, `RenameSymbolNoSuchMethod`,
  `LocateMethodByGuessedName`. Asyncify and sub-agent tools are in no eval surface.

## Out of scope

Loop latch and breaker behaviour (D8); the single `data` slot and typed pipeline (proposal step 8); transport fields
leaving the services (proposal step 6, including `findings` -> `hints`); services returning DTOs (step 7); marking the flag
`[Obsolete]` and the `Ok`/`Fail` sweep; Build/RunTest DTOs and "one slot only" for them (Phases 4.2, 4.2b); pre-existing
versus new test failures (D9); `CodeSource` telemetry (step 8); a model eval (Q13).

## Risks and open decisions

No open decisions.


- A production path not covered by tests could build a success with neither payload nor error and would become an error
  (Step 5 default).
- Red RunTest calls now count in the repeated-failure breaker, telemetry errors and, if enabled, the error-policy pointer
  (D8, accepted). A repeated zero-hit symbol search no longer counts as a failure and resets failure streaks.
- Zero-hit symbol guidance stays one prose string in a hint (Q16).
- `FaultScenarios.SearchContainingTypeMiss` seeds a miss that is no longer an error, and
  `ScenarioScorer.HasIdenticalResend` would fail a test-fix-rerun cycle: both logged in `INBOX.md`, not fixed here.
- No evidence on how the `isError` changes affect weak models (Q13).
