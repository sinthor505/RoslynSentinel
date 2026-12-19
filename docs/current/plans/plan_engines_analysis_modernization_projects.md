# Plan: create the Analysis and Modernization engine projects and move the first code into them

**Status:** IMPLEMENTED 2026-12-19, not yet moved to closed. Steps 1-7 done (415ddb612, 900ffe816, aa2e2126b, 669019fc5, a11f62f04, 111113083, 7f20e24bb).

**Part of:** [Engines.Basic regrouping](../proposals/proposal_engines_basic_regrouping.md), decision 3, step 4.

## Problem

`RoslynSentinel.Engines.Basic` mixes investigation code and syntax modernization with edit engines. Investigation
code is used by both Basic and Advanced projects, so roadmap area plan 8 (no Advanced reference to Basic,
[roadmap](plan_roadmap_layering_and_project_splits.md)) waits for it. Most detectors already sit in
`Engines.Advanced`; `Engines.Basic` holds about 25 (estimate by method name, 2026-12-19).

## Original intent

- Goal: group investigation code by subject in neutral area projects, and give syntax modernization its own project,
  so moves of both shapes can begin now.
- Non-goals: no new tools; no change to what an analysis reports.
- Aim: unblock roadmap area plan 8.
- Parent target state: code is organized vertically, by area (`Engines.BuildTest` is the model).

## Decision

- 2026-12-19: usage queries (where is X used or declared, type consumers) go to the Analysis project, not to
  `Engines.Core`.
- 2026-12-19: investigation code is split over several projects, not one.
- 2026-12-19: the Modernization project is created at the same time as Analysis, so both kinds of move can start
  (supersedes proposal decision 2c, which held it back).
- 2026-12-19: engine method verbs, drawn at fact versus suspicion; a method is renamed when it moves, not in a
  separate sweep.
  - `Find`: symbol, name or snippet in; matching declarations or usages out.
  - `Scan`: a pattern and a scope in; every occurrence out, each a fact.
  - `Detect`: a problem type and a scope in; suspected problems out, each with a reason (heuristic).
  - `Analyze`: one named target in; an assessment about it out.
  - `Modernize`: changes code to a newer idiom with the same behaviour.
- 2026-12-19: projects split by subject, not verb; each is created when its first code moves in.

  | Project | Holds | Created |
  | --- | --- | --- |
  | `Engines.Analysis` | usage queries, type consumers, control and data flow, metrics | first |
  | `Engines.Modernization` | syntax upgrades, switch-to-pattern, string interpolation, foreach-to-LINQ, `ConvertToBackgroundService` | first |
  | `Engines.Architecture` | dependencies, layering, DI, project health, public API and breaking changes | with the `SolutionStructureEngine` split |
  | `Engines.Safety` | thread safety, async, runtime safety, security | with the thread safety detectors |
  | `Engines.CodeQuality` | smells, duplication, dead code, performance | later, with the Advanced detectors |

- 2026-12-19: `MakeMethodThreadSafe` and `ConvertLockToSemaphoreSlim` move with their detectors to
  `Engines.Safety`; they are not `Modernize` (they change behaviour or mechanism).
- 2026-12-19: this plan is the first slice only, both kinds of move (scope as the steps below).
  `NullForgivingRemover` stays in Basic. The second slice organizes the related mixed test files (separate plan).
- 2026-12-19 (decided and reported): by the verb definitions only the throw-site and TODO-comment queries become
  `Scan*`; the four that take a name stay `Find*`.
- 2026-12-19 (decided and reported): `ProjectNotFound` is not moved to `Engines.Core`; it duplicates the throw in
  `Common/Lookup/ProjectLookup.RequireProject`, so it becomes one factory there, used by both.
- 2026-12-19 (implementer default): each new project has its own registration method, called from the tool
  composition as `Engines.BuildTest` is; `Engines.Basic` never references a new project.

- 2026-12-19: Original intent confirmed by the owner; final direction check: no change of direction.
- 2026-12-19: Readiness (plan-design): independent review clean at 87e5a3839. Commit ffc84ae94 had meanwhile
  moved `IsGeneratedPath` to `Engines.Core/Support/GeneratedPaths`; Step 2 was cut down to match.

## Execution rules

Run mode: Batched; seven slices, most needing `implementer-senior`.

- New production projects reference `Common` and `Engines.Core` only, never `Engines.Basic` or `Engines.Advanced`.
  Test projects are modeled on `Tests.Engines.Basic` and may reference `Tests.Support.Basic` and `RoslynSentinel.Tests`.
- Moved production files go to the new project's root; moved tests go to the new test project's root, both with
  `namespaceHandling: update`.
- In each moving step, delete the old registration lines and add the new ones before `MoveFile`; afterwards neither
  `Engines.Basic` nor `Engines.Advanced` references a new project.
- Each step ends with `Build` (solution) at 0 errors, then the affected test projects. Baseline: a run of those
  projects at the plan's start commit. Pass: the same test names run (possibly in another project) and pass.
- No behaviour change: move and rename only. Tool names, descriptions and wire shapes do not change.
- Routes (probed 2026-12-19 on a throwaway worktree):
  - New project: hand-write the whole csproj (engine model: `RoslynSentinel.Engines.BuildTest` without its Basic
    reference; test model: `RoslynSentinel.Tests.Engines.Basic`), add it to `RoslynSentinel.slnx`, then
    `LoadSolution(forceReload: true)`. `CreateProject` writes a bare csproj; do not rely on it.
  - Whole file: `MoveFile(namespaceHandling: update, addProjectReferences: true)`, an engine and its data types in
    one call.
  - Member split: move shared helpers down first; `CreateFile` the target class in the source class's folder; `MoveMember` with `fieldMap`; fix DI and callers; `MoveFile` the class across. `MoveMember`
    straight into a class in another project refuses the `IWorkspaceManager` field map (INBOX 2026-12-19).
  - Unmixed test file: `MoveFile` with `namespaceHandling: update`.
- Line numbers were collected 2026-12-19; other sessions edit `Engines.Basic`, so re-find by name.
- Overlap: `plan_server_control_tools_move.md` also edits `Server.Advanced`, `Tools.Basic/WorkspaceTools.cs` (near
  line 98, Step 6) and `FactRendererCoverageTests` (Step 3). Check `ListAgents` and `Git` status before Step 1.

| Step | Files (about) | Projects | Lane |
| --- | --- | --- | --- |
| 1 project shells | 14 | 5 | implementer-senior |
| 2 shared helpers | 7 | 3 | implementer-senior |
| 3 type consumers and inventory | 18 | 8 | implementer-senior |
| 4 metrics and control flow | 12 | 8 | implementer-senior |
| 5 syntax upgrades | 14 | 7 | implementer-senior |
| 6 usage scans split | 18 | 8 | implementer-senior |
| 7 background service split | 10 | 6 | implementer-senior |

Steps run one at a time (project reloads, shared csproj, DI and composition files).

## Steps

### Step 1 - empty projects and registration
- Files: (new) `RoslynSentinel.Engines.Analysis`, `RoslynSentinel.Engines.Modernization`,
  `RoslynSentinel.Tests.Engines.Analysis`, `RoslynSentinel.Tests.Engines.Modernization`; `RoslynSentinel.slnx`;
  `Tests.Ratchets/ProcessStateWriteRatchetTests.cs` (allowlist the new `LeakDetectorSetUp.cs` files); (new)
  `Tests.Ratchets/AreaEngineReferenceRatchetTests.cs`; `Tools.Basic` csproj and `ToolServiceCollectionExtensionsBasic.cs`.
- Depends on: none
- Effect: text-neutral
- Change: csproj per the route above (`Common` and `Common.Utilities` global usings, `EnforceIntentSelection`,
  `Debug;Release;DebugVisualStudio`); (new) `AddRoslynSentinelEnginesAnalysis` and
  `AddRoslynSentinelEnginesModernization` with empty bodies, modeled on `AddRoslynSentinelEnginesBuildTest`;
  test projects get `LeakDetectorSetUp.cs` and `AssemblyInfo.cs` copies. `Tools.Basic` references both new
  projects and calls both methods next to `AddRoslynSentinelEnginesBuildTest` (line 43). Add test
  `AnalysisAndModernization_DoNotReferenceBasicOrAdvanced` (reads the two csproj files; `Engines.BuildTest`
  still references Basic, so it is not covered).
- Done when: `Build` 0 errors; `Tests.Ratchets` green.
- Defaults: follow the BuildTest csproj on any property not listed; drop packages nothing uses.
- Effort: M
- Done: 415ddb612 (also: `InternalsVisibleTo` from `Common` and `Git` to the new test projects; architecture map rows;
  `docs/generated/architecture_projects.md` regenerated here, since `ArchitectureDocFreshness` would be red until Step 7).

### Step 2 - shared helpers move down
- Files: `Engines.Basic/ImplicitExtensionUses.cs`, `TypeUseWalker.cs`, `CopyAndObsolete/` (2 callers),
  `ProjectStructure/SolutionStructureEngine.cs`, `DiagnosticEngine.cs`, `Queries/DiscoveryEngine.cs`,
  `Engines.Core/Support/`, `Common/Lookup/ProjectLookup.cs`.
- Depends on: 1
- Effect: text-neutral
- Change: (`IsGeneratedPath` already moved in ffc84ae94) `ImplicitExtensionUses` to
  `Engines.Core/Support`, made public; `SolutionStructureEngine.ProjectNotFound` becomes (new)
  `ProjectLookup.NotFound(string projectName, Solution solution, string paramName = "projectName")`, also used by
  `RequireProject` and written as an explicit `new NotFoundException(...)` (`ErrorPolicyKindRatchetTests` counts
  those against a floor). Callers that matched case-sensitively keep doing so.
- Done when: `Build` 0 errors; `Tests.Engines.Basic` green.
- Defaults: keep each caller's matching behaviour.
- Effort: M
- Done: 900ffe816 (`ImplicitExtensionUses` is in `RoslynSentinel.Engines.Core.Support`; `ProjectNotFound` and
  `RequireProject` built identical errors, so no text changed).

### Step 3 - type consumers and inventory
- Files: `Analysis/TypeConsumersEngine.cs`, `TypeUseWalker.cs`, `TypePlacementPlanner.cs`, `PlacementGraph.cs`,
  `TypePlacementModels.cs`, `InventoryEngine.cs`, `Data/CodeInventoryReport.cs`; registration and consumers
  (`Services.Basic`, `Services.Advanced`, `Tools.Basic`, `Tools.Advanced`, `Tests.Support.Basic`); tests
  `TypeConsumersEngineTests`, `TypeUseWalkerTests`, `TypePlacementPlannerTests`, `PlacementGraphTests`,
  `InventoryEngineTests`.
- Depends on: 1, 2
- Effect: text-neutral
- Change: move to `Engines.Analysis` (namespace `RoslynSentinel.Engines.Analysis`), removing
  any `using RoslynSentinel.Engines.Basic*` left in `TypeConsumersEngine`; move the two registrations
  (`EngineServiceCollectionExtensionsBasic.cs:76, :64`) into the new method and call it from the tool
  composition and from any test host that resolves a moved type; add the project to the lists in
  `Tests.Ratchets/ErrorPolicyKindRatchetTests.cs:33`, `Tests.Server/OperationResultCodeSweepTests.cs` and
  `FactRendererCoverageTests.cs`.
- Done when: `Build` 0 errors; the five moved test classes and the affected test projects pass.
- Defaults: a test host gets the registration call, never a Basic reference to the new project.
- Effort: M
- Done: aa2e2126b (50 tests moved, same names; `Services.Basic`, `Services.Advanced` and `Tools.Advanced` now
  reference `Engines.Analysis`; `MoveAllTypesToFilesInProjectAsync` also uses `ProjectLookup.NotFound`).

### Step 4 - metrics and control flow
- Files: `Engines.Advanced/MetricsEngine.cs`, `ControlFlowEngine.cs`, `Data/PathCoverageReport.cs`; the Advanced
  registration file (:43, :52) and consumers (`QualityService`, `ScanService`, `IntelligenceService`,
  `QualityTools`, `ScanTools`, `IntelligenceTools`); `Tests.Support.Advanced`;
  `Tests.Ratchets/PathComparisonRatchetTests.cs:212`.
- Depends on: 3
- Effect: text-neutral
- Change: move to `Engines.Analysis`; rename `FindNonExhaustiveEnumSwitches*` to
  `ScanNonExhaustiveEnumSwitches*` with `RenameSymbol`.
- Done when: `Build` 0 errors; affected test projects pass.
- Defaults: a method whose name is not `Find*` keeps its name.
- Effort: M
- Done: 669019fc5 (no new csproj reference needed; hosts get the registrations through
  `AddRoslynSentinelToolServicesBasic`, the two `TestEnginesAdvanced`/`TestToolsAdvanced` containers directly).

### Step 5 - syntax upgrades
- Files: `Engines.Basic/Modernization/SyntaxUpgradeEngine.cs`; `Tools.Experimental/CodeTransformTools.cs`; the
  registration files; tests `SyntaxUpgradeEngineTests`, `SyntaxUpgradeEngineGapTests`,
  `SyntaxUpgradeNormalizeCharacterizationTests`, `UseFieldBackedPropertiesFormatCharacterizationTests`,
  `AddBracesNullReturnRegressionTests`; `docs/known-services-namespace-users.txt:57`,
  `docs/known-symbol-picks.txt:49-50`.
- Depends on: 3
- Effect: text-neutral
- Change: move to `Engines.Modernization`; move its registration (`...Basic.cs:94`); add the project to the
  three lists named in Step 3. Method names stay.
- Done when: `Build` 0 errors; the five moved test classes and affected projects pass.
- Defaults: as Step 3.
- Effort: M
- Done: a11f62f04 (39 tests moved, same names; `Tools.Experimental` now references `Engines.Modernization`).

### Step 6 - usage queries split out of DiscoveryEngine
- Files: `Engines.Basic/Queries/DiscoveryEngine.cs`; (new) `Engines.Analysis/UsageQueryEngine.cs`; DI;
  `Services.Basic/Navigation/SymbolRelationshipService.cs` and `Services.Advanced/Scan/ScanService.cs` (both need
  both engines); `Tools.Basic/WorkspaceTools.cs:98`; `Tools.Advanced/ScanTools.cs:33`;
  `Tests.Support.Basic/TestTools.cs:146` and `TestEngines.cs:152`; `Tests.Tools.Basic/SearchServiceTests.cs`,
  `TestFactoryResolveTests.cs`; `Tests.Services.Basic/BatteryTwentyTwoTests.cs`; other callers
  (`Search(mode: references)`); `SemanticSearchEngineTests` moves to `Tests.Engines.Analysis`.
- Depends on: 3
- Effect: text-neutral
- Change: first give each moving record its own file beside `DiscoveryEngine.cs` (`MoveType`, enable its toolset;
  if it refuses, `CreateFile` the record and delete the original in one batch) and move those files with the new
  class. Move the six queries, their private helpers, the records `AttributeUsageSite`, `TodoCommentFinding`,
  `ThrowSiteInfo`, `ObjectCreationSite`, `SearchResult` and the `SymbolNavigationEngine` dependency; rename to
  `ScanThrowSitesAsync` and `ScanTodoCommentsAsync`; the other four take a name and keep `Find*`. `DiscoveryEngine` keeps
  `GetPublicApiSurfaceAsync`, `FindBestInsertionPointAsync`, `PreviewRenameImpactAsync`; drop its unused logger.
- Done when: `Build` 0 errors; affected test projects pass. `TestFactoryResolveTests.DiscoveryEngine_ManagerAndNavigation`
  is renamed for the factory that now takes the navigation engine (the one expected name change).
- Defaults: a mixed test file stays where it is and is only re-pointed.
- Effort: M
- Done: 111113083 (7 tests moved, same names; `TestFactoryResolveTests.DiscoveryEngine_ManagerAndNavigation` is now
  `UsageQueryEngine_ManagerAndNavigation`; no csproj change).

### Step 7 - background service split, then close
- Files: `Engines.Basic/ProjectStructure/SolutionStructureEngine.cs`; (new)
  `Engines.Modernization/BackgroundServiceModernizationEngine.cs`; DI;
  `Tools.Experimental/CodeTransformTools.cs:1042`; `B03_SolutionStructureEngine_ValidMemberAccess` moves;
  `SolutionStructureEngineTests` and `ProjectStructureNormalizeCharacterizationTests` re-pointed;
  `Tests.Ratchets/NewlineLiteralRatchetTests.cs:58`; `docs/generated/architecture_*.md` regenerated.
- Depends on: 5, 6
- Effect: text-neutral
- Change: move `ConvertToBackgroundServiceAsync`, renamed `ModernizeToBackgroundServiceAsync`; then check no
  `Basic` project reference to a new project exists and no stale `using` remains.
- Done when: `Build` 0 errors; affected test projects pass.
- Defaults: the tool method and its description keep their names.
- Effort: M
- Done: 7f20e24bb (B03 test moved, same name; the newline ratchet entry moved to the new path, count unchanged; no
  csproj change). Name comparison with the start-commit run (9053 tests): only the expected factory rename and the new
  ratchet test differ. Build warnings 102, same as at the start commit.

## Tests

Move-only work; no new behaviour. Existing tests are the check, compared by test name before and after.

| Test | Layer | Covers | Pass |
| --- | --- | --- | --- |
| the moved unmixed classes (Steps 3, 5, 6, 7) | engine | moved engines behave as before | same names pass in the new project |
| existing tool and server suites | tool, server | DI composition and tool outputs unchanged | 0 failures, goldens unchanged |
| `AnalysisAndModernization_DoNotReferenceBasicOrAdvanced` (Step 1) | ratchet | new projects reference no Basic or Advanced project | passes |

## Out of scope

- Mixed test files (next slice).
- `ImpactAnalyzer`, the `BasicRefactoringEngine` flow methods, the `MsToolAugmentEngine` conversions.
- `Engines.Architecture`, `Engines.Safety`, `Engines.CodeQuality`; other Advanced detectors.

## Risks and open decisions

- Only `FindAllThrowSitesAsync`'s helpers were probed; the other five queries may need more records or helpers
  moved first.
- `MoveType` on a record was not probed; Step 6 names the fallback.
- Dependencies were found by reading and search, not a trial compile. A dependency on a `Basic` type not listed
  here is moved down to `Engines.Core` if small, else the step is a RESCOPE.
