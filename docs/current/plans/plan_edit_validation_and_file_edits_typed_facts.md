# Plan: Edit validation and file edits report typed facts and typed exceptions

**Status:** DRAFT 2026-12-19. plan-design phase 4: 5 of 8 questions open.

**Part of:** [roadmap: layering and project splits](plan_roadmap_layering_and_project_splits.md), Phase 5, area plan 2 (Edit validation and file edits).

## Problem

The roadmap's area plan 2 row says "32 hint lines, 45 `ResultErrorException`" and names no files. Grounding on 2026-12-19
(HEAD b3894f6a7) found:

- the 45 `new ResultErrorException` sites are exactly `Services.Basic/FileEdits`: `WholeFileWriteService` 21,
  `WorkspaceFileEditService` 21, `MoveFileCopyAndObsolete` 3, all passing on an error another call produced; about 21 more throws are
  built target-typed (`new(new ResultError...)`: `MoveFileError`, `Refuse`) and the ratchet cannot see them;
- the hint lines are `WorkspaceFileEditService` 12, `WholeFileWriteService` 4, `TypeDeclarationEditGuard` 3, `MemberSourcePaging` 2 and
  `EditImpactAnalyzer` 7, plus 10 more in `CompilerErrorLookupHelper` (4), `WriteToolAdviceHelper` (4), `ValidateAndApplyService` (1) and
  `CallBindingCheck` (1) that no row counts;
- `ActiveToolSurface?` and `isToolActive` are parameters of `EditImpactGate` (14 files, 4 Advanced or Experimental),
  `CompilerErrorLookupHelper` (12 callers, 6 in areas 3, 4 and 7), `ValidationRejectionDescriber`, `TypeDeclarationEditGuard` and
  `WriteToolAdviceHelper`;
- wire fields name tools: `ImpactVerdict.SuggestedTool`, `.NextStep`, and the rejection's `Next step:` line that `ToolLoopLatch`
  re-reads through `NextStepText.Extract`;
- no ratchet covers `ToolCallHint` or callable checks in `Engines.*` or `Common`.

## Original intent

Confirmed by the owner 2026-12-19. Only the owner changes this section.

- **Goal:** the edit-validation and file-edit engines and services report typed facts and typed exceptions. They never name a tool
  or take a callable check. `RoslynSentinel.Rendering` writes the next steps.
- **Non-goals:** the other Phase 5 areas (member edits, move/signature/rename, type files, Advanced engines); splitting
  `WorkspaceFileEditService` or `WholeFileWriteService`; `AppliedChangeSummary` (Phase 6); the `BlockReason` ratchet and the
  compile-gate report mode (separate TODO.md items).
- **Hard requirements:** the same information reaches the caller (error code, verdict facts, next steps; wording is free); no extra
  round trip for a strong caller; every refusal keeps a verified one-call retry or a block reason; each step builds.
- **Why:** Phase 6 waits for Phase 5.
- **Done means:** the scope files have no `ToolCallHint`, no callable check and no `ResultErrorException`; the three ratchet
  baselines shrink; a new engine and `Common` tool-name ratchet holds what is left.
- **Parent target state:** [roadmap "Target state"](plan_roadmap_layering_and_project_splits.md): engines and services are a library
  that knows nothing about tools; only `Rendering` turns facts into tool calls and advice.

## Decision

Owner:
- 2026-12-19, Q1 (option B): scope is the whole edit-validation text: the five `Services.Basic/FileEdits` files, `EditImpactAnalyzer`,
  `EditImpactGate` and its plumbing, `CompilerErrorLookupHelper`, `WriteToolAdviceHelper`, `ValidateAndApplyService`,
  `CallBindingCheck`. Why: every file belongs to edit validation or file edits, and a smaller scope leaves the surface plumbing
  half-removed. `CompilerErrorLookupHelper` leaves area 6's list; about 6 call sites in areas 3, 4 and 7 lose a parameter.
- 2026-12-19, Q2: one plan. Why: the services consume the gate, so neither half is useful alone.

Designer defaults (2026-12-19; the owner may overrule):
- The target-typed throws convert with the 45, and the `ResultErrorException` ratchet counts target-typed `new(` from then on.
- `WorkspaceFileEditService` (2417 lines) is not split first (roadmap rule); the conversion removes text there.
- The hand-set carriers (`BatchRouteHint`, `ExistingFileEditToolHints`, `ResponseHint(DoNotRepeat...)`, `MoveFact.Detail`) become
  typed facts.
- A shrink-only tool-name ratchet for `Engines.*` and `Common` is added at the end, as the earlier area plans did.

## Current design

Scope fixed (Q1 B). Open: how the verdict wire fields change (Q3), the `ToolErrorMapper` sites (Q4), the `WriteToolAdviceHelper`
design (Q5), the per-site fact mapping (Q6), the ratchet shape (Q7), tool probes (Q8).

## Execution rules

To be written in phase 7.

## Steps

To be written in phase 7.

## Out of scope

- Areas 3 to 8 of the roadmap table; `AppliedChangeSummary` (Phase 6); class splits; `BlockReason` ratchet and compile-gate report
  mode (TODO.md:37, :41); `proposal_cs0138_lookup_helper`.

## Investigation notes (engine side, 2026-12-19, explore-tier2 report; service side still pending)

Q3 wire fields:
- `ImpactVerdict.SuggestedTool` / `.NextStep` are built in `EditImpactAnalyzer.BuildVerdicts` (:610-657, `SuggestedToolFor` :665-680,
  `NextStepFor` :756). Wire path `errorData.structuredDetail[0].verdicts[i].suggestedTool|nextStep`. `NextStepLine` is read only by tests.
- The `Next step:` line is the first line of `EditImpactResult.Text` (:492) and travels in `ResultError.Message`
  (`EditImpactGate.RejectionAsync` :169, `ValidateAndApplyService.BuildValidationRejectionAsync`,
  `WorkspaceFileEditService.ComposeCompileRejectionAsync` :1337-1353).
- Consumers of the message line: `ToolLoopLatch.RecordOutcome` (:125, via `NextStepText.Extract`, quoted verbatim by `BuildRefusal`,
  dropped when it names the latched tool), `LoopAssist` (:149, :259; `StripPlaceholderReason` keys on `reason: "<why you call this>"`),
  `scripts/Get-RunDigest.ps1:147-152`; verdict consumers `Get-RunDigest.ps1:167-175`, fixtures
  (`digest-guidance.transcript.json`, `stale-caller-edit-after-rename.json`), `Tests.Harness/AgentToolErrorAssertions.cs:49-52` (wording).
- Proposed typed form: one `EditNextStep(SymbolChange Change, int UseFileCount, ..., SymbolHandle? Handle, bool SignatureToolsFit,
  AlsoRenamed)` fact on the verdict (`[JsonIgnore] NextStepFact`); `ImpactVerdictRendering.Fill` plus a `FactRenderer<EditNextStep>` in
  Rendering fill `suggestedTool` and `nextStep` (hook beside `CallToolFailureHandler.RenderCandidateRows` :138 and
  `RenderingResultMarshaller.WithRenderedCandidates` :81; `WithStructuredDetail` exists). Both fields stay on the wire (nextStep is per
  verdict; the digest and evals read it). Recommended for the message line: fact on `ResultError.Facts`, rendered at the boundary into
  `errorData.message` via a new `IErrorItemsEnvelope.WithErrorMessage` (thrown path: `error with { Message = .. }`); wire identical,
  latch, `LoopAssist` and digest untouched. Alternative: move the line to `hints` and change the three readers. Needs new `*CallArgs`
  (RenameSymbol, ChangeSignature, MethodSignature, ChangeAccessibility, ReplaceSnippet, DeleteFile, WriteFile) in `Tools.Basic`.
  Unverified: `ToolGuidanceCollector` double count if both `RecordGuidance` and `CallBuilder.Format` run.
- `RenameLifter.cs:61` hardcodes `"RenameSymbol"` (experimental lift); the renderer derives it from the verdict kind.

Plumbing (C): 17 product sites pass `isToolActive` to `CompilerErrorLookupHelper.DescribeAsync` (in scope: `MoveFileCopyAndObsolete:88`,
WFWS 5, WFES 3; area 3/4: `CoreRefactoringService` 2, `RefactoringExtractionDocsService`, `RefactoringSignatureService`,
`RefactoringStructuralService`; Advanced/Experimental: `AdvancedRefactoringService:80`, `GenerationTools:77`, `CodeTransformTools:626`,
`MigrationMetaTools:78`). Removing an argument does not shrink the baselines: the ratchet counts the identifiers `ToolCallHint` and
`ActiveToolSurface`, so the dead field and constructor type must go too. Advanced/Experimental default: remove the argument, leave the
dead field with a `// TODO:`. `RefactoringStructuralService` still uses the surface at :924 and :988 (area 3). `DescribeAsync` returns
`string`; a fact set needs a `CompilerErrorText(string, Facts)` return or a sink (touches all 17 callers).

Q6 engine-side mapping (existing fact reuse): `CallBindingCheck.cs:548` -> `ReadTargetHint` (5 throw sites in areas 3/4 engines carry it
through `SentinelException.Facts`); `CompilerErrorLookupHelper:1213` -> `ReadTargetHint`. New facts: `MissingMethodHint`
(:739, `newMemberSource` unknowable, placeholder), `ExtensionLookupHint` (:845), `SupersededFileHint` (:1114, :1119, shared with the
analyzer's rename-onto-taken-type case), `ExistingFileNameHint` (`ValidateAndApplyService:101`, `content` unknowable), `EditNextStep`
(analyzer). Calls whose arguments the engine cannot know (ReplaceSnippet batch items, ChangeSignature parameter list) render with
placeholders or as prose; `oldContent`/`newContent`/`batchEdits` prose stays (another tool's parameters, `// TODO:`).

Q5 `WriteToolAdviceHelper`: production reads only `.Sentence` (WFES :1595 single, :2093 batch; `WithAllToolsExposed` is test-only).
Smallest typed design: delete the helper; the service throws its existing `InvalidArgumentException` with
`Facts = [new OversizedEditHint(Shape, RejectedTool)]` (one `IEngineHint` in Common); `OversizedEditHintRenderer` in Rendering holds the
clause order and the surface policy through `RenderContext.IsCallable` (testable with a lambda); `CallableSnippetTool()`
(WFES :100-108) moves into the renderer. Open for the owner: do the name-only clauses (RenameSymbol/ChangeSignature/ExtractMethod,
ApplyDiff) stay as `Caveat` prose in Rendering, or drop per navigation plan Q3? Tests: `WriteToolAdviceHelperTests` (15) move to renderer
tests; `ClaudeLeanModeTests:324-361, 398-408` keep a real-surface check; `ReplaceSnippetSizeGuardTests:131` asserts on hints.

Q7 ratchet: `ServiceToolNameRatchetTests` scans `Services.*` for the identifiers `ToolCallHint`/`ActiveToolSurface`
(baseline `docs/known-service-tool-names.txt`, Total 91; refresh with `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`). Cheapest
extension: sibling test class widening to `Engines.*`, `Common`, `Git`, new baseline file, extra identifiers `isToolActive`/`isCallable`
and `Func<string,bool>` parameters. Approximate starting baseline about 135 `ToolCallHint`/`ActiveToolSurface` uses (`Engines.Basic` 109
`ToolCallHint`, most outside this plan; `Common` 16, 4 of them `AppliedChangeSummary`). `ToolLoopLatch.ReadTools` (:40) is a string
list the ratchet cannot see.

## Investigation notes (service side, 2026-12-19, explore-tier2 report)

WFES = `WorkspaceFileEditService`, WFWS = `WholeFileWriteService`, MFCO = `MoveFileCopyAndObsolete`, TDEG = `TypeDeclarationEditGuard`,
MSP = `MemberSourcePaging`. Line numbers are anchors at b3894f6a7; member names are authoritative.

Q6 exception shapes (45 explicit sites = WFWS 21, WFES 21, MFCO 3; plus 21 target-typed: `MoveFileError` WFWS:696 x10, `Refuse`
WFES:1742 x11):
1. `WriteRefusal.TryMap` rethrow, 10 sites (WFWS:100, 164, 1217, 1326, 1423; WFES:370, 488, 1392, 1419, 2394) -> `throw
   WriteRefusal.ToException(refusal)` (`EditRefusedException` keeping code, `StructuredDetail`, `Facts`).
2. Compile rejection from `EditImpactGate.RejectionAsync`, 6 sites (WFWS:113, 1228, 1337, 1434; WFES:492, 2397) and 3 locally composed
   (`ComposeCompileRejectionAsync` WFES:1328-1357; sites :1438, 1696, 2306) -> `throw WriteRefusal.ToException(...)` or
   `EditRefusedException(ValidationFailed, msg) { StructuredDetail, Facts }`. Lossless: the gate sets only code, message and
   `StructuredDetail` (the `EditImpactDetail` verdicts); `ToolErrorDetail.ToResultError` copies them back.
3. `ToolErrorMapper` catch rewrap, 9 sites (WFWS:126, 174, 471, 1278, 1349, 1446; WFES:1712, 1917, 2326) -> delete the catch (Q4 below).
4. `DocumentLookupResult.ToResultError`, 4 sites (WFWS:1313, 1410; WFES:1608, 1780) -> `NotFoundException(msg, MissingTargetKinds.File,
   path) { Facts }` or `AmbiguousTargetException`. Use kind `File`, not `Document` (the `GetDocumentOrThrow` kind).
5. Path-resolution ternary, 3 sites (WFWS:1391; WFES:1559, 2342) -> `SolutionNotLoadedException { Facts = SolutionNotLoadedMessage.FactsFor
   (LoadState) }` or `InvalidArgumentException` (ApplyDiff WFWS ~:1262 is the precedent).
6. `InvertedRangeError`, 2 sites (WFES:745, 879) -> `InvalidArgumentException`. `ResolveEditTargetAsync` WFES:1045 ->
   `TargetIneligibleException` (excluded) or `EditRefusedException(WorkspaceStale) { Facts = [WorkspaceReloadHint] }`.
7. Batch aggregate WFES:2285 -> `new EditRefusedException(errorCode, BatchFailureMessage.Compose(...)) { StructuredDetail =
   snippetMisses (when any), Facts = batchFacts }`; wire unchanged (there is no per-edit result row; one aggregate throw).
8. Pass-ons of a finished `ResultError` that carries `Detail` and `OtherData`: `apply.Error` (MoveFile/copyAndObsolete; WFWS:402 or
   :466, MFCO:99), 2 sites. `WriteRefusal.ToException` would lose both. Default: add `Detail`/`OtherData` inits to
   `EditRefusedException` and copy them in `ToolErrorDetail.ToResultError`; cheapest fallback: keep those 2 sites with a `// TODO:`.
9. `MoveSetRefusedException` catch (WFWS :466 or :402): already an `EditRefusedException` -> `throw;`. `ComposeNamespaceUpdateAsync`
   error (WFWS:362) and MFCO engine refusals (:60, :66) need a small code-to-family helper (3 sites).
10. Target-typed: `MoveFileError` calls -> 9 `InvalidArgumentException`, WFWS:274 `SolutionNotLoadedException { Facts }`; `Refuse` ->
    8 `InvalidArgumentException`, :1773 `SolutionNotLoadedException { Facts }`, :1881 `TargetIneligibleException`, :1832
    `AmbiguousTargetException` or `NotFoundException(msg, MissingTargetKinds.Snippet)` by `anchorProblems[0].Code`.
- Not pinned: which of WFWS:402 and :466 is which.

Q4 `ToolErrorMapper`: the 9 catches (`catch (Exception ex) when (ex is not SentinelException)`) can be deleted; `ToolFailureMapping.Map`
in `Server.Advanced` (the `DelegatingAIFunction`) maps the same way with the tool name as label and logs. Accepted wire change: the
label loses the `for '<path>'` suffix and the service-side log line goes. `plan_tool_boundary_design` (APPROVED 2026-12-17, Q5 option A)
deletes `ToolErrorMapper` once the 37 passed-on sites convert in Phase 5, so converting these 9 is part of that plan, not a conflict;
the mapper stays for other users (`RefactoringStructuralService` 4, `QualifyCrefsService`, `RefactoringSignatureService`,
`Services.Advanced` about 19, `Tools.Experimental` 11). `EditSnippetsTools` (experiment arm) is unaffected.

Q6 hint inventory (service side; new facts in bold intent, existing reused):
- WFES:94-96 `BatchRouteHint()` (via `ValidateAndApplyHelper.DescribeUntouchedFileErrors`, Common) -> new `BatchEditHint` (no args; the
  `batchEdits` JSON is not buildable) or drop.
- WFES:103-118 `ExistingFileEditToolHints()` (use :2351) -> new `ExistingFileEditHint(FilePath)`.
- WFES:1595, :2093 `_writeAdvice.AdviseForOversizedEdit` -> `OversizedEditHint(Shape)` (see Q5 note).
- WFES:413 -> new `OperationDetailHint(ChangeId)`; WFES:615, 687, 689 -> `ReadTargetHint` + `OperationDetailHint` (helpers return message
  plus facts); WFES:818 guard "use GetFileOutline/Search" (no args) -> drop.
- WFES:984-997 `DescribeEmptyFile` (:1626, :1787) -> new `EmptyFileHint(FilePath)`; drop the UndoChange sentence.
- WFES:1469 success "Call UndoChange to revert" -> new `UndoChangeHint(ChangeId)` on `OtherDataItem.Fact`.
- WFES:2363 `Member(addMember)` for `.cs` without typeKind -> plain wording; WFES:1223, :1159-1181 `WithLiftFinding` /
  `suggestedTool=` text -> belongs to the gate step (verdict `SuggestedTool`).
- WFWS:236 "Did you mean ... DeleteFile(filePath: X)" -> `RetryInputsHint(Set = {filePath: candidate})`, cap 3; WFWS:240-242 Search hint
  -> drop (the mapper adds `TargetNotFoundHint`); WFWS:461-463 Search hint -> drop or `FileNotFoundHint`; WFWS:642 "then
  ChangeNamespace()" -> plain sentence; `MoveFact.Detail` (WFWS:727-760, 925-930) has no tool names.
- TDEG:25-59 `DescribeNoTypeLeft` (callers WFWS:1078; WFES:1665, 1878, 2251) -> new `NoTypeLeftHint(FilePath, TypeNames)`; the method
  returns message plus facts and loses its `ActiveToolSurface` parameter. `DescribeMovedToGlobalNamespace` has no hints.
- MSP:57 `GetLargeResult` -> drop (no `resultId`); MSP:70 `LongLineItem` `ReadFile` continuation -> `ReadTargetHint(FilePath, next
  start, end)` on `OtherDataItem.Fact` (callers WFES:792, `WorkspaceReadNavigationService:425, 482`, MSP:49).
- MFCO:48, 88-89: plumbing removal only.
- Calls the service cannot build (placeholder, prose or drop): `Member`, `ChangeNamespace`, `UndoChange` with no changeId,
  `GetLargeResult`, `Search`, the `batchEdits` JSON.

Constructors and DI: WFES ctor (WFES:120) takes `WriteToolAdviceHelper` (mandatory) and `ActiveToolSurface?`; production `new` only at
`Tools.Basic/WorkspaceTools.cs:86`. `WriteToolAdviceHelper` DI: `Server.Advanced/ServiceRegistrationExtensionsBasic.cs:399`, default
`ToolServiceCollectionExtensionsBasic.cs:41`, service `TryAddSingleton` :52. WFWS ctor (WFWS:44) takes `ActiveToolSurface?`; production
`new` only at `WholeFileWriteTools.cs:31`. Tests: 9 direct `new WorkspaceFileEditService(` (`UndoChangeConcurrentEditTests` 6,
`EditEffectSliceFourTests`, `ReplaceRangeTests`, `SemanticFindReplaceConstructionTests`), about 13 `WithAllToolsExposed()` sites, rest
through `TestTools` helpers (`Tests.Support.Basic/TestTools.cs:68, 75, 87, 141`; about 207 call-site matches in 74 files), so a
helper-side ctor change is cheap.

Tests (files and calls only; code-vs-text split unverified): direct callers `Tests` 10 files / 84 calls, `Tests.Tools.Basic` 34 / 267,
`Tests.Services.Basic` 6 / 29, `Tests.Server` 3 / 8. Static helpers pinned: `BuildFileNotFoundError` (`FileNotFoundDeclaringTypeTests`,
`CallableToolHintTests:96`), `MoveFileCopyAndObsolete.WithDiskBomsAsync` (`ChangeNamespaceCoreTests:25`), `MemberSourcePagingTests`. Text
pins in `docs/known-long-message-pins.txt` (top: `ReplaceSnippetBatchTests` 40, `ReplaceRangeTests` 39, `EditImpactSpanAttributionTests` 34,
`ReplaceSnippetRenameLiftTests` 33); specific: `UndoChangeConcurrentEditTests:145`, `DeleteFileMissTests` ("Did you mean '",
"to find the right path"), `ReplaceSnippetNoTypeLeftGuardTests` ("no type declaration", "To delete the file"). New-fact render tests
live in `Tests.Server` (`FileToolHintRenderingTests`, `RefusalRetryCallRenderingTests`, `SnippetHintReachesResponseTests`). Ratchets
that apply: `ResultErrorExceptionRatchetTests`, `ServiceToolNameRatchetTests`, `MessageTextRatchetTests`, `FactRendererCoverageTests`,
`FullSurfaceHintTests`, `SharedFactSurfaceTests`. Not inspected: wire goldens under `Tests.Server/Resources/Golden/wire`.

Low-likelihood edges (cheapest safe): `apply.Error` Detail/OtherData loss (see shape 8); re-raise copies near WFES ~1650-1656 drop
`Trace` and `AttachedDetail` (leave); `CoreRefactoringService.cs:776` catches `ResultErrorException or TargetIneligibleException`
(untraced; leave); Advanced/Experimental gate callers keep the `ActiveToolSurface?` field with a `// TODO:`; cancel/timeout labels lose
the path suffix (accept).

## Risks and open decisions

Classes: I investigation, P probe, D owner decision, M implementer default.

Resume point (2026-12-19, wrapup): both investigations are recorded above (Q4, Q6 and the Q5 and Q7 inputs are done). Still open:
Q3 (owner: how the `Next step:` message line is produced; recommended: fact on `ResultError.Facts` rendered into `errorData.message`),
Q5 (owner: do the name-only clauses of `WriteToolAdviceHelper` stay as prose in Rendering or drop), Q7 (implementer default: sibling
ratchet), Q8 (probes). Then design review (phase 5), tests (phase 6), plan (phase 7), readiness gate (phase 8). Not yet examined: wire
goldens, and the `ImpactVerdict.SuggestedTool` text in `WorkspaceFileEditService.WithLiftFinding` (:1223).

- Q3 (I, then D): `ImpactVerdict.SuggestedTool`, `.NextStep`, `EditImpactResult.NextStepLine` and the `Next step:` line read by
  `ToolLoopLatch` (`NextStepText.Extract`): how each becomes a typed fact with Rendering writing the wire value.
- Q4 (I): the 9 `ToolErrorMapper.ToResultError(ex, ...)` catch sites; interplay with
  [plan_tool_boundary_design](plan_tool_boundary_design.md) (deletes `ToolErrorMapper` once the passed-on sites convert).
- Q5 (I): `WriteToolAdviceHelper` (`Common`, `IsExposed`, `EscapeHatchToolNames`, 4 hint lines): what the typed form is.
- Q6 (I): per-site mapping of every hint line, bare tool name and throw in scope to an existing or new fact / exception type.
- Q7 (M): shape of the engine and `Common` ratchet and which baselines the plan shrinks.
- Q8 (P): tool probes: `ChangeSignature` parameter removal across the callers, `ReplaceSnippet` batches, any `MoveFile`.
