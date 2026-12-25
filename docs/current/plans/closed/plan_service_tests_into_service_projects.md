# Plan: Service tests move into `*Service` test projects (roadmap Phase 5.2b)

**Status:** IMPLEMENTED 2026-12-24: 9e3066b84, cc0dc2564, 30413e7ce, 94876c49a, 8042fe7ce, cb90bc8ba, a8a6c60f4, 94b18be2e, bebb68f4f,
3dc2c7df6, da8093a65, 823c43245, 748a9a3c7, a0a766339, 0034d9675. 55 files moved (52 planned, 3 found by the ratchet); 0 failures; no test lost.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 5.2b.

## Problem
Tests that check only service behaviour still sit in tool, server, engine and catch-all test projects, some of them
calling services through tool classes. Earlier work:
[plan_tool_tests_to_services](plan_tool_tests_to_services.md) and
[plan_tool_tests_codemod_retarget](plan_tool_tests_codemod_retarget.md).

## Original intent
Proposed by the session 2026-12-23; the owner has not corrected it, not yet confirmed line by line.
- **Goal:** a test that only checks service behaviour lives in a `*Service` test project; tool and server test
  projects check MCP correctness.
- **Non-goals:** thinning heavy tool tests
  ([idea](../../ideas/closed/idea_thin_tool_tests_move_down.md)); new coverage; production behaviour changes.
- **Hard requirements:** no test lost; 0 failures; bulk moves done by tool or script.
- **Success:** no service-only test file outside `Tests.Services.*` except a listed set with reasons, held by a ratchet.
- **Parent target state:** roadmap "Target state": `Services.*` is the main test surface; tool tests check MCP
  correctness only.

## Decision
- 2026-12-23 Q1 (owner): scope is everything that needs no real production change. Move service-only files, retarget
  then move `Tests.Asyncify` and `Tests.Engines.Advanced` files, split the mixed files, and move
  `RejectedSnippetEditTests` (needs an unused parameter removed). New service methods (`GenerateMapping`, a
  `CodeTransform` service) are not in scope. `Tests.Tools.Basic.BuildRunTest` stays as the area test project (earlier
  owner decision).
- 2026-12-23 Q2 (owner): only the service-behaviour Git tests move to `Tests.Services.Basic`. `Tests.Git` stays as the
  Git-layer test project; tests that reach the Git library through `GitService` are not rewritten.
- 2026-12-23 Q3 (owner): the `CodeTransform` and related tool tests move, unchanged, into a new
  `RoslynSentinel.Tests.Tools.Experimental`. Related growth (a tool-test project by tier), goal unchanged.
- 2026-12-23 Q4 (owner): `Tests.Git.ProcessState` is exempt from the success condition, as `Tests.Git` and
  `BuildRunTest` are.
- 2026-12-23 Q5 (owner): a "service test" asserts only the behaviour of a `Services.*` class, and nothing about a tool
  class, the tool catalog, a schema or the response shape.
- 2026-12-23 Q14 (owner): the 26 scattered Git service tests stay in `Tests.Git`; only `GitStatusRenameHintTests` and
  `GitStatusAttributionFindingsTests` move. No shared base fixture; Q7 and Q12 lapse.
- 2026-12-23 Q11 (probe, `MoveMember` dry runs, no writes): extracting a `[Test]` plus its private static helper into a
  new class works (`MoveFileSetTests`, `AmbiguousNameTargetCoreToolTests`, `SubAgentLaunchTests` helpers, widened to
  internal): validated, comments kept, usings copied generously, class attributes not copied. Moving members that use
  instance fields also used by staying tests is refused (`GitRemoteConfigToolTests`).
- 2026-12-23 Q13 (probe, server build fffc551e, throwaway worktree, removed): write csproj and `.slnx` entry, `Build`
  (restores packages; without it every file fails CS0246/CS0234), reload with `forceReload`, then `MoveFile`
  (10 files, `namespaceHandling: update`, `addProjectReferences`, `addInternalsVisibleTo`): applied, build-checked.
  With the retry helpers still in `Tests.Server` it adds a `ProjectReference` to `Tests.Server`, so Step 6 comes first.
- 2026-12-23 ratchet-blind-spot probe (scratch `plan_design_service_tests\ratchet-probe\probe.cs`, HEAD eb0010a0c):
  75 service test results in files naming a `Services.*` class and no tool class, 45 of them in files the first mover
  list missed. All added (inside Q1 scope).
- 2026-12-23 Q6 (default): the refusal-retry helpers move to their own file in `Tests.Server`, linked into the new
  project. Same pattern for `ChildServerArguments` (Step 6).
- 2026-12-23 Q9 (default): `NearMissDisplayTests` is split; `BUG_62` stays in `Tests.Engines.Advanced`.
- 2026-12-23 Q10 (default): the ratchet flags a file that holds a test, names a `class` declared in `Services.*` (not a
  record, enum, interface or `*Exception`) and names no tool class. Shrink-only hand-kept baseline, one reason per
  line. It does not catch mixed files, or a service test that names no service class.
- 2026-12-23 (default): `ResponseHintsWireShapeTests.RenameSymbol_*` check service results, not wire shape, so they move.
- 2026-12-23 (default): setup and helpers bound to instance fields (Step 9) are copied; `MoveMember` cannot share them.
- 2026-12-23 phase 5 design review: checklist items 1-7, 14, 15 pass. Simplest alternative (move only whole
  service-only files) leaves mixed files and misses the success condition.
- 2026-12-23 linked-helper probe (server build fa10897b, throwaway worktree and branch, removed): Step 6's two
  `MoveMember` calls and the `typeof` fix apply and build. `SubAgentChildArguments.cs` copies two
  `RoslynSentinel.Server.Advanced*` usings that break the linked build; deleting them fixes it. `MoveFile` with the
  links in place still adds a `ProjectReference` to `Tests.Server` (`Tests.Harness` for the sub-agent file) and an
  `InternalsVisibleTo` to that project; with the reference removed the solution builds with 0 errors.
- 2026-12-23 (default, readiness): an `InternalsVisibleTo` line that `MoveFile` adds to a production csproj for a
  `Tests.*` project is allowed. It is not a production change.
- 2026-12-23 (default, readiness): the two `*_AreJsonIgnored` tests over `Services.Advanced` result types move with the
  other result tests; left behind they would make the file a ratchet offender.
- 2026-12-23 (default, under Q1): a retargeted test no longer runs the tool wrapper (for example
  `FlagAsyncMigrationCandidates`). That coverage is not replaced.
- 2026-12-23 (default, extends Q10): `Tests.Support.*` and `Tests.Ratchets` are also exempt. Step 14 lists the five
  expected baseline lines.
- 2026-12-23 Readiness (plan-design): independent review clean at d8df7ada3 (three reviewers, two rounds).
- 2026-12-24 re-check after `plan_tests_assert_dtos_testcall_retires` (its Q3): `TestCall` no longer exists, so tests read the
  DTO or a `ResultError` from `ServiceError`; Step 3 says so. Anchors: 22 MATCH, 0 MISS at 1778e3823.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Tests.Services.Basic/RoslynSentinel.Tests.Services.Basic.csproj` | exists |
| path | `RoslynSentinel.Tests.Services.Advanced/RoslynSentinel.Tests.Services.Advanced.csproj` | exists |
| path | `RoslynSentinel.Tests.Tools.Experimental/RoslynSentinel.Tests.Tools.Experimental.csproj` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Support.Basic/WorkspaceServiceSetFactory.cs` | exists |
| path | `RoslynSentinel.Tests.Server/RefusalRetryCallRenderingTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/RefusalRetryCallAssertions.cs` | absent (new) |
| path | `RoslynSentinel.Tests.Harness/SubAgentLaunchTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/ServiceTestsNameNoToolClassRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/TestPlacementRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs` | exists |
| path | `docs/known-literal-error-codes.txt` | exists |
| path | `docs/known-long-message-pins.txt` | exists |
| path | `docs/known-misplaced-core-tests.txt` | exists |
| path | `scripts/Generate-ArchitectureMap.ps1` | exists |
| tool | `MoveMember.createStaticTarget` | parameter exists |
| tool | `MoveFile.addProjectReferences` | parameter exists |
| tool | `MoveFile.addInternalsVisibleTo` | parameter exists |
| probe | `MoveMember` extract of tests into a new class | probe record: Decision Q11 |
| probe | `MoveFile` across test projects | probe record: Decision Q13 |
| slice | Step 2: 2 operations, 6 files, 4 projects, 16 tool calls | within tier S3 |
| slice | Step 5: 3 files, 12 edits | within tier D2 |
| probe | linked helper files across test projects | probe record: Decision linked-helper probe |
| slice | Step 6: 2 operations, 10 files, 3 projects, 10 tool calls | within tier S3 |
| slice | Step 7: 2 operations, 21 files, 4 projects, 28 tool calls | within tier S3 |
| slice | Step 8: 2 operations, 12 files, 5 projects, 17 tool calls | within tier S3 |

## Execution rules

Run mode: Batched. One writer; no other session may be moving or merging the same test projects (the Phase 6c hub
families run was active at design time). Start only with no merge in progress.

- Test-only change. A step that needs a production source change is a RESCOPE (`InternalsVisibleTo` lines for
  `Tests.*` projects excepted).
- Commit after every step, `Build` 0 errors.
- **No test lost:** Step 1 records `TotalCount` per project. After any step, the sum over all projects in that list
  plus `Tests.Tools.Experimental` is unchanged (Step 14 adds its 6 ratchet tests).
- Test runs are per project (`RunTest scope=project suite=full timeoutSeconds=1800`), never solution-wide.
- A missing `using` in a moved file is added. A missing reference to a production or `Tests.Support.*` project is
  added. A plan to reference any other test project than `RoslynSentinel.Tests` is a RESCOPE, except the redundant
  references from the linked helper files (Steps 12 and 13), which are removed after the move.

## Steps

Project names below drop the `RoslynSentinel.` prefix.

### Step 1 - Baseline
- Files: none
- Depends on: none
- Effect: text-neutral
- Change: run each of `Tests`, `Tests.Tools.Basic`, `Tests.Server`, `Tests.Tools.Advanced`, `Tests.Asyncify`,
  `Tests.Engines.Advanced`, `Tests.Harness`, `Tests.Battery.Basic`, `Tests.Git`, `Tests.Services.Basic`,
  `Tests.Services.Advanced`, `Tests.Ratchets`; record total and failed per project in the tracker with the HEAD hash.
- Done when: all 12 totals recorded; 0 failures (a failure is reported before going on).
- Defaults: a flaky failure that passes on rerun is noted and counted as passing.
- Lane: dispatcher. Effort: S

### Step 2 - Small in-place edits that unblock moves
- Files: `Tests.Support.Basic/WorkspaceServiceSetFactory.cs`, `Tests.Tools.Advanced/ComprehensiveToolTests.cs`,
  `Tests.Tools.Basic/` `GetFileOutlineNestedShapeTests.cs`, `ReplaceSnippetSizeGuardTests.cs`,
  `BatteryTwentyTests.cs`, `Tests.Server/RejectedSnippetEditTests.cs`
- Depends on: 1
- Effect: text-neutral
- Change: in the factory, the `ILogger<WorkspaceTools>` parameters of `Build` and of the `Create` overload that has one
  become `ILogger` (the `IServiceProvider` overload has none); the factory calls in the four test files pass `NullLogger.Instance`. In `BatteryTwentyTests` every
  `SearchTools.KindListingMaxItems` outside `SearchTool_DescriptionStatesTheKindListingCap` becomes
  `SearchService.KindListingMaxItems`. In `RejectedSnippetEditTests` delete the unused `ActiveToolSurface? surface`
  parameter and `using RoslynSentinel.Server.Advanced.ToolSurface;`.
- Done when: `Build` 0 errors; the five projects holding these files have unchanged totals, 0 failures.
- Defaults: unspecified behaviour is a RESCOPE.
- Lane: implementer-sweep. Effort: S

### Step 3 - Asyncify tests call `AsyncifyService`
- Files: `Tests.Asyncify/` `SentinelAsyncifyToolsTests.cs`, `MigrationScanResultTests.cs`, `StaleReadAsyncifyTests.cs`,
  `MsToolAugmentExtractMethodMissTests.cs`
- Depends on: 2
- Effect: text-neutral (same service code, reached without the tool wrapper)
- Change: each `new AsyncifyTools(new AsyncifyService(..), ..)` becomes the inner `AsyncifyService` with
  `NullLogger<AsyncifyService>.Instance`; field types follow. Method names are unchanged except
  `FlagAsyncMigrationCandidates`, whose calls await the service directly, or `ServiceError.ExpectAsync(() => ...)` for an
  expected failure (it returns a bare result and takes `IProgress<EngineProgress>?` where the tool took `requestParams`). `MigrationScanResultTests`
  also passes `NullLogger.Instance` to the factory. Exception: in
  `BatchTools_BreakerOpen_ThrowMutationBreakerOpenBeforeAnyWork` the `FlagAsyncMigrationCandidates` call
  stays a direct call (it must still throw). The "a direct call skips `ThrowIfOpen()`" TODO is false (`AsyncifyService` calls it):
  delete it, and any NOTE comment that says these files cover the tool wrapper.
- Done when: `Build` 0 errors; `Tests.Asyncify` total unchanged, 0 failures.
- Defaults: a test that fails only because it now bypasses the tool boundary is not rewritten: RESCOPE with the name.
- Lane: implementer-senior. Effort: M

### Step 4 - Tool-project movers call services
- Files: `Tests.Tools.Basic/` `UsingDocsTypedMemberTests.cs`, `MoveFileSetTests.cs`, `TestCategoryTaggingToolTests.cs`,
  `AdminToolsTests.cs`
- Depends on: 1
- Effect: text-neutral
- Change, only in the methods that move (the stayers named in Step 7 keep using the tool class):
  - UsingDocs: `TestTools.RefactoringExtractionDocsTools(..)` to the docs service (its `autoStage` defaults apply);
    `TestTools.TypedMemberTools(..).TypedMemberTool` to `TestTools.RefactoringStructuralService(..).TypedMember`.
  - MoveFileSet: `WholeFileWriteTools` to `TestTools.WholeFileWriteService(manager)`; `UndoChangeTool` to
    `WorkspaceServiceSet.Create(manager).WorkspaceFileEdit.UndoChange(reason, changeId)`.
  - TagCategory: `TagTestCategoriesTool(..)` to `TestCategoryTaggingService.TagAsync(targets, testScope: null,
    excludedTargets: null, excludedTests: null, maxTestShare, classLevelThreshold: 0.5, framework, dryRun,
    reportProject, applyProjects: null, CancellationToken.None)`.
  - AdminTools: `ExternalFileDriftTool(reason:, operation:, files:)` to
    `ExternalFileDriftService.ExternalFileDrift(operation, files,
    ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles, null)` (no `reason`).
- Done when: `Build` 0 errors; `Tests.Tools.Basic` total unchanged, 0 failures.
- Defaults: a test that asserts something only the tool wrapper does stays with the tool class and joins that file's
  stayers in Step 7 (report which).
- Lane: implementer-senior. Effort: M

### Step 5 - Engine-project movers call services
- Files: `Tests.Engines.Advanced/` `StaleReadCommentingTests.cs`, `BulkCommentHostCheckTests.cs`,
  `MassiveRefactoringTests.cs`
- Depends on: 1
- Effect: text-neutral
- Change: `CommentingTools` to `CommentingService` with `NullLogger<CommentingService>` (same method name, no
  `requestParams`). In `MassiveRefactoringTests` delete the unused `_refactoringStructuralTools` and
  `_advancedRefactoringTools`, and replace `RefactoringSignatureTools.RenameSymbolTool` with
  `RefactoringSignatureService.RenameSymbol(reason, projectName, docCommentId, newName, ..)`, taking optional
  argument values from the tool's defaults.
- Done when: `Build` 0 errors; `Tests.Engines.Advanced` total unchanged, 0 failures.
- Defaults: unspecified behaviour is a RESCOPE.
- Lane: implementer. Effort: S

### Step 6 - Shared helpers into their own files
- Files: `Tests.Server/RefusalRetryCallRenderingTests.cs` and new `RefusalRetryCallAssertions.cs`;
  `Tests.Harness/SubAgentLaunchTests.cs` and new `SubAgentChildArguments.cs`; `Tests/NearMissDisplayTests.cs`; the five
  `Tests.Server` caller files `MoveMember` rewrites
- Depends on: 1
- Effect: text-neutral
- Change: one `MoveMember` call moving `AnyMethod`, `AnyMethodTarget`, `MarshalAsync`, `ReadFileArguments`,
  `CallArguments`, `AssertRetryCallAsync` to new static class `RefusalRetryCallAssertions` (`createStaticTarget: true`);
  then change `AnyMethod`'s `typeof(RefusalRetryCallRenderingTests)` to `typeof(RefusalRetryCallAssertions)` (the linked
  file must not need the old class). `MoveMember` `ChildServerArguments` to new static class `SubAgentChildArguments`,
  then delete its `using RoslynSentinel.Server.Advanced;` and `using RoslynSentinel.Server.Advanced.ToolSurface;` (the
  linked file must compile in `Services.Advanced`). In `NearMissDisplayTests`, make `WrongName` and `CorrectName`
  `public const`.
- Done when: `Build` 0 errors; `Tests.Server`, `Tests.Harness`, `Tests` totals unchanged, 0 failures; `Tests.Ratchets`
  0 failures.
- Defaults: unspecified behaviour is a RESCOPE.
- Lane: implementer-sweep. Effort: S

### Step 7 - Split mixed files bound for `Tests.Services.Basic`
- Files: the ten source files below and one new file each
- Depends on: 2, 4, 6
- Effect: text-neutral
- Change: per row, `MoveMember` the named tests (with the private static members only they use) into the new class in
  the same folder, then add the class attributes of the source class to the new class.

| Source | Move out (the smaller side) | New class |
| --- | --- | --- |
| `Tools.Basic/BatteryTwentyTests` | `SearchTool_DescriptionStatesTheKindListingCap` (stays) | `SearchToolKindListingDescriptionTests` |
| `Tools.Basic/MoveFileSetTests` | `MoveFileParameterNames_MatchTheToolsActualParameterNames`, `CamelCaseOf` (stay) | `MoveFileToolParameterNameTests` |
| `Tools.Basic/UsingDocsTypedMemberTests` | `SummaryCommentTool_PreferredTargetParameter_IsNullableDefaultingToNull` (stays) | `SummaryCommentToolSchemaTests` |
| `Tools.Basic/TestCategoryTaggingToolTests` | `FrameworkParameter_IsAStringNamedEnumDefaultingToAuto`, `Tool_IsDeclaredUnderItsToolName` (stay) | `TagTestCategoriesToolSchemaTests` |
| `Tools.Basic/AdminToolsTests` | `ExternalFileDriftTool_Description_SaysDriftDoesNotHaltAndAcknowledgeOnlyEditsVisibilityList` (stays) | `ExternalFileDriftToolDescriptionTests` |
| `Server/AmbiguousNameTargetCoreToolTests` | `ChangeSignature_OverloadsWithoutSnippet_AmbiguousHintIsAValidChangeSignatureCall` (stays) | `AmbiguousChangeSignatureHintTests` |
| `Tests/NearMissDisplayTests` | `Hide_ReplaceSnippetRejection_StructuredDetailNeverContainsTheWrongNameAsync`, `Show_ReplaceSnippetRejection_StructuredDetailKeepsTheDiagnosticTextAsync`, `RejectedReplaceSnippetStructuredDetailJsonAsync`, `Contoso*` (move) | `NearMissStructuredDetailTests` |
| `Server/ErrorPolicyMissingTargetTests` | `FailureHandler_ThrownToolNotFound_RecordsKind` (stays; write this class by hand with copies of `NewContext` and `ClearAmbientContext`, which both sides use) | `FailureHandlerToolNotFoundTests` |
| `Server/ResponseHintsWireShapeTests` | `Serialize_WithHints_EmitsKindAndText`, `Serialize_WithoutHints_OmitsHintsKey`, `Wire` (stay) | `ResponseHintsSerializationTests` |
| `Server/ResultStatusTests` | the seven `ToResultError_*` tests (move) | `ToolResultErrorMappingTests` |

  Then, in the parts that will move: copy `OneTimeSetUp` to `AmbiguousChangeSignatureHintTests` and remove
  `InstallToolSurfaceHooks` from the original; delete `using RoslynSentinel.Server.Advanced[.Delivery|.ToolSurface]`
  (keep `Common.ToolSurface`). `NearMissStructuredDetailTests` reads the consts from `NearMissDisplayTests`.
- Done when: `Build` 0 errors; `Tests.Tools.Basic`, `Tests.Server`, `Tests` totals unchanged, 0 failures;
  `Tests.Ratchets` 0 failures (a baseline keyed on a new file name is updated in this step: move the count, never raise the total).
- Defaults: a test that fails without the tool-surface hooks moves to the stayer class instead. A `MoveMember`
  refusal for shared instance state: write the new class by hand as in Step 9.
- Lane: implementer-sweep. Effort: M

### Step 8 - Split mixed files bound for `Tests.Services.Advanced`
- Files: the five source files below and one new file each
- Depends on: 6
- Effect: text-neutral
- Change: as Step 7.

| Source | Move out | New class |
| --- | --- | --- |
| `Server/AmbiguousNameTargetToolTests` | `GetCallGraph_OverloadsWithoutSnippet_AmbiguousHintIsAValidGetCallGraphCall` (stays) | `AmbiguousGetCallGraphHintTests` |
| `Tools.Advanced/WrapRangeAndGenerationTests` | `GenerateMapping_OrderToOrderDto_WritesMapperClassToNewFileAndLeavesSourceUnchanged`, `GenerateMapping_MapperFileAlreadyExists_RefusedWithoutOverwriting`, `MappingSource` (stay) | `GenerateMappingToolTests` |
| `Tools.Advanced/AdvancedToolsBareNameTests` | `GenerateMapping_BareFileName_CreatesTheMapperBesideTheRealFileAsync` (stays) | `GenerateMappingBareFileNameTests` |
| `Engines.Advanced/AdvancedResultStatusTests` | `{AsyncifyLoopResult,BridgeAsyncMethodsResult,UpliftCallersResult}_{Success_IsSuccessWithNoMessage, PartialFailure_IsPartialSuccessAndNotAnError, AllFailed_IsAllItemsFailed}`, `CommentingResult_FailureCode_DrivesStatusAndCode`, `BatchAggregates_ComputedStatusMembers_AreJsonIgnored`, `BatchSummaryAndCommentingResult_ComputedStatusMembers_AreJsonIgnored` (move) | `AdvancedServiceResultStatusTests` |
| `Harness/SubAgentLaunchTests` | `ChildToolset_ResolvesToTheClaudeLeanSurface_WithoutSubAgentToolsOrWriteFile`, `ChildToolset_LocksTheSubAgentToolsAndWriteFile`, `LaunchException_IsInTheFamily_AndKeepsItsDetail`, `ResolveChildToolset`, `SubAgentToolNames` (stay) | `SubAgentChildToolsetTests` |

  Copy the `OneTimeSetUp` rule of Step 7 to the Ambiguous pair, and delete the `Server.Advanced` usings from the moving
  part of `SubAgentLaunchTests`.
- Done when: `Build` 0 errors; `Tests.Server`, `Tests.Tools.Advanced`, `Tests.Engines.Advanced`, `Tests.Harness`
  totals unchanged, 0 failures; `Tests.Ratchets` 0 failures (as Step 7).
- Defaults: as Step 7.
- Lane: implementer-sweep. Effort: S

### Step 9 - Splits that `MoveMember` cannot do (shared instance state)
- Files: `Tests.Engines.Advanced/MassiveRefactoringTests.cs` and new `ExtractMembersToPartialEngineTests.cs`;
  `Tests.Battery.Basic/ScopedOperationLedgerRefusalTests.cs` and new `ScopedOperationLedgerReleaseTests.cs`;
  `Tests.Engines.Advanced/BugFixTests.cs` and new `Tests.Services.Advanced/SyncInterfaceServiceTests.cs`;
  `Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs`
- Depends on: 5
- Effect: text-neutral
- Change: write each new class by hand with copies of the setup and helpers it needs, then delete the methods from the
  source. Massive: `BUG_62_ExtractMembersToPartial_IncludesNamespaceAndUsings` stays behind in the new class (keeps the
  Category and `#pragma warning disable CS8618`). Ledger: `LedgerRelease_ThenUnrelatedWrite_SucceedsAsync` and
  `LedgerFixAll_ThenUnrelatedWrite_SucceedsAsync` go to the new class (copy `SetUp`, `TearDown`, `_workspaceManager`,
  `Ledger`, `PickTwoFiles`, `OpenLedgerTrackingFile`, `ProposeAppendAsync`, `AssertUnrelatedWriteLandedAsync`), which
  gets its own entry in `RealWorkspaceManagerRatchetTests`. BugFix:
  `SyncInterfaceToImplementation_Tool_FileNotInWorkspace_ReturnsNotFoundError` goes to the new class, calling
  `TestServicesAdvanced.Create<AdvancedRefactoringService>(manager).SyncInterfaceTool(..)`.
- Done when: `Build` 0 errors; sum over `Tests.Engines.Advanced`, `Tests.Services.Advanced`, `Tests.Battery.Basic`
  unchanged, 0 failures; `Tests.Ratchets` 0 failures.
- Defaults: unspecified behaviour is a RESCOPE.
- Lane: implementer-senior. Effort: S

### Step 10 - New project `Tests.Tools.Experimental`
- Files: new `RoslynSentinel.Tests.Tools.Experimental/` csproj, `AssemblyInfo.cs`, `LeakDetectorSetUp.cs`,
  `ServerAssemblySetUp.cs`; `RoslynSentinel.slnx`; `Tests.Ratchets/ProcessStateWriteRatchetTests.cs`
- Depends on: 1
- Effect: text-neutral
- Change: csproj copies the property groups and packages of `Tests.Server.csproj`; project references `Common`,
  `Engines.Core`, `Server.Advanced`, `Tests`, `Tests.Support.Basic`, `Tests.Support.Advanced`; global usings
  `NUnit.Framework`, `RoslynSentinel.Common`, `RoslynSentinel.Tests.Support.Basic`. `AssemblyInfo.cs`:
  `[assembly: Parallelizable(ParallelScope.Fixtures)]`. `LeakDetectorSetUp : RoslynSentinel.Tests.WorkingDirectoryLeakDetector`.
  `ServerAssemblySetUp.cs` does what the `Tests.Server` one does; add its path to the allow-list in
  `ProcessStateWriteRatchetTests`. `.slnx` entry beside `Tests.Server`, without copying its `Id`.
- Done when: `Build` 0 errors (restores packages), then `LoadSolution forceReload: true`; `Tests.Ratchets` 0 failures.
- Defaults: any other ratchet that needs a new file listed gets the entry.
- Lane: implementer-senior. Effort: S

### Step 11 - Move into `Tests.Services.Basic`
- Files: 28 files below; the path-keyed baselines
- Depends on: 2, 4, 7, 9
- Effect: text-neutral
- Change: one playbook (`run-playbook` skill), `MoveFile` with `namespaceHandling: update`,
  `addProjectReferences: true`, `addInternalsVisibleTo: true`, then `Build`.
  - from `Tests`: `EditImpactGateWiringTests`, `EditImpactSpanAttributionTests`, `NearMissRejectionTests`,
    `NearMissAutoCorrectTests`, `NearMissStructuredDetailTests`, `ReplaceSnippetNoTypeLeftGuardTests`,
    `ReplaceSnippetRenameLiftTests`, `ReplaceSnippetCrossFileRejectionTests`, `ReplaceSnippetDuplicateApplyTests`,
    `ReplaceSnippetValidateRejectionTests`, `SolutionLoadTimeoutExceptionTests`
  - from `Tests.Tools.Basic`: `GetFileOutlineNestedShapeTests`, `ReplaceSnippetSizeGuardTests`, `BatteryTwentyTests`,
    `MoveFileSetTests`, `UsingDocsTypedMemberTests`, `TestCategoryTaggingToolTests`, `AdminToolsTests`
  - from `Tests.Server`: `RejectedSnippetEditTests`, `ToolErrorMapperFactsTests`, `ToolErrorMapperTargetNotFoundTests`,
    `AmbiguousNameTargetCoreToolTests`, `ErrorPolicyMissingTargetTests`, `ResponseHintsWireShapeTests`,
    `ToolResultErrorMappingTests`
  - from `Tests.Battery.Basic`: `ScopedOperationLedgerReleaseTests`
  - from `Tests.Git`: `GitStatusRenameHintTests`, `GitStatusAttributionFindingsTests`
  Then update the `BatteryTwentyTests`, `MoveFileSetTests` and `ScopedOperationLedgerReleaseTests` paths in
  `RealWorkspaceManagerRatchetTests`. The `docs/known-*.txt` baselines are keyed on file name, so a move changes
  nothing there.
- Done when: `Build` 0 errors; the sum over source projects plus `Tests.Services.Basic` is unchanged, 0 failures in
  all of them; `Tests.Ratchets` 0 failures.
- Defaults: see Execution rules for usings and references. Another baseline `Tests.Ratchets` reports is updated the
  same way (moved, not added).
- Lane: dispatcher with `run-playbook`; ratchet paths by implementer. Effort: M

### Step 12 - Move into `Tests.Services.Advanced`
- Files: 14 files below; `Tests.Services.Advanced.csproj`; the path-keyed baselines
- Depends on: 3, 5, 8, 9, 11
- Effect: text-neutral
- Change: add `<Compile Include="..\RoslynSentinel.Tests.Harness\SubAgentChildArguments.cs" Link="SubAgentChildArguments.cs" />`,
  `Build`, `LoadSolution forceReload: true`, then a playbook as Step 11. Afterwards delete the `ProjectReference` to
  `Tests.Harness` that `MoveFile` adds and the `InternalsVisibleTo` it adds to `Tests.Harness.csproj`, and `Build`:
  - from `Tests.Tools.Advanced`: `ComprehensiveToolTests`, `SubAgentModelRunTests`, `WrapRangeAndGenerationTests`,
    `AdvancedToolsBareNameTests`
  - from `Tests.Asyncify`: `SentinelAsyncifyToolsTests`, `MigrationScanResultTests`, `StaleReadAsyncifyTests`,
    `MsToolAugmentExtractMethodMissTests`
  - from `Tests.Engines.Advanced`: `StaleReadCommentingTests`, `BulkCommentHostCheckTests`, `MassiveRefactoringTests`,
    `AdvancedServiceResultStatusTests`
  - from `Tests.Harness`: `SubAgentLaunchTests`
  - from `Tests.Server`: `AmbiguousNameTargetToolTests`
  Update the `StaleReadCommentingTests`, `BulkCommentHostCheckTests`, `StaleReadAsyncifyTests` and
  `SentinelAsyncifyToolsTests` paths in `RealWorkspaceManagerRatchetTests`.
- Done when: as Step 11, for `Tests.Services.Advanced`; no `ProjectReference` to `Tests.Harness` or `Tests.Server`.
- Defaults: as Step 11.
- Lane: dispatcher with `run-playbook`; ratchet paths by implementer. Effort: M

### Step 13 - Move into `Tests.Tools.Experimental`
- Files: 10 files below; the new csproj; the path-keyed baselines
- Depends on: 6, 10, 12
- Effect: text-neutral
- Change: add `<Compile Include="..\RoslynSentinel.Tests.Server\RefusalRetryCallAssertions.cs" Link="RefusalRetryCallAssertions.cs" />`,
  `Build`, `LoadSolution forceReload: true`, then a playbook as Step 11. Afterwards delete the `ProjectReference` to
  `Tests.Server` that `MoveFile` adds and the `InternalsVisibleTo` it adds to `Tests.Server.csproj`, and `Build`. From
  `Tests.Server`: `CodeTransformMethodToPropertyTests`,
  `CodeTransformMissFileClassTests`, `CodeTransformMissMethodTypeTests`, `CodeTransformToolsOutcomeTests`,
  `CodeTransformToolsRoslynTests`, `DeclarationNotFoundHintReachesResponseTests`,
  `MsToolAugmentGenerateToStringMissTests`, `SyntaxUpgradeEngineMissTests`, `ThreadSafetyEngineMissTests`,
  `CodeTransformMissFixtureBase`.
- Done when: `Build` 0 errors; `Tests.Server` plus `Tests.Tools.Experimental` totals unchanged, 0 failures in both;
  `Tests.Ratchets` 0 failures; no `ProjectReference` to `Tests.Server`.
- Defaults: as Step 11.
- Lane: dispatcher with `run-playbook`. Effort: S

### Step 14 - Ratchet for the success condition
- Files: `Tests.Ratchets/TestSourceScan.cs`, `ServiceTestsNameNoToolClassRatchetTests.cs`, new
  `ServiceTestPlacementRatchetTests.cs`; new `docs/known-service-tests-outside-services.txt`
- Depends on: 11, 12, 13
- Effect: behaviour-changing for contributors: a new service test outside `Tests.Services.*` fails the ratchet
- Change: move the production tool-class scan (`ScanProductionClasses`, `ProductionProjectDirs`, `ScannedClass`,
  `ToolTypeAttribute`, `ToolMethodAttribute`, `ToolsProjectPrefix`, `ServerAdvancedProject`, `TestSideToolNames`) into
  `TestSourceScan`, used by both ratchets. New ratchet per Decision Q10; a file holds a test when a method has `[Test]`,
  `[TestCase]` or `[TestCaseSource]`; tool-class names include `BatteryToolFactory` and `TestToolsAdvanced`. Exempt
  projects: `Tests.Services.*`, `Tests.Support.*`, `Tests.Git`, `Tests.Git.ProcessState`,
  `Tests.Tools.Basic.BuildRunTest`, `Tests.Ratchets`. Baseline line: `<repo path> | <reason>`; a line without a reason
  fails, a stale line warns. The baseline is hand-kept because each line needs a judged reason and a generated one
  would absorb new offenders. The failure message gives the `MoveFile` call (`Services.Advanced` classes to
  `Tests.Services.Advanced`, all others to `Tests.Services.Basic`) and the baseline line to add when the file is not a
  service test.

  Expected baseline lines:

| File | Reason |
| --- | --- |
| `Tests.Common/ToolErrorDetailTests.cs` | tests `Common`'s `ToolErrorDetail`; compares it with `ToolErrorMapper` |
| `Tests.Harness/WorktreeTeardownTests.cs` | tests `GitWorktreeManager`; service names only set up the run |
| `Tests.ModelEval/KnownArgSetsTests.cs` | tests ModelEval's shipped argument sets |
| `Tests.Server/AmbiguousChangeSignatureHintTests.cs` | asserts a tool's ambiguous-target hint |
| `Tests.Server/AmbiguousGetCallGraphHintTests.cs` | asserts a tool's ambiguous-target hint |

  All six tests are plain tests in `Tests.Ratchets` with no fixture.

| Test (`ServiceTestPlacementRatchetTests`) | Asserts | Pass |
| --- | --- | --- |
| `TestsOutsideServiceProjects_AreNotServiceOnly` | flagged files minus baseline; service-class set non-empty | empty list |
| `Detector_FlagsServiceClassWithoutToolClass` | synthetic source naming a service class | 1 offender |
| `Detector_IgnoresFileNamingAToolClass` | same plus a tool class | 0 |
| `Detector_IgnoresRecordStringAndComment` | record name, string and comment only | 0 |
| `Detector_IgnoresEnumInterfaceAndException` | only an enum, an interface and a `*Exception` name | 0 |
| `Baseline_LineWithoutReason_IsRejected` | synthetic baseline line with no reason | 1 error |

- Done when: `Tests.Ratchets` 0 failures, total 6 higher than baseline.
- Defaults: a flagged file outside the expected list that is a service test by Decision Q5 is a RESCOPE; one that is
  not gets a baseline line with its reason (report it).
- Lane: test-writer. Effort: S

### Step 15 - Verify and close
- Files: docs below
- Depends on: 14
- Effect: text-neutral
- Change: run the 12 projects plus `Tests.Tools.Experimental` and compare with Step 1; run
  `scripts/Generate-ArchitectureMap.ps1`; update the roadmap (5.2b, Progress row, the new project), `TODO.md` and
  `INBOX.md` (the 5.2b entry; the false `ThrowIfOpen` claim), `plan_tool_boundary_design.md` (plan 4),
  `reference_nunit5_test_conventions.md` (`Services.Advanced` is no longer empty),
  `reference_not_found_error_inventory.md` (moved test files).
- Done when: totals are baseline plus 6, 0 failures; docs committed.
- Defaults: -
- Lane: dispatcher. Effort: S

## Out of scope
New service methods (`GenerateMapping`, a `CodeTransform` service), rewriting Git-layer tests, moving `BuildRunTest`.

## Risks and open decisions
None open. The defaults in Decision (Q6, Q9, Q10, `ResponseHints`, copied helpers) may be reclassified by the owner.

Unverified: nothing has been compiled against the destination projects (internal members, transitive packages); Steps
11-13 catch that in the `MoveFile` build check. Whether the Ambiguous assertions hold without the tool-surface hooks
(Step 7 fallback). Whether the Experimental fixtures need more server start-up state (Step 13 tests show it).

Overlap (2026-12-23): the merge seen at design time is committed. The Phase 6c hub families run was active; re-run
`scripts/Verify-PlanAnchors.ps1` before starting.
