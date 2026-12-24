# Plan: Move tests off PersistentWorkspaceManager onto FakeWorkspaceManager, and cut redundant disk loads

**Status:** IMPLEMENTED 2026-12-05. Steps 1-10 applied here; [plan_test_workspace_fake_migration_remainder](plan_test_workspace_fake_migration_remainder.md) did the rest, replaced Step 11 and dropped Step 12.

## Problem
609 test sites build a real `PersistentWorkspaceManager` (PWM) through `TestEngines.PersistentWorkspaceManager`
(`RoslynSentinel.Tests.Support.Basic/TestEngines.cs:50`). Each call builds a fresh DI container (`:34-47`).
Classification of every PWM-constructing test file, 2026-12-04, by five read-only passes:
- About 226 files only hand the PWM an in-memory solution via `SetTestSolution` and never load MSBuild. They
  pay the container cost, and a real Apply still writes to disk (`RoslynSentinel.Common/PersistentWorkspaceManager.cs:2395`)
  at the bare relative paths `TestSolutionBuilder` gives documents (`RoslynSentinel.Tests/TestSolutionBuilder.cs:61-85`).
  That is why 73 Battery.Advanced and 22 Tests.Basic classes carry `[NonParallelizable]` plus
  `WorkingDirectoryLeakGuard` SetUp/TearDown calls (e.g. `RoslynSentinel.Tests.Battery.Advanced/BatteryEightTests.cs:14-30`).
- About 60 files MSBuild-load an on-disk `TestSolutionFixture` copy of `Samples/ContosoOrders` (2 projects,
  6 small files), mostly once per test. `TestSolutionFixture.AddFileToSolution` reloads the whole solution by
  default (`RoslynSentinel.Tests/TestSolutionFixture.cs:104-115`, `reloadSolution = true`); about 75 call sites
  seed a file right after the first load, which is a second full load per test.
- Nightly 6fb63306 fixture times (roslynsentinel-21, `scripts\Get-TestRunTimings.ps1 -View Fixtures`):
  Tools.Basic RunTestTests 670 s, CreateFileDeleteFileTests 284 s, SearchModeTests 148 s, MoveFileSetTests 106 s,
  MoveFileTests 90 s, PathCaseLookupRegressionTests 83 s.

## Decision
Three tiers, cheapest first:
1. **Swap as-is** (Steps 2-7): files whose tests use only what `FakeWorkspaceManager`
   (`RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`) implements move to `FakeWorkspaceManager.ReadWrite()`.
   ReadWrite, not ReadOnly, for every swapped file: a superset, so a read-only misclassification cannot fail a test.
   The 95 leak-guarded classes then drop `[NonParallelizable]` and the guard calls (roslynsentinel-90's step, folded in
   as commit 2 of their slices).
2. **Cut disk loads** (Steps 8-9): seed files before the first load instead of reloading; share one loaded
   fixture per class where tests are read-only after load.
3. **Extend the fake / redesign sharing** (Steps 10-12): small fake extensions unlock the C-bucket files; a shared
   workspace with per-test independent files needs a design session.

Classification buckets used below: A-RO (no apply), A-RW (applies, asserts on results or solution text), B (test-side
change), C (needs a fake extension), D (needs real PWM/disk). Per-file lists live in the steps.

## Execution rules
- Run mode: Direct - the swaps are mechanical sweeps with a revert-on-failure default; the main session dispatches
  implementer-sweep per slice, builds, runs the slice's projects and commits.
- `Build` 0 errors before every commit; one `Build`/`RunTest` at a time (bin/obj shared). Baseline: 0 failures;
  known nightly failures at 6fb63306 are the 5 in the SessionStart notice.
- Commit trailer `Plan: plan_test_workspace_fake_migration`; `Git(scope: listed)`; Co-Authored-By.
- Swap pattern (every A slice), via `ReplaceSnippet` batch per file plus `UsingDirective` add `RoslynSentinel.Tests.Fakes`:
  - `Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance)` and
    `Battery.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance)` -> `FakeWorkspaceManager.ReadWrite()`.
  - A field or local typed `PersistentWorkspaceManager` -> `FakeWorkspaceManager` (or `IWorkspaceManager`).
  - Leave a now-unused `using Microsoft.Extensions.Logging.Abstractions;` only if other code uses it.
- **Revert-on-failure default:** after a sweep, any file that fails to compile for a reason other than the swap
  pattern, or whose tests fail, goes back to the PWM (`Git` restore of that file is a shell route; prefer re-applying
  the reverse snippet) and is listed in this plan under "Deferred files" with the first failure line. No fixes inside a sweep.
- Overlap: roslynsentinel-90 (NonParallelizable test reduction) owns its Phase 1b/1c and Phase 2 files, and will not
  edit the 95 files below; its user approved the combined two-commit slices. roslynsentinel-21 (Slow serial test tail)
  owns `RoslynSentinel.Tests.Tools.Basic/RunTestTests.cs`; send it `HOLD` before Step 8 touches that file.

Tiers are 0-based in `.claude/implementer-tiers.json`: D1 = 3 files, 15 edits, 35 tool calls; S3 = 2 ops, 200 files,
500 sites, 14 projects, 30 tool calls. The tool-call cap binds a sweep: pack `batchEdits` items across files (20 per call).

| Step | Files | Edits/sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 1 | 1 | 1 | D1 | direct (main session) |
| 2 commit 1 | 23 | 83 sites (71 calls, 12 fields), 2 ops | 1 | S3 | implementer-sweep |
| 2 commit 2 | 24 | ~150 (73 attrs, guard calls, comments) | 1 | S3 | implementer-sweep |
| 3 | 1 | 1-2 | 1 | D1 | implementer |
| 4a commit 1/2 | 22 | ~22 sites / ~66 | 1 | S3 | implementer-sweep |
| 4b, 4c | 23 + 22 | ~25 sites each | 1 | S3 | implementer-sweep |
| 5a, 5b | 25 + 24 | ~50 sites each | 1 | S3 | implementer-sweep |
| 6 | 6 | ~8 | 1 | S1 | implementer-sweep |
| 7a, 7b | 21 + 21 | ~60 sites each | 1 | S3 | implementer-sweep |
| 8 | 1-3 per slice | per file | 1 | D1 | implementer (MoveFileSet: implementer-senior) |

## Steps

### Step 1 - Make the fake's 3-arg LoadSolutionAsync throw
- Files: `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs` (`:349`,
  `public Task LoadSolutionAsync(string solutionPath, string? baseRepoDir, TimeSpan timeout, CancellationToken cancellationToken = default) => Task.CompletedTask;`)
- Depends on: none
- Effect: text-neutral for passing tests; a test that loads a fixture into a fake now fails instead of passing with nothing loaded.
- Change: body -> `throw new NotImplementedException("FakeWorkspaceManager has no disk load; use SetTestSolution or InMemoryWorkspace.")`.
- Done when: Build 0 errors; RunTest on RoslynSentinel.Tests, Tests.Basic, Tests.Tools.Basic, Tests.Battery.Basic shows no new failure.
- Defaults: if any test fails, restore the no-op, add `// TODO` naming the failing tests at `:349`, and list them under Deferred files.
- Effort: S

### Step 2 - Battery.Advanced swap (commit 1) and parallel enable (commit 2)
- Files (23, A-RW): BatteryEightTests, BatteryElevenTests, BatteryFifteenTests, BatterySevenTests, BatterySixTests,
  BatterySeventeenTests, BatterySixteenTests, BatteryTenTests, BatteryThirteenTests, BatteryThirtyEightTests,
  BatteryThirtyFiveTests, BatteryThirtyNineTests, BatteryThirtySevenTests, BatteryThirtySixTests, BatteryThirtyTests,
  BatteryThirtyTwoTests, BatteryTwelveTests, BatteryTwentyEightTests, BatteryTwentyFiveTests, BatteryTwentySixTests,
  BatteryTwentySevenTests, BatteryFourteenTests, BatteryNineTests (all `RoslynSentinel.Tests.Battery.Advanced/*.cs`).
  Concrete-typed fields to retype: BatteryFifteenTests `:15,84,155`, BatteryFourteenTests `:17,74,129,194`,
  BatterySeventeenTests `:19`, BatterySixteenTests `:18,97,156`, BatteryThirtyTests `:22`.
- Depends on: Step 1
- Effect: text-neutral (test-only).
- Change: commit 1 = swap pattern. Commit 2 (after commit 1 is green) = in the same 23 files plus BatteryFiveTests
  (after Step 3), remove `[NonParallelizable]`, its "Runs exclusively ... WorkingDirectoryLeakGuard" comment line and the
  `WorkingDirectoryLeakGuard.DeleteLeakedSourceFiles();` calls (a TearDown left with only `_workspaceManager?.Dispose();` stays).
- Done when: Build 0 errors; RunTest RoslynSentinel.Tests.Battery.Advanced green after each commit; commit 2 run twice
  (parallel fixtures) with no new failure, and `LeakDetectorSetUp` reports no leaked files.
- Defaults: revert-on-failure per file; a parallel-only failure in commit 2 restores `[NonParallelizable]` on that class
  with a comment naming the failure (CLAUDE.md: comment a test that fails only on parallel runs).
- Effort: M

### Step 3 - BatteryFiveTests disk assertion
- Files: `RoslynSentinel.Tests.Battery.Advanced/BatteryFiveTests.cs` (`:330` `System.IO.File.ReadAllText(path);`)
- Depends on: Step 1
- Effect: text-neutral.
- Change: assert on the workspace document text (`GetDocumentTextAsync` on the manager) instead of disk, then apply the swap pattern.
- Outcome 2026-12-04: misclassified - the `File.ReadAllText` hit is inside a test-input source string, so the file is A-RW;
  swapped as-is, and its NP/guard removal rides in Step 2 commit 2.
- Done when: Build 0 errors; RunTest filter `BatteryFiveTests` green.
- Defaults: if the test's subject is the disk write itself, leave the file on the PWM and list it under Deferred files.
- Effort: S

### Step 4 - Tests.Basic swaps
- Files (`RoslynSentinel.Tests.Basic/*.cs`):
  - 4a, the 22 leak-guarded engine fixtures (combined slice with roslynsentinel-90, two commits as in Step 2):
    B03_SolutionStructureEngine_ValidMemberAccess, BasicRefactoringEngineTests, BatteryDiagnosticEngineTests,
    DependencyEngineTests, DependencyEngineGapTests, InventoryEngineTests, MemberRefactoringEngineTests,
    MsToolAugmentEngineTests, RefactoringEngineGapTests, RefactoringEngineTests, SemanticSearchEngineTests,
    SolutionManagementEngineTests, SolutionStructureEngineTests, SolutionStructureEngineTests2,
    StructuralRefinementEngineTests, SymbolNavigationEngineTests, SymbolNavigationEngineGapTests, SyntaxUpgradeEngineTests,
    SyntaxUpgradeEngineGapTests, ThreadSafeLockGotchaTests, ThreadSafetyEngineTests, ValidationEngineTests.
  - 4b (A-RO rest): AddBracesNullReturnRegressionTests, AmbiguousNameTargetStep9Tests, CallGraphNullReturnRegressionTests,
    CheckThenActOnDictionaryTests, CircularTypeReferenceTests, DoubleCheckedLockingTests, GenericContainerNameTests,
    IntelligenceTests, MassiveStructuralTests, MemberNotFoundDetailTests, MsToolAugmentEncapsulateFieldMissTests,
    MsToolAugmentErrorCodeTests, NamespacePathMismatchTests, ThreadSafetyEngineExtendedTests, plus 4c overflow.
  - 4c (A-RW rest): AddMemberCallBindingTests, AddMemberManyCallBindingTests, AddMembersAsyncTests,
    AddUsingDirectiveFormatCharacterizationTests, BasicRefactoringEngineFormatCharacterizationTests, BasicRefactoringTests,
    BH05_ConvertLockOverloadBugTests, Bug53MakeMethodThreadSafeRegressionTests, ChangeSignature*Tests (11 files),
    ExtractConstantTests, ExtractInterfaceNewRootTests, ExtractLocalVariableTests, InlineVariableTests,
    MemberNameEventIndexerAnchorTests, MemberRefactoringTests, MsToolAugmentEngineFormatCharacterizationTests,
    PathCaseCallerSuppliedTests, ProjectStructureNormalizeCharacterizationTests, RefactoringEngineFormatCharacterizationTests,
    SortMembersNoOpTests, SyntaxUpgradeNormalizeCharacterizationTests, UseFieldBackedPropertiesFormatCharacterizationTests.
    Split 4b/4c so each slice has <= 25 files.
- Depends on: Step 1
- Effect: text-neutral.
- Change: swap pattern; 4a also commit 2 as in Step 2. About 15 files hold the concrete type (e.g.
  `AddUsingDirectiveFormatCharacterizationTests.cs:26`, `MsToolAugmentEngineTests.cs:13`): retype.
- Done when: Build 0 errors; RunTest RoslynSentinel.Tests.Basic green after each commit (4a commit 2 run twice).
- Defaults: revert-on-failure per file.
- Effort: M

### Step 5 - Tests.Advanced swaps
- Files (`RoslynSentinel.Tests.Advanced/*.cs`, 49 A-RO by classification, not run-verified): AmbiguousNameTargetTests,
  AmbiguousNameTargetStep9AdvancedTests, ApiGenerationEngineTests, AsyncOptimizationEngineTests,
  AsyncOptimizationRegressionTests, AsyncSafetyEngineTests, Bug578RegressionTests, BugHuntSevenTests, BugHuntTests,
  CodeGenerationTests, ConvertToNullCoalescingTests, ConvertToSwitchTests, DeepFunctionalVerificationTests,
  DiscoveryEngineTests, ErrorCodeFollowsCauseEngineTests, ExhaustiveRefactoringTests, FinalRegressionTests,
  GranularFilteringTests, MappingEngineTests, MassiveIntelligenceTests, MassiveModernizationTests, MassiveQualityTests,
  ModernizationIntegrationTests, ModernizationTests, NewFeaturesTests, NewImplementationsTests, PerformanceEngineTests,
  QualityTests, RefactoringTests, RemoveNodeCharacterizationTests, SeededEngineFindingTests, SentinelAccuracyTests,
  StubImplementationTests, and the 16 *CharacterizationTests / ConvertToClassNewNodeTests EOL files
  (AdvancedRefactoringNormalize, AdvancedStructuralFormat, AdvancedStructuralNormalize, AsyncOptimizationNormalize,
  CodeGenerationEngineFormat, CodeHealingStyleNormalize, ConvertExpressionBodyFormat, ConvertToClassNewNode,
  IDEStyleSimplifyMemberAccess, InstrumentationEngineFormat, LogicOptimizationNormalize, MappingEngineInvertAssignments,
  MappingNormalize, ModernizationNormalize, MoveTypeToOuterScopeFormat, PocoEditNormalize). 5a/5b <= 25 files each.
- Depends on: Step 1
- Effect: text-neutral.
- Change: swap pattern. `BugFixTests.cs` stays on the PWM (one test calls `GetHealthComponents()` at `:77`).
- Done when: Build 0 errors; RunTest RoslynSentinel.Tests.Advanced green.
- Defaults: revert-on-failure per file.
- Effort: M

### Step 6 - RoslynSentinel.Tests swaps
- Files (`RoslynSentinel.Tests/*.cs`): CompileGateRejectionSizeTests, CompilerErrorLookupHelperTests,
  EditImpactAnalyzerTests, NearMissDisplayTests, ObservedContentLedgerStoreTests, StructureTests.
- Depends on: Step 1. Effect: text-neutral. Change: swap pattern.
- Done when: Build 0 errors; RunTest RoslynSentinel.Tests no new failure.
- Defaults: revert-on-failure per file. Effort: S

### Step 7 - Tools.Basic swaps
- Files (`RoslynSentinel.Tests.Tools.Basic/*.cs`), A-RO: AugmentToolsTests, BatteryEighteenTests,
  BuildDiagnosticsAttributionFindingsTests, BuildToolResultShapeTests, ConstructionSiteFindingsTests,
  ConstructorParameterCallSiteFixupTests, DocumentationToolsTests, EnvelopeLargeResultPagingTests,
  ExtractMethodAsyncHandlingTests, FailureMessageNextStepTests, FindReferencesAmbiguityToolTests,
  FindReferencesIncludeTestsTests, GetFileOutlineNestedShapeTests, GetLargeResultTests, LargeResultMissTests,
  ListAllIncludeTestsTests, LocateSymbolIncludeTestsTests, MemberLocalFunctionViewTests, MemberNotFoundEvidenceTests,
  MemberViewAmbiguityToolTests, OutlineEnumMemberTests, ReadFilePagingLoopTests, ReadNavigationRecordsObservedTests,
  RegressionTests, ResidualMentionDetailPagingTests, SearchNamespaceDocCommentIdTests, SearchSolutionTextIncludeTestsTests,
  SearchSolutionTextRecoveryHintTests, SequenceLargeResultPagingTests, SolutionPathMissTests,
  SurfaceAwareHintsBuildTestingTests, TestFactoryResolveTests, TestInstanceLauncherTests, TestInstanceStopMissTests,
  WorkspaceLookupMissTests, ZeroHitSearchHintToolTests; A-RW: NamedArgumentsToolTests, DocCommentIdNotFoundCandidateTests,
  RenameSymbolMissingParameterListTests, RealProjectPatternTests, MoveMemberToolMultiAgentRefusalTests.
  (ApplyDiffSizeGuardTests is already in-memory; its PWM sites are inside a comment block at `:114`.)
- Depends on: Step 1
- Effect: text-neutral.
- Change: swap pattern only. Most of these build a temp dir and csproj nothing reads back
  (e.g. `FindReferencesAmbiguityToolTests.cs:33-51`); leave that scaffolding, add `// TODO temp dir unused after fake swap`.
  `ResolveSymbolAsync`/`TrackSymbol` throw in the fake, so expect a few reverts.
- Done when: Build 0 errors; RunTest RoslynSentinel.Tests.Tools.Basic no new failure.
- Defaults: revert-on-failure per file. Effort: M

### Step 7c - Tools.Advanced and Battery.Basic swaps
- Files: `RoslynSentinel.Tests.Tools.Advanced/` AdvancedToolsTests, AnalyzerRulesToolLevelTests, AsyncThreadingToolsTests,
  BatteryNineteenTests, BatteryThirtyOneTests, BatteryThirtyThreeTests, BatteryTwentyOneTests, BatteryTwentyThreeTests,
  CancellationPropagationTests, DescribeAdvancedToolOptionsToolTests, ScanDetectorRuleMapTests, ToolGapsTests,
  TestFactoryResolveAdvancedTests (`:26` field retype); `RoslynSentinel.Tests.Battery.Basic/BatteryFourTests.cs`.
- Depends on: Step 1. Effect: text-neutral. Change: swap pattern.
- Follow-up commit (as Step 2 commit 2): BatteryNineteen, BatteryTwentyOne, BatteryTwentyThree, BatteryThirtyOne,
  BatteryThirtyThree drop `[NonParallelizable]` and the leak guard (they exist only for cwd writes, comment at
  `BatteryTwentyFourTests.cs:17`); BatteryTwentyFour keeps both (tool-level writes).
- Done when: Build 0 errors; RunTest Tests.Tools.Advanced and Tests.Battery.Basic no new failure (follow-up run twice).
- Defaults: revert-on-failure per file. Effort: S
- Not swapped: BasicRefactoringNameMissTests (`:122-230` assert `WorkspaceVersion`, vacuous on the fake until Step 10),
  BatteryTwentyFourTests and ComprehensiveToolTests (Step 10), BlobIntegrityInvariantTests (D).

### Step 8 - Seed before the first load (Tools.Basic)
- Files: MoveFileSetTests (20 default-reload sites), MoveFileTests (15), UndoChange* (6), CreateFileDeleteFileTests (4),
  EditEffectSliceFourTests (3), EditEffectEmitterTests `Setup`, SemanticFindReplace* `SeedAsync`, MemberAddManyUndoTests,
  ChangeNamespaceTests (`:28,31` double load), EolInheritanceTests, WholeFileApplyResultShapeTests. RunTestTests (15) only
  after roslynsentinel-21 releases it.
- Depends on: none (independent of Steps 1-7)
- Effect: text-neutral.
- Change: where a test (or its helper) loads and then immediately calls `AddFileToSolution`/`ModifyFileInSolution` with the
  default reload, move the seeding before the first `LoadSolutionAsync` with `reloadSolution: false`, or pass
  `reloadSolution: false` to all but the last seed. Change the helper once where sites share one.
- Done when: Build 0 errors; RunTest filter on the slice's classes green; fixture time from the trx noted in this plan.
- Defaults: a seed whose test asserts drift, watcher or reload behaviour stays as it is.
- Effort: M

### Step 9 - One loaded fixture per class where tests are read-only after load
- Files: BuildScopeFullBuildTests (`:75-185`, same slnx, read-only builds), TestSolutionFixtureRestoreTests,
  PathCaseLookupRegressionTests (one harness per path spelling instead of per test), LoadSolutionPathSanitizationTests
  (the real-disk test).
- Depends on: none
- Effect: text-neutral. Change: `[OneTimeSetUp]` fixture + load, `[OneTimeTearDown]` dispose; class stays
  non-parallel or `ParallelScope.Fixtures`.
- Done when: Build 0 errors; RunTest on each class green twice.
- Defaults: a class with any mutating test keeps per-test fixtures. Effort: M

### Step 9b - Drop dead MSBuild loads (Battery.Basic, Server)
- Files: `RoslynSentinel.Tests.Battery.Basic/PreviewInstanceMoveCallSitesTests.cs` (`:1136-1141` loads then
  immediately calls `SetTestSolution`), ScopedOperationLedgerBlockingTests and ScopedOperationLedgerRefusalTests
  (`ReadWrite()` + `InMemoryWorkspace`; the fake has the ledger gate), UnrecoverableBreakerTests and
  ScopedLedgerOperatingModeTests (keep the real PWM, replace the load with `SetTestSolution` over temp-dir files).
  Server host fixtures (real PWM from DI, workspace incidental): LargeResultOffloadFilterTests (`:43-58`),
  ToolCallEchoFilterTests, ToolParameterAliasTests, WirePathRelativize*, RelativePathInputAuditTests,
  GetFileOutlinePaging*, ErrorPolicySymbolNotFoundPipelineTests, ToolArgumentCaseNormalizationTests, HaltStampFilterTests,
  WorkspaceStaleStampFilterTests, OrientationBreakerFilterTests: replace `LoadSolution` with `SetTestSolution` plus
  `SolutionPath` on the DI-resolved PWM (`GetSolutionRoot` is `CurrentSolution.FilePath ?? SolutionPath`,
  `PersistentWorkspaceManager.cs:1700`). Server status files (LoopLatchTests, McpServerStatusWireSizeTests,
  ServerStatusCompilationWarmupTests, ServerStatusSettingsTests, ToolTelemetryTests) pass `null` for the reload-failure
  provider where the test does not need it.
- Depends on: none. Effect: text-neutral.
- Done when: per slice, Build 0 errors and the slice's classes green twice; Server fixture times from the trx noted here.
- Defaults: a test that asserts load, reload or MSBuild behaviour keeps its load. `McpTasksHarnessBulkCommentTests` and
  `OrientationBreakerTests` stay as they are. Effort: M
- Server tail (roslynsentinel-21, nightly 6fb63306): ToolParameterAliasTests 77.6 s (35 tests; at least 7 table tests
  never touch the host: `:266,274,282,323,350,606,677`, which can move to a host-free class), RelativePathInputAuditTests 23.9 s,
  OrientationBreakerFilterTests 17.9 s, HaltStampFilterTests 16.4 s, LargeResultOffloadFilterTests 15.1 s.

### Step 10 - Fake extensions that unlock C files
- Files: `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`, `RoslynSentinel.Tests/Fakes/InMemoryWorkspace.cs`, plus the unlocked test files.
- Depends on: Steps 2-7 landed (the fake gains users first, so a regression in an extension is visible).
- Change, one slice each, with the files it unlocks:
  - `WorkspaceVersion` increments on a successful apply - BatteryTwenty and AdminTools tests using it.
  - Multi-project `InMemoryWorkspace` (wire `TestSolutionBuilder.CreateTwoProjectSolution`) - SemanticFindReplaceConstructionTests
    (`:157-165`), ListSolutionItemsAllTests (also needs `GetSolutionFolderItems`).
  - `IWorkspaceReloadFailureProvider` - `RoslynSentinel.Tests/WorkspaceReloadFailureTests.cs` (17 tests).
  - Delete-aware validation parity (PWM passes `deletePaths`, `PersistentWorkspaceManager.cs:2102`) - ApplyDeleteValidationTests.
  - `LoadSolutionAsync(path)` error-path parity - LoadSolutionPathSanitizationTests (5 tests).
  - Disk-drift simulation hook - StaleReadCommentingTests, StaleReadAsyncifyTests, StaleReadBatchEngineTests (hypothesis: may stay D).
- Done when: per slice, Build 0 errors and the unlocked files green on the fake.
- Defaults: an extension that needs production behaviour copied (like the stale-read copy noted at
  `FakeWorkspaceManager.cs:229`) is a RESCOPE - keep that file on the PWM.
- Effort: M

### Step 11 - Absolute per-fixture temp paths in TestSolutionBuilder
- Files: `RoslynSentinel.Tests/TestSolutionBuilder.cs` (`:61-85`, `filePath: doc.name`).
- Depends on: Steps 2-7 (fewer real-PWM users left).
- Change: give documents an absolute path under a per-solution scratch dir (roslynsentinel-90's idea), so the remaining
  real-PWM `SetTestSolution` users stop writing into the working directory and can drop the leak guard.
- Done when: DS - blast radius (every `CreateSolutionWithProject` caller asserting a bare `Test.cs` path) not measured.
- Effort: DS

### Step 12 - Shared workspace with per-test independent files (design)
- Scope: about 26 Tools.Basic disk files classed S-UNIQUE (CreateFileDeleteFileTests ~40 of 56 tests, MoveFile*,
  UndoChange*, EolInheritance, WholeFileApplyResultShape, SemanticFindReplace*).
- Sketch: one `TestSolutionFixture` + loaded PWM per class in `[OneTimeSetUp]`; the fixture copy gains N independent
  scratch files (own namespace and type, no cross-references, e.g. `ContosoOrders.Core/Scratch/Scratch01.cs`..) or per-test
  folders for MoveFile; each test leases one and asserts only on it. Alternative (hypothesis): load the MSBuild solution once,
  and give each test a fresh PWM via `SetTestSolution(sharedSolution)` over its own copied directory.
- Open questions for the design session: ledger and edit-attribution state accumulating across tests in one manager
  (multi-agent refusals), watcher events from sibling tests, relative instead of absolute `WorkspaceVersion` assertions,
  undo history, whole-solution assertions (diagnostic counts, file listings) to exclude, and parallelism inside the class.
  A production `File.Exists` seam (`WholeFileWriteService.cs:51`, `WorkspaceFileEditService.cs:454,483,2662`,
  `MoveSetPlanner.cs:83,109,114`) would move about 20 of these to the fake instead.
- Effort: DS

## Deferred files
- `RoslynSentinel.Tests.Basic/RefactoringEngineFormatCharacterizationTests.cs` (Step 4c): reverted to the PWM.
  `ConstructorCascade_CallerInClassFile_CrlfDocument_ResultHasNoBareLineFeed` fails on the fake with
  `Assert.That(ChangeFor(result, "Svc.cs").Replace("\r\n", ""), Does.Not.Contain("\n"))`: the test relies on the PWM's
  EOL backstop (Step 10 candidate, or keep on the PWM).
- Step 7 not swapped (compile): `BuildDiagnosticsAttributionFindingsTests.cs` (casts the manager to
  `IEditAttributionLedgerProvider`, `:58,68`), `ZeroHitSearchHintToolTests.cs` (`SetTestSolutionRoot`, `:64`),
  `SurfaceAwareHintsBuildTestingTests.cs:246,264` (passed where `IEditAttributionLedgerProvider` is required),
  `TestFactoryResolveTests.cs:101` (non-NullLogger argument). Step 10 candidates: an attribution-ledger provider on the fake.
- Step 7 excluded before the sweep (PWM is the subject or a disk load): ReadNavigationRecordsObservedTests (comment `:21`),
  FailureMessageNextStepTests and SolutionPathMissTests (LoadSolution tool paths), NamedArgumentsToolTests (one disk test),
  SearchSolutionTextIncludeTestsTests and SearchSolutionTextRecoveryHintTests (`solutionPath:` argument).
- Reverted after the test run (revert-on-failure): `RoslynSentinel.Tests/CompilerErrorLookupHelperTests.cs`
  (`DescribeAsync_CancelledToken_PropagatesOperationCanceledException`: the fake does not observe the token),
  `DocumentationToolsTests.cs` (`ProjectDoc_RateLimited_IsRateLimited`: the fake's `CheckRateLimit` never refuses),
  `BatteryEighteenTests.cs` (`GetWorkspaceHealth_NoSolution_ReturnsReport`: fake throws on `GetHealthComponents`), and the
  single fresh-manager calls in `RealProjectPatternTests.GetWorkspaceHealth_NoSolutionLoaded_ReportsNoSolutionButOperational`
  and `RegressionTests.GetWorkspaceHealth_NoSolutionLoaded_IsOperationalTrue_HasLoadedSolutionFalse` (same reason).

## Progress
- 2026-12-04: swaps applied and green - Battery.Advanced 23 files (349/349), Tests.Advanced 49 files (1406/1406),
  Tests.Basic 66 files (2726 pass; only failures the reverted file above and the known nightly
  `Splice_LfFileWithoutBom_KeepsLfAndIsIdempotent`). Step 1 applied, not yet run against Tests, Tools.Basic, Battery.Basic.

- 2026-12-04 Step 8 (edits, untested until the next build window): seeds moved before the single load in MoveFileTests
  (13 tests), MoveFileSetTests (9), UndoChangeTests (6), UndoChangeConcurrentEditTests (`SeedAsync`, 10 callers),
  MemberAddManyUndoTests (`OpenOnDiskAsync`), EditEffectEmitterTests and EditEffectSliceFourTests (`Setup`),
  SemanticFindReplaceConstructionTests (`SeedAsync`, `SeedGizmoFixtureAsync`), SemanticFindReplaceNullForgivingTests
  (`SeedAsync`); redundant first load removed in ChangeNamespaceToolTests (`LoadWithFilesAsync`). Already single-load,
  no change: EolInheritanceTests, WholeFileApplyResultShapeTests, SemanticFindReplaceToolTests,
  UndoChangeCreatedAndValidationTests. Left: `MoveFileSetTests.UndoChange_RestoresWholeSetAsync` (seeds in a loop),
  two EditEffectSliceFour tests whose seed would have to move into a Setup shared by the class, RunTestTests (owned by
  roslynsentinel-21). CreateFileDeleteFileTests has only 2 seed-after-load sites; its real cost is one load per test (Step 12).
- Step 9: PathCaseLookupRegressionTests mutates files (ReplaceSnippet, ApplyDiff) per test, so per-spelling sharing
  needs unique files: moved to Step 12.

- 2026-12-04 Step 9 (edits): BuildScopeFullBuildTests writes and loads its fixture once per class; TestSolutionFixtureRestoreTests
  shares a default and a restored fixture per class (one `dotnet restore` instead of two). Step 9b: dead load removed from
  PreviewInstanceMoveCallSitesTests. ScopedOperationLedgerBlocking/RefusalTests stay on the real manager: they assert the write
  reached disk, and the fake's ledger gate is a copy of production, so a fake run would stop testing the real gate.
- 2026-12-04 Step 10 (edit): FakeWorkspaceManager bumps `WorkspaceVersion` on each successful apply, implements
  `IWorkspaceReloadFailureProvider` (settable `ReloadFailure`, null by default) and passes `deletePaths` to validation.

- 2026-12-04 verified after roslynsentinel-21's probes: Battery.Advanced 349/349 twice in parallel (52 s before the
  swap, 16-19 s after); Tests.Basic twice (only the known nightly failure); RoslynSentinel.Tests 1079 pass + the
  out-of-process restore tests 83/83; Tools.Basic fast 2477 pass + Step 8/9 classes with the full suite 312/312 after the
  reverts above; Tools.Advanced 548/548; Battery.Basic 237/237; Server pilot LargeResultOffloadFilterTests 6/6 with no
  MSBuild load (pattern: resolve the host's IWorkspaceManager, set SolutionPath to a per-test temp dir, SetTestSolution
  with absolute document paths under it; reusable for the other Step 9b Server fixtures).

- 2026-12-04 Step 9b Server: ToolCallEchoFilterTests, RelativePathInputAuditTests, ToolArgumentCaseNormalizationTests,
  HaltStampFilterTests, OrientationBreakerFilterTests, WorkspaceStaleStampFilterTests converted to the pilot pattern (probe
  files also written to the temp dir where a test reads disk); with the pilot 49/49 in 41 s including the build (nightly
  testSec for these fixtures was about 105 s). Static-option [NonParallelizable] kept (roslynsentinel-90 Phase 2).
  Then ToolParameterAliasTests (nightly 77.6 s), GetFileOutlinePagingTests, WirePathRelativizeFilterTests and
  ErrorPolicySymbolNotFoundPipelineTests: 43/43 in 39 s including the build; all ratchet tests pass (93, 1 skipped).
  Only McpTasksHarnessBulkCommentTests still loads ContosoOrders in Tests.Server (reload is its subject). Left: the five Server
  status files (pass null for the reload-failure provider, or the fake now implements it), ToolParameterAlias host-free table
  tests could move to a host-free class.
- 2026-12-04 Step 7c follow-up: [NonParallelizable] and the leak guard removed from BatteryNineteen, TwentyOne, TwentyThree,
  ThirtyOne, ThirtyThree (Tools.Advanced 548/548 twice).

## Out of scope
- D-bucket files that test PWM behaviour itself (fold, stale-read, edit attribution, edge-gate lease, cross-process
  lock, reload, watcher, EOL/BOM bytes): StaleReadGuardTests, FoldOnReadTests, FoldPendingGuardTests,
  EditAttribution*, EditEffectChokepointTests, EdgeGateLeaseTests, CrossProcessWriteLockChokepointTests,
  EolChokepointConversionTests, ApplyPostImagesTests, WorkspaceResolveEolTests (parity guard), the Workspace*Reload*
  and DebounceFold* families, the Git repo tests.
- `RunTestTests.cs` (roslynsentinel-21's plan_concurrent_runtest_solution_scope.md).
- `[NonParallelizable]` fixtures motivated by static options (roslynsentinel-90's Phase 2).

## Risks and open decisions
- A-RO/A-RW buckets are inferred from SetUp reads and keyword scans, not from runs; the revert-on-failure default bounds this.
- `TestEngines.CreateProvider` replaces only the workspace roles the passed instance implements
  (`TestEngines.cs:29-47`); roles the fake lacks (`IEditEffectIndexProvider`, `IEditAttributionLedgerProvider`, ...)
  may still resolve a container-registered real PWM (hypothesis). A swapped test then pays for it silently; check one
  container after Step 2.
- The fake has no EOL backstop and `WorkspaceVersion` is always 0: a test relying on either would pass vacuously.
  Swept files were scanned for `WorkspaceVersion` (none in Battery.Advanced); EOL characterization files assert on
  returned text (`AdvancedStructuralNormalizeCharacterizationTests.cs:88-130`), not on disk.
- About 95 classes going parallel at once raises memory and CPU load; the response to a load timeout is not to re-add
  `[NonParallelizable]` (roslynsentinel-90 D5).
- TOOL-GAP: no tool rewrites calls of one static method into another with arguments unchanged
  (`SemanticFindReplace` has `replaceConstruction` only). About 250 sites in ~190 files go through per-file `ReplaceSnippet`
  batches instead. Suggested: `SemanticFindReplace(operation: replaceInvocation, symbol: <method docCommentId>, factory: <target docCommentId>)`.
- Prior work: `docs/current/plans/plan_in_memory_test_tier_for_battery.md` (two-tier decision, Battery.Basic slices),
  `docs/current/findings/closed/finding_battery_basic_slow_test_classification.md`.
- `docs/current/findings/closed/finding_battery_basic_slow_test_classification.md` is stale in places: the "two-project test
  stays on disk" already uses `SetTestSolution`; the fake's `TryOpen` now delegates to the real ledger engine
  (`FakeWorkspaceManager.cs:414`); test counts have grown. Step 7c/9b supersede its remaining rows.
