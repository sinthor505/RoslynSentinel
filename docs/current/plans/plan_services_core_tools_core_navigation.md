# Plan: Navigation services and tools move into Services.Core and Tools.Core (roadmap Phase 5.5, navigation slice)

**Status:** IN PROGRESS 2026-12-21. Steps A1-A6 done (788d8dd28, 0b3916160, 5436d40b7, f9748f177, a8b053011; A1 is a baseline with no commit). Part B (the moves) is runnable: plan 4 (tool tests to services) Steps 1-6 were done 2026-12-21.

**Part of:** [plan_roadmap_layering_and_project_splits.md](plan_roadmap_layering_and_project_splits.md), Phase 5.5 (`Services.Core`
and `Tools.Core` slices of the foundation, Q18). Runs in the owner's order of 2026-12-20: Phase 5 tail and this plan's Part A, then
[plan_tool_tests_to_services.md](closed/plan_tool_tests_to_services.md) Steps 1-6, then this plan's Part B.

## Problem
`RoslynSentinel.Services.Core` holds one file (`ToolErrorMapper.cs`) and `RoslynSentinel.Tools.Core` eight (`CodeTransformCatalogues.cs`,
`SourceTransformResult.cs`, `ToolCall.cs`, `ToolParams.cs`, four `CallArgs/` files), and neither declares a tool class. The engine
layer already has its Core slice (`Engines.Core`, [closed plan](closed/plan_engines_core_navigation_support_lift.md), 2026-12-17), but
the simple-navigation services and tools still live in `Services.Basic/Navigation`, `Services.Basic/Data` and `Tools.Basic`, and four of
those files still reach `Engines.Basic` types (`SymbolNavigationService`, `WorkspaceReadNavigationService`, `SearchRetryProbe`, and the
two `Data` DTOs). A `*.Core` project must not reference `Engines.Basic` (roadmap Q18), so those types must be lifted before anything can move.

## Original intent
(From the roadmap, Q18 and Phase 5.5; confirmed by the owner 2026-12-20. Only the owner changes it.)
- **Goal:** the capabilities for simple navigation (and, later, workspace management) are vertical `*.Core` slices: their services in
  `Services.Core`, their tools in `Tools.Core`, their engines already in `Engines.Core`.
- **Hard requirements:** text-neutral (no wire, behaviour or tool-text change except the tool-class name of `Search`, Step B4);
  `Services.Core` and `Tools.Core` reference no `*.Basic` project; layering stays one-way
  (`Common <- Git <- Engines.* <- Services.* <- Tools.* <- Rendering <- Server.*`); 0 failing tests; every step leaves a building solution.
- **Aims:** the bulk is done by `MoveFile`/`MoveType`/`MoveMember` calls (call sites follow), edge cases by hand; no brute-force edit loops.
- **Non-goals:** the workspace-management slice (outline and measurement only, Step B7); moving the tests into a `Tests.Services.Core`
  project (plan 4 and Phase 5.2b); the Advanced analysis services (`SymbolRelationshipService` stays in `Services.Basic`).
- **Why:** the layering roadmap (Phase 5.5); a vertical Core slice is the foundation other projects build on.
- **Parent target state:** roadmap "Target state": `Engines.*` and `Services.*` are a library; `*.Core` is the foundation sliced by area.
- **Interim parts:** `SearchService`, `SymbolRelationshipService`, `SymbolRelationshipTools`, the `Search` tool class and the DI registration
  of the moved classes stay in the Basic projects until the analysis types they use leave `Engines.Analysis`/`Engines.Basic`; the replacing
  phase is Phase 6 (rest of Common) together with the engine-text work of Phase 5. `WorkspaceTools` and `ProjectAdmin` stay in Basic until a
  workspace-management plan is designed.

## Decision
Dated Decision log (newest last).
- 2026-12-20, owner ("as recommended"): split the `Search` tool into its own `SearchTools` class in `Tools.Basic` (Step B4) so
  `WorkspaceReadNavigationTools` can move to `Tools.Core`; only the class name changes on the wire. The fallback of moving only
  `SymbolNavigationTools` is not chosen.
- 2026-12-20, sequencing (owner): the order is Phase 5 tail and this plan's Part A first, then
  [plan_tool_tests_to_services.md](closed/plan_tool_tests_to_services.md) Steps 1-6 (the owner's "slices 0-1": Slice 0 = Steps 1-4, shared test helpers
  move and fixtures are renamed; Slice 1 = Steps 5-6, tool-free test files move plus a ratchet), then the rest of this plan (Part B). Why: Part B
  rewrites `using` directives in about 30 test files that plan 4 Steps 1-6 also touch. Confirmed by the owner 2026-12-20 ("as recommended").
- 2026-12-20, lift first (decided from the target state, not asked): the `Engines.Basic` types the navigation files use move to
  `Engines.Core` before any service moves, as text-neutral steps (Part A), and `Services.Core` gets a `ProjectReference` to `Engines.Core`.
  Why: a `*.Core` project may not reference `Engines.Basic`, and `Engines.Core` is the engine layer's Core.
- 2026-12-20, lift set (measured): 14 files validate as one `MoveFile` call into `Engines.Core/Navigation` (`ImpactAnalyzer`,
  `ConstructionSiteFinder` with `SkippedCallSite`, the five `Engines.Basic/Data` types, four `Outline*` files, `SymbolSearchResult`,
  `TypeMembersResult`); `MemberSourceViewResult` joins them after it is split out of `ViewResults.cs` (the other records in that file
  depend on `Engines.Basic` types and stay). All 15 then moved in the rehearsal (R4).
- 2026-12-20, `SearchService` and `SymbolRelationshipService` stay in `Services.Basic` (decided from the target state): `SearchService` calls
  `SymbolRelationshipService`, which uses `Engines.Analysis` (`DiscoveryEngine`, `UsageQueryEngine`). Lifting those analysis types is
  not part of this plan. The result records `WorkspaceReadNavigationService.IsZeroHit` reads (`SymbolRelationshipsResult`,
  `CallersSearchResult`, `ImplementationsSearchResult`, `ReferencesSearchResult`) depend only on `Common` and `Engines.Core`, so they move.
- 2026-12-20, Search tool class split (the owner decision above): the `Search` tool method cannot sit in a `Tools.Core` class, because
  `Tools.Core` may not reach `SearchService`. `SearchSolutionTool` (and the `KindListingMaxItems` constant) moves from
  `WorkspaceReadNavigationTools` to a new `SearchTools` class in `Tools.Basic` (Step B4); the remaining `WorkspaceReadNavigationTools` and
  `SymbolNavigationTools` move to `Tools.Core` (Step B5). The tool name `Search` is unchanged; only its class name changes (visible in
  `McpToolSearch.className`, toolset class lists and generated docs).
- 2026-12-20, the Core slice is not yet self-contained (decided): `SymbolRelationshipTools` stays in `Tools.Basic`, and the DI registration
  of the moved services and tool classes stays in `ToolServiceCollectionExtensionsBasic`, so a host cannot compose the navigation slice from
  the Core projects alone. Why: there is no second consumer today, and the relationship tools need `Engines.Analysis`. A Core registration
  extension is a later move (`// TODO:` in Step B2).
- 2026-12-20, accessibility (measured in the rehearsal, R6): `MemberSourcePaging`, `EnclosingMemberResolver` and the member
  `EnclosingMemberResolver.GetEnclosingMemberName` become `public` (Step A3; accessibility is per member, so widening the type alone is not
  enough). Internals used only by test projects (`WorkspaceReadNavigationService.BuildFileNotFoundError`, the `SearchRetryProbe` constructor)
  stay internal, and `Services.Core.csproj` gets `InternalsVisibleTo` for `Tests.Services.Basic` and `Tests.Tools.Basic` by `Edit` (Step A2).
  `MoveFile(addInternalsVisibleTo: true)` is not used: it did not add these grants in the rehearsal, and it applies every grant it finds, not
  only test-project ones.
- 2026-12-20, one tool-assembly list (decided): Step A6 adds `public static IReadOnlyList<Assembly> ToolAssemblies` to `DeclaredToolCatalog`, and
  the lists whose content already equals the catalog's set read it, so `Tools.Core` is added once for them. Lists that are a proper subset
  (no `Experimental` or no `Server`), sit in a project without a `Server.Advanced` reference (`Common`, `Tests.Services.Basic`,
  `Tests.Tools.Basic`) or are source-directory lists keep their own list and gain one entry. Why not one definition for all: replacing a
  subset would change what those tests scan, and `Common` may not reference `Server.Advanced`. A reflection-derived list (load every
  `RoslynSentinel.Tools.*.dll` beside the binary, as `DeclaredToolCatalogTests` does) is rejected: it changes production startup.
- 2026-12-20, namespaces (decided): files take the folder-derived namespace the tool gives:
  `RoslynSentinel.Services.Core.Navigation`, `RoslynSentinel.Services.Core.Data`, `RoslynSentinel.Tools.Core` (tool classes),
  `RoslynSentinel.Tools.Core.CallArgs` (call args, the existing convention); lifted engine files go to `RoslynSentinel.Engines.Core.Navigation`.
- 2026-12-20, tests stay where they are (decided): the `using` rewrites of `MoveFile` keep them compiling; a `Tests.Services.Core` project
  is the business of plan 4 and Phase 5.2b. Why: moving tests here would collide with plan 4; its later slices are parked in
  [proposal_retarget_forwarder_callers_extension.md](../proposals/proposal_retarget_forwarder_callers_extension.md).
- 2026-12-20, test runs (decided): every `Tests.Tools.Basic` run in this plan is the whole project, `suite: fast`, never a name filter, so
  baselines and close counts compare like with like and no navigation fixture is missed.
- 2026-12-20, workspace-management slice deferred (decided, low priority): outline and measurement only (Step B7).
  `WorkspaceProjectManagementService` mixes load/list/restore members with `CreateProject`, `SplitProjectByFolder` and `DeleteUnusedSymbol`
  (which use `Engines.Basic` `DeclarationEdit` and `ProjectStructure`), so it cannot move whole; splitting it is a separate design
  (CLAUDE.md: Advanced and rarely used).
- 2026-12-20, Readiness (plan-design): independent review clean at 94b7f5eb6.

## Rehearsal record (2026-12-20)
Method: a private server (the `run-playbook` mechanism, `scripts/roslynsentinel-playbook.ps1` `Start-PlaybookServer`; never the shared
server) created a worktree with `GitRemote(operation: worktree, action: add)` under the scratch root
(`plan_design_services_core/wt`, branch `rehearsal/plan-services-core-nav`, both removed afterwards), then `LoadSolution` of the
worktree's `RoslynSentinel.slnx` (restores automatically). Code base: that of 10ec86d57 (later commits changed docs only). A refused
`MoveFile` returns `ValidationFailed`, writes nothing, and `errorData.detail` lists each file, CS code, site and a fix line.

| Route | Calls | Result |
| --- | --- | --- |
| R1 base | `LoadSolution`, `Build(level: fullBuild)` | 0 errors, 103 warnings |
| R2 reference (A2) | `Edit` of `Services.Core.csproj`, `LoadSolution(forceReload: true)` | loads |
| R3 widen (A3) and split (A4) | `ReplaceSnippet` batch of the two type declarations; `MoveType(destination: ownFile)` | both applied |
| R4 lift (A5) | `MoveFile` of the 15 files, `namespaceHandling: update`, dry run then apply | `dry_run_ok`, applied (67 changed files); 2 stale mentions in docs |
| R5 folder move (B1) | `MoveFile` of `Services.Basic/Data` to `Services.Core/Data` | `dry_run_ok`, applied (29 affected); no reference or grant needed |
| R6 services move (B2) | `MoveFile` of the 10 files | first refused: 10 `CS0122` (`GetEnclosingMemberName`, `BuildFileNotFoundError`, `SearchRetryProbe` constructor); `addInternalsVisibleTo: true` still refused (6 errors, both test projects). With `GetEnclosingMemberName` public and two `InternalsVisibleTo` lines added by `Edit`: `dry_run_ok`, applied (27 affected); `Build(level: quickBuild)` 0 errors |
| R7 class split (B4) | `MoveMember` to a new `SearchTools` | refused `InvalidArgument`: the body uses private `_search`, which the constructor also uses |
| R7 class split (B4) | `CreateFile` of `SearchTools` with `_search` and constructor; `ReplaceSnippet` in `WorkspaceTools`; `MoveMember(fieldMap, callSiteFixups)` | `dry_run_ok`, applied (4 files; 8 test lines retargeted); `typeof(WorkspaceReadNavigationTools).GetMethods()` in `BatteryTwentyTests` is not retargeted (string-named reflection) |
| R8 constructor (B4) | `ChangeSignature` dropping `search` | refused `TargetIneligible` while the body uses it; after `ReplaceSnippet` removed the field and assignment: `dry_run_ok`, applied, `WorkspaceTools` updated |
| R9 tool classes (B5) | `MoveFile` of the two classes | first refused: `CS0246` `McpServerTool*` (no global usings in `Tools.Core`) and `CS0234` on a leftover `using RoslynSentinel.Services.Basic.Navigation;`. After the csproj `Using` items and `UsingDirective(remove)`: applied (17 affected) |
| R10 call args (B5) | `MoveFile` of the four `CallArgs` files | applied (17 affected); `Build(level: quickBuild)` 0 errors over 49 projects |
| R11 ratchets | `RunTest(Tests.Ratchets, suite: fast)` on the moved tree | 132 passed, 3 failed, 1 skipped; the failures are the two path-keyed baselines (`known-services-namespace-users.txt`, Step A5; `PathComparisonRatchetTests.Baseline`, Step B2) |

R11 also showed that `MoveFile` rewrites `DeclaredToolCatalog`'s `using`, which would silently repoint its `Tools.Basic` anchor at
`Tools.Core`: Step A6 must land before Step B5. Not rehearsed: the plain text edits of Steps A6, B4 (DI, registry, toolsets) and B6, and
test projects other than `Tests.Ratchets`.

## Grounding (2026-12-20)
Counts from `Search`, `GetFileOutline`, `MoveFile(dryRun: true)` and the rehearsal, code of HEAD 10ec86d57.
- `Services.Basic/Navigation` has 13 files, `Services.Basic/Data` 9, `Services.Basic/ProjectAdmin` 4, `Tools.Basic` 59 (including the project file).
- Move set into `Services.Core/Navigation` (10 files): `EnclosingMemberResolver`, `SearchGlob`, `SearchRetryProbe`,
  `SearchRelationshipResults` (three result records), `SymbolNavigationService`, `SymbolRelationshipsResult`, `TypeInfoResult`,
  `WorkspaceReadNavigationService`, `ZeroHitEvidence`, and `MemberSourcePaging` (from `Services.Basic/FileEdits`; the only `FileEdits` type
  `WorkspaceReadNavigationService` uses, which removes the cycle with `WorkspaceFileEditService`, a `Services.Basic` consumer of
  `WorkspaceReadNavigationService`). Whole `Services.Basic/Data` folder (9 files) moves to `Services.Core/Data`.
- Stay in `Services.Basic/Navigation`: `SearchService`, `SymbolRelationshipService`, `MemberCallSitesHint` (one user,
  `SymbolRelationshipService`), `EnvelopePageResult` (no user found; `// TODO:` left in Step B2).
- `SymbolNavigationService` needs from `Engines.Basic`: `ImpactAnalyzer`, `SymbolSearchResult`; `ImpactAnalyzer` needs
  `ConstructionSiteFindings` (`ConstructionSiteFinder.cs`) which needs `SkippedCallSite`. `WorkspaceReadNavigationService` needs
  `OutlineWalker`, `OutlineGrouper`, `OutlineKinds`, `SymbolSearchResult`, `TypeMembersResult`. `SearchRetryProbe` needs `SymbolSearchResult`.
  The two `Data` DTOs need `Engines.Basic.Data` (`OutlineItem`, `OutlineTypeItem`, `ProjectDependencyReport`; `ImpactReport` and `ReferenceInfo`
  belong to `ImpactAnalyzer`). `MemberSourcePaging` needs `MemberSourceViewResult`.
- Tool side: `WorkspaceReadNavigationTools` declares `GetMethodSource`, `GetFileOutline`, `ListAll`, `GetOperationDetail` and `Search`
  (plus the non-tool `SearchSolutionTextTool`); `SymbolNavigationTools` declares `LocateSymbol`, `InspectSymbol`, `GetTypeInfo`;
  `SymbolRelationshipTools` stays. Call args to move: `GetFileOutlineCallArgs`, `GetMethodSourceCallArgs`, `GetOperationDetailCallArgs`,
  `ListAllCallArgs`. `WorkspaceTools` keeps attribute-less delegators to `WorkspaceReadNavigationTools` and builds the services in its constructor.
- Registration facts: `DeclaredToolCatalog` lists tool assemblies by anchor type and says "`Tools.Core` declares no tool class, so it is not
  listed", and its `IsBasic` is true only for the `Tools.Basic` assembly and the server-control namespace.
  `typeof(WorkspaceReadNavigationTools).Assembly` is the anchor for "the Tools.Basic assembly" in 11 places (2 in `DeclaredToolCatalog`, 9 in
  test projects); other places name the tool assemblies by string. Moving the class without fixing those would silently drop `Tools.Basic`
  from them. `OperationResultCodeSweepTests` already lists `Tools.Core`. `ToolClassRegistry` names `WorkspaceReadNavigationTools` in 5 lists;
  four shipped toolset files name it (`claude.json`, `eval-full.json`, `workspace.json`, `workspacereadnav.json`; the last holds it with
  `LargeResultTools`). `symbolnavigation.json` lists `SymbolNavigationTools` only and needs no edit.
- Path-keyed or string-named things that do not follow a move: `docs/known-services-namespace-users.txt`
  (`RoslynSentinel.Engines.Basic/ImpactAnalyzer.cs`), `docs/known-untyped-tool-returns.txt` (`WorkspaceReadNavigationTools.SearchSolutionTool`),
  `PathComparisonRatchetTests.Baseline` (`RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs::c`),
  `OutlineMeasurementTests` (the same path as a string; `[Explicit]`), the `planstep-default-include` argv in `ToolSurfaceParityTests`.
- Test footprint (`Search(mode: references)`, tests included): `SymbolNavigationService` 46 reference lines in 18 files,
  `WorkspaceReadNavigationService` 66 in 30 files, in `Tests.Services.Basic`, `Tests.Tools.Basic`, `Tests.Support.Basic` (`TestTools`);
  `WorkspaceReadNavigationTools` 32 reference lines in 13 files.
- `WorkspaceReadNavigationService` is about 1620 lines (over the 1500-line guard); it moves whole, nothing is added to it.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Services.Core/ToolErrorMapper.cs` | exists |
| path | `RoslynSentinel.Tools.Core/ToolCall.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Navigation/SearchService.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/ViewResults.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/MemberSourceViewResult.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core/Navigation/ImpactAnalyzer.cs` | exists |
| path | `RoslynSentinel.Services.Core/Navigation/SymbolNavigationService.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Services.Core/Data/FileOutlineResult.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tools.Core/SymbolNavigationTools.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tools.Core/CallArgs/ListAllCallArgs.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tools.Basic/SearchTools.cs` | absent (new); not git-ignored |
| type | `RoslynSentinel.Services.Basic.Navigation.SymbolNavigationService` | exists; public |
| type | `RoslynSentinel.Services.Basic.Navigation.WorkspaceReadNavigationService` | exists; public |
| type | `RoslynSentinel.Services.Basic.Navigation.SearchService` | exists; public |
| type | `RoslynSentinel.Services.Basic.Navigation.SearchRetryProbe` | exists; public |
| type | `RoslynSentinel.Services.Basic.Navigation.SymbolRelationshipService` | exists; public |
| type | `RoslynSentinel.Services.Basic.Navigation.SearchGlob` | exists; internal |
| type | `RoslynSentinel.Services.Basic.Navigation.ZeroHitEvidence` | exists; internal |
| type | `RoslynSentinel.Services.Basic.Navigation.EnclosingMemberResolver` | exists; public |
| type | `RoslynSentinel.Services.Basic.FileEdits.MemberSourcePaging` | exists; public |
| type | `RoslynSentinel.Engines.Core.Navigation.ImpactAnalyzer` | exists; public |
| type | `RoslynSentinel.Engines.Core.Navigation.ConstructionSiteFinder` | exists; public |
| type | `RoslynSentinel.Engines.Core.Navigation.SkippedCallSite` | exists; public |
| type | `RoslynSentinel.Engines.Core.Navigation.OutlineWalker` | exists; public |
| type | `RoslynSentinel.Engines.Core.Navigation.SymbolSearchResult` | exists; public |
| type | `RoslynSentinel.Engines.Core.Navigation.TypeMembersResult` | exists; public |
| type | `RoslynSentinel.Engines.Core.Navigation.MemberSourceViewResult` | exists; public |
| type | `RoslynSentinel.Engines.Core.Navigation.SymbolNavigationEngine` | exists; public |
| type | `RoslynSentinel.Server.Advanced.DeclaredToolCatalog` | exists; public |
| type | `RoslynSentinel.Tools.Basic.WorkspaceReadNavigationTools` | exists; public |
| type | `RoslynSentinel.Tools.Basic.SymbolNavigationTools` | exists; public |
| type | `RoslynSentinel.Tools.Basic.WorkspaceTools` | exists; public |
| type | `RoslynSentinel.Tools.Core.ToolCall` | exists; public |
| type | `RoslynSentinel.Tests.Ratchets.FlavorReferenceRatchetTests` | exists; public |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| tool | `MoveFile.dryRun` | parameter exists |
| tool | `MoveType.destination` | parameter exists; not on the startup surface (enable with `McpToolsetControl`) |
| tool | `MoveMember.fieldMap` | parameter exists |
| tool | `MoveMember.callSiteFixups` | parameter exists |
| tool | `ChangeSignature.parameters` | parameter exists |
| tool | `UsingDirective.operation` | parameter exists |
| tool | `ReplaceSnippet.batchEdits` | parameter exists |
| refs | `T:RoslynSentinel.Services.Basic.Navigation.SymbolNavigationService` | 52 tests |
| refs | `T:RoslynSentinel.Services.Basic.Navigation.WorkspaceReadNavigationService` | 80 tests |
| refs | `T:RoslynSentinel.Tools.Basic.WorkspaceReadNavigationTools` | 21 tests |
| snippet | `RoslynSentinel.Services.Core/RoslynSentinel.Services.Core.csproj`: `<ProjectReference Include="..\RoslynSentinel.Common\RoslynSentinel.Common.csproj" />` | 1 match |
| snippet | `RoslynSentinel.Tools.Core/RoslynSentinel.Tools.Core.csproj`: `<ProjectReference Include="..\RoslynSentinel.Services.Core\RoslynSentinel.Services.Core.csproj" />` | 1 match |
| snippet | `RoslynSentinel.Tools.Basic/RoslynSentinel.Tools.Basic.csproj`: `<Using Include="ModelContextProtocol.Server" />` | 1 match |
| snippet | `RoslynSentinel.Tests.Ratchets/FlavorReferenceRatchetTests.cs`: `"RoslynSentinel.Engines.BuildTest",` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/FileEdits/MemberSourcePaging.cs`: `public static class MemberSourcePaging` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Navigation/EnclosingMemberResolver.cs`: `public static class EnclosingMemberResolver` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Navigation/EnclosingMemberResolver.cs`: `public static string? GetEnclosingMemberName(SyntaxNode root, int position)` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Navigation/MemberSourceViewResult.cs`: `public record MemberSourceViewResult(` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/DeclaredToolCatalog.cs`: `// RoslynSentinel.Tools.Core is listed and counts as Basic.` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/DeclaredToolCatalog.cs`: `type.Assembly == typeof(WorkspaceTools).Assembly` | 1 match |
| snippet | `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`: `[McpServerTool(Name = "Search", ReadOnly = true)]` | 1 match |
| snippet | `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`: `using RoslynSentinel.Services.Basic.Navigation;` | 1 match |
| snippet | `RoslynSentinel.Tools.Basic/ToolServiceCollectionExtensionsBasic.cs`: `services.TryAddSingleton<WorkspaceReadNavigationTools>();` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs`: `["WorkspaceReadNav"] = ["WorkspaceReadNavigationTools", "LargeResultTools"],` | 1 match |
| snippet | `RoslynSentinel.Tests.Server/McpToolsetControlTests.cs`: `var declared = new[] { typeof(WorkspaceTools), typeof(WorkspaceReadNavigationTools), typeof(LargeResultTools) }` | 1 match |
| snippet | `RoslynSentinel.Tests.Harness/ToolSurfaceParityTests.cs`: `"planstep-default-include",` | 1 match |
| snippet | `RoslynSentinel.Tests.Tools.Basic/BatteryTwentyTests.cs`: `typeof(WorkspaceReadNavigationTools).GetMethods()` | 1 match |
| snippet | `RoslynSentinel.Tests.Server/McpToolSearchToolTests.cs`: `_ = typeof(WorkspaceTools).Assembly;` | 1 match |
| snippet | `RoslynSentinel.Tests.Services.Basic/CallableToolHintTests.cs`: `System.Reflection.Assembly.Load("RoslynSentinel.Tools.Basic");` | 1 match |
| snippet | `RoslynSentinel.Tests.Ratchets/ErrorPolicyKindRatchetTests.cs`: `"RoslynSentinel.Tools.Basic", "RoslynSentinel.Services.Core",` | 1 match |
| snippet | `RoslynSentinel.Tests.Ratchets/PathComparisonRatchetTests.cs`: `["RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs::c"] = 2,` | 1 match |
| snippet | `RoslynSentinel.Tests.Engines.Basic/OutlineMeasurementTests.cs`: `ReportSize(root, "RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs");` | 1 match |
| snippet | `docs/known-services-namespace-users.txt`: `RoslynSentinel.Engines.Core/Navigation/ImpactAnalyzer.cs` | 1 match |
| snippet | `docs/known-untyped-tool-returns.txt`: `WorkspaceReadNavigationTools.SearchSolutionTool` | 1 match |
| number | `(Get-ChildItem RoslynSentinel.Services.Core -Recurse -Filter *.cs \| Where-Object { $_.FullName -notmatch '\\obj\\' }).Count` | 1 |
| number | `(Get-ChildItem RoslynSentinel.Tools.Core -Recurse -Filter *.cs \| Where-Object { $_.FullName -notmatch '\\obj\\' }).Count` | 8 |
| number | `(Get-ChildItem RoslynSentinel.Services.Basic/Navigation -File).Count` | 13 |
| number | `(Get-ChildItem RoslynSentinel.Services.Basic/Data -File).Count` | 9 |
| number | `(Get-ChildItem RoslynSentinel.Engines.Basic/Data -File).Count` | 0 |
| number | `(Get-Content RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs).Count` | >= 1500 |
| number | `(Select-String -Path RoslynSentinel.Server.Advanced/*.cs,RoslynSentinel.Tests*/*.cs -Pattern 'WorkspaceReadNavigationTools\)\.Assembly').Count` | 0 |
| number | `(Select-String -Path RoslynSentinel.Tests*/*.cs -Pattern 'WorkspaceReadNavigationTools\)\.Assembly').Count` | 0 |
| number | `(Select-String -Path RoslynSentinel.Tests.Tools.Basic/BatteryTwentyTests.cs -Pattern 'WorkspaceReadNavigationTools\.KindListingMaxItems').Count` | 8 |
| number | `(Select-String -Path RoslynSentinel.Common/ToolSurface/Shipped/*.json -Pattern 'WorkspaceReadNavigationTools' -List).Count` | 4 |
| number | `(Get-ChildItem RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs,RoslynSentinel.Tools.Basic/WorkspaceTools.cs,RoslynSentinel.Tools.Basic/ToolServiceCollectionExtensionsBasic.cs,RoslynSentinel.Tests.Tools.Basic/BatteryTwentyTests.cs,RoslynSentinel.Server.Advanced/ToolClassRegistry.cs,RoslynSentinel.Common/ToolSurface/Shipped/claude.json,RoslynSentinel.Common/ToolSurface/Shipped/eval-full.json,RoslynSentinel.Common/ToolSurface/Shipped/workspace.json,RoslynSentinel.Common/ToolSurface/Shipped/workspacereadnav.json,docs/known-untyped-tool-returns.txt,RoslynSentinel.Tests.Server/McpToolsetControlTests.cs,RoslynSentinel.Tests.Harness/ToolSurfaceParityTests.cs).Count` | <= 20 |
| probe | R2 project reference (A2) | rehearsal record |
| probe | R3 `ReplaceSnippet` widen and `MoveType` split (A3, A4) | rehearsal record |
| probe | R4 `MoveFile` engine lift (A5) | rehearsal record |
| probe | R5 `MoveFile` folder move (B1) | rehearsal record |
| probe | R6 `MoveFile` services move (B2) | rehearsal record |
| probe | R7 `CreateFile` and `MoveMember` class split (B4) | rehearsal record |
| probe | R8 `ChangeSignature` on a constructor (B4) | rehearsal record |
| probe | R9, R10 `MoveFile` tool classes and call args (B5) | rehearsal record |
| slice | Step A2: 2 files, 3 edits | within tier D0 |
| slice | Step A3: 2 files, 3 edits | within tier D0 |
| slice | Step A4: 2 files, 1 edits | within tier D0 |
| slice | Step A5: 15 files, 1 operations, 180 call sites, 7 projects, 12 tool calls | within tier S3 |
| slice | Step B1: 9 files, 1 operations, 150 call sites, 6 projects, 10 tool calls | within tier S3 |
| slice | Step B2: 12 files, 2 operations, 250 call sites, 7 projects, 14 tool calls | within tier S3 |
| slice | Step B5: 9 files, 2 operations, 80 call sites, 6 projects, 18 tool calls | within tier S3 |

## Execution rules
Run mode: Batched (orchestrator per batch). Part A is one batch, Part B another; Part B starts only after plan 4 Steps 1-6 are committed.

- **Pins.** Step A1 pins Part A; Step B0 re-pins for Part B (plan 4 moves tests between projects, so Part A's counts do not carry over).
  "No lost coverage" means each later run of a project reports at least the pinned number of passed tests.
- **Overlap.**
  - [plan_tool_tests_to_services.md](closed/plan_tool_tests_to_services.md) edits `using` lines in the same test files as Part B; its Steps 1-6 are
    committed before Step B0.
  - [plan_common_phase6b_operation_context_split.md](plan_common_phase6b_operation_context_split.md) Step 11 moves the unrecoverable-breaker
    attribute to `Tools.Core/CallGuards/` and rewrites `using` lines in `WorkspaceReadNavigationTools.cs`, `WorkspaceTools.cs` and
    `UnrecoverableBreakerPolicyTests.cs` (that plan calls the two plans' files disjoint; for these `using` lines they are not). Do not run it
    in the same window as Steps A6, B4 or B5; whichever goes second re-runs `Verify-PlanAnchors.ps1`.
  - [plan_common_phase6a_independent_moves.md](plan_common_phase6a_independent_moves.md): no file of this plan is named there.
  - `plan_pwm_p3_workspace_kernel_and_lock_api.md` touches `Engines.Core.Workspace`, not these files.
- **Compile gate.** Every `MoveFile` step runs `dryRun: true` first. Files that depend on each other move in one call. On a refusal
  nothing is written: record `errorData.detail` in the tracker; a fix the step names is applied, anything else is a RESCOPE. A write is
  undoable with `UndoChange`.
- **Build and tests.** One `Build`/`RunTest` at a time (the dispatcher runs them, never an implementer). 0 errors before every commit.
  Per step: the runs named in its "Done when"; `Tests.Tools.Basic` is always the whole project, `suite: fast`. A step that changes a tool
  class name, a registry list or a toolset file (B4, B5) also runs the CLAUDE.md "tool-visible" set (`Tests.Server`:
  `FullyQualifiedName~SchemaBudget|FullyQualifiedName~ArchitectureDocFreshness|TestCategory=Ratchet`; `Tests.Harness`:
  `ToolSurface|ToolsetSurfaceParity|ToolManifest`; `Tests.ModelEval`: `EvalToolSurfaceParity|EvalToolsetParity`), regenerating goldens with
  `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` and docs with `scripts/Generate-ArchitectureMap.ps1`. No solution-wide run.
- **No skeleton.** The plan adds no new interdependent code (moved classes plus one small tool class, `SearchTools`), so there is no
  contract-skeleton step and no `NotImplementedException` stub to search for at the end (Step B8 still searches).
- **Defaults for every step:** the lower-risk option on a tie; a baseline line changes by renaming the moved name only, never by adding a
  line; behaviour the step does not specify is a RESCOPE, not an extra; a `// TODO:` plus one `docs/current/INBOX.md` line (made by the
  dispatcher) for anything deferred.
- **Sizing table** (limits from `.claude/implementer-tiers.json`; the lane's current tier is S3 for sweeps, D1 for depth):

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| A1 | 0 | 0 | 0 | 0 | none (plain calls) | dispatcher |
| A2 | 2 | 3 | 0 | 2 | D0 | implementer |
| A3 | 2 | 3 | 0 | 1 | D0 | implementer |
| A4 | 2 | 1 | 1 | 1 | D0 | implementer |
| A5 | 15 | 1 | 180 | 7 | S3 | implementer-sweep |
| A6 | 19 | about 30 | 25 | 7 | none (senior) | implementer-senior |
| B0 | 0 | 0 | 0 | 0 | none (plain calls) | dispatcher |
| B1 | 9 | 0 | 150 | 6 | S3 | implementer-sweep |
| B2 | 12 | 3 | 250 | 7 | S3 | implementer-sweep |
| B3 | 0 | 0 | 0 | 0 | none (read only) | dispatcher |
| B4 | 13 | about 25 | about 25 | 5 | none (senior) | implementer-senior |
| B5 | 9 | 3 | 80 | 6 | S3 | implementer-sweep |
| B6 | 4 | 6 | 0 | 2 | none (test, docs) | test-writer, implementer, dispatcher |
| B7 | 2 | 2 | 0 | 2 | D0 | dispatcher, implementer |
| B8 | 0 | 0 | 0 | 0 | none | dispatcher |

## Steps

### Part A - baseline and enabling lifts (runnable now; every step is text-neutral)

### Step A1 - Pin the Part A baseline
- Files: none changed.
- Depends on: none
- Effect: text-neutral (no write).
- Change: (1) `scripts/Verify-PlanAnchors.ps1 -Plan <this plan>` exits 0. (2) `McpToolsetControl(reason: "...", names: ["MoveType"], enabled: true)`
  for Step A4. (3) Record the `git` HEAD hash and the `RunTest(scope: project, suite: fast)` pass counts of `Tests.Services.Basic`,
  `Tests.Tools.Basic`, `Tests.Engines.Basic`, `Tests.Engines.Core`, `Tests.Ratchets`, `Tests.Server`. No probe is left to run: the routes are in
  the rehearsal record.
- Done when: the tracker holds the HEAD hash and the six counts, and the anchors pass.
- Defaults: a failing baseline test is reported as new (baseline is 0 failures) and the plan stops until it is explained.
- Lane: dispatcher (plain calls, no edit). Effort: S

### Step A2 - `Services.Core` project setup; the ratchet covers both Core projects
- Files: `RoslynSentinel.Services.Core/RoslynSentinel.Services.Core.csproj`, `RoslynSentinel.Tests.Ratchets/FlavorReferenceRatchetTests.cs`
- Depends on: A1
- Effect: text-neutral.
- Change: (1) `Edit` the csproj (a project file is not C#): add
  `<ProjectReference Include="..\RoslynSentinel.Engines.Core\RoslynSentinel.Engines.Core.csproj" />` beside the `Common` reference
  (`Engines.Core` references only `Common`, so there is no cycle), and a new `ItemGroup` with
  `<InternalsVisibleTo Include="RoslynSentinel.Tests.Services.Basic" />` and `<InternalsVisibleTo Include="RoslynSentinel.Tests.Tools.Basic" />`
  (needed by Step B2, R6). (2) `ReplaceSnippet` in `FlavorReferenceRatchetTests.cs`: in the `Projects` array add
  `"RoslynSentinel.Services.Core",` and `"RoslynSentinel.Tools.Core",` after `"RoslynSentinel.Engines.BuildTest",`; update the comment above the
  class ("... and Engines.BuildTest" -> "... Engines.BuildTest and the two Core projects").
- Done when: `LoadSolution(forceReload: true)` of the same solution, `Build` 0 errors; `RunTest(Tests.Ratchets, filter: FullyQualifiedName~FlavorReferenceRatchetTests)` passes.
- Defaults: no other reference or grant is added here.
- Lane: implementer. Pairs with: Step A6 (disjoint files; the dispatcher builds). Effort: S
- Done: 788d8dd283aed839410e07e98531332d37247e7c

### Step A3 - Widen the internals the Navigation set shares with `Services.Basic`
- Files: `RoslynSentinel.Services.Basic/FileEdits/MemberSourcePaging.cs`, `RoslynSentinel.Services.Basic/Navigation/EnclosingMemberResolver.cs`
- Depends on: A1
- Effect: text-neutral (accessibility only).
- Change: one `ReplaceSnippet(batchEdits)` with three items: `internal static class MemberSourcePaging` -> `public static class MemberSourcePaging`;
  `internal static class EnclosingMemberResolver` -> `public static class EnclosingMemberResolver`;
  `internal static string? GetEnclosingMemberName(SyntaxNode root, int position)` -> `public static string? GetEnclosingMemberName(SyntaxNode root, int position)`.
  This is the whole list (R6); the other internals in the move set are used by tests only and stay internal.
- Done when: `Build` 0 errors.
- Defaults: if Step B2's dry run later names another member used by a non-test project, widen that member the same way and re-run.
- Lane: implementer. Pairs with: Step A4. Effort: S
- Done: 5436d40b75e8851e82c593ca50379a4cf442c5e2

### Step A4 - Split `MemberSourceViewResult` out of `ViewResults.cs`
- Files: `RoslynSentinel.Engines.Basic/ViewResults.cs`, `RoslynSentinel.Engines.Basic/MemberSourceViewResult.cs` (new)
- Depends on: A1
- Effect: text-neutral.
- Change: `MoveType(filePath: "RoslynSentinel.Engines.Basic/ViewResults.cs", typeName: "MemberSourceViewResult", destination: "ownFile")`
  (tool enabled in A1; same folder and namespace). The other records in `ViewResults.cs` stay: `UsingDirectiveViewResult`,
  `MethodSignatureViewResult` and `ConstructorParameterViewResult` depend on `Engines.Basic` types.
- Done when: `Build` 0 errors; `MemberSourceViewResult.cs` exists and `ViewResults.cs` no longer declares it.
- Defaults: a doc comment travels with its type; `MemberViewResult` stays (it is not needed by the Navigation set).
- Lane: implementer. Pairs with: Step A3. Effort: S
- Done: f9748f17742c88e758f0ced891af33f1198eef3f

### Step A5 - Lift the `Engines.Basic` navigation types to `Engines.Core`
- Files: 15 moved files (list below); users are rewritten by the tool (67 changed files in R4); `docs/known-services-namespace-users.txt`.
- Depends on: A1, A4
- Effect: text-neutral (namespace `RoslynSentinel.Engines.Basic` / `.Basic.Data` becomes `RoslynSentinel.Engines.Core.Navigation`).
- Change: one `MoveFile(namespaceHandling: "update", moves: [...])`, destination folder `RoslynSentinel.Engines.Core/Navigation/` for each of:
  `Engines.Basic/ImpactAnalyzer.cs`, `ConstructionSiteFinder.cs`, `SkippedCallSite.cs`, `MemberSourceViewResult.cs`, `OutlineWalker.cs`,
  `OutlineGrouper.cs`, `OutlineKinds.cs`, `OutlineDeclaration.cs`, `SymbolSearchResult.cs`, `TypeMembersResult.cs`, and from `Engines.Basic/Data/`:
  `ImpactReport.cs`, `ReferenceInfo.cs`, `ProjectDependencyReport.cs`, `OutlineItem.cs`, `OutlineTypeItem.cs`. Then `Edit` the baseline line
  `RoslynSentinel.Engines.Basic/ImpactAnalyzer.cs` in `docs/known-services-namespace-users.txt` to
  `RoslynSentinel.Engines.Core/Navigation/ImpactAnalyzer.cs` (same line count; `LayeringRatchetTests` fails without it, R11).
- Done when: `Build` 0 errors; `RunTest`: `Tests.Engines.Basic`, `Tests.Engines.Core`, `Tests.Services.Basic` and `Tests.Ratchets` at the Step A1 counts;
  `Search(mode: text, query: "namespace RoslynSentinel.Engines.Basic.Data")` returns no hit.
- Defaults: a refusal is handled by the compile-gate rule; an empty `Engines.Basic/Data` folder left behind is reported, not deleted by hand.
  Tests of the lifted types stay in `Tests.Engines.Basic` (INBOX line: move them to `Tests.Engines.Core`). The stale namespace mentions the tool
  reports in `docs/current/references/reference_common_family_map.md` are updated in Step B6.
- Lane: implementer-sweep, `MoveFile` (one operation). Effort: M
- Done: a8b053011ba02ca1ab1952c553e6c83a1539f7b4

### Step A6 - One tool-assembly list, and `Tools.Core` in the lists that keep their own
- Files: `RoslynSentinel.Server.Advanced/DeclaredToolCatalog.cs`, `RoslynSentinel.Common/ToolSignatureCatalogReflection.cs`; `Tests.Server`:
  `ArchitectureDocGenerator.cs`, `ErrorPolicyIntentTableTests.cs`, `ToolHintRatchetTests.cs`, `GitToolNameRatchetTests.cs`,
  `ToolEnvelopeReturnRatchetTests.cs`, `ToolReturnShapeRatchetTests.cs`, `McpToolsetControlTests.cs`, `SentinelToolFactoryParityTests.cs`,
  `StartupToolsetRestoreTests.cs`, `ClaudeLeanModeTests.cs`, `UnrecoverableBreakerPolicyTests.cs`, `CallArgsCatalogTests.cs`,
  `McpToolSearchToolTests.cs`; `Tests.ModelEval/ChainEvalToolSurfaceLeanTests.cs`; `Tests.Services.Basic/CallableToolHintTests.cs`;
  `Tests.Tools.Basic/ToolClassRegistrationTests.cs`; `Tests.Ratchets/ErrorPolicyKindRatchetTests.cs`
- Depends on: A1
- Effect: text-neutral while `Tools.Core` declares no tool class. Must land before Step B5 (R11).
- Change (write the two new references fully qualified as shown; most target files have no `using` for them, and `ChainEvalToolSurfaceLeanTests`
  also needs `RoslynSentinel.Tools.Basic.WorkspaceTools` in full):
  1. `DeclaredToolCatalog`: add `public static IReadOnlyList<Assembly> ToolAssemblies => LoadToolAssemblies();`; add `typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly`
     to `LoadToolAssemblies`; make `IsBasic` true for it; replace both `typeof(WorkspaceReadNavigationTools).Assembly` anchors by
     `typeof(WorkspaceTools).Assembly`; replace the "declares no tool class" comment by one saying the assembly is listed and counts as Basic.
  2. Lists equal to the catalog's set read `RoslynSentinel.Server.Advanced.DeclaredToolCatalog.ToolAssemblies` instead: `ArchitectureDocGenerator` (both arrays with their
     `try` blocks), `ErrorPolicyIntentTableTests.DeclaredTools`, `ToolHintRatchetTests` (both blocks of `Assembly.Load` calls become
     `_ = RoslynSentinel.Server.Advanced.DeclaredToolCatalog.ToolAssemblies;`), `GitToolNameRatchetTests.RegisteredToolNames` (same), `ToolEnvelopeReturnRatchetTests` and
     `ToolReturnShapeRatchetTests` (remove `ToolAssemblyNames`; `LoadedToolTypes` loops over the assemblies).
  3. Lists that keep their own content: `McpToolsetControlTests`, `SentinelToolFactoryParityTests`, `StartupToolsetRestoreTests`,
     `ClaudeLeanModeTests`, `ChainEvalToolSurfaceLeanTests`: replace the `WorkspaceReadNavigationTools` anchor by `WorkspaceTools` and add
     `typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly`. `UnrecoverableBreakerPolicyTests.SetUp`: replace that anchor line by `_ = typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly;`.
     `ToolSignatureCatalogReflection.LoadToolAssemblies` and `CallArgsCatalogTests` (the name array and `ToolAssemblies()`): add
     `RoslynSentinel.Tools.Core`. `CallableToolHintTests`: add a second `System.Reflection.Assembly.Load("RoslynSentinel.Tools.Core");`.
     `McpToolSearchToolTests.EveryToolName_IsDeclaredByExactlyOneClass`: add `_ = typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly;` (it scans loaded assemblies only).
     `ToolClassRegistrationTests.ToolClasses`: concatenate `typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly.GetTypes()`.
     `ErrorPolicyKindRatchetTests.ScannedProjects`: add `"RoslynSentinel.Tools.Core"` (throw sites move there in B5 and the floor counts them).
  One `ReplaceSnippet(batchEdits: [...])` per project (at most 20 edits per call); copy each context from a `ReadFile` result.
- Done when: `Build` 0 errors; `RunTest`: `Tests.Server`, `Tests.Ratchets`, `Tests.Services.Basic`, `Tests.Tools.Basic` at the Step A1 counts, and
  `Tests.ModelEval` filter `FullyQualifiedName~ChainEvalToolSurfaceLeanTests` passes. If `ArchitectureDocFreshnessTests` fails on an added
  `Tools.Core` section, run `scripts/Generate-ArchitectureMap.ps1` and commit `docs/generated` with the step.
- Defaults: a site that names `Tools.Basic` for another reason (for example a `projectName:` argument) is left alone; if a list cannot take the
  change without scanning more or less than before (beyond `Tools.Core`), report it instead of editing.
- Lane: implementer-senior (several different edit patterns across 19 files). Pairs with: Step A2. Effort: M
- Done: 0b39161609b59f9c3b8c72211fb19438f981d22f

### Part B - the moves (runnable after plan 4 Steps 1-6 land)

### Step B0 - Re-pin anchors and baseline
- Files: none changed.
- Depends on: A2, A3, A4, A5, A6, and plan 4 Steps 1-6 committed
- Effect: text-neutral.
- Change: run `Verify-PlanAnchors.ps1` (Part A rows now fail where Part A changed them; update those rows), then record HEAD and the six pass
  counts of Step A1's list again. Add any other test project plan 4 moved navigation tests into. Then `Search` the test projects for scans of
  `Tools.Basic` added since this plan was written (`typeof(...).Assembly` or the string `RoslynSentinel.Tools.Basic`), for example plan 4's
  `ToolServiceFactoryCoverageTests`; list each in the tracker as input of Step B5.
- Done when: the tracker holds the new HEAD and counts; no anchor differs without a note.
- Defaults: a fixture plan 4 moved is followed to its new project; a count is compared per project.
- Lane: dispatcher. Effort: S
- Re-pin (2026-12-21, HEAD adb1c3795, suite fast, 0 failed; passed/skipped): Tests.Services.Basic 1980/0, Tests.Tools.Basic 242/0,
  Tests.Engines.Basic 1987/1, Tests.Engines.Core 392/0, Tests.Ratchets 139/1, Tests.Server 1935/35, Tests.Services.Advanced 207/0 (added:
  plan 4 moved `BatteryTwentyTwoTests` there). Anchors: every MISS/CHANGED row was Part A's own effect except the three `refs` counts,
  which the test moves and the service retarget changed (46->52, 66->80, 32->21); rows updated.
- Re-pin scan (input of B5): tool-class enumerations of `Tools.Basic` are `ToolServiceFactoryCoverageTests` (Tools.Basic; B5 item 5) and
  `ToolClassRegistrationTests` (already includes `Tools.Core`, A6); `ToolsBasicProjectContentTests` scans type names, not tool classes,
  and is left alone. `WorkspaceServiceSetFactory` (plan codemod) builds no navigation tool class, so B4's constructor change does not reach it.
- Done: ec9fd79ee428a13de2bcfcf21bee021a9e594697

### Step B1 - `Services.Basic/Data` moves to `Services.Core/Data`
- Files: the nine files of `RoslynSentinel.Services.Basic/Data` (`FileOutlineResult`, `ProjectFilesAndDependencies`, `ProjectInfoEntry`,
  `SolutionItemFile`, `SolutionItemsAllResult`, `SolutionSymbolEntry`, `SymbolListResult`, `TextSearchMatch`, `TextSearchResult`) and their users.
- Depends on: B0
- Effect: text-neutral (namespace `RoslynSentinel.Services.Basic.Data` becomes `RoslynSentinel.Services.Core.Data`).
- Change: `MoveFile(moves: [{sourcePath: "RoslynSentinel.Services.Basic/Data", destinationPath: "RoslynSentinel.Services.Core/Data"}],
  namespaceHandling: "update")`, with `addProjectReferences` and `addInternalsVisibleTo` left false. No reference and no grant is needed (R5).
- Done when: `Build` 0 errors; `RunTest`: `Tests.Services.Basic`, `Tests.Tools.Basic` and `Tests.Ratchets` at the Step B0 counts.
- Defaults: if the dry run now asks for a grant for a test project, `Edit` that one `InternalsVisibleTo` line into `Services.Core.csproj` and
  re-run; for a non-test project, widen the named member first (Step A3 rule).
- Lane: implementer-sweep, `MoveFile` (one operation). Effort: M
- Done: d6b6cc3dc80323eb2578fbb9e558818c557cad3f

### Step B2 - The Navigation services move to `Services.Core/Navigation`
- Files: 10 moved files: `Services.Basic/Navigation/` `EnclosingMemberResolver.cs`, `SearchGlob.cs`, `SearchRetryProbe.cs`,
  `SearchRelationshipResults.cs`, `SymbolNavigationService.cs`, `SymbolRelationshipsResult.cs`, `TypeInfoResult.cs`,
  `WorkspaceReadNavigationService.cs`, `ZeroHitEvidence.cs`, and `Services.Basic/FileEdits/MemberSourcePaging.cs`; users are rewritten by the
  tool; plus `RoslynSentinel.Tests.Ratchets/PathComparisonRatchetTests.cs` and `RoslynSentinel.Tests.Engines.Basic/OutlineMeasurementTests.cs`.
- Depends on: B1
- Effect: text-neutral (namespace `RoslynSentinel.Services.Basic.Navigation` and `.FileEdits` becomes `RoslynSentinel.Services.Core.Navigation`).
- Change: (1) one `MoveFile(namespaceHandling: "update", moves: [...])` into `RoslynSentinel.Services.Core/Navigation/`. `SearchService`,
  `SymbolRelationshipService`, `MemberCallSitesHint` and `EnvelopePageResult` stay. (2) `ReplaceSnippet`: in `PathComparisonRatchetTests.Baseline`
  rename the key `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs::c` to
  `RoslynSentinel.Services.Core/Navigation/WorkspaceReadNavigationService.cs::c` (value 2 unchanged), and the same path string in
  `OutlineMeasurementTests.Report_RealFileSizesAndWalkTime` (no `::c`). (3) `ReplaceSnippet`: `// TODO: no user found; remove or use` above
  `EnvelopePageResult`, and in `ToolServiceCollectionExtensionsBasic` above the first moved `TryAddSingleton` line:
  `// TODO: a Services.Core registration extension should register the moved services`.
- Done when: `Build` 0 errors; `RunTest`: `Tests.Services.Basic`, `Tests.Tools.Basic`, `Tests.Server` (filter
  `DependencyInjectionTests|McpToolsetControlTests`) and `Tests.Ratchets` at the Step B0 counts;
  `Search(mode: text, query: "using RoslynSentinel.Engines.Basic", fileGlob: "RoslynSentinel.Services.Core/**/*.cs")` returns no hit.
- Defaults: a refusal writes nothing. For an ambiguous name (`CS0104`, or a partially qualified `Navigation.X`), first qualify the named site
  with a `ReplaceSnippet` (its own compile-green edit), then re-run the dry run. For `CS0122` from a test project, add its
  `InternalsVisibleTo` line by `Edit`; from a non-test project, widen the named member.
- Lane: implementer-sweep (`MoveFile`, then three snippet edits). Effort: M
- Done: d30951c09acc9a2f823806c13f7a269e3ebae7b9

### Step B3 - `Services.Core` project check
- Files: none edited (read only), unless a grant proves unused.
- Depends on: B2
- Effect: text-neutral.
- Change: read `Services.Core.csproj`: exactly the `Common` and `Engines.Core` references and the two `InternalsVisibleTo` lines. Both grants
  were needed in R6. To test whether a grant is used: remove its line, `LoadSolution(forceReload: true)`, `Build(level: quickBuild)`; errors
  mean it is used (restore it), 0 errors means leave it removed.
- Done when: `RunTest(Tests.Ratchets, suite: fast)` passes and the project file matches.
- Defaults: nothing is added.
- Lane: dispatcher (it runs `Build`). Effort: S
- Result (2026-12-21): the `Tests.Services.Basic` grant is used (6 errors without it); the `Tests.Tools.Basic` grant became unused after
  the test moves and is removed (full build 0 errors, `Tests.Tools.Basic` 242 passed without it).
- Done: 7a6e75e4d293ffb3e776dff0e4468f7eb482a892

### Step B4 - The `Search` tool gets its own class
- Files (13): `RoslynSentinel.Tools.Basic/SearchTools.cs` (new), `WorkspaceReadNavigationTools.cs`, `WorkspaceTools.cs`,
  `ToolServiceCollectionExtensionsBasic.cs`, `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs`, the four shipped toolset files under
  `RoslynSentinel.Common/ToolSurface/Shipped/` (`claude.json`, `eval-full.json`, `workspace.json`, `workspacereadnav.json`),
  `docs/known-untyped-tool-returns.txt`, `Tests.Server/McpToolsetControlTests.cs`, `Tests.Harness/ToolSurfaceParityTests.cs`,
  `Tests.Tools.Basic/BatteryTwentyTests.cs`
- Depends on: B2
- Effect: behaviour-changing, wire-visible only in class names: `McpToolSearch.className` for `Search`, `McpServerStatus` class counts, toolset
  class lists and generated docs. Tool name, schema and result unchanged.
- Change, in this order (rehearsed, R7 and R8):
  1. `CreateFile` `RoslynSentinel.Tools.Basic/SearchTools.cs`: the `using` lines of `WorkspaceReadNavigationTools.cs` it needs, a doc comment,
     `[McpServerToolType] public class SearchTools` with `private readonly SearchService _search;` and
     `public SearchTools(SearchService search) { _search = search; }`.
  2. `ReplaceSnippet(batchEdits)` in `WorkspaceTools.cs`: add the field `private readonly SearchTools _searchTools;`; replace
     `_readNavTools = new WorkspaceReadNavigationTools(readNav, new SearchService(...),` by `var search = new SearchService(...);`
     `_searchTools = new SearchTools(search);` `_readNavTools = new WorkspaceReadNavigationTools(readNav, search,`.
  3. `MoveMember(sourceFilePath: "RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs", sourceClassName: "WorkspaceReadNavigationTools",
     memberNames: ["SearchSolutionTool", "KindListingMaxItems"], targetClassName: "SearchTools", fieldMap: {"_search": "_search"},
     callSiteFixups: {"*": "_searchTools"})`.
  4. `ReplaceSnippet`: remove the field `private readonly SearchService _search;` and the line `_search = search;`; update the class doc
     comment (it no longer lists `Search`).
  5. `ChangeSignature(filePath: ".../WorkspaceReadNavigationTools.cs", methodName: "WorkspaceReadNavigationTools",
     parameters: [{originalIndex: 0}, {originalIndex: 2}])`. It updates `WorkspaceTools`. The now-unused `using` is removed in Step B5.
  6. `ReplaceSnippet` in `BatteryTwentyTests.SearchTool_DescriptionStatesTheKindListingCap`:
     `typeof(WorkspaceReadNavigationTools).GetMethods()` -> `typeof(SearchTools).GetMethods()` and the comment above it (`MoveMember` leaves it).
  7. `ToolServiceCollectionExtensionsBasic`: add `services.TryAddSingleton<SearchTools>();` after the `WorkspaceReadNavigationTools` line.
  8. `ToolClassRegistry`: add `"SearchTools"` after each of the five `"WorkspaceReadNavigationTools"` entries (`ClaudeLeanToolClasses`,
     `ClaudeLeanOnDemandToolClasses`, `Workspace`, `Claude`, and `WorkspaceReadNav`); add `SearchTools` beside it in the four toolset files.
  9. `docs/known-untyped-tool-returns.txt`: rename `WorkspaceReadNavigationTools.SearchSolutionTool` to `SearchTools.SearchSolutionTool`.
  10. `McpToolsetControlTests.WorkspaceTools_AndReadNavigationTools_ResolveFromTheContainer_AndSearchIsDeclaredOnce`: assert
      `SearchTools` resolves, add `typeof(SearchTools)` to the `declared` array, and expect `nameof(SearchTools)` for `Search` (the other four
      names stay on `WorkspaceReadNavigationTools`).
  11. `ToolSurfaceParityTests.Cases`, case `planstep-default-include`: add `SearchTools` to the `--include-tools` argv. Without it,
      regenerating goldens would silently drop `Search` from that golden.
  12. Regenerate goldens and docs (Execution rules).
- Done when: `Build` 0 errors; `Tests.Tools.Basic` at the Step B0 count; the tool-visible set passes after regeneration, and the golden diff
  removes no tool from any case; on a fresh instance (`LaunchTestInstance`, `reference_live_server_freshness.md`)
  `McpToolSearch(mode: showList, nameFilter: "Search")` lists `Search` on `SearchTools`, active in `claude-lean`.
- Defaults: if `MoveMember` refuses in step 3, move the two members with `Member(operation: addMember)` on `SearchTools` and
  `Member(operation: remove)` on the source, then one `ReplaceSnippet` batch for the nine references (one in `WorkspaceTools`, eight test
  lines), and report `TOOL-GAP:`. If more than 20 files need a hand or tool edit (goldens and `docs/generated` do not count), stop and report.
- Lane: implementer-senior (several tools, one class split). Effort: M
- Done: cfdf0d887288c919b97ed00b00813655ea34287c

### Step B5 - The navigation tool classes and call args move to `Tools.Core`
- Files: `RoslynSentinel.Tools.Core/RoslynSentinel.Tools.Core.csproj`; `RoslynSentinel.Tools.Basic/SymbolNavigationTools.cs`,
  `WorkspaceReadNavigationTools.cs`, `GetFileOutlineCallArgs.cs`, `GetMethodSourceCallArgs.cs`, `GetOperationDetailCallArgs.cs`,
  `ListAllCallArgs.cs`; `Tests.Tools.Basic/ToolServiceFactoryCoverageTests.cs` (added by plan 4 Step 3); users rewritten by the tool (`Rendering`,
  `Server.Advanced`, `WorkspaceTools`, tests)
- Depends on: B4, A6
- Effect: text-neutral (class names unchanged; assembly and namespaces change: `RoslynSentinel.Tools.Core`, `RoslynSentinel.Tools.Core.CallArgs`).
- Change, in this order (rehearsed, R9 and R10): (1) `Edit` `Tools.Core.csproj`: add an `ItemGroup` with
  `<Using Include="ModelContextProtocol.Protocol" />` and `<Using Include="ModelContextProtocol.Server" />` (as `Tools.Basic.csproj` has),
  then `LoadSolution(forceReload: true)`. (2) `UsingDirective(operation: remove, namespaceName: "RoslynSentinel.Services.Basic.Navigation",
  filePath: "RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs")`. (3) `MoveFile(namespaceHandling: "update", moves:
  [SymbolNavigationTools.cs, WorkspaceReadNavigationTools.cs -> RoslynSentinel.Tools.Core/])`. (4) `MoveFile(namespaceHandling: "update",
  moves: [the four CallArgs files -> RoslynSentinel.Tools.Core/CallArgs/])` (one namespace per call). `Tools.Core` needs no new reference.
  (5) `ReplaceSnippet` in `ToolServiceFactoryCoverageTests.EveryBasicToolServiceIsConstructible`: add the types of
  `typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly` to the tool classes it enumerates, plus any other scan of `Tools.Basic` Step B0 listed.
  It is one test, so its pass count cannot show a lost service type.
- Done when: `Build` 0 errors; the tool-visible set passes; `Tests.Tools.Basic` at the Step B0 count;
  `McpToolSearch(mode: showList, nameFilter: "LocateSymbol")` on a fresh instance shows `SymbolNavigationTools` active; the coverage test's
  scan includes `SymbolNavigationTools` and `WorkspaceReadNavigationTools`.
- Defaults: a test that enumerated `Tools.Basic` for tool classes and now misses these is fixed by a Step A6 style `typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly`
  addition, not by a new list.
- Lane: implementer-sweep (`MoveFile`, two calls, after two preparatory edits). Effort: M
- Done: fae658957886edb1705a154005d53446ca28d0a1

### Step B6 - Test for the new home, docs and generated files
- Files: `RoslynSentinel.Tests.Server/DeclaredToolCatalogTests.cs`, `docs/current/references/reference_architecture_map.md`,
  `docs/current/references/reference_common_family_map.md`, `docs/generated/*` (generated)
- Depends on: B5
- Effect: text-neutral (tests, docs).
- Change: (1) `test-writer`: add `DeclaredToolCatalogTests.ToolsCoreToolClasses_AreBasicTypes` (test table). (2) `implementer`: update the
  architecture map: the `Services` row (`Services.Core` now holds the navigation services, its `Data` and result types, and references
  `Common` and `Engines.Core`), the `Tools` row (`Tools.Core` declares the navigation tool classes; "declares no tool" is removed), the
  `Engines.Core` row (the lifted outline and impact files), and the `Engines.Basic.Data` mention in the family map. (3) The dispatcher runs
  `scripts/Generate-ArchitectureMap.ps1` and updates the roadmap Phase 5.5 Progress row and `docs/current/TODO.md`.
- Done when: `Build` 0 errors; `RunTest(Tests.Server, filter: FullyQualifiedName~DeclaredToolCatalogTests|FullyQualifiedName~ArchitectureDocFreshnessTests)` passes.
- Defaults: wording in the map follows the existing row style (no new section).
- Lane: test-writer (test), implementer (map), dispatcher (script, roadmap, TODO). Effort: S
- Done: c0a118be0e333d4850a8eb8fd79fe2f9b858b14c (`docs/current/TODO.md` left to the main session)

### Step B7 - Workspace-management slice: outline and measurement only
- Files: `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs`, `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`
  (one `// TODO:` marker each).
- Depends on: B5
- Effect: text-neutral.
- Change: `MoveFile(dryRun: true)` the three whole `ProjectAdmin` files that have no `Engines.Basic` use (`LoadSolutionResult.cs`,
  `SolutionItemsHint.cs`, `WorkspaceHealthMiscService.cs`, which uses `Engines.BuildTest`) into `Services.Core/WorkspaceManagement/` and record
  the result; list the members of `WorkspaceProjectManagementService` by area from `GetFileOutline` (load/list/restore group:
  `ListSolutionItems`, `ListWorkspaceSolutions`, `LoadSolution` and the restore helpers; project-edit group: `CreateProject`,
  `SplitProjectByFolder`, `DeleteUnusedSymbol`, `DescribeMissingParameterAsync`); on the tool side name the `WorkspaceTools` methods
  (`ListSolutionItemsTool`, `ListWorkspaceSolutionsTool`, `LoadSolutionTool`, `GetWorkspaceHealthTool`, `ListProjectFrameworkTargetsTool`).
  Add each marker with `ReplaceSnippet` (replace the class declaration line by the comment plus that line; `Member` cannot add a bare comment):
  `// TODO: workspace-management slice into Services.Core/Tools.Core (needs a split of WorkspaceProjectManagementService; plan_services_core_tools_core_navigation Step B7)`.
  The dispatcher adds the `docs/current/INBOX.md` line and a roadmap note. No design here.
- Done when: the dry-run result and the member lists are in the tracker; `Search(mode: text, query: "workspace-management slice into Services.Core")` returns 2 hits.
- Defaults: no code moves; the follow-up is a plan-design session (effort DS) when the owner asks for it.
- Lane: dispatcher (measure), implementer (two markers). Effort: S
- Done: d0d2850a32fa3b5ca31fc8ab6d2c0c593f5afa5f
- Measured (2026-12-21, `MoveFile` dry runs into `Services.Core/WorkspaceManagement/`, nothing written):
  - `LoadSolutionResult.cs` and `SolutionItemsHint.cs` alone: clean (9 files rewritten, 25 references, no new project reference).
  - with `WorkspaceHealthMiscService.cs`: refused. `Services.Core` would need a reference to `Engines.BuildTest`, and the file calls
    `Services.Basic.BuildTest.WorkspaceBuildTestService` (a reference there would close a project cycle), so it cannot move before that call is moved or inverted.
- Members of `WorkspaceProjectManagementService` (983-line file): load/list/restore: `ListSolutionItems`, `SourceFilesOf`,
  `ListWorkspaceSolutions`, `IsAlreadyLoadedPath`, `LoadSolution`, `ListProjectFrameworkTargets` and the restore helpers (`BuildPostLoadHint`,
  `FindUnrestoredProjects`, `BuildUnrestoredHint`, `AnalyzeRestoreState`, `FindUnadvisedUnrestoredProjects`, `RestoreBeforeLoadAsync`,
  `RunRestoreAsync`, `ResolveSolutionPathForRestore`, `DescribeRestoreResult`, `BuildStillUnrestoredFindings`, `SearchDirectoryFor`, the
  `Read*` and `Find*Mismatch` readers); project-edit: `CreateProject`, `SplitProjectByFolder`, `DeleteUnusedSymbol`, `DescribeMissingParameterAsync`.
- Tool side (`WorkspaceTools`): `ListSolutionItemsTool`, `ListWorkspaceSolutionsTool`, `LoadSolutionTool`, `GetWorkspaceHealthTool`,
  `ListProjectFrameworkTargetsTool`.

### Step B8 - Close: stubs, full area runs, roadmap
- Files: none changed (record only).
- Depends on: B3, B6, B7
- Effect: text-neutral.
- Change: `Search(mode: text, query: "NotImplementedException", fileGlob: "RoslynSentinel.Services.Core/**/*.cs")` and the same for
  `RoslynSentinel.Tools.Core` and `RoslynSentinel.Engines.Core/Navigation` (no stub may exist); `scripts/build.ps1 -Flavor Solution` (flavor
  layering check) and compare warnings with `docs/known-build-warnings.*.txt`; `RunTest(scope: project, suite: fast)` for the projects of
  Step B0; roadmap Phase 5.5 row marked done for the navigation slice with the commit range.
- Done when: no stub hit; the build has 0 errors and no new warning; every run reports 0 failures and at least the Step B0 pass count
  (`Tests.Server` one more, from B6).
- Defaults: a count below the B0 baseline is a lost test and blocks the close.
- Lane: dispatcher. Effort: S
- Result (2026-12-21): no stub hit; Solution build 0 errors, no new warning; 0 failures. Passed/skipped against the B0 pins:
  `Tests.Services.Basic` 1980/0, `Tests.Tools.Basic` 242/0, `Tests.Engines.Basic` 1987/1, `Tests.Engines.Core` 392/0,
  `Tests.Ratchets` 139/1, `Tests.Server` 1936/35 (one more, from B6), `Tests.Services.Advanced` 207/0. The first `Tests.Server` run had one
  stale assertion (four tool assemblies, now five with `Tools.Core`), fixed in the step commit.
- Done: 7b67d7fc73da268e76116e93c3c3e796d6b78a21

## Test table
Existing tests carry the behaviour (the plan is text-neutral); rows marked "new" are written by Step B6, "extended" ones change in the step
named. Assertions are on structured values (counts, types, project references), not text.

| Test (class.method) | Layer | Behaviour covered | Fixture | Asserts and pass criterion |
| --- | --- | --- | --- | --- |
| `FlavorReferenceRatchetTests.FlavorProjects_DoNotProjectReferenceBasicProjects` (extended, A2) | ratchet | `Services.Core` and `Tools.Core` have no `*.Basic` `ProjectReference` | csproj XML, no workspace | offenders list empty |
| `FlavorReferenceRatchetTests.FlavorProjects_DoNotGlobalUsingBasicNamespaces` (extended, A2) | ratchet | no `Using` of a Basic namespace in either Core project | csproj XML | offenders list empty |
| `LayeringRatchetTests` (whole fixture, A5), `PathComparisonRatchetTests` (baseline key renamed, B2), `ErrorPolicyKindRatchetTests` (scans `Tools.Core`, A6) | ratchet | the path-keyed and project-keyed baselines follow the moves | source scan | green; baseline line counts unchanged; kind sites at or above the floor |
| `DeclaredToolCatalogTests.EveryToolClassInToolsDlls_IsInTheCatalog` (existing, A6/B5) | tool/server | every `[McpServerToolType]` class in a `Tools.*` dll, including `Tools.Core`, is in the catalog | static `DeclaredToolCatalog.Instance` | no missing class |
| `DeclaredToolCatalogTests.ToolsCoreToolClasses_AreBasicTypes` (new, B6) | tool/server | `SymbolNavigationTools` and `WorkspaceReadNavigationTools` (now in `Tools.Core`) are Basic, not Advanced | static catalog, no host | `BasicTypes` contains both; `AdvancedTypes` contains neither |
| `ToolClassRegistrationTests` (extended, A6) | tool | every tool class in `Tools.Basic` and `Tools.Core` appears in a `ModeToToolClasses` entry (`SearchTools` after B4) | reflection, no host | no unregistered class |
| `McpToolsetControlTests.WorkspaceTools_AndReadNavigationTools_ResolveFromTheContainer_AndSearchIsDeclaredOnce` (updated, B4) | server | the classes resolve from DI; `Search` is declared once, on `SearchTools` | service host (existing) | `Class == nameof(SearchTools)` for `Search` |
| `DependencyInjectionTests.DynamicDiscovery_AllClassesWithToolAttribute_ShouldBeResolvable` (existing, B2/B4/B5) | server | every tool class resolves with its moved services | service host (existing) | all resolvable |
| `ArchitectureDocFreshnessTests` and `TestCategory=Ratchet` set (existing, A6/B4/B5/B6) | server | generated docs and hand-kept lists match the code | existing | green after `Generate-ArchitectureMap.ps1` |
| `ToolSurfaceParityTests` (argv updated, B4), `ToolsetSurfaceParity`/`ToolManifest` (Tests.Harness), `EvalToolSurfaceParity`/`EvalToolsetParity` (Tests.ModelEval) | harness | tool and toolset surfaces unchanged except `Search`'s class; `planstep-default-include` still serves `Search` | golden files | green after `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` once, then plain |
| `Tests.Services.Basic`, whole project (existing, A5/B1/B2) | service | the moved services behave as before | existing in-process fixtures (no heavier fixture added) | at least the pinned passed count |
| `Tests.Tools.Basic`, whole project, `suite: fast` (existing, A6/B2/B4/B5) | tool | tool-level behaviour through the moved classes (`SearchModeTests`, `SearchServiceTests`, `LocateSymbolNotFoundCandidateTests` among them) | existing | at least the pinned passed count |
| `Tests.Engines.Basic` and `Tests.Engines.Core`, whole projects (existing, A5) | engine | the lifted engine types behave as before | existing | at least the pinned passed count |

No test needs a process, a model host or a new heavy fixture. Every behaviour in the Decision log maps to a row: lift (engine and ratchet
rows), project references (flavor ratchet rows), accessibility and moves (service rows), `Search` class split and tool-class moves (catalog,
registration, surface rows), one tool-assembly list (server rows).

## Out of scope
- The workspace-management slice itself (Step B7 only measures): `WorkspaceProjectManagementService` split, `WorkspaceHealthMiscService`, `WorkspaceTools`.
- `SearchService`, `SymbolRelationshipService`, `SymbolRelationshipTools` and `Engines.Analysis` lifts (a later plan, with Phase 6).
- A `Tests.Services.Core` project and moving tests (plan 4, Phase 5.2b); moving the lifted engine types' tests to `Tests.Engines.Core` (INBOX line).
- A `Services.Core`/`Tools.Core` DI registration extension (the registration stays in `Tools.Basic`; `// TODO:` in Step B2).
- Any tool text, schema or wire change.

## Risks and open decisions
No owner decision is open. The move, split and signature routes were rehearsed on a throwaway worktree (rehearsal record); what follows is
what the rehearsal did not cover, and low-likelihood edges.

1. **Not rehearsed.** The plain text edits of Step A6, the DI, registry and toolset edits of Step B4, goldens and doc regeneration, and every
   test project except `Tests.Ratchets`. The rehearsal compiled with `quickBuild` after the moves; the full build and flavor check run at
   Step B8. The source may also have moved on by Part B: every `MoveFile` step dry-runs first and Step B0 re-checks the anchors.
2. **Owner wording "slices 0-1".** Settled 2026-12-20: plan 4 Slice 0 (Steps 1-4) and Slice 1 (Steps 5-6), so Steps 1-6; not open.
3. **`SearchTools` split (Step B4).** Confirmed by the owner. Class-name lists are hand-kept
   ([finding](../findings/finding_hand_kept_tool_classification_lists.md)); the registry and toolset-parity tests fail loudly when one is
   missed, but an argv list in a golden test does not (Step B4 item 11).
4. **Name ambiguity after the move.** `Engines.Core.Navigation` and `Services.Core.Navigation` share a last segment. No ambiguity appeared in
   the rehearsal; Step B2 names the fallback.
5. **Peer plans.** Plan 4 and `plan_common_phase6b_operation_context_split.md` edit some of the same files (Execution rules).
6. **Unused `EnvelopePageResult`, single-user `MemberCallSitesHint`.** Left in `Services.Basic`; `// TODO:` in Step B2. Not worth a decision.
7. **`WorkspaceReadNavigationService` is over the 1500-line guard (about 1620 lines).** It moves whole; splitting it is a later plan (INBOX line
   by the dispatcher).
