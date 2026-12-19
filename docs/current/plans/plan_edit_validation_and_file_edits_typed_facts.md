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

## Risks and open decisions

Classes: I investigation, P probe, D owner decision, M implementer default.

Resume point (2026-12-19, wrapup): engine-side investigation recorded above; the service-side investigation (exception-site mapping,
`ToolErrorMapper` vs `plan_tool_boundary_design`, service hint inventory, test pins) was still running and its result may be lost:
re-dispatch it (brief: Q4, Q6 service half, sections A to E of the draft brief in the Status history) if no result is recorded here.
Next: settle Q3 (owner: message-line route), Q5 (owner: name-only clauses), then probes (Q8), design review (phase 5), tests (phase 6).

- Q3 (I, then D): `ImpactVerdict.SuggestedTool`, `.NextStep`, `EditImpactResult.NextStepLine` and the `Next step:` line read by
  `ToolLoopLatch` (`NextStepText.Extract`): how each becomes a typed fact with Rendering writing the wire value.
- Q4 (I): the 9 `ToolErrorMapper.ToResultError(ex, ...)` catch sites; interplay with
  [plan_tool_boundary_design](plan_tool_boundary_design.md) (deletes `ToolErrorMapper` once the passed-on sites convert).
- Q5 (I): `WriteToolAdviceHelper` (`Common`, `IsExposed`, `EscapeHatchToolNames`, 4 hint lines): what the typed form is.
- Q6 (I): per-site mapping of every hint line, bare tool name and throw in scope to an existing or new fact / exception type.
- Q7 (M): shape of the engine and `Common` ratchet and which baselines the plan shrinks.
- Q8 (P): tool probes: `ChangeSignature` parameter removal across the callers, `ReplaceSnippet` batches, any `MoveFile`.
