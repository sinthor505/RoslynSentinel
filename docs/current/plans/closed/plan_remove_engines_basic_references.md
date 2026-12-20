# Plan: Remove the Engines.Basic references (roadmap area plan 8)

**Status:** IMPLEMENTED 2026-12-20. 5ab9af486, 5a048d95b, cfe811a46, e3ff46c4d, f4af25d23,
394970443, 5951612ad, e0ba2e01a, 6ff1b3625, 15eca2662, 11638e4f4, 002c4a69d, 70016abba, 726c934a2, 230b1cc63,
0d017500c, d20822101, a3b4c5b04, 4241c71be, 722b19618, ea4bf30d3, 43460c354, 7d13374d6, 4e678b1f8, 904f825d1,
038bdc1ae, c77ff6d87.

**Part of:** [the roadmap](../plan_roadmap_layering_and_project_splits.md), Phase 5, area plan 8.

## Problem
Five product projects reference `Engines.Basic` against the target state: `Engines.Advanced`, `Services.Advanced`,
`Tools.Advanced`, `Tools.Experimental` and `Engines.BuildTest` (the last also has a global using). The references are
transitive, so they come out bottom-up.

## Original intent
- **Goal (from the roadmap):** no Advanced or Experimental project references a Basic engine, service or tool project;
  shared code goes to its area's project, or to `Engines.Core` when several areas use it. `Engines.BuildTest` loses
  its reference too.
- **Non-goals:** behaviour changes; removing Basic references from `Server.Advanced`, `Rendering` or test projects.
- **Parent target state:** roadmap "Target state".

## Decision
- 2026-12-20, scope (owner): in the overnight run with area plans 6 and 7.
- 2026-12-20 (owner): `ExtractMethodSafe` is not a good `Engines.Core` candidate at this time. Callers: Basic
  `ExtractMethod`; `AsyncifyService` (`ExtractEventHandlers` and the asyncify handler-extract phase).
- 2026-12-20, Q6 (owner): C. Split by member: Advanced-only members to `Engines.Advanced`, shared ones to
  `Engines.Core`.
- 2026-12-20, Q8 (owner): A. Delete `EncapsulateFieldSafe`, `ConvertSwitchToPatternSafe` and
  `ConvertStringFormatToInterpolatedSmart`; log in `reference_removed_code.md`.
- 2026-12-20, Q9 (owner): A. `ExtractMethodSafe` stays in `Engines.Basic`; a one-method interface and its result type
  go to `Engines.Core`; the server supplies the Basic implementation.
- 2026-12-20, Q11 (owner): A. Reword the roadmap's Phase 5 done-when "hubs behind interfaces": after the moves only
  `ExtractMethodSafe` is called from Advanced, and it has its interface.
- 2026-12-20, Q12 (owner): A. `AnalyzeControlFlow` and `AnalyzeDataFlow` go to `Engines.Analysis`, beside
  `ControlFlowEngine`. Why: area rule.

- 2026-12-20, Readiness (plan-design): independent review clean at 6376e87bb after two rounds; the last finding (Step
  24 flow analysis goes by copy then delete) was settled as the reviewer proposed, without a third round.

## Design review (2026-12-20, checklist items 1-7, 14, 15)
All pass. Simplest version: move whole engines to `Engines.Core`; rejected by Q6.

## Grounding (2026-12-20, text search; nothing built or dry-run)
- Of 31 used members of the four large engines only `ExtractMethodSafeAsync` and `AddSummaryCommentCoreAsync` are
  reached from Basic. `ThreadSafetyEngine`, `SemanticRefactoringEngine`, `SemanticTypeHelper` are Advanced only.
- `MsToolAugmentEngine` and `SolutionStructureEngine` helper closures are clean: the parts that stay and the parts that
  move share no private member.
- Nothing bound for `Engines.Core` needs a reference beyond `Common` (by `using`s); no cycle found.
- Probe, dry run: `MoveMember` of `AnalyzeControlFlowAsync`, `AnalyzeDataFlowAsync` listed all 12 sites in 4 files;
  with `callSiteFixups` it was refused only because it adds no `using` to the target (INBOX). So a shell class carries
  the source file's usings.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Engines.Basic/Data/CircularDependencyChain.cs` | exists |
| path | `RoslynSentinel.Engines.Advanced/MemberTransformEngine.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Advanced/CodeAugmentEngine.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Advanced/TypeStructureEngine.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Basic/ProjectStructure/ProjectSetupEngine.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Core/Support/SummaryCommentEditor.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Core/Support/SplitFileRewriter.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Core/Support/IMethodExtractor.cs` | absent (new) |
| snippet | `RoslynSentinel.Engines.Basic/MemberEdit/MemberSnippetParser.cs`: `internal static class MemberSnippetParser` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/MemberMove/MoveMemberTextEdits.cs`: `internal static string FormatForwarderArgument(` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/EditValidation/EditImpactAnalyzer.cs`: `internal static async Task<string?> DocumentTextAsync(` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/MemberEdit/MemberEditEngine.cs`: `internal static bool IsTypeKind(CandidateKind kind)` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`: `services.AddSingleton<SolutionStructureEngine>();` | 1 match |
| snippet | `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`: `new SolutionStructureEngine(workspaceManager, config)` | 1 match |
| snippet | `RoslynSentinel.Tools.Advanced/ToolServiceCollectionExtensionsAdvanced.cs`: `sp.GetRequiredService<MsToolAugmentEngine>(),` | 1 match |
| tool | `MoveFile.namespaceHandling` | has parameter |
| tool | `MoveMember.callSiteFixups` | has parameter |

## Execution rules
Run mode: Batched (orchestrator per batch) - 27 steps.

- **Precondition:** `plan_move_signature_rename_typed_facts` closed and
  `plan_lookup_helpers_and_advanced_typed_facts` implemented. Stop if not, or if a file this plan touches is dirty.
- **Order:** strictly sequential: most steps edit the shared DI files and every step needs the build.
- **Build:** 0 errors before every commit; one `Build`/`RunTest` at a time. One commit per step.
- **Target folders:** moved files keep their namespace following the folder. `Engines.Advanced`: project root.
  `Engines.Core`: `Resolution/` (`MemberSelection`), `NotFound/` (`NearMissDetector`), `EditValidation/` (the
  `EditImpact*`, `EditNextStep`, effect and snippet-parser files), `Support/` (all others). Records moved by
  `MoveMember` go beside their new class.
- **Shell classes:** created first with the source file's `using`s, its namespace pattern for the new folder, a
  constructor taking the same dependencies, and the same field names (`_workspaceManager`, a plain `ILogger`). Then
  `MoveMember` with `callSiteFixups` (`File:*`) for test and unresolved sites; inject the field in production callers
  before the move.
- **Namespaces** change in the same step as the move (`MoveFile` with `namespaceHandling: update`).
- **Tests of code that moves to `Engines.Advanced`** (tests of code going to `Engines.Core` stay where they are): a
  file whose tests all use moved code moves (`MoveFile`); a mixed file has those tests moved to a new fixture
  (`MoveMember`). Targets: `Tests.Engines.Basic` -> `Tests.Engines.Advanced`, `Tests.Tools.Basic` and
  `RoslynSentinel.Tests` -> `Tests.Engines.Advanced`, `Tests.Battery.Basic` -> `Tests.Battery.Advanced`. If the move
  is refused, the Basic test project takes an `Engines.Advanced` reference and the file gets a `// TODO:`.
- **`internal` or `private` members** used across a new project boundary become public.
- **Path-keyed baselines** (table below) are updated in the step's commit.
- **Defaults for every step:** the lower-risk option on a tie; behaviour the step does not specify is a RESCOPE; a
  `MoveFile` refused because a staying file uses a moving type means that file or type moves first, in the same step.

Short names: "Basic/", "Core/", "Adv/" = `RoslynSentinel.Engines.Basic/`, `.Core/`, `.Advanced/`.

## Steps

### Step 1 - Delete three test-only members
- Files: `Basic/SmallRefactors/MsToolAugmentEngine.cs` (`EncapsulateFieldSafeAsync`,
  `ConvertSwitchToPatternSafeAsync`, `ConvertStringFormatToInterpolatedSmartAsync`, `EscapeForInterpolated`, field
  `anyOf`); 11 test files (about 42 call lines); `reference_removed_code.md`
- Depends on: none
- Effect: text-neutral (no product caller).
- Change: delete the members and their tests.
- Done when: Build 0 errors; touched test projects pass.
- Defaults: a test that covers other behaviour too keeps that part. Lane: implementer-senior.
- Effort: M
- Done: 5ab9af486

### Step 2 - Dead constructor parameters, Intelligence
- Files: `IntelligenceService.cs`, `IntelligenceTools.cs` (`impactAnalyzer`, `discoveryEngine` and fields)
- Depends on: none
- Effect: text-neutral.
- Change: remove parameters, fields and the arguments at construction sites.
- Done when: Build 0 errors.
- Defaults: none beyond the plan's. Lane: implementer.
- Effort: S
- Done: 5a048d95b

### Step 3 - Dead constructor parameters, Quality
- Files: `QualityService.cs`, `QualityTools.cs` (`threadSafetyEngine`, `diagnosticEngine` and fields)
- Depends on: none
- Effect: text-neutral.
- Change: as Step 2.
- Done when: Build 0 errors.
- Defaults: none beyond the plan's. Lane: implementer.
- Effort: S
- Done: cfe811a46

### Steps 4 to 13 - Move shared pieces down
- Depends on: 2, 3 (Step 6), 1 (Step 13); else none
- Effect: text-neutral.
- Change: per row, make the listed members public, then `MoveFile` (`update`). DI lines stay in Basic.
- Done when: Build 0 errors; `Tests.Ratchets` passes.
- Defaults: Lane: implementer for the edits, implementer-sweep for the move.
- Effort: S each

| Step | Move | To | Also |
| --- | --- | --- | --- |
| 4 | `Basic/Data/GroupedCountSummary.cs` | `Engines.BuildTest` | users `TestRerun`, `TestRunEngine`, 4 test files |
| 5 | `MsBuildPins.cs`, `SolutionRestore.cs` | Core | architecture map |
| 6 | `DiagnosticEngine`, `Queries/DiscoveryEngine`, `Data/BestInsertionResult`, `FolderNamespace` | Core | first remove the 3 unused `using ...Basic.ProjectStructure` |
| 7 | `MemberEdit/MemberSelection`, `RefactoringToolHelpers` | Core | - |
| 8 | `ExtractionErrorPolicy` | Core | first cut it into its own file; the other 6 types in `MemberExtractionTypes.cs` stay |
| 9 | `MemberSnippetParser`, `MemberEditEffectFacts`, `EditEffectEmitters` | Core | `MemberSnippetParser` public |
| 10 | `EditImpactGate`, `EditImpactResult`, `EditImpactLocalDiff`, `EditImpactAnalyzer`, `EditImpactSymbolDiff`, `EditNextStep`, `NearMissDetector` | Core | `DocumentTextAsync`, `CandidateRegions`, `ResolveOldSymbol` public |
| 11 | `MemberMove/MoveMemberTextEdits`, `StaticConversionEdits`, `StaticConversionEngine` | Core | `FormatForwarderArgument` public |
| 12 | `ThreadSafetyHint.cs` | `Common/EngineHints` | facts live with the other facts |
| 13 | `MsAugmentResult` | Core | first cut it into its own file |

- Done: Step 4 e3ff46c4d, Step 5 f4af25d23, Step 6 394970443, Step 7 5951612ad, Step 8 e0ba2e01a, Step 9 6ff1b3625,
  Step 10 15eca2662, Step 11 11638e4f4, Step 12 002c4a69d, Step 13 70016abba
- Notes: Step 11 had no `StaticConversionEngine` entry left in `known-symbol-picks.txt` or
  `known-services-namespace-users.txt`. Step 9 made `MemberSnippetParser` and its members public. Step 13 baseline:
  `MsToolAugmentEngine.cs` was 9 before Step 1 and 7 after it, so Step 13 took it to 6.
- Notes: `EditNextStep` (Step 10) and `ThreadSafetyHint` (Step 12) now count as shared facts
  (`SharedFactSurfaceCheck.IsSharedFact`: `Common` and `Engines.Core`), so `known-hint-surface-gaps.txt` gained 10
  `subagent|` lines for gaps that already existed.

### Step 14 - Split-file helpers to Core
- Files: new `Core/Support/SplitFileRewriter.cs`; `BasicRefactoringEngine`
- Depends on: none
- Effect: text-neutral.
- Change: `MoveMember` `BuildSplitFileRoot`, `RemoveOrphanedRegionDirectives`, `RemoveUnusedUsingsAsync` into a new
  static class; the three become `public static`.
- Done when: Build 0 errors.
- Defaults: none beyond the plan's. Lane: implementer-sweep.
- Effort: S
- Done: 726c934a2

### Step 15 - Edit helpers to `SyntaxTargetResolver`
- Files: `Core/Resolution/SyntaxTargetResolver.cs`; `MemberEditEngine`, `BasicRefactoringEngine` (about 16 sites)
- Depends on: none
- Effect: text-neutral.
- Change: `MoveMember` `RequireDeclaredConstructor`, `IsTypeKind(CandidateKind)`.
- Done when: Build 0 errors.
- Defaults: none beyond the plan's. Lane: implementer-sweep.
- Effort: S
- Done: 230b1cc63 (both members made `public` first: `MoveMember` refused `internal` members across the assembly)

### Step 16 - Summary-comment editing to Core
- Files: new `Core/Support/SummaryCommentEditor.cs`; `BasicRefactoringEngine`; `RefactoringExtractionDocsService`;
  `CommentingEngine`; DI registration; 4 test files (48 sites)
- Depends on: 15
- Effect: text-neutral.
- Change: shell, then `MoveMember` `AddSummaryCommentAsync`, `AddSummaryCommentCoreAsync`,
  `RemoveSummaryCommentAsync`, `GetSummaryCommentAsync`, `DescribeSummaryTarget`, `BuildDocCommentText`,
  `NormalizeSummaryText`, `ResolveSummaryTargetAsync`, `BuildSummaryTargetHint`, `DeclarationNamesIn`.
  `RefactoringExtractionDocsService` gains a field (3 sites); `CommentingEngine` takes the new type.
- Done when: Build 0 errors; `Tests.Engines.Basic`, `Tests.Engines.Core`, `Tests.Tools.Basic` pass.
- Defaults: about 8 `callSiteFixups` files. Lane: implementer (shell), implementer-sweep (move).
- Effort: M
- Done: 0d017500c. One `implementer-senior` did it. `MoveMember` refused a shell in Core ("incompatible"
  `IWorkspaceManager` fields, the INBOX `fieldMap` gap), so the shell was made in `Engines.Basic`, filled, then moved
  with `MoveFile`. The editor takes only `IWorkspaceManager`; DI registration is in the Basic extension.

### Step 17 - Method-extractor interface
- Files: new `Core/Support/IMethodExtractor.cs`; `MsToolAugmentEngine`; `EngineServiceCollectionExtensionsBasic`
- Depends on: 13
- Effect: text-neutral.
- Change: interface with
  `Task<MsAugmentResult> ExtractMethodSafeAsync(FilePathWrapper filePath, string newMethodName,
  string contextSnippet, string? lineBefore = null, string? lineAfter = null, bool extractEntireBody = false,
  string bodyNameParameter = "contextSnippet", CancellationToken cancellationToken = default);`; the engine
  implements it; register `AddSingleton<IMethodExtractor>(sp => sp.GetRequiredService<MsToolAugmentEngine>())`.
- Done when: Build 0 errors.
- Defaults: the signature is copied from source; if source differs, source wins. Lane: implementer.
- Effort: S
- Done: d20822101

### Step 18 - Asyncify takes the interface
- Files: `AsyncifyService`; `ToolServiceCollectionExtensionsAdvanced`
- Depends on: 17
- Effect: text-neutral.
- Change: field and constructor parameter become `IMethodExtractor`; registration passes it.
- Done when: Build 0 errors; asyncify tests pass.
- Defaults: `RefactoringExtractionDocsService` keeps the concrete engine. Lane: implementer.
- Effort: S
- Done: a3b4c5b04 (`IMethodExtractorRegistrationTests` registers a fake workspace manager last, so
  `RealWorkspaceManagerRatchetTests` needs no new allow-list line)

### Step 19 - Move the Advanced-only classes whole
- Files: `ThreadSafetyEngine`, `SemanticRefactoringEngine`, `SemanticTypeHelper`; both DI extension files;
  `TestEngines` (Support.Basic), `TestEnginesAdvanced`, `TestFactoryResolveTests`; test files (about 30 factory calls
  in 24 files, shared with Step 22)
- Depends on: 12
- Effect: text-neutral.
- Change: move the registrations from Basic to Advanced DI; move the `ThreadSafetyEngine` and
  `SemanticRefactoringEngine` factories (and their factory tests) to `TestEnginesAdvanced` and repoint the callers;
  `MoveFile` (`update`) the three files; move their tests by the test rule.
- Done when: Build 0 errors; `Tests.Engines.Basic`, `Tests.Engines.Advanced`, `Tests.Ratchets` pass.
- Defaults: none beyond the plan's. Lane: implementer (DI), implementer-sweep (move).
- Effort: M
- Done: 4241c71be. One `implementer-senior` did it. 57 test methods moved (10 whole files, 4 split); test totals
  unchanged. Drift: `known-symbol-picks.txt` had 1 `ThreadSafetyEngine` entry, not 2, and
  `known-services-namespace-users.txt` had none. `known-long-message-pins.txt` gained one re-keyed line
  (`WrapInUsingMissTests.cs`), total unchanged.

### Step 20 - Split `MemberEditEngine`
- Files: new `Adv/MemberTransformEngine.cs`; `CodeTransformTools` (2 sites); DI; 4 test files (14 sites)
- Depends on: 15
- Effect: text-neutral.
- Change: shell, then `MoveMember` `SortMembersAsync`, `ConvertMethodToPropertyAsync`, `CannotConvertToProperty`,
  `RequirePropertyShape`, `AllowsProperty`, `RequireNoDependentDeclarationsAsync`, `IsResultDiscarded`,
  `ToExpressionProperty`.
- Done when: Build 0 errors; `Tests.Engines.Basic`, `Tests.Engines.Advanced`, `Tests.Ratchets` pass.
- Defaults: about 5 `callSiteFixups` files. Lane: implementer (shell), implementer-sweep (move).
- Effort: M
- Done: 722b19618. One `implementer-senior` did it. The new engine takes only `IWorkspaceManager`;
  `CodeTransformTools` no longer takes `MemberEditEngine`. Shared not-found asserts went to
  `RoslynSentinel.Tests/Support/NotFoundMessageAssert.cs` (one re-keyed long-message line, total unchanged). One moved
  test now loads a solution itself (its old fixture did it in `SetUp`).

### Step 21 - Split `SolutionStructureEngine`: the Basic members
- Files: new `Basic/ProjectStructure/ProjectSetupEngine.cs`; `WorkspaceProjectManagementService` (6 sites);
  `WorkspaceTools`; DI; 12 test files (8 constructing `WorkspaceProjectManagementService`, plus
  `DependencyEngineTests`, `DependencyEngineFixtureTests`, `SolutionManagementEngineTests`,
  `DeepFunctionalVerificationTests`)
- Depends on: none
- Effect: text-neutral.
- Change: shell, then `MoveMember` `GetProjectDependenciesAsync`, `CreateProjectAsync`, `SplitProjectByFolderAsync`,
  `GetProjectFrameworkSummaryAsync`.
- Done when: Build 0 errors; `Tests.Engines.Basic`, `Tests.Tools.Basic`, `Tests.Services.Basic` and
  `RoslynSentinel.Tests` pass.
- Defaults: none beyond the plan's. Lane: implementer (shell), implementer-sweep (move).
- Effort: M
- Done: ea4bf30d3. One `implementer-senior` did it. The new engine takes only `IWorkspaceManager`;
  `WorkspaceProjectManagementService` now takes `ProjectSetupEngine` instead of `SolutionStructureEngine`.
  `Tests.Engines.Advanced` and `Tests.Server` were touched too; `RoslynSentinel.Tests` needed no edit.

### Step 22 - Move the rest of `SolutionStructureEngine`
- Files: `SolutionStructureEngine`, `PublicApiMember`, `BreakingChange`, `ProjectConsistencyIssue`,
  `Data/CircularDependencyChain`, `Data/NamespacePathMismatch`, `Data/NamespacePathMismatchReport`; DI; tests (209
  mentions in 50 files)
- Depends on: 6, 21
- Effect: text-neutral.
- Change: move the registration to Advanced DI; move the `SolutionStructureEngine` factory in `TestEngines` to
  `TestEnginesAdvanced` and repoint its callers (`RoslynSentinel.Tests/StructureTests.cs` moves by the test rule);
  `MoveFile` (`update`) the files; move tests by the test rule.
- Done when: Build 0 errors; every test project with a moved or repointed file passes.
- Defaults: `MoveFile` adds project references to test projects where needed. Lane: implementer-senior.
- Effort: M
- Done: 43460c354. One `implementer-senior` did it. 7 files moved; 37 test methods moved (9 whole files, 3 split into
  `DependencyQueryTests.cs` and `PathCaseStructureTests.cs`). The Basic DI line went first (`MoveFile` refused the
  project cycle). The references `MoveFile` added to 4 test projects were unneeded and removed. `FeatureToggleTests`
  needed the Advanced tool container (found by the test run). Baselines re-keyed, no line added.

### Step 23 - Split `MsToolAugmentEngine`
- Files: new `Adv/CodeAugmentEngine.cs`; `QualityService`, `QualityTools`, `AdvancedRefactoringService`,
  `AdvancedRefactoringTools`, `CodeTransformTools`; DI; tests (about 110 sites)
- Depends on: 1, 17
- Effect: text-neutral.
- Change: shell; inject into the callers; `MoveMember` `AnalyzeSwitchForPatternConversionAsync`,
  `SortAndDeduplicateUsingsAsync`, `IsSystemUsing`, `KeepCommentLines`, `KeepTrailingComment`, `IsCommentTrivia`,
  `MakeText`, `FormatDocumentSafeAsync`, `AnalyzeForeachForLinqConversionAsync`, `PreviewAddMissingUsingsAsync`,
  `ExtractConstantSafeAsync`, `DetermineNumericType`, `GenerateToStringSafeAsync`, `ReadSourceAsync`; then move the
  records `SwitchCaseInfo`, `SwitchConversionAnalysis`, `UsingsCleanupResult`, `ForeachLinqAnalysis`,
  `AddUsingsPreview`.
- Done when: Build 0 errors; `Tests.Engines.Basic`, `Tests.Engines.Advanced`, `Tests.Ratchets` pass.
- Defaults: `ExtractMethodSafeAsync` and its helpers stay. Lane: implementer-senior.
- Effort: M
- Done: 7d13374d6. One `implementer-senior` did it. The members went by a temporary pull-up to a base class
  (`MoveMember` refused a cross-project shell). About 120 test methods moved; test totals unchanged. Baselines
  re-keyed and `known-exception-code-uses.txt` 6 split 4 + 2; `RealWorkspaceManagerRatchetTests` gained one line for
  the split `StaleReadCodeAugmentEngineTests.cs`. Moved test files keep their old class names.

### Step 24 - Split `BasicRefactoringEngine`
- Files: new `Adv/TypeStructureEngine.cs`; `AdvancedRefactoringService` (6), `ScanService` (2), `CodeTransformTools`
  (2), `AdvancedRefactoringTools`, `ScanTools`; DI; 17 test files (78 sites)
- Depends on: 14, 16
- Effect: text-neutral.
- Change: make `NestedTypeReferenceLifter` public; shell; `MoveMember` `ExtractInterfaceAsync`, `WrapInTryCatchAsync`
  (2 overloads), `WrapInRegionAsync` (2), `MoveTypeToFileAsync`, `FormatDocumentPreviewAsync`,
  `UpdateXmlDocsFromSignatureAsync`, `IsDifferentFolder`, `LiftNestedTypeReferencesAsync`, `ComputeFormatHunks`,
  `separator`; then move `FormatHunk`, `FormatPreviewResult`, `NestedTypeReferenceLifter`.
  Flow analysis goes by copy then delete, not by `MoveMember` (`Engines.Basic` and `Engines.Analysis` do not reference
  each other, and records have no source class), all in this step's commit: add `ControlFlowSummary` and
  `DataFlowSummary` beside `Engines.Analysis/ControlFlowEngine`, add `AnalyzeControlFlowAsync` and
  `AnalyzeDataFlowAsync` to the engine with `Member` (same field `_workspaceManager`; add the source `using`s first),
  repoint `ScanService` (it takes `ControlFlowEngine`) and the tests, then delete the originals from
  `BasicRefactoringEngine` and its records. The Advanced tool registration calls `AddRoslynSentinelEnginesAnalysis` too
  (today only the Basic one does). Their tests (10 sites) move to `Tests.Engines.Analysis`.
- Done when: Build 0 errors; `Tests.Engines.Basic`, `Tests.Engines.Advanced`, `Tests.Engines.Analysis`,
  `Tests.Server`, `Tests.Ratchets` pass.
- Defaults: about 20 `callSiteFixups` files; if `ControlFlowEngine` already has an equivalent analysis, keep both and
  add a `// TODO:`. Lane: implementer-senior.
- Effort: M
- Done: 4e678b1f8. One `implementer-senior` did it. 10 flow tests to `Tests.Engines.Analysis`; test totals unchanged.
  `ControlFlowEngine` already has similar method-level analyses: both kept, TODO and INBOX line added.
  `TypeStructureEngine` takes only `IWorkspaceManager`; `NestedTypeReferenceLifter` moved to `Engines.Advanced` too.
  A temporary base class replaced `callSiteFixups`. Drift: there was no `UpdateXmlDocsFromSignatureAsync` symbol-pick
  line; path-comparison and newline-literal sites stayed in Basic; the mixed format-characterization test file moved
  whole. `known-long-message-pins.txt` split (6 to 4, new `TypeStructureEngineTests.cs | 2`).

### Step 25 - Advanced registration stops registering Basic
- Files: `EngineServiceCollectionExtensionsAdvanced`; its 38 callers in 37 files (`ServerStdio`, `ServerHttp`,
  `TestEnginesAdvanced`, `TestToolsAdvanced`, Harness, ModelEval, tests)
- Depends on: 19, 20, 22, 23, 24
- Effect: text-neutral.
- Change: remove the `AddRoslynSentinelEnginesBasic()` call inside the Advanced registration; at each caller insert
  it immediately before the `AddRoslynSentinelEnginesAdvanced()` call. Never after: the last registration wins, and
  harnesses register a fake workspace manager later.
- Done when: Build 0 errors; `Tests.Server`, `Tests.Harness`, `Tests.Tools.Advanced`, `Tests.Engines.Advanced` and
  `Tests.ModelEval` pass.
- Defaults: a caller that already calls Basic is left alone. Lane: implementer-senior.
- Effort: M
- Done: 904f825d1. One `implementer-senior` did it. 38 callers in 38 files edited (3 of them called Basic only in an
  `else` branch, so Basic was added to the Advanced branch too); 49 Basic-only callers unchanged. New test
  `EveryAdvancedToolClass_ShouldBeResolvable` in `IMethodExtractorRegistrationTests` resolves every Advanced tool class
  (with a `FakeLlmClient`: the real client needs a model name). No ratchet or baseline change.

### Step 26 - Drop the references
- Files: 5 `.csproj`; the `Engines.BuildTest` global using; stale `using ...Engines.Basic*` lines (up to 47 in 26
  files); Advanced test projects that got Basic transitively
- Depends on: 4, 5, 6, 7, 8, 9, 10, 11, 18, 25
- Effect: text-neutral.
- Change: remove the references; add explicit Basic references to test projects that need them.
- Done when: `scripts/build.ps1 -Flavor Solution` succeeds; test projects that changed pass.
- Defaults: a remaining use of a Basic type moves by the Q6 rule; if it is not obvious, RESCOPE. Lane:
  implementer-senior.
- Effort: M
- Done: 038bdc1ae. One `implementer-senior` did it. Only 9 stale `using` lines in 8 files (plan said up to 47 in 26).
  `MoveEditEffectFacts` (used by `AdvancedRefactoringService` and Basic `CoreRefactoringService`) moved to
  `Engines.Core/EditValidation` by the Q6 rule. `Services.Advanced` got an explicit `Microsoft.Extensions.Logging`
  package reference (it came through Basic). No test project needed a new reference.
  `docs/generated/architecture_projects.md` regenerated.

### Step 27 - Ratchet and docs
- Files: a new flavor-reference ratchet in `Tests.Ratchets`; `AreaEngineReferenceRatchetTests` comment; architecture
  map; generated docs; the roadmap
- Depends on: 26
- Effect: docs and tests.
- Change: `FlavorReferenceRatchetTests` reads the `.csproj` of `Engines.Advanced`, `Services.Advanced`,
  `Tools.Advanced`, `Tools.Experimental` and `Engines.BuildTest` and fails when one references a `*.Basic` project.
  In the roadmap's Phase 5 done-when, replace "hubs behind interfaces" with "a Basic engine member that Advanced still
  needs sits behind an interface in `Engines.Core`". Mark area plan 8 done.
- Done when: `Tests.Ratchets` passes.
- Defaults: no allow-list. Lane: test-writer, then implementer.
- Effort: S
- Done: c77ff6d87. `FlavorReferenceRatchetTests` has two tests (no `*.Basic` ProjectReference; no `Basic` global
  using) over the five csproj files; it fails when a csproj is missing. The roadmap's done-when was already reworded
  (Q11), so no edit was needed there. The `AreaEngineReferenceRatchetTests` header comment was stale and now points at the
  new class.

## Tests

| Step | Test | Passes when |
| --- | --- | --- |
| 17, 18 | `IMethodExtractorRegistrationTests` (`Tests.Server`) | the server's provider resolves `IMethodExtractor` and `AsyncifyService` |
| 25 | the same class | the provider resolves the Advanced tool classes |
| 27 | `FlavorReferenceRatchetTests` | no listed project references a Basic project |

New classes checked for an existing home: `TypeStructureEngine`, `MemberTransformEngine`, `CodeAugmentEngine`,
`ProjectSetupEngine` hold members moved out of an engine that stays or moves; no existing class takes them.

## Path-keyed baselines

Counts keyed by file name move with the code; the total does not change (`known-long-message-pins.txt` for moved
tests, paths in `RealWorkspaceManagerRatchetTests`).

| Step | Update |
| --- | --- |
| 13 | `docs/known-exception-code-uses.txt`: `MsToolAugmentEngine.cs` 7 to 6, `MsAugmentResult.cs` 1 |
| 1 | `NewlineLiteralRatchetTests`: delete `EncapsulateFieldSafeAsync` (3) |
| 6 | `PathComparisonRatchetTests`: `DiagnosticEngine.cs::c` |
| 11 | `docs/known-symbol-picks.txt`, `docs/known-services-namespace-users.txt`: `StaticConversionEngine` |
| 16, 24 | `known-symbol-picks.txt`: `ResolveSummaryTargetAsync` (16); `AnalyzeControlFlowAsync`, `AnalyzeDataFlowAsync`, `UpdateXmlDocsFromSignatureAsync` (24) |
| 19 | `known-symbol-picks.txt` (2 `ThreadSafetyEngine`); `known-services-namespace-users.txt` (`ThreadSafety`, `SemanticRefactoring`) |
| 22 | `PathComparisonRatchetTests` `SolutionStructureEngine.cs::a`; `known-symbol-picks.txt` `FindNamespacePathMismatchesAsync` |
| 23 | `NewlineLiteralRatchetTests` (`ExtractConstantSafeAsync`, `KeepTrailingComment`, `PreviewAddMissingUsingsAsync`); `WhitespaceRatchetTests` `FormatDocumentSafeAsync`; `known-exception-code-uses.txt` |
| 24 | `WhitespaceRatchetTests` `FormatDocumentPreviewAsync`; `PathComparisonRatchetTests` `BasicRefactoringEngine.cs::c` |

## Out of scope
Moving tools into Basic; `Server.Advanced`, `Rendering` and test references to Basic.

## Risks and open decisions
- No `MoveFile` dry run; only one `MoveMember` route was probed. A refused move is solved inside its step or RESCOPEd.
- `MoveMember` adds no `using` and may refuse a cross-project `fieldMap` (INBOX).
- Not checked: whether `CodeTransformTools` uses other members of the engines whose fields are swapped; package
  references `Engines.Core` may need.
