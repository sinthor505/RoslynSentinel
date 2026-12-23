# Plan: Phase 5.5 workspace slice - workspace-management services and tools into Services.Core and Tools.Core

**Status:** IMPLEMENTED 2026-12-23. 0b37e6b2f, c2887fd13 (1), 7f5fcac7a (2), 5ddde45a8 (3), 3b3dfc817..606f06cc2 (4), 0c14c8c35 (5), 5e0fa8f3f (6), a3fa1c9da (7), fccdfcee9 (8). Workspace management becomes a vertical `*.Core` slice: four-way split of `WorkspaceProjectManagementService`, `GetWorkspaceHealth` without `verify`, six tools into `Tools.Core`.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 5.5, workspace-management slice.

## Problem

Phase 5.5 makes workspace management and simple navigation vertical `*.Core` slices (Q18). Navigation is done
([plan](./plan_services_core_tools_core_navigation.md)); its Step B7 measured workspace management but did not design it:
`WorkspaceProjectManagementService` (984 lines) mixes four unrelated groups, three of which can live in `Services.Core`, and
`WorkspaceHealthMiscService` depends on `Services.Basic.BuildTest` through `GetWorkspaceHealth(verify)`.

## Original intent

(Drafted 2026-12-22 from the roadmap's Phase 5.5 section; owner-confirmed 2026-12-22, with the 5.5.2 addition.)

- **Goal:** the services and tools for workspace management move into `Services.Core` and `Tools.Core`, so workspace management is a vertical
  `*.Core` slice like navigation. `GetWorkspaceHealth` no longer runs builds (owner, 5.5.2).
- **Hard requirements (must hold):** text-neutral except the `GetWorkspaceHealth` `verify` removal and the `DeleteUnusedSymbol` toolset move
  (5.5.9); every slice compiles and its tests stay green; moves go through the tools.
- **Aims:** `Services.Core` and `Tools.Core` reference no Basic or Advanced project.
- **Non-goals:** behaviour changes to workspace tools; PWM internals (P7); Phase 6 `Common` moves; the `StructuralRefinementEngine` split
  ([finding](../findings/finding_structural_refinement_engine_mixes_safe_delete_and_sync_type_filename.md)).
- **Parent target state:** roadmap "Target state", Dependencies: code is organized vertically by area; `*.Core` is the foundation
  (workspace, simple navigation).

## Decision

- **2026-12-22, 5.5.1 (owner):** the two `ProjectSetupEngine` read methods (`GetProjectDependenciesAsync`, `GetProjectFrameworkSummaryAsync`)
  move to a new `Engines.Core` class, so `ListSolutionItems` and `ListProjectFrameworkTargets` move with the slice; the write methods stay in
  `Engines.Basic`.
- **2026-12-22, 5.5.2 (owner):** `GetWorkspaceHealth` drops its `verify` parameter and becomes a pure read that moves with the slice; a caller
  that wants a build calls `Build`. Why: a `Get*` tool should not run builds. Wire change: one parameter and the
  `WorkspaceHealthReport.BuildVerification` field are removed; the two verify-path tests are deleted.
- **2026-12-22, 5.5.8 (owner, supersedes 5.5.3 and 5.5.4):** four-way split of `WorkspaceProjectManagementService` by feature:
  - A. solution load and listing (`LoadSolution`, `ListSolutionItems`, `ListWorkspaceSolutions`, `ListProjectFrameworkTargets` and their
    helpers, about 330 lines): the class is renamed `WorkspaceManagementService` and moves whole to `Services.Core/WorkspaceManagement/`;
  - B. restore analysis and advice (about 480 lines, list in Step 3): new `SolutionRestoreAdvisor`, moves to `Services.Core/WorkspaceManagement/`
    (used by A, by C and by `WorkspaceBuildTestService`);
  - C. project writes (`CreateProject`, `SplitProjectByFolder`): new `ProjectManagementService` in `Services.Basic/ProjectAdmin/` (no new project);
  - D. `DeleteUnusedSymbol` (with `DescribeMissingParameterAsync`): into the existing `CoreRefactoringService` (997 lines, room under 1500);
    `RefactoringStructuralService` fits by meaning but is 1633 lines (over the cap); `DeclarationService` is a thin dispatcher.
  Why: each group gets a home by feature; A keeps its identity (one `RenameSymbol` follows its references), so the 70
  `WorkspaceServiceSet.WorkspaceProjectManagement` references do not need hand edits.
- **2026-12-22, 5.5.9 (decided, listed wire change):** `DeleteUnusedSymbolTool` moves from `WorkspaceTools` to `CoreRefactoringTools` with its
  service. Effect on shipped toolsets (they list tool classes): `workspace` loses `DeleteUnusedSymbol`, `refactor` gains it; `claude` and
  `eval-full` list both classes (unchanged). `CreateProject`/`SplitProjectByFolder` tools stay in `WorkspaceTools` (Basic writes, by design).
- **2026-12-22, 5.5.10 (decided):** the three tuples that cross the new class and project boundaries become named positional records (checklist 1):
  `AnalyzeRestoreState` returns `IReadOnlyList<ProjectRestoreState>` (`ProjectRestoreState(string Name, string Path, string State)`) and
  `RunRestoreAsync` returns `RestoreRunOutcome(string Note, bool TimedOut)`, and `RestoreBeforeLoadAsync` (an internal cross-class call after
  the split) returns `RestoreBeforeLoadOutcome(bool Skipped, string Note, bool TimedOut)`; positional, so the deconstructing call sites
  compile unchanged.
  NEW-DTO: no existing type carries any of the three shapes.
- **2026-12-22, 5.5.11 (decided):** folder and namespace `Services.Core/WorkspaceManagement/` (`RoslynSentinel.Services.Core.WorkspaceManagement`),
  not `Workspace` (a `...Workspace` namespace hides `Microsoft.CodeAnalysis.Workspace` for bare uses inside it); `ProjectDocListHint` goes to
  `Services.Core/Docs/`; the tool class is `Tools.Core/WorkspaceManagementTools.cs`.
- **2026-12-22, 5.5.7 (default, with 6c):** `WorkspaceHealthReport` (in `Common/WorkspaceManagement`) is moved by this plan (after Step 2 it no
  longer carries `BuildResult`).
- **2026-12-22, 5.5.5 (probes):** (1) navigation rehearsal (plan_services_core_tools_core_navigation R6 `MoveFile` of services into
  `Services.Core`; R7 `CreateFile` plus `MoveMember(fieldMap, callSiteFixups)` for a class split; R9/R10 tool classes and CallArgs into
  `Tools.Core`). (2) `MoveMember(dryRun: true)` at HEAD b0014894e of `CreateProject`, `SplitProjectByFolder`, `DeleteUnusedSymbol` from
  `WorkspaceProjectManagementService` to a new class `ProjectAdminService`: refused, listing the companions the bodies use that staying members
  also use (`_workspaceManager`, `_logger`, `_projectSetupEngine`, `_restoreSolution`, `RunRestoreAsync`, ...) - "the staying members would
  need a receiver for it that MoveMember does not insert". So every split step first creates a skeleton target that declares its own fields,
  then moves with `fieldMap` (the source fields stay) and `callSiteFixups`: the R7 route. Each step dry-runs first; a refusal this plan does
  not foresee is a RESCOPE.
- **2026-12-22, 5.5.6 (owner):** `GetDiagnostics` is out (separate TODO.md line).
- **2026-12-22, Readiness (plan-design):** independent review clean at b0014894e (explore-tier2 sonnet, three rounds; round 3 findings - harness parity filters and argv, test count, `WorkspaceTools` constructor kept, record count - settled in the plan text).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Engines.Basic/ProjectStructure/ProjectSetupEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/ProjectFrameworkSummary.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/SolutionProjectPaths.cs` | exists |
| path | `RoslynSentinel.Engines.Core/ProjectStructure/ProjectStructureReader.cs` | absent (new) |
| path | `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs` | exists |
| path | `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceHealthMiscService.cs` | exists |
| path | `RoslynSentinel.Services.Basic/ProjectAdmin/LoadSolutionResult.cs` | exists |
| path | `RoslynSentinel.Services.Basic/ProjectAdmin/SolutionItemsHint.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Docs/ProjectDocListHint.cs` | exists |
| path | `RoslynSentinel.Services.Basic/ProjectAdmin/ProjectManagementService.cs` | absent (new) |
| path | `RoslynSentinel.Services.Core/WorkspaceManagement/WorkspaceManagementService.cs` | absent (new home) |
| path | `RoslynSentinel.Services.Core/WorkspaceManagement/SolutionRestoreAdvisor.cs` | absent (new home) |
| path | `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs` | exists |
| path | `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs` | exists |
| path | `RoslynSentinel.Tools.Basic/WorkspaceTools.cs` | exists |
| path | `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs` | exists |
| path | `RoslynSentinel.Tools.Basic/ToolServiceCollectionExtensionsBasic.cs` | exists |
| path | `RoslynSentinel.Tools.Core/WorkspaceManagementTools.cs` | absent (new) |
| path | `RoslynSentinel.Common/WorkspaceManagement/WorkspaceHealthReport.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/Shipped/workspace.json` | exists |
| path | `RoslynSentinel.Common/ToolSurface/Shipped/claude.json` | exists |
| path | `RoslynSentinel.Common/ToolSurface/Shipped/eval-full.json` | exists |
| path | `RoslynSentinel.Common/ToolSurface/Shipped/refactor.json` | exists |
| path | `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs` | exists |
| path | `RoslynSentinel.Server.Advanced/ServerStdio.cs` | exists |
| path | `RoslynSentinel.Tests.Support.Basic/WorkspaceServiceSetFactory.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Basic/SurfaceAwareHintsBuildTestingTests.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/BatteryTwentyTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/FileToolHintRenderingTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/WorkspaceHealthSchemaTests.cs` | absent (new) |
| type | `RoslynSentinel.Engines.Basic.ProjectFrameworkSummary` | exists; public |
| snippet | `RoslynSentinel.Engines.Basic/ProjectStructure/ProjectSetupEngine.cs`: `public async Task<ProjectDependencyReport> GetProjectDependenciesAsync(string projectName, CancellationToken cancellationToken = default)` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/ProjectStructure/ProjectSetupEngine.cs`: `public async Task<List<ProjectFrameworkSummary>> GetProjectFrameworkSummaryAsync(CancellationToken cancellationToken = default)` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceHealthMiscService.cs`: `public async Task<WorkspaceHealthReport> GetWorkspaceHealth(ToolCallReason reason, BuildVerifyLevel verify = BuildVerifyLevel.noBuild,` | 1 match |
| snippet | `RoslynSentinel.Common/WorkspaceManagement/WorkspaceHealthReport.cs`: `BuildResult? BuildVerification = null,` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs`: `private readonly ILogger _logger;` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs`: `private readonly Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? _restoreSolution;` | 1 match |
| snippet | `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`: `_projectManagement = new WorkspaceProjectManagementService(workspaceManager, structuralRefinementEngine, logger,` | 1 match |
| snippet | `RoslynSentinel.Tools.Basic/ToolServiceCollectionExtensionsBasic.cs`: `services.TryAddSingleton<WorkspaceProjectManagementService>();` | 1 match |
| snippet | `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs`: `private readonly CoreRefactoringService _coreRefactoringService;` | 1 match |
| number | `(Get-Content RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs).Count` | <= 1000 |
| number | `(Select-String -Path RoslynSentinel.Common/ToolSurface/Shipped/*.json -Pattern '"WorkspaceTools"').Count` | 3 |
| tool | `MoveMember.fieldMap` | parameter exists |
| tool | `MoveMember.callSiteFixups` | parameter exists |
| tool | `MoveMember.dryRun` | parameter exists |
| tool | `ChangeSignature.reason` | parameter exists |
| probe | class-split route (skeleton + `MoveMember(fieldMap, callSiteFixups)`) | probe record: Decision 2026-12-22, 5.5.5 |

## Execution rules

Run mode: Batched (default). Every code step is `implementer-senior` (class splits with dry runs; no tier row applies).

- **Run order:** after the [MoveFile set-moves plan](./plan_movefile_set_moves.md) (shares no files; order only to keep the overnight chain
  simple). 6d and 6c are re-planned after the MoveFile plan lands (owner 2026-12-22); this plan does not wait for them.
- **Compile gate:** every `MoveFile`/`MoveMember`/`RenameSymbol` runs `dryRun: true` first. Navigation R6 lessons: `addInternalsVisibleTo`
  does not add grants (add a needed `InternalsVisibleTo` by `Edit` of the csproj); remove stale `using`s with `UsingDirective(remove)` before
  a `MoveFile`; `Tools.Core` already has the csproj `Using` items for the MCP namespaces.
- **Accessibility:** a moved member that a `Services.Basic` caller uses becomes `public`; one only tests use stays `internal` (`Services.Core`
  grants `InternalsVisibleTo` to `Tests.Services.Basic`; another test project that needs it gets a grant by `Edit`).
- **Tests per step:** the dispatcher runs the named filters plus `Tests.Ratchets`; never a solution-wide unfiltered run.
- **Steps run in order** (each touches `WorkspaceProjectManagementService.cs` or `WorkspaceTools.cs`); no pairs.

| Step | Files | Operations | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 4 plus ctor sites | `CreateFile`, `MoveMember`, `MoveFile`, `ChangeSignature` | 3 | implementer-senior |
| 2 | 7 | 2 `ChangeSignature`, edits, 2 test deletions, 1 new test | 4 | implementer-senior |
| 3 | 3 plus tests | `CreateFile`, `MoveMember` batch, 2 record edits | 2 | implementer-senior |
| 4 | 6 plus about 12 test files | `ChangeSignature` x2, `MoveMember` x2, hand edits | 4 | implementer-senior |
| 5 | 4 plus tests | `CreateFile`, `MoveMember`, `ChangeSignature` | 3 | implementer-senior |
| 6 | 7 moved | `RenameSymbol` x2, 3 `MoveFile` | 4 | implementer-senior |
| 7 | about 10 | `CreateFile`, `MoveMember` batch, `MoveFile`, registry and JSON edits | 4 | implementer-senior |
| 8 | docs | edits, regeneration | - | dispatcher |

## Steps

### Step 1 - Lift the project-structure reads to `Engines.Core` (5.5.1)
- Done: 0b37e6b2f, c2887fd13
- Files: `RoslynSentinel.Engines.Basic/ProjectStructure/ProjectSetupEngine.cs`, `RoslynSentinel.Engines.Basic/ProjectFrameworkSummary.cs`,
  `RoslynSentinel.Engines.Basic/SolutionProjectPaths.cs`, new `RoslynSentinel.Engines.Core/ProjectStructure/ProjectStructureReader.cs`;
  `WorkspaceProjectManagementService` and its construction sites (`WorkspaceTools` constructor, `WorkspaceServiceSetFactory`, the
  `CreateService()` helpers of the `LoadSolution*Tests`, `Tests.Server/ServiceHintRenderingTests.cs`: `Search(mode: references)` on the constructor).
- Depends on: none.
- Effect: text-neutral.
- Change: (1) one `MoveFile` (`update`) of `ProjectFrameworkSummary.cs` and `SolutionProjectPaths.cs` to `RoslynSentinel.Engines.Core/ProjectStructure/`
  (`SolutionProjectPaths` is a BCL-only helper `RestoreBeforeLoadAsync` uses). (2) `CreateFile` of `ProjectStructureReader` (namespace
  `RoslynSentinel.Engines.Core.ProjectStructure`, field `private readonly IWorkspaceManager _workspaceManager`, constructor taking it).
  (3) `ChangeSignature` on the `WorkspaceProjectManagementService` constructor: append `ProjectStructureReader? projectStructureReader = null`
  (last, optional, so no construction site changes); field `_projectStructureReader = projectStructureReader ?? new ProjectStructureReader(workspaceManager)`.
  (4) `MoveMember` of `GetProjectDependenciesAsync` and `GetProjectFrameworkSummaryAsync` from `ProjectSetupEngine` to `ProjectStructureReader`,
  `fieldMap: {"_workspaceManager": "_workspaceManager"}`, `callSiteFixups`: the service's sites -> `_projectStructureReader`; the four test
  calls `TestTools.Create<ProjectSetupEngine>().GetProjectDependenciesAsync(...)` -> receiver `TestTools.Create<ProjectStructureReader>()`
  (it resolves through `ActivatorUtilities`; its one constructor parameter is `IWorkspaceManager`). (5) DI: `TryAddSingleton<ProjectStructureReader>()`
  in the `Engines.Core` registration extension if one exists (`Search(mode: text, query: "this IServiceCollection", fileGlob: "RoslynSentinel.Engines.Core/**/*.cs")`),
  else beside `ProjectSetupEngine`'s registration in `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Services.Basic` filter `FullyQualifiedName~ListSolutionItems|FullyQualifiedName~ListProjectFrameworkTargets|FullyQualifiedName~LoadSolution`,
  `Tests.Engines.Basic` filter `FullyQualifiedName~ProjectSetup|FullyQualifiedName~DependencyEngine|FullyQualifiedName~SolutionProjectPaths`,
  `Tests.Engines.Advanced` filter `FullyQualifiedName~DeepFunctionalVerification`, ratchets.
- Defaults: if the dry run shows the reads need an `Engines.Basic`-only type besides the two moved files, stop with RESCOPE (the two tools then
  stay in Basic with a `// TODO:`).
- Effort: M

### Step 2 - `GetWorkspaceHealth` drops `verify` (5.5.2, behaviour-changing)
- Done: 7f5fcac7a
- Files: `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceHealthMiscService.cs`, `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`,
  `RoslynSentinel.Common/WorkspaceManagement/WorkspaceHealthReport.cs`, `RoslynSentinel.Tests.Support.Basic/WorkspaceServiceSetFactory.cs`,
  `RoslynSentinel.Tests.Services.Basic/SurfaceAwareHintsBuildTestingTests.cs`, `RoslynSentinel.Tests.Tools.Basic/BatteryTwentyTests.cs`, new
  `RoslynSentinel.Tests.Server/WorkspaceHealthSchemaTests.cs`.
- Depends on: Step 1 (shares `WorkspaceTools.cs` and the factory).
- Effect: behaviour-changing: `GetWorkspaceHealth` loses `verify` and the `buildVerification` response field; a caller that wants a build calls `Build`.
- Change: (1) `ChangeSignature` on `WorkspaceHealthMiscService.GetWorkspaceHealth` and `WorkspaceTools.GetWorkspaceHealthTool`: remove `verify`.
  (2) Body: drop the verification block; return `GetWorkspaceHealthAsync`'s result with its `OtherData`. (3) Remove the `BuildEngine`
  constructor parameter and `_buildEngine` field (they serve only the verify path; each constructor overload loses that parameter, and an
  overload that becomes identical to another is deleted; sites follow). (4) Remove `BuildResult? BuildVerification` from
  `WorkspaceHealthReport`. (5) Delete `SurfaceAwareHintsBuildTestingTests.GetWorkspaceHealth_QuickBuild_OneProjectBuildsAndEmptySolutionSkipsBuild`
  and `BatteryTwentyTests.GetWorkspaceHealth_VerifyQuickBuild_AttachesBuildVerification` (`Member(remove)`; the other tests in both classes
  stay); no other test passes `verify`.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Services.Basic` filter `FullyQualifiedName~WorkspaceHealth|FullyQualifiedName~SurfaceAwareHintsBuildTesting`,
  `Tests.Tools.Basic` filter `FullyQualifiedName~BatteryTwenty`, `Tests.Server` filter `FullyQualifiedName~WorkspaceHealthSchema|FullyQualifiedName~ClaudeLeanSchemaBudget`, ratchets.
- Tests: new `WorkspaceHealthSchemaTests.GetWorkspaceHealth_HasNoVerifyParameter`: finds the tool method by scanning the public types of
  `typeof(WorkspaceTools).Assembly` and `typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly` for the method whose `[McpServerTool]` `Name` is
  `GetWorkspaceHealth` (exactly one, so Step 7's move needs no test edit); asserts no parameter named `verify` and no `BuildVerification`
  property on its result type.
- Defaults: the schema budget constants are ceilings; a smaller schema stays green and they are not lowered.
- Effort: S

### Step 3 - Group B: restore analysis into `SolutionRestoreAdvisor` (5.5.8, 5.5.10)
- Done: 5ddde45a8
- Files: `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs`, new
  `RoslynSentinel.Services.Basic/ProjectAdmin/SolutionRestoreAdvisor.cs`, `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`;
  test call sites (`WorkspaceUnrestoredProjectHintTests`, `LoadSolutionForceReloadRestoreTests`: 26 references to internal members, rewritten
  by the move).
- Depends on: Step 2.
- Effect: text-neutral.
- Change: (1) `CreateFile` skeleton `public sealed class SolutionRestoreAdvisor` (namespace `RoslynSentinel.Services.Basic.ProjectAdmin` for
  now) with `private readonly ILogger _logger;`, `private readonly Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>>? _restoreSolution;`
  and a constructor `(ILogger logger, Func<...>? restoreSolution = null)` (move the `restoreSolution` param doc here). (2) In
  `WorkspaceProjectManagementService` add `private readonly SolutionRestoreAdvisor _restoreAdvisor;` set in its constructor as
  `new SolutionRestoreAdvisor(logger, restoreSolution)` (no constructor signature change, so no construction site changes). (3) One `MoveMember`
  batch to `SolutionRestoreAdvisor`: `FindUnrestoredProjects`, `BuildUnrestoredHint`, `NormalizePlainVersion`, `IsUnconditional`,
  `ReadCentralVersions`, `ReadAssetPackageRanges`, `ReadAssetFrameworks`, `ReadAssetProjectReferenceNames`, `FindPackageMismatch`,
  `FindFrameworkOrProjectReferenceMismatch`, `FindRestoreInputMismatch`, `AnalyzeRestoreState`, `FindUnadvisedUnrestoredProjects`,
  `PlainVersionRegex`, `AdvisedRestoreStates`, `RunRestoreAsync`, `ResolveSolutionPathForRestore`, `DescribeRestoreResult`,
  `BuildStillUnrestoredFindings`, `RestoreBeforeLoadTimeout`, `RestoreBeforeLoadAsync`; `fieldMap: {"_logger": "_logger", "_restoreSolution": "_restoreSolution"}`,
  `callSiteFixups: {"RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs:*": "_restoreAdvisor"}`. Static members
  stay static (callers become `SolutionRestoreAdvisor.X`). Fallback if the batch is refused: two batches, statics first, then the instance
  members. (4) 5.5.10: add `ProjectRestoreState`, `RestoreRunOutcome` and `RestoreBeforeLoadOutcome(bool Skipped, string Note, bool TimedOut)`
  records in the advisor's file; `AnalyzeRestoreState`, `RunRestoreAsync` and `RestoreBeforeLoadAsync` return them (`Member(replace)` of the
  signatures and returns). (5) Accessibility: a moved member that `WorkspaceProjectManagementService` calls becomes `internal`
  (`AdvisedRestoreStates`, `BuildStillUnrestoredFindings`, `ResolveSolutionPathForRestore`, `RestoreBeforeLoadAsync`, `BuildUnrestoredHint`,
  `FindUnadvisedUnrestoredProjects` and any other the build names; the two classes share an assembly now and after Step 6); a member a
  `Services.Basic` class outside it uses becomes `public` (`AnalyzeRestoreState` for `WorkspaceBuildTestService`, `RunRestoreAsync` for
  Step 5's `ProjectManagementService`, with their records); the rest stays `private`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "_restoreSolution", fileGlob: "RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs")`
  shows only the field, its assignment and the advisor construction; dispatcher: `RunTest` `Tests.Services.Basic` filter
  `FullyQualifiedName~WorkspaceUnrestoredProjectHint|FullyQualifiedName~LoadSolution|FullyQualifiedName~CreateProject|FullyQualifiedName~WorkspaceBuildTest`, ratchets.
- Defaults: a helper the dry run reports that is not in the list stays where it is and is called through `_restoreAdvisor` (made `internal`)
  if B needs it.
- Effort: M

### Step 4 - Group D: `DeleteUnusedSymbol` into `CoreRefactoringService`, tool into `CoreRefactoringTools` (5.5.8, 5.5.9)
- Done: 3b3dfc817, 74d0836f9, 606f06cc2
- Files: `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`, `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs`,
  `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs`, `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`, `RoslynSentinel.Tests.Support.Basic/WorkspaceServiceSet.cs`
  and `WorkspaceServiceSetFactory.cs`; `new CoreRefactoringService(` sites in `MoveMemberToolCollateralRefusalTests` and
  `MoveMemberToolMultiAgentRefusalTests` (`CreateTools`); about 30 test calls of `DeleteUnusedSymbol` (`BatteryTwentyTests` 10,
  `StructuralRefinementMissAdvancedTests` 8, `DocCommentIdNotFoundCandidateTests` 5, `MemberRemoveTests` 2, `CreateFileDeleteFileTests` 1,
  `ServiceBareNameTests` 1, `LoadSolutionFactTests` 1, `StaleReadEngineToolsTests` 1); `RoslynSentinel.Tests.Server/DocCommentIdWordingTests.cs`.
- Depends on: Step 3.
- Effect: text-neutral for the tool's input and output; toolset membership changes (5.5.9).
- Change: (1) `ChangeSignature` on the `CoreRefactoringService` constructor: insert `StructuralRefinementEngine structuralRefinementEngine`
  before its first optional parameter, append `IEditAttributionLedgerProvider? editAttributionLedgerProvider = null` last; fields assigned in
  the constructor. `CoreRefactoringTools` builds the service with `new`: its constructor gains the same two parameters (DI resolves both) and
  passes them; the two test `CreateTools` sites pass `TestTools.Create<StructuralRefinementEngine>()` (or the instance the test already holds);
  sites that go through `TestServices.Create<>`/`ActivatorUtilities` need nothing. (2) `WorkspaceServiceSet` gains a last positional member
  `CoreRefactoringService CoreRefactoring = null!` (default, so the direct `new WorkspaceServiceSet(...)` named-argument sites compile
  unchanged); `WorkspaceServiceSetFactory` sets it. (3) `MoveMember` of `DeleteUnusedSymbol` and `DescribeMissingParameterAsync` to
  `CoreRefactoringService`, `fieldMap: {"_workspaceManager": "_workspaceManager", "_structuralRefinementEngine": "_structuralRefinementEngine",
  "_editAttributionLedgerProvider": "_editAttributionLedgerProvider", "_logger": "_logger"}` (if the `_logger` types are not convertible, the
  one `OperationBlobHelper.WriteBlobForApplyAsync(_logger, ...)` site is edited by hand); `callSiteFixups` keyed `<test file>:*` with the
  receiver the dry run reports, `.WorkspaceProjectManagement` replaced by `.CoreRefactoring`; `WorkspaceTools.DeleteUnusedSymbolTool` is
  moved next, so its site is fixed by (4). The two hand-built receivers (`LoadSolutionFactTests.WriteRefusalMapsToEditRefusedWithItsFacts` on
  `CreateService()`, `StaleReadEngineToolsTests` on a hand-built service) are edited by hand to a `CoreRefactoringService` built with the
  test's manager. (4) `MoveMember` of `DeleteUnusedSymbolTool` from `WorkspaceTools` to `CoreRefactoringTools`, `fieldMap` to
  `_coreRefactoringService`; test receivers become `Create<CoreRefactoringTools>()`; `DocCommentIdWordingTests`' `typeof(WorkspaceTools),
  nameof(WorkspaceTools.DeleteUnusedSymbolTool)` is edited by hand to `CoreRefactoringTools`. (5) No JSON edit (they list classes): the tool
  leaves the `workspace` toolset and every `--include-tools=WorkspaceTools` surface, and joins `refactor` (5.5.9); the tool-surface goldens
  and parity cases (`Tests.Harness` `ToolSurfaceParityTests`/`ToolSurfaceGolden`, `ToolsetSurfaceParityTests`, `UmbrellaIncludeToolsTests`;
  `Tests.ModelEval` `EvalToolSurfaceParityTests`) are regenerated in their update mode for that listed change.
- Done when: `Build` 0 errors; `CoreRefactoringService.cs` stays under 1500 lines; dispatcher: `RunTest` `Tests.Services.Basic` filter
  `FullyQualifiedName~DeleteUnusedSymbol|FullyQualifiedName~SafeDelete|FullyQualifiedName~StructuralRefinementMiss|FullyQualifiedName~DocCommentIdNotFound|FullyQualifiedName~MemberRemove|FullyQualifiedName~LoadSolutionFact|FullyQualifiedName~StaleReadEngineTools|FullyQualifiedName~ServiceBareName|FullyQualifiedName~CreateFileDeleteFile`,
  `Tests.Tools.Basic` filter `FullyQualifiedName~BatteryTwenty|FullyQualifiedName~DeleteUnused|FullyQualifiedName~MoveMemberTool`,
  `Tests.Server` filter `FullyQualifiedName~Toolset|FullyQualifiedName~ToolClassRegistration|FullyQualifiedName~DocCommentIdWording`,
  `Tests.Harness` filter `FullyQualifiedName~ToolSurfaceParity|FullyQualifiedName~ToolsetSurfaceParity|FullyQualifiedName~UmbrellaIncludeTools`,
  `Tests.ModelEval` filter `FullyQualifiedName~EvalToolSurfaceParity`, ratchets.
- Defaults: the `WriteRefusal.TryMap("DeleteUnusedSymbol", ...)` operation-name string moves as is.
- Effort: M

### Step 5 - Group C: `ProjectManagementService` (5.5.8)
- Done: 0c14c8c35, c2887fd13
- Files: new `RoslynSentinel.Services.Basic/ProjectAdmin/ProjectManagementService.cs`, `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs`,
  `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`, `RoslynSentinel.Tools.Basic/ToolServiceCollectionExtensionsBasic.cs`,
  `RoslynSentinel.Tests.Support.Basic/WorkspaceServiceSet.cs` (record) and `WorkspaceServiceSetFactory.cs`, test call sites of the two methods.
- Depends on: Step 4.
- Effect: text-neutral.
- Change: (1) `CreateFile` skeleton `public class ProjectManagementService` with `_workspaceManager` (`IWorkspaceManager`), `_projectSetupEngine`
  (`ProjectSetupEngine`), `_restoreAdvisor` (`SolutionRestoreAdvisor`) and a constructor `(IWorkspaceManager workspaceManager, ILogger logger,
  ProjectSetupEngine projectSetupEngine, Func<...>? restoreSolution = null)` that builds `new SolutionRestoreAdvisor(logger, restoreSolution)`.
  (2) `MoveMember` of `CreateProject` and `SplitProjectByFolder`, `fieldMap: {"_workspaceManager": "_workspaceManager", "_projectSetupEngine":
  "_projectSetupEngine", "_restoreAdvisor": "_restoreAdvisor"}`, `callSiteFixups` for `WorkspaceTools` (a new `_projectManagementService`
  field built in its constructor with `new` next to the `WorkspaceProjectManagementService` construction, same arguments) and the test sites
  (`WorkspaceServiceSet` gains a last positional member `ProjectManagementService ProjectManagement = null!`, set by
  `WorkspaceServiceSetFactory`, so the nine direct named-argument constructions compile unchanged; receivers `.WorkspaceProjectManagement`
  become `.ProjectManagement`). `CreateProjectOwnWritesTests` builds `new WorkspaceProjectManagementService(... restoreSolution: ...)` three
  times for `CreateProject`: edited by hand to `new ProjectManagementService(manager, logger, projectSetupEngine, restoreSolution: ...)`.
  (3) DI: `services.TryAddSingleton<ProjectManagementService>();` next to the existing `WorkspaceProjectManagementService` registration.
  (4) `ChangeSignature` on the `WorkspaceProjectManagementService` constructor: remove `structuralRefinementEngine`, `projectSetupEngine`,
  `editAttributionLedgerProvider` and their fields (now unused; sites follow).
- Done when: `Build` 0 errors; `WorkspaceProjectManagementService` has no reference to `ProjectSetupEngine`, `StructuralRefinementEngine` or
  `IEditAttributionLedgerProvider`; dispatcher: `RunTest` `Tests.Services.Basic` filter `FullyQualifiedName~CreateProject|FullyQualifiedName~SplitProject|FullyQualifiedName~LoadSolution|FullyQualifiedName~CreateProjectOwnWrites`,
  `Tests.Tools.Basic` filter `FullyQualifiedName~BatteryTwenty`, `Tests.Server` filter `FullyQualifiedName~ServiceHintRendering|FullyQualifiedName~ToolClassRegistration`, ratchets.
- Defaults: none beyond Execution rules.
- Effort: M

### Step 6 - Group A renamed and moved to `Services.Core` with its DTOs and the health service
- Done: 5e0fa8f3f
- Files: `WorkspaceProjectManagementService.cs` (renamed), `SolutionRestoreAdvisor.cs`, `WorkspaceHealthMiscService.cs`, `LoadSolutionResult.cs`,
  `SolutionItemsHint.cs` (all `Services.Basic/ProjectAdmin/`), `RoslynSentinel.Services.Basic/Docs/ProjectDocListHint.cs`,
  `RoslynSentinel.Common/WorkspaceManagement/WorkspaceHealthReport.cs`; `RoslynSentinel.Tests.Support.Basic/WorkspaceServiceSet.cs`.
- Depends on: Step 5.
- Effect: text-neutral.
- Change: (1) `RenameSymbol` `WorkspaceProjectManagementService` -> `WorkspaceManagementService` (if the file keeps its old name, the `MoveFile`
  pair in (4) names the destination file `WorkspaceManagementService.cs`), `WorkspaceServiceSet.WorkspaceProjectManagement` -> `WorkspaceManagement`
  and the `WorkspaceTools` field `_projectManagement` -> `_workspaceManagement`. (2) `MoveFile` (`update`) of
  `WorkspaceHealthReport.cs` to `RoslynSentinel.Services.Core/WorkspaceManagement/`. (3) `MoveFile` (`update`) of `ProjectDocListHint.cs` to
  `RoslynSentinel.Services.Core/Docs/`. (4) `MoveFile` (`update`) of the five `ProjectAdmin` files to `RoslynSentinel.Services.Core/WorkspaceManagement/`
  (nested `SolutionFileInfo` moves with the service). Remove the `// TODO: workspace-management slice ...` marker on the class.
- Done when: `Build` 0 errors; `FlavorReferenceRatchetTests` green (`Services.Core` references no Basic project); dispatcher: `RunTest`
  `Tests.Services.Basic` (whole project), `Tests.Tools.Basic` filter `FullyQualifiedName~BatteryTwenty`, `Tests.Server` filter
  `FullyQualifiedName~ServiceHintRendering|FullyQualifiedName~LoadSolution|FullyQualifiedName~ListSolutionItems`, ratchets.
- Defaults: a dry run that reports a remaining `Services.Basic`/`Engines.Basic` dependency of a moved file is a RESCOPE (the plan expects none
  after Steps 1-5).
- Effort: M

### Step 7 - Tool split: `WorkspaceManagementTools` into `Tools.Core`
- Done: a3fa1c9da
- Files: `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`, new `RoslynSentinel.Tools.Basic/WorkspaceManagementTools.cs` (then moved to
  `RoslynSentinel.Tools.Core/`), `AnalyzerRulesCallArgs.cs`, `ListSolutionItemsCallArgs.cs`, `ListWorkspaceSolutionsCallArgs.cs`,
  `LoadSolutionCallArgs.cs` (`Tools.Basic`), `RoslynSentinel.Tools.Basic/ToolServiceCollectionExtensionsBasic.cs`,
  `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs`, `RoslynSentinel.Server.Advanced/ServerStdio.cs`, the shipped JSONs `workspace.json`,
  `claude.json`, `eval-full.json`, `RoslynSentinel.Tests.Server/FileToolHintRenderingTests.cs`.
- Depends on: Step 6.
- Effect: text-neutral for the tools (same names, parameters and descriptions; the six tools stay in every shipped toolset and mode, since
  `WorkspaceManagementTools` is added wherever `WorkspaceTools` is listed). An `--include-tools=WorkspaceTools` argv loses the six tools unless it
  lists the new class: every default or shipped argv that names `WorkspaceTools` (`Search(mode: text, query: "include-tools=WorkspaceTools")`
  over the PlanStepRunner and harness sources, for example the `planstep-default-include` case) gets `WorkspaceManagementTools` beside it; a
  test case that deliberately includes only `WorkspaceTools` (`include-WorkspaceTools`) keeps its argv and its golden is regenerated (listed change).
- Change: (1) `CreateFile` skeleton `[McpServerToolType] public class WorkspaceManagementTools` with fields `_workspaceManagement`
  (`WorkspaceManagementService`) and `_healthMisc` (`WorkspaceHealthMiscService`), both from DI (both registered), plus any other `WorkspaceTools`
  field a moved body reads (the dry run names it; same type, from DI).
  (2) One `MoveMember` batch of `AnalyzerRulesTool`, `ListSolutionItemsTool`, `ListWorkspaceSolutionsTool`, `LoadSolutionTool`,
  `GetWorkspaceHealthTool`, `ListProjectFrameworkTargetsTool` with `fieldMap` and `callSiteFixups` (test receivers such as
  `Create<WorkspaceTools>()` become `Create<WorkspaceManagementTools>()`, including the 2 sites in `FileToolHintRenderingTests`). (3) `MoveFile`
  (`update`) of the new class and the four CallArgs files to `RoslynSentinel.Tools.Core/`. (4) Registration beside `WorkspaceTools`:
  `services.TryAddSingleton<WorkspaceManagementTools>()` in `AddRoslynSentinelToolClassesBasic`; `ToolClassRegistry` (`ClaudeLeanToolClasses`,
  `ClaudeLeanOnDemandToolClasses`, `ModeToToolClasses` for every mode listing `WorkspaceTools`); `ServerStdio.ActiveToolTypes`; the three JSONs.
  (5) Delete `WorkspaceTools.ListWorkspaceSolutionsMaxFilesWalked` if it has 0 references (INBOX 2026-12-22 20:45); remove the
  `// TODO: workspace-management slice ...` marker on `WorkspaceTools`. (6) `WorkspaceTools` fields no staying tool uses any more
  (`_workspaceManagement`, `_healthMisc` and their `new` constructions) are removed; its constructor parameters stay (its construction sites
  are kept stable on purpose, per the class comment).
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Server` (whole project: registry, toolset, goldens, `ArchitectureDocFreshnessTests`
  after regeneration), `Tests.Tools.Basic` (whole project), `Tests.Harness` filter
  `FullyQualifiedName~ToolSurfaceParity|FullyQualifiedName~ToolsetSurfaceParity|FullyQualifiedName~UmbrellaIncludeTools` and `Tests.ModelEval`
  filter `FullyQualifiedName~EvalToolSurfaceParity` (goldens regenerated in their update mode for the listed tool-order and
  `include-WorkspaceTools` changes), ratchets; live (after commit and restart): `McpToolSearch(mode: showList)` lists the six tools as active in
  the same modes as before.
- Defaults: a `typeof(WorkspaceTools).GetMethods()` reflection in a test that is not retargeted is fixed by hand (navigation R7).
- Effort: M

### Step 8 - Docs
- Done: fccdfcee9
- Files: `docs/current/plans/plan_roadmap_layering_and_project_splits.md` (Phase 5.5 "Done when", "Effect", Progress),
  `docs/current/references/reference_architecture_map.md`, generated docs, `docs/current/INBOX.md` (append).
- Depends on: Step 7.
- Effect: text-neutral.
- Change: Phase 5.5 workspace management done (list the homes); its "Effect: text-neutral" gains the two listed wire changes (5.5.2, 5.5.9);
  `scripts/Generate-ArchitectureMap.ps1`; one INBOX line closing the walk-cap line if Step 7 deleted the constant.
- Done when: dispatcher: `RunTest` `Tests.Server` filter `FullyQualifiedName~ArchitectureDocFreshness`.
- Defaults: none.
- Effort: S

## Test table

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `WorkspaceHealthSchemaTests.GetWorkspaceHealth_HasNoVerifyParameter` (new, Step 2) | server | `GetWorkspaceHealth` runs no build | reflection over the two tool assemblies | no `verify` parameter; no `BuildVerification` property | green |
| existing `Tests.Services.Basic` workspace, restore, health, create-project and delete-unused tests | service | moved methods behave as before | `WorkspaceServiceSet` | DTO fields | green; two verify tests deleted (Step 2) |
| `BatteryTwentyTests` (existing) | tool | tool calls unchanged through the new classes | tool fixture | results | green |
| toolset/registry/golden tests in `Tests.Server` (existing) | server | six tools stay registered in the same modes; `DeleteUnusedSymbol` moves from `workspace` to `refactor` | registry | tool lists | green with the listed change |
| `FlavorReferenceRatchetTests` (existing) | ratchet | `Services.Core`/`Tools.Core` reference no Basic project | csproj scan | none | green |

No measurement: moves plus one parameter removal.

## Out of scope

See "Original intent", non-goals. Also: `GetDiagnostics` (separate TODO, 5.5.6); the `StructuralRefinementEngine` split (finding, INBOX
2026-12-22).

Interim state after this plan: the service registrations stay in `Tools.Basic/ToolServiceCollectionExtensionsBasic.cs` under its existing
`// TODO:` for a `Services.Core` registration extension (no phase assigned; it moves when that extension is built). `WorkspaceTools` stays in
`Tools.Basic` by design: it keeps the Basic write tools (`CreateProject`, `SplitProjectByFolder`) and the other non-workspace tools.

## Grounding (2026-12-22, explore-tier2 sonnet, corrected by readiness round 1)

- `WorkspaceProjectManagementService` (984 lines): groups A-D as in 5.5.8. A and B need `IWorkspaceManager`, `SolutionRestore` (Engines.Core),
  Common, plus Basic-only `SolutionProjectPaths` (Step 1), `LoadSolutionResult`, `SolutionItemsHint`, `ProjectDocListHint` (Step 6) and the
  `ProjectSetupEngine` reads (Step 1). `ProjectDocListHint` is also used by `DocumentationService` (Basic) and `Rendering` (both see `Services.Core`).
- `WorkspaceBuildTestService.WithUnrestoredProjectFindings` calls `AnalyzeRestoreState` (Step 3: public, named record).
- `WorkspaceHealthMiscService` (205 lines): needs nothing from `Services.Basic` or `Engines.BuildTest` once the verify path is gone.
- `WorkspaceTools` (`Tools.Basic`, 418 lines, 13 tool methods) constructs its own `WorkspaceProjectManagementService` with `new`; DI also
  registers one (`TryAddSingleton`). 3 shipped JSONs list `WorkspaceTools`; `refactor.json` and `claude.json` list `CoreRefactoringTools`.
- `Services.Core` references Common and Engines.Core and grants `InternalsVisibleTo` to `Tests.Services.Basic`; `Tools.Core` references Common
  and Services.Core; `DeclaredToolCatalog` needs no new anchor (`ToolCall` anchors `Tools.Core`).

## Risks and open decisions

None open. Settled: 1 (5.5.1), 2 (5.5.2), 3-4 (5.5.8, 5.5.10, 5.5.11), 5 (5.5.5), 6 (5.5.6), 7 (readiness round 1, folded into Steps 1-8).
Residual risk: `MoveMember` across about 21 members with static state in one batch (Step 3) is larger than the rehearsal; the step's dry run
decides, and a split into two batches (statics, then instance members) is the fallback.
