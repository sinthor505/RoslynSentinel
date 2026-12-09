# Plan: remove statusMessage, warningDetails and top-level findings from the result envelope

**Status:** IMPLEMENTED 2026-12-08. 16 steps: 6a48c04c, 7f1694e0, 3183aa9f, eabb1cb6, 19a61a82, d1ffdfcf, 27daecb0, 9618b77e, 664dcd4b, eca819f6, f9bdd2a2, bbc956c8, 56867256, 0b814f76, 0f42829c, 726233c2, 3570d248 (ratchet fix abe791e2). Full suite green at 410df6c8.

**Part of:** [proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md),
Phase 4.1e step 6 plan 2.

## Problem

`SentinelCallToolResult` still carries `statusMessage`, `warningDetails` and `findings`. None was designed as a general
slot and each collected unrelated content (census below). Remove them, so that successive plans have no envelope slot to
add to. Sibling: [plan_result_envelope_paging_and_counts.md](plan_result_envelope_paging_and_counts.md).

Non-goals: payload `*Note` and warning strings; Build/RunTest payload rework (Phase 4.2b); services returning DTOs
(step 7); the single `data` slot (step 8); error facts moving to `hints` (proposal D35, step 8).

It worked when: the three members are gone, every message that did not merely repeat a field is an `otherData` item,
every reader is moved, `Build` is clean and no test fails.

## Decision

`S` numbers are this plan's; `proposal D` numbers are the proposal's. Inherited: proposal D5, D34, D35, D40, D54 and the
section 5 rules (green after each change; text checks become code or field checks).

- 2026-12-08, owner direction: an offloaded result keeps useful data inline with the pointer.
- S1 (question 1): one plan; green after each step; the work can stop after any step.
- S2 (question 2): the Build and RunTest sites move here; Phase 4.2b may reshape them.
- S3 (question 3): error facts stay appended to `message` until step 8.
- S4 (question 4): payload `*Note` strings are out of this plan.
- S5 (owner): when in doubt, content stays on the payload DTO, not the envelope, for later pruning. No per-message
  question about whether it matters.
- S6 (question 24, owner): the list is named `otherData`; anything in it needs review. Write results rename their
  `findings`; analysis `findings` stay.
- S7 (question 6; replaces proposal D17, D20): text that is not plain repetition becomes an `otherData` item. No new hint
  machinery.
- S8 (question 10; replaces proposal D15 for evidence notes): not-found evidence and refusal findings go in
  `errorData.otherData`.
- S9 (question 15): no model eval.
- S10 (question 19): fix both bare-pointer defects, word a stored-files response as complete, keep `changeId`, `status`
  and `hints` in a bare pointer.
- S11 (question 21): lock the envelope with a key registry test and a checklist line; payload names are not policed.
- S12 (question 23): list and string payloads that need `otherData` become a named result type.
- S13 (owner): the roadmap and layering cleanup come first; wire changes and non-exact text are accepted.
- S14 (question 25, owner-approved exception to design checklist item 6): `otherData` items are free text with a source
  until the pruning review.
- S15 (question 26; changes S1's per-field slicing): steps are sliced by file. Stopping midway leaves some tools moved
  and others not.
- Probe (2026-12-08): no step relies on a tool removing assignments; sites are edited per file. `RenameSymbol` dry runs
  passed: `T:RoslynSentinel.Common.Finding` to `OtherDataItem` (44 files, file renamed),
  `P:RoslynSentinel.Common.ApplyChangesResult.Findings` (11 files),
  `P:RoslynSentinel.Common.AppliedChangeSummary.Findings` (3 files, a positional record property).
- Readiness (plan-design): independent review clean at 09470b56 (three rounds; the last finding, a missing source name in
  step 11, was fixed as the reviewer proposed).

## Current design

Wire, success: `{"isError":false,"successData":{...,"otherData":[{source,message,severity}]},"hints":[...]}`.
Wire, failure: `{"isError":true,"errorData":{errorCode,message,...,"otherData":[...]},"hints":[...]}`.

Simplest alternative, rejected: delete the three fields and their text; facts held nowhere else would be lost.

Implementer defaults:

- Disposition: drop a write that repeats a field; otherwise add an item. Existing source strings are kept; a new source is
  the tool name or the one given in the step. Severity `Info`, except former `warningDetails`, which is `Caution`.
- Every new source string is a constant in the nested `OtherDataItem.Sources` class, all declared by step 2; later steps
  only reference them and do not edit that file. Tests use the constants.
- `otherData` is omitted when empty, is cuttable by the pager but never chosen as the paged sequence, is not counted as
  result items, and never carries `[ResultRecords]`.
- One list per response: where a payload nests an `ApplyChangesResult`, extra items merge into the nested list; otherwise
  they go on the payload. Lists merge through `OtherDataItem.Merge`, never replace.
- A wrapped payload is wrapped on every success, not only when it has items. No new file in the root `Common` namespace.
- Tests assert on `Source`, never on message text.
- Marshaller mode `off` keeps `otherData` (it is payload), unlike hints.

## Execution rules

Run mode: Batched. About 30 production files, repeated moves and test updates per step need supervision.

- Green after every step: `Build` of the whole solution with 0 errors and the step's test classes pass. A class listed
  that fails for the moved content is updated in the same step by `test-writer`.
- Wire goldens: lanes never regenerate them. The dispatcher regenerates once after each step or pair (`RunTest` of
  `WireGoldenTests` with `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS=1`, which writes then fails on purpose), reviews the diff and
  reruns.
- Baseline: 0 failing tests (plan 1, ba131007). One `Build`/`RunTest` at a time.
- Overlap: no session holds files in this area (2026-12-08). The guidance audit session may edit the design review
  checklist; step 16 re-reads it.
- At most two lanes at once, on disjoint files and test files. Never pair steps 8 and 9, 10 and 13, or 11 and 12.
- Placement: steps in the four classes over 1500 lines (5, 8, 9, 11) only remove or move writes; no new members there.
  New `Common` members attach to types already there; no new `Common` file.
- Hot path (steps 4 and 15): no extra serialization pass; step 15 measures the text already composed.

| Step | What | Lane | Effort |
| --- | --- | --- | --- |
| 1 | Rename to `OtherDataItem` / `OtherData` | implementer-sweep, 3 dispatches | M |
| 2 | `OtherData` on result types, interface, merge helper (no callers) | implementer-senior | M |
| 3 | Wrapper result types (no callers) | implementer-senior | M |
| 4 | Core: lists on the wire, evidence to `errorData`, pager | implementer-senior | M |
| 5 | `RefactoringStructuralService` | implementer, 2 slices | M |
| 6 | Tool helpers, extraction/docs and signature services | implementer | S |
| 7 | Core refactoring, move-and-obsolete, project admin | implementer | S |
| 8 | `WholeFileWriteService` | implementer | S |
| 9 | `WorkspaceFileEditService` | implementer, 2 slices | M |
| 10 | Symbol navigation and relationships, zero-hit check | implementer-senior | M |
| 11 | `WorkspaceReadNavigationService` | implementer, 2 slices | M |
| 12 | Build/test and Git services | implementer | S |
| 13 | Remaining tool classes and the health report | implementer, 4 slices | M |
| 14 | Delete the three members and their readers | implementer-senior | M |
| 15 | Bare-pointer defects and pointer contents | implementer-senior | M |
| 16 | Key registry test, checklist, docs, final run | implementer-senior, test-writer | M |

Order: 1, 2, 3, 4. Then 5, 6, 7, 8, 9, 10, 12, 13 (pairs as allowed above); 11 after 10; 14 after 5-13; 15 and 16 after
14.

Size: 52 `statusMessage`, 18 `warningDetails`, 46 envelope `Findings` and 7 `ResultError` write sites; about 430 test
lines.

Short names: SB = `RoslynSentinel.Services.Basic`. Line numbers are as of 9625e5ff; find sites by member, not by line.

## Key tests

| Decision | Test | Asserts |
| --- | --- | --- |
| S6 | `CreateFileDeleteFileTests` (existing, updated) | chokepoint items are at `successData.otherData` with their source |
| S7 | per-step classes | each moved message appears as an item with its source constant |
| S8 | `NotFoundEvidenceWiringTests` (existing, updated) | evidence is at `errorData.otherData`; no top-level `findings` |
| S10 | `ToolResultMarshallerDetachedTests.AtThreshold_StaysInline` (new) | no bare pointer when the `largeResult` block would cross the threshold |
| S10 | `ToolResultMarshallerOnModeTests.ManyItems_KeepsChangeIdAndStatus` (new) | `changeId` and `status` inline |
| S10 | `LargeResultOffloadFilterHandlerTests` (existing key-set pin, updated) | exact pointer keys |
| S11 | `EnvelopeKeyRegistryTests.SerializedKeys_MatchRegistry` (new) | envelope and stamp keys equal the listed set |
| S12 | `SearchModeTests`, `BatteryTwentyTwoTests`, `UndoChangeTests`, `LoadSolutionWaitTests` (updated) | the payload is an object with the named member |
| step 5 | `DeclarationModifierTests.ChokepointAndOwnItems_BothKept` (new) | both sources present |
| step 6 | `RenameSymbolRenamesFileTests.Rename_KeepsWriteItems` (new) | the chokepoint source is present |
| step 7 | `ChangeSignatureDescriptionAndRefusalTests.Items_Merge` (new) | both sources present |

## Steps

### Step 1 - Rename the record and its properties
- Done: 6a48c04c
- Files: those `RenameSymbol` changes; `docs/known-common-root-namespace-files.txt` (line 41 names `Finding.cs`).
- Depends on: none
- Effect: behaviour-changing: write results serialize `otherData` instead of `findings`.
- Change: `RenameSymbol` `T:RoslynSentinel.Common.Finding` to `OtherDataItem`; then `Findings` to `OtherData` on
  `AppliedChangeSummary`, `ApplyChangesResult`, `ApplyOutcome`, `ImpactReport`, `ResultError` (all in
  `RoslynSentinel.Common`). The envelope's own `Findings` and `StackOverflowReport.Findings` stay. Update string asserts on
  the old key (`Tests.Engines.Basic/EditAttributionFindingsSurfaceTests.cs:74` and goldens).
- Done when: `Build` 0 errors; `EditAttributionFindingsSurfaceTests`, `CommonFamilyNamespaceRatchetTests`,
  `CreateFileDeleteFileTests`, `WireGoldenTests` pass.
- Defaults: comments are updated only where they name the renamed symbol with `cref`.
- Effort: M

### Step 2 - OtherData on result types
- Done: 7f1694e0
- Files: `Common/Finding.cs` (renamed `OtherDataItem.cs`), `Common/LargeResultHelper.cs`,
  `Common/ValidateAndApplyService.cs`, `RoslynSentinel.Git/GitResult.cs` (base class, 14 subclasses) and the declaring
  files of `TestRunResult`, `DiagnosticReport`, `DiagnosticsSummaryResult`, `DiagnosticSummary`, `CallersSearchResult`,
  `ImplementationsSearchResult`, `ReferencesSearchResult`, `SymbolListResult`, `TextSearchResult`, `EnvelopePageResult`,
  `MethodSourceResult`, `FileOutlineResult`, `MemberSourceViewResult`, `ReplaceSnippetResult`, `WorkspaceHealthReport`,
  `SubAgentResult`, `ToolsetChange`, `SourceTransformResult`, `RenameSymbolView`, `StackOverflowReport`,
  `NamespacePathMismatchReport`.
- Depends on: 1
- Effect: text-neutral.
- Change:
  - nullable `List<OtherDataItem> OtherData` (init) on each, omitted when null;
  - `IOtherDataResult` (new, declared in `OtherDataItem.cs`) with `object WithOtherData(IReadOnlyList<OtherDataItem> items)`
    returning a copy with the items merged; each type above and `AppliedChangeSummary`, `ApplyChangesResult`,
    `ImpactReport` implement it;
  - public `OtherDataItem.Merge(existing, added)` (new) from the private `ValidateAndApplyService.MergeFindings`
    (`:283`), used there;
  - nested `OtherDataItem.Sources` (new) with these constants, each value equal to its name: `Member`,
    `DeleteUnusedSymbol`, `CreateFile`, `Search`, `QuerySymbolRelationships`, `GetTypeInfo`, `GetLargeResult`, `RunTest`,
    `Git`, `RunScanDetector`, `ExtractMembers`, `ApplyMethodCodeTransform`, `McpToolsetControl`, `SubAgent`,
    `ComprehensiveHealth`. Other sources a step names (`ModifyModifier`, `MemberSource`, `RestoreState`, `FileResolved`,
    `ReadFile`) already exist as literals and stay as written;
  - `NamespacePathMismatchReport` is a class with setters, so its `WithOtherData` copy is written by hand;
  - `LargeResultHelper.OtherDataKey = "otherData"` (new).
- Done when: `Build` 0 errors; `ToolReturnShapeRatchetTests` passes.
- Defaults: a positional record gets an optional last parameter. A type that cannot take the member is a RESCOPE.
- Effort: M

### Step 3 - Wrapper result types
- Done: 3183aa9f
- Files (new, one per type): `RoslynSentinel.Engines.Basic`: `SymbolSearchResult`, `TypeMembersResult` (beside
  `SymbolLocation`, `TypeMemberDetail`); `RoslynSentinel.Tools.Advanced`: `ScanDetectorResult`; SB/FileEdits:
  `FileSourceResult`, `UndoChangeResult`; SB/Navigation: `SymbolRelationshipsResult`; SB/ProjectAdmin:
  `LoadSolutionResult`.
- Depends on: 2
- Effect: text-neutral.
- Change: all implement `IOtherDataResult` and declare the nullable `OtherData` member. `FileSourceResult` {filePath, startLine, endLine, totalLines, source,
  lineEndings omitted when null}, camelCase on the wire as today (`SequencePager` and `SequenceMessages` read them), no
  `[ResultRecords]`; `SymbolSearchResult` {matches}; `SymbolRelationshipsResult` {relationships (list, omitted when
  null), plus a `[JsonExtensionData]` dictionary so the broaden-on-empty per-kind lists stay arrays directly under
  `successData`}; `TypeMembersResult` {members}; `ScanDetectorResult` {items}, for list-returning detectors only;
  `UndoChangeResult` {message}; `LoadSolutionResult` {message}. `[ResultRecords]` on `matches`, `relationships`,
  `members`, `items`.
  NEW-DTO: each (Result). Evaluated: `SymbolListResult` - declaration entries, not locations; `MethodSourceResult` and
  `MemberSourceViewResult` - member-shaped, no line range of a file; no existing type holds a scan, undo or load result.
  Wire impact: new tool output field(s).
- Done when: `Build` 0 errors.
- Defaults: no further members.
- Effort: M

### Step 4 - Core: the lists reach the wire
- Done: eabb1cb6
- Files: `Common/SentinelCallToolResult.cs`, `Common/AppliedChangeSummary.cs`, `Common/Data/ImpactReport.cs`,
  `Common/ToolResultMarshaller.cs`, `Server.Advanced/CallToolFailureHandler.cs`, `Common/SequencePager.cs`,
  `Common/LargeResultHelper.cs`, `Rendering/RenderingResultMarshaller.cs` (only if the interface change needs it).
- Depends on: 2
- Effect: behaviour-changing: write-safety items, refusal items and not-found evidence appear inside `successData` or
  `errorData`.
- Change: remove `[JsonIgnore]` from `OtherData` on `AppliedChangeSummary`, `ImpactReport`, `ResultError`; remove the
  envelope `Findings` fallback to those lists; add `WithAddedErrorItems(items)` to `IFindingsEnvelope` beside
  `WithAddedFindings`; `WithNotFoundNotes` uses it and `ToFailureResult` sets `ResultError.OtherData` (null when empty).
  With no `errorData`, evidence goes to the payload if it is `IOtherDataResult`, else it is dropped. `SequencePager`'s
  default sequence rule and `LargeResultHelper.CountResultItems` skip `OtherDataKey`.
- Done when: `Build` 0 errors; `NotFoundEvidenceWiringTests`, `EditEffectNoteWiringTests`,
  `EditAttributionFindingsSurfaceTests`, `CreateFileDeleteFileTests`, `SequencePagerTests`, `StaleReadGuardTests`,
  `FoldPendingGuardTests`, `EolChokepointConversionTests`, `WireGoldenTests` pass.
- Defaults: execution rules.
- Effort: M

### Step 5 - RefactoringStructuralService
- Done: 19a61a82
- Files: SB/Refactoring/RefactoringStructuralService.cs (1572 lines).
- Depends on: 4
- Effect: behaviour-changing.
- Change: slice a (drops): `StatusMessage` :516, :611, :744, :755, :928, :987, :1057, :1300, :1303, :1414, :1513;
  `WarningDetails` :873. Slice b: drop `StatusMessage` :166, :345; move `Findings` :156, :166, :345 (merge with the
  chokepoint list, source `ModifyModifier`), :694 (`MemberSource`) and `WarningDetails` :756 (`Member`).
- Done when: `Build` 0 errors; `DeclarationModifierTests`, `MemberAddReplaceViewTests`, `MemberRemoveTests`,
  `MemberAddManyTests`, `MemberSingleDeclarationTests`, `MemberLocalFunctionViewTests`,
  `MemberRefactoringMissTargetTests` pass.
- Defaults: execution rules.
- Effort: M

### Step 6 - Tool helpers, extraction/docs, signature services
- Done: d1ffdfcf
- Files: `RoslynSentinel.Engines.Basic/RefactoringToolHelpers.cs`, SB/Refactoring/RefactoringExtractionDocsService.cs,
  SB/Refactoring/RefactoringSignatureService.cs.
- Depends on: 4
- Effect: behaviour-changing.
- Change: drop `StatusMessage` at RefactoringToolHelpers :77, :90, :119, :154; ExtractionDocs :137, :150, :229, :232;
  Signature :372, :409, :600. Also fix RenameSymbol's success return (Signature :304-322), which puts `apply.OtherData`
  nowhere: set it on `RenameSymbolView.OtherData`.
- Done when: `Build` 0 errors; `RefactoringToolHelpersTests`, `UsingDocsTypedMemberTests`,
  `RenameSymbolRenamesFileTests`, `CodeTransformToolsOutcomeTests`, `MemberRefactoringMissTargetTests` pass.
- Defaults: execution rules.
- Effort: S

### Step 7 - Core refactoring, move-and-obsolete, project admin
- Done: 27daecb0
- Files: SB/Refactoring/CoreRefactoringService.cs, SB/FileEdits/MoveFileCopyAndObsolete.cs,
  SB/ProjectAdmin/WorkspaceProjectManagementService.cs.
- Depends on: 3, 4
- Effect: behaviour-changing; LoadSolution returns `LoadSolutionResult`.
- Change: move `Findings` at Core :338, :388 (merge), :589 (merge), :727 (merge); drop :553 and MoveAndObsolete :100;
  move ProjectAdmin `WarningDetails` :1046 (`DeleteUnusedSymbol`) and `Findings` :866 (`RestoreState`); both LoadSolution
  success returns use the wrapper.
- Done when: `Build` 0 errors; `ChangeSignatureDescriptionAndRefusalTests`, `MoveMemberSuccessTests`,
  `MemberRemoveTests`, `LoadSolutionForceReloadRestoreTests`, `LoadSolutionWaitTests`,
  `LoadSolutionForceReloadRestoreIntegrationTests`, `LoadSolutionHandWrittenCsprojRestoreIntegrationTests` pass.
- Defaults: execution rules.
- Effort: S

### Step 8 - WholeFileWriteService
- Done: 9618b77e
- Files: SB/FileEdits/WholeFileWriteService.cs (1623 lines).
- Depends on: 4
- Effect: behaviour-changing.
- Change: move `Findings` at :114 (merge), :480 (merge), :1286, :1315, :1429, :1451, :1574, :1596; drop :182 and the
  `DiffHunkAnalyzer` copy at :1100-1108 (`diffHunkFindings` stays). The `{result,diff}` anonymous shapes keep their shape;
  items go to `result.otherData`. The :411 and :421 refusals lose the message "Note:" copy of an item.
- Done when: `Build` 0 errors; `CreateFileDeleteFileTests`, `MoveFileSetTests`, `MoveFileProjectEdgeTests`,
  `StaleReadWriteToolsTests` pass.
- Defaults: execution rules.
- Effort: S

### Step 9 - WorkspaceFileEditService
- Done: 664dcd4b, eca819f6
- Files: SB/FileEdits/WorkspaceFileEditService.cs (2694 lines). Slice a: ReadFile family. Slice b: undo, snippet, create.
- Depends on: 3, 4
- Effect: behaviour-changing; ReadFile returns `FileSourceResult`, UndoChange `UndoChangeResult`.
- Change: a: move `StatusMessage` :824, :863, :1030, :1078 and `Findings` :916 (`MemberSource`), :1029, :1068, :1077
  (`FileResolved` / `ReadFile`). At :1069 keep only the `statusNote` part as an item: drop the outline and line-range
  re-query advice, which would sit beside the `largeResult` cursor
  (`SequenceLargeResultPagingTests.SequencePage_CarriesOneConsistentCursor_AndNoReQueryHintFromTheStoredTool`).
  b: move `Findings` :565, :1638, :1908, :2530 and `StatusMessage` :2673 (`CreateFile`); drop :2671.
- Done when: `Build` 0 errors; `ReadFileTests`, `ReadFilePagingLoopTests`, `ReadFileRecordsObservedTests`,
  `GetMethodSourceTests`, `FileBareNameAutoResolveTests`, `CreateFileDeleteFileTests`,
  `ReplaceSnippetNoTypeLeftGuardTests`, `SequenceLargeResultPagingTests`, `UndoChangeTests`,
  `UndoChangeCreatedAndValidationTests`, `UndoChangeConcurrentEditTests`, `EditEffectEmitterTests`,
  `MemberAddManyUndoTests`, `EditEffectMoveSignatureEmitterTests`, `EditEffectDeleteFileEmitterTests`,
  `EditEffectSeedAtLoadTests`, `ReplaceRangeTests`, `SemanticFindReplaceConstructionTests`, `NearMissAutoCorrectTests`,
  `EditImpactSpanAttributionTests`, `ReplaceSnippetRenameLiftTests`, `StaleReadWriteToolsTests` pass.
- Defaults: execution rules. Tests that reflect on an anonymous `source` property are updated to the typed result.
- Effort: M

### Step 10 - Symbol navigation, relationships, zero-hit check
- Done: f9bdd2a2
- Files: SB/Navigation/SymbolRelationshipService.cs, SB/Navigation/SymbolNavigationService.cs,
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`, SB/Navigation/WorkspaceReadNavigationService.cs
  (`IsZeroHit`, :1413-1425, only).
- Depends on: 3, 4
- Effect: behaviour-changing; LocateSymbol, Search symbol mode, QuerySymbolRelationships, Search attribute mode and
  GetTypeInfo members return wrappers.
- Change: move SymbolRelationship `StatusMessage` :105, :115, :363, :376, :407, `WarningDetails` :151, :160, `Findings`
  :361, :405; SymbolNavigation `StatusMessage` :133, `WarningDetails` :330, `Findings` :125; drop `Findings` :249
  (`ImpactReport` now serializes its list). The `symbolKind` note (Tools :244) is added with
  `IOtherDataResult.WithOtherData`, or to `errorData` on a failure. `IsZeroHit` sees through the new wrappers. Sources:
  `Search` (including the `FindReferences`, `LocateSymbol` and `symbolKind` writes), `QuerySymbolRelationships`,
  `GetTypeInfo`.
- Done when: `Build` 0 errors; `SearchModeTests`, `LocateSymbolIncludeTestsTests`, `LocateSymbolNotFoundCandidateTests`,
  `FindReferencesIncludeTestsTests`, `SymbolNavigationMissTests`, `ConstructionSiteFindingsTests`,
  `ZeroHitSearchHintToolTests`, `BatteryTwentyTwoTests`, `WireGoldenTests` pass.
- Defaults: execution rules.
- Effort: M

### Step 11 - WorkspaceReadNavigationService
- Done: bbc956c8
- Files: SB/Navigation/WorkspaceReadNavigationService.cs (2236 lines). Slice a: method source, outline, GetLargeResult.
  Slice b: ListAll, text search, zero hit.
- Depends on: 10
- Effect: behaviour-changing.
- Change: a: move `Findings` :396, :459, :542, `StatusMessage` :1856 (the page message, becomes a `GetLargeResult` item),
  `WarningDetails` :1857, :1982 (`GetLargeResult`; the page size loop measures them). b: move `StatusMessage` :668, :677,
  :685, :689, :1330, :1346, `WarningDetails` :669, :1347, `Findings` :1331 (dedupe against :1330), :1409
  (`AddZeroHitEvidence`, through `IOtherDataResult`). New source for every status and warning write in slice b, the
  `ListAll` ones included: `OtherDataItem.Sources.Search`.
- Done when: `Build` 0 errors; `SearchSolutionTextRecoveryHintTests`, `SearchSolutionTextIncludeTestsTests`,
  `ListAllIncludeTestsTests`, `GetLargeResultTests`, `EnvelopeLargeResultPagingTests`, `SequenceLargeResultPagingTests`,
  `ReadFilePagingLoopTests`, `GetMethodSourceTests`, `GetFileOutlineNestedShapeTests`, `FileBareNameAutoResolveTests`,
  `SearchModeTests`, `BatteryTwentyTests`, `OrientationBreakerFilterTests`, `ZeroHitSearchHintToolTests`,
  `WireGoldenTests` pass.
- Defaults: execution rules. `ZeroHitSearchHintToolTests:149-175` builds `List<string>` payloads with envelope findings;
  rework it onto a wrapper.
- Effort: M

### Step 12 - Build/test and Git services
- Done: 56867256
- Files: SB/BuildTest/WorkspaceBuildTestService.cs, SB/GitOps/GitService.cs, SB/GitOps/GitRemoteService.cs.
- Depends on: 4
- Effect: behaviour-changing.
- Change: drop `StatusMessage` :481, :484, :557, :583; at :582 move the parts no field states (re-run call, zero-match,
  all-skipped; source `RunTest`) and drop the stale-suite sentence (`TestRunResult.FullSuiteStale` states it); move
  `Findings` :120, :130, :481 (`errorData`); Git `WarningDetails` :187, :209, :210, GitRemote :113 and `Findings` :187,
  :209 (source `Git`).
- Done when: `Build` 0 errors; `RunTestTests`, `RunTestIncompleteHintTests`, `BuildDiagnosticsAttributionFindingsTests`,
  `GitToolsSmokeTests`, `GitStatusRenameHintTests`, `GitStatusAttributionFindingsTests`, `GitCommitHashRaceTests`,
  `GitRevertTrailerTests`, `BatteryTwentyTests` pass. The Git and RunTest classes are existing out-of-process fixtures.
- Defaults: execution rules.
- Effort: S

### Step 13 - Remaining tool classes and the health report
- Done: 0b814f76
- Files: a: `Tools.Advanced/ScanTools.cs`, `Tools.Advanced/AdvancedRefactoringTools.cs`,
  `Tools.Experimental/CodeTransformTools.cs`. b: `Tools.Advanced/QualityTools.cs`, `Tools.Basic/ServerStatusTools.cs`,
  `Tools.Basic/ToolsetControlTools.cs`. c: `Tools.Advanced/SubAgentService.cs`,
  SB/ProjectAdmin/WorkspaceHealthMiscService.cs. d: `Common/Data/ComprehensiveHealthReport.cs`,
  `Engines.Advanced/HealthOrchestrationEngine.cs`.
- Depends on: 3, 4
- Effect: behaviour-changing; list-returning scan detectors return `ScanDetectorResult` (`stack_overflow_risks` and
  `namespace_path_mismatches` keep their report types and use their own `OtherData`).
- Change: move ScanTools :89, AdvancedRefactoring :462, CodeTransform :510, ToolsetControl :88, SubAgent :100,
  HealthMisc :222; drop Quality :102 and ServerStatus :162. Delete the positional `StatusMessage` of
  `ComprehensiveHealthReport`; the report gains `OtherData` and the interface, and `HealthOrchestrationEngine` (:170)
  puts whichever text it built (timeout or completed) there as one item, source `ComprehensiveHealth`. The non-blank
  assert at `Tests.Battery.Advanced/BatterySixteenTests.cs:180` becomes a check for that source.
- Done when: `Build` 0 errors; `ScanDetectorRuleMapTests`, `BatteryTwentyTwoTests`, `CodeTransformToolsOutcomeTests`,
  `McpToolsetControlTests`, `OrchestrationTests`, `HealthOrchestrationEngineTests`, `SolutionWideFunctionalTests`,
  `ProjectStructureMissAdvancedTests`, `AnalyzerRulesToolLevelTests`, `ScanToolsFailureTests` pass.
- Defaults: execution rules.
- Effort: M

### Step 14 - Delete the members and their readers
- Done: 0f42829c
- Files: `Common/SentinelCallToolResult.cs`, `Common/ToolResultMarshaller.cs`,
  `Server.Advanced/LargeResultOffloadFilter.cs`, `Common/OffloadPointerResult.cs`, `Common/SequenceMessages.cs`,
  `Common/WirePathRewriter.cs`, `scripts/Get-NotFoundRecoveryReport.ps1`, `scripts/New-WireResultGoldens.ps1`; the
  interface rename (`RenameSymbol`) also changes `Rendering/RenderingResultMarshaller.cs` and
  `Tests.Server/LargeResultHelperBudgetTests.cs`.
- Depends on: 5-13
- Effect: behaviour-changing: the three keys leave the wire.
- Change: delete `Findings`, `WithAddedFindings` (keeping `WithAddedErrorItems`; rename the interface
  `IErrorItemsEnvelope`), `WarningDetails`, `StatusMessage`; delete the marshaller's raw `warningDetails` writers (:305,
  :379, :401-406), appending the detach text to an existing `largeResult.message`; remove the key from the pointer,
  `SequenceMessages` and `WirePathRewriter.MessageKeys`; the report script reads old and new shapes.
- Done when: solution `Build` 0 errors; test projects `Tests`, `Tests.Server`, `Tests.Tools.Basic`,
  `Tests.Tools.Advanced`, `Tests.Git` pass; goldens regenerated.
- Defaults: a remaining reference to a deleted member means an earlier step missed a site; move it by the same rule.
- Effort: M

### Step 15 - Bare-pointer defects
- Done: 726233c2
- Files: `Common/ToolResultMarshaller.cs`, `Server.Advanced/LargeResultOffloadFilter.cs`,
  `Common/OffloadPointerResult.cs`.
- Depends on: 14
- Effect: behaviour-changing.
- Change: in `FinishDetachedAsync`, measure the composed text including the `largeResult` block before choosing the
  inline path; word the stored-files message as "the result is complete" with the stored size in characters.
  `OffloadPointerResult` gains nullable top-level `changeId`, `status`, `hints`, copied by the filter from
  `successData.changeId` or `successData.result.changeId`, `successData.status` when present, and the root `hints`.
- Done when: `Build` 0 errors; `ToolResultMarshallerDetachedTests`, `ToolResultMarshallerOnModeTests`,
  `LargeResultOffloadFilterHandlerTests` pass, including the new cases in "Key tests".
- Defaults: an over-budget case that cannot be fixed within these files is reported, not worked around.
- Effort: M

### Step 16 - Registry test, rule, docs, final run
- Done: 3570d248 (the unfiltered final run is left to the main session)
- Files: `RoslynSentinel.Tests.Server/EnvelopeKeyRegistryTests.cs` (new), `Server.Advanced/HaltStamp.cs`,
  `Server.Advanced/WorkspaceStaleStamp.cs`, `Server.Advanced/ToolCallEcho.cs`,
  `docs/current/references/reference_design_review_checklist.md`, `reference_tool_response_pipeline.md`,
  `.claude/skills/dispatch-implementer/SKILL.md`, `docs/current/TODO.md`, the proposal's ownership table, stale comments
  naming the removed keys (`ResultPager`, `SummarizeListResult`, `SentinelCallToolResult`, `DocumentEditResult`,
  `GitStatusResult`, `GitTruncationWarnings`, `WorkspaceBuildTestService`, `WorkspaceReadNavigationService`,
  `LargeResultOffloadFilter`).
- Depends on: 14, 15
- Effect: text-neutral.
- Change: first turn every top-level key literal in `HaltStamp`, `WorkspaceStaleStamp` and `ToolCallEcho` into a
  constant (text-neutral). The test collects the envelope type's serialized property names by reflection, plus the key
  constants of `TransportStamp` (public) and of those three (internal ones read by reflection), compares them with one
  expected list, and asserts that the camelCased `OtherData` property name equals `OtherDataKey`. Checklist item:
  "No new envelope key without an explicit owner decision; content with no clear home goes on the payload as
  `otherData`." Add a TODO entry for the later `otherData` and payload pruning review.
- Done when: `Build` 0 errors; unfiltered `RunTest` 0 failures; no production reference to the deleted members and no
  `"statusMessage"` or `"warningDetails"` JSON key literal.
- Defaults: execution rules.
- Effort: M

## Out of scope

See non-goals under Problem. Also: a path field on items; a payload slot-name check; Claude Code's truncation of large
error results (INBOX 2026-12-08).

## Risks and open decisions

- Wrapped payloads (checked 2026-12-08): only tool methods and tests read them; no harness, AgentLoop, PlanStepRunner or
  script parses the success payload. Model-eval graders were not checked (S9: no eval).
- Test-line breakage in steps 4-13 is predicted from reading assertions, not run.

## Slot census (2026-12-08; input to the later pruning review)

- Origins: `warningDetails` 2d735962 (a text search warning about a regex-like literal); `findings` 742367d5 (breaker and
  diff analyzer problems were only logged); `statusMessage` fcc41907 (summary lifted out of the payload, deliberately
  duplicated for a proof of concept).
- Payload DTOs: 312 properties with 93 side-channel-like names across 201 types.
- Transcripts 11-24 to 12-08: 4,477 cut responses, 4 bare pointers.
