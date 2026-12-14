# Plan: Delete the tool-surface code that P1 (JSON toolset files) left behind (P2)

**Status:** IMPLEMENTED 2026-12-14. 8aba540f, 288ca064, 07b1a04f, a86396c1, 5aa3c15f, 24b58cb3, 9007815d, d8420758, dceacfd3, 07ec9f88.

**Part of:** [proposal_json_toolset_definitions.md](../../proposals/proposal_json_toolset_definitions.md), plan P2 of four.

## Problem

P1 ([done plan](plan_json_toolset_definitions.md)) made the tool surface data: a registry of every tool, a
live name filter and JSON toolset files. It kept the old code compiled, partly `[Obsolete]`, for this plan to
delete: `ToolSetName`, `ToolsetCatalog`, `BasicToolClassTypes`, `AdvancedToolClassTypes`, `ToolAllowList`, and the
members that exist only for them. References that remain are mostly tests.

## Decision

Delete them and move the remaining references to names (`ApplyNames`, `ToolsetService.SetEnabled(names)`,
`DeclaredToolCatalog`). Success:

- The listed types and members are gone.
- `Build` has 0 errors and no CS0618 warning names a deleted member.
- Every shipped surface serves the same tools; the golden files are unchanged.
- No test coverage of live behaviour is lost; tests of deleted behaviour go with it.

## Execution rules

Run mode: Batched - 8 steps, several `implementer-senior` slices and deletions across projects. Batches: A (Steps
1-3), B (4-6), C (7-8).

- **Gates.** `Build` 0 errors per step; a red test is new unless Step 1 recorded it. One `Build` or `RunTest` at a
  time; at most two implementing agents at once; the dispatcher builds and runs tests, implementers do not. No
  solution-wide unfiltered test run.
- **Writer slot.** Before any `.cs` edit, `Build`, `RunTest` or commit, ask the orchestrator session (tab "Phase
  4.1e step 8 p1/p2", peer name "Phase 4.1e step 8 orchestrator") for the slot (owner, 2026-12-13).
- **Goldens never regenerate.** Any diff under a `ToolSurfaceGolden` folder is a defect; stop.
- **Order.** Steps 2 and 3 are green against the old code and land first. Member removal refuses while any
  reference exists (tests and doc crefs included, D3), so fix references first.
- **Removed code.** Each deleting commit adds its entry to `docs/current/references/reference_removed_code.md`.
- **Overlap.** `plan_result_envelope_step8_typed_stages.md` (in progress on 2026-12-13) touches `ServiceRegistrationExtensionsBasic.cs`;
  plan 1 ([closed](plan_result_envelope_step8.md)) touched it and `AdminTools.cs`. Line numbers below were
  read at 2f2abd27 and 409967ad; each step re-checks them with `Search`.

| Step | Files | Edits (est.) | Call sites | Projects | Tier limit (files/edits) | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | none | - | - | - | - | dispatcher |
| 2 | 2 | 3 + 4 tests | - | 2 | 3/10 (D1) | implementer, then test-writer |
| 3a | 1 test | ~15 | - | 1 | none set | test-writer |
| 3b | 5 test | ~15 | - | 1 | none set | test-writer |
| 3c | 5 test | ~8 | - | 1 | none set | test-writer |
| 3d | 7 test | ~12 | - | 4 | none set | test-writer |
| 4 | 8 `.cs` production, 2 test, 2 docs | ~30 | ctor 9; snapshot record 4 | 5 | senior | implementer-senior |
| 5 | 8 `.cs` + 3 other | ~12 | - | 4 | senior | implementer-senior |
| 6 | 6 `.cs` + 2 other | ~15 | - | 2 | senior | implementer-senior |
| 7 | Markdown only | - | - | docs | - | main session |
| 8 | none | - | - | - | - | dispatcher |

Pairs: 2 with 3a; 3b with 3c (or 3d). Steps 4, 5, 6 are serial (shared files).

## Steps

### Step 1 - Baseline
- Files: none.
- Depends on: none.
- Effect: none.
- Change: record in this plan the HEAD hash; the `Build` warning count and the CS0618 subset (134 at 409967ad per
  its commit message); results of the test projects `RoslynSentinel.Tests.Server`, `.Tests.Tools.Basic`,
  `.Tests.Harness`, `.Tests.Engines.Basic`, `.Tests.Services.Basic`, and `.Tests.ModelEval` filtered to
  `FullyQualifiedName~EvalToolSurfaceParityTests|FullyQualifiedName~EvalToolsetParityTests|FullyQualifiedName~KnownArgSetsTests`.
- Done when: the numbers are written here.
- Defaults: a red test is recorded, not fixed.
- Lane: dispatcher. Effort: S.
- Done: 2026-12-14 at `c964e2b0`. `Build`: 0 errors, 136 warnings, all CS0618. Tests (passed/total, skipped):
  Server 1392/1425 (33), Tools.Basic 1774/1774, Harness 988/1026 (38), Engines.Basic 3531/3534 (3),
  Services.Basic 399/399, ModelEval filtered 25/26 (1). 0 failed.

### Step 2 - Assembly anchors, typed split and guard tests
- Files: `RoslynSentinel.Server.Advanced/DeclaredToolCatalog.cs`; `RoslynSentinel.Tests.Server/DeclaredToolCatalogTests.cs`.
- Depends on: 1.
- Effect: text-neutral (same assemblies and types as today).
- Change:
  - Replace `LoadToolAssemblies()`'s `GetReferencedAssemblies()` scan with one explicit list:
    `typeof(ServerStatusTools).Assembly` (Tools.Basic), `typeof(IntelligenceTools).Assembly` (Tools.Advanced),
    `typeof(CodeTransformTools).Assembly` (Tools.Experimental). Comment why: the compiler drops an assembly
    reference with no type use, and the only such use of Tools.Experimental is a class table this plan deletes (D4).
    `RoslynSentinel.Tools.Core` declares no tool class (checked 2026-12-13).
  - Add `public IReadOnlyList<Type> BasicTypes` (= `TypesIn(typeof(ServerStatusTools).Assembly)`) and
    `public IReadOnlyList<Type> AdvancedTypes` (= every other `ToolClassTypes` entry).
  - Tests: `EveryToolClassInToolsDlls_IsInTheCatalog`, `EveryCatalogClass_IsInAModeOrAlwaysOn`,
    `EveryModeClassName_IsACatalogClass`, `EveryCatalogClass_DeclaresATool` (table below; the last one keeps the
    table guard's "no [McpServerTool] method" check).
- Done when: `Build` 0 errors; `FullyQualifiedName~DeclaredToolCatalogTests` green.
- Defaults: a new test red on the unchanged tables is a RESCOPE.
- Lane: `implementer`, then `test-writer`. Effort: S.
- Done: 8aba540f, 288ca064.

### Step 3a - `McpToolsetControlTests` to names
- Files: `RoslynSentinel.Tests.Server/McpToolsetControlTests.cs`.
- Depends on: 1.
- Effect: text-neutral (tests only, green against the old code).
- Change:
  - `CreateService` follows `ToolSurfaceArgsTests.ControllerFor`: a `ToolRegistry` over
    `DeclaredToolCatalog.Instance.ToolClassTypes`, `new ToolSurfaceFilter([], [])`, both passed to the
    `ToolSurfaceController`, and `DeclaredToolCatalog.Instance` as the `catalog` argument of `ToolsetService`
    (without it `SetEnabled(names)` throws). `ApplyNames` silently ignores unregistered names, so fake tool names
    become real ones. The `supportedClassNames` and `assemblySource` arguments stay until Step 4.
  - A "no tool collection" test asserts `InvalidOperationException`, not its message.
  - Rewrite: `Enable_AddsTheWholeSet_AndAccountsForEveryName` (one test,
    `SetEnabled(["Declaration","ModifyEnum","TypedMember"], true)`), `Enable_IsIdempotent_AndRaisesChangedOnce`,
    `EnabledToolSetsChanged_RaisedOnceOnRealChange_NotOnIdempotentCall` and
    `EnabledToolSetsChanged_ThrowingSubscriber_DoesNotBreakSetEnabled` (both onto `RuntimeNamesChanged`, which no
    test names today), `Disable_RemovesExactlyWhatWasAdded_AndIsIdempotent` and `Disable_WhenNeverEnabled_IsANoOp`
    (`"DeclarationTools"`, `"ListSolutionItems"`), `SetEnabled_WithoutAToolCollection_ThrowsActionableError`,
    `ConcurrentToggling_KeepsStateAndCollectionConsistent` (cycle `"Declaration"`, `"ChangeNamespace"`,
    `"ListSolutionItems"`, `"testCategories"`, `"SubAgent"`, `"GitRemote"`),
    `OnDemandClasses_AreConstructibleFromTheLeanContainer` (drop the `ToolsetCatalog.AllToolNames` filter).
  - Delete, covered: `SetEnabled_UnknownToolSet_Throws_AndChangesNothing` (by
    `McpToolsetControl_RejectsAnUnknownToolSet`), `DynamicTools_AreIdenticalToTheSameToolsRegisteredAtStartup` (by
    `ToolSurfaceStartupPopulationTests.Tools_OrderedByClassThenToolNameOrdinal`).
  - Delete, dead: `Enable_NeverReplacesAnExistingTool_AndDisableLeavesItAlone`,
    `Enable_ToolFromAnUnsupportedClass_IsReportedUnavailable`, `Catalog_SetsAreDisjoint_AndExcludeCoreTools`,
    `Catalog_EverySetIsRegisteredAndDescribed`,
    `ParseToolsets_ParsesNamesCaseInsensitively_AcceptsHyphenAliases_AndCollectsUnknown`.
- Done when: `Build` 0 errors; the fixture is green; no `ToolSetName` or `ToolsetCatalog` left in the file.
- Defaults: before deleting a "covered" test, read the covering test; keep any assert it lacks.
- Lane: `test-writer`. Effort: M.
- Done: 07b1a04f. The startup schema-parity test was kept (renamed `Names_EnabledTools_AreIdenticalToTheSameToolsRegisteredAtStartup`):
  the cited covering test lacks its asserts.

### Step 3b - Controller fixtures to names
- Files: `RoslynSentinel.Tests.Server/ToolSurfaceControllerApplyTests.cs` (delete), `ToolSurfaceFilterTests.cs`,
  `ToolSurfaceControllerTests.cs`, `ToolSurfaceControllerWiringTests.cs`, `ActiveToolSurfaceLiveTests.cs`.
- Depends on: 1.
- Effect: text-neutral.
- Change:
  - Move into `ToolSurfaceFilterTests` (its `CreateFixture` already has registry and filter):
    `Enable_RaisesChangedOnce_WithLayerAlreadyUpdatedInTheHandler` (read `RuntimeToolNames` in the handler),
    `NoCollection_ThrowsWithToolCollectionMessage` (assert the exception type only),
    `ConcurrentApplyAndRefresh_FinishesAndStaysConsistent`. That fixture has one toggleable probe, so add two more
    probe tools to `SurfaceFilterProbeTools` (not in `StartupNames`) and toggle all three; fake names would be
    ignored and the test would prove nothing. Add to `RepeatedApply_NoOp` an assert that `Changed` is not raised.
    Then `DeleteFile` the Apply fixture (its other 10 tests are dead or covered).
  - `ToolSurfaceControllerTests.ToolsetEnable_BumpsVersion_AndMarksRuntimeOrigin`, `.ToolsetDisable_DropsSetAndTools`:
    `SetEnabled(["testCategories"])`; assert on `TagTestCategories` (origin `RuntimeToolset`, `ToolSet`
    `testCategories`) instead of `TypedMember`/`declarations`; drop `EnabledToolSets`.
  - `ToolSurfaceControllerWiringTests.LeanHost_ToolsetServiceReadsMirrorTheController`: drop the `EnabledToolSets` line.
  - `ActiveToolSurfaceLiveTests.ToolsetEnable_MakesItsToolsCallable_DisableRevokes`: delete (covered by
    `ToolsetEnableByName_MakesTheToolCallable_LiveFilterFollowsTheChange`).
- Done when: `Build` 0 errors; the four remaining fixtures green.
- Defaults: a `ToolSet` attribution assert that needs a deleted member is dropped and reported.
- Lane: `test-writer`. Effort: M.
- Done: a86396c1.

### Step 3c - Cache, parameter, registry and tab-state tests
- Files: `RoslynSentinel.Tests.Server/ToolSurfaceCacheTests.cs`, `ToolSurfaceParameterTests.cs`,
  `ToolMethodEnumerationTests.cs`, `ToolSurfaceStartupPopulationTests.cs`, `TabToolsetStateStoreTests.cs`.
- Depends on: 1.
- Effect: text-neutral.
- Change:
  - `ToolsetReenable_NewSnapshotEachTime_ValidatorStillValidatesTheReaddedTool`: `["GitRemote"]`.
  - `ToolsetEnabledTool_IsStrippedByTheSameSurface`: `["TypedMember"]`.
  - `ToolMethodEnumerationTests`: the two `BuildStartupTools_*` tests use `new ToolRegistry(services, requests).Tools`;
    expected order unchanged.
  - `ToolSurfaceStartupPopulationTests.BuildStartupTools_WithAProviderWithoutAController_Builds`: delete (covered by
    `Tools_OrderedByClassThenToolNameOrdinal`).
  - `TabToolsetStateStoreTests`: move the `SessionId` and `SavedUtc` asserts of `SaveThenLoad_RoundTrips` into
    `SaveLoad_RoundTripsResolvedToolNames`, then delete `SaveThenLoad_RoundTrips`.
- Done when: `Build` 0 errors; the five fixtures green.
- Defaults: as 3a.
- Lane: `test-writer`. Effort: S.
- Done: 5aa3c15f.

### Step 3d - Class-table, lean-mode and other-project tests
- Files: `RoslynSentinel.Tests.Server/ClaudeLeanModeTests.cs`, `McpServerStatusWireSizeTests.cs`,
  `ToolClassSelectionTests.cs`, `ToolClassTableTests.cs` (delete);
  `RoslynSentinel.Tests.Tools.Basic/TestCategoryTaggingToolTests.cs`;
  `RoslynSentinel.Tests.Harness/ToolSurfaceEmptyCollectionTests.cs`;
  `RoslynSentinel.Tests.Engines.Basic/ResultStatusTests.cs`.
- Depends on: 2 (guard tests and `BasicTypes`/`AdvancedTypes`).
- Effect: text-neutral.
- Change:
  - `ClaudeLeanModeTests`: drop only the `ToolsetCatalog` lines (six tests).
  - `McpServerStatusWireSizeTests` helper `LeanSurface`: `DeclaredToolCatalog.Instance.ToolClassTypes`.
  - `ToolClassSelectionTests`: the four `SelectStartupToolTypes_*` take `BasicTypes`/`AdvancedTypes`; compare with
    `Is.EquivalentTo` (order is the registry's) and rename the test whose name ends in `InTableOrder`.
  - `ToolClassTableTests`: `DeleteFile` (Step 2 holds the assertions that stay true).
  - `Tool_IsDeclaredAndCatalogued`: drop the catalog line.
  - `ZeroToolHost_HasAnEmptyCollection_AndAWorkingController`: `ApplyNames(["GitRemote"], true)` (its argv does not
    lock `GitRemote`); remove the `CreateGitRemoteTool` helper this leaves unused.
  - `ResultStatusTests.ToolsetChange_ChangedMapsToSuccessOrAlreadyInState_AndSerializationHasNoStatusFields`: keep
    the `ToolSurfaceChange` half and rename.
- Done when: `Build` 0 errors; the touched fixtures green.
- Defaults: as 3a.
- Lane: `test-writer`. Effort: S.
- Done: 24b58cb3.

### Step 4 - Delete the enum toolset API
- Files: `RoslynSentinel.Common/ToolsetService.cs`, `ToolSurface/ToolSurfaceController.cs`,
  `ToolSurface/ToolSurfaceSnapshot.cs`, `TabToolsetState.cs`, `McpToolSchemaPatcher.cs` (crefs and mentions of
  `BuildStartupTools`, about `:44` and `:135`); `RoslynSentinel.Tools.Basic/AdminTools.cs`;
  `RoslynSentinel.Server.Advanced/ServerStartupHelpers.cs`, `ServiceRegistrationExtensionsBasic.cs`;
  `RoslynSentinel.Tests.Server/ToolSurfaceParameterTests.cs`,
  `RoslynSentinel.Tests.Services.Basic/CallableToolHintLiveSurfaceTests.cs`;
  `docs/current/references/reference_architecture_map.md`, `reference_removed_code.md`.
- Depends on: 3a, 3b, 3c, 3d.
- Effect: none observable (no production caller reaches these members). The snapshot trigger `toolsetApplied`, the
  "Unknown toolset" exception text and the "Toolsets after restart" strings go.
- Change, in this order (each removal needs its references, doc crefs included, gone first):
  1. `AdminTools.ApplyStopToolsets(enum)`; then `ServerStartupHelpers.ParseToolsets`,
     `TabToolsetStateStore.Save(enum)`, `ConfiguredToolSets`.
  2. `ToolsetService.SetEnabled(ToolSetName, bool)` (fix the crefs in `ToolsetService` first); then
     `EnabledToolSetsChanged`, `EnabledToolSets`, `ResolveCandidates`.
  3. `ToolSurfaceController.ApplyToolset`, then the `ToolsetChange` type; `BuildStartupTools`.
  4. `ToolSurfaceSnapshot.EnabledToolSets`, as one `ReplaceSnippet(batchEdits)` call carrying every use: the record
     declaration and its `<param>` line, `ToolSurfaceSnapshot.Empty`, the local, comparison and argument in
     `Refresh`, `ProbeSnapshot` in `ToolSurfaceParameterTests` and the positional construction in
     `CallableToolHintLiveSurfaceTests` (about `:27`). `ChangeSignature` refuses to remove a record parameter (D5).
     `TabToolsetState.EnabledToolSets` is a different member and stays.
  5. `RuntimeToolSets` and `_runtimeLayer`. Edit, not only delete, `RuntimeToolNames` and `Refresh`, which read the
     layer. Keep the toolset-name attribution that `ApplyNames` records. Fix the comments that still name
     `ApplyToolset` in `ToolSurfaceController` (about `:26`, `:357`).
  6. `ToolsetService` constructor: first remove the body's uses of `services`, `supportedClassNames` and
     `assemblySource` and their fields, then `LoadedToolAssemblies`, then
     `ChangeSignature(containerName: "ToolsetService", methodName: "ToolsetService", parameters:
     [{originalIndex:0},{originalIndex:4}], oldSignature: "remove")` (9 sites after Step 3a; D3).
  7. `ServiceRegistrationExtensionsBasic`: remove the supported-class computation (about `:502-546`) only as far as
     it fed the constructor. The `activeToolClasses` widenings in both registration files belong to Step 6. Keep the
     `toolsetControlActive` gate on `TabToolsetStateStore` and the `IKnownToolClassNames` registration inside the
     same claude-lean `if`.
  8. Architecture map: the runtime-layer paragraph (about `:106-117`).
- Done when: `Build` 0 errors; `FullyQualifiedName~ToolSurface`, `~Toolset` and `~ClaudeLean` (Tests.Server),
  `.Tests.Tools.Basic`, `CallableToolHintLiveSurfaceTests` (Tests.Services.Basic) and the `ToolSurface` golden tests
  of `.Tests.Harness` green.
- Defaults: a production reader not named here is a RESCOPE.
- Lane: `implementer-senior`. Effort: M.
- Done: 9007815d.

### Step 5 - Delete `ToolSetName`, `ToolsetCatalog` and the on-demand label
- Files: `RoslynSentinel.Common/ToolsetCatalog.cs` (delete); `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs`;
  `RoslynSentinel.Tests.Server/ArchitectureDocGenerator.cs`, `ArchitectureDocFreshnessTests.cs`; comment-only:
  `RoslynSentinel.Tools.Basic/DeclarationTools.cs` (about `:16`), `ParameterEditTools.cs` (about `:14`),
  `ToolsetControlTools.cs` (about `:13`), `RoslynSentinel.Tests.Tools.Basic/ToolClassRegistrationTests.cs` (about
  `:47`); `docs/generated/architecture_tools.md` (regenerated); `docs/known-common-root-namespace-files.txt`;
  `reference_removed_code.md`.
- Depends on: 4.
- Effect: the generated tool doc loses the "claude-lean (on demand)" label (D1).
- Change:
  - `ToolClassRegistry.ClaudeLeanToolNames`: `ToolsetCatalog.ControlToolName` becomes
    `ToolSurfaceNames.ControlTool`; fix the doc comments that name the catalog or the groups.
  - `ArchitectureDocGenerator`: remove `ClaudeLeanOnDemandLabel` and its branch in `ResolvePerToolModes`.
  - `ArchitectureDocFreshnessTests` (the test using the label, about `:195-226`): drop the two
    `Does.Not.Contain(...OnDemandLabel)` / `Does.Contain(...OnDemandLabel)` groups; for `parameterEdit` and
    `modifyEnum` assert no mode starting `claude-lean`, as for `listAll`; keep `modifyEnum` contains `Refactor`.
  - `DeleteFile` `ToolsetCatalog.cs`; remove its line from the namespace list (line 61).
  - Fix the four comment-only files.
  - Dispatcher regenerates: `RunTest` on `~ArchitectureDocFreshnessTests` with
    `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`, then without.
- Done when: `Build` 0 errors; `ArchitectureDocFreshnessTests` and the namespace ratchet green.
- Defaults: `ClaudeLeanOnDemandToolClasses` stays (read by `LegacyModeToolset.Build`, P4).
- Lane: `implementer-senior`. Effort: S.
- Done: d8420758.

### Step 6 - Delete the class tables, `ToolAllowList` and the table guard
- Files: `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs`, `ServiceRegistrationExtensionsBasic.cs`,
  `ServiceRegistrationExtensionsAdvanced.cs`, `ToolSurfaceArgs.cs`;
  `RoslynSentinel.Common/McpToolSchemaPatcher.cs`, `ToolAllowList.cs` (delete);
  `docs/known-common-root-namespace-files.txt`; `reference_removed_code.md`.
- Depends on: 2, 3d, 4, 5.
- Effect: none on served tools. The startup throw "ToolClassRegistry tables are inconsistent" goes; the Step 2
  tests replace it.
- Change:
  - `ToolSurfaceArgs.cs` (about `:139`, `:165`, `:169`): the selection takes
    `DeclaredToolCatalog.Instance.BasicTypes`/`AdvancedTypes`; assemblies come from those types. It keeps selecting:
    it decides the legacy startup names.
  - Registration files: remove the table guard (Basic about `:416`) and the two redundant selections (Basic about
    `:549`, Advanced about `:113-117`), registering `BasicTypes`/`AdvancedTypes`. Remove the `activeToolClasses`
    widening that fed only those selections; keep `surfaceToolClasses`.
  - Retag the TODO at Basic about `:161` from "P2 (Step 11)" to "P4" (D2).
  - `ToolClassRegistry`: remove `BasicToolClassTypes`, `AdvancedToolClassTypes`,
    `DescribeToolClassTableProblems` and unused usings.
  - `McpToolSchemaPatcher`: move the two-argument `ToolMethodsOf` body into `ToolMethodsOf(Type)` and remove the
    two-argument form.
  - `DeleteFile` `ToolAllowList.cs`; remove its line from the namespace list (line 45).
- Done when: `Build` 0 errors; full `.Tests.Server` and the `ToolSurface` golden tests of `.Tests.Harness` green.
- Defaults: a local is removed only when `Search` shows no other reader; a registered set that would differ from
  `BasicTypes`/`AdvancedTypes` is a RESCOPE.
- Lane: `implementer-senior`. Effort: M.
- Done: dceacfd3.

### Step 7 - Guidance, docs and TODO
- Files: `CLAUDE.md` (Architecture: a new `Tools.*` project needs a `<ProjectReference>` from `Server.Advanced`
  and an anchor type in `DeclaredToolCatalog`); `.claude/skills/implement-plan/SKILL.md` (about `:36`) and
  `.claude/skills/plan-writer/SKILL.md` (about `:48`, `:107`): a new tool needs its class in a `Tools.*` project and
  its `ModeToToolClasses` entry, not a class table row; `reference_architecture_map.md` (about `:75-78`,
  `:106-119`, `:145`, `:328-329`: toolsets, table rows, table guard, `ToolClassTableTests`),
  `reference_common_family_map.md` (about `:311-313`),
  `reference_splitting_functionality_out_of_common.md` (about `:17`);
  `plan_ilspy_derived_capabilities.md` (about `:98-99`); `docs/current/TODO.md` (the stage G line: P2 done, P3-P4
  next); the proposal's Status.
- Depends on: 6.
- Effect: none (docs).
- Change: as listed; ASCII only.
- Done when: `scripts/Test-GuidanceHygiene.ps1` passes; `ArchitectureDocFreshnessTests` green.
- Defaults: no new rule text beyond the listed lines.
- Lane: main session. Effort: S.
- Done: the commit that records this line. The TODO.md line and the proposal Status are updated at plan close.
  `Test-GuidanceHygiene.ps1` findings are all pre-existing.

### Step 8 - Verification
- Files: none.
- Depends on: 5, 6, 7.
- Effect: none.
- Change:
  - `Search(mode: symbol)` for `ToolSetName`, `ToolsetCatalog`, `BasicToolClassTypes`, `AdvancedToolClassTypes`,
    `ToolAllowList`, `ApplyToolset`, `ToolsetChange` finds no declaration (`AgentToolAllowLists` is a different type and
    stays). Then `Search(mode: text)` for the same
    names with `\b` on both sides (`\bToolAllowList\b`), tests included: text search ignores case, so `ToolsetName`/`ParseToolsetNames` hits are expected and only
    exact-case hits (stale comments) count.
  - `Build`; compare warnings with Step 1. Re-run Step 1's test projects. `Git` diff of the golden folders since
    Step 1's commit is empty.
  - Live, after commit and a restart of the dispatcher's server: `McpServerStatus` (servedSha equals HEAD), then
    `McpToolsetControl(names: ["GitRemote"], enabled: true)`. Outcome classes: `same` | `tool-missing` |
    `start-failure`.
- Done when: no declaration and no exact-case text hit; no CS0618 names a deleted member; tests match the baseline;
  goldens unchanged; the live outcome is recorded here.
- Defaults: a non-`same` outcome is a blocker.
- Lane: dispatcher. Effort: S.
- Done: 2026-12-14 at `07ec9f88`. `Build`: 0 errors, 82 warnings, all CS0618 (Step 1: 136). Tests (passed/total,
  skipped): Server 1369/1402 (33), Tools.Basic 1774/1774, Harness 988/1026 (38), Engines.Basic 3531/3534 (3),
  Services.Basic 399/399, ModelEval filtered 25/26 (1). 0 failed. No declaration or exact-case text hit; no golden
  file in `c964e2b0..07ec9f88`. Live `McpToolsetControl(["GitRemote"])`: `same`, on a server built from `dceacfd3`
  (`07ec9f88` differs from it in docs only).

## Tests

| Test | Layer | Behaviour | Asserts / pass criterion |
| --- | --- | --- | --- |
| `DeclaredToolCatalogTests.EveryToolClassInToolsDlls_IsInTheCatalog` | server | no tool assembly is dropped (D4) | every `[McpServerToolType]` type in `RoslynSentinel.Tools.*.dll` of the test output folder is in `ToolClassTypes` (by full name) |
| `DeclaredToolCatalogTests.EveryCatalogClass_IsInAModeOrAlwaysOn` | server | no class is silently missing from `"*"` and `--mode=all` | set difference is empty |
| `DeclaredToolCatalogTests.EveryModeClassName_IsACatalogClass` | server | no stale mode entry | set difference is empty |
| `DeclaredToolCatalogTests.EveryCatalogClass_DeclaresATool` | server | a tool class with no tool is reported | every `ToolClassTypes` entry has a `[McpServerTool]` method |
| `McpToolsetControlTests` rewrites (Step 3a) | server | name enable/disable, `RuntimeNamesChanged`, concurrency | structured change fields and live tool names |
| `ToolSurfaceFilterTests` moved tests (Step 3b) | server | one `Changed`, no-collection error, concurrency | counts and name sets |
| Existing `ToolSurfaceGolden` and toolset parity tests | harness, model-eval | served tools unchanged | pass without regeneration |

Fixtures are the existing in-process ones; no new out-of-process work. No schema or description change.

## Out of scope

- P3: moving the subagent child, PlanStepRunner and ModelEval hosts to shipped toolsets; `AgentToolAllowLists`,
  `FilteringToolHost`, `toolset`/`tools` launch parameters.
- P4: removing `--mode` and the other legacy flags, `ModeToToolClasses`, the `ClaudeLean*` sets (still read by the
  legacy path) and the old registration overloads; their CS0618 warnings remain.
- TODO.md W19 (tab state loses toolset names).

## Risks and open decisions

- No owner question is open.
- **R1.** Test classification was read from test bodies, not run. A "covered" deletion is re-checked in its step.
- **R2.** Step 3a's `OnDemandClasses_*` rewrite widens the class set; a red result is a finding, not a filter to add
  back.
- **R3.** Line numbers moved during design (peer commits); steps locate by name.

## Decision log

- **Scope (owner, 2026-12-13):** P2 only, with the success criteria and non-goals above.
- **D1 (Q1, owner, 2026-12-13): drop the "claude-lean (on demand)" label.**
- **D2 (Q2, owner, 2026-12-13): the "P2" TODO in `ServiceRegistrationExtensionsBasic.cs` waits for P4**; this plan
  retags it.
- **D3 (Q3, probe, 2026-12-13, dry runs on the shared tree, nothing written):**
  - `ChangeSignature` on the `ToolsetService` constructor, parameters `[0,2,1,3,4]`: `dry_run_ok`, all 10
    construction sites rewritten (1 production, 9 test), no new compiler errors.
  - The same with `[0,4]`: refused, `TargetIneligible`, the body still uses the removed parameters.
  - `Member` remove of `ToolsetService.SetEnabled(ToolSetName, bool)`: refused with 33 callers (tests and doc crefs).
  - `DeleteFile` has no dry run and is not probed: files are deleted after their references are gone, `Build`
    proves it and `UndoChange` reverts it (implementer default).
- **D4 (grounding, 2026-12-13, implementer default): explicit tool-assembly anchors.** `DeclaredToolCatalog` scans
  `GetReferencedAssemblies()`, and the only type use of Tools.Experimental in Server.Advanced is
  `typeof(CodeTransformTools)` in `AdvancedToolClassTypes` (`ToolClassRegistry.cs:110`). Deleting the table would
  drop that assembly from the catalog and from every other reference walk. A `typeof` anchor keeps the reference.
  The omission of unused references is compiler behaviour, not built here; Step 2's dll test guards it.
- **D5 (probe, 2026-12-13, nothing written):** `ChangeSignature` removing `ToolSurfaceSnapshot.EnabledToolSets`
  refuses (a record positional parameter is also a property). `ReplaceSnippet(action: validate, batchEdits)` across
  the declaration and uses matched every edit and listed the remaining uses, including
  `CallableToolHintLiveSurfaceTests` (Tests.Services.Basic), which grounding had missed.
- **Design review (checklist items 1-7, 2026-12-13): all pass.** Item 2: `BasicTypes`/`AdvancedTypes` get one
  definition. Item 7: the simplest version removes only `[Obsolete]` members; deleting the then-dead code too needs
  no enabling refactor.
- **Review round 1 (2026-12-13, fresh sonnet reviewer):** 5 blockers (two unlisted test files, Step 4 removal
  order, the Step 3a fixture setup, the Step 8 case-insensitive search) and 8 fixes; all applied in this revision.
- **Readiness (plan-design): independent review clean at d28abfb7** (2026-12-13, fresh sonnet reviewer, then two
  re-checks of the fixes).
