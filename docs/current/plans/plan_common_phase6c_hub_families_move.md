# Plan: Phase 6c - move the seven Common hub families to their area homes

**Status:** DRAFT 2026-12-22, ON HOLD (owner 2026-12-22): re-planned after plan_movefile_set_moves lands, from its Step 5 live dry runs (probe records appended at the end); readiness round 1 findings at the end. 2026-12-23: plan_movefile_set_moves landed (a5395bb4a), so the hold condition is met; the re-plan has not started.

**Part of:** [plan_roadmap_layering_and_project_splits.md](plan_roadmap_layering_and_project_splits.md), Phase 6, slice 6c.

## Problem

`RoslynSentinel.Common` still holds seven hub families that are engine-level functionality, not the small shared core the roadmap's
"Target state" allows in `Common`: EditApplication (24 files), NotFound (20), OperationLedger (20), WorkspaceManagement (19), Snippets (18),
Lookup (11), LineEndings (9); 121 files by folder count on 2026-12-22. The prerequisite, Phase 6b
([plan](closed/plan_common_phase6b_operation_context_split.md), "Hub sizing"), is done: no hub file reads a delivery member of the
call context any more. The parked `BuildModel` move (TODO.md) waits on this slice, and the line-ending policy move (TODO.md) belongs to it.

## Original intent

(Owner-confirmed intake, 2026-12-22.)

- **Goal:** move the seven hub families out of `Common`. Each family goes to the area project that uses it, and into an `Engines.Core`
  slice (one folder and namespace per area) only when several areas use it. The line-ending policy moves with them.
- **Hard requirements (must hold):** moves only - no wire text, output shape or operation-blob JSON change; every slice compiles and its
  tests stay green; moves go through the tools (`MoveFile`/`MoveType` or a playbook), not hand edits.
- **Aims:** what is left of each family in `Common` is only what "Target state" lists for `Common` (workspace interfaces, shared error
  types, small DTOs); the `FlavorReferenceRatchetTests` and the root-namespace baseline hold. (The aim "the parked `BuildModel` move can be
  unparked" was dropped by the owner 2026-12-22, 6c.4: the diagnostic DTOs stay in `Common` as shared DTOs and `BuildResult` moves after the
  `GetDiagnostics` fold, TODO.md.)
- **Non-goals:** the delivery move (6d), hint rendering (6e), the SubAgent split (6f), taking `PersistentWorkspaceManager` apart (PWM P7),
  splitting the engines into area projects (later roadmap), renames.
- **Parent target state:** roadmap "Target state": `Common` holds configuration, paths, small shared helpers and DTOs, shared error types,
  the result contract and workspace interfaces, and never holds significant functionality; code is organized vertically by area.

## Decision

- **2026-12-22, 6c.3 (grounding):** WorkspaceManagement goes to `Engines.Core/WorkspaceManagement`, not `Engines.Core.Workspace`: EC, EA and
  `Services.Core` cannot see EW, and EC uses 14 WorkspaceManagement files.
- **2026-12-22, 6c.5 (decided, toward target state):** a hub file with one consuming area goes to that area (`Services.Basic`,
  `Server.Advanced`, `Engines.Core.Workspace`), not to EC with its family; "Target state", Dependencies: EC only when several areas use it.
  Exception: `WorkspaceHealthReport` is left to the 5.5 workspace plan (its Decision 5.5.7), which moves it with its service. A LineEndings
  file used only by EW still goes to `Engines.Core/LineEndings` when another LineEndings file in `Common` uses it (probe 6c.7).
- **2026-12-22, 6c.6 (decided, sequencing):** run order 6d, then 6c, then the 5.5 workspace slice. 6d moves `ToolResultMarshaller` and
  ToolSurface, which pin `NotFoundEvidence` (and its cycle `EditEffectEvidence`, `EditAttributionFindings`, `EditAttributionWording`) and
  `NameCandidates` in `Common`; after 6d they move in 6c instead of waiting for 6e. 6c re-measures its stay-set in its Step 1.
- **2026-12-22, 6c.8 (decided):** forced stayers stay as interim, each with a `// TODO:` naming its blocker, re-checked in 6e. Two cheap
  enabling steps come first: split `DocumentLookupResult` out of `DocumentLookup.cs` (`MoveType`; frees about 19 stayers) and turn the
  blocking crefs into plain text. What stays matches "Target state" for `Common` (workspace interfaces, shared error types, small DTOs).
- **2026-12-22, 6c.7 (probe, server at HEAD b25973b49, all `dryRun: true`, nothing written):**
  - `MoveFile` of the 8 LineEndings files (all but `IEolResolver.cs`) to `RoslynSentinel.Engines.Core/LineEndings/`, `namespaceHandling:
    update`, `addProjectReferences` and `addInternalsVisibleTo` true: refused, project cycle, "project 'RoslynSentinel.Common' references
    'RoslynSentinel.Common.LineEndings.EolUtilities'" (the pin is `Common/Snippets/DiffEngine.cs`). A subset of 5 was refused the same way
    (pin `EolResolver`, inside the family). The route works and refuses correctly; the move order is file-level dependents first, so
    LineEndings moves after Snippets, not first (corrects the grounding's "can move first").
  - Two files with different destination folders in one `update` call: refused, "the planner changes one namespace per call; the files
    expect 2 different namespaces ... Options: one MoveFile call per destination namespace, or namespaceHandling keep".
  - Consequence (decided): one `MoveFile` call per destination folder, in file-level topological order (dependents first), produced by a
    playbook from the Step 1 inventory. A file-level cycle across two families moves into one folder in one call: the evidence cycle
    (`NotFoundEvidence`, `EditEffectEvidence`, `EditAttributionFindings`, `EditAttributionWording`) into `Engines.Core/NotFound`, the
    `DocumentLookup`/`FileNotFoundMessage` pair into `Engines.Core/Lookup`.
- **2026-12-22, 6c.10 (owner, Option B):** a separate small plan, [plan_movefile_set_moves.md](closed/plan_movefile_set_moves.md), runs between 6d
  and 6c and gives `MoveFile` (1) a refusal that lists every blocking reference with the referencing file, (2) per-file folder namespaces under
  `update` in one call, (3) a movable-subset mode that moves the largest subset no remaining source file uses and reports the stayers with
  their pins. 6c then runs as a handful of `MoveFile` calls by `implementer-senior`, with no playbook or private server. `TypeConsumers` gives
  the destination per type (project granularity; it reports intra-`Common` use as Stays, so it does not replace the subset mode).
- **2026-12-22, 6c.9 (implementer default):** `PersistentWorkspaceManagerApiSnapshotTests` and the path-keyed ratchet baselines are re-keyed in
  the step that moves the type.

- **2026-12-22, 6c.11 (decided, follows 6c.10):** with per-file namespaces in one `update` call (MoveFile plan M.4), the cross-family file
  cycles no longer need one shared folder: every file goes to its own family folder, and the "one folder per cycle" rule of 6c.7 is withdrawn.
  The whole hub set moves in one `MoveFile(movableSubsetOnly: true)` call, repeated on the left-behind files until a call moves nothing (a
  later pass can free files whose pins moved in the earlier one).
- **2026-12-22, 6c.12 (decided):** single-user overrides (6c.5), from the grounding's consumer scan, confirmed by the dry run and the gate:
  `DriftHint`, `DriftMessages` -> `Services.Basic/WorkspaceManagement/`; `BatchFailureMessage`, `BatchSnippetMiss`, `ReplaceSnippetResult` ->
  `Services.Basic/Snippets/`; `UndoLastOnlyGuard`, `FileLineChange`, `AppliedEditSpan` -> `Services.Basic/EditApplication/`;
  `OperationDetailResult` -> `Services.Core/OperationLedger/`; `CompilationWarmupOptions` -> `Server.Advanced/WorkspaceManagement/`. Every other
  file -> `Engines.Core/<Family>/`. Excluded: `WorkspaceHealthReport.cs` (5.5 plan) and `IEolResolver.cs` (a workspace interface).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Common/LineEndings/EolUtilities.cs` | exists |
| path | `RoslynSentinel.Common/Lookup/DocumentLookup.cs` | exists |
| path | `RoslynSentinel.Common/EditApplication/WriteRefusal.cs` | exists |
| path | `RoslynSentinel.Common/NotFound/NotFoundEvidence.cs` | exists |
| path | `RoslynSentinel.Common/OperationLedger/EditEffectEvidence.cs` | exists |
| path | `RoslynSentinel.Common/WorkspaceManagement/WorkspaceHealthReport.cs` | exists |
| path | `RoslynSentinel.Common/CallContext/OperationContext.cs` | exists |
| path | `RoslynSentinel.Common/CallGuards/BatchResultSummary.cs` | exists |
| path | `RoslynSentinel.Common/Lifecycle/ServerInstanceIdentity.cs` | exists |
| path | `RoslynSentinel.Common/ErrorVocabulary/SentinelException.cs` | exists |
| path | `RoslynSentinel.Engines.Core/NotFound` | exists |
| path | `RoslynSentinel.Tests.Ratchets/CommonFamilyNamespaceRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/CommonHubStayerBaselineTests.cs` | absent (new) |
| path | `docs/known-common-hub-stayers.txt` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs` | exists |
| path | `docs/known-services-namespace-users.txt` | exists |
| path | `docs/current/references/reference_common_family_map.md` | exists |
| type | `RoslynSentinel.Common.Lookup.DocumentLookupResult` | exists |
| snippet | `RoslynSentinel.Common/CallContext/OperationContext.cs`: `cref="EditEffectEvidence"` | 2 matches |
| snippet | `RoslynSentinel.Common/CallGuards/BatchResultSummary.cs`: `cref="OperationSummary.DeriveOutcome"` | 1 match |
| snippet | `RoslynSentinel.Common/Lifecycle/ServerInstanceIdentity.cs`: `cref="EditEffect.ServerInstanceId"` | 1 match |
| number | `(Get-ChildItem RoslynSentinel.Common/EditApplication,RoslynSentinel.Common/NotFound,RoslynSentinel.Common/OperationLedger,RoslynSentinel.Common/WorkspaceManagement,RoslynSentinel.Common/Snippets,RoslynSentinel.Common/Lookup,RoslynSentinel.Common/LineEndings -Filter *.cs).Count` | 121 |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| probe | `MoveFile` on the LineEndings set and on two families | probe record: Decision 2026-12-22, 6c.7 |

## Execution rules

Run mode: Batched (default; several slices across projects).

- **Run order:** after [6d](closed/plan_common_phase6d_delivery_move.md) and [plan_movefile_set_moves](closed/plan_movefile_set_moves.md) (this plan's
  Step 3 uses `movableSubsetOnly`); the running server must be rebuilt and restarted after the MoveFile plan lands (verify with
  `McpToolSearch(mode: showSchemas, toolNames: "MoveFile")`: the parameter is listed). Before the 5.5 workspace plan.
- **Compile gate:** `MoveFile` with `dryRun: true` first, then the same call for real, `namespaceHandling: "update"`, `addProjectReferences:
  true`. A needed `InternalsVisibleTo` is added by `Edit` (navigation plan R6). Stale `using`s are removed with `UsingDirective(remove)`.
- **Tests:** after each step the dispatcher runs `Tests.Ratchets` and the test projects the step names; after Step 3 the fast suites of
  every test project whose files the move rewrote (listed in the `MoveFile` result), one `RunTest` at a time.

Overlap: session "Proposal_pwm_composition_facade P7 design" is writing
[plan_pwm_p7_write_chokepoint_pipeline.md](closed/plan_pwm_p7_write_chokepoint_pipeline.md) (untracked on 2026-12-22), which adds
`RoslynSentinel.Common/EditApplication/WriteRefusalText.cs` and edits `WriteRefusal.cs`. P7 run timing is unknown (peer reply 2026-12-22,
plan still DRAFT). Either order works: `WriteRefusalText.cs` sits beside `WriteRefusal.cs` (it cannot go to an engine project while
`WriteRefusal` is in `Common`), so if P7 lands first 6c moves both together; if 6c lands first, P7 Step 2 follows `WriteRefusal`'s new home
(peer, 2026-12-22). Whichever lands second re-checks its file list.

| Step | Files | Edits / operations | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 5 | 1 `MoveType`, about 8 edits | 1 | implementer (D1) |
| 2 | 2 new | 1 test class, 1 baseline | 1 | test-writer |
| 3 | about 75 moved, callers by the tool | 1-3 `MoveFile` calls plus pin re-keys | many | implementer-senior |
| 4 | the stayers, 1 baseline | one TODO each | 1 | implementer (D2) |
| 5 | docs | edits, regeneration | - | dispatcher |

## Steps

### Step 1 - Enabling edits (text-neutral)
- Files: `RoslynSentinel.Common/Lookup/DocumentLookup.cs`, `RoslynSentinel.Common/CallContext/OperationContext.cs`,
  `RoslynSentinel.Common/CallGuards/BatchResultSummary.cs`, `RoslynSentinel.Common/Lifecycle/ServerInstanceIdentity.cs`,
  `RoslynSentinel.Common/ErrorVocabulary/SentinelException.cs`.
- Depends on: none (can run before the MoveFile plan lands).
- Effect: text-neutral.
- Change: (1) `McpToolsetControl(names: ["MoveType"], enabled: true)`, then `MoveType` of `DocumentLookupResult` out of `DocumentLookup.cs` to
  its own file in `Common/Lookup/` (it stays: `IWorkspaceReader` uses it; the static `DocumentLookup` helper can then move, freeing about 19
  stayers). (2) In the four files, each `<see cref="X"/>` whose `X` is a type in the seven hub folders that is expected to move becomes
  `<c>X</c>` (a cref pins the type, probe of the PWM move); crefs to `FailureCode`, `ISolutionProvider` and other staying types are kept.
- Done when: `Build` 0 errors; `GetFileOutline` of `DocumentLookup.cs` lists no `DocumentLookupResult`.
- Defaults: when unsure whether a cref target moves, turn it into `<c>` (harmless).
- Effort: S

### Step 2 - Hub stayer ratchet (new test, generated baseline)
- Files: new `RoslynSentinel.Tests.Ratchets/CommonHubStayerBaselineTests.cs`, new `docs/known-common-hub-stayers.txt`.
- Depends on: none (pairs with Step 1).
- Effect: text-neutral.
- Change: a test `HubFolderFiles_AreExactlyTheBaseline` that lists the `.cs` files under the seven `Common` hub folders (repo-relative, sorted)
  and compares them with the baseline file, with the same update mechanism as
  `CommonFamilyNamespaceRatchetTests.RootNamespaceFiles_AreExactlyTheBaseline` (read it for the env var and helper). The baseline is written
  by the update mode now (121 lines plus the `DocumentLookupResult` file once Step 1 lands) and rewritten by Step 3.
- Done when: dispatcher: `RunTest` `Tests.Ratchets` filter `FullyQualifiedName~CommonHubStayerBaseline` green.
- Defaults: a file added to a hub folder later fails the test until the baseline is regenerated (the list only shrinks by intent; a grow is
  a review signal).
- Effort: S

### Step 3 - Move the hub set (one subset call, repeated to a fixed point)
- Files: every `.cs` file under the seven folders except `WorkspaceHealthReport.cs` and `IEolResolver.cs` (6c.12); callers by the tool;
  `docs/known-common-hub-stayers.txt`; the path-keyed pins (Grounding: `docs/known-services-namespace-users.txt`,
  `AppliedChangeSummaryConstructionRatchetTests`, `BareFileWriteRatchetTests`, `NewlineLiteralRatchetTests`, `PathComparisonRatchetTests`,
  `OperationResultCodeSweepTests`, `PersistentWorkspaceManagerApiSnapshotTests`); csproj files the tool edits.
- Depends on: Steps 1 and 2, the MoveFile plan, 6d.
- Effect: text-neutral.
- Change: (1) `MoveFile(dryRun: true, movableSubsetOnly: true, namespaceHandling: "update", addProjectReferences: true, moves: [...])` with one
  pair per file: destination `RoslynSentinel.Engines.Core/<Family>/<File>.cs`, or the 6c.12 override. Save the result (moved list,
  `leftBehind` rows) under the scratch root. (2) Check the left-behind list against "Target state" for `Common`: a stayer that is significant
  functionality (more than a contract, DTO, interface or small helper) is listed in the step report with its pin. (3) The same call without
  `dryRun`. (4) Repeat steps (1)-(3) on the left-behind files until a call moves nothing (6c.11). (5) Re-key the pins the moves broke, in the
  same commit as the move that broke them; regenerate the hub stayer baseline; `PersistentWorkspaceManagerApiSnapshotTests` takes the new
  full names. (6) The new `Engines.Core.Workspace -> Engines.Core` reference is added by the tool; confirm `FlavorReferenceRatchetTests` and
  `LayeringRatchetTests` pass.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Ratchets`, then the fast suites of the rewritten test projects (from the result),
  one at a time; the final dry run moves nothing.
- Defaults: commit per `MoveFile` call that applied (each is green); an override destination the gate refuses (a second user found) falls back to
  `Engines.Core/<Family>/`; PWM P7 overlap per "Overlap" below.
- Effort: L

### Step 4 - A TODO on every stayer
- Files: the files left in the seven hub folders (`docs/known-common-hub-stayers.txt`), `docs/current/INBOX.md`.
- Depends on: Step 3.
- Effect: text-neutral.
- Change: above each stayer's first type declaration: `// TODO: stays in Common because <pin type> is used by <referencing file>; re-check
  in 6e` (pins from the last `leftBehind` rows; a workspace interface or shared DTO that "Target state" keeps in `Common` gets `// NOTE:
  stays in Common: <interface | shared DTO> (Target state)` instead, no TODO). One INBOX line per TODO.
- Done when: `Build` 0 errors; every file in the stayer baseline has a `TODO:` or `NOTE:` line naming why it stays.
- Defaults: none.
- Effort: S

### Step 5 - Docs
- Files: `docs/current/references/reference_common_family_map.md`, `docs/current/references/reference_architecture_map.md`, generated docs,
  `docs/current/plans/plan_roadmap_layering_and_project_splits.md` (Phase 6 slice table, Progress), `docs/current/TODO.md` (6c and line-ending lines).
- Depends on: Step 4.
- Effect: text-neutral.
- Change: the family map shows the new homes and the stayers; `scripts/Generate-ArchitectureMap.ps1`; TODO lines for 6c and the line-ending
  policy move to `CLOSED.md` via the plan's closing commit.
- Done when: dispatcher: `RunTest` `Tests.Server` filter `FullyQualifiedName~ArchitectureDocFreshness`.
- Defaults: none.
- Effort: S

## Test table

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `CommonHubStayerBaselineTests.HubFolderFiles_AreExactlyTheBaseline` (new, Step 2) | ratchet | what stays in the hub folders is recorded and only shrinks | file scan | exact list vs `docs/known-common-hub-stayers.txt` | green |
| `CommonFamilyNamespaceRatchetTests` (existing) | ratchet | folder=namespace in `Common` and `Engines.Core` | source scan | namespaces | green |
| `FlavorReferenceRatchetTests`, `LayeringRatchetTests` (existing) | ratchet | references stay one-way | csproj and source scan | baselines | green |
| `PersistentWorkspaceManagerApiSnapshotTests` (existing, re-keyed) | engine | PWM public surface unchanged except type full names | reflection | snapshot | green after re-key |
| fast suites of the rewritten test projects (existing) | all | behaviour unchanged | existing | existing | green |

No measurement: moves only.

## Out of scope

See "Original intent", non-goals. Also: `Common/BuildModel` (TODO.md, rescoped 2026-12-22), `WorkspaceHealthReport` (5.5 plan).

## Grounding (2026-12-22, explore-tier2 sonnet)

- 123 files (EditApplication 24, NotFound 20, OperationLedger 20, WorkspaceManagement 19, Snippets 18, Lookup 11, LineEndings 9, plus
  BuildModel 2). 6b "Hub sizing" is stale by +2 (OperationLedger, WorkspaceManagement +1 each).
- Six families (all but LineEndings) form one dependency cycle: they share one destination or move in lock-step, dependents first.
  LineEndings depends only on `IEolResolver`, but other families use it, so it cannot move first (corrected by probe 6c.7).
- Destination: `Engines.Core/<Family>`, namespace `RoslynSentinel.Engines.Core.<Family>` (`CommonFamilyNamespaceRatchetTests` folder=namespace
  rule). `Engines.Core.Workspace` is not viable (EC, EA and `Services.Core` do not reference it; EC uses 14 WorkspaceManagement files); EW
  needs a new `ProjectReference` to EC. `Engines.Core/NotFound` already exists (5 files). `Engines.RoslynFeatures` needs EC if `DocumentChangeSet` moves.
- Forced stayers (about 48 files): types used by files that stay in `Common` or sit in `Git` (`GitEngine` -> `ISolutionProvider`,
  `GitErrorCodes` -> `MissingTargetKinds`, `SentinelException`, `OperationContext` -> `EditEffect*`, `FailureDetail`, `ItemFailure`,
  `SelectionFact`, `RuntimeStateRetention` -> `OperationBlobWriter`), the 9 workspace interfaces and their closure; 6e files pin more
  (`ToolErrorDetail`, which stays in `Common` after 6d; `ToolResultMarshaller`, ToolSurface and `McpToolSchemaPatcher` left `Common` in 6d,
  so their pins on `NotFoundEvidence`, `NameCandidates` and `ReplaceSnippetOptions` are gone - re-measure).
  About 19 stayers exist only because `DocumentLookup.cs` holds both `DocumentLookupResult` and the static helper (a `MoveType` split frees them).
- Cref-only references block `MoveFile` (project-cycle refusal, PWM move probe): `OperationContext.cs`, `BatchResultSummary.cs`,
  `ServerInstanceIdentity.cs`, `SentinelException.cs`.
- Pins to re-key: `docs/known-services-namespace-users.txt` (2 lines), `AppliedChangeSummaryConstructionRatchetTests`,
  `BareFileWriteRatchetTests`, `NewlineLiteralRatchetTests`, `PathComparisonRatchetTests`, `PersistentWorkspaceManagerApiSnapshotTests`
  (about 60 FQN strings), `OperationResultCodeSweepTests`. No operation-blob type names found (`LedgerEntryBase` has no discriminator).
- BuildModel: `DiagnosticReport` is pinned by `ApplyChangesResult` (stays) and `FailureDetail` (CallGuards, 6e): the TODO.md unpark condition
  is not met by 6c.
- No hub file over 680 lines; 16 production files over 1500 lines get `using` edits only.

## Risks and open decisions

1. Per family homes: settled by grounding (see Grounding); the per-file list is produced in Step 1 (inventory).
2. Order against PWM P7: settled as an implementer default (see Execution rules, Overlap): either order, the second re-checks.
3. Destination of WorkspaceManagement: settled by grounding - `Engines.Core/WorkspaceManagement`, not `Engines.Core.Workspace`.
4. Settled 2026-12-22 (owner): the `BuildModel` aim is dropped (Original intent).
5. Single-user files (`DriftHint`, `DriftMessages`, `WorkspaceHealthReport`, `BatchFailureMessage`, `BatchSnippetMiss`, `ReplaceSnippetResult`
   -> `Services.Basic`; `CompilationWarmupOptions` -> `Server.Advanced`; `EolResolver` and friends -> EW): to their user or to EC with the family.
6. Run order against 6d: 6d (done 2026-12-23) moved `ToolResultMarshaller` and ToolSurface, which pinned hub types; `ToolErrorDetail` stays.
7. Tool probe: `MoveFile` dry run of one family folder to `Engines.Core/<Family>` with `namespaceHandling: update`.
8. The forced stayers: accept as interim with a `// TODO:` each and a 6e re-check, or an enabling step per stayer.

## Readiness round 1 (2026-12-22, explore-tier2 sonnet): not ready

(1) Movers checked only by the cyclic pin rule: Git-used files would move with a new `Git -> Engines.Core` edge (fixed by the MoveFile plan's
visibility rule); (2) the 9 workspace interfaces in `Common/WorkspaceManagement` (`ISolutionProvider`, `IWorkspaceReader`, `IWorkspaceManager`,
`IWorkspaceMutator`, `IWorkspaceWarmup`, `IWorkspaceLoadTracking`, `IWorkspaceHealthReporter`, `ISolutionCandidateSource`,
`IBackgroundReloadSource`) are Target-state keepers and must be excluded explicitly; (3) "repeat until nothing moves" is a no-op (unique
maximal subset): drop it; (4) `CommonFamilyNamespaceRatchetTests` and `LayeringRatchetTests` have no update env var (hand-kept or a new declared
env var); (5) 6c.12 "every other file to `Engines.Core`" contradicts the vertical-by-area intent (6c.5); `EolResolver` home (Risk 5) not in
6c.12; the "frees about 19 stayers" claim is unsourced (`DocumentLookupResult.DescribeWithFacts` keeps the NotFound closure pinned); (6) Step 4
is about 48 files (not D2): one INBOX line pointing at the baseline; Step 1 is 6 files; no `slice`/`refs`/`number` rows (48, 19, 60, 75);
Step 3 `addInternalsVisibleTo` mismatch with 6c.7; stale "Step 1 inventory"/playbook wording; Risks 5-8 settled but listed open.

## Probe record 2026-12-23 (plan_movefile_set_moves Step 5, live `MoveFile(movableSubsetOnly)` dry runs)

Server at HEAD 39765683b (Steps 1-4 of the MoveFile plan built), all calls `dryRun: true, movableSubsetOnly: true, addProjectReferences: true, namespaceHandling: "update"`, nothing written. One call per destination project of 6c.12; file lists built from the seven `Common` folders (121 files) minus `WorkspaceHealthReport.cs` and `IEolResolver.cs` = 119 files (the 6c.12 overrides to their projects, the rest to `Engines.Core/<Family>/`). Wall time includes tool round trip.

| Call | Destination project | Requested | Moved | Left behind | Left-behind blocker kinds | Wall time |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Engines.Core` (109 files) | 109 | 16 | 93 | `ReferencedFrom` 352 and `InternalAccess` 3 of the 355 rows listed (785 counted; rows are capped at 5 per file) | about 85 s |
| 2 | `Services.Basic` (8 files) | 8 | 6 | 2 (`AppliedEditSpan.cs`, `FileLineChange.cs`) | `ReferencedFrom` (Common `EditApplication` files `AppliedChangeSummary`, `ApplyOutcome`, `ValidateAndApplyHelper` stay in call 1's set) | about 27 s |
| 3 | `Services.Core` (1 file, `OperationDetailResult.cs`) | 1 | 1 | 0 | none | about 25 s |
| 4 | `Server.Advanced` (1 file, `CompilationWarmupOptions.cs`) | 1 | 0 (refused, empty subset) | 1 | `ReferencedFrom`: `Tests.Common/CompilationWarmupOptionsTests.cs` lines 54-64 (a test project that cannot see `Server.Advanced`) | about 4 s |

Call 1 moved: `AppliedChangeSummary`, `ApplyCancellationTokenToFileResult`, `BatchEditException`, `BatchEditFailure`, `ContextHelper`, `DocumentEditResult`, `EditOutcomeExtensions`, `ProjectEditResult`, `RejectedContentShape`, `NameSearchHint`, `ObservedContentExtensions`, `OperationBlobHelper`, `CandidateScoreAnalyzer`, `NonProjectFile`, `EolFileWriter`, `WorkspaceMutatorEolExtensions` (231 files rewritten, 1638 references). The left-behind rows carry the pins for the Step 3 stayer review; the three `InternalAccess` rows are internal types a moved file would make cross-assembly. The set is far from a one-call fixed point: a second pass is expected to move more once the first lands (6c.11), and the families interlock through `EditApplication`/`NotFound`/`OperationLedger` hubs. Findings for the replan: (1) `Tests.Common` tests of a type that moves to a higher project pin it (call 4), so those test files move first or with the set; (2) the `Engines.Core` call and the `Services.Basic` call pin each other's files (call 2 rows), so order them dependents first.
