# Plan: move PersistentWorkspaceManager out of Common into RoslynSentinel.Engines.Workspace

**Status:** IMPLEMENTED 2026-12-13. 18075334, 2d6785e1, 2502d89c, 968fb0b0, d068d234, 1ba602b1.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 6 (the
workspace manager, pulled ahead of the rest of that phase by D1).

## Problem

`PersistentWorkspaceManager` sits in `Common`, at the bottom of the layering, and gives `Common` its MSBuild package
dependency. Source:
[proposal_move_persistent_workspace_manager_into_own_project.md](../../proposals/closed/proposal_move_persistent_workspace_manager_into_own_project.md).

- Goal: the class, whole, plus the files only it uses and the MSBuild packages, live in a new project.
- It worked: `Common` references none of the MSBuild packages; `Build` has 0 errors; the affected test projects have
  0 failures and the same test counts; a restarted server loads a solution and writes.

The proposal's rebuild-time motivation is overstated: no reference-assembly override exists, so body-only edits should
not recompile dependents (SDK default, not tested), and for signature edits the move spares only 8 of 37 dependent
projects. The owner chose the move as a layering cleanup (D1).

## Decision

- **D1 (2026-12-13, Q1):** move the class now, as a layering cleanup; this reverses the roadmap's "the workspace
  manager goes last".
- **D2 (2026-12-13, Q2):** project and namespace `RoslynSentinel.Engines.Workspace`, so `Engines.*` filters in the
  ratchets and the stale-server lists pick it up.
- **D3 (2026-12-13, Q3):** move the class with its tool-surface coupling (`ToolCallHint`, `ActiveToolSurface`) as it
  is. The cleanup stays with the engines-report-facts work.
- **D4 (2026-12-13, Q4):** move every file only the manager uses (18 files, about 1,450 lines). Files with other users
  stay. Interfaces stay in `Common`.
- **D5 (2026-12-13, Q5):** implement after the hub family namespace sweep and the Phase 4.3 build/test move are done.
  The sweep plan is not changed; the class is renamed twice.
- **Readiness (plan-design): independent review clean at 037315c1** (2026-12-13; round 1 found one blocker and minor
  items, all fixed and confirmed in round 2; the two items round 2 raised are fixed).

## Probe record (2026-12-13, throwaway worktree at 8aff27ad, since removed)

- `MoveFile(namespaceHandling: keep|update, addProjectReferences, addInternalsVisibleTo)` refuses with a project-cycle
  error while any `<see cref>` in a file left in `Common` names a moved type (two refusals, each naming one type).
- With the crefs made plain text and grants to the four test projects, the dry run still failed with 11 CS0012 errors
  in projects that reach the class only transitively. After adding one `ProjectReference` from `Engines.Basic` and
  reloading, the real call applied: 19 files moved, 92 files rewritten, 199 references updated, and it added
  `InternalsVisibleTo` for the new project to `Common.csproj`. `ChangeNamespace` is not needed.
- Then, with the four MSBuild `PackageReference`s removed from `Common.csproj`: full build 0 errors, 41 projects.
- `Server.Advanced` output holds the same 22 `Microsoft.Build*`, `StringTools` and `BuildHost` files as main.
- Filtered run of ratchet, manager, staleness, fact-renderer and code-sweep tests: 246 tests, 237 passed, 7 failed,
  2 skipped. All 7 failures are the re-keys in Step 4, the argument in Step 2 and the generated doc.
  `ServerBinaryStalenessTests` passed unchanged.

## Execution rules

Run mode: Batched, because three steps need `implementer-senior`. One orchestrator batch covers Steps 1 to 5: one
`implementer-senior` does Steps 2 to 4, stops and reports after each of them, and only builds; the orchestrator runs
tests and the doc generator and makes each step's commit. Step 6 is the main session's (it restarts its own server).

Overlap: start only when
[plan_common_hub_family_namespace_sweep.md](plan_common_hub_family_namespace_sweep.md) (done at 137b3de7) and
`plan_isolate_build_test_area_into_own_project.md` are finished and no other session is editing `.cs`, `.csproj` or
`.slnx` files. Re-check the paths below against that commit (Step 1).

| Step | Files by hand | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 (this plan) | - | 0 | 0 | - | orchestrator |
| 2 | 6 | 8 | 0 | 1 | over depth (3 files) | `implementer-senior` |
| 3 | 3 (new csproj, slnx, csproj) | 3 | 0 | 2 | - | `implementer-senior` |
| 4 | 9 plus 1 `MoveFile` | about 13 | 199 references by the tool | about 12 | within sweep tier 3; needs judgement | `implementer-senior` |
| 5 | about 7 docs | - | 0 | 0 | - | orchestrator |
| 6 | 1 (this plan) | - | 0 | 0 | - | main session |

Build gate before every commit: `Build` 0 errors. Commits carry `Plan: plan_move_persistent_workspace_manager_into_own_project`
and the `Co-Authored-By` trailer. Comments, docs and messages are ASCII.

## The move set

Paths as they should be after the sweep (its Step 8 puts the manager and the `Workspace/` files in
`RoslynSentinel.Common/WorkspaceManagement/`). All under `RoslynSentinel.Common/`; each lands flat in
`RoslynSentinel.Engines.Workspace/`.

- `WorkspaceManagement/`: `PersistentWorkspaceManager.cs`, `ReloadTriggerClassifier.cs`, `SolutionFolderItemReader.cs`,
  `WatcherPathFilters.cs`, `WorkspaceFileContent.cs`, `WorkspaceStatusBuilder.cs`
- `CallGuards/`: `MutationCircuitBreaker.cs`, `OrientationCircuitBreaker.cs`, `OrientationBreakerOptions.cs`,
  `ToolCallRateLimiter.cs`, `UnrecoverableCircuitBreaker.cs`
- `LineEndings/`: `EolPrePass.cs`, `EolPrePassResult.cs`, `FoldComparison.cs`
- `Locking/CrossProcessWriteLock.cs`, `Paths/SolutionPathResolver.cs`, `Lookup/SymbolResolver.cs`
- `OperationLedger/`: `ObservedHashLedger.cs`, `EditEffectSeeder.cs`

## Steps

### Step 1 - Start gate, inventory and baseline
- Files: this plan only (the records).
- Depends on: none
- Effect: text-neutral.
- Change: (a) both overlap plans have Status IMPLEMENTED or CLOSED; `Git(status)` shows no other session's `.cs`,
  `.csproj` or `.slnx` changes. (b) Locate each of the 19 move-set files with `Search`; list any that moved and use the
  new path. (c) For each moved type, `Search(mode: text)` over `RoslynSentinel.Common/**/*.cs` for its name: every hit
  outside the move set must be a comment or a `<see cref>`. (d) Record the `Build` warning count, and run
  `scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref <start commit> -Suite fast -Projects`
  `RoslynSentinel.Tests,RoslynSentinel.Tests.Engines.Basic,RoslynSentinel.Tests.Engines.Advanced,`
  `RoslynSentinel.Tests.Engines.RoslynFeatures,RoslynSentinel.Tests.Asyncify,RoslynSentinel.Tests.Battery.Basic,`
  `RoslynSentinel.Tests.Tools.Basic,RoslynSentinel.Tests.Tools.Advanced,RoslynSentinel.Tests.Services.Basic,`
  `RoslynSentinel.Tests.Server`. Record the run id, commit and per-project counts.
- Done when: the four records are written in this plan.
- Defaults: a move-set file that now has a code user in `Common` or above stays behind and is reported; if that file is
  the manager itself or `WorkspaceStatusBuilder.cs`, RESCOPE.
- Effort: S
- Records (2026-12-13, start commit c59554ce):
  - (a) Both overlap plans are IMPLEMENTED (in `plans/closed/`). `Git(status)`: no `.cs`, `.csproj` or `.slnx` changes.
  - (b) All 19 move-set files are at the listed paths.
  - (c) Every hit in `Common` outside the move set is a comment or a `<see cref>`; the crefs are exactly the ones Step 2
    lists. The secondary types in those files (`FoldComparisonOutcome`, `WriteLockHolder`,
    `CrossProcessWriteLockOptions`, `WriteLockLease`, `WriteLockAcquireResult`) have no user in `Common` outside the set.
  - (d) `Build`: 0 errors, 293 warnings, 40 projects. Test run `c59554ce-20261213-031523-26736` (fast), 0 failures:

    | Project (`RoslynSentinel.` prefix) | Total | Passed | Skipped |
    | --- | --- | --- | --- |
    | `Tests` | 1418 | 1416 | 2 |
    | `Tests.Engines.Basic` | 3530 | 3527 | 3 |
    | `Tests.Engines.Advanced` | 1775 | 1775 | 0 |
    | `Tests.Engines.RoslynFeatures` | 40 | 40 | 0 |
    | `Tests.Asyncify` | 157 | 157 | 0 |
    | `Tests.Battery.Basic` | 237 | 237 | 0 |
    | `Tests.Tools.Basic` | 1748 | 1748 | 0 |
    | `Tests.Tools.Advanced` | 228 | 228 | 0 |
    | `Tests.Services.Basic` | 400 | 400 | 0 |
    | `Tests.Server` | 1409 | 1376 | 33 |
- Done: 18075334

### Step 2 - Text-neutral preparation
- Files: `RoslynSentinel.Common/WorkspaceManagement/EdgeGateLease.cs`, `.../IBackgroundReloadSource.cs`,
  `.../IWorkspaceManager.cs`, `.../IWorkspaceReader.cs`, `.../PersistentWorkspaceManager.cs`,
  `RoslynSentinel.Common/CallGuards/ToolLoopLatch.cs`.
- Depends on: 1
- Effect: text-neutral.
- Change: (a) in files that stay in `Common`, turn every `<see cref="...">` that names a move-set type into
  `<c>...</c>`: the manager twice in `EdgeGateLease` (one is `.DefaultLoadTimeout`), once in
  `IBackgroundReloadSource`, twice in `IWorkspaceManager`, once in `IWorkspaceReader`
  (`.ApplyProposedChangesAsync`), and `OrientationCircuitBreaker` in `ToolLoopLatch`. (b) In
  `PersistentWorkspaceManager.RetryFailedChangesAsync`, call
  `ApplyProposedChangesAsync(toRetry, retryCount, staleReadPolicy: StaleReadPolicy.None)` (the default today), so
  `StaleReadPolicyRatchetTests` passes once the class is scanned.
- Done when: `Build` 0 errors; no `<see cref` naming a move-set type remains outside the move set.
- Defaults: a further cref found by Step 1 gets the same change.
- Effort: S
- Done: 2d6785e1

### Step 3 - New project and wiring
- Files: `RoslynSentinel.Engines.Workspace/RoslynSentinel.Engines.Workspace.csproj` (new), `RoslynSentinel.slnx`,
  `RoslynSentinel.Engines.Basic/RoslynSentinel.Engines.Basic.csproj`, `docs/generated/architecture_projects.md`
  (generated).
- Depends on: 2
- Effect: text-neutral.
- Change: (a) the new csproj copies `Common.csproj`'s property group (`net10.0`, `ImplicitUsings`, `Nullable`,
  `Configurations` `Debug;Release;DebugVisualStudio`, `EnforceIntentSelection` true) and its two `<Using>` items. It
  takes, copied verbatim with their `ExcludeAssets`, `PrivateAssets` and `IncludeAssets`, the package references
  `Microsoft.Build.Framework`, `Microsoft.Build.Locator`, `Microsoft.NET.StringTools` and
  `Microsoft.CodeAnalysis.Workspaces.MSBuild`; a `ProjectReference` to `Common`; and `InternalsVisibleTo` for
  `RoslynSentinel.Tests`, `.Tests.Engines.Basic`, `.Tests.Tools.Basic`, `.Tests.Services.Basic`. (b) Add it to the
  `/Engines/` folder of the slnx with `<BuildType Solution="DebugVisualStudio|*" Project="Debug" />`, as
  `Engines.Core` and `Engines.BuildTest` have it. (c) Add a `ProjectReference` to it in `Engines.Basic`. (d)
  `LoadSolution(forceReload: true)`. After the implementer reports, the orchestrator runs
  `scripts/Generate-ArchitectureMap.ps1` and commits the regenerated doc with this step.
- Done when: `Build` 0 errors with the empty project.
- Defaults: no `Class1.cs`, no other packages. A CS error that needs another package is a RESCOPE.
- Effort: S
- Done: 2502d89c

### Step 4 - Move, drop the packages from Common, re-key
- Files: the move set (by tool), `RoslynSentinel.Common/RoslynSentinel.Common.csproj`,
  `docs/known-services-namespace-users.txt`, `docs/known-common-root-namespace-files.txt`,
  `RoslynSentinel.Tests.Engines.Basic/BareFileWriteRatchetTests.cs`, `.../WhitespaceRatchetTests.cs`,
  `.../LayeringRatchetTests.cs`, `.../ErrorPolicyKindRatchetTests.cs`,
  `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`, `.../FactRendererCoverageTests.cs`,
  `docs/generated/architecture_projects.md` (generated).
- Depends on: 3
- Effect: text-neutral on the wire. Server classes that take `ILogger<PersistentWorkspaceManager>` log under the new
  category name; the manager itself logs through `ILogger<IWorkspaceManager>`.
- Change: (a) one `MoveFile` call with the 19 pairs, `namespaceHandling: update`, `addProjectReferences: true`,
  `addInternalsVisibleTo: true`; `dryRun: true` first. (b) Remove the four package references from `Common.csproj`
  (keep `Microsoft.CodeAnalysis.CSharp.Workspaces`). (c) Re-key every path that names a moved file: in
  `known-services-namespace-users.txt` the lines for the manager, `MutationCircuitBreaker` and
  `OrientationCircuitBreaker`; in `BareFileWriteRatchetTests` the
  `CrossProcessWriteLock.cs::WriteHolderSidecar` key; in `WhitespaceRatchetTests` the
  `PersistentWorkspaceManager.cs::ApplyProposedChangesCoreAsync` key; in `known-common-root-namespace-files.txt` any
  line still naming a moved file. (d) Add `LayeringRatchetTests.CommonProject_ReferencesNoMsBuildPackages`: read
  `RoslynSentinel.Common.csproj` as XML and assert that no `PackageReference` `Include` is one of the four package
  ids, using the class's existing repo-root lookup (`RepoRoot()`). (e) Add `"RoslynSentinel.Engines.Workspace"` to the
  three hand-kept project lists, which do not pick a new project up by prefix:
  `ErrorPolicyKindRatchetTests.ScannedProjects`, `OperationResultCodeSweepTests.RootAssemblyNames`, and the expected
  assembly names in `FactRendererCoverageTests.EveryFactType_HasExactlyOneRenderer`.
- Done when: the implementer's check is `Build` 0 errors. The orchestrator then runs
  `scripts/Generate-ArchitectureMap.ps1`, and `RunTest` with filter
  `TestCategory=Ratchet|FullyQualifiedName~RatchetTests|FullyQualifiedName~PersistentWorkspace|`
  `FullyQualifiedName~ArchitectureDocFreshness|FullyQualifiedName~OperationResultCodeSweep|`
  `FullyQualifiedName~FactRendererCoverage|FullyQualifiedName~ConfigurationReferenceFreshnessTests|`
  `FullyQualifiedName~EnvVarDeclarationGuardTests` has 0 failures (the last two cover the startup-setting group
  `OrientationBreakerOptions`, which changes assembly).
- Defaults: a ratchet failure that names only a moved path is re-keyed; any other failure is a RESCOPE. The `MoveFile`
  dry run refusing for a new reason: add the edge it names if it is a reference or grant, else RESCOPE. Generated docs
  other than `architecture_projects.md` that the script rewrites are committed only if their diff names the new project
  or a moved type; otherwise they are left unstaged and reported.
- Effort: M
- Done: 968fb0b0. `Build` 0 errors, 293 warnings, 41 projects; the filtered run had 242 tests, 0 failures, 35 skipped.

### Step 5 - Docs
- Files: `docs/current/references/reference_architecture_map.md` (layers table row), and the paths of the moved files
  in `reference_code_file_write_paths.md`, `reference_file_watcher_and_drift_detection.md`,
  `reference_not_found_error_inventory.md`, `reference_common_family_map.md`;
  [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md) (Phase 6 no longer holds
  the manager); `docs/current/TODO.md`.
- Depends on: 4
- Effect: text-neutral.
- Change: update each doc to the new project and paths. Find them with `Grep` for `PersistentWorkspaceManager` and
  each moved file name under `docs/current/references/`.
- Done when: no reference doc gives an old path.
- Defaults: path and ownership edits only; no rewriting of design text. Proposals, findings, issues and other plans are
  left as written (they are dated records).
- Effort: S
- Done: d068d234. The ten-project fast run on 968fb0b0 (`968fb0b0-20261213-033606-49892`) had 0 failures; every count
  equals the Step 1 baseline except `Tests.Engines.Basic`, 3531 (plus 1, the new ratchet).

### Step 6 - Verify, live check, close
- Files: this plan.
- Depends on: 4, 5
- Effect: text-neutral.
- Change: (a) `scripts/build.ps1 -Flavor Solution` with 0 errors; compare warnings with the known-warnings file.
  (b) Run the Step 1 test command on the final commit; compare counts. (c) Live: `McpServerControl(operation:`
  `StopServer, confirmServerStop: ConfirmServerStop)`, then `McpServerStatus` shows `lastLaunch.servedSha` equal to
  HEAD; `LoadSolution`; change one comment in a `.cs` file with `ReplaceSnippet`, then `UndoChange`; `Build`.
  (d) Close the plan and the proposal.
- Done when: 0 failing tests; each project's count equals the baseline, plus 1 in `Tests.Engines.Basic`; the live load,
  write, undo and build succeed.
- Defaults: a failing test is reported as new and fixed or the plan stays open. A live server that does not come back
  on the new commit: read the instance `launch.log` and report.
- Effort: S
- Records (2026-12-13):
  - (a) Build 0 errors. `build.ps1` exits 1: 227 warnings are not in its stale baseline file and 65 baseline entries
    are gone; none of the new ones is in `Engines.Workspace`. The total is 293 before and after the move.
  - (b) Run `3b6d98f8-20261213-034145-60804`: counts equal the baseline, plus 1 in `Tests.Engines.Basic`. One failure,
    `ExternalTouch_BaselinelessDocumentWithIdenticalContent_IsNotFlaggedAsDriftAsync` (watcher timing), passed alone
    (`3b6d98f8-20261213-034456-36248`) and had passed in both earlier runs; comment added on the test (1ba602b1).
  - (c) Restarted server: `buildSha` and `lastLaunch.servedSha` 968fb0b0 with HEAD 3b6d98f8 (only docs changed after
    968fb0b0). Solution loaded; `ReplaceSnippet`, `UndoChange` and `Build` (0 errors, 41 projects) succeeded.
- Done: 1ba602b1

## Tests

| Test | Layer | Covers | Asserts | Pass |
| --- | --- | --- | --- | --- |
| `LayeringRatchetTests.CommonProject_ReferencesNoMsBuildPackages` (new) | ratchet, in-process | D1 | none of the four package ids in `Common.csproj` | none found |
| `ServerBinaryStalenessTests` (existing) | engine | D2: `RoslynSentinel.Engines.` prefix covers the project | unchanged | green |
| `PersistentWorkspaceManagerApiSnapshotTests`, `RealWorkspaceManagerRatchetTests`, `StaleReadPolicyRatchetTests` (existing) | ratchet | the class moved unchanged | surface and call rules | green |
| Ten affected test projects, fast suite (Step 1 and Step 6) | all | behaviour unchanged | count per project | 0 failures |
| Live check (Step 6) | server | write path and MSBuild loading | load, write, undo, build | succeeds |

No test is added for D3 to D5: they keep behaviour or set order.

## Out of scope

- Splitting or slimming the class (facade phases P2-P7).
- Removing the tool-surface coupling (D3).
- A new test project for the moved code: the tests stay where they are (the proposal asked only for references).
- Any change to what a tool returns.

## Risks and open decisions

- No open owner question.
- Work queued ahead of this plan may add a user of a moved type in `Common`; Step 1(c) and the dry run catch it.
- The probe ran before the sweep's `WorkspaceManagement/` move. All 19 move-set paths exist at 037315c1; Step 1
  re-checks them.
