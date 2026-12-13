# Plan: Common hub family namespace sweep (second plan of roadmap Phase 4.0b)

**Status:** IMPLEMENTED 2026-12-13. Steps 1-9: 75dbe876, 2c964eb9, ec38679c, ebf1eb01, 8aff27ad, 483c0e4d, 450dab4c, afd6561a, 9ede3f6c;
step 10 in the closing commit. 61 files stay in the root namespace. Fast runs on 037315c1: 0 failures.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 4.0b (the hub families).

## Problem

The first sweep ([plan_common_family_namespace_sweep.md](plan_common_family_namespace_sweep.md), IMPLEMENTED 2026-12-01) moved the
easy and medium families and deferred the hubs (its D-Q3, D-Q19). Those files still sit in the root `RoslynSentinel.Common` namespace, so
their `using` lines show no cross-family dependencies, which is the evidence Phase 6 is planned from. 152 files were listed in
`docs/known-common-root-namespace-files.txt` on 2026-12-12 (hub, result-envelope and tool-layer files together). Per-file families:
[reference_common_family_map.md](../../references/reference_common_family_map.md) (snapshot 2026-12-01).

Goal: every file of the families in scope sits in `RoslynSentinel.Common/<Family>/` with namespace `RoslynSentinel.Common.<Family>`; the
root baseline then lists only result-envelope and tool-layer files. No behaviour or wire text change.

## Decision

- **2026-12-12, Scope (owner).** In: WorkspaceManagement, EditApplication, OperationLedger, Lookup, NotFound, CallContext, ErrorVocabulary,
  and the files held back with the hubs (`DocumentLookup.cs`, `SolutionLoadState.cs`, `ToolException.cs`, `BatchTypes.cs`).
  Out: the result-envelope family and `SentinelCallToolResult.cs` (Phase 4.1e step 7 reshapes them; so `ToolErrorCode` stays in the root
  namespace), the tool-layer families (Phase 6), moving any file out of the `Common` project, splitting or slimming
  `PersistentWorkspaceManager`.
- Carried from the first sweep (its D-Q1, D-Q2, D-Q4, D-Q14): one namespace per family; folder and namespace move together; the root
  baseline is shrink-only; no global `<Using>` for a family namespace.
- **2026-12-12, Q1 (owner; relayed by peer session "Build test area isolation plan", which quotes "yes, run the 4.0b sweep after the 4.3
  move").** This sweep runs after the Phase 4.3 Build/RunTest move.
- **2026-12-12, Q2 = A (owner, "as recommended").** `ToolEnums.cs` stays in the root namespace for Phase 6 (tool layer). It was listed with
  the held-back files in the Scope question; it is out.
- **2026-12-12, Q3 = A (owner, "as recommended").** `BatchTypes.cs` is split: `SnippetEdit`, `ModifierEdit`, `AttributeEdit`, `BaseTypeEdit`
  move to `Common/ToolVocabulary/`, the rest of the file to `Common/Migration/`. Accepted exception to the first sweep's D-Q18: Phase 6
  moves the four edit types again.
- **2026-12-12, Q4 (probe).** `MoveFile(namespaceHandling: update, dryRun: true)` per family, all `dry_run_ok` with no new compiler errors
  (files moved -> files rewritten / references): EditApplication 20 -> 354 / 2638; OperationLedger 21 -> 146 / 1166; Lookup 11 (without
  `DocumentLookup.cs`) -> 89 / 226; NotFound 8 -> 123 / 547; CallContext 4 -> 196 / 1069; ErrorVocabulary 2 -> 296 / 1759;
  WorkspaceManagement without `IWorkspaceManager.cs` 19 -> 262 / 1285; `IWorkspaceManager.cs` alone 1 -> 458 / 958. Each is under the
  500-file cap.
- **2026-12-12, Q5 (probe).** `MoveType(ownFile, dryRun: true)` takes one type per call. Without `targetFolder` the new file lands beside the
  source in `RoslynSentinel.Common`, no caller changes (`PathComparison`, `SolutionNotLoadedMessage`, `SnippetEdit`: `dry_run_ok`, 2 files
  each). The call is `MoveType(filePath, typeName, destination: "ownFile")`. With `targetFolder` the namespace stays `RoslynSentinel.Common`, and `MoveFile` refuses a same-path pair, so a split is
  `MoveType` without `targetFolder`, then `MoveFile(update)` into the family folder. `MoveType` also reformats
  `SnippetEdit.NewContent` and adds a blank line in the source file (cosmetic; INBOX line 2026-12-12).
- **Implementer defaults:**
  - Q6: `DocumentLookup.cs` (`PathComparison` to Paths) and `SolutionLoadState.cs` (`SolutionNotLoadedMessage` to NotFound) are split per
    family (first sweep's D-Q5); `ToolException.cs` moves whole to ErrorVocabulary.
  - Q7: WorkspaceManagement moves in two commits (all but `IWorkspaceManager.cs`, then it alone). The cap is the first sweep's D-Q20: a
    slice whose dry run rewrites more than 500 files is a RESCOPE to the owner.
  - Q8: `Lookup` keeps its own namespace; it is not merged into the existing `Common.Resolution`.
  - Q9: one `implementer-senior` slice per family; leftover `using RoslynSentinel.Common;` lines stay.
- **Design review (checklist items 1-7, 13).** No new type, shared value or wire key. No code is added to `Common` or to a class over 1500
  lines (`PersistentWorkspaceManager.cs`, 3571 lines, only moves). Reuses the existing ratchet. Simplest version: one `MoveFile(update)`
  per family with no splits; the three splits are there so each namespace holds one family (D-Q5, Q3).
- **2026-12-12, Readiness (plan-design): independent review clean at e8044386.** Round 1 found 6 items plus minor ones, all fixed; round 2
  confirmed them and found one stale key in step 8, fixed. Accepted: the step table has no edits, call-site or tier columns (all lanes are
  senior); the closing fast run covers three test projects.

## Execution rules

Run mode: Batched, one orchestrator for the whole plan. Slices are sequential (each rewrites consumer files across projects, so no two can
pair); no step needs the owner.

Start gate (do not start before): the Progress row "Phase 4.3: Build/RunTest move" of the roadmap reads done, with its plan(s) in
`plans/closed/` (Q1).

Before spawning a slice that needs them, the dispatcher enables the gated tools (`McpToolsetControl`): `MoveType` and `ChangeNamespace`
for step 1.

**Slice recipe** (family steps 2-9):
1. Dispatcher: `Git(status)` has no foreign change in `RoslynSentinel.Common` or in files the slice rewrites; `ListAgents` for peers; no
   slice starts while a peer holds affected files.
2. `implementer-senior`: `MoveFile(namespaceHandling: update, dryRun: true)`, one `{sourcePath, destinationPath}` pair per file into
   `RoslynSentinel.Common/<Family>/`. More than 500 files rewritten is a RESCOPE. Then the same call with `dryRun: false`.
3. `Build` 0 errors.
4. Type names held as strings: take **every type declared in the moved files** (`GetFileOutline`; several do not match their file name, for
   example `HealthComponents` and `WorkspaceStatus` in `HealthReport.cs`), then `Search(mode: text, includeTests: true)` for
   `RoslynSentinel\.Common\.(<type names>)` and update each literal to the family namespace. The main holder is
   `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs` (about 110 matches; its assertions ignore order), a file of every
   slice that moves a type named there.
5. Path-keyed entries (`"RoslynSentinel.Common/<File>.cs::Member"` in ratchet tests in `RoslynSentinel.Tests.Engines.Basic`, and
   `docs/known-*.txt` lines): change the path to the new folder. Remove the moved files from `docs/known-common-root-namespace-files.txt`.
   Each ratchet test file named under a step's "Known keys" is one of that step's files.
6. Dispatcher: commit (`Plan: plan_common_hub_family_namespace_sweep`, `Co-Authored-By`), then run on that commit, detached:
   `scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref <commit> -Projects RoslynSentinel.Tests.Engines.Basic,RoslynSentinel.Tests -Filter 'FullyQualifiedName~Ratchet|FullyQualifiedName~PersistentWorkspaceManagerApiSnapshot' -WithRatchets`.
   Read the result before the next commit.

**Extra run for startup-setting groups** (steps 2, 5, 8: `NotFoundInventoryOptions`, `ToolCallEchoOptions`, `CompilationWarmupOptions`): the
same script with `-Projects RoslynSentinel.Tests.ModelEval -Filter 'FullyQualifiedName~ConfigurationReferenceFreshnessTests|FullyQualifiedName~EnvVarDeclarationGuardTests'`.

| Step | Content | Files moved | Files rewritten (probe) | Lane |
| --- | --- | --- | --- | --- |
| 1 | split the three mixed files | 3 source files split into 6 new files; 7 files moved | not measured (splits); `PathComparison` 28 and `BatchTypes` rest 29 consumers by text search | implementer-senior |
| 2 | NotFound | 8 | 123 | implementer-senior |
| 3 | Lookup | 12 | 89 without `DocumentLookup.cs` | implementer-senior |
| 4 | OperationLedger | 21 | 146 | implementer-senior |
| 5 | CallContext | 4 | 196 | implementer-senior |
| 6 | ErrorVocabulary | 2 | 296 | implementer-senior |
| 7 | EditApplication | 20 | 354 | implementer-senior |
| 8 | WorkspaceManagement A | 20 | 262 without `SolutionLoadState.cs` | implementer-senior |
| 9 | WorkspaceManagement B | 1 | 458 | implementer-senior |
| 10 | closing | 0 | - | dispatcher |

All lanes are `implementer-senior`: each slice is over the `implementer-sweep` limits in `.claude/implementer-tiers.json` (files and call
sites) and has string and baseline fixes to judge.

**Tests** (all existing; no new test):

| Test | Behaviour | Pass criterion |
| --- | --- | --- |
| `CommonFamilyNamespaceRatchetTests.RootNamespaceFiles_AreExactlyTheBaseline` | root namespace holds exactly the baseline files | both differences empty |
| `CommonFamilyNamespaceRatchetTests.FamilyFolders_FilesMatchTheirFolderNamespace` | folder equals namespace | empty list |
| `PersistentWorkspaceManagerApiSnapshotTests.PublicSurface_MatchesBaseline`, `InterfaceMaps_MatchBaseline` | the manager's surface is unchanged apart from namespaces | equivalent sets |
| `OperationResultCodeSweepTests` (class) | the `ApplyOutcome.Error` literal still names a real member | green |
| `ConfigurationReferenceFreshnessTests`, `EnvVarDeclarationGuardTests` | setting groups unchanged | green |

Baseline: 0 failing tests; `Build` 0 errors.

## Steps

### Step 1 - Split the three mixed files
- Files: `RoslynSentinel.Common/DocumentLookup.cs`, `SolutionLoadState.cs`, `BatchTypes.cs`; new `Paths/PathComparison.cs`,
  `NotFound/SolutionNotLoadedMessage.cs`, `ToolVocabulary/{SnippetEdit,ModifierEdit,AttributeEdit,BaseTypeEdit}.cs`,
  `Migration/BatchTypes.cs`; `docs/known-common-root-namespace-files.txt`, `docs/known-handwritten-tool-hints.txt`,
  `docs/known-services-namespace-users.txt`, `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs` (`BatchResultSummary`,
  near line 26).
- Depends on: the start gate.
- Effect: text-neutral.
- Change: `MoveType(filePath, typeName, destination: "ownFile")` without `targetFolder`, once per type, for `PathComparison`,
  `SolutionNotLoadedMessage` and the four edit types. Then `MoveFile(namespaceHandling: update)`, one call per destination folder:
  `PathComparison.cs` to `Paths/`, `SolutionNotLoadedMessage.cs` to `NotFound/`, the four edit-type files to `ToolVocabulary/`,
  `BatchTypes.cs` to `Migration/`. Recipe steps 3-6; `BatchTypes.cs` leaves the root baseline, the other two source files stay until their
  family step. The `LoadWaitTimedOut` line of `known-handwritten-tool-hints.txt` (line 6) and any `::` key for a moved member take the new
  file path. `SolutionNotLoadedMessage` uses `RoslynSentinel.Services.Core.Hints` (`ToolCallHint`), so in
  `known-services-namespace-users.txt`: add `RoslynSentinel.Common/NotFound/SolutionNotLoadedMessage.cs`, remove the now-unused
  `using RoslynSentinel.Services.Core.Hints;` from `SolutionLoadState.cs` (`UsingDirective`) and remove that file's line
  (`LayeringRatchetTests.ServicesNamespaceUsers_BelowTheServicesLayer_AreInTheBaseline`). The dispatcher adds
  `RoslynSentinel.Tests.Server` to this step's `-Projects` (`ToolHintRatchetTests` checks the hint baseline).
- Done when: `Build` 0 errors; no new file is left in the root of `RoslynSentinel.Common`; ratchets and the API snapshot green.
- Defaults: these `MoveFile` calls could not be dry-run (the files do not exist yet). If one refuses, use `MoveFile(keep)` then
  `ChangeNamespace(filePath: <new file>, matchFolder: true)`. The `MoveType` reformatting is accepted as is.
- Effort: M
- Done: 75dbe876

### Step 2 - NotFound
- Files: `FileNotFoundMessage`, `MissingTargetKinds`, `NotFoundEvidence`, `NotFoundInventoryOptions`, `NotFoundMemberInventory`,
  `ProjectNotFoundDetail`, `SpeculativeAdvice`, `SymbolNotFoundDetail` (all `.cs`); baselines.
- Depends on: 1
- Effect: text-neutral.
- Change: slice recipe into `NotFound/`. Known keys: `known-services-namespace-users.txt` entries `FileNotFoundMessage`,
  `SymbolNotFoundDetail`. Extra ModelEval run. `RoslynSentinel.Engines.Basic/NearMissDetector.cs:11` aliases
  `RoslynSentinel.Common.SymbolCandidate`, which moves; `Build` confirms it followed.
- Done when: `Build` 0 errors; ratchets and the two guard classes green.
- Defaults: recipe.
- Effort: S
- Done: 2c964eb9

### Step 3 - Lookup
- Files: `AmbiguousCandidate`, `ISymbolResolver`, `MissingParameterListResolver`, `NonProjectFile`, `ProjectLookup`,
  `SolutionProjectLocator`, `SymbolHandle`, `SymbolResolution`, `SymbolResolver`, `SymbolValidator`, `SymbolWireResolver`,
  `DocumentLookup` (all `.cs`); baselines.
- Depends on: 1
- Effect: text-neutral.
- Change: slice recipe into `Lookup/`. Known keys: `PathComparisonRatchetTests` (near line 159), `known-services-namespace-users.txt`
  entries `DocumentLookup`, `SymbolValidator`, `SymbolWireResolver`. `RoslynSentinel.Tests/MissingParameterListResolverTests.cs:5` aliases a
  moving type; `Build` confirms it followed.
- Done when: `Build` 0 errors; ratchets green.
- Defaults: recipe.
- Effort: S
- Done: ec38679c

### Step 4 - OperationLedger
- Files: `EditAttributionFindings`, `EditAttributionLedger`, `EditAttributionWording`, `EditEffect`, `EditEffectEvidence`,
  `EditEffectIndex`, `EditEffectNames`, `EditEffectSeeder`, `IObservedContentLedger`, `IScopedOperationLedger`, `LedgerEntryBase`,
  `LedgerMessages`, `ObservedContentExtensions`, `OperationBlobHelper`, `OperationBlobWriter`, `OperationDetailResult`,
  `OperationItemRecord`, `OperationOutcome`, `OperationSummary`, `ScopedOperationLedgerEngine`, `Workspace/ObservedHashLedger` (all `.cs`);
  baselines.
- Depends on: 1
- Effect: text-neutral.
- Change: slice recipe into `OperationLedger/`. Known keys: `BareFileWriteRatchetTests` (near lines 42-45),
  `known-services-namespace-users.txt` entry `LedgerMessages`. Operation blobs: confirm no written JSON holds a namespace-qualified type
  name (`Search` for `$type`, `FullName` in these files).
- Done when: `Build` 0 errors; ratchets green.
- Defaults: a type name found in persisted JSON is a RESCOPE.
- Effort: S
- Done: ebf1eb01

### Step 5 - CallContext
- Files: `ToolCallContext`, `ToolCallEchoOptions`, `ToolCallReason`, `ToolCallTranscript` (all `.cs`); baselines.
- Depends on: 1
- Effect: text-neutral.
- Change: slice recipe into `CallContext/`. Known key: `BareFileWriteRatchetTests` (near line 51). Extra ModelEval run.
- Done when: `Build` 0 errors; ratchets and the two guard classes green.
- Defaults: recipe.
- Effort: S
- Done: 8aff27ad

### Step 6 - ErrorVocabulary
- Files: `EngineError.cs`, `ToolException.cs`; baselines.
- Depends on: 1
- Effect: text-neutral.
- Change: slice recipe into `ErrorVocabulary/`. The `TODO` near `ToolException.cs:367` (area exception types get area namespaces later) is
  left as it is.
- Done when: `Build` 0 errors; ratchets green.
- Defaults: recipe.
- Effort: S
- Done: 483c0e4d

### Step 7 - EditApplication
- Files: `AppliedChangeSummary`, `AppliedEditSpan`, `ApplyCancellationTokenToFileResult`, `ApplyChangesResult`, `ApplyOutcome`,
  `CollateralChangeGuard`, `ContextHelper`, `DocumentChangeSet`, `DocumentEditResult`, `EditOutcomeExtensions`, `FileLineChange`,
  `FileMoveMemory`, `ProjectEditResult`, `RoslynFormattingHelper`, `UndoLastOnlyGuard`, `ValidateAndApplyHelper`, `ValidateAndApplyService`,
  `ValidationEngine`, `WriteRefusal`, `WriteToolAdviceHelper` (all `.cs`); `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`;
  baselines.
- Depends on: 1
- Effect: text-neutral.
- Change: slice recipe into `EditApplication/`. `OperationResultCodeSweepTests.cs:47` holds `"RoslynSentinel.Common.ApplyOutcome.Error"`.
  Known keys: `AppliedChangeSummaryConstructionRatchetTests` (near line 17), `NewlineLiteralRatchetTests` (21, 32),
  `WhitespaceRatchetTests` (26-27), `known-services-namespace-users.txt` entries `AppliedChangeSummary`, `ValidateAndApplyService`,
  `WriteRefusal`, `WriteToolAdviceHelper`. Add `-Projects ...,RoslynSentinel.Tests.Server` and
  `FullyQualifiedName~OperationResultCodeSweepTests` to the recipe's run.
- Done when: `Build` 0 errors; ratchets and the sweep class green.
- Defaults: recipe.
- Effort: M
- Done: 450dab4c

### Step 8 - WorkspaceManagement, batch A
- Files: `CompilationWarmupModels`, `CompilationWarmupOptions`, `DriftMessages`, `EdgeGateLease`, `HealthReport`,
  `IBackgroundReloadSource`, `ISolutionProvider`, `IWorkspaceHealthReporter`, `IWorkspaceMutator`, `IWorkspaceReader`, `IWorkspaceWarmup`,
  `PersistentWorkspaceManager`, `Workspace/ReloadTriggerClassifier`, `Workspace/SolutionFolderItemReader`, `Workspace/WatcherPathFilters`,
  `Workspace/WorkspaceFileContent`, `Workspace/WorkspaceStatusBuilder`, `WorkspaceHealthReport`, `WorkspaceReloadFailure`,
  `SolutionLoadState` (all `.cs`); `RoslynSentinel.Tests.Engines.Basic/CommonFamilyNamespaceRatchetTests.cs`; baselines.
- Depends on: 1, 4 (`Workspace/` is empty only after both)
- Effect: text-neutral.
- Change: slice recipe into `WorkspaceManagement/`. Remove `"Workspace"` from `ExemptFamilyFolders` in the ratchet (near line 23) and from
  the comment above it (near line 22). Known keys: `WhitespaceRatchetTests` (near line 31), `known-services-namespace-users.txt` entries `DriftMessages`,
  `PersistentWorkspaceManager`, `WorkspaceReloadFailure` (step 1 already removed the `SolutionLoadState` line). Extra ModelEval run.
- Done when: `Build` 0 errors; ratchets, API snapshot and the two guard classes green; `RoslynSentinel.Common/Workspace/` holds no `.cs`
  file.
- Defaults: recipe.
- Effort: M
- Done: afd6561a

### Step 9 - WorkspaceManagement, batch B
- Files: `IWorkspaceManager.cs`; baselines.
- Depends on: 8
- Effect: text-neutral.
- Change: slice recipe into `WorkspaceManagement/`. Probe: 458 files rewritten; over 500 at run time is a RESCOPE.
- Done when: `Build` 0 errors; ratchets and API snapshot green.
- Defaults: the manager logs through `ILogger<IWorkspaceManager>` (`PersistentWorkspaceManager.cs:42`), so its log category changes with
  this step (log text only). The snapshot's constructor row (near line 24) changes here too.
- Effort: S
- Done: 9ede3f6c

### Step 10 - Closing
- Files: [reference_common_family_map.md](../../references/reference_common_family_map.md), the roadmap (Phase 4.0b section, its Progress row
  and Status bullets), `docs/current/TODO.md`, current reference docs that name a moved path,
  [finding_per_area_data_carrier_variants.md](../../findings/finding_per_area_data_carrier_variants.md) (anchors),
  `docs/generated/todo_markers.md` (regenerate with `scripts/Get-TodoMarkers.ps1`).
- Depends on: 2-9
- Effect: text-neutral.
- Change: verify the root baseline lists only result-envelope and tool-layer files; correct the map (moved rows, plus the stale rows
  `GuidanceHint.cs`, `Finding.cs`, `ToolErrorMapper.cs`, `MultiDocumentEditResult.cs`, and `OtherDataItem.cs` as ResultEnvelope); run
  `suite: fast` for `RoslynSentinel.Tests`, `RoslynSentinel.Tests.Engines.Basic` and `RoslynSentinel.Tests.Server`. Stated deviation from
  "every test project covering a changed production project": the other projects only had `using` lines rewritten, which `Build` proves,
  and the nightly covers them.
- Done when: 0 failures (re-run a failure alone); docs updated; plan closed.
- Defaults: a slice finding (tool gap, wrong map row) is an INBOX line, not a fix here.
- Effort: S

## Out of scope

- Result-envelope and tool-layer files, including `ToolEnums.cs` and `SentinelCallToolResult.cs`.
- Moving files out of `Common`; wire text changes; slimming `PersistentWorkspaceManager`.
- `RoslynSentinel.Common/LinkedDocuments.cs` (root folder, namespace `RoslynSentinel.Engines.Core`): Phase 6.

## Risks and open decisions

- No open questions.
- Files added to a hub family before the run (the 4.3 move and other work): the dispatcher compares the root baseline with these step lists
  at the start and adds each new hub file to its family's step; a new file that fits no in-scope family is left.
- Probe counts are from 2026-12-12, before the 4.3 move; each slice's dry run re-measures.
- Peer sessions: the Phase 4.3 plan's session owns the roadmap's Phase 4.3 parts; this plan's session owns the Phase 4.0b section, its
  Progress row and Status bullets.
