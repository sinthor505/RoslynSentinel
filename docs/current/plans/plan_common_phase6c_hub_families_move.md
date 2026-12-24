# Plan: Phase 6c - move the movable part of the seven Common hub families

**Status:** IN PROGRESS 2026-12-24. Steps 1-7 done, plan not closed (steps 1-4: d25d01dc4, 9620bd23a, 78056b922, b04bd6aa3; step 5: 506f647829, fix 1a43002184; step 6: 7ae217b394). 59 hub files moved out of `Common`; the 64 that stay are listed with what holds each.
**Part of:** [plan_roadmap_layering_and_project_splits.md](plan_roadmap_layering_and_project_splits.md), Phase 6, slice 6c.

## Problem

`RoslynSentinel.Common` still holds seven hub families that are engine-level functionality, not the small shared core the roadmap's
"Target state" allows in `Common`: EditApplication, NotFound, OperationLedger, WorkspaceManagement, Snippets, Lookup and LineEndings,
121 `.cs` files (2026-12-23). Phase 6b ([plan](closed/plan_common_phase6b_operation_context_split.md)) is done. A rehearsal of this move
(Decision log, 2026-12-23) shows that 59 files can move today and 52 are held in `Common` by contracts `Common` keeps.

## Original intent

(Owner-confirmed intake, 2026-12-22.)

- **Goal (owner changed 2026-12-23, 6c.13/6c.14):** move out of `Common` the part of the seven hub families that is not held there by a
  contract `Common` keeps (workspace interfaces, shared error types, call context). Files go to `Engines.Core/<Family>/`, single-user files to
  their own project where possible. What stays is noted with what holds it. The line-ending policy moves with them.
- **Hard requirements (must hold):** moves only - no wire text, output shape or operation-blob JSON change; every slice compiles and its
  tests stay green; moves go through the tools (`MoveFile`/`MoveType` or a playbook), not hand edits.
- **Aims:** the `FlavorReferenceRatchetTests` and the root-namespace baseline hold. (The aim "only what Target state lists stays in `Common`" is
  met only partly since 6c.13. The aim "the parked `BuildModel` move can be unparked" was dropped by the owner 2026-12-22, 6c.4.)
- **Non-goals:** the delivery move (6d), hint rendering (6e), the SubAgent split (6f), taking `PersistentWorkspaceManager` apart (PWM P7),
  splitting the engines into area projects (later roadmap), renames.
- **Parent target state:** roadmap "Target state": `Common` holds configuration, paths, small shared helpers and DTOs, shared error types,
  the result contract and workspace interfaces, and never holds significant functionality; code is organized vertically by area.

## Decision

- **2026-12-22, 6c.3:** WorkspaceManagement goes to `Engines.Core`, not `Engines.Core.Workspace` (other engine projects cannot see the latter).
- **2026-12-22, 6c.5 (toward target state):** a hub file with one consuming area goes to that area's project, not to `Engines.Core` with its
  family.
- **2026-12-22, 6c.9 (implementer default):** `PersistentWorkspaceManagerApiSnapshotTests` and the path-keyed ratchet pins are re-keyed in the
  step that moves the type.
- **2026-12-22, 6c.10 (owner):** [plan_movefile_set_moves.md](closed/plan_movefile_set_moves.md) runs first (done, a5395bb4a): per-file folder
  namespaces and `movableSubsetOnly`.
- **2026-12-23, probes (server 67c363da, dry runs of 111 files):** 26 movable on the tree as is, 34 after two project references, 35 plus the
  files behind `NearMissCorrection.cs` after cheap pin cuts. `namespaceHandling: update` refuses `NearMissCorrection.cs` ("edits that overlap",
  a `MoveFile` defect).
- **2026-12-23, 6c.13 (owner):** make the cheap pin cuts, work around or fix the `NearMissCorrection` refusal, move what then moves and leave
  the rest in `Common`, each with a note naming what holds it. Cutting the `IWorkspaceManager` and `DocumentLookupResult` pins is not in this
  plan (contract redesign). The `DocumentLookupResult` file split is dropped: it frees nothing alone.
- **2026-12-23, 6c.14 (owner):** moved files go to `Engines.Core/<Family>/`, single-user files to their own project where the tool accepts it,
  else `Engines.Core`. The growth of `Engines.Core` is accepted and recorded in the roadmap; no new area projects.
- **2026-12-23, rehearsal (measured; worktree at e46224c84, server fa10897b, all moves applied, nothing committed):** 121 hub files, 10
  excluded (`IEolResolver.cs` and 9 workspace interfaces), 59 moved (6 to `Services.Basic`, 1 to `Services.Core`, 52 to `Engines.Core`,
  `LineBlockAligner` among them by a plain `MoveFile`), 52 stay; a second subset pass moves nothing. Build 0 errors, 2 warnings before and
  after. 7 tests failed only on stale path or full-name pins and pass after the Step 5 re-keys. Report:
  `<scratch root>\plan_design_phase6c\rehearsal.md`.
- **2026-12-23, 6c.15 (implementer default):** the "note naming what holds it" (6c.13) is the reason column of the ratchet baseline
  `docs/known-common-hub-stayers.txt` (`<file> | <holder>`), not 52 source comments: one place, and the ratchet fails on a line without a
  reason or on a stale line.
- **2026-12-23, 6c.16 (implementer default):** the moves run through the playbook script in "Move script", which builds the file list from the
  folders; no model types 111 pairs.
- **2026-12-23, 6c.17 (implementer default):** `CompilationWarmupOptions` goes to `Engines.Core`, not `Server.Advanced` (a test in
  `Tests.Common` pins it and cannot see the server); `FileLineChange` and `AppliedEditSpan` go to `Engines.Core` with their users.
- **2026-12-23, 6c.18 (owner):** no area projects (`Engines.Editing`, `Engines.LineEndings`, `Engines.OperationLedger`): all of it is core
  functionality. 6c.14 stands.
- **2026-12-23, 6c.19 (owner):** move all 52 to `Engines.Core` as planned, the 22 pure data files (10 result types) among them, although Target
  state would let DTOs stay in `Common`.
- **2026-12-23, Readiness (plan-design):** independent review clean at 99425741e.
- **2026-12-24, re-ground before the run (b63786f16):** the drift and status extraction replaced `IWorkspaceHealthReporter` with
  `IWorkspaceDrift` and `IWorkspaceStatusReporter`; both join the excluded workspace interfaces. 123 hub files, 11 excluded.
- **2026-12-24, step 5 fix (1a43002184):** `DriftHint.cs` moved from `Services.Basic` to `Engines.Core`: `SharedFactSurfaceCheck` counts only
  `Common` and `Engines.Core` facts as shared, and two areas emit it. Final split: 53 to `Engines.Core`, 5 to `Services.Basic`, 1 to
  `Services.Core`.
- **2026-12-24, step 5 baseline:** 13 pre-existing methods that are newly in the engine layer were added to
  `docs/known-engine-return-shapes.txt` (232 to 245).
- **2026-12-24, step 6:** `WorkspaceViewAttribute` also stays (held by the workspace interfaces), so 53 hub-table and attribute files plus
  the 11 excluded interfaces = 64 stay.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Common/Snippets/NearMissCorrection.cs` | exists |
| path | `RoslynSentinel.Common/Snippets/LineBlockAligner.cs` | exists |
| path | `RoslynSentinel.Common/Lifecycle/RuntimeStateRetention.cs` | exists |
| path | `RoslynSentinel.Common/OperationLedger/OperationBlobWriter.cs` | exists |
| path | `RoslynSentinel.Common/Llm/LmStudioClient.cs` | exists |
| path | `RoslynSentinel.Engines.Core.Workspace/RoslynSentinel.Engines.Core.Workspace.csproj` | exists |
| path | `RoslynSentinel.Engines.RoslynFeatures/RoslynSentinel.Engines.RoslynFeatures.csproj` | exists |
| path | `RoslynSentinel.Engines.Core/RoslynSentinel.Engines.Core.csproj` | exists |
| path | `docs/generated/architecture_projects.md` | exists |
| path | `scripts/Generate-ArchitectureMap.ps1` | exists |
| path | `scripts/roslynsentinel-playbook.ps1` | exists |
| path | `RoslynSentinel.Tests.Ratchets/SetBaseline.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/ProjectDirectionRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/CommonHubStayerRatchetTests.cs` | absent (new) |
| path | `docs/known-common-hub-stayers.txt` | absent (new); not git-ignored |
| path | `docs/known-services-namespace-users.txt` | exists |
| path | `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs` | exists |
| path | `docs/current/references/reference_common_family_map.md` | exists |
| snippet | `RoslynSentinel.Common/CallContext/OperationContext.cs`: `cref="EditEffectEvidence"` | 2 matches |
| snippet | `RoslynSentinel.Common/CallGuards/BatchResultSummary.cs`: `cref="OperationSummary.DeriveOutcome"` | 1 match |
| snippet | `RoslynSentinel.Common/OperationLedger/OperationBlobWriter.cs`: `<see cref="ApplyOutcome"/>` | 1 match |
| snippet | `RoslynSentinel.Common/OperationLedger/OperationBlobWriter.cs`: `<see cref="ValidateAndApplyHelper"/>` | 1 match |
| snippet | `RoslynSentinel.Common/OperationLedger/OperationBlobWriter.cs`: `public const string UndoneMarkerExtension = ".undone";` | 1 match |
| snippet | `RoslynSentinel.Common/Lifecycle/RuntimeStateRetention.cs`: `OperationBlobWriter.UndoneMarkerExtension` | 3 matches |
| snippet | `RoslynSentinel.Common/Llm/LmStudioClient.cs`: `throw EditApplication.WriteRefusal.ToException(ModelNotSetError());` | 1 match |
| snippet | `RoslynSentinel.Common/Snippets/NearMissCorrection.cs`: `using RoslynSentinel.Common.EditApplication;` | 1 match |
| snippet | `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`: `Common.LineEndings.EolMode` | 1 match |
| snippet | `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`: `Common.EditApplication.ApplyOutcome.Error` | 1 match |
| snippet | `RoslynSentinel.Tests.Ratchets/BareFileWriteRatchetTests.cs`: `RoslynSentinel.Common/OperationLedger/` | 3 matches |
| snippet | `RoslynSentinel.Tests.Ratchets/NewlineLiteralRatchetTests.cs`: `Common/EditApplication/ContextHelper.cs` | 1 match |
| snippet | `RoslynSentinel.Tests.Ratchets/NewlineLiteralRatchetTests.cs`: `Common/LineEndings/EolUtilities.cs` | 1 match |
| number | `(Get-ChildItem RoslynSentinel.Common/EditApplication,RoslynSentinel.Common/NotFound,RoslynSentinel.Common/OperationLedger,RoslynSentinel.Common/WorkspaceManagement,RoslynSentinel.Common/Snippets,RoslynSentinel.Common/Lookup,RoslynSentinel.Common/LineEndings -Filter *.cs).Count` | 123 |
| tool | `MoveFile.movableSubsetOnly` | parameter exists |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| slice | Step 1: 3 files, 4 edits | within D1 |
| slice | Step 2: 3 files, 4 edits | within D1 |
| slice | Step 3: 3 files, 8 edits | within D1 |
| probe | `MoveFile` subset moves through the playbook library | Decision 2026-12-23, rehearsal; "Probe record" |

## Execution rules

Run mode: Batched (default).

| Step | Files | Edits / operations | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 3 csproj + 1 generated doc | 4 edits, 1 script run | 3 | implementer (D1) |
| 2 | 3 | 4 edits | 1 | implementer (D1) |
| 3 | 3 | 8 edits | 1 | implementer (D1) |
| 4 | 7 moved, 31 + 3 rewritten | 1 script run | several | implementer-senior |
| 5 | 52 moved, about 500 rewritten, 6 pin files | 1 script run, about 10 edits | most | implementer-senior |
| 6 | 2 new | 1 test class, 1 baseline | 1 | test-writer |
| 7 | docs | edits | - | dispatcher |

- **Pairs:** Steps 1, 2 and 3 have disjoint files; run at most two implementer lanes at once. Those lanes do not build: the dispatcher builds once
  after all three (this covers their "Done when" build). Steps 4, 5, 6, 7 are serial.
- **Clean tree for the moves (Steps 4 and 5):** before each, `Git(operation: "status")` shows no uncommitted `.cs` or `.csproj` file, and
  every busy peer session in this working tree has been sent `HOLD` for `.cs` edits (`peer-coordination` skill) until Step 5 is committed.
- **The session server after a script run:** `LoadSolution(forceReload: true)`, then `Build`.
- **Commit after a move:** read `Git(operation: "status", maxEntries: 5000)`, confirm every entry belongs to the move and its re-keys, then
  commit with scope `listed` and the changed project folders and doc files as `paths`.
- **Do not set `addInternalsVisibleTo`:** it does not add the two needed grants (rehearsal); Step 1 adds them.
- **Warnings:** the two existing build warnings stay; a new warning is fixed in the step that causes it.
- **Overlap:** [plan_service_tests_into_service_projects.md](plan_service_tests_into_service_projects.md) (session "Roadmap layering plan Phase
  5.2b service tests", approved 2026-12-23) runs after this plan. It moves no `Common` source; it shares test files, the roadmap and TODO.md.

## Move script

Write this to `<scratch root>\phase6c\move.ps1` and run it from the repo root: `-Set Overrides` or `-Set EnginesCore`; without `-Apply` it
only dry-runs. It runs on a private server (newest committed build, `run-playbook` skill).

```powershell
param([Parameter(Mandatory)][ValidateSet('Overrides', 'EnginesCore')][string]$Set, [switch]$Apply)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
. .\scripts\roslynsentinel-playbook.ps1
$repo = (Get-Location).Path
$runDir = Join-Path (Get-RoslynSentinelScratchRoot -RepoRoot $repo) "playbook\phase6c-$Set-$(Get-Date -Format yyyyMMdd-HHmmss)"
New-Item -ItemType Directory -Force -Path $runDir | Out-Null

$families = 'EditApplication', 'NotFound', 'OperationLedger', 'WorkspaceManagement', 'Snippets', 'Lookup', 'LineEndings'
$interfaces = 'ISolutionProvider', 'IWorkspaceReader', 'IWorkspaceManager', 'IWorkspaceMutator', 'IWorkspaceWarmup',
    'IWorkspaceLoadTracking', 'IWorkspaceDrift', 'IWorkspaceStatusReporter', 'ISolutionCandidateSource', 'IBackgroundReloadSource', 'IEolResolver'
$overrides = [ordered]@{
    'RoslynSentinel.Services.Basic' = 'WorkspaceManagement/DriftHint', 'WorkspaceManagement/DriftMessages', 'Snippets/BatchFailureMessage',
        'Snippets/BatchSnippetMiss', 'Snippets/ReplaceSnippetResult', 'EditApplication/UndoLastOnlyGuard'
    'RoslynSentinel.Services.Core'  = , 'OperationLedger/OperationDetailResult'
}

function New-Move([string]$Project, [string]$Relative) {
    @{ sourcePath = "RoslynSentinel.Common/$Relative.cs"; destinationPath = "$Project/$Relative.cs" }
}

$calls = [ordered]@{}
if ($Set -eq 'Overrides') {
    foreach ($project in $overrides.Keys) { $calls[$project] = @($overrides[$project] | ForEach-Object { New-Move $project $_ }) }
}
else {
    $skip = @($overrides.Values | ForEach-Object { $_ })
    $files = foreach ($family in $families) {
        Get-ChildItem "RoslynSentinel.Common\$family" -Filter *.cs |
            Where-Object { $_.BaseName -notin $interfaces -and "$family/$($_.BaseName)" -notin $skip } |
            ForEach-Object { "$family/$($_.BaseName)" }
    }
    $calls['RoslynSentinel.Engines.Core'] = @($files | ForEach-Object { New-Move 'RoslynSentinel.Engines.Core' $_ })
}

$solution = Join-Path $repo 'RoslynSentinel.slnx'
$server = $null
function Invoke-Move([string]$Id, $Moves, [bool]$Subset) {
    $moveArgs = @{ reason = "Phase 6c $Id"; namespaceHandling = 'update'; movableSubsetOnly = $Subset; addProjectReferences = $true; moves = @($Moves); dryRun = $true }
    foreach ($dry in @($true, $false)) {
        if (-not $dry -and -not $Apply) { break }
        $moveArgs['dryRun'] = $dry
        $result = Invoke-PlaybookTool $server $Id 'MoveFile' $moveArgs
        $phase = if ($dry) { 'dryRun' } else { 'apply' }
        Set-Content -LiteralPath (Join-Path $runDir "$Id.$phase.json") -Value $result.Raw
        "$Id [$phase] requested $($moveArgs.moves.Count): " + ($result.Raw | ConvertFrom-Json).successData.description
    }
}
try {
    $server = Start-PlaybookServer '' $solution $runDir
    $null = Invoke-PlaybookTool $server 'load' 'LoadSolution' @{ reason = 'load for Phase 6c moves'; solutionPath = $solution; timeoutSeconds = 600 }
    foreach ($project in $calls.Keys) { Invoke-Move ($project -replace 'RoslynSentinel\.', '') $calls[$project] $true }
    if ($Set -eq 'EnginesCore' -and $Apply) {
        Invoke-Move 'LineBlockAligner' (New-Move 'RoslynSentinel.Engines.Core' 'Snippets/LineBlockAligner') $false
    }
}
finally { Stop-PlaybookServer $server }
"run dir: $runDir"
```

## Steps

### Step 1 - Project references and grants
- Files: `RoslynSentinel.Engines.Core.Workspace.csproj`, `RoslynSentinel.Engines.RoslynFeatures.csproj`, `RoslynSentinel.Engines.Core.csproj`
  (each in its project folder), `docs/generated/architecture_projects.md`.
- Depends on: none.
- Effect: text-neutral.
- Change: (1) add `<ProjectReference Include="..\RoslynSentinel.Engines.Core\RoslynSentinel.Engines.Core.csproj" />` beside the `Common`
  reference in the first two projects. (2) In `Engines.Core.csproj` add `<InternalsVisibleTo Include="RoslynSentinel.Services.Basic" />` and
  `<InternalsVisibleTo Include="RoslynSentinel.Tests.Common" />` beside the existing two. (3) Run `scripts/Generate-ArchitectureMap.ps1`.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Server` filter `FullyQualifiedName~ArchitectureDocFreshness`.
- Defaults: no other csproj change.
- Effort: S

### Step 2 - Cref and using pin cuts
- Files: `RoslynSentinel.Common/CallContext/OperationContext.cs`, `RoslynSentinel.Common/CallGuards/BatchResultSummary.cs`,
  `RoslynSentinel.Common/Snippets/NearMissCorrection.cs`.
- Depends on: none.
- Effect: text-neutral.
- Change: (1) the two `<see cref="EditEffectEvidence"/>` in `OperationContext.cs` become `<c>EditEffectEvidence</c>`. (2)
  `<see cref="OperationSummary.DeriveOutcome"/>` in `BatchResultSummary.cs` becomes `<c>OperationSummary.DeriveOutcome</c>`. (3) In
  `NearMissCorrection.cs` add `using RoslynSentinel.Common;` on the line above `using RoslynSentinel.Common.EditApplication;` (without it the
  move is refused with "edits that overlap").
- Done when: `Build` 0 errors.
- Defaults: other crefs stay.
- Effort: S

### Step 3 - Break the two code pins
- Files: `RoslynSentinel.Common/Lifecycle/RuntimeStateRetention.cs`, `RoslynSentinel.Common/OperationLedger/OperationBlobWriter.cs`,
  `RoslynSentinel.Common/Llm/LmStudioClient.cs`.
- Depends on: none.
- Effect: text-neutral.
- Change: (1) `RuntimeStateRetention`: add `public const string UndoneMarkerExtension = ".undone";` with a summary doc comment, use it for the three
  uses of `OperationBlobWriter.UndoneMarkerExtension`, remove `using RoslynSentinel.Common.OperationLedger;`. (2)
  `OperationBlobWriter`: the constant becomes
  `public const string UndoneMarkerExtension = RoslynSentinel.Common.Lifecycle.RuntimeStateRetention.UndoneMarkerExtension;`, and
  `<see cref="ApplyOutcome"/>` and `<see cref="ValidateAndApplyHelper"/>` become `<c>...</c>`. (3) `LmStudioClient`: replace
  `throw EditApplication.WriteRefusal.ToException(ModelNotSetError());` with
  `var error = ModelNotSetError();` and `throw new ErrorVocabulary.EditRefusedException(error.ErrorCode, error.Message);` (same exception
  type, code and message: `ModelNotSetError` sets nothing else).
- Done when: `Build` 0 errors.
- Defaults: none.
- Effort: S

### Step 4 - Move the single-user files
- Files: the 7 files of `$overrides` in "Move script"; callers by the tool.
- Depends on: Steps 1-3 committed.
- Effect: text-neutral.
- Change: write the script, run `-Set Overrides`, check both dry runs say 6 and 1 files, then `-Set Overrides -Apply`. Commit per "Execution
  rules".
- Done when: `Build` 0 errors; the hub-folder count (Anchors `number` command) returns 116, plus one for each file dropped under "Defaults".
- Defaults: a destination the gate refuses is dropped from `$overrides`, so the file goes to `Engines.Core` in Step 5; say so in the report.
- Effort: S

### Step 5 - Move the rest to Engines.Core and re-key the pins
- Files: the hub files the subset call accepts; callers by the tool; `BareFileWriteRatchetTests.cs`, `NewlineLiteralRatchetTests.cs`,
  `AppliedChangeSummaryConstructionRatchetTests.cs`, `docs/known-services-namespace-users.txt`,
  `PersistentWorkspaceManagerApiSnapshotTests.cs`, `OperationResultCodeSweepTests.cs`.
- Depends on: Step 4 committed.
- Effect: text-neutral.
- Change: (1) `move.ps1 -Set EnginesCore` (dry run; expect about 51 movable of 105), then `-Apply` (subset call, then the plain `MoveFile` of
  `LineBlockAligner`). (2) Change each of these pins from `Common` to `Engines.Core`, with `ReplaceSnippet` for `.cs`:
  `BareFileWriteRatchetTests` the three `RoslynSentinel.Common/OperationLedger/` entries; `NewlineLiteralRatchetTests` the `ContextHelper` entry
  and the exempt `Common/LineEndings/EolUtilities.cs` entry; `AppliedChangeSummaryConstructionRatchetTests` `FactoryFile` and the comment that
  names it; `docs/known-services-namespace-users.txt` the `AppliedChangeSummary.cs` line (hand edit);
  `PersistentWorkspaceManagerApiSnapshotTests` `Common.LineEndings.EolMode`; `OperationResultCodeSweepTests`
  `Common.EditApplication.ApplyOutcome.Error`. (3) One commit for move and re-keys.
- Done when: `Build` 0 errors; the hub-folder count returns about 64 (11 plus the number of files left behind, see "Defaults"); dispatcher: `RunTest` `Tests.Ratchets`, then `suite: "fast"` for `Tests`,
  `Tests.Server`, `Tests.Common`, `Tests.Engines.Core`, `Tests.Services.Basic`, `Tests.Harness`, one at a time (the other rewritten test
  projects only changed `using`s, which the build checks; the nightly runs them).
- Defaults: a moved or left-behind count different from 52 and 52 is accepted when the build and tests are green; report the difference and use
  the real list in Step 6. A test failing on a stale path or full name of a moved file is re-keyed the same way. A new refusal, compile failure or
  other test failure that no step above covers is a RESCOPE.
- Effort: M

### Step 6 - Stayer ratchet with the holder notes
- Files: new `RoslynSentinel.Tests.Ratchets/CommonHubStayerRatchetTests.cs`, new `docs/known-common-hub-stayers.txt`.
- Depends on: Step 5.
- Effect: text-neutral.
- Change: a test `HubFolderFiles_AreExactlyTheBaseline` that measures the repo-relative paths (`/` separators) of the `.cs` files under the
  seven `RoslynSentinel.Common` hub folders and calls `SetBaseline.Verify` with `docs/known-common-hub-stayers.txt` (usage and attributes as in
  `ProjectDirectionRatchetTests`). Baseline: a `#` header saying what the file is, then one `<path> | <holder>` line per file, sorted: the
  11 excluded files (`$interfaces` in "Move script") with reason `workspace interface (Target state)`, every other file with its holder from
  "Stayer holders".
- Done when: dispatcher: `RunTest` `Tests.Ratchets` filter `FullyQualifiedName~CommonHubStayerRatchet`.
- Defaults: a left-behind file that is not in the table gets the holder named by a dry run of `MoveFile(movableSubsetOnly: true)` on that file
  alone.
- Effort: S

### Step 7 - Docs
- Files: `docs/current/references/reference_common_family_map.md`, `reference_architecture_map.md`, `reference_code_file_write_paths.md`,
  `reference_file_watcher_and_drift_detection.md`, `reference_exception_wire_routes.md` (same folder), `plans/plan_roadmap_layering_and_project_splits.md`, `docs/current/TODO.md`.
- Depends on: Step 5.
- Effect: text-neutral.
- Change: (1) the five references name the new homes of moved files; the family map says the stayers are listed in
  `docs/known-common-hub-stayers.txt`. (2) Roadmap: the 6c row of the Phase 6 slice table links this plan and records 59 moved, 52 held, and
  that `Engines.Core` grew by 52 files (6c.14); `## Progress` updated. (3) TODO.md: the 6e line gains "re-check the hub stayers
  (`docs/known-common-hub-stayers.txt`)".
- Done when: every path the five references give for a moved file exists.
- Defaults: `reference_removed_code.md` and closed docs stay as written.
- Effort: S

## Stayer holders

Measured in the rehearsal. `MoveFile` lists at most 5 blockers per file, so each row names one verified holder. Folder prefix
`RoslynSentinel.Common/`.

| File | Holder |
| --- | --- |
| Lookup/AmbiguousCandidate | SentinelException |
| Lookup/DocumentLookup | IWorkspaceReader |
| Lookup/ISymbolResolver | IWorkspaceManager |
| NotFound/MissingTargetKinds | ErrorPolicyClassifier |
| NotFound/SolutionNotLoadedHint | SentinelException |
| NotFound/SolutionNotLoadedMessage | SentinelException, IBackgroundReloadSource |
| OperationLedger/EditEffect | OperationContext |
| OperationLedger/EditEffectIndex | OperationContext |
| OperationLedger/IEditAttributionState | IWorkspaceManager |
| OperationLedger/IObservedContentLedger | IWorkspaceManager |
| OperationLedger/IScopedOperationLedger | IWorkspaceManager |
| OperationLedger/OperationOutcome | FailureDetail, ItemFailure |
| Snippets/SnippetFailureDetail | SentinelException |
| WorkspaceManagement/CompilationWarmupModels | IWorkspaceWarmup |
| WorkspaceManagement/EdgeGateLease | IBackgroundReloadSource, IWorkspaceLoadTracking |
| WorkspaceManagement/HealthReport | IWorkspaceStatusReporter |
| WorkspaceManagement/SolutionLoadState | ISolutionProvider |
| WorkspaceManagement/WorkspaceReloadFailure | ToolErrorDetail, IWorkspaceLoadTracking |
| EditApplication/ApplyChangesResult | WriteRefusal |
| EditApplication/FileMoveMemory | DocumentLookup |
| EditApplication/WriteRefusal | WriteRefusalText, EditAttributionWording |
| EditApplication/WriteRefusalText | WriteRefusal |
| Lookup/MissingParameterListResolver | SymbolWireResolver |
| Lookup/ProjectLookup | MissingParameterListResolver |
| Lookup/SymbolHandle | SymbolResolution, SymbolWireResolver |
| Lookup/SymbolResolution | ISymbolResolver |
| Lookup/SymbolWireResolver | ISymbolResolver |
| Lookup/TestProjectCheck | SymbolWireResolver |
| NotFound/DeclarationNotFoundHint | SymbolNotFoundDetail |
| NotFound/FileNotFoundHint | DocumentLookup |
| NotFound/FileNotFoundMessage | DocumentLookup |
| NotFound/NotFoundEvidence | SpeculativeAdvice |
| NotFound/NotFoundInventoryOptions | NotFoundMemberInventory |
| NotFound/NotFoundMemberInventory | SymbolNotFoundDetail |
| NotFound/NotFoundText | SymbolWireResolver, SymbolNotFoundDetail |
| NotFound/ProjectNotFoundDetail | DocumentLookup, ProjectLookup |
| NotFound/RetryTargetHint | SymbolNotFoundDetail |
| NotFound/SpeculativeAdvice | FileNotFoundMessage |
| NotFound/SymbolListHint | SymbolNotFoundDetail |
| NotFound/SymbolNotFoundDetail | SymbolWireResolver |
| NotFound/TargetNotFoundHint | SymbolWireResolver |
| OperationLedger/EditAttributionFindings | NotFoundEvidence |
| OperationLedger/EditAttributionLedger | WriteRefusal |
| OperationLedger/EditAttributionWording | EditAttributionFindings, WriteRefusal |
| OperationLedger/EditEffectEvidence | SpeculativeAdvice |
| OperationLedger/EditEffectNames | FileNotFoundMessage |
| OperationLedger/LedgerEntryBase | IScopedOperationLedger |
| OperationLedger/OperationItemRecord | ApplyChangesResult |
| Snippets/NameCandidates | DocumentLookup |
| Snippets/SnippetClosestWindow | SnippetFailureDetail |
| Snippets/SnippetFilterStep | SnippetFailureDetail |
| WorkspaceManagement/WorkspaceReloadHint | WorkspaceReloadFailure |

## Test table

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `CommonHubStayerRatchetTests.HubFolderFiles_AreExactlyTheBaseline` (new, Step 6) | ratchet | what stays in the hub folders is listed with its holder and only shrinks | file scan | measured set equals baseline keys; every line has a reason | green |
| `CommonFamilyNamespaceRatchetTests` (existing) | ratchet | folder equals namespace in `Common` and `Engines.Core` | source scan | namespaces | green |
| `FlavorReferenceRatchetTests`, `LayeringRatchetTests` (existing; one baseline line re-keyed) | ratchet | references stay one-way | csproj and source scan | baselines | green |
| `PersistentWorkspaceManagerApiSnapshotTests` (existing, re-keyed) | engine | public surface unchanged except one type's full name | reflection | snapshot | green |
| `OperationResultCodeSweepTests` (existing, re-keyed) | server | no new serialized error member | reflection | type list | green |
| `ArchitectureDocFreshnessTests` (existing) | server | generated map matches the references | file compare | equality | green |
| fast suites named in Step 5 (existing) | all | behaviour unchanged | existing | existing | green |

No measurement: moves only.

## Out of scope

See "Original intent", non-goals. Also: cutting the `IWorkspaceManager` and `DocumentLookupResult` pins (6c.13), `Common/BuildModel`
(TODO.md), fixing the two `MoveFile` defects the rehearsal found (INBOX.md).

## Probe record

- 2026-12-23, rehearsal (Decision log): the whole route applied on a throwaway worktree; calls, refusals and re-keys in
  `<scratch root>\plan_design_phase6c\rehearsal.md`.
- 2026-12-23: the "Move script" text, `-Set Overrides` without `-Apply`, on the main tree at d8df7ada3: `Services.Basic` 6 of 6 (31 files
  rewritten, 125 references), `Services.Core` 1 of 1 (3 files, 7 references); nothing written.
- `-Set EnginesCore` cannot dry-run on the main tree before Steps 1-3; its calls were rehearsed through another script.
- The rehearsal ran `Tests.Ratchets`, the API snapshot and a `Tests.Server` filter only; the other suites Step 5 names have not run on moved code.

## Risks and open decisions

None open. Risk accepted: a commit on `master` before the run can change which files are movable; Step 5 takes the tool's list and Step 6
records the real holders.
