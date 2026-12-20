# Plan: Edit validation and file edits report typed facts and typed exceptions

**Status:** IMPLEMENTED 2026-12-19. 0b6971144, f8fe6c459, 6584356cb, 84865da7c, 95e703a55, bb8b02c75, d2c6c1683, ba87b92e7, 4cf13e634, 693978b47, 27ad4f6b7, e30ace662, a3ba79d0a, e0c52a67e, cc4653831, bdde24bff.

**Part of:** [roadmap: layering and project splits](../plan_roadmap_layering_and_project_splits.md), Phase 5, area plan 2 (Edit validation and file edits).

## Problem

The roadmap's area plan 2 row says "32 hint lines, 45 `ResultErrorException`" and names no files. Grounding on 2026-12-19
(HEAD b3894f6a7) found:

- the 45 `new ResultErrorException` sites are exactly `Services.Basic/FileEdits`: `WholeFileWriteService` 21,
  `WorkspaceFileEditService` 21, `MoveFileCopyAndObsolete` 3, all passing on an error another call produced; about 21 more throws are
  built target-typed (`new(new ResultError...)`: `MoveFileError`, `Refuse`) and the ratchet cannot see them;
- the hint lines are `WorkspaceFileEditService` 12, `WholeFileWriteService` 4, `TypeDeclarationEditGuard` 3, `MemberSourcePaging` 2 and
  `EditImpactAnalyzer` 7, plus 10 more in `CompilerErrorLookupHelper` (4), `WriteToolAdviceHelper` (4), `ValidateAndApplyService` (1) and
  `CallBindingCheck` (1) that no row counts;
- `ActiveToolSurface?` and `isToolActive` are parameters of `EditImpactGate` (12 product files, 4 Advanced or Experimental),
  `CompilerErrorLookupHelper` (17 product call sites, 7 in areas 3, 4 and 7), `ValidationRejectionDescriber`, `TypeDeclarationEditGuard` and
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
- **Parent target state:** [roadmap "Target state"](../plan_roadmap_layering_and_project_splits.md): engines and services are a library
  that knows nothing about tools; only `Rendering` turns facts into tool calls and advice.

## Decision

Owner:
- 2026-12-19, Q10 (option B; refines Q3): the per-verdict wire field `verdicts[i].suggestedTool` is removed and `verdicts[i].nextStep`
  stays as a tool-free sentence written by the engine (a diagnosis and options with no tool name or call). The ready calls are
  `hints`: one `EditNextStep` fact per verdict except `valid`, `lifted` and `liftRejected`, primary first. Why: one route for every converted error; filling the
  fields at the boundary would need the tool surface in two shared handlers and could not reach the success finding. Wire changes
  (listed): `suggestedTool` field gone, `nextStep` loses its tool names and calls, the message loses its `Next step:` first line.
- 2026-12-19, Q3 (option B): the `Next step:` line leaves `errorData.message`; the message carries the diagnosis only and the ready
  call goes in `hints`, like every converted area. The analyzer sets one `EditNextStep` fact per verdict (see Q10 for the verdict
  fields). `LoopLatchFilter.ReadFailure`, `LoopAssist`, `scripts/Get-RunDigest.ps1` (with its test) and two fixtures read the call
  from `hints`. Why: it matches the target state and area 1's precedent, and needs no new envelope member.
- 2026-12-19, Q1 (option B): scope is the whole edit-validation text: the five `Services.Basic/FileEdits` files, `EditImpactAnalyzer`,
  `EditImpactGate` and its plumbing, `CompilerErrorLookupHelper`, `WriteToolAdviceHelper`, `ValidateAndApplyService`,
  `CallBindingCheck`. Why: every file belongs to edit validation or file edits, and a smaller scope leaves the surface plumbing
  half-removed. `CompilerErrorLookupHelper` leaves area 6's list; about 6 call sites in areas 3, 4 and 7 lose a parameter.
- 2026-12-19, Q2: one plan. Why: the services consume the gate, so neither half is useful alone.

Designer defaults (2026-12-19; the owner may overrule):
- The target-typed throws convert with the 45; the syntactic ratchet cannot count target-typed `new(`, so the steps check by search.
- `WorkspaceFileEditService` (2417 lines) is not split first (roadmap rule); the conversion removes text there.
- The hand-set carriers (`BatchRouteHint`, `ExistingFileEditToolHints`, `ResponseHint(DoNotRepeat...)`, `MoveFact.Detail`) become
  typed facts.
- A shrink-only tool-name ratchet for `Engines.*` and `Common` is added at the end, as the earlier area plans did.
- Q9 (probe, 2026-12-19): the loop latch can see `hints`. `BuildCallToolFilterRegistrations`
  (`Server.Advanced/ServiceRegistrationExtensionsBasic.cs:~320`) registers `LoopLatch` outside `ArgumentValidation`, `ToolError` and
  `WorkspaceNotLoaded`; the registration comment says the filter inside it has already mapped thrown errors to text, and
  `CallToolFailureHandler` (inside) renders facts into `hints`. Returned errors are rendered by `RenderingResultMarshaller` at the tool
  boundary, also inside. `LoopLatchFilter.ReadFailure` parses the serialized body, so it reads `hints` once the read key is added.
- Q8 (tool probe, 2026-12-19): `ChangeSignature(dryRun: true, oldSignature: remove)` dropping `isToolActive` (index 4) from
  `CompilerErrorLookupHelper.DescribeAsync` (params: report, symbolNavigationEngine, cancellationToken, editedFilePaths, isToolActive,
  renamedAwayNames, isBatchEdit, solutionRoot) is refused: "the body still uses it at CompilerErrorLookupHelper.cs:250". Design change:
  the body conversion (uses removed, facts set) comes first, then one `ChangeSignature` removes the parameter and the 17 call-site
  arguments. The same order applies to `EditImpactGate.Describer`/`RejectionAsync`/`AnalyzeAsync`, `EditImpactAnalyzer` and
  `TypeDeclarationEditGuard`. `McpToolSearch(showList)`: `ChangeSignature`, `Member`, `ReplaceSnippet`, `ReplaceRange`, `WriteFile`,
  `DeleteFile`, `MoveFile`, `RenameSymbol`, `Search`, `Git`, `Build`, `RunTest` are active at startup; `Declaration`, `ParameterEdit` and
  `ApplyDiff` need `McpToolsetControl(names: [...])`.
- Q4 (investigation, 2026-12-19): the 9 `ToolErrorMapper` catches in WFWS and WFES are deleted; `ToolFailureMapping.Map` in
  `Server.Advanced` maps the same way. Accepted wire change: the label loses the `for '<path>'` suffix and the service-side log line
  goes. Why: the catches are what `plan_tool_boundary_design` Q5 deletes, and the mapper stays for its other users.
- Q5 (follows navigation plan Q3, 2026-12-19): `WriteToolAdviceHelper` is deleted. The service throws its existing
  `InvalidArgumentException` with an `OversizedEditHint(Shape)` fact; a renderer in Rendering keeps only the clauses that are ready
  calls (`Member`, `WriteFile(operation: ReplaceFile)`, the "split into smaller calls" sentence) and drops the name-only clauses
  (RenameSymbol, ChangeSignature, ExtractMethod, ApplyDiff). Why: the owner already decided that advice with no ready call is dropped.
- `EditRefusedException` gains `Detail` and `OtherData` inits that `ToolErrorDetail.ToResultError` copies, so the two `apply.Error`
  pass-ons (MoveFile, copy-and-obsolete) convert without losing the compiler errors and foreign-agent findings.
- `CompilerErrorLookupHelper.DescribeAsync` returns `ValidationFailureText(string Text, IReadOnlyList<IEngineHint> Facts)` and the
  impact describer returns `ImpactDescription` (checklist item 1; see Verification notes); the facts reach `ResultError.Facts` through
  `BuildValidationRejectionAsync`, with impact facts ordered before lookup facts so the first `NextCall` is the redirect.
- The `DeleteFile` miss drops its `Search` sentence (the mapper adds `TargetNotFoundHint`) and caps candidate calls at 3 (the
  navigation plan's candidate cap).
- One `EditNextStep` fact per verdict except `valid`, `lifted` and `liftRejected`, no extra cap (the analyzer's own `MaxVerdicts`, 20, bounds it).
- A code step that changes a contract also updates the tests that stop compiling or assert the old wire (`Build` covers the test
  projects); `test-writer` slices add new test classes only.
- Advanced and Experimental callers of the gate and of `CompilerErrorLookupHelper` lose the argument; their now-dead `ActiveToolSurface?`
  fields and constructor parameters stay with a `// TODO:` (low likelihood; avoids a DI and test cascade).
- Calls the service cannot build (`Member` container and file, `ChangeNamespace`, `UndoChange` without a changeId, `GetLargeResult`,
  the `batchEdits` JSON) render with placeholders where `ToolCallHint.Format` already does, otherwise as plain wording without a tool name.
- 2026-12-19, final direction check: no drift from "Original intent" or the parent's target state. Growth is related and listed under
  "Risks and open decisions". No owner-approved checklist exception.
- 2026-12-19, Readiness (plan-design): independent review clean at 24d88a3e8 (round 1: 6 blocking, 14 minor; round 2: all minor;
  round 3: two minor items settled by the designer, no blocking).

## Current design

Built: typed facts and family exceptions for the five `FileEdits` files and the edit-validation engines; renderers in `Rendering`; the
verdict wire field `suggestedTool` removed and `nextStep` made tool-free (Q10); the ready calls in `hints`; the 9 `ToolErrorMapper` catches deleted; `WriteToolAdviceHelper`
deleted; a shrink-only engine and `Common` tool-name ratchet. Left out: areas 3 to 8, `AppliedChangeSummary`, class splits, the
`BlockReason` ratchet. Exceptions: none.

Placement of new facts (checklist items 3, 4): facts born in an engine live in that engine's project (`EditNextStep` in
`Engines.Basic`; `MissingMethodHint`, `ExtensionLookupHint`, `SupersededFileHint` in `Engines.Core` beside `CompilerErrorLookupHelper`
); facts born in a service live in `Services.Basic/FileEdits` (`OversizedEditHint`, `ExistingFileEditHint`,
`EmptyFileHint`, `UndoChangeHint`, `NoTypeLeftHint`, `OperationDetailHint`, `BatchEditHint`; the `RetryInputsHint` precedent); a
fact set by `Common` code (`ExistingFileNameHint` in `ValidateAndApplyService`) goes in `RoslynSentinel.Common.NotFound` beside
`ReadTargetHint`. Reuse: `ReadTargetHint`, `RetryInputsHint`, `WorkspaceReloadHint`, `SolutionNotLoadedMessage.FactsFor`,
`WriteRefusal.ToException`. Each new `IEngineHint` has a `FactRenderer<T>` with `SampleFacts` and no `[JsonIgnore]`-less property.

## Design review (checklist items 1-7, 13-15, 2026-12-19)

1. Named types: `ValidationFailureText`, `ImpactDescription`, `EditNextStep`, `EditRename`, the new hints; no tuple crosses a boundary. Pass.
2. One definition: the verdict-kind to tool table moves from `SuggestedToolFor` and `NamedTools` (deleted) into the one
   `EditNextStep` renderer; error codes stay on the exception types. Pass.
3. Reuse: listed above; the new `ratchet` copies `ServiceToolNameRatchetTests` (sibling class, shared scanner). Pass.
4. Layering and size: no `Common` code added except one fact in `Common.NotFound`; `WorkspaceFileEditService` (2417 lines) and
   `WholeFileWriteService` (1465) only lose text and gain `Facts`; no plan in progress is splitting them. Pass.
5. Blast radius: `CompilerErrorLookupHelper.DescribeAsync` 17 callers, the gate 12 product files, `ChangeSignature` does the arguments
   (after the body conversion, Q8). The next change to a verdict's wording or tool touches the one renderer. Pass.
6. Structured: every next step is a fact; the two readers of the old message line move to `hints` (Q3). Pass.
7. Simplest version: convert only the calls that are ready or fillable with placeholders, drop name-only advice (Q5), and leave own
   parameter names in prose. That is the design; no smaller step is available because the gate plumbing is forced by the analyzer.
   Why not simpler: keeping the `Next step:` line in the message (Q3 option A) would keep a second route for one error.
13. No new envelope key: facts go to `hints` and `otherData`. Pass.
14. Direction: moves toward the parent's target state; the wire changes (message loses the `Next step:` line, mapper label loses the
    path suffix; the `suggestedTool` verdict field is removed) are in that direction and are listed in the Decision log. Pass.
15. Generated: ratchet baselines are written by `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`; hint-gap files by the existing
    tests. No hand-kept list is added. Pass.

## Tests and measurement (phase 6)

No eval, no host work and no baseline run: nothing is judged against a number. Wire and schema: no tool description, parameter or
schema change; response messages shrink (the `Next step:` line moves to `hints`), so the claude-lean schema budget is unaffected.
Ratchet baselines (`known-service-tool-names.txt` 91, `known-result-error-exceptions.txt` 171, `known-long-message-pins.txt`) shrink
and each converting step removes its own stale rows (shrink only); Step 16 regenerates them all.

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `EditImpactAnalyzerTests` (rewritten, about 56 refs; step 9) | engine | each verdict kind sets an `EditNextStep` in `EditImpactResult.Facts`; `NextStep` is tool-free; no callable parameter | existing in-memory compilations | fact key and fields (`UseFileCount`, `AlsoRenamed`), `NextStep` names no tool | all kinds covered, 0 failures |
| `CompilerErrorLookupHelperTests` (updated; steps 2, 10) | engine | `DescribeAsync` returns `ValidationFailureText` with the right fact type per CS code | existing | `Facts` types and fields | one row per fact |
| `CallBindingCheckTests`, `ChangeSignatureCallBindingTests` (updated; step 10) | engine | the refusal exception carries `ReadTargetHint` | existing | `Facts`, exception type | passes |
| `ToolErrorDetailEditRefusedTests` (new; step 1) | common | `EditRefusedException` with `Detail`, `OtherData`, `StructuredDetail`, `Facts` maps to a `ResultError` keeping all four | none | the four properties | passes |
| `EngineFactRendererTests` (new; step 5) | rendering | `MissingMethodHint`, `ExtensionLookupHint`, `SupersededFileHint`, `ExistingFileNameHint` render the call when callable, nothing when not | `RenderContext` lambda | rendered tool and arguments | table rows pass |
| `EditNextStepRendererTests` (new; step 6) | rendering | per key x (callable, not callable): the route of today's `NextStepFor` table | `RenderContext` lambda | rendered tool and arguments, or absence | table rows pass |
| `FileEditFactRendererTests`, `OversizedEditHintRendererTests` (new; step 7; the latter replaces 15 `WriteToolAdviceHelperTests`) | rendering | service facts render; clause order, gated `WriteFile`, "no whole-file write tool" line, callable pick of the rejected tool | lambda | rendered calls | passes |
| `WholeFileWriteExceptionShapeTests`, `WorkspaceFileEditExceptionShapeTests` (new; steps 12 to 14) | service | per shape: refusal, compile rejection, lookup miss, path ternary, batch aggregate, `apply.Error` pass-on | `TestTools` helpers, in-memory | exception type, `ErrorCode`, `StructuredDetail` verdicts, `Detail`/`OtherData` kept, batch code derivation, `snippetMisses` kept | table rows pass |
| `EditImpactHintRenderingTests`, `FileEditHintRenderingTests` (new, beside `FileToolHintRenderingTests`; steps 9, 14) | server | a thrown compile rejection and an oversized edit reach `hints[]` with the ready call; the message has no `Next step:` line | existing render-route harness | `hints` content, message | passes |
| `LoopLatchTests`, `LoopAssistTrackerTests` (updated; step 8) | server, model-eval | failure body with `hints` and a diagnosis-only message: the refusal quotes the call and drops it when it names the latched tool; placeholder `reason` stripped | fake `CallToolResult` JSON | quoted call | passes |
| `EditImpactSpanAttributionTests`, `ReplaceSnippetRenameLiftTests`, `CompileGateRejectionSizeTests`, `EditImpactGateWiringTests` (updated; step 9) | tool | wire `verdicts[i].nextStep` present and tool-free, `suggestedTool` absent | existing | field values | passes |
| `EngineToolNameRatchetTests` (new; step 16) | ratchet | no growth of `ToolCallHint`, `ActiveToolSurface`, `isToolActive`, `isCallable` in `Engines.*`, `Common`, `Git` | `RepoSourceScan` | counts against `docs/known-engine-tool-names.txt` | no growth |
| `Get-RunDigest.Tests.ps1` (updated) | script | digest reads the call from `hints` | script fixtures | digest fields | passes; out-of-process because the script is the unit under test |

Existing gates apply to each new fact: `FactRendererCoverageTests`, `FullSurfaceHintTests` (regenerate `docs/generated/hint_gaps.md`),
`SharedFactSurfaceTests`. Tests asserting the old text are rewritten against fact fields or the shared constants; the
`known-long-message-pins.txt` counts shrink. Wire goldens under `Tests.Server/Resources/Golden/wire` are checked in the first
behaviour-changing step.

## Anchors

Line numbers in the notes below are anchors at b3894f6a7 (no C# changed up to e9ef9ea9b); member names are authoritative.

| Kind | Target | Expect |
| --- | --- | --- |
| symbol | `T:RoslynSentinel.Common.EngineHints.IEngineHint` | exists; public |
| symbol | `T:RoslynSentinel.Common.ResultError` | exists; public |
| symbol | `T:RoslynSentinel.Common.OtherDataItem` | exists; public |
| symbol | `T:RoslynSentinel.Common.NextStepText` | exists; public |
| symbol | `T:RoslynSentinel.Common.ToolErrorDetail` | exists; public |
| symbol | `T:RoslynSentinel.Common.ErrorVocabulary.EditRefusedException` | exists; public |
| symbol | `T:RoslynSentinel.Common.EditApplication.WriteRefusal` | exists; public |
| symbol | `T:RoslynSentinel.Common.EditApplication.ValidateAndApplyService` | exists; public |
| symbol | `T:RoslynSentinel.Common.EditApplication.IValidationRejectionDescriber` | exists; public |
| symbol | `T:RoslynSentinel.Common.EditApplication.WriteToolAdviceHelper` | exists; public |
| symbol | `T:RoslynSentinel.Common.AgentLoop.LoopAssistTracker` | exists |
| symbol | `T:RoslynSentinel.Tools.Basic.ReadFileCallArgs` | exists; public |
| symbol | `T:RoslynSentinel.Engines.Basic.EditImpactGate` | exists; public |
| symbol | `T:RoslynSentinel.Engines.Basic.ImpactVerdict` | exists; public |
| symbol | `T:RoslynSentinel.Engines.Basic.EditImpactResult` | exists; public |
| symbol | `T:RoslynSentinel.Engines.Basic.ValidationRejectionDescriber` | exists; public |
| symbol | `T:RoslynSentinel.Engines.Basic.EditValidation.EditImpactAnalyzer` | exists; public |
| symbol | `T:RoslynSentinel.Engines.Basic.EditValidation.CallBindingCheck` | exists; public |
| symbol | `T:RoslynSentinel.Engines.Core.Support.CompilerErrorLookupHelper` | exists; public |
| symbol | `T:RoslynSentinel.Server.Advanced.LoopLatchFilter` | exists; public |
| symbol | `T:RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService` | exists |
| symbol | `T:RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService` | exists |
| symbol | `T:RoslynSentinel.Services.Basic.FileEdits.MoveFileCopyAndObsolete` | exists |
| symbol | `T:RoslynSentinel.Services.Basic.FileEdits.TypeDeclarationEditGuard` | exists; internal |
| refs | `RoslynSentinel.Engines.Core.Support.CompilerErrorLookupHelper.DescribeAsync` | 17 |
| refs | `RoslynSentinel.Engines.Basic.EditImpactGate.Describer` | 12 |
| refs | `RoslynSentinel.Services.Basic.FileEdits.TypeDeclarationEditGuard.DescribeNoTypeLeft` | 4 |
| refs | `RoslynSentinel.Engines.Basic.EditValidation.CallBindingCheck.FormatRefusal` | 6 |
| path | `RoslynSentinel.Common/EditApplication/ValidationFailureText.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Common/EditApplication/ImpactDescription.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Ratchets/EngineToolNameRatchetTests.cs` | absent (new); not git-ignored |
| path | `docs/known-engine-tool-names.txt` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Ratchets/ServiceToolNameRatchetTests.cs` | exists |
| snippet | `RoslynSentinel.Engines.Basic/EditValidation/EditImpactAnalyzer.cs`: `text.Append("Next step: ").AppendLine(nextStep);` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Support/CompilerErrorLookupHelper.cs`: `isToolActive is null \|\| isToolActive("ReplaceSnippet")` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`: `The next step below lists the options.` | 1 match |
| tool | `ChangeSignature.oldSignature` | parameter exists; on toolset claude-lean |
| tool | `RenameSymbol` | on toolset claude-lean |
| probe | `ChangeSignature` dry run removing `isToolActive` | probe record: Decision 2026-12-19 (Q8) |
| number | `(Get-Content RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs).Count` | 2416 |
| number | `(Select-String -Path RoslynSentinel.Services.Basic/FileEdits/*.cs -Pattern 'new ResultErrorException').Count` | 45 |

## Execution rules

Run mode: Batched (orchestrator per batch); 16 steps in 3 batches (1-8 foundations, 9-11 engines, 12-16 services and close-out).

- `Build` covers the test projects: a code step updates the tests that stop compiling or assert the old wire (they are in its Files or
  Change), and the `test-writer` slice adds new test classes only; where a step's `Tests` line names `test-writer` for an existing
  file, the step's implementer makes that update. Pairs share `docs/known-services-namespace-users.txt` (9 and 10),
  `docs/generated/hint_gaps.md` (5 and 7) and the regenerated baselines (12 and 13): the second lane re-reads before writing, and the
  dispatcher regenerates after the pair.
- `Build` 0 errors after every step; the dispatcher runs tests, implementers do not. Test baseline: 0 failures. One `Build`/`RunTest` at
  a time. Do not run a solution-wide test run: run the test classes named per step plus the ratchet classes below.
- Every converting step removes its own lines from `docs/known-service-tool-names.txt`, `docs/known-result-error-exceptions.txt`,
  `docs/known-services-namespace-users.txt` (a stale line FAILS `LayeringRatchetTests`), `docs/known-handwritten-tool-hints.txt` and
  refreshes `docs/known-long-message-pins.txt` (`ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`; a decrease only warns). Never
  hand-merge that file with `plan_engines_mixed_test_files_organization`: regenerate it.
- A new fact satisfies `FactRendererCoverageTests` (exactly one renderer), `FactRendererSampleTests` (`SampleFacts` cover every key),
  `FullSurfaceHintTests` (regenerate `docs/generated/hint_gaps.md`) and `SharedFactSurfaceTests` (facts in `Common` and `Engines.Core`
  are shared). A `docs/known-hint-surface-gaps.txt` row is added only for a toolset on which the fact's tool is not callable (read the
  toolset JSON in `RoslynSentinel.Common/ToolSurface/Shipped/`); any other `NEW-GAP` is a defect to fix, not to list.
- Messages may name their own method's parameters; they name no tool. Engine and service text is tool-free; a ready call is a fact.
  A call the code cannot build (a `batchEdits` JSON, a `newMemberSource`, a missing `changeId`) renders with placeholders where
  `ToolCallHint.Format` already does, else as plain wording; a bare tool name is never left in an engine or service string.
- Every new `Facts` property is `[JsonIgnore]`: no new wire key. Call-args parameters are strings or enums (`CallArgsCatalogTests`).
- A new `IEngineHint` and its `FactRenderer<T>` land in the same step (the coverage tests fail with one without the other).
- Tools: `ChangeSignature`, `RenameSymbol`, `ReplaceSnippet`, `Member`, `MoveFile`, `Search` are active at startup; `Declaration` and
  `ParameterEdit` need `McpToolsetControl(names: [...])` (verified 2026-12-19, Decision Q8).
- Overlap: no plan is in progress on these files. `plan_engines_mixed_test_files_organization` (APPROVED, not started) shares
  `docs/known-long-message-pins.txt` and `RoslynSentinel.Tests.Support.Basic/TestEngines.cs` (this plan edits the
  `ValidationRejectionDescriber` construction there). Peer sessions: none hold these files at 2026-12-19; run `ListAgents` before step 1.
- Plan-wide default: behaviour a step does not specify is a RESCOPE, not an extra. A site whose call cannot be built and whose
  advice has no ready call drops the advice and keeps the block reason (navigation plan Q3). Advanced and Experimental callers lose
  the argument and keep their dead `ActiveToolSurface?` field with a `// TODO:`.

| Step | Lane | Files (approx.) | Edits (approx.) | Effort | Pairs with |
|---|---|---|---|---|---|
| 1 carriers and named types | implementer-senior | 5 | 8 | S | 4 |
| 2 lookup text type through the plumbing | implementer-senior | 14 | 30 | M | - |
| 3 impact description type through the plumbing | implementer-senior | 7 | 14 | M | - |
| 4 call args | implementer-senior | 12 | 12 | M | 1 |
| 5 engine-side facts and renderers | implementer-senior | 10 | 12 | M | 7 |
| 6 `EditNextStep` fact and renderer | implementer-senior | 4 | 6 | M | 8 |
| 7 service facts and renderers | implementer-senior | 18 | 20 | M | 5 |
| 8 hint readers (latch, assist, digest) | implementer-senior | 6 | 12 | M | 6 |
| 9 analyzer, gate, rejection text | implementer-senior | 6 | 30 | L | 10 |
| 10 lookup helper, call-binding, create-file hint | implementer-senior | 8 | 25 | M | 9 |
| 11 remove surface parameters | implementer-senior | 25 | 40 | M | - |
| 12 `WholeFileWriteService` | implementer-senior | 2 | 45 | L | 13 |
| 13 `WorkspaceFileEditService` part 1 | implementer-senior | 3 | 35 | L | 12 |
| 14 `WorkspaceFileEditService` part 2 | implementer-senior | 2 | 35 | L | - |
| 15 constructors, adapters, deletions | implementer-senior | 12 | 25 | M | - |
| 16 ratchet, baselines, close-out | implementer-senior, dispatcher | 6 | 12 | M | - |

Test slices are `test-writer` jobs (one test project per slice, named in each step), each depending only on its code step and pairing
with the next independent code step. `implementer-senior` has no tier limit (`.claude/implementer-tiers.json`); the Haiku lanes
(depth tier 1: 3 files, 10 edits; sweep tier 3: 25 files, 100 call sites, 3 projects) are not used for code steps because every step
exceeds depth tier 1 or crosses more than 3 projects. Call sites: step 2 has 17 `DescribeAsync` sites, step 11 has about 25 signature
call sites (12 `Describer`, 6 `RejectionAsync`, 17 `DescribeAsync`; `implementer-senior` has no file, call-site or project limit); the rest are edits.

## Steps

Shapes 1 to 10 and the hint inventories cited below are in "Investigation notes (service side)" and "(engine side)" of this plan; the
design is the Decision log. Types marked (new) are created by the step.

### Step 1 - Carriers and named plumbing types
- Files: `RoslynSentinel.Common/ErrorVocabulary/SentinelException.cs` (`EditRefusedException`), `RoslynSentinel.Common/ToolErrorDetail.cs`,
  `RoslynSentinel.Common/EditApplication/WriteRefusal.cs`,
  `RoslynSentinel.Common/EditApplication/ValidationFailureText.cs` (new), `RoslynSentinel.Common/EditApplication/ImpactDescription.cs` (new).
- Depends on: none. Pairs with: Step 4.
- Effect: text-neutral.
- Change: `EditRefusedException` gains `Detail` (string?) and `OtherData` (`IReadOnlyList<OtherDataItem>?`) init properties, and
  overrides `ErrorDataDetail` to return `Detail`. `ToolErrorDetail.ToResultError(Exception, string)` copies `OtherData` (today it
  copies code, message, error detail, structured detail and `Facts`). `WriteRefusal.ToException(ResultError)` (in
  `RoslynSentinel.Common/EditApplication/WriteRefusal.cs`, also in this step's Files) copies `Detail` and `OtherData` too and drops its
  "has no Detail" remark, so every later pass-on of a finished `ResultError` is `throw WriteRefusal.ToException(error)`: the code is
  kept and no code-to-family helper is needed. New `public sealed record ValidationFailureText(string Text,
  IReadOnlyList<IEngineHint> Facts)` and `public sealed record ImpactDescription(string? Text, IReadOnlyList<object>? StructuredDetail,
  IReadOnlyList<IEngineHint> Facts)` in namespace `RoslynSentinel.Common.EditApplication`, each with a static `Empty`/`TextOnly(string)`
  factory. No other change.
- Tests (test-writer, `RoslynSentinel.Tests.Common`, beside `ToolErrorDetailTests`): `ToolErrorDetailEditRefusedTests` (new): an `EditRefusedException` with `Detail`,
  `OtherData`, `StructuredDetail` and `Facts` maps to a `ResultError` carrying all four; a `WriteRefusal.ToException` round trip keeps
  code, `StructuredDetail`, `Facts`, `Detail` and `OtherData`.
- Done when: `Build` 0 errors; `ToolErrorDetailEditRefusedTests` passes.
- Defaults: new members only, no callers. `DTO`: both records are NEW-DTO with the justification "named replacement for an anonymous
  tuple and a string across the `Common` -> `Engines` boundary" (dto-conventions). No `*Result` suffix: they are fragments composed
  into a `ResultError`, not operation output; reuse of `ResultError` is rejected because it carries a code the describers do not own.
- Effort: S
- Done: 0b6971144 (test fix for the long-message-pin ratchet: 28ffb6d75)

### Step 2 - Lookup text type through the plumbing
- Files: `RoslynSentinel.Engines.Core/Support/CompilerErrorLookupHelper.cs`, `RoslynSentinel.Common/EditApplication/IValidationRejectionDescriber.cs`,
  `RoslynSentinel.Engines.Basic/ValidationRejectionDescriber.cs`, `RoslynSentinel.Common/EditApplication/ValidateAndApplyService.cs`,
  the 10 in-scope and 7 out-of-scope `DescribeAsync` callers (`MoveFileCopyAndObsolete`, `WholeFileWriteService`,
  `WorkspaceFileEditService`, `CoreRefactoringService`, `RefactoringExtractionDocsService`, `RefactoringSignatureService`,
  `RefactoringStructuralService`, `AdvancedRefactoringService`, `GenerationTools`), `RoslynSentinel.Engines.Basic/EditImpactGate.cs`
  (`RejectionAsync`, both overloads), and the tests `CompilerErrorLookupHelperTests` (`Tests.Engines.Core`, about 50 references),
  `NearMissDisplayTests`, `CompileGateRejectionSizeTests`, `TypeNameLookupEngineTests` (`Search(mode: references, includeTests: true)`
  first) and `SemanticFindReplaceToolTests` (`Tests.Tools.Basic`; its delegate returns the new type).
- Depends on: 1.
- Effect: text-neutral (facts are empty until Steps 9 and 10).
- Change: `CompilerErrorLookupHelper.DescribeAsync` returns `Task<ValidationFailureText>` (its body wraps today's string in
  `ValidationFailureText.TextOnly`); `IValidationRejectionDescriber.DescribeLookupAsync` returns it; the `describeValidationFailure`
  delegate of `ValidateAndApplyService` (`ValidateAndApplyAsync`, `BuildValidationRejectionAsync`) is `Func<DiagnosticReport,
  CancellationToken, Task<ValidationFailureText>>?`; `BuildValidationRejectionAsync` uses `.Text` in the message and puts `.Facts` on
  `ResultError.Facts`. `EditImpactGate.RejectionAsync` (both overloads) takes the lookup result as `ValidationFailureText` (or a
  `Func<IReadOnlyCollection<string>?, Task<ValidationFailureText>>`) and sets `ResultError.Facts` from it. The 9 lambdas that pass
  `describeValidationFailure:` (`MoveFileCopyAndObsolete`, `CoreRefactoringService` x2, `RefactoringExtractionDocsService`,
  `RefactoringSignatureService`, `RefactoringStructuralService`, `GenerationTools`, `AdvancedRefactoringService`,
  `WholeFileWriteService.MoveValidationFailureDescriber`) return the new type; direct callers use `.Text` where they build a message.
  The in-scope services pass the whole result to `RejectionAsync` and to their own rejection composers so the facts flow. Where impact
  and lookup facts are combined, impact facts come first.
- Tests: the test files named in Files read `.Text` or return the new type; no new test class.
- Done when: `Build` 0 errors; `CompilerErrorLookupHelperTests`, `NearMissDisplayTests`, `ReplaceSnippetValidateRejectionTests`
  pass unchanged in wording.
- Defaults: a caller that only needs the text uses `.Text`; do not add parameters.
- Effort: M. Lane: implementer-senior (one batched `ReplaceSnippet` per file; 17 call sites, 5 projects).
- Done: f8fe6c459

### Step 3 - Impact description type through the plumbing
- Files: `RoslynSentinel.Engines.Basic/EditImpactGate.cs` (`Describer`, delete the dead `DescribeAsync`),
  `RoslynSentinel.Common/EditApplication/IValidationRejectionDescriber.cs`, `RoslynSentinel.Engines.Basic/ValidationRejectionDescriber.cs`,
  `RoslynSentinel.Common/EditApplication/ValidateAndApplyService.cs`, `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`
  (`MoveEditImpactDescriber`), tests that deconstruct the tuple.
- Depends on: 2.
- Effect: text-neutral.
- Change: `EditImpactGate.Describer` returns `Func<DiagnosticReport, CancellationToken, Task<ImpactDescription>>`;
  `DescribeImpactAsync` and the `describeEditImpact` delegate use `ImpactDescription`; `BuildValidationRejectionAsync` reads `.Text`
  and `.StructuredDetail` and puts `.Facts` first in `ResultError.Facts`, ahead of the lookup facts. The 12 `Describer` callers pass the function straight on, so
  only `MoveEditImpactDescriber` and the interface adapter change. Delete `EditImpactGate.DescribeAsync` (0 callers) and log it in
  `docs/current/references/reference_removed_code.md` only if it is reusable (it is not: a one-line remark suffices).
- Tests (this step updates them): `RoslynSentinel.Tests/EditImpactGateWiringTests` and any test that deconstructs the old tuple.
- Done when: `Build` 0 errors; `EditImpactGateWiringTests`, `CompileGateRejectionSizeTests` pass.
- Defaults: `ImpactDescription.Facts` is empty everywhere until Step 9.
- Effort: M
- Done: 6584356cb

### Step 4 - Call args for the tools the new facts render
- Files: `RoslynSentinel.Tools.Basic/` (new): `RenameSymbolCallArgs.cs`, `ChangeSignatureCallArgs.cs`,
  `ChangeAccessibilityCallArgs.cs`, `ReplaceSnippetCallArgs.cs`, `DeleteFileCallArgs.cs`, `WriteFileCallArgs.cs`, `CreateFileCallArgs.cs`,
  `GetOperationDetailCallArgs.cs`, `UndoChangeCallArgs.cs`, `QuerySymbolRelationshipsCallArgs.cs`, `EditSnippetsCallArgs.cs`; edit
  `MemberCallArgs.cs` (11 new, 1 edited).
- Depends on: none. Pairs with: Step 1.
- Effect: text-neutral (new classes, no callers).
- Change: copy the shape of `ReadFileCallArgs` (`public sealed class XCallArgs : IToolCallArgs`, `public static string ToolName`, one
  `public static CallArg<XCallArgs> Param(string value)` per parameter the new facts set). Parameter names are read from each tool's
  schema (`McpToolSearch(mode: showSchemas)`); parameters are strings or enums. `MemberCallArgs` gains `MemberName`, `ContainerName`,
  `FilePath` and `NewMemberSource` (read from the `Member` schema). `ChangeSignatureCallArgs` has `FilePath` and `MethodName`.
- Done when: `Build` 0 errors; `CallArgsCatalogTests` pass.
- Defaults: add only the parameters the Step 5 to 7 facts use; a parameter the tool lacks is a RESCOPE.
- Effort: M
- Done: 84865da7c
- Note: `ChangeAccessibilityCallArgs.accessibility` is a string (the catalog check rejects the enum member name `protectedInternal`).

### Step 5 - Engine-side facts and renderers
- Files: new in `RoslynSentinel.Engines.Core/Support/`: `MissingMethodHint.cs`, `ExtensionLookupHint.cs`, `SupersededFileHint.cs`; new in
  `RoslynSentinel.Common/NotFound/`: `ExistingFileNameHint.cs`; new in `RoslynSentinel.Rendering/`: one `*Renderer.cs` each;
  `docs/known-hint-surface-gaps.txt`, `docs/generated/hint_gaps.md`.
- Depends on: 4. Pairs with: Step 7.
- Effect: text-neutral (no producers yet).
- Change: facts (records implementing `IEngineHint`, each with a `Key` enum when more than one shape): `MissingMethodHint(string Name,
  string? ContainerName)` renders `Member(operation: addMember, containerName, newMemberSource)` with `newMemberSource` as a
  placeholder; `ExtensionLookupHint(string TypeName)` renders `QuerySymbolRelationships(name, searchKind: extensionsFor)`;
  `SupersededFileHint(string FilePath)` renders `DeleteFile(filePath)`; `ExistingFileNameHint(string NewPath, string ExistingPath)`
  renders today's call `CreateFile(filePath: NewPath)` (`content` as a placeholder); the message keeps the prose that names
  `ExistingPath` as the file to edit instead. One renderer each, `SampleFacts` per key.
- Tests (test-writer, `RoslynSentinel.Tests.Server`): `EngineFactRendererTests` (new): per fact, the call rendered when callable and
  nothing but the block reason when not; arguments equal the fact's fields.
- Done when: `Build` 0 errors; `FactRendererCoverageTests`, `FactRendererSampleTests`, `FullSurfaceHintTests`, `SharedFactSurfaceTests`
  and `EngineFactRendererTests` pass.
- Defaults: gap rows by the plan-wide rule; a renderer whose call needs an argument the fact lacks uses a placeholder, never a guess.
- Effort: M
- Done: 95e703a55

### Step 6 - `EditNextStep` fact and renderer
- Files: new `RoslynSentinel.Engines.Basic/EditValidation/EditNextStep.cs`; new `RoslynSentinel.Rendering/EditNextStepRenderer.cs`;
  `docs/generated/hint_gaps.md` (regenerated). The fact is in `Engines.Basic`, so `SharedFactSurfaceTests` needs no row.
- Depends on: 4. Pairs with: Step 8.
- Effect: text-neutral.
- Change: `EditNextStep` is a flat record: `EditNextStepKey Key` plus the strings and counts the renderer needs (`Container`,
  `OldName`, `NewName`, `NewAccessibility`, `OldAccessibilityOrSignature`, `UseFileCount`, `ProjectName` and `DocCommentId` when the
  handle is known, `DeclarationFile` (the full path of the changed document the symbol came from, not `SymbolChange.File`, which is a bare file name
  and not `declaringFileOf`; a placeholder when unknown), `TakenInFile`,
  `SignatureToolsFit`, and `AlsoRenamed` as `IReadOnlyList<EditRename>` with
  `EditRename(string OldName, string NewName, string? ProjectName, string? DocCommentId)` (new, same file). The renderer reproduces
  today's routing, per key, when the tool is callable:

  | `EditNextStepKey` | Call rendered |
  | --- | --- |
  | `RenameBreaksUses` | `RenameSymbol(projectName, docCommentId, newName)` (`newName` only without a handle); then `ChangeAccessibility(targetName, accessibility)` when accessibility also changed; one `RenameSymbol` per `AlsoRenamed` |
  | `RenameOntoTakenType` | `DeleteFile(filePath: TakenInFile)` |
  | `SignatureParametersChanged` | `ChangeSignature(filePath: DeclarationFile, methodName)` (`parameters` is an array: no call arg, left to the builder's required-argument placeholder; a `Caveat` instead if it adds none); when only `MethodSignature` is callable, a `Caveat` naming it (no call) |
  | `AccessibilityChanged` | `ChangeAccessibility(targetName, accessibility: OldAccessibilityOrSignature ?? "public")` |
  | `Unverified` | `RenameSymbol` as above, only for a rename whose new name is not taken |
  | `RenameOntoTakenMember`, `SignatureRetyped`, `Removed`, `Unapplied`, `Local` | no call |

  Every verdict except `valid`, `lifted` and `liftRejected` has a key and a fact, with or without a call. Whenever no call is rendered
  (no route, or the route's tool is not callable) and `ReplaceSnippet` is callable, the renderer emits one `Caveat` hint saying a
  `batchEdits` call can carry every affected file (every key except `RenameOntoTakenMember`). It never renders a tool that is not
  callable. `EditNextStepKey` is the fact's `Key`, so
  `SampleFacts` has one sample per value.
- Tests (test-writer, `RoslynSentinel.Tests.Server`): `EditNextStepRendererTests` (new), one row per key x (callable, not callable):
  the rendered call (tool and arguments) or its absence.
- Done when: `Build` 0 errors; `EditNextStepRendererTests` and the four renderer gates pass.
- Defaults: the also-renamed tail and the ChangeAccessibility follow-up render only when `RenameSymbol` / `ChangeAccessibility` is callable.
- Effort: M
- Done: bb8b02c75
- Note: without a handle the rename call is `RenameSymbol(filePath, contextSnippet, symbolName, newName)` (the tool refuses `newName`
  alone); `ChangeAccessibility` also needs `filePath` (from `DeclarationFile`); `ChangeSignature` is a `Caveat` (no `parameters`
  placeholder exists); the signature route also requires `SignatureToolsFit`, so step 9 must set it; `AlsoRenamed` renders for any
  key that carries it.

### Step 7 - Service-side facts and renderers
- Files: new in `RoslynSentinel.Services.Basic/FileEdits/`: `OversizedEditHint.cs`, `ExistingFileEditHint.cs`, `EmptyFileHint.cs`,
  `UndoChangeHint.cs`, `NoTypeLeftHint.cs`, `OperationDetailHint.cs`, `BatchEditHint.cs`; edit `TypeDeclarationEditGuard.cs` (add
  `public static TargetIneligibleException? NoTypeLeft(string path, string before, string after, bool batch, string toolName)`: today's
  message without tool names, `Facts = [NoTypeLeftHint]`; `DescribeNoTypeLeft` stays, marked `[Obsolete("Use NoTypeLeft")]`); new
  `*Renderer.cs` for each in `RoslynSentinel.Rendering/`; move `enum RejectedContentShape` from
  `RoslynSentinel.Common/EditApplication/WriteToolAdviceHelper.cs` to `.../EditApplication/RejectedContentShape.cs` (new, same
  namespace; `RejectedContentClassifier` and `WorkspaceFileEditService` keep using it); `docs/generated/hint_gaps.md` (regenerated).
- Depends on: 4. Pairs with: Step 5.
- Effect: text-neutral (no producers yet).
- Change: `OversizedEditHint(RejectedContentShape Shape)`: the renderer owns what `WriteToolAdviceHelper` did, through
  `RenderContext.IsCallable`: the `Member` clause by shape (`Member(operation: addMember|replace, ...)` with placeholders), the "split into
  smaller calls" sentence, `WriteFile(operation: ReplaceFile)` last, and the "No whole-file write tool is available" line; it picks
  `ReplaceSnippet` or `EditSnippets` as the rejected tool by callability (what `CallableSnippetTool()` did) and drops the name-only clauses
  (RenameSymbol, ChangeSignature, ExtractMethod, ApplyDiff). `ExistingFileEditHint(FilePath)` (`Member(operation: replace)` and
  `ReplaceSnippet`/`EditSnippets`), `EmptyFileHint(FilePath)` (`WriteFile(operation: ReplaceFile, filePath)`),
  `UndoChangeHint(ChangeId)` (`UndoChange(changeId)`), `NoTypeLeftHint(FilePath, TypeNames)` (`DeleteFile`, `Member(operation: remove)` per
  type, `WriteFile(operation: ReplaceFile)`), `OperationDetailHint(ChangeId)` (`GetOperationDetail(changeId)`), `BatchEditHint` (no
  arguments; renders prose only when `ReplaceSnippet` is callable). Existing facts reused and not redefined: `ReadTargetHint`,
  `RetryInputsHint`, `WorkspaceReloadHint`, `SolutionNotLoadedMessage.FactsFor`.
- Tests (test-writer, `RoslynSentinel.Tests.Server`): `FileEditFactRendererTests` (new) and `OversizedEditHintRendererTests`
  (replaces the 15 `WriteToolAdviceHelperTests`, which stay until Step 15): clause order, gated `WriteFile`, the "no whole-file write
  tool" line, the callable pick of the rejected tool, using a lambda for `IsCallable`.
- Done when: `Build` 0 errors; the four renderer gates, `FileEditFactRendererTests` and `OversizedEditHintRendererTests` pass.
- Defaults: the fact-surface rule as in Step 5; an `internal` fact type is not visible to `Rendering`, so each new fact is `public`.
- Effort: M
- Done: d2c6c1683
- Note: no fact has a `Key` enum. A fact whose tool is not callable renders nothing (except `OversizedEditHint`'s no-whole-file-write
  caveat), so steps 12 to 14 must keep a block reason in the message. `BatchEditHint` renders only for `ReplaceSnippet` (`// TODO:`
  for an `EditSnippets`-only surface).

### Step 8 - Hint readers: loop latch, loop assist, run digest
- Files: `RoslynSentinel.Common/NextStepText.cs`, `RoslynSentinel.Server.Advanced/LoopLatchFilter.cs`, `RoslynSentinel.AgentLoop/LoopAssist.cs`,
  (`ToolLoopLatch.cs` is unchanged), `scripts/Get-RunDigest.ps1`, `scripts/Get-RunDigest.Tests.ps1`, the two fixtures `scripts/eval-review/fixtures/digest-guidance.transcript.json`
  and `RoslynSentinel.Tests.ModelEval/ResumeTranscripts/stale-caller-edit-after-rename.json`.
- Depends on: none. Pairs with: Step 6.
- Effect: text-neutral (falls back to the message line while it still exists).
- Change: `NextStepText` gains a reader that formats the first `NextCall` hint of a serialized failure body (tool name and its arguments
  as `Tool(arg: value, ...)`) and `Extract` keeps working on the message. `LoopLatchFilter.ReadFailure` and `LoopAssistTracker.ExtractErrorText`
  take the next step from the message line when present, else from that reader: `LoopLatchFilter` passes
  `message + "\n" + NextStepText.Marker + call` to `ToolLoopLatch.RecordOutcome`, which keeps taking only the message. `Get-RunDigest.ps1` reads the next step from the first
  `hints` call and the tool from the hint (not from `verdicts[].suggestedTool`).
- Tests (test-writer): `Tests.Server/LoopLatchTests.cs` (a body with `hints` and a diagnosis-only message: the refusal quotes the call and
  drops it when it names the latched tool), `Tests.ModelEval.ErrorVariants/LoopAssistTrackerTests.cs` (the same for the injected text and
  the placeholder `reason` strip), `scripts/Get-RunDigest.Tests.ps1` (out-of-process: the script is the unit under test).
- Done when: `Build` 0 errors; the named tests pass.
- Defaults: the hint is read as serialized on the wire (`hints[]` items with `tool` and `arguments`); read an existing wire golden first.
- Effort: M
- Done: ba87b92e7 (latch wire goldens `Latch.miss3`, `Stale.latch3`: e6bcd924f)
- Note: errors that already report hints only now get the quoted call in the latch refusal and the loop-assist note, so the step was
  not fully text-neutral. A later step that changes error or hint text also runs `Tests.Server` `WireGoldenTests`.

### Step 9 - Analyzer, gate and rejection text
- Files: `RoslynSentinel.Engines.Basic/EditValidation/EditImpactAnalyzer.cs`, `RoslynSentinel.Engines.Basic/EditImpactResult.cs`,
  `RoslynSentinel.Engines.Basic/EditImpactGate.cs`, `RoslynSentinel.Engines.Basic/Rename/RenameLifter.cs`,
  `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs` (`ComposeCompileRejectionAsync`, `WithLiftFinding`, the
  `RepeatedRejectionFollowNextStep` constant), `RoslynSentinel.AgentLoop/LoopAssist.cs` (`RepeatNote`), and the tests named below.
- Depends on: 3, 6, 8 (the hint readers exist before the message line goes). Pairs with: Step 10.
- Effect: behaviour-changing (listed): the rejection message loses its `Next step:` first line (the diagnosis stays first); verdicts lose
  `suggestedTool`; `nextStep` loses tool names and calls; the ready calls arrive in `hints`; the lift finding loses `suggestedTool=`.
- Change: the analyzer builds one `EditNextStep` per verdict except `valid`, `lifted` and `liftRejected` (primary first; the also-renamed tail is part of the primary;
  `MaxVerdicts` is the only bound) and returns them as `EditImpactResult.Facts` (new property); `Text` has no `Next step:` line; `NextStepLine` and
  `NamedTools` are deleted; `ImpactVerdict.SuggestedTool` is removed and `NextStep` becomes tool-free prose (a diagnosis and options,
  no tool name, no call); every `isToolActive(...)` branch in the analyzer body and the `ToolCallHint` uses and the
  `using RoslynSentinel.Services.Core.Hints;` are removed. The private helpers (`NextStepOf`, `NextStepFor`, `BuildVerdicts`, `SuggestedToolFor` is deleted) lose their
  `isToolActive` parameters here; the public parameters of `Analyze` and `AnalyzeAsync` go in Step 11. `EditImpactGate`'s
  `Describer` and `RejectionAsync` put `impact.Facts` on `ImpactDescription.Facts` and `ResultError.Facts`; `RenameLifter.ToVerdicts`
  no longer sets a tool. `WorkspaceFileEditService.ComposeCompileRejectionAsync` (it returns a `ResultError` until Step 14) puts the impact facts, then the
  lookup facts, on `ResultError.Facts`, `WithLiftFinding` drops `suggestedTool=`, and `RepeatedRejectionFollowNextStep`
  becomes " The hints list the options."; add that sentence to `LoopAssistTracker.RepeatNote` (keep the old alternatives: transcripts
  carry them), or the 1st and 2nd identical rejections stop comparing equal. Remove the `EditImpactAnalyzer.cs` row from `docs/known-services-namespace-users.txt`.
- Tests (this step updates them): `RoslynSentinel.Tests/ReplaceSnippetCrossFileRejectionTests.cs`,
  `ReplaceSnippetValidateRejectionTests.cs`, `RoslynSentinel.Tests.Services.Basic/RejectedSnippetEditTests.cs` (they assert
  `RenameSymbol(` and "next step below" in the message), `Tests.ModelEval.ErrorVariants/LoopAssistTrackerTests.cs` (the new sentence),
  and check the wire goldens under `Tests.Server/Resources/Golden/wire`; `RoslynSentinel.Tests/EditImpactAnalyzerTests.cs` (about 56 references) assert `EditImpactResult.Facts` (key and
  fields) and tool-free `NextStep`; delete `Tests.Server/EditImpactToolNamesTests.cs` (its `NamedTools` guard is gone; the surface
  behaviour is `EditNextStepRendererTests`); update `EditImpactSpanAttributionTests`, `ReplaceSnippetRenameLiftTests`,
  `CompileGateRejectionSizeTests`, `EditImpactGateWiringTests` (wire: `verdicts[i].nextStep` present, `suggestedTool` absent);
  the `test-writer` slice adds `Tests.Server/EditImpactHintRenderingTests` (new): a thrown compile rejection reaches `hints` with the `RenameSymbol` call and the
  message has no `Next step:` line.
- Done when: `Build` 0 errors; the named tests, `FileToolHintRenderingTests` and `LayeringRatchetTests` pass.
- Defaults: the primary verdict's fact is first. A verdict with no ready call still gets its fact, so the renderer can add the batch
  `Caveat`.
- Effort: L
- Done: 4cf13e634
- Note: the message keeps the diagnosis and options prose (no `Next step:` marker). A second rename of one edit is carried both in
  the primary fact's `AlsoRenamed` and in its own fact; the dispatcher drops the identical call. Without a symbol handle the two
  calls differ (placeholder `filePath`) and both render (not handled, low likelihood).

### Step 10 - Lookup helper body, call-binding refusal, create-file hint
- Files: `RoslynSentinel.Engines.Core/Support/CompilerErrorLookupHelper.cs`, `RoslynSentinel.Engines.Basic/EditValidation/CallBindingCheck.cs`,
  its 5 callers (`RoslynSentinel.Engines.Basic/AddMemberCallBindingCheck.cs` x3, `RoslynSentinel.Engines.Basic/MemberMove/MemberMoveEngine.cs`,
  `RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureEngine.cs`), `RoslynSentinel.Common/EditApplication/ValidateAndApplyService.cs`, and the tests named below.
- Depends on: 2, 5. Pairs with: Step 9.
- Effect: behaviour-changing (listed): the compiler-error report loses the in-text calls (they arrive in `hints`); the refusal for a call
  binding mismatch carries a `ReadTargetHint`.
- Change: `CompilerErrorLookupHelper`: the calls become facts on the returned `ValidationFailureText`: `MissingMethodHint` (the
  `addMember` suggestion), `ExtensionLookupHint`, `SupersededFileHint` (two sites), `ReadTargetHint` (the re-read pointer); the remaining
  prose is tool-free; every `isToolActive` use in the body and the `using RoslynSentinel.Services.Core.Hints;` go (the parameters go in
  Step 11); remove its `docs/known-services-namespace-users.txt` row. `CallBindingCheck`: new
  `RefusalException(CallBindingCheckResult, string operation, int maxListed, string? bindsElsewhereFix, string? unmatchedFix,
  string? solutionRoot, string? suffix)` returns the `InvalidArgumentException` with a `ReadTargetHint`; `FormatRefusal` is
  `[Obsolete("Use RefusalException")]`; the 5 callers (the sixth `FormatRefusal` reference is a doc cref) `throw CallBindingCheck.RefusalException(...)` (`ChangeSignatureEngine` passes its
  trailing text as `suffix`); then delete `FormatRefusal`, its `using`, and its `docs/known-services-namespace-users.txt` row.
  `RefusalException` formats every `CallBindingCheckResult` exactly as `FormatRefusal` does (callers keep their own condition for
  calling it). Facts from the lookup helper's private string-returning methods are collected through a `List<IEngineHint> facts`
  parameter.
  `ValidateAndApplyService`: the `CreateFile` call in the not-found message for an existing file name becomes `ExistingFileNameHint` on
  the exception's `Facts`; remove its `docs/known-services-namespace-users.txt` row.
- Tests (this step updates them; 8 `FormatRefusal` calls in the two call-binding test files must move):
  `Tests.Engines.Core/CompilerErrorLookupHelperTests` (about 50 references: assert `Facts` types and fields per
  CS code; text asserts only against shared constants), `Tests.Engines.Basic/CallBindingCheckTests` and
  `ChangeSignatureCallBindingTests` (the exception carries `ReadTargetHint`).
- Done when: `Build` 0 errors; the named tests and `LayeringRatchetTests` pass.
- Defaults: `MissingMethodHint` takes `newMemberSource` as a placeholder (the engine cannot know it).
- Effort: M
- Done: 693978b47
- Note: CS0122's accessibility advice carries no fact (the old text named tools without a ready call; block reason kept).
  `ChangeSignatureEngine`'s re-throw now passes `ex.Facts` on. `RefusalException` puts only the first mismatched site in `Facts`
  (INBOX).

### Step 11 - Remove the surface parameters
- Files: `RoslynSentinel.Engines.Basic/EditValidation/EditImpactAnalyzer.cs`, `RoslynSentinel.Engines.Basic/EditImpactGate.cs`,
  `RoslynSentinel.Engines.Basic/ValidationRejectionDescriber.cs` (+ its DI registration `EngineServiceCollectionExtensionsBasic.cs` and
  `RoslynSentinel.Tests.Support.Basic/TestEngines.cs`), `RoslynSentinel.Engines.Core/Support/CompilerErrorLookupHelper.cs`, and every caller
  file of those members (about 25 files in `Services.Basic`, `Services.Advanced`, `Tools.Advanced`, `Tools.Experimental`).
- Depends on: 9, 10.
- Effect: text-neutral.
- Change: one `ChangeSignature` per member, each after its body no longer uses the parameter (Q8 probe: the tool refuses a removal while
  the body still uses it), strictly leaf first: (1) `EditImpactAnalyzer.Analyze` (`isToolActive`); (2) `EditImpactAnalyzer.AnalyzeAsync`
  (`isToolActive`); (3) in `EditImpactGate.AnalyzeAsync` delete the local `isToolActive` built from `activeToolSurface` with
  `ReplaceSnippet`, then remove its `activeToolSurface`; (4) `RejectionAsync`, both overloads; (5) `Describer`; (6)
  `CompilerErrorLookupHelper.DescribeAsync` (`isToolActive`); (7) the `ValidationRejectionDescriber` constructor (`activeToolSurface`; if `ChangeSignature` refuses a primary
  constructor, edit the declaration and the two construction sites with `ReplaceSnippet`). `TypeDeclarationEditGuard.DescribeNoTypeLeft`
  stays until Step 15. Dead `ActiveToolSurface?` fields and constructor parameters in `GenerationTools`, `AdvancedRefactoringService`,
  `AdvancedRefactoringTools`, `CodeTransformTools`, `MigrationMetaTools` and `GenerationService` stay with a `// TODO:`.
- Tests (test-writer): update the construction sites and call arguments in the tests that reference these members
  (`Search(mode: references, includeTests: true)` per member before starting).
- Done when: `Build` 0 errors; `EditImpactAnalyzerTests`, `CompilerErrorLookupHelperTests`, `EditImpactGateWiringTests` pass.
- Defaults: `oldSignature: remove`; on a "body still uses it" refusal remove that last use first; any other refusal is a RESCOPE,
  not a wrapper. Probe record for removal across named arguments: the navigation plan's `ChangeSignature` probe (body uses deleted first).
- Effort: M
- Done: 27ad4f6b7
- Note: `ChangeSignature` handled the primary constructor. Beyond the listed six, `CoreRefactoringService`,
  `RefactoringExtractionDocsService`, `RefactoringSignatureService` and `MoveFileCopyAndObsolete.RunAsync` also keep a now-unused
  surface member with a `// TODO:` (one INBOX line for the group).

### Step 12 - `WholeFileWriteService`
- Files: `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs` (about 1465 lines; only loses text).
- Depends on: 7, 11. Pairs with: Step 13.
- Effect: behaviour-changing (listed): refusals are typed exceptions, ready calls arrive in `hints`; the cancel/timeout label loses the
  `for '<path>'` suffix and the service-side log line goes (Q4).
- Change: convert by shape (service notes, shapes 1 to 10): `WriteRefusal.TryMap` rethrows and `RejectionAsync` results ->
  `throw WriteRefusal.ToException(...)`; the 6 `ToolErrorMapper` catches are deleted; `DocumentLookupResult.ToResultError` ->
  `NotFoundException(msg, MissingTargetKinds.File, path) { Facts }` or `AmbiguousTargetException`; the path-resolution ternary ->
  `SolutionNotLoadedException { Facts = SolutionNotLoadedMessage.FactsFor(LoadState) }` or `InvalidArgumentException`; `apply.Error`
  pass-ons and the namespace-update refusals -> `throw WriteRefusal.ToException(error)` (Step 1); the `MoveSetRefusedException` catch is
  already a family exception -> `throw;`; `MoveFileError` calls -> `InvalidArgumentException` (the not-loaded one `SolutionNotLoadedException { Facts }`) and the
  helper is deleted; the `DeleteFile` miss uses `RetryInputsHint(Set = {filePath: candidate})` capped at 3 and drops the `Search`
  sentence; the move-set `Search` hint, the `ChangeNamespace()` line and `MoveFact.Detail` carry no tool names; `TypeDeclarationEditGuard.NoTypeLeft`
  replaces `DescribeNoTypeLeft` at its WFWS caller. Remove the file's row from `docs/known-result-error-exceptions.txt`; shrink (do not
  remove) its `docs/known-service-tool-names.txt` row to the field and constructor parameter that Step 15 removes.
- Tests (test-writer): `Tests.Services.Basic/WholeFileWriteExceptionShapeTests` (new): per shape the exception type, `ErrorCode`,
  `StructuredDetail` and kept `Detail`/`OtherData`; `DeleteFileMissTests` (`Tests.Tools.Basic`) assert on `RetryInputsHint` rows; update
  `ReplaceSnippetNoTypeLeftGuardTests`, `CreateFileDeleteFileTests`, `FileNotFoundDeclaringTypeTests` for facts instead of text.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ResultErrorException")` over `WholeFileWriteService.cs` finds none; the named tests
  and `ResultErrorExceptionRatchetTests`, `ServiceToolNameRatchetTests` pass.
- Defaults: a site that cannot be classified keeps its message and gets `InvalidArgumentException` with a `// TODO:`.
- Effort: L
- Done: e30ace662 (shape tests: 098d69420)
- Note: the move-set `Search` sentence became the `TargetNotFoundHint` fact: a `MoveSetRefusedException` with a missing source is rebuilt
  with the same message and offenders to carry it. `ApplyDiff`/`ApplyUnifiedDiff` file misses now also get the mapper's
  `TargetNotFoundHint`.

### Step 13 - `WorkspaceFileEditService` part 1 (read, undo, retry, create, shared helpers)
- Files: `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs` (about 2417 lines; over 1500: this step only removes text and
  adds `Facts`, no new logic; a class split is a non-goal), `RoslynSentinel.Services.Basic/FileEdits/MemberSourcePaging.cs`.
- Depends on: 7, 11. Pairs with: Step 12.
- Effect: behaviour-changing (listed) as Step 12.
- Change: everything outside the `ReplaceSnippet` and `ReplaceRange` paths: `ReadFile` (inverted range -> `InvalidArgumentException`; the
  guard text without a call is dropped; continuation `ReadTargetHint` on `OtherDataItem.Fact` in `MemberSourcePaging`, whose `GetLargeResult`
  mention is dropped), `UndoChange` and `RetryFailedChanges` (`UndoConcurrentEditConflict`/`UndoDiskDriftConflict` helpers return
  message plus facts: `ReadTargetHint` and `OperationDetailHint`; `GetOperationDetail` in the `TargetIneligibleException`), `CreateFile`
  (`ExistingFileEditHint`, the `.cs`-without-`typeKind` text without a tool name; `CreateFile` does not call the no-type guard), `DescribeEmptyFile` -> `EmptyFileHint`,
  `BuildFileNotFoundError`, `ResolveEditTargetAsync` (`TargetIneligibleException` or `EditRefusedException(WorkspaceStale) { Facts =
  [WorkspaceReloadHint] }`), the `UndoChange` call in the success summary -> `UndoChangeHint` on `OtherDataItem.Fact`, the
  `ToolErrorMapper` catches in these paths, and the `Refuse`/`BatchRouteHint`/`ExistingFileEditToolHints` helpers' non-snippet users. The
  step edits only members outside `ReplaceSnippet`/`ReplaceRange`; the rest of the file is Step 14.
- Tests (test-writer): `Tests.Services.Basic/WorkspaceFileEditExceptionShapeTests` (new, part 1 shapes), `UndoChangeConcurrentEditTests`
  (asserts the conflict facts; `Undo refused` pin moves to the error code), `Tests.Tools.Basic/ReadFileTests`, `MemberSourcePagingTests`.
- Done when: `Build` 0 errors; the named tests pass; the file's rows in the ratchet baselines shrink (not yet to zero).
- Defaults: as Step 12.
- Effort: L
- Done: a3ba79d0a (shape tests: 3135c3674)
- Note: wire golden `A.ReplaceSnippet.success` changed (listed): the summary loses the `UndoChange` call, `replacementResult.otherData`
  gains a note without the changeId (a random id in prose breaks golden and transcript normalization) and `hints` gains `UndoChange`.
  `ReplaceSnippet`, `ReplaceRange`, their batch path, `ComposeCompileRejectionAsync` and `BatchRouteHint` are left for Step 14.

### Step 14 - `WorkspaceFileEditService` part 2 (`ReplaceSnippet`, `ReplaceRange`, batch)
- Files: `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`.
- Depends on: 13.
- Effect: behaviour-changing (listed) as Step 12.
- Change: `ReplaceSnippet` single and batch and `ReplaceRange`: `ComposeCompileRejectionAsync` throws; `Refuse` calls -> family exceptions
  (shape 10: `InvalidArgumentException`, `SolutionNotLoadedException { Facts }`, `TargetIneligibleException`,
  `AmbiguousTargetException` or `NotFoundException(msg, MissingTargetKinds.Snippet)` by `anchorProblems[0].Code`), then delete `Refuse`;
  the batch aggregate throws `new EditRefusedException(errorCode, BatchFailureMessage.Compose(...)) { StructuredDetail = snippetMisses
  (when any), Facts = batchFacts }` with the same code derivation as today; `_writeAdvice.AdviseForOversizedEdit` at both sites is replaced by
  `InvalidArgumentException("ReplaceSnippet: {exceeded}.") { Facts = [new OversizedEditHint(shape)] }`; the `BatchRouteHint` helper is
  replaced by `BatchEditHint`; the remaining `ToolErrorMapper` catches are deleted; `NoTypeLeft` replaces the guard calls. Finish: no
  `ToolCallHint`, `Callable()` or `_activeToolSurface` use remains in the file except the constructor parameter that Step 15 removes.
  Remove the file's rows from `docs/known-result-error-exceptions.txt`, and shrink its `docs/known-service-tool-names.txt` row to the
  constructor.
- Tests (test-writer): `WorkspaceFileEditExceptionShapeTests` (part 2 shapes: batch aggregate codes, `snippetMisses` kept),
  `Tests.Tools.Basic`: `ReplaceSnippetBatchTests`, `ReplaceSnippetErrorCodeTests`, `ReplaceRangeTests`, `ReplaceSnippetSizeGuardTests`
  (asserts the advice in `hints`, not the message), `Tests.Server/FileEditHintRenderingTests` (new): a thrown rejection and an oversized
  edit reach `hints[]` with the ready call.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ResultErrorException")` over `WorkspaceFileEditService.cs` finds none; the named tests
  pass.
- Defaults: as Step 12.
- Effort: L
- Done: e0c52a67e (tests: 75517f1c2)
- Note: `WholeFileWriteService.LookupMiss` is now `internal` and shared. A batch gets one `OversizedEditHint` for the combined shape. A
  file miss in single `ReplaceSnippet`/`ReplaceRange` and a `ReplaceRange` anchor miss now also get the mapper's `TargetNotFoundHint`.
  No wire golden changed. Build warnings are 102. The constructor's `writeAdvice` and `activeToolSurface` are unused until Step 15.

### Step 15 - Constructors, adapters and deletions
- Files: `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs` (constructor), `.../WholeFileWriteService.cs` (constructor),
  `.../MoveFileCopyAndObsolete.cs`, `.../TypeDeclarationEditGuard.cs`, `RoslynSentinel.Common/EditApplication/WriteToolAdviceHelper.cs` (delete),
  `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`, `RoslynSentinel.Tools.Basic/WholeFileWriteTools.cs`,
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`, `RoslynSentinel.Tools.Basic/ToolServiceCollectionExtensionsBasic.cs`,
  `RoslynSentinel.Tests.Support.Basic/TestTools.cs`, the tests that construct these services (including `TestFactoryResolveTests` and
  `ReplaceSnippetSizeGuardTests`; delete `WriteToolAdviceHelperTests`).
- Depends on: 12, 14.
- Effect: text-neutral.
- Change: the `WriteToolAdviceHelper` constructor parameter and `ActiveToolSurface?` parameter are removed from `WorkspaceFileEditService`;
  `ActiveToolSurface?` from `WholeFileWriteService` and `MoveFileCopyAndObsolete`; `TypeDeclarationEditGuard.DescribeNoTypeLeft` is deleted
  (the `[Obsolete]` from Step 7 had no callers); `WriteToolAdviceHelper` is deleted with its DI registrations; `MoveFileCopyAndObsolete`'s
  3 `ResultErrorException` are converted here with `throw WriteRefusal.ToException(error)`, and its row leaves
  `docs/known-result-error-exceptions.txt`; rows removed from `docs/known-services-namespace-users.txt` (`WriteToolAdviceHelper`) and
  `docs/known-service-tool-names.txt` (all five scope files reach zero). Update the 9 direct `new WorkspaceFileEditService(` test
  constructions, the about 13 `WithAllToolsExposed()` sites and the `TestTools` helpers (`ActiveToolSurface` argument removed).
- Tests (`WriteToolAdviceHelperTests` was replaced in Step 7): `ClaudeLeanModeTests` keeps its three real-surface
  checks, rendering `OversizedEditHint` against `ActiveToolSurface.IsCallable` of the claude-lean and Admin surfaces.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ResultErrorException")` over `Services.Basic/FileEdits` finds none; `ClaudeLeanModeTests`,
  `UndoChangeConcurrentEditTests`, `RejectedSnippetEditTests`, `ReplaceRangeTests` pass.
- Defaults: a constructor parameter another area still passes stays with a `// TODO:`; only these services' parameters go.
- Effort: M
- Done: cc4653831
- Note: the `WholeFileWriteTools` and `WorkspaceTools` facade parameters that fed these services went too.

### Step 16 - Ratchet, baselines and close-out
- Files: new `RoslynSentinel.Tests.Ratchets/EngineToolNameRatchetTests.cs`, new `docs/known-engine-tool-names.txt`,
  `docs/known-service-tool-names.txt`, `docs/known-result-error-exceptions.txt`, `docs/known-services-namespace-users.txt`,
  `docs/known-long-message-pins.txt`, `docs/known-hint-surface-gaps.txt`, `docs/generated/hint_gaps.md`,
  `docs/current/plans/plan_roadmap_layering_and_project_splits.md` (area table row 2 and the Progress table), `docs/current/TODO.md`.
- Depends on: 15.
- Effect: text-neutral (tests and docs).
- Change: `EngineToolNameRatchetTests` copies the shape of `ServiceToolNameRatchetTests` (`RepoSourceScan.ParseSources`, `SourceCountBaseline`)
  over `RoslynSentinel.Engines.*`, `RoslynSentinel.Common` and `RoslynSentinel.Git`, counting `IdentifierNameSyntax` named `ToolCallHint`,
  `ActiveToolSurface`, `isToolActive` and `isCallable`, and parameters named `isToolActive` or `isCallable` (not every
  `Func<string, bool>`: unrelated predicates such as `isDeclared` are not tool names); shrink-only; the baseline is
  written with `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1` (about 135 uses at the start, mostly `Engines.Basic` files of other
  areas, which later area plans shrink). Regenerate every baseline; record the new area-2 counts in the roadmap row (hint lines and
  `ResultErrorException` for this area now 0) and mark area plan 2 done.
- Tests: `EngineToolNameRatchetTests` itself; `ResultErrorExceptionRatchetTests`, `ServiceToolNameRatchetTests`, `LayeringRatchetTests`,
  `MessageTextRatchetTests`, `FactRendererCoverageTests`, `FullSurfaceHintTests`, `SharedFactSurfaceTests`.
- Done when: `Build` 0 errors; those ratchet classes pass; `Search(mode: text, query: "NotImplementedException")` over the plan's files
  finds no stub (this plan adds none).
- Defaults: earlier steps remove their own stale rows by hand (shrink only); this step regenerates every baseline and adds no row by hand.
- Effort: M
- Done: bdde24bff
- Note: the engine ratchet baseline is 144 uses; result-error baseline 126, service tool-name baseline 62 (171 and 91 at plan start).
  Plan close: fast suite of 15 covering test projects at bdde24bff, 11289 passed, 0 failed. The three `Func<string, bool>` hits left
  in `EditImpactAnalyzer` are the `isDeclared` predicate, not a callable-tool check.

## Out of scope

- Areas 3 to 8 of the roadmap table; `AppliedChangeSummary` (Phase 6); class splits; `BlockReason` ratchet and compile-gate report
  mode (TODO.md:37, :41); `proposal_cs0138_lookup_helper`.

## Investigation notes (engine side, 2026-12-19, explore-tier2 report)

Superseded where they disagree with the Decision log or the steps: `suggestedTool` is not filled (Q10), the `Next step:` line moves to
`hints` (Q3), `CompilerErrorText` is `ValidationFailureText`, `OversizedEditHint` is `(Shape)` in `Services.Basic`, and the analyzer
renders `DeleteFile` through `EditNextStep`, not `SupersededFileHint`.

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

Superseded where they disagree with the steps: shapes 8 and 9 need no code-to-family helper, because `WriteRefusal.ToException(error)`
(Step 1 makes it keep `Detail` and `OtherData`) takes any finished `ResultError` and keeps its code.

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

## Verification notes (2026-12-19, explore-tier2 report at HEAD e9ef9ea9b; no C# changed since b3894f6a7)

Corrections to the notes above (designer, no owner input needed):
- Of the 17 `DescribeAsync` sites only 10 are in scope (`ValidationRejectionDescriber`, `MoveFileCopyAndObsolete`, WFWS 5, WFES 3). The
  other 7 are `CoreRefactoringService` 2, `RefactoringExtractionDocsService`, `RefactoringSignatureService`,
  `RefactoringStructuralService`, `AdvancedRefactoringService`, `GenerationTools`. `CodeTransformTools` and `MigrationMetaTools` call
  only `EditImpactGate.Describer`. Gate callers: 12 product files. `EditImpactGate.DescribeAsync` is dead (0 callers): deleted.
- Most `DescribeAsync` callers hand it to `ValidateAndApplyService` as an anonymous `Func<DiagnosticReport, CancellationToken,
  Task<string>>` (`describeValidationFailure`) or reach it through `IValidationRejectionDescriber.DescribeLookupAsync`; they never throw.
  `describeEditImpact` is an anonymous tuple `Func<..., Task<(string? Text, IReadOnlyList<object>? StructuredDetail)>>` and
  `DescribeImpactAsync` returns the same tuple. `BuildValidationRejectionAsync` builds a `ResultError` with no `Facts`.
  Decision: two named types in `Common.EditApplication` replace the string and the tuple (checklist item 1):
  `ValidationFailureText(string Text, IReadOnlyList<IEngineHint> Facts)` (returned by `CompilerErrorLookupHelper.DescribeAsync`, the
  `describeValidationFailure` delegate and `DescribeLookupAsync`) and `ImpactDescription(string? Text, IReadOnlyList<object>?
  StructuredDetail, IReadOnlyList<IEngineHint> Facts)` (returned by `EditImpactGate.Describer`, `DescribeImpactAsync` and the
  `describeEditImpact` delegate). `BuildValidationRejectionAsync` puts both fact lists on `ResultError.Facts`. About 8 lambdas in areas
  3, 4 and 7 change their return type (one batch edit; no behaviour change). This replaces the earlier note "callers pass the facts on
  to the exception they throw" and the earlier `CompilerErrorDescription` name.
- `CallBindingCheck.FormatRefusal` has 5 product callers in area 3/4 engines (`AddMemberCallBindingCheck` x3, `MemberMoveEngine`,
  `ChangeSignatureEngine`, all `throw new InvalidArgumentException(FormatRefusal(...))`). Migration-first: a new
  `CallBindingCheck.RefusalException(...)` returns the `InvalidArgumentException` with a `ReadTargetHint` fact; `FormatRefusal` is
  `[Obsolete("Use RefusalException")]`, the 5 sites move in one slice, the old one is removed last.
- `LoopLatchFilter.ReadFailure` and `LoopAssistTracker.ExtractErrorText` read only `errorData.message`; `ResponseHint.Text` is the
  purpose, not the call. Both gain a reader that formats the first `NextCall` hint (`Tool` + `Arguments`) when the message has no
  `Next step:` line. Correct test homes: `Tests.Server/LoopLatchTests.cs` (asserts `Does.EndWith("Next step from its last failure: "
  + ...)`), `Tests.ModelEval.ErrorVariants/LoopAssistTrackerTests.cs`. `LoopAssist` has one `NextStepText` use plus its call.
- `RepeatedRejectionFollowNextStep` (WFES, " The next step below lists the options.") points at the removed line: reworded to point at
  the hints. `QualifyCrefsReport.ToOutcome` and `TestCategoryApplyReport.ToOutcome` copy `Error.Message` into success payloads:
  after this plan it is the diagnosis only; no change (Advanced, low likelihood).
- Fact placement and the surface ratchet: facts in `Common` or `Engines.Core` are "shared" for `SharedFactSurfaceTests`, which fails
  with `NEW-GAP toolset|FactType|Key` unless `docs/known-hint-surface-gaps.txt` has a reviewed row. Rule for the steps: a gap row is
  added only for a toolset on which the fact's tool is not callable (read the toolset JSON in `Common/ToolSurface/Shipped/`); any other
  NEW-GAP is a defect. Facts in `Engines.Basic`/`Services.Basic`/`Rendering` are not checked. `MissingMethodHint`,
  `ExtensionLookupHint` and `SupersededFileHint` must live in `Engines.Core` (their producer `CompilerErrorLookupHelper` is there; the
  analyzer renders its own `DeleteFile` through `EditNextStep`);
  `ExistingFileNameHint` in `Common.NotFound`; `EditNextStep` and the analyzer's facts in `Engines.Basic`.
- Every renderer needs `SampleFacts` covering each key (`FactRendererSampleTests`), a rendered hint or a pending reason per sample
  (`FullSurfaceHintTests`; a pending sample adds a row to `docs/generated/hint_gaps.md`, regenerate it), and exactly one renderer per
  fact (`FactRendererCoverageTests`; a fact with no producer does not fail). So a fact and its renderer land in the same step.
- `Rendering` references only `Tools.Basic` and `Engines.BuildTest`, and sees Common, Engines.*, Services.Basic and Tools.Core
  through them; it cannot see `internal` types. `CallArgs` classes exist for `ReadFile`, `Member` (only `Operation`), `Search`; the
  steps add `RenameSymbol`, `ChangeSignature`, `MethodSignature`, `ChangeAccessibility`, `ReplaceSnippet`, `DeleteFile`, `WriteFile`,
  `CreateFile`, `GetOperationDetail`, `UndoChange`, `QuerySymbolRelationships` and the missing `Member` parameters (strings or enums,
  `CallArgsCatalogTests`).
- The `ResultErrorExceptionRatchetTests` scanner is syntactic and cannot count target-typed `new(...)`. The earlier default "the ratchet
  counts target-typed `new(`" is withdrawn: all 21 target-typed throws (`MoveFileError`, `Refuse`) are converted with the 45 and the
  step checks that `Search(mode: text, query: "ResultErrorException")` finds none in `Services.Basic/FileEdits`.
- `EngineToolNameRatchetTests` is a new scanner class (the existing one covers `Services.*` and two identifiers); it reuses
  `RepoSourceScan` and `SourceCountBaseline`. A below-layer file's `using RoslynSentinel.Services.Core.Hints;` row in
  `docs/known-services-namespace-users.txt` goes stale (fails) when its last use goes: rows for `ValidateAndApplyService`,
  `WriteToolAdviceHelper`, `CallBindingCheck`, `EditImpactAnalyzer`, `CompilerErrorLookupHelper` are removed by their steps.
- Overlap: `plan_engines_mixed_test_files_organization` (APPROVED 7808a0808, not implemented) touches none of this plan's test files;
  shared files only: `docs/known-long-message-pins.txt` and `Tests.Support.Basic/TestEngines.cs` (this plan edits :102, that plan adds
  factories). Both refresh the pins file: each step regenerates it, never hand-merges.

## Risks and open decisions

All 10 questions are settled (Decision log); none is open.

- Unverified at plan time (each is settled by the step that meets it, not by an owner decision): whether `ChangeSignature` accepts the
  `ValidationRejectionDescriber` primary constructor (step 11 default: edit the declaration and two construction sites); which of
  `WholeFileWriteService` `apply.Error` and the `MoveSetRefusedException` catch is which (step 12 reads both); the exact wire shape of
  `hints[]` items for the new reader (step 8 reads an existing golden first); whether `ToolGuidanceCollector` double-counts a rendered
  fact (step 6 checks once in `EditNextStepRendererTests`); wire goldens under `Tests.Server/Resources/Golden/wire` (checked in step 9).
- Low-likelihood edges (CLAUDE.md): Advanced and Experimental gate callers keep dead `ActiveToolSurface?` fields with a `// TODO:`;
  `QualifyCrefsReport` and `TestCategoryApplyReport` copy a rejection `Message` into success payloads (diagnosis only after this plan);
  re-raise copies in `WorkspaceFileEditService` drop `Trace` and `AttachedDetail` (unchanged); `CoreRefactoringService` catches
  `ResultErrorException or TargetIneligibleException` around `RetargetForwarderCallers` (untraced, unchanged); with
  `ROSLYNSENTINEL_RESULT_MARSHALLER=off` returned errors arrive without rendered hints (as in area 1).
- Growth, related and listed (final direction check): typed `ImpactDescription` and `ValidationFailureText` replacing a tuple and a
  string, the dead `EditImpactGate.DescribeAsync` removed, `CallBindingCheck.RefusalException`, `MemberSourcePaging` continuation fact,
  `suggestedTool` field removed from the verdict wire (Q10), the mapper label and log change (Q4).
