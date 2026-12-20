# Plan: move, signature, extraction and rename report typed facts

**Status:** IMPLEMENTED 2026-12-20. 15ae220be, a65e6d57d, 4bd8095ac, 282fa3e22, 5faf11ef2, 9333cf0dc, 0a59bc52b,
a8a751a2d, a66b6bf3c, e44bdf5e6, da74af920, 45d88b64b, 28561a000.

**Part of:** [roadmap for the layering fix and the project splits](../plan_roadmap_layering_and_project_splits.md), Phase 5,
area plan 4 (move, signature, extraction, rename).

## Problem

Engines and services of this area name MCP tools in the text they write, which puts tool-surface knowledge below
`Tools.*`. The roadmap's Phase 5 area table counts 27 hint lines and 28 `ResultErrorException` sites (text survey of
2026-12-18). Re-measured 2026-12-19: 30 `ToolCallHint` lines and 24 `ResultErrorException` sites in the files of this
plan. The roadmap's 28 included 5 sites area plan 3 has since taken and 3 area plan 6 takes.

## Original intent

Confirmed by the owner 2026-12-19. Only the owner changes this section.

- **Goal:** the engines and services of move, change signature, extraction and rename report typed facts, and
  `Rendering` writes the next step as a ready call. A named target that does not exist throws.
- **Non-goals:** splitting large files or moving them between projects, the shared lookup and throw helpers (area plan
  6), Advanced engines and services (area plan 7), new features.
- **It worked when:** this area's files have no `ToolCallHint` use, no callable check and no `ResultErrorException`,
  the shrink-only baselines are lowered, `Build` reports 0 errors, the tests pass, and callers get the same information
  (wording free).
- **Parent target state:** engines and services are a library; only `Rendering` names tools
  ([Target state](../plan_roadmap_layering_and_project_splits.md#target-state)).

## Decision

- 2026-12-19, question 1 (owner): the original intent above is correct.
- 2026-12-19, question 2 (owner, answered in the area plan 5 session and recorded in its Decision log): area plan 5
  takes `BasicRefactoringEngine` whole, split by whole file; this plan takes `CoreRefactoringService` whole. Why: no
  file is converted by both plans.
- 2026-12-19, question 3 (owner): this plan takes both `QualifyCrefsService` and `TestCategoryTaggingService`. Why: no
  area plan named them, and they convert the same way.
- 2026-12-19, question 4 (planner, toward target state): `PreviewCallSite.SuggestedFix` separates data from advice. The
  advice half is settled by question 9.
- 2026-12-19, question 5 (planner, toward target state): every `ChangeSignature` refusal throws and
  `ChangeSignatureResult.Error` goes. Why: all are pure failures, and the only product caller already rethrows them.
- 2026-12-19, question 6 (planner, toward target state): only next-step advice becomes facts; statements of what happened
  stay on the payload. Why: the roadmap keeps content with no clearer home on the payload.
- 2026-12-19, question 7 (planner): start after area plan 2 is closed and area plan 3 steps 1-12 are on master. Met
  (`b2101b733`, `a62d9c50d`).
- 2026-12-19, question 9 (owner, reopens question 4): the per-row retry advice is dropped. `PreviewCallSite` keeps
  `Receiver`, `BlockReason` and `Candidates`; the ledger entry loses `SuggestedFix`; "initialize the new field with the
  same constructor arguments" moves into `BlockReason` as plain text. Why: the advice reaches the wire only through the
  ledger list, after the move is applied, when retrying `MoveMember` no longer works.
- 2026-12-19, question 8 (planner, probes):
  - `ReplaceSnippet(action: validate)` with two `batchEdits` of the identical line
    `        Assert.That(result.Error, Is.Null, result.Error);` plus trailing newline, empty `newContent`, each with its
    own `withinMember`, in `ChangeSignatureCallBindingTests.cs`: no diagnostics. `validate` shows no diff, so the
    indentation of the following line was not observed
    ([blocker](../../blockers/closed/blocking_error_replacesnippet_deletion_doubles_next_line_indent.md): full leading indent
    plus the line break deletes cleanly).
  - `MoveType(typeName: ChangeSignatureResult, destination: ownFile, targetFolder: .../SignatureEdit, dryRun: true)` on
    `BasicRefactoringEngine.cs`: validated; 29 lines leave the file, the new file gets 34 lines and keeps namespace
    `RoslynSentinel.Engines.Basic.TypeFiles`. `MoveType` is off on claude-lean; enable it with `McpToolsetControl` and
    disable it after.

- 2026-12-19, readiness round 1 (planner):
  - `RenameSymbol(dryRun: true)` of `PreviewCallSite.SuggestedFix` to `Receiver` (by `contextSnippet` on the record line):
    5 files change; the ledger entry's own `SuggestedFix` and the group's are not touched.
  - No lookup of a named target silently succeeds in this plan's files. The `return null` paths of
    `ChangeSignatureEngine` (`GetChangeSignatureTargetShapeAsync`, `ResolveChangeSignatureTargetAsync`) are pre-reads
    followed by the engine's refusal, so nothing else converts.
  - The record-policy refusal stays a string and becomes tool-free wording ("rename the record's positional parameter as a
    symbol, or edit the record's parameter list"). No `RecordParameterEditHint`: a ready call would need a new name that
    is not known, and `Member(remove)` on a positional parameter is unproven.
  - The ledger note's policy sentence becomes the fact behind it (`ScopedOperationLedgerEngine.IsBlocked`): "While the
    ledger is open, writes to files with no unresolved entry are refused."

Designer defaults (2026-12-19):

- Own-parameter advice with a ready retry becomes `RetryInputsHint`, and own-tool message prefixes go (area plan 3's
  rule). Advice with no value to retry with stays a plain statement.
- A refused retarget phase keeps its block reason in a tool-free warning that says the retarget can be run later as a
  separate step, switched on on demand on a lean toolset, and adds the `RetargetForwarderCallers` call when that tool is
  callable. A call to an uncallable tool renders no hint (parent "Target state" history, 2026-12-15).
- A method or constructor that does not exist in `ChangeSignature` throws `NotFoundException` (code changes from
  `TargetIneligible`).
- `MoveTypeCallArgs` lives in `Tools.Basic` although the tool is in `Tools.Advanced`: `Rendering` does not reference
  `Tools.Advanced`. It carries a comment saying so.
- The TODO.md items "Migrate hint-like notes to `Hints`" (this area's advice only) and "RetargetForwarderCallers
  unresolved sites name no retry call" are folded in.
- No file is split first (roadmap, Phase 5).

- 2026-12-19, final direction check: no drift from "Original intent" or the parent's target state. Growth is related (the
  two orphan services, the two folded TODO.md items). No owner-approved checklist exception.
- 2026-12-19, Readiness (plan-design): independent review clean at 6a8bf276d (round 1: 7 blocking and 6 minor, fixed;
  round 2: all fixed, 2 blocking and 2 minor new, settled by the planner from the reviewer's evidence).

## Current design

Files (`ToolCallHint` lines / `ResultErrorException` sites):

- `Engines.Basic`: `MemberMoveEngine` (11/0), `ChangeSignatureEngine` (6/0), `ChangeSignatureWrapper` (1/0),
  `SignatureEditEngine` (3/0), `MemberSelection` (3/0), `ChangeSignaturePrimaryConstructor` (1/0).
- `Services.Basic/Refactoring`: `CoreRefactoringService` (1/14), `RefactoringSignatureService` (3/6),
  `RenameSymbolMessages` (1/0), `QualifyCrefsService` (0/2), `TestCategoryTaggingService` (0/2) and their reports.

Left to area plan 5: `BasicRefactoringEngine` (except the `ChangeSignatureResult` record, which this plan moves out),
`SolutionStructureEngine`, `ChangeNamespaceEngine` and the `MoveType` and `PreviewMoveFileToNamespaceFolder` service
members. This plan owns the service sites that pass on the errors of `RenameSymbolAsync` and
`ChangeNamespaceEngine.PlanAsync`; area plan 5 changes neither result shape.

Facts reused: `RetryInputsHint`, `ReadTargetHint`, `DeclarationNotFoundHint`, `UndoChangeHint`, `BatchEditHint`,
`LedgerHint`. New: `AccessibilityChangeHint`, `TypeMoveHint`, `NameSearchHint`, `TypeFileSyncHint`,
`ForwarderRetargetHint`. New CallArgs: `SyncTypeAndFilename`, `RetargetForwarderCallers`,
`MoveType`.

Wire changes (listed, not asked):

- Refusal messages lose tool names and calls; the ready calls arrive in `hints`.
- `ChangeSignature` on a missing method or constructor reports `NotFound`.
- The ledger list loses `suggestedFix`; `blockReason` gains the initialization sentence.
- The refused-retarget warning names no tool.
- The ledger note states what an open ledger refuses instead of telling the caller what to do.
- The refused `ChangeSignature` with skipped call sites carries those sites in `structuredDetail`.
- Undo calls, the file-sync sentence and the retarget call become new `OtherData` items with facts; the notes and
  descriptions that held them lose the call.
- Own-tool message prefixes go.

Out of scope: the ready calls `ResidualMentionSummarizer` builds through `LargeResultHints.FetchCall` (result delivery,
roadmap Phase 6).

## Design review (checklist items 1-7, 13-15, 2026-12-19)

1. Named types: new facts are records; the one anonymous return in `MoveAllTypesToFilesCore` becomes a named record. Pass.
2. One definition: each tool route lives in one renderer; error codes stay on the exception types. Pass.
3. Reuse: listed under "Current design"; a new record only where no existing fact carries the values. Pass.
4. Layering and size: `MemberMoveEngine` and `ChangeSignatureEngine` are over 1500 lines and mostly lose text; new records
   go in their own files. Pass.
5. Blast radius: the largest is removing `ChangeSignatureResult.Error` (about 157 test lines, one product caller). The
   next change to a route's wording touches one renderer. Pass.
6. Structured: every next step is a fact; no message text is matched. Pass.
7. Simplest version: facts only where a ready call works; the per-row advice is dropped, not typed. Pass.
8. to 11. Tests: the table below; in-process fixtures only, no new out-of-process work, structured asserts. Pass.
12. Slices: pairs touch disjoint source files; the shared baselines and every build go through the dispatcher. Pass.
13. No new envelope key. Pass.
14. Direction: moves toward the parent's target state. Pass.
15. Generated: ratchet baselines and `hint_gaps.md` are written by their tests. Pass.

## Tests and measurement

No eval, host work or baseline run: nothing is judged against a number. No tool description, parameter or schema changes,
so the schema budget is unaffected. Ratchet baselines only shrink.

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `MoveSignatureFactRendererTests` (new; step 2) | rendering | each new fact renders its call when callable, nothing when not | `RenderContext` lambda | tool and arguments | one row per fact and state |
| `ChangeSignaturePhaseCharacterizationTests.UnknownMethod_ThrowsNotFound` (new; step 7) | engine | missing method is `NotFound` | existing fixture of the class | exception type, `ErrorCode` | passes |
| `ChangeSignature*Tests` refusal tests, `AssertRefused`, `ResultStatusTests` (updated; step 7) | engine | every refusal throws | existing | exception type, `ErrorCode`, `Facts` | passes |
| `MoveMemberStaticnessTests`, `MoveMemberCallBindingTests`, `MoveMemberRefusalTests`, `MoveMemberNotFoundTests`, `MoveMemberOverloadFallbackTests` (updated; step 4) | engine, tool | move refusals carry facts | existing | fact type and fields | passes |
| `PreviewInstanceMoveCallSitesTests`, `MoveMemberOverloadFallbackTests`, `MoveMemberPreservesUntouchedTextTests`, `MoveMemberStaticnessTests` (updated; step 5) | engine | resolved rows carry `Receiver`; unresolved rows carry none and a `BlockReason` | existing | `Receiver`, `Status`; the initialize sentence through a shared constant | passes |
| `ExtractMembersOverloadRefusalTests`, `ChangeSignaturePrimaryConstructorTests`, `MemberRefactoringMissMethodTypeTests`, `MoveMemberNotFoundTests` (updated; step 6) | engine, tool | selection, miss and constructor refusals carry facts | existing | fact type, not tool name | passes |
| `RenameSymbolSnippetRouteTests`, `RenameSymbolRenamesFileTests` (updated; step 8) | tool | rename refusals and the file-sync advice carry facts | existing | fact type and fields, candidate rows, `ErrorCode` | passes |
| `AmbiguousNameTargetCoreToolTests`, `ChangeSignatureDescriptionAndRefusalTests`, `MoveMemberUnresolvedSitesTests`, `MoveMemberToolCollateralRefusalTests` (updated; steps 7, 9) | tool | error codes unchanged by the throw conversion | existing | `ErrorCode`, structured detail | passes |
| `RetargetForwarderCallersToolTests.NoInitializerOption_CarriesDeriveRetry` (new; step 9) | tool | unresolved sites carry the `deriveInitializers` retry | existing fixture of the class | fact fields | passes |
| `QualifyCrefsToolTests`, `QualifyCrefsProjectMissTests`, `TestCategoryApplyTests`, `TestCategoryApplyProjectsTests`, `TestCategoryTaggingMissTests`, `TestCategoryTaggingToolTests` (updated; step 10) | tool | refusals keep codes; undo advice is a fact | existing | `ErrorCode`, fact type | passes |
| `MoveSignatureHintRenderingTests` (new, beside `MemberEditHintRenderingTests`; step 11) | server | a thrown `MoveMember` refusal and a `RenameSymbol` file-sync finding reach `hints[]` with complete calls; an ambiguous snippet rename renders one call per candidate | existing render-route harness | hint tool and arguments | passes |

The retarget catch (step 9) gets no dedicated test: it catches the `SentinelException` base type, and no existing fixture
makes the retarget phase refuse.

Existing gates: `FactRendererCoverageTests`, `FactRendererSampleTests`, `FullSurfaceHintTests` (regenerate
`docs/generated/hint_gaps.md`), `SharedFactSurfaceTests`, `CallArgsCatalogTests`, `ResultErrorExceptionRatchetTests`,
`ServiceToolNameRatchetTests`, `EngineToolNameRatchetTests`, `LayeringRatchetTests`.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `MemberMoveEngine` | exists |
| type | `ChangeSignatureEngine` | exists |
| type | `ChangeSignatureWrapper` | exists |
| type | `SignatureEditEngine` | exists |
| type | `MemberSelection` | exists |
| type | `ChangeSignatureResult` | exists |
| type | `PreviewCallSite` | exists |
| type | `CallSiteLedgerEntry` | exists |
| type | `CoreRefactoringService` | exists |
| type | `RefactoringSignatureService` | exists |
| type | `RenameSymbolMessages` | exists |
| type | `QualifyCrefsService` | exists |
| type | `TestCategoryTaggingService` | exists |
| type | `RetryInputsHint` | exists |
| type | `ReadTargetHint` | exists |
| type | `DeclarationNotFoundHint` | exists |
| type | `UndoChangeHint` | exists |
| type | `BatchEditHint` | exists |
| type | `WriteRefusal` | exists |
| path | `RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureResult.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/MoveSignatureFactRendererTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Server/MoveSignatureHintRenderingTests.cs` | absent (new); not git-ignored |
| probe | `ReplaceSnippet` batched identical-line deletion | probe record: Decision 2026-12-19, question 8 |
| probe | `MoveType` of `ChangeSignatureResult` | probe record: Decision 2026-12-19, question 8 |
| probe | `RenameSymbol` of `PreviewCallSite.SuggestedFix` | probe record: Decision 2026-12-19, readiness round 1 |
| number | `(Select-String -Path RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs -Pattern 'new ResultErrorException').Count` | 14 |
| number | `(Select-String -Path RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs -Pattern 'new ResultErrorException').Count` | 6 |
| number | `(Select-String -Path RoslynSentinel.Services.Basic/Refactoring/QualifyCrefsService.cs -Pattern 'new ResultErrorException').Count` | 2 |
| number | `(Select-String -Path RoslynSentinel.Services.Basic/Refactoring/TestCategoryTaggingService.cs -Pattern 'new ResultErrorException').Count` | 2 |
| number | `(Select-String -Path RoslynSentinel.Tests.*/ChangeSignature*Tests.cs -Pattern 'Assert\.That\(\w+\.Error, Is\.Null').Count` | >= 110 |
| slice | Step 3: 1 operation, 15 files, 117 call sites, 2 projects, 30 tool calls | within tier S3 |

## Execution rules

Run mode: Batched (orchestrator per batch); 11 steps in 3 batches (1-3 preparation, 4-7 engines, 8-11 services and
close-out).

- `Build` 0 errors after every step. A code step updates the tests that stop compiling or assert the old text (same
  dispatch); new test classes are part of the step that creates the behaviour. The dispatcher runs tests, implementers do
  not. Test baseline: 0 failures. One `Build`/`RunTest` at a time; no solution-wide test run.
- Every converting step removes its own lines from `docs/known-service-tool-names.txt`,
  `docs/known-engine-tool-names.txt`, `docs/known-result-error-exceptions.txt`, `docs/known-services-namespace-users.txt`
  (a stale line fails `LayeringRatchetTests`), `docs/known-handwritten-tool-hints.txt` and
  `docs/known-exception-code-uses.txt`, and refreshes `docs/known-long-message-pins.txt`
  (`ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`).
- A new `IEngineHint` and its `FactRenderer<T>` (with `SampleFacts`) land in the same step. A fact's `Facts` property is
  `[JsonIgnore]`; CallArgs parameters are strings or enums. A `docs/known-hint-surface-gaps.txt` row is added only for a
  toolset on which the fact's tool is not callable.
- Engine and service text is tool-free. A call the code cannot build renders with placeholders where
  `ToolCallHint.Format` already does; otherwise plain wording.
- A converted throw keeps today's `ErrorCode` and `StructuredDetail` unless a step says otherwise.
- Plan-wide default: behaviour a step does not specify is a RESCOPE, not an extra.
- Overlap: run `ListAgents` before step 1. Area plan 3 is closed (master `6a8bf276d`); area plan 5 edits other members
  of `BasicRefactoringEngine`. A baseline conflict is resolved by regenerating, not by hand. In a pair, the dispatcher
  alone edits the baselines and builds.

| Step | Lane | Effort | Pairs with |
| --- | --- | --- | --- |
| 1 move `ChangeSignatureResult` | implementer-senior | S | - |
| 2 new facts, renderers, CallArgs | implementer-senior | M | 3 |
| 3 delete the success-check lines | implementer-sweep | S | 2 |
| 4 move refusals | implementer-senior | M | 8 |
| 5 call-site rows and ledger | implementer-senior | M | 10 |
| 6 signature edit, selection, primary constructor | implementer-senior | M | - |
| 7 `ChangeSignature` throws | implementer-senior | L | - |
| 8 rename service | implementer-senior | M | 4 |
| 9 core refactoring service | implementer-senior | L | - |
| 10 crefs and test-category services | implementer-senior | S | 5 |
| 11 close-out | implementer-senior, dispatcher | S | - |

## Steps

### Step 1 - Move `ChangeSignatureResult` to its own file
- Files: `RoslynSentinel.Engines.Basic/TypeFiles/BasicRefactoringEngine.cs` (the record only),
  `RoslynSentinel.Engines.Basic/SignatureEdit/ChangeSignatureResult.cs` (new).
- Depends on: none.
- Effect: text-neutral.
- Change: enable `MoveType` (`McpToolsetControl`), then
  `MoveType(typeName: "ChangeSignatureResult", destination: ownFile, targetFolder: <SignatureEdit>)`; disable it after.
  The namespace stays.
- Done when: `Build` 0 errors.
- Defaults: lower-risk option on a tie; unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 15ae220be, a65e6d57d. "The namespace stays" did not hold: the Engines.Basic folder-namespace ratchet requires
  `RoslynSentinel.Engines.Basic.SignatureEdit`, which the second commit sets.

### Step 2 - New facts, renderers and CallArgs
- Files: new fact files (`AccessibilityChangeHint`, `TypeMoveHint` in `Engines.Basic/MemberMove`; `NameSearchHint` in
  `Common/NotFound`; `TypeFileSyncHint`, `ForwarderRetargetHint` in
  `Services.Basic/Refactoring`), one renderer file per fact in `Rendering`, three CallArgs files in `Tools.Basic`,
  `RoslynSentinel.Tests.Server/MoveSignatureFactRendererTests.cs` (new), `docs/generated/hint_gaps.md`.
- Depends on: none.
- Effect: text-neutral (no producer yet).
- Change:
  - `AccessibilityChangeHint(FilePath, Name)` renders `ChangeAccessibility`.
  - `TypeMoveHint(FilePath, TypeName)` renders `MoveType(filePath, typeName, destination: ownFile)`.
  - `NameSearchHint(Mode, Query)` renders `Search(mode, query)`.
  - `TypeFileSyncHint(FilePath)` renders `SyncTypeAndFilename(filePath)`.
  - `ForwarderRetargetHint(FilePath, ClassName)` renders
    `RetargetForwarderCallers(filePath, className, removeForwarders: true)`.
  - Read each tool's parameter list before writing its CallArgs; reuse the existing `ChangeAccessibility` and `Search`
    ones. Each new record's edit `reason` carries a `NEW-DTO:` block (role `Item`; evaluated `RetryInputsHint` and
    `ReadTargetHint`, which cannot carry these values; for `NameSearchHint` also `SolutionSearchHint` (a workspace path),
    `SymbolListHint` (a kind, not a name) and `ReferencesSearchHint` (references mode only)).
- Done when: `Build` 0 errors; `MoveSignatureFactRendererTests` and the existing gates pass.
- Defaults: a renderer returns nothing when its tool is not callable.
- Effort: M
- Done: 4bd8095ac. `hint_gaps.md` did not change.

### Step 3 - Delete the `Error, Is.Null` success checks
- Files: the 15 `ChangeSignature*Tests.cs` files that hold such a line.
- Depends on: none.
- Effect: text-neutral (tests only; the property still exists).
- Change: delete every `Assert.That(<x>.Error, Is.Null...);` line whose `<x>` is a `ChangeSignatureResult` (117 lines).
  `Search(mode: text, includeTests: true)` gives each line's `enclosingMember`; delete with `ReplaceSnippet` `batchEdits`
  (20 per call), `oldContent` = the full line with leading indent and trailing line break, empty `newContent`,
  `withinMember` set. Leave asserts that expect an error, `Assert.That(result.IsError, Is.False, ...)`, and `.Error` of
  other record types (`ChangeSignatureRenameStage` results).
- Done when: `Build` 0 errors; the edited fixtures pass; `Git(diff)` of the test files shows only removed lines (an
  over-indented next line shows as a changed line and is fixed; `Build` does not catch it).
- Defaults: a test left with no assert keeps a `Changes` assert if it has one, else is reported.
- Effort: S
- Done: 282fa3e22 (116 lines; no test left without an assert). The 117th, `planned.Error` in the
  `ChangeSignatureRenameStageTests.ChangeAsync` helper, goes with step 7.

### Step 4 - Move refusals
- Files: `MemberMoveEngine.cs` and the tests listed for this step.
- Depends on: 2.
- Effect: behaviour-changing: the retries move to `hints`.
- Change, by member:
  - `RequireKeepModeEligible`, `RequireNoStayingUsers`: `TargetIneligibleException` with `AccessibilityChangeHint`.
  - `RequireNoReducedExtensionCalls`: `TypeMoveHint`.
  - `RefuseUnselectableMemberKinds`: the `MoveType`/`MoveMember` mentions become plain statements; the retry without
    unselectable names is `RetryInputsHint(set: memberNames)`.
  - `RequireNoUnmovedDependencies`, the base-type pull-up refusals: `RetryInputsHint(set: memberNames)` with the same
    names today's text lists (every overload, or the companions); keep `StructuredDetail`.
  - `MoveInstanceMembersAsync` stranded-site refusal: two `RetryInputsHint` (`callSiteFixups` with a placeholder value;
    `oldMember: keepAsDeprecatedWrapper`); the forwarder-receiver refusal: `RetryInputsHint(set: forwarderReceiver)`.
  - Other own-parameter advice with a ready retry ("omit forwarderReceiver", "use oldMember remove", pick another
    `targetClassName`) becomes `RetryInputsHint`: an omission uses `Remove`, a value the engine does not know is a
    placeholder such as `<existing class>`.
- Done when: `Build` 0 errors; `ToolCallHint` remains only in `PreviewInstanceMoveCallSitesAsync` and
  `BuildIntroduceFieldSuggestion`; the listed tests pass.
- Defaults: retry purposes are one sentence, tool-free.
- Effort: M
- Done: 5faf11ef2. An extension method whose file is already named after its class gets no `TypeMoveHint` (the move
  would change nothing); the refusal lists the call sites.

### Step 5 - Call-site rows and ledger
- Files: `PreviewCallSite.cs`, `MemberMoveEngine.cs`, `Common/OperationLedger/LedgerEntryBase.cs`, and the tests that read
  `SuggestedFix` on a preview row or ledger entry.
- Depends on: 4.
- Effect: behaviour-changing: the ledger list loses `suggestedFix`.
- Change: `RenameSymbol` `PreviewCallSite.SuggestedFix` to `Receiver` (filePath, `contextSnippet` = the record line,
  `symbolName`); only `Valid` rows set it. `MoveMemberStaticnessTests` replays a row's retry: delete the replay and its
  advice asserts, keep the `Status` and `BlockReason` asserts. The
  `DestinationNotCreatedYet` and `NoCandidateIntroducible` rows stop building advice; delete
  `BuildIntroduceFieldSuggestion` and append to the latter's `BlockReason` "Initialize the new field with the same
  constructor arguments as the current receiver." (a public constant the tests use). Remove `SuggestedFix` from `CallSiteLedgerEntry` and its construction
  in the engine. `UnresolvedCallSiteGroup.SuggestedFix` is a different field and stays.
- Done when: `Build` 0 errors; `ToolCallHint` finds nothing in `MemberMoveEngine.cs`; the listed tests pass.
- Defaults: a test that asserted advice text on an introducible-field row asserts `BlockReason` contains that constant;
  on any other row, that `BlockReason` is non-empty.
- Effort: M
- Done: 9333cf0dc.

### Step 6 - Signature edit, member selection, primary constructor
- Files: `SignatureEditEngine.cs`, `MemberSelection.cs`, `ChangeSignaturePrimaryConstructor.cs`, `MemberMoveEngine.cs`
  (`SelectMembers` callers), `Engines.Advanced/.../StructuralRefactoringEngine.cs` (the one caller),
  `ExtractMembersOverloadRefusalTests.cs`, `ChangeSignaturePrimaryConstructorTests.cs`,
  `MemberRefactoringMissMethodTypeTests.cs` (asserts "finds the name as text"), `MoveMemberNotFoundTests.cs` (asserts
  `MoveMember(`).
- Depends on: 2, 5.
- Effect: behaviour-changing.
- Change:
  - `SignatureEditEngine`: drop the ambiguous-case `retryCall` lambda (candidate rows carry calls); the name `Search` text
    becomes `NameSearchHint` beside the existing miss facts; the parameter `GetMethodSource` pointer becomes
    `ReadTargetHint`; "MethodSignature(remove) only supports the last parameter" loses the tool name.
  - `MemberSelection`: ambiguous and did-you-mean retries `RetryInputsHint(set: memberNames)`; the `GetFileOutline`
    pointer `DeclarationNotFoundHint(NoSimilarName, filePath)`. Then `ChangeSignature` removes `toolName` from
    `SelectMembers` (`verb` stays; only `StructuralRefactoringEngine` passes `toolName`).
  - `ChangeSignaturePrimaryConstructor`: the container refusal `RetryInputsHint` removing `containerName`;
    `RecordPolicyRefusal` returns the tool-free wording from the Decision log (step 7 only throws it).
- Done when: `Build` 0 errors; `ToolCallHint` finds nothing in the three files; the listed tests and the
  `SignatureEditEngine` tests pass.
- Defaults: `ChangeSignature` refuses to remove a parameter the body still uses (area plan 2, Q8 probe), so first delete
  every use of `toolName` (the retry call it named is now a fact, and an own-tool message prefix goes), then remove the
  parameter.
- Effort: M
- Done: 0a59bc52b. Two refusals offer no retry where one would certainly be refused: a selection with a missing name that
  has no close match, and a primary-constructor container miss when several types have the name.

### Step 7 - `ChangeSignature` throws
- Files: `ChangeSignatureEngine.cs`, `ChangeSignatureWrapper.cs`, `ChangeSignatureMessages.cs`,
  `ChangeSignatureHierarchy.cs`, `ChangeSignatureRenameStage.cs`, `ChangeSignatureContracts.cs`,
  `ChangeSignatureResult.cs`, `CoreRefactoringService.cs` (the result consumer only), the `ChangeSignature*Tests`,
  `BugFixTests.cs`, `ResultStatusTests.cs`, `AmbiguousNameTargetCoreToolTests.cs`.
- Depends on: 1, 2, 3, 6.
- Effect: behaviour-changing: a missing method reports `NotFound`; retries arrive as `hints`.
- Change: `Refuse` and the refused phase result throw `TargetIneligibleException`; "method or constructor not found"
  throws `NotFoundException` with its facts. Wrapper refusals carry `RetryInputsHint(set: oldSignature=remove)`;
  `ChangeSignatureWrapper` returns only its reason clause. `BuildSignatureNarrowingMissAsync` carries
  `RetryInputsHint(set: methodName = the unique signature entry or the plain name)` and removes `containerName` when it
  did not narrow (today's rule); the primary-constructor case in `FindMethodOrPrimaryConstructorAsync` sets the plain
  `methodName` and removes `containerName`. The ambiguous `retryCall` lambda in `FindChangeSignatureTargetAsync` goes.
  The record-policy string is thrown as is. The method-group and skipped-site refusals put the skipped sites
  in `StructuredDetail`. `ChangeSignatureResult` loses `Error`, `IsError`, `Code`, `Message` and reports
  `Status => ResultStatus.Success`; the service's `result.Error` pass-on is deleted. Refusal tests use
  `Assert.ThrowsAsync` and drop their `Changes, Is.Empty` lines.
- Done when: `Build` 0 errors; `ToolCallHint` finds nothing in the signature files; the listed tests pass.
- Defaults: same `ErrorCode` except the not-found case.
- Effort: L
- Done: a8a751a2d. `ChangeSignatureResult` also lost `Facts` (it only carried refusal data) and is listed in
  `OperationResultCodeSweepTests.SuccessOnlyTypes`. A retry that would certainly be refused is left out.

### Step 8 - Rename service
- Files: `RefactoringSignatureService.cs`, `RenameSymbolMessages.cs`, `RenameSymbolSnippetRouteTests.cs`,
  `RenameSymbolRenamesFileTests.cs`.
- Depends on: 2.
- Effect: behaviour-changing.
- Change: `apply.Error` rethrows become `WriteRefusal.ToException`; the `RenameSymbolAsync` error and "no file changes"
  throw `TargetIneligibleException`; `ResolveRenameTargetBySnippetAsync` throws instead of returning a `ResultError`;
  the `projectName` pointer `NameSearchHint(symbol)`; the per-project ready calls `RetryInputsHint(set: projectName)`;
  the `ReadFile` call `ReadTargetHint` on the `NotFoundException`; in `ResolveRenameTargetBySnippetAsync` the ambiguous
  catch, the catch-all and `RenameSnippetCall` are deleted (candidate rows carry the calls; the server route maps and
  logs exceptions); the `SyncTypeAndFilename` sentence in `fileRenameNote` becomes an `OtherData` item with
  `TypeFileSyncHint`, the note keeps the reason; own-tool prefixes go; the unused `ActiveToolSurface` field and parameter
  go; the three "migrate to Hints" `// TODO:` comments on plain notes are removed.
- Done when: `Build` 0 errors; `ToolCallHint`, `ActiveToolSurface` and `ResultErrorException` find nothing in the two
  files; the listed tests pass.
- Defaults: same `ErrorCode`. Fixtures below the server assert facts and candidate rows, not rendered calls; the server
  renders the call per candidate (`CallToolFailureHandler`), which step 11 checks.
- Effort: M
- Note (2026-12-20, from step 2): `TypeFileSyncHint(FilePath)` renders a call that `SyncTypeAndFilename` refuses when the
  file declares several top-level types. Add the renamed type to the fact and pass it as `targetTypeName` (fact,
  renderer, CallArgs, `MoveSignatureFactRendererTests`) in this step.
- Done: a66b6bf3c. A dry run gets no file-sync item: the file does not declare the new name yet, so the call would be
  refused; the note keeps the reason.

### Step 9 - Core refactoring service
- Files: `CoreRefactoringService.cs`, `UnresolvedSitesMode.cs`, a new `MoveAllTypesPreview.cs` beside it,
  `ChangeSignatureDescriptionAndRefusalTests.cs`, `MoveMemberUnresolvedSitesTests.cs`,
  `MoveMemberToolCollateralRefusalTests.cs`, `RetargetForwarderCallersToolTests.cs`.
- Depends on: 2, 4, 7.
- Effect: behaviour-changing.
- Change:
  - Every `apply.Error`, plan, raw and unresolved-call-site rethrow becomes `WriteRefusal.ToException`, keeping detail and
    `OtherData`; the local `Refuse*` and argument errors throw `InvalidArgumentException`, keeping their facts.
  - `UnresolvedCallSitesRetrySentence` becomes three `RetryInputsHint` (`unresolvedSites=introduceThenForward`,
    `unresolvedSites=forwardUnresolved`, `callSiteFixups` with a placeholder); what stays in the message and in the
    group's `SuggestedFix` is the statement "methods only can keep a forwarder; a new target class leaves callers on
    forwarders; callSiteFixups keys are \"FilePath:Line\" with the literal path listed". `ForwardModeRefuseRetry` is
    deleted in favour of `RetryInputsHint(set: unresolvedSites=refuse)`. The other retries set `oldSignature=remove`,
    `oldMember=remove`, `unresolvedSites=refuse` or `autoResolveCallSites=true`, matching today's sentence.
  - The type-change batch text becomes `BatchEditHint`; `ChangeNamespace:` prefixes go.
  - `MoveAllTypesToFilesCore` returns a named record `MoveAllTypesPreview` (same properties, `NEW-DTO:` role `View`,
    implements `IHasFacts`) with `UndoChangeHint`; the description drops the call.
  - The ledger note keeps the count and replaces "resolve them before making unrelated changes" with the sentence in the
    Decision log.
  - `MoveMemberWithForwardingAsync`: the `TargetIneligibleException` rethrow sets `Facts = ex.Facts`; the retarget catch
    becomes `catch (SentinelException refusal)`; the warning names no tool (wording per the designer default) and a second
    `OtherData` item carries `ForwarderRetargetHint`; "Undo X first, then Y" becomes two `UndoChangeHint` items.
  - In `RetargetForwarderCallersTool`, when neither `introduceInitializers` nor `deriveInitializers` is given and sites
    stay unresolved, add `RetryInputsHint(set: deriveInitializers=true)`.
  - The unused `ActiveToolSurface` field and parameter go.
- Done when: `Build` 0 errors; `ToolCallHint`, `ActiveToolSurface`, `ResultErrorException`, `McpToolsetControl` and
  `ReplaceSnippet` find nothing in the file; the listed tests pass.
- Defaults: if `ToException` loses a field a test asserts, RESCOPE.
- Effort: L
- Done: e44bdf5e6. A forwarding retry is offered only when a trial move accepts it, and `ForwarderRetargetHint` is left
  out when the retarget would be refused again. The unused constructor parameter also left `CoreRefactoringTools`.
  The `deriveInitializers` retry followed in a later commit: the `RetargetForwarderCallers` tool gained the optional
  parameter (it combines with `introduceInitializers`, whose entries win), and the retry is offered only when a trial of
  the retried call resolves a further site and compiles.

### Step 10 - Crefs and test-category services
- Files: `QualifyCrefsService.cs`, `QualifyCrefsReport.cs`, `TestCategoryTaggingService.cs`,
  `TestCategoryApplyReport.cs` and their tests.
- Depends on: none.
- Effect: behaviour-changing: the undo calls move to `hints`.
- Change: argument errors throw `InvalidArgumentException` (a named scope or file that does not exist throws
  `NotFoundException` where today's code is `NotFound`); plan and all-failed errors become `WriteRefusal.ToException`
  keeping their detail. The computed `Note` of each report keeps the statement and the `ChangeIds` and loses the call;
  the service adds one `OtherData` item with `UndoChangeHint` per `ChangeId` through `WithOtherData`.
  `TestCategoryAppliedSummary` implements only `IOperationResult` today, so it gains `IOtherDataResult` and an
  `OtherData` property, as `QualifyCrefsSummary` has. "Pass dryRun:
  false to apply" becomes `RetryInputsHint(set: dryRun=false)`. Tests: `QualifyCrefsToolTests`,
  `QualifyCrefsProjectMissTests`, `TestCategoryApplyTests`, `TestCategoryApplyProjectsTests`,
  `TestCategoryTaggingMissTests`, `TestCategoryTaggingToolTests`.
- Done when: `Build` 0 errors; `ResultErrorException` and `ToolCallHint` find nothing in the four files; the fixtures pass.
- Defaults: same `ErrorCode`.
- Effort: S
- Done: da74af920. Also updated `ToolsBasicResultStatusTests` (the summary's new `OtherData` property). A retry that
  would otherwise write more than was asked only plans (`dryRun=true`); "Run with dryRun: true" also became a fact.

### Step 11 - Render route test and close-out
- Files: `RoslynSentinel.Tests.Server/MoveSignatureHintRenderingTests.cs` (new), the ratchet baselines,
  `docs/current/TODO.md`, `plan_roadmap_layering_and_project_splits.md`, this plan.
- Depends on: 3 to 10.
- Effect: text-neutral.
- Change: add the render-route tests; check by search that no file of this plan holds `ToolCallHint`,
  `ActiveToolSurface`, `ResultErrorException` or `NotImplementedException`; regenerate the baselines and `hint_gaps.md`;
  in TODO.md remove the RetargetForwarderCallers line and narrow the hint-notes line to what is left; update roadmap
  area row 4 (done; its file list; `QualifyCrefsService` and `TestCategoryTaggingService` moved here).
- Done when: `Build` 0 errors; the new test and the gates under "Tests and measurement" pass.
- Defaults: a leftover site is fixed if it is in a file of this plan, else listed for its area.
- Effort: S
- Done: 45d88b64b. Not text-neutral: the render-route tests found two refused calls, fixed in `ChangeSignatureEngine`
  (signature-miss rows name the plain method; a shared signature gets no retry) and `TypeFileSyncHintRenderer` (the
  purpose states that the file holding the target name must go first). The RetargetForwarderCallers TODO.md line was
  removed with the `deriveInitializers` retry (step 9).

## Out of scope

Area plans 5 to 7, including the 6 hint lines of `SemanticRefactoringEngine`, `StaticConversionEngine` and
`ThreadSafetyEngine`, which area plan 5 did not take and which go to area plan 7 (none is a move, signature, extraction
or rename route); class splits; `ResidualMentionSummarizer` ready calls (Phase 6); plain "what happened" notes on the
payload.

## Risks and open decisions

- Unverified (nothing was built): edit counts, that candidate rows render a `RenameSymbol` snippet call (step 11), and
  that
  `MoveMemberUnresolvedSitesTests` keep passing with the catch widened.
- Line-level detail came from a source read before area plan 3's steps 13-16; a step whose sites changed is adjusted, not
  re-designed.
