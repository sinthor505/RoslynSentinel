# Plan: Phase 6e - the rest of Common: hint machinery up, leftovers placed, roadmap Phase 6 closed

**Status:** IMPLEMENTED 2026-12-25. 9f8ad2291, bed55c599, f4cac0c1d, 0c598522a, bfcbe20a5, d456670df, 529172084, 23c211704, 21ac2078e, 7c6151e13, aef4f0520; `Common` went from 207 to 160 files and Phase 6 closes with four interim groups (17 files).

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 6, slice 6e (the last slice of Phase 6).

## Problem

After slices 6a to 6d and 6f, `RoslynSentinel.Common` still holds tool-layer code and unplaced leftovers (measured 2026-12-25 at 42c455de7):

- 207 `.cs` files. 30 declare the root namespace (`docs/known-common-root-namespace-files.txt`), 65 are hub stayers
  (`docs/known-common-hub-stayers.txt`).
- Tool naming below the tools: `ToolCallHint`, `ToolSignatureCatalog`, `ToolParameterSpec`, `ToolGuidanceCollector` and `LargeResultHints` sit in
  `Common`, and one engine file, `Engines.Core/EditApplication/AppliedChangeSummary.cs`, still writes tool calls into text
  (`docs/known-engine-tool-names.txt`, total 7). One static hook, `ToolCallHint.FallbackCatalogFactory`, remains.
- 16 delivery and wire types that lower layers use stayed after 6d, each with a `// TODO:` naming its user; 6 Lifecycle and Telemetry types likewise.
- `ToolEnums.cs` holds 50 enums for all layers in one file.

## Original intent

(Drafted 2026-12-25 from the roadmap's Phase 6, the 6a and 6d Decision logs and TODO.md; goal and non-goals owner-confirmed 2026-12-25.)

- **Goal:** finish Phase 6: the hint rendering and tool metadata leave `Common`, every remaining `Common` file is either moved to its home or
  confirmed as something the target state lists for `Common`, and the Phase 6 "Done when" is checked and met.
- **Hard requirements:** same information on the wire (roadmap Decision 2026-12-14); every slice compiles with its tests green; moves go through the
  tools; no new functionality in `Common`.
- **Aims:** no file in the root `RoslynSentinel.Common` namespace; no static hook left; the engine tool-name baseline at 0.
- **Non-goals:** the JSON layout flip (tool boundary plan 5, runs after this); taking `PersistentWorkspaceManager` apart; the DTO ownership catalog
  (its plan-design follows 6e); splitting engines and tools into smaller area projects.
- **Parent target state:** roadmap "Target state": `Common` owns configuration, paths, small shared helpers and DTOs, shared error types, the result
  contract and the workspace interfaces, and never names a tool or holds significant functionality.
- **It worked when:** `Common` holds only what "Target state" lists, nothing at or below `Services.*` names a tool, and the baselines above are
  empty or carry an owner-accepted reason per line.

## Decision

- Carried in from earlier plans (owner, 2026-12-20): `ToolEnums.cs` is split by target home, about 17 engine and Git enums to a `Common.Vocabulary`
  sub-namespace and about 33 service-only ones to `Services.Core`. `ToolOption`, `ToolOptionTag` and `SupportsBatching` are kept as they are
  (intended metadata about tools).
- **2026-12-25 (owner):** goal and non-goals confirmed. Scope (question 1) stays open until the measured numbers are in; the owner leans towards
  cheap moves only, with the rest listed with reasons.
- **2026-12-25, question 2 (decided; wire change toward the target state):** `AppliedChangeSummary` and `ResidualMentionSummarizer` report typed facts
  and `Rendering` writes the calls, following `UndoChangeHint` with `UndoChangeHintRenderer`. The advice moves from `successData.note` and the
  residual-mention `details` strings to `hints`. `ResidualMentionDetailStore` keeps storing through `LargeResultHelper`.
- **2026-12-25, question 3 (decided; the layering leaves one home):** `ToolCallHint`, `ToolSignatureCatalog`, `ToolParameterSpec`,
  `ToolGuidanceCollector` and `LargeResultHints` go to `Tools.Core`, because `Tools.Advanced`, `Tools.Experimental` and `Tools.SubAgent` call
  `ToolCallHint` and cannot see `Rendering` or `Server.Advanced`. `ToolCallHint.FallbackCatalogFactory` stays: its builder needs the MCP schema patcher in
  `Server.Advanced`. So the aim "no static hook left" is not met.
- **2026-12-25, probe (server build 42c455de, `MoveFile` with `dryRun: true`, `update`, both add flags true, nothing written):**
  - Validated with no edit first, 14 files: to `Engines.Core` `LinkedDocuments`, `ChangedContentOptions`, `SelectionRules`, `WirePathOptions`; to
    `Services.Basic` `DocPathGuard`, `LiftRenamesOptions`, `MemberReadDefaultOptions`, `ReadFilePagingOptions`; to `Git` `GitFailedException` (see the next entry); to
    `Services.Core` `SummarizeListResult`, `ReadEnvelope`; to `Engines.Advanced` `ContentHasher`, `ContentHashAttributeGenerator`; to
    `Services.Advanced` `FailureSummary`.
  - The `SymbolWireResolver` chain (12 files) to `Engines.Core`: refused with one pin, the cref in `Lookup/ISymbolResolver.cs`. The compile check
    comes after the cycle check, so later blockers are not excluded.
  - Left behind for a small reason: `WirePathRewriter` (one cref in `Data/ChangedFile.cs`), `OperationItemRecord` (crefs in `ApplyChangesResult.cs`),
    `LmStudioClient` (one cref in `LlmOptions.cs`, one test class), `HaltInfo` (one test class), `ErrorPolicyClassifier` with `ErrorPolicyIntentTable`
    (crefs in `SentinelException.cs` and `MissingTargetKinds.cs`, one test class), `FailureRouter`, `ToolGraph` and `ItemFailure` (each other, one test class).
  - `ToolCallHint` and `LargeResultHints` to `Tools.Core`: the reported pins are all in `AppliedChangeSummary.cs`.
- **2026-12-25, `GitFailedException` (decided):** goes to `RoslynSentinel.Git`, not `Services.Basic`. [plan_query_kind_result_shapes](plan_query_kind_result_shapes.md)
  (draft), Step 5, adds `GitRootLocator` in `Git`, which throws it. Probe, same settings: `dry_run_ok`, one caller file rewritten.
- **2026-12-25, question 1 (owner, "as recommended"): tool-layer code plus everything cheap.** About 49 of 207 files leave `Common`. The group that needs a
  redesign (document-lookup text, write refusals, large-result store, child process) stays, each file with a reason.
- **2026-12-25, question 4 (owner, "as recommended"; replaces the 2026-12-20 enum split for engine and Git enums): enums go to their real homes.** The Git
  enums to `RoslynSentinel.Git`, the engine enums to `Engines.Core`, the 31 service enums to `Services.Core`, `CodeTransformKind` to
  `Tools.Experimental`. No `Common.Vocabulary`. Why: same effort, and `Common` gains no new mixed folder.
- **2026-12-25, question 5 (settled by question 1):** the `[READY]` TODO.md item (`ToolTelemetry`, its snapshot, `StoppedByScriptMarker`) is part of this plan.
- **2026-12-25 (told to the owner, no objection):** `ToolOption` and `SupportsBatching` move to `Tools.Core` unchanged; the 6a decision to keep them means
  not deleting or editing them.
- **2026-12-25, question 6 (decided; wire change toward the target state): `FailureRouter` is deleted, not moved.** It is built from the `[Produces]`
  tags of `AsyncifyTools` only, and its one working route is `OverloadAlreadyExists` to `AddCancellationToken` (no tool there produces
  `SymbolHandle`; the other reasons map to null). `AsyncMigrationHintKey.AddCancellationToken` already exists with a renderer, so
  `AsyncifyService.UpliftCallersCore` adds that fact for such an item. Deleted: `FailureRouter`, `ToolGraph` (with `ToolDescriptor`), `ToolHint`,
  `ItemContext`, `ItemFailure.SuggestedTool`, `BuildToolGraph`, `ProducesAttribute.Preference`; log them in `reference_removed_code.md`. `ItemFailure`
  (with `FailureReason`) then moves to `Engines.Core`. Tests to change: `OperationOutcomeRoutingTests` (`Tests.Common`), `TestEnginesAdvanced`, the
  `AsyncifyService` constructions in `Tests.Services.Advanced`.
- **2026-12-25, attribute readers (verified by text search):** only `McpToolSchemaPatcher` and `BuildToolGraph` read `Produces`, `Consumes` and
  `ExternalInputRequired`, and both look at tool methods; nothing reads `ToolOption` or `SupportsBatching`. The copies on service methods (99 lines, 7 files:
  `AdvancedRefactoringService` 24, `QualityService` 16, `AsyncifyService` 16, `IntelligenceService` 14, `GenerationService` 14, `ScanService` 12 in
  `Services.Advanced`; `CoreRefactoringService` 3 in `Services.Basic`) are dead and are removed, which frees the attributes and `DataTag` for `Tools.Core`.
  `BatchItemFieldAttribute` stays in `Common` (`Engines.Basic` `FileMovePair` carries it).
- **2026-12-25 (owner; replaces the `ToolOption` part of the two entries above):** `ToolOption` and `ToolOptionTag` are kept, stay in `Common` for now, and
  their copies on service methods stay. Minor, no more design on it. The other service-side copies (`Produces`, `Consumes`, `ExternalInputRequired`) are still
  removed; the probe first checks that each has a match on its tool method and moves a missing one there.
- **2026-12-25, question 7, worktree probe (applied for real in a throwaway worktree of cb8824535, private playbook server; results so far):**
  - (a) One `ReplaceSnippet` batch turned 7 crefs in 5 files into `<c>` text (`ISymbolResolver`, `ChangedFile`, `SentinelException`, `LlmOptions`, `ApplyChangesResult` 3).
    Then one `MoveFile` moved the 12-file resolver chain to `Engines.Core/Lookup` (4) and `Engines.Core/NotFound` (8): applied, 49 s, 133 changed files.
  - (b) `MoveAllTypesToFiles` (scope `file`, **absolute** path: a relative one is refused as not found) split `ToolEnums.cs` into 49 new files plus `GitOperation` left in it.
    `MoveFile`, each applied without a hand edit: 5 Git enums to `Git/Vocabulary` (`ToolEnums.cs` becomes `GitOperation.cs`), `MemberReadDefaultOptions` to
    `Services.Basic/Navigation` (before `PreferredTarget`), 12 enums to `Engines.Core/Vocabulary`, 31 to `Services.Core/Vocabulary`, `CodeTransformKind` to
    `Tools.Experimental`. `BuildVerifyLevel` stays in `Common`.
  - (c) The service-side copies are 90 rows (all in `Services.Advanced`). Every line-start copy (67 rows, 44 methods) equals the one on its tool method, so nothing is
    moved. Removed by `Declaration` (`attribute` batch, limit 20) for the methods and `ReplaceSnippet` whole-line edits with `matchLine` (45 lines) for the parameters.
  - Order found: `FailureRouter` and `ToolGraph` use `DataTag`, so their deletion comes before the attributes move.
- **2026-12-25, question 7, worktree probe, second half (same worktree and server; every item applied for real):**
  - (e) `FailureRouter`, `ToolGraph` and their types are gone: `ReplaceSnippet` for the uses in `AsyncifyService`, `ChangeSignature` (`oldSignature: remove`) for its
    constructor parameter (5 callers in 5 files migrated), `Member` remove, `DeleteFile` (router first, then graph).
    **Replaces "`UpliftCallersCore` adds that fact" in question 6: no new fact is needed.** `AsyncOptimizationEngine.ConvertToAsyncBridgeAsync` already puts
    the `AddCancellationToken` fact on its exception, `AsyncBatchEngine` copies it to the skip and `BatchResultSummary.Facts` carries it; the router's hint was a second
    copy, and a wrong one when the overload already takes a token.
  - (c) `Produces`, `Consumes`, `ExternalInputRequired`, `SupportsBatching` and `DataTag` to `Tools.Core/Metadata`: one `MoveFile`.
  - (f) `ItemFailure` and `OperationItemRecord` to `Engines.Core/OperationLedger`, `WirePathRewriter`, the other files of the first probe entry: `MoveFile`, no further edit.
    `HaltInfo` with `HaltInfoTests`: one call. The error policy pair with `ErrorPolicyClassifierKindTests` needed two crefs in `MissingTargetKinds.cs` as `<c>` and one
    fully qualified `ToolSurfaceNames`; `LmStudioClient` with its test class needed one fully qualified `EditRefusedException` and `using RoslynSentinel.Common.Utilities;`.
  - (d) The two writers (shape under "Current design"), then one `MoveFile` of the five hint types to `Tools.Core/Hints`. It was refused until 22 unused usings of
    `RoslynSentinel.Services.Core.Hints` or `RoslynSentinel.Services.Core` below the tools were removed (`UsingDirective`, one call per file) and `ToolCallHint.cs` had `using RoslynSentinel.Common.Utilities;`.
  - (g) `InstanceIdOptions` (new, `Common/Configuration`) takes the two instance-id members from `ToolTelemetry`; the default `StoppedByScriptMarker` registration moves
    from `Engines.Basic` to `ServiceRegistrationExtensionsBasic`; a cref in `ToolGuidanceCollector.cs` becomes `<c>`; then one `MoveFile` of three files.
  - (h) The 16 files left in the root namespace went to `Common` sub-namespaces in one `MoveFile` (43 s). No file declares the root namespace any more.
  - (i) Full `Build`: 0 errors in 53 projects. `Common` went from 207 to 160 files. `Tests.Ratchets`: 143 passed, 9 failed, all named in the steps.
  - (j) The other 14 test projects ran in full (12,763 tests plus the ratchets): 16 failed (`Tests.Common` 3, `Tests.Server` 7, `Tests.Services.Basic` 6), all expected
    and named in the steps. The wire goldens did not change.
- **2026-12-25, question 8 (decided): no test project gains a reference to `Server.Advanced`.** In the first probe `MoveFile` added one to `Tests.Common`, `Tests.Ratchets`
  and `Tests.Services.Basic`, each for one use of the error policy types. Probe of the fix (same worktree, references removed, build 0 errors, 112 tests):
  `Classifier_AgreesWithTheSets` goes to `ErrorPolicyClassifierKindTests`; the ratchet compares with `MissingTargetKinds.FileKinds` and `SymbolKinds`
  instead of the classifier, and its `DeliberatelyUnmappedKinds_MapToNull` goes (the set tests cover it); one duplicate assert in `ToolResultErrorMappingTests` goes.
- **2026-12-25, question 9 (decided): `FailureSummary` is deleted, not moved.** It is one line with one caller (`CommentingService.ApplySampling`), and as a
  service class its name makes three test files that only read a `FailureSummary` property look like service tests. The caller gets the expression.
  Probe: 0 errors; `TestsOutsideServiceProjects_AreNotServiceOnly` then lists only the two files that Step 5 adds to its baseline.
- **2026-12-25, differences from the target state after this plan (decided in the design session; reported to the owner, not owner decisions):**
  - The wire-JSON names (5 files) and the tool-surface names (2 files) stay in `Common` beside the groups the owner's answer to question 1 names. The
    first go with tool boundary plan 5, the second with the TODO.md item of Step 11. So "`Common` never names a tool" is not fully met, and Step 11 records Phase 6
    as done with four interim groups, not as fully meeting the target state.
  - The hook `ToolCallHint.FallbackCatalogFactory` stays (question 3), but in `Tools.Core`, above the services.
  - The `note` of an applied edit in `Engines.Core` still names the response keys `largeResult` and `lineChanges`; interim until tool boundary plan 5.
  - "Same information on the wire": an edit of several files no longer carries generic read advice. The files stay in `affectedFiles` and the stored text in `largeResult`.
    `suggestedTool` was a second copy of the hint, wrong when the overload already takes a token.
- **Readiness (plan-design): independent review clean at 5af28714b** (2026-12-25; three reviewers in round 1, the two with open findings again in round 2; the
  last two wording fixes, both in Step 11, were made after round 2). The reviewers left the differences in the entry above for the owner, who gets them with the approval message.

## Current design

Shapes proven in the probe. Its worktree is deleted after approval; the steps do not depend on it.

- **`AppliedChangeSummary`** (`Engines.Core/EditApplication`): `NotEchoedHint()` goes. New private `ContentNotEchoed` (written, not echoed, and `Validated` or files recorded) and
  `ContentStored` (`OperationContext.Current?.ChangedFiles.Count > 0`). `Note` keeps facts only: " The updated content is not echoed", plus "; it is stored with
  this response (see largeResult)" when stored, then ".", plus " The changed lines are in lineChanges[].changedRanges." when a row has ranges. `Facts` adds the existing
  `ReadTargetHint(path)` (renderer exists) after `UndoChangeHint` when `ContentNotEchoed` and exactly one file is affected; several files are named by `affectedFiles`. The
  not-reversible note loses its tool name. The GetLargeResult call is not repeated: the marshaller's `largeResult.message` already carries it.
- **`ResidualMentionsView`** (`Services.Basic/Refactoring`): the `Details` parameter goes; a `[JsonIgnore] Facts` property holds one new
  `StoredMentionsHint(string Bucket, string ResultId, string Path) : IEngineHint` per non-empty bucket when the store succeeded. `NamespaceChangeView.CreateAsync` and both
  `ChangeSignatureView` constructions in `CoreRefactoringService.ChangeSignatureTool` forward them through `ExtraFacts`; `RenameSymbolView` implements `IHasFacts` and forwards them.
  New `StoredMentionsHintRenderer` (`Rendering`) and `GetLargeResultCallArgs` (`Tools.Core/CallArgs`: `ResultId`, `Path`); the renderer maps the path with `WirePaths.ToWire`.
  `Write-ResidualMentions` in `scripts/roslynsentinel-playbook.ps1` reads the result id from `hints` instead of `details`.
- **`InstanceIdOptions`** (`Common/Configuration`, group "Instance identity"): `InstanceIdEnvVar`, `InstanceIdSetting`, unchanged text.
- **Homes:** `Git` root `GitFailedException`; `Git/Vocabulary` 5 enums; `Engines.Core/Vocabulary` 12 enums; `Services.Core/Vocabulary` 31; `Engines.Core` `Lookup` 4, `NotFound` 8,
  `Navigation/LinkedDocuments`, `EditApplication/ChangedContentOptions`, `Resolution/SelectionRules`, `Support/WirePathOptions`, `Support/WirePathRewriter`,
  `OperationLedger/ItemFailure`, `OperationLedger/OperationItemRecord`; `Services.Core/Navigation` `SummarizeListResult`, `ReadEnvelope`; `Services.Basic` `Docs/DocPathGuard`,
  `Refactoring/LiftRenamesOptions`, `Navigation/ReadFilePagingOptions`, `Navigation/MemberReadDefaultOptions`; `Engines.Advanced/ContentHash` 2;
  `Tools.Core/Metadata` 5, `Tools.Core/Hints` 5; `Tools.Experimental/CodeTransformKind`; `Server.Advanced` `Response/ErrorPolicyClassifier`, `Response/ErrorPolicyIntentTable`, `Response/HaltInfo`,
  `Llm/LmStudioClient`, `Telemetry/ToolTelemetry`, `Telemetry/ToolTelemetrySnapshot`, `Lifecycle/StoppedByScriptMarker`.
- **Root-namespace leftovers inside `Common`:** `Metadata` (`BatchItemFieldAttribute`, `ToolOptionAttribute`), `BuildModel/BuildVerifyLevel`, `Paging` (`InlineBudgetAttribute`, `InlineBudgetClass`,
  `InlineBudgetOptions`, `LargeResultHelper`, `OmittedPart`), `ResultContract` (`IOperationError`, `IOperationResult`, `IResultStatus.cs` as `ResultStatus.cs`, `OtherDataItem`,
  `ResultRecordsAttribute`, `ToolErrorDetail`), `CallGuards/NextStepText`, `EngineHints/ResponseHint`.
- **Ratchets that must change, not only re-key:** `LayeringRatchetTests`: its two baseline tests assert that the scan's *user* list is not empty, which is false once no
  file below the services uses their namespaces, so the guard must count scanned files; `PilotTypes_LiveInServicesCoreNamespaces` pins the hint types' old namespace.

**What stays in `Common`** (160 files, counted after the probe). Most is what the target state lists: configuration, paths, small helpers, DTOs, error types, the
result contract, engine hint facts, the ledger and workspace interfaces, server lifecycle state. Four groups are interim; each file keeps a `// TODO:` that
names its group, and one TODO.md item holds them until their phase:

| Group | Files | Why not now | Replaced by |
| --- | --- | --- | --- |
| Wire JSON knowledge | `Envelope/` `WireKeys`, `WirePaths`, `WireShapeConverter`, `WireShapeKeys`, `WireShapeOptions` | services, `AgentLoop` and `SubAgent.Harness` read them | tool boundary plan 5 (layout flip) |
| Large-result store | `Paging/` `LargeResultHelper`, `OmittedPart`, `SequenceDescriptor`, `SequenceKind`, `PagingOrder` | `ResidualMentionDetailStore` and the startup cleanup call it | the TODO.md item |
| Text that lower layers throw | `Lookup/DocumentLookup`, `EditApplication/WriteRefusalText`, `ResultContract/ToolErrorDetail` | needs typed facts first | the TODO.md item |
| Tool-surface names, child process | `ToolSurface/` `ToolSurfaceNames`, `ToolSurfaceSource`; `ChildProcess/` 2 | the test-instance launcher and the sub-agent harness start servers with them | the TODO.md item |

**Simplest alternative:** move only the hint types and leave everything else with TODOs. Rejected by the owner (question 1). The design adds no seam, flag or
interface; new types are one fact, its renderer, one call-args class and one settings class, each copying an existing pattern.

**Wire changes** (all toward the target state): the read advice of an applied edit moves from `note` to `hints` (one file: a `ReadFile` call; several: none, `affectedFiles`
names them); `residualMentions.details` goes and its calls appear in `hints`; `suggestedTool` leaves the async batch items (the same advice is already in `hints`). One
description changes, 2 characters shorter: `RenameSymbol` says "rows via hints" instead of "rows via details". No schema changes.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Common/ToolEnums.cs` | exists |
| path | `RoslynSentinel.Common/FailureRouter.cs` | exists |
| path | `RoslynSentinel.Common/ToolGraph.cs` | exists |
| path | `RoslynSentinel.Common/ItemFailure.cs` | exists |
| path | `RoslynSentinel.Common/ToolCallHint.cs` | exists |
| path | `RoslynSentinel.Common/IResultStatus.cs` | exists |
| path | `RoslynSentinel.Common/LargeResultHelper.cs` | exists |
| path | `RoslynSentinel.Common/Lookup/SymbolWireResolver.cs` | exists |
| path | `RoslynSentinel.Common/Telemetry/ToolTelemetry.cs` | exists |
| path | `RoslynSentinel.Common/Configuration/InstanceIdOptions.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Services.Basic/Refactoring/StoredMentionsHint.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Rendering/StoredMentionsHintRenderer.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tools.Core/CallArgs/GetLargeResultCallArgs.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tools.Core/Hints/ToolCallHint.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Server.Advanced/Lifecycle/StoppedByScriptMarker.cs` | absent (new); not git-ignored |
| path | `docs/known-common-root-namespace-files.txt` | exists |
| path | `docs/known-common-hub-stayers.txt` | exists |
| path | `docs/known-services-namespace-users.txt` | exists |
| path | `docs/known-engine-tool-names.txt` | exists |
| path | `docs/known-service-tests-outside-services.txt` | exists |
| path | `docs/known-long-message-pins.txt` | exists |
| type | `RoslynSentinel.Engines.Core.EditApplication.AppliedChangeSummary` | exists |
| type | `RoslynSentinel.Engines.Core.EditApplication.UndoChangeHint` | exists |
| type | `RoslynSentinel.Services.Basic.Refactoring.ResidualMentionsView` | exists |
| type | `RoslynSentinel.Services.Basic.Refactoring.ResidualMentionDetailStore` | exists |
| type | `RoslynSentinel.Common.ErrorPolicy.ErrorPolicyClassifier` | exists |
| type | `RoslynSentinel.Common.NotFound.MissingTargetKinds` | exists |
| snippet | `RoslynSentinel.Engines.Core/EditApplication/AppliedChangeSummary.cs`: `private string NotEchoedHint()` | 1 match |
| snippet | `RoslynSentinel.Services.Advanced/Refactoring/CommentingService.cs`: `FailureSummary.ByReason(allSkipped)` | 1 match |
| snippet | `RoslynSentinel.Tests.Ratchets/ErrorPolicyKindRatchetTests.cs`: `ErrorPolicyClassifier.MapKind(FailureCode.NotFound, site.Kind) is null` | 1 match |
| snippet | `RoslynSentinel.Tests.Services.Basic/ToolResultErrorMappingTests.cs`: `Assert.That(ErrorPolicyClassifier.MapKind(error.ErrorCode, null), Is.Null);` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/NamespaceChangeView.cs`: `ResidualMentions = ResidualMentionSummarizer.Summarize(mentions, string.Empty, detailResultId),` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`: `services.TryAddSingleton(new StoppedByScriptMarker(WasFound: false, Details: null));` | 1 match |
| snippet | `RoslynSentinel.Engines.BuildTest/BuildIsolation.cs`: `ToolTelemetry.InstanceIdSetting.Value` | 1 match |
| snippet | `RoslynSentinel.Tests.Services.Basic/ToolsBasicResultStatusTests.cs`: `"RoslynSentinel.Common.IOperationResult.Status"` | 1 match |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| tool | `MoveFile.addProjectReferences` | parameter exists |
| tool | `MoveFile.addInternalsVisibleTo` | parameter exists |
| tool | `MoveAllTypesToFiles.scope` | parameter exists |
| tool | `ChangeSignature.oldSignature` | parameter exists |
| tool | `Declaration.operation` | parameter exists |
| probe | `MoveFile`, `MoveAllTypesToFiles`, `Declaration`, `ReplaceSnippet`, `ChangeSignature`, `Member`, `DeleteFile`, `UsingDirective` as used in Steps 1 to 10 | probe record: Decision 2026-12-25, question 7 (both halves), questions 8 and 9 |

## Execution rules

Run mode: Batched (eleven steps across most projects). Lane: `implementer-senior` for Steps 1 to 10 (each is over the depth tier's 3 files or the sweep tier's call sites).

- **Order:** after `plan_query_kind_result_shapes`, one step at a time in the numbered order. Baseline: HEAD at the run's start. Rerun
  `scripts/Verify-PlanAnchors.ps1` first; a file the earlier plan already moved (expected: `GitFailedException.cs`) is skipped and noted in the tracker.
- **Before Step 1** the dispatcher saves the tool names from `McpToolSearch(mode: showList)` in the tracker; Step 11 compares against them.
- **Every `MoveFile`** runs with `dryRun: true` first, then the same call for real, with `namespaceHandling: "update"`, `addProjectReferences: true` and
  `addInternalsVisibleTo: true`. A refusal lists its pins: turn a doc-comment cref into `<c>`, add a missing using or fully qualify a name, as the probe did. A pin of
  another kind, or a new `ProjectReference` from a test project to `Server.Advanced`, is a RESCOPE.
- **`MoveAllTypesToFiles`** needs an absolute `target` path (a relative one is refused as not found). Batches of `ReplaceSnippet` and of `Declaration` attribute edits hold 20 items.
- **Tests:** the dispatcher runs the named tests plus `Tests.Ratchets` after every step, one run at a time. A baseline or allowlist entry whose file moved is re-keyed
  in the same commit, one whose file left is removed; a new violation is not baselined.
- **Deleted code** gets its `reference_removed_code.md` entry in the same commit. A moved file's "stays in Common" or "Move ..." TODO comment goes with the move.
- If a generated-doc test fails, run its generator in the same step (`scripts/Generate-ArchitectureMap.ps1` for `ArchitectureDocFreshnessTests`).

| Step | Files | Operations | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 5 edited, 12 moved, about 133 changed | 1 snippet batch, 1 `MoveFile` | many | implementer-senior |
| 2 | 1 split into 50, 51 moved | 1 `MoveAllTypesToFiles`, 6 `MoveFile` | many | implementer-senior |
| 3 | 2 deleted, about 14 edited | edits, 1 `ChangeSignature`, 2 `DeleteFile` | 7 | implementer-senior |
| 4 | 6 edited (90 rows), 5 moved | `Declaration` and snippet batches, 1 `MoveFile` | many | implementer-senior |
| 5 | 15 moved, 3 test files moved, 1 deleted | `MoveFile` per home, 1 snippet, 1 `DeleteFile` | many | implementer-senior |
| 6 | 4 moved, 3 test files moved, 6 edited | edits, 3 `MoveFile` | 6 | implementer-senior |
| 7 | 3 new, 7 edited, 15 test classes, 1 script | edits | 8 | implementer-senior |
| 8 | 22 usings, 5 moved, 1 ratchet | `UsingDirective`, edits, 1 `MoveFile` | many | implementer-senior |
| 9 | 1 new, 5 edited, 3 moved | edits, 1 `MoveFile` | 5 | implementer-senior |
| 10 | 15 moved, most files get a using | 1 `MoveFile`, edits | all | implementer-senior |
| 11 | docs, 18 TODO comments | edits | - | dispatcher for docs, implementer for comments |

## Steps

### Step 1 - Doc-comment pins become text, resolver chain to `Engines.Core`
- Done: 9f8ad2291
- Files: `RoslynSentinel.Common/` `Lookup/ISymbolResolver.cs`, `Data/ChangedFile.cs`, `ErrorVocabulary/SentinelException.cs`, `Llm/LlmOptions.cs`,
  `EditApplication/ApplyChangesResult.cs`; moved from `RoslynSentinel.Common/`: `Lookup/` `SymbolWireResolver`, `MissingParameterListResolver`, `ProjectLookup`, `TestProjectCheck` to
  `RoslynSentinel.Engines.Core/Lookup/`; `NotFound/` `DeclarationNotFoundHint`, `NotFoundInventoryOptions`, `NotFoundMemberInventory`, `NotFoundText`, `RetryTargetHint`, `SymbolListHint`,
  `SymbolNotFoundDetail`, `TargetNotFoundHint` to `RoslynSentinel.Engines.Core/NotFound/`; `docs/known-common-hub-stayers.txt`.
- Depends on: none.
- Effect: text-neutral.
- Change: in the five files, each cref to a type this plan moves out of `Common` becomes `<c>` text: `SymbolWireResolver`, `WirePathRewriter`, the policy type named in `SentinelException`,
  `LmStudioClient`, and three to `OperationItemRecord` (7 crefs, one `ReplaceSnippet` batch). Then one `MoveFile` of the 12 files. Remove their 12 lines from the hub-stayer baseline.
- Done when: `Build` (full) 0 errors; dispatcher: `Tests.Engines.Core`, `Tests.Common`, `Tests.Server` classes matching `NotFound`.
- Defaults: comment text otherwise unchanged; no hand edit of callers.
- Effort: S

### Step 2 - `ToolEnums.cs` split, enums to their homes
- Done: bed55c599. `NonAccessibilityModifier` went to `Engines.Core` (an engine file uses it now), so 13 enums there and 30 in `Services.Core`.
- Files: `RoslynSentinel.Common/ToolEnums.cs` (split), `RoslynSentinel.Common/Configuration/MemberReadDefaultOptions.cs`, `docs/known-common-root-namespace-files.txt`.
- Depends on: none.
- Effect: text-neutral (enum wire names do not change).
- Change: `McpToolsetControl(names: ["MoveAllTypesToFiles"], enabled: true)`; `MoveAllTypesToFiles` with `scope: "file"` leaves `GitOperation` in the file and creates one file per other enum. Then `MoveFile`, in this order:
  1. to `RoslynSentinel.Git/Vocabulary/`: `ToolEnums.cs` as `GitOperation.cs`, `GitAction`, `GitRemoteOperation`, `GitResetMode`, `GitStageScope`;
  2. `MemberReadDefaultOptions.cs` to `RoslynSentinel.Services.Basic/Navigation/` (it uses `PreferredTarget`);
  3. to `RoslynSentinel.Engines.Core/Vocabulary/`: `AccessibilityLevel`, `AddRemoveAction`, `AttributeModifyAction`, `ChangeSignatureOldSignature`, `ContentHashPurpose`, `ListAllKind`, `MoveMemberOldMember`, `NamedArgumentsScope`,
     `PreferredTarget`, `ScopeLevel`, `SearchMode`, `SymbolKindFilter`;
  4. to `RoslynSentinel.Services.Core/Vocabulary/`: `AddRemoveViewAction`, `AnalyzerRulesAction`, `AsyncMigrationPattern`, `ChangesetFormat`, `DeclarationAction`, `DeclarationOperation`, `DocAction`, `DocType`, `ExtractAsType`,
     `FindReferencesKind`, `FindUsagesSearchKind`, `InlineKind`, `InsertionMemberKind`, `InspectSymbolAspect`, `IntroduceAsType`, `MatchKind`, `MemberAction`, `MethodParameterAction`, `MoveFileNamespaceHandling`,
     `NewTypeKind`, `NonAccessibilityModifier`, `ParameterEditOperation`, `ProposedChangeAction`, `SemanticReplaceMode`, `SemanticReplaceOperation`, `SolutionItemsKind`, `SyncInterfaceAction`, `TypedMemberKind`,
     `TypeInfoInclude`, `WrapRangeWrapper`, `WriteFileOperation`;
  5. `CodeTransformKind` to `RoslynSentinel.Tools.Experimental/`;
  6. `BuildVerifyLevel` to `RoslynSentinel.Common/BuildModel/`.
  Remove the `ToolEnums.cs` line from the root-namespace baseline.
- Done when: `Build` (full) 0 errors; `McpToolSearch` is not needed (schemas are covered by tests); dispatcher: `Tests.Server`, `Tests.Harness`, `Tests.Tools.Experimental`.
- Defaults: an enum added since the probe goes to the lowest layer that uses it (`Git`, `Engines.Core`, `Services.Core`); one used only by one tool project goes there.
- Effort: M

### Step 3 - Delete `FailureRouter` and `ToolGraph`
- Done: f4cac0c1d
- Files: `RoslynSentinel.Common/` `FailureRouter.cs`, `ToolGraph.cs` (deleted), `ItemFailure.cs`, `ProducesAttribute.cs`; `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`; `RoslynSentinel.Tools.Advanced/`
  `ToolServiceCollectionExtensionsAdvanced.cs`, `AsyncifyTools.cs`; `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsAdvanced.cs`; tests: `RoslynSentinel.Tests.Common/OperationOutcomeRoutingTests.cs`,
  `RoslynSentinel.Tests.Asyncify/ConvertToAsyncBridgeTests.cs`, `RoslynSentinel.Tests.Services.Advanced/` `MigrationScanResultTests.cs`, `MsToolAugmentExtractMethodMissTests.cs`, `SentinelAsyncifyToolsTests.cs`,
  `StaleReadAsyncifyTests.cs`, `RoslynSentinel.Tests.Support.Advanced/TestEnginesAdvanced.cs`; `docs/known-common-root-namespace-files.txt`; `docs/current/references/` `reference_removed_code.md`, `reference_architecture_map.md`.
- Depends on: none.
- Effect: wire change: `suggestedTool` leaves the async batch items; the same advice already travels as the `AddCancellationToken` fact in `hints`.
- Change, uses first: in `AsyncifyService.UpliftCallersCore` drop both `ItemContext` blocks, both `Route` calls and both `SuggestedTool` lines; remove the constructor parameter with `ChangeSignature` (`oldSignature: remove`; it migrates
  the registration and five test constructions) and the field; remove `BuildToolGraph` and the two registrations; drop `, Preference = 100` on the service and the tool method, then `ProducesAttribute.Preference`; remove `ItemFailure.SuggestedTool`,
  `ToolHint` and `ItemContext`; `DeleteFile` `FailureRouter.cs`, then `ToolGraph.cs`. Remove the locals `toolGraph` and `failureRouter` in the two test setups, and the words "ToolGraph, FailureRouter" in the comments
  of `ServiceRegistrationExtensionsAdvanced`, `TestEnginesAdvanced` and the class summary of `OperationOutcomeRoutingTests`. Tests as in the test table, rows 1 and 2.
- Done when: `Build` (full) 0 errors; `Search(mode: text, query: "FailureRouter|ToolGraph|ItemContext", includeTests: true)` 0 hits; dispatcher: `OperationOutcomeRoutingTests`, `Tests.Asyncify`, `Tests.Services.Advanced`.
- Defaults: `FailureReason` values stay as they are.
- Effort: M

### Step 4 - Dead attribute copies, then the tool attributes to `Tools.Core/Metadata`
- Done: 0c598522a
- Files: `RoslynSentinel.Services.Advanced/` `Refactoring/AdvancedRefactoringService.cs`, `Analysis/QualityService.cs`, `Analysis/IntelligenceService.cs`, `Asyncify/AsyncifyService.cs`, `Generation/GenerationService.cs`,
  `Scan/ScanService.cs`; from `RoslynSentinel.Common/` to `RoslynSentinel.Tools.Core/Metadata/`: `ProducesAttribute.cs`, `ConsumesAttribute.cs`, `ExternalInputRequiredAttribute.cs`, `SupportsBatchingAttribute.cs`, `DataTag.cs`;
  `docs/known-common-root-namespace-files.txt`.
- Depends on: Step 3 (`FailureRouter` and `ToolGraph` use `DataTag`).
- Effect: text-neutral (nothing reads the copies on service methods).
- Change: remove every `[Produces]`, `[Consumes]` and `[ExternalInputRequired]` in the six services: `Declaration` `attribute` batches for the 44 methods, `ReplaceSnippet` whole-line edits with `matchLine` for the parameters. Keep `[ToolOption]`
  and `[BatchItemField]`. Then one `MoveFile` of the five files; remove their baseline lines.
- Done when: `Build` (full) 0 errors; `Search(mode: text, query: "\[(Produces|Consumes|ExternalInputRequired)", fileGlob: "RoslynSentinel.Services.*/**/*.cs")` 0 hits; dispatcher: `Tests.Server` classes matching `Schema`, `DeclaredTool`, `ToolSearch`.
- Defaults: a copy that has no match on its tool method moves there instead of being dropped (the probe found none).
- Effort: M

### Step 5 - Cheap moves
- Done: bfcbe20a5
- Files from `RoslynSentinel.Common/`: to `RoslynSentinel.Engines.Core/`: `ItemFailure.cs` and `OperationLedger/OperationItemRecord.cs` to `OperationLedger/`, `LinkedDocuments.cs` to `Navigation/`, `Configuration/ChangedContentOptions.cs` to
  `EditApplication/`, `Resolution/SelectionRules.cs` to `Resolution/`, `WirePathOptions.cs` and `WirePathRewriter.cs` to `Support/`; to `RoslynSentinel.Services.Core/Navigation/`: `SummarizeListResult.cs`, `ReadEnvelope.cs`; to
  `RoslynSentinel.Services.Basic/`: `Paths/DocPathGuard.cs` to `Docs/`, `Configuration/LiftRenamesOptions.cs` to `Refactoring/`, `Configuration/ReadFilePagingOptions.cs` to `Navigation/`; `ErrorVocabulary/GitFailedException.cs` to
  `RoslynSentinel.Git/`; `ContentHash/` `ContentHasher.cs`, `ContentHashAttributeGenerator.cs` to `RoslynSentinel.Engines.Advanced/ContentHash/`. Deleted: `CallGuards/FailureSummary.cs`. Edited: `RoslynSentinel.Services.Advanced/Refactoring/CommentingService.cs`.
  Tests from `RoslynSentinel.Tests/` to `RoslynSentinel.Tests.Services.Basic/`: `DocPathGuardTests.cs`, `ReadEnvelopeBuilderTests.cs`, `SummarizeListResultTests.cs`. Baselines: `RoslynSentinel.Tests.Ratchets/`
  `WhitespaceRatchetTests.cs`, `NewlineLiteralRatchetTests.cs`; `docs/` `known-common-root-namespace-files.txt`, `known-common-hub-stayers.txt`, `known-service-tests-outside-services.txt`.
- Depends on: Steps 1 and 3.
- Effect: text-neutral.
- Change: one `MoveFile` per target project (five), one for the tests; log `FailureSummary` in `docs/current/references/reference_removed_code.md`. `CommentingService.ApplySampling` gets `allSkipped.GroupBy(skip => skip.Reason).ToDictionary(group => group.Key, group => group.Count())`, then `DeleteFile` `FailureSummary.cs`. Re-key
  `ContentHasher.cs` in `RawFormatterAllowlist` and `ExemptFiles`. Two lines in `known-service-tests-outside-services.txt`: `RoslynSentinel.Tests.Server/SearchResultPagingTests.cs | tests the server's paging of a two-list result` and
  `RoslynSentinel.Tests.ModelEval.Live/LargeResultPagingAgentTests.cs | live model-eval scenario; ReadFilePagingOptions only sets it up`.
- Done when: `Build` (full) 0 errors; dispatcher: the three moved test classes, `Tests.Engines.Advanced` classes matching `ContentHash`, `Tests.Services.Advanced` classes matching `Comment`, `Tests.Git`.
- Defaults: skip `GitFailedException` if it is already in `RoslynSentinel.Git`.
- Effort: M

### Step 6 - Error policy, `HaltInfo`, `LmStudioClient` to `Server.Advanced`
- Done: d456670df
- Files: from `RoslynSentinel.Common/`: `ErrorPolicy/ErrorPolicyClassifier.cs`, `ErrorPolicy/ErrorPolicyIntentTable.cs`, `CallGuards/HaltInfo.cs` to `RoslynSentinel.Server.Advanced/Response/`, `Llm/LmStudioClient.cs` to `RoslynSentinel.Server.Advanced/Llm/`;
  to `RoslynSentinel.Tests.Server/`: `RoslynSentinel.Tests.Common/ErrorPolicyClassifierKindTests.cs`, `RoslynSentinel.Tests.Common/LmStudioClientReadinessTests.cs`, `RoslynSentinel.Tests/HaltInfoTests.cs`. Edited: `RoslynSentinel.Common/NotFound/MissingTargetKinds.cs`,
  `RoslynSentinel.Tests.Common/MissingTargetKindsTests.cs`, `RoslynSentinel.Tests.Ratchets/ErrorPolicyKindRatchetTests.cs`, `RoslynSentinel.Tests.Services.Basic/ToolResultErrorMappingTests.cs`.
- Depends on: Step 1.
- Effect: text-neutral.
- Change, before the moves: move `Classifier_AgreesWithTheSets` from `MissingTargetKindsTests` to `ErrorPolicyClassifierKindTests` (test table, row 3). In `ErrorPolicyKindRatchetTests` the offender filter reads `!MissingTargetKinds.FileKinds.Contains(site.Kind) &&
  !MissingTargetKinds.SymbolKinds.Contains(site.Kind)` instead of the classifier call, its message names those sets, and `DeliberatelyUnmappedKinds_MapToNull` goes. Drop the classifier assert in `ToolResultErrorMappingTests` (the case
  `("PreconditionNotMet", null, null)` in the classifier tests covers it). Remove `using RoslynSentinel.Common.ErrorPolicy;` from the three files. In `MissingTargetKinds.cs` the crefs `ErrorPolicyTargetKind.File` and `.Symbol` become `<c>`; in
  `ErrorPolicyIntentTable.cs` write `RoslynSentinel.Common.ToolSurface.ToolSurfaceNames` in full; in `LmStudioClient.cs` write `RoslynSentinel.Common.ErrorVocabulary.EditRefusedException` in full and add `using RoslynSentinel.Common.Utilities;`.
  Then one `MoveFile` per group: policy pair with its test, `HaltInfo` with its test, `LmStudioClient` with its test.
- Done when: `Build` (full) 0 errors; no `.csproj` of `Tests.Common`, `Tests.Ratchets` or `Tests.Services.Basic` changed; dispatcher: the three moved classes, `MissingTargetKindsTests`, `ErrorPolicyKindRatchetTests`, `ToolResultErrorMappingTests`,
  `Tests.Server` classes matching `ErrorPolicy`.
- Defaults: `ErrorPolicyDocument` and `ErrorPolicyOptions` stay in `Common` (configuration).
- Effort: M

### Step 7 - The two writers report facts
- Done: 529172084. `ResidualMentionDetailHintTests` moved to `Tests.Services.Basic` (placement ratchet); row 9 tests use a solution path, so the fallback under the test table was not needed.
- Files: `RoslynSentinel.Engines.Core/EditApplication/AppliedChangeSummary.cs`; `RoslynSentinel.Services.Basic/Refactoring/` `ResidualMentionSummarizer.cs`, `StoredMentionsHint.cs` (new), `NamespaceChangeView.cs`, `RenameSymbolView.cs`,
  `CoreRefactoringService.cs`, `RefactoringSignatureService.cs` (comment); `RoslynSentinel.Tools.Basic/RefactoringSignatureTools.cs` (description: "rows via details" becomes "rows via hints"); `RoslynSentinel.Rendering/StoredMentionsHintRenderer.cs` (new); `RoslynSentinel.Tools.Core/CallArgs/GetLargeResultCallArgs.cs` (new); `scripts/roslynsentinel-playbook.ps1`; the test
  files of test table rows 4 to 9; `docs/` `known-engine-tool-names.txt`, `known-services-namespace-users.txt`, `known-long-message-pins.txt`.
- Depends on: none.
- Effect: wire change, listed under "Current design".
- Change, `AppliedChangeSummary`: remove `using RoslynSentinel.Services.Core.Hints;` and replace `NotEchoedHint` by

  ```csharp
  private bool ContentNotEchoed => !DryRun && !NotWritten && ChangedContent == null && (Validated || ContentStored);
  private static bool ContentStored => OperationContext.Current?.ChangedFiles.Count > 0;
  private string NotEchoedNote()
  {
      if (!ContentNotEchoed)
      {
          return "";
      }

      var stored = ContentStored ? "; it is stored with this response (see largeResult)" : "";
      var ranges = LineChanges?.Any(change => change.ChangedRanges is { Count: > 0 }) == true
          ? " The changed lines are in lineChanges[].changedRanges."
          : "";
      return $" The updated content is not echoed{stored}.{ranges}";
  }
  ```

  `Note` calls it in both places; its not-reversible sentence ends "could not record an undo entry for this change. Revert manually (e.g. via version control) if needed." `Facts`, after the `UndoChangeHint`: when `ContentNotEchoed` and
  `AffectedFiles.Count == 1`, add `new ReadTargetHint(AffectedFiles[0].ToString())` (`RoslynSentinel.Engines.Core.NotFound`).
- Change, mentions: `ResidualMentionsView` loses `Details` and gains `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; init; } = [];`; `Summarize` fills it with `new StoredMentionsHint(name, detailResultId, DetailPath(bucket))` per
  non-empty bucket when `detailResultId` is set. `NamespaceChangeView.CreateAsync` sets `ExtraFacts = [.. view.ExtraFacts, .. residual.Facts]`; both `ChangeSignatureView` constructions set `ExtraFacts` to the facts of all `ResidualMentions`; `RenameSymbolView`
  implements `IHasFacts` with `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts => ResidualMentions?.Facts ?? [];`. The renderer calls `CallBuilder.Call(context, $"to read every residual mention in bucket '{fact.Bucket}'.",
  GetLargeResultCallArgs.ResultId(fact.ResultId), GetLargeResultCallArgs.Path(WirePaths.ToWire(fact.Path)))` and has one sample fact; follow `ReadTargetHintRenderer`.
- Change, script: `Invoke-McpTool`'s result gets `MentionsResultId`, the `resultId` argument of the first `hints` entry whose `tool` is `GetLargeResult` and whose `path` argument is not `successData.changedFiles`; `Write-ResidualMentions` takes that id instead of
  parsing `details`. If `Mentions.details` is present (an older server build) it is still used.
- Baselines: remove the `AppliedChangeSummary.cs` lines from `known-engine-tool-names.txt` and `known-services-namespace-users.txt`; lower the text-check counts with `ROSLYNSENTINEL_UPDATE_LONG_MESSAGE_BASELINE=1`.
- Done when: `Build` (full) 0 errors; dispatcher: the classes of rows 4 to 9, `FactRendererSampleTests`, `FactRendererCoverageTests`, `WireGoldenTests`, then `Tests.Services.Basic` and `Tests.Server` whole.
- Defaults: a changed wire golden is a RESCOPE (the probe changed none); a tool-surface golden or generated doc that holds the `RenameSymbol` description is regenerated.
- NEW-DTO: `StoredMentionsHint` carries bucket, result id and path as an engine fact; no existing `IEngineHint` names a stored result (checked: `ReadTargetHint`, `SourceOutlineHint`, `RetryInputsHint`).
- Effort: M

### Step 8 - Hint types to `Tools.Core/Hints`
- Done: 23c211704
- Files: from `RoslynSentinel.Common/`: `ToolCallHint.cs`, `ToolSignatureCatalog.cs`, `ToolParameterSpec.cs`, `ToolGuidanceCollector.cs`, `LargeResultHints.cs`; the files below that lose an unused using; `RoslynSentinel.Tests.Ratchets/LayeringRatchetTests.cs`; `docs/`
  `known-services-namespace-users.txt`, `known-engine-tool-names.txt`, `known-common-root-namespace-files.txt`, `known-handwritten-tool-hints.txt` (header text).
- Depends on: Step 7.
- Effect: text-neutral.
- Change: remove `using RoslynSentinel.Services.Core.Hints;` (`UsingDirective`, one call per file) from `RoslynSentinel.Engines.Advanced/` `CodeGenerationEngine.cs`, `LogicOptimizationEngine.cs`; `RoslynSentinel.Engines.Basic/`
  `MemberMove/MemberMoveEngine.cs`, `NamedArguments/NamedArgumentsEngine.cs`; `RoslynSentinel.Engines.Core/` `Navigation/ImpactAnalyzer.cs`, `Navigation/SymbolNavigationEngine.cs`, `NotFound/MemberNotFoundDetail.cs`,
  `NotFound/MemberRefactoringNotFound.cs`, `NotFound/SyntaxTargetMessages.cs`, `SnippetMatching/SnippetErrorFormatter.cs`; `RoslynSentinel.Services.Advanced/Refactoring/AdvancedRefactoringService.cs`; `RoslynSentinel.Services.Basic/`
  `BuildTest/WorkspaceBuildTestService.cs`, `FileEdits/WorkspaceFileEditService.cs`, `Navigation/SymbolRelationshipService.cs`, `Refactoring/CoreRefactoringService.cs`, `Refactoring/RefactoringStructuralService.cs`; `RoslynSentinel.Services.Core/`
  `Navigation/SearchRetryProbe.cs`, `Navigation/SymbolNavigationService.cs`, `Navigation/WorkspaceReadNavigationService.cs`, `WorkspaceManagement/SolutionRestoreAdvisor.cs`, `WorkspaceManagement/WorkspaceManagementService.cs`; and
  `using RoslynSentinel.Services.Core;` from `RoslynSentinel.Common/Lookup/DocumentLookup.cs`. Add `using RoslynSentinel.Common.Utilities;` to `ToolCallHint.cs`. Then one `MoveFile` of the five files.
- Change, ratchet, before the `MoveFile` (so `Tests.Ratchets` gains no `Tools.Core` reference; remove its `Hints` using too): `ScanServicesUsers` returns a private record `ServicesUserScan(int ScannedFiles, HashSet<string> Users)`; both baseline tests guard on `ScannedFiles` greater than 0 instead of a non-empty user list. `PilotTypes_LiveInServicesCoreNamespaces`
  keeps only `ToolErrorMapper` and is renamed `ToolErrorMapper_LivesInServicesCore`; `HintsNamespace` goes. Both baselines end empty: no `Services` user, and `known-engine-tool-names.txt` at total 0 (its `ToolSurfaceController.cs` line is stale; that file is in `Server.Advanced`).
- Done when: `Build` (full) 0 errors; `Search(mode: text, query: "RoslynSentinel\.Services\.Core\.Hints", fileGlob: "RoslynSentinel.*/**/*.cs")` 0 hits outside string samples; dispatcher: `Tests.Common`, `Tests.Server` classes matching `Hint`, `Guidance`, `StartupHooks`.
- Defaults: `ToolCallHint.FallbackCatalogFactory` stays (question 3); a using that turns out to be used is a RESCOPE, not a kept dependency.
- Effort: M

### Step 9 - Telemetry to `Server.Advanced`
- Done: 21ac2078e
- Files: `RoslynSentinel.Common/Configuration/InstanceIdOptions.cs` (new); from `RoslynSentinel.Common/`: `Telemetry/ToolTelemetry.cs`, `Telemetry/ToolTelemetrySnapshot.cs`, `Lifecycle/StoppedByScriptMarker.cs` to the same folders of `RoslynSentinel.Server.Advanced/`;
  edited: `RoslynSentinel.Engines.BuildTest/BuildIsolation.cs`, `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`, `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`, `RoslynSentinel.Tools.Core/Hints/ToolGuidanceCollector.cs`,
  and the other users `Search(mode: references)` lists for the two members.
- Depends on: Step 8.
- Effect: text-neutral.
- Change: `InstanceIdOptions` (static class, `[StartupSettingGroup("Instance identity")]`) takes `InstanceIdEnvVar` and `InstanceIdSetting` from `ToolTelemetry` with unchanged values and text; `BuildIsolation` and `ToolTelemetry` read it (new
  `using RoslynSentinel.Common.Configuration;`). The default `services.TryAddSingleton(new StoppedByScriptMarker(WasFound: false, Details: null));` with its comment moves from the engine registration to `AddRoslynSentinelToolsBasic`. The cref to `ToolTelemetry` in
  `ToolGuidanceCollector.cs` becomes `<c>`. Then one `MoveFile` of the three files.
- Done when: `Build` (full) 0 errors; dispatcher: `ToolTelemetryTests`, `BuildIsolationTests`, `Tests.Server` classes matching `McpServerStatus`, `ServerStatus`, `StartupSetting`, `Configuration`.
- Defaults: none of the setting's names, flags or descriptions change.
- Effort: S

### Step 10 - Root-namespace leftovers to sub-namespaces
- Done: 7c6151e13
- Files in `RoslynSentinel.Common/`: `BatchItemFieldAttribute.cs`, `ToolOptionAttribute.cs` to `Metadata/`; `InlineBudgetAttribute.cs`, `InlineBudgetClass.cs`, `InlineBudgetOptions.cs`, `LargeResultHelper.cs`, `OmittedPart.cs` to `Paging/`; `IOperationError.cs`,
  `IOperationResult.cs`, `IResultStatus.cs` (as `ResultStatus.cs`), `OtherDataItem.cs`, `ResultRecordsAttribute.cs`, `ToolErrorDetail.cs` to `ResultContract/`; `NextStepText.cs` to `CallGuards/`; `ResponseHint.cs` to `EngineHints/`. Edited:
  `RoslynSentinel.Tests.Ratchets/BareFileWriteRatchetTests.cs`, `RoslynSentinel.Tests.Services.Basic/ToolsBasicResultStatusTests.cs`; `docs/known-common-root-namespace-files.txt`.
- Depends on: Steps 2 to 9.
- Effect: text-neutral.
- Change: one `MoveFile` of the 15 files (the probe moved 16 in 43 s). Re-key `LargeResultHelper.cs::StoreWrappedJsonAsync` in `BareFileWriteAllowlist`. In `TestCategoryTypes_PublicPropertiesUnchanged_AndNewMembersJsonIgnored` the reflected name becomes
  `$"{typeof(IOperationResult).FullName}.Status"`. The root-namespace baseline ends with no entries; its header says so.
- Done when: `Build` (full) 0 errors; dispatcher: `Tests.Common`, `Tests.Server`, `Tests.Services.Basic`, one project per run.
- Defaults: a file added to the root namespace since the probe goes to its family folder in the same call; no hand edits of callers.
- Effort: M

### Step 11 - Stayers, docs, Phase 6 "Done when"
- Done: aef4f0520 and the closing commit. Live on build 7c6151e13: the 128 tool names equal the list saved before Step 1, and a single-file `ReplaceSnippet` shows a `ReadFile` call in `hints`.
- Files: the 18 remaining `re-check in 6e` comments in `RoslynSentinel.Common`; `RoslynSentinel.Server.Advanced/ToolSurface/IToolFailureMapper.cs` (its TODO); `docs/known-common-hub-stayers.txt`; `docs/current/` `TODO.md`, `INBOX.md`; `docs/current/plans/` `plan_roadmap_layering_and_project_splits.md`,
  `plan_tool_boundary_design.md`; `docs/current/references/` `reference_architecture_map.md`, `reference_common_family_map.md`, `reference_server_telemetry.md`, `reference_tool_response_pipeline.md`, `reference_code_file_write_paths.md`,
  `reference_tool_error_text_facts_options_policy.md`, `reference_splitting_functionality_out_of_common.md`; `.claude/hooks/check-build-staleness.ps1` only if its path comment is touched by a move.
- Depends on: Step 10.
- Effect: text-neutral.
- Change: a file in one of the four interim groups of "What stays in `Common`" gets `// TODO: interim in Common (<group>): <why>`; `DocumentLookup.cs`, `WriteRefusalText.cs` and the two `ChildProcess` files get one too. The Lifecycle and `ServerBuildInfo` comments go:
  server lifecycle state that the workspace manager reads is confirmed as a `Common` helper. The `IToolFailureMapper` TODO says that `SentinelToolFactory` is in the server now, so the interface can go. TODO.md: remove the 6e item, add one item `Common leftovers
  after Phase 6` with the four groups, unblock "DTO ownership and lineage" and the unpark note of tool boundary plan 5. Roadmap: slice row 6e done, and Phase 6 "done with four interim groups", both with the hashes; the "Interim today" rows name the four groups. Docs: old paths become new ones; the
  type-home table and the family map name the real homes. In `docs/known-common-hub-stayers.txt`, holder names that left `Common` (lines of `SymbolHandle`, `ProjectNotFoundDetail`, `OperationOutcome`, `MissingTargetKinds`) are
  replaced by the current holder. Run `scripts/Generate-ArchitectureMap.ps1`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "re-check in 6e")` 0 hits; `docs/known-common-root-namespace-files.txt` and `docs/known-services-namespace-users.txt` have no entries; dispatcher: `Tests.Ratchets`, `ArchitectureDocFreshnessTests`. After a
  server restart, `McpToolSearch(mode: showList)` lists the tool names saved before Step 1, and one applied edit of a single file shows a `ReadFile` call in `hints`.
- Defaults: closed plans are not edited.
- Effort: M

## Test table

| # | Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `OperationOutcomeRoutingTests`: the four `Router_*` tests go; `Failed_IsActionable_WithoutSuggestion` (new, from the item part of `Router_NoAsyncEquivalent_...`) | common | a failed item is listed in `Actionable` | in-process | count and `Reason` of the item | green |
| 2 | `ConvertToAsyncBridgeTests` (`Tests.Asyncify`): `ConvertToAsyncBridge_AsyncOverloadAlreadyExists_Throws` (extended), `ConvertToAsyncBridge_AsyncOverloadTakesAToken_ThrowsWithoutAFact` (new) | engine | the advice the router gave travels as a fact, and only when it is right | the class's in-memory workspace | `Facts` equals one `AsyncMigrationHint(AddCancellationToken, file, method)`; `Facts` empty | green |
| 3 | `ErrorPolicyClassifierKindTests.Classifier_AgreesWithTheSets` (moved) | server | classifier and `MissingTargetKinds` agree | in-process | no kind maps to another set | green |
| 4 | `AppliedChangeSummaryTests` `RealApply_NothingDetached_NoteNamesReadFile` (now `..._FactsNameTheWrittenFile`), `RealApply_LineChangesCarryRanges_...` (now `..._NoteNamesTheChangedRanges`), `RealApply_SeveralFiles_NoReadFact` (new); `AppliedChangeSummaryFromTests.Facts_ExtraFactsAreListedBeforeTheDerivedOnes` | engine | one written file gives a `ReadTargetHint`, several give none | in-process; `InstallFixtureHintCatalog` and `RestoreHintCatalog` go | `Facts` list; for the ranges the text contains `changedRanges` | green |
| 5 | `Tests.Server`: `AppliedChangeSummaryLargeResultNoteTests` (3), `ConvertedLargeResultHintTests.AppliedChangeSummary_Note_WithDetachedChangedFiles_...`, `CompactResultLargeResultNoteTests.ModifyModifier_Applied_...`, `ToolResultMarshallerDetachedTests.Detach_ChangedFilesFromARealApply_...` | server | the stored text is still reachable | in-process marshaller | `largeResult.resultId` set and its message names `successData.changedFiles`; `Facts` as row 4 instead of tool names in `Note` | green |
| 6 | `Tests.Services.Basic`: `CompactResultDefaultTests` (2), `MemberAddResultSizeTests` (2) | service | an applied `Member` or `ModifyModifier` names the file to read | as today | `Facts` contains `ReadTargetHint` with the file; the `ReadFile` text asserts go | green |
| 7 | `RetargetForwarderCallersToolTests.NoInitializerOption_CarriesDeriveRetry` | service | no retry is left after the replay | as today | the replay's facts are the undo and the read target | green |
| 8 | `ResidualMentionSummarizerTests` (5 that read `Details`), `ResidualMentionDetailHintTests` (2), `ResidualMentionDetailPagingTests.StoredDetailEnvelope_...`: rewritten to `Facts`, not deleted | service, server | one fact per non-empty bucket, none without a stored id; the rendered call pages the bucket | as today; the renderer through `FactRenderDispatcher` | `StoredMentionsHint` list; rendered `Tool` and arguments; no `details` or `facts` key in the JSON | green |
| 9 | `MoveFileSetTests.NamespaceHandling_Update_ReportsStaleMentions`, `ChangeSignatureRenameToolTests.RenameAndRemove_ResidualMentions_ListStringHit`, `RenameSymbolSnippetRouteTests.StringLiteral_ReportedInStringBucket` (each extended) | service | the three views forward the facts | as today | buckets of the `StoredMentionsHint` facts of the view equal the keys of `ByBucket` | green |
| 10 | `LayeringRatchetTests` (changed), `Tests.Ratchets` | ratchet | nothing below the services uses their namespaces; baselines empty | source scan | scanned file count above 0, no user | green |
| 11 | `WireGoldenTests`, `ToolsetSurfaceParityTests`, `ArchitectureDocFreshnessTests` | server, harness | wire shape and tool surface unchanged | existing | goldens | green, goldens unchanged |

Row 9: if a fixture has no solution root on disk, so nothing is stored, the test asserts forwarding on a view built from a summary with a fixed result id instead.
No measurement: nothing is judged against a number.

## Out of scope

The non-goals in "Original intent".

## Risks and open decisions

None open (questions 1 to 9 are settled in the Decision log). Residuals:

- The probe ran at cb8824535. Plans that land before this one change callers, not routes; the dry runs show it.
- In the probe the tests of rows 1, 2, 4 to 9 were removed or left red, not rewritten, so their new asserts run for the first time in the steps.
- `EngineToolNameRatchetTests` does not see tool names in plain strings; Step 6 moves the largest case (`ErrorPolicyIntentTable`) out of `Common`.
- `DiagnosticReport` stays in `Common` by an earlier owner decision (TODO.md, 2026-12-22); `ToolOption` stays by the decision of 2026-12-25.