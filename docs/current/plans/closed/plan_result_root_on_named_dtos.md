# Plan: named result DTOs of the Core and Basic projects implement `IOperationSuccess`

**Status:** IMPLEMENTED 2026-12-24. 1623bf1c8, ae5829e11, 79fd46fb1, 35057e47e, a6cd543eb, 44da46f44, 040d890e4, 2db7aa8a5, 3eda420ec. Cleared the 47 `named-no-root` methods of the Core and Basic projects; its precondition, Steps 1 and 4 of the first plan, is met (e3fe0f663).

**Part of:** [design_result_taxonomy](../../design/design_result_taxonomy.md), stage 3, second of two plans. The first is
[plan_operation_success_contract](../plan_operation_success_contract.md); this plan needs only its
Steps 1 and 4 (the interface, and the ratchets that accept it).

## Problem

Rule 2 of the result taxonomy says a public operation returns a named record that implements the result
root (`IOperationResult` when the baselines were made, `IOperationSuccess` from the first plan on). The stage 2 baselines (92de8328d) hold methods that return a named type without it: 35 in
`Engines.Core` (16) and `Engines.Basic` (19), 12 in `Services.Core` (4) and `Services.Basic` (8). `Git` and
`Engines.BuildTest` have none of this class. The 47 methods return 35 distinct types.

## Original intent

Confirmed by the owner 2026-12-24.

- Goal: no `named-no-root` line of `Engines.Core`, `Engines.Basic`, `Services.Core` or `Services.Basic` is
  left in the two return-shape baselines.
- Hard requirements:
  - Each method gets the right fix, not a mechanical one: the type implements the root, or the method stops
    being public (no higher layer calls it), or it is deleted (nothing calls it).
  - No intended wire change; the root's members are not serialized.
  - The baselines shrink through their rewrite, never by hand edits that add a line.
- Aims: the least boilerplate per type; no type is changed in a way that stage 6 undoes.
- Non-goals: bare collections, primitives and tuples (stage 4); `object` returns (stage 5); replacing
  `DocumentEditResult` (stage 6); text side channels (stage 7); `Engines.Advanced`, `Engines.Analysis` and
  `Services.Advanced` methods, except a type of theirs that an in-scope service returns.
- It worked when: both ratchets pass, with the `named-no-root` count of those four projects at 0.
- Parent target: design rule 2; stage 6 may start when the Core, Basic, Git and BuildTest projects have left
  both baselines.

## Decision

- 2026-12-24, owner: the intent above is right, including the 12 service methods in scope. No stage of the
  design names them, and stage 6 cannot start until they are cleared.
- 2026-12-24, owner (on Q1, results that cannot fail): "failures should be throwing, so the root should not
  need to handle that". Direction taken from it: `Status`, `IsError` and `Code` leave the root, and results
  that carry a failure as data today throw instead (design rule 1). This reopens the design's rejected
  alternative "Moving status off the root onto Run results only" and the 2026-10-21 "one status carrier"
  decision.
- 2026-12-24, owner (confirms and extends the entry above): `Status` leaves the root, and `IsError` too.
  `IsError` was an earlier attempt to structure the data flow from the engines up to the wire; with every
  failure thrown it is only a wire concern. So no engine or service result contract declares `IsError`; the
  wire layer computes it.
- 2026-12-24, owner (on Q1, direction; confirmed below): a red build or test run throws. First
  suggested in the Build and RunTest tools, then in their engines so the behaviour is the same everywhere. The
  owner's condition: facts are always returned, so no information is lost either way. Checked in source: the
  exceptions implement `IOperationError : IHasFacts` (code, message, category, facts), so facts travel on both paths.
- 2026-12-24, decided and reported (Q3): per method, the type implements the root, or the method becomes
  internal when only its own project calls it; nothing is dead. In-scope results that carry a failure as data
  (`TestCategoryPlan`, the three DocTrailer results, `CallerRewriteResult`) throw instead.
- 2026-12-24, owner (Q1, Q4): engines throw on a red build or test run, and the work is split in two plans. The
  contract, the throw mechanism and Build/RunTest moved to `plan_operation_success_contract.md`.
- 2026-12-24, owner (Q2): `ProposedChange` is created now for the three `MoveAllTypesToFiles*Async` methods only,
  ahead of stage 6.
- 2026-12-24, owner: the root these types gain is the new `IOperationSuccess`, not `IOperationResult`.
- 2026-12-24, decided and reported (step grounding): a failed trailer scan, ID check or close throws one new
  `DocumentationRefusedException : EditRefusedException` that also carries the `DocumentationOutcome`, because about 20
  tests tell the refusals apart by outcome and not by text. The interrupted close reports `WriteFailed`; today it is
  `InvalidArgument`.
- 2026-12-24, decided and reported (accepted wire changes, all small): `ExtractClassWithForwarders` now renders the hints
  of its applied change; `MoveFile` and `ProjectDoc` refusals keep code and text except the interrupted close above; an
  unexpected exception while planning test categories gets the server's generic error instead of its own sentence.
- 2026-12-24, decided and reported (review round 1): `CopyAndObsoleteCheckResult`, `CopyAndObsoleteEditResult` and
  `CopyAndObsoleteMigrationResult` keep `Refusal` in this plan, although design rule 1 drops failure members. They are not in
  the baselines, and `RunAsync` turns the refusal the caller rewrite now throws back into theirs. A `// TODO:` marks it.
- 2026-12-24, decided and reported (review round 1): a close with an unknown ID keeps today's `InvalidArgument`; its
  `CloseIdNotFound` fact names the cause.
- 2026-12-24, Readiness (plan-design): independent review clean at e682e9f84. Two step reviewers and one seams
  reviewer (`explore-tier2`, sonnet), two rounds; every finding applied, anchors exit 0.
- 2026-12-24, decided and reported (re-ground after phase 6c, 17af6f768): 6c moved classes into `Engines.Core` that the
  ratchet now scans, which added five `named-no-root` lines. `DiffApplyResult` and `ValidationCandidateResult` (an answer about
  a proposed change, like `WorkspaceHealthReport`) join Step 1 and clear four. The fifth,
  `ValidateAndApplyService.ValidateAndApplyAsync`, returns `ApplyOutcome`, which carries a failure as data until Step 23 of
  [plan_apply_changes_result_outcome](../plan_apply_changes_result_outcome.md); that step gives it the interface, so Step 10
  accepts this one line.
- 2026-12-24, as built (Step 2): `ExtractClassWithForwarders` renders no new hints yet. `AppliedChangeSummary` declares no
  `Facts` of its own, so the forwarder returns the interface's empty default until that type carries facts.

## Current design

- 6 of the 35 types need no root, because every public method that returns them becomes internal:
  `NamedArgumentsRewriteResult`, `SemanticReplaceSites`, `DeclarationInfo`, `RetryTargetHint`, `FileUsingContext`,
  `TestRunHint`.
- `DocumentChangeSet` leaves through `ProposedChange`: `Outcome` (the existing `EditOutcome`), `Changes`
  (`DocumentChangeSet`), `Facts`. It lives in `RoslynSentinel.Engines.Core/EditApplication/` and never reaches the wire.
- 23 types already mean success and only gain `IOperationSuccess`.
- 5 types (`TestCategoryPlan`, the three DocTrailer results, `CallerRewriteResult`) lose their failure member, their
  producers throw, and then they gain the interface.
- `CallerRewriteResult.Facts` (strings) clashes with `IHasFacts.Facts`; it is renamed `Notes`.
- `WorkspaceHealthReport` with `IsOperational: false` is an answer about health, so it counts as a success.
- The sibling records `CopyAndObsoleteCheckResult`, `CopyAndObsoleteEditResult` and `CopyAndObsoleteMigrationResult` keep
  their `Refusal`: no public method of an engine or service class returns them.

## Tests

The two return-shape ratchets are the main proof. Existing tests that read a failure member are converted to
`await Assert.ThrowsAsync<...>` plus `ErrorCode` (about 87 test lines: TestCategoryPlan 6, DocTrailer 22,
CallerRewriteResult about 59: ChangeNamespace 38, CopyAndObsoleteCallerRewrite 21).

| # | Test (class.method) | Layer | Behaviour | Fixture | Asserts and pass criterion |
| --- | --- | --- | --- | --- | --- |
| 1 | `LayerReturnShapeRatchetTests` (existing, both layers) | server ratchet | no `named-no-root` line left | reflection | passes with 0 such lines for the four projects |
| 2 | converted `TestCategoryTaggingEngineTests` | engine | a plan that cannot be made throws | as today | exception type and `ErrorCode` per producer (4) |
| 3 | converted `DocTrailerEngineTests` and `DocCloseTests` | engine | parse, scan, ID and close failures throw | as today | `Outcome` and `ErrorCode` of `DocumentationRefusedException`; hints in `Facts` |
| 4 | converted `ChangeNamespaceEngineTests` and `CopyAndObsoleteCallerRewriteTests` | engine | a refusal throws | as today | the same `ErrorCode` and structured detail as the old `Refusal` |
| 5 | `CopyAndObsoleteMigrationTests.RunAsync_CallerRewriteRefuses_KeepsTheCode` (new) | engine | the catch-all does not swallow a typed refusal | in-memory solution | `Refusal.ErrorCode` is `PreconditionNotMet`, not `Exception` |
| 6 | the existing tests of the three methods, plus `MoveAllTypesToFilesTests.MoveAllTypesToFiles_SingleTypeFile_IsAlreadyInTargetState` (new) | engine | `ProposedChange` replaces the bare set | as today | `Changes` holds the same files; `Outcome` tells a change from nothing to move |
| 7 | `DocumentationFoldFactsTests.Fold_CopiesResultFactsOntoError` (existing, extended, renamed `ProjectDocTool_EngineRefusal_KeepsCodeAndFacts`) | service | the `ProjectDocCore` catch-all does not swallow the engine's refusal | the class's `SetUp` (temp docs root, no git) | `ErrorCode` `InvalidArgument`; the `InvalidDocId` hint in `Facts` (asserted today) |

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Common.ResultContract.IOperationSuccess` | exists |
| type | `RoslynSentinel.Common.ErrorVocabulary.EditRefusedException` | exists |
| type | `RoslynSentinel.Engines.Core.EditApplication.EditOutcome` | exists |
| type | `RoslynSentinel.Engines.Core.EditApplication.DocumentChangeSet` | exists |
| type | `RoslynSentinel.Common.EditApplication.WriteRefusal` | exists |
| type | `RoslynSentinel.Common.ToolErrorDetail` | exists |
| type | `RoslynSentinel.Tests.Server.LayerReturnShapeRatchetTests` | exists |
| type | `RoslynSentinel.Tests.Server.OperationResultFactsTests` | exists |
| path | `docs/known-engine-return-shapes.txt` | exists |
| path | `docs/known-service-return-shapes.txt` | exists |
| path | `RoslynSentinel.Engines.Core/EditApplication/ProposedChange.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Basic/Docs/DocumentationRefusedException.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Services.Basic/Snippets/ReplaceSnippetResult.cs` | exists |
| path | `RoslynSentinel.Common/WorkspaceManagement/CompilationWarmupModels.cs` | exists |
| path | `RoslynSentinel.Engines.Analysis/TypePlacementModels.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/ChangeSignatureContracts.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/ChangeSignatureTargetShape.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/ForwarderRetargetResult.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/MemberExtractionTypes.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/MoveMemberResult.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/CopyAndObsoleteCallerRewriteResult.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/TestCategoryTaggingModels.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/DocumentationOutcome.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Refactoring/TestCategoryTaggingService.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Basic/TestCategoryApplyTests.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Navigation/CallGraphNode.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Navigation/ReverseCallGraphNode.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Navigation/TypeHierarchyReport.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Navigation/TypeLookupItems.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Navigation/UsageTargetResolver.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Support/BestInsertionResult.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Support/DiscoveryEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Support/StaticConversionEdits.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Refactoring/ExtractClassWithForwardersResult.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Refactoring/RetargetForwarderCallersResult.cs` | exists |
| path | `RoslynSentinel.Services.Core/Data/FileOutlineResult.cs` | exists |
| path | `RoslynSentinel.Services.Core/Navigation/WorkspaceReadNavigationService.cs` | exists |
| path | `RoslynSentinel.Services.Core/WorkspaceManagement/WorkspaceHealthReport.cs` | exists |
| snippet | `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs`: `public static RetryTargetHint? BuildFindReferencesNextCall(` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs`: `public async Task<FileUsingContext?> GetFileUsingContextAsync(` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs`: `public async Task<TypeLookupItems<string>> FindStructuralInterfaceMatchesAsync(` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/SemanticReplace/SemanticReplaceEngine.cs`: `public static DeclarationInfo? DescribeDeclaration(` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/SemanticReplace/SemanticReplaceEngine.cs`: `public async Task<SemanticReplaceSites> CollectSitesAsync(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`: `public static TestRunHint? FirstFailureRerunHint(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/RoslynSentinel.Services.Basic.csproj`: `<InternalsVisibleTo Include="RoslynSentinel.Tests.Tools.Basic" />` | 1 match |
| snippet | `RoslynSentinel.Engines.Basic/TypeFiles/BasicRefactoringEngine.cs`: `public async Task<DocumentChangeSet> MoveAllTypesToFiles` | 3 matches |
| snippet | `RoslynSentinel.Engines.Basic/TestCategorization/TestCategoryTaggingEngine.cs`: `TestCategoryPlan.Failed(new ResultError(` | 5 matches |
| snippet | `RoslynSentinel.Engines.Basic/CopyAndObsolete/CopyAndObsoleteCallerRewrite.cs`: `CallerRewriteResult.Refused(` | 11 matches |
| snippet | `RoslynSentinel.Engines.Basic/NamespaceEdit/ChangeNamespaceEngine.cs`: `CallerRewriteResult.Refused(` | 13 matches |
| snippet | `RoslynSentinel.Engines.Basic/CopyAndObsolete/CopyAndObsoleteMigration.cs`: `catch (Exception ex) when (ex is not OperationCanceledException)` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`: `if (rewrite.Refusal is { } refusal)` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`: `if (plan.Refusal is { } refusal)` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Docs/DocumentationService.cs`: `catch (Exception ex)` | 1 match |
| tool | `RenameSymbol.newName` | parameter exists |
| tool | `RunTest.environment` | parameter exists |
| slice | Step 1: 18 files, 18 edits, 4 projects, 1 operation | within tier S3 |
| slice | Step 2: 6 files, 8 edits, 3 projects, 2 operations | within tier S3 |
| slice | Step 3: 6 files, 9 edits, 3 projects, 1 operation | within tier S3 |
| slice | Step 7: 1 operation, 9 files, 35 call sites, 3 projects | within tier S3 |

## Execution rules

Run mode: Batched - 10 steps over six production and five test projects, five of them for the senior lane.

- Precondition: Step 1 (the interface) and Step 4 (the ratchets accept it) of
  [plan_operation_success_contract](../plan_operation_success_contract.md) are committed (e3fe0f663). Its other steps are not needed.
- All C# through the MCP tools. Several edits to one file go in one `batchEdits` call. `.csproj` files with Edit.
- `Build` 0 errors before every commit. One `Build` or `RunTest` at a time. One commit per step.
- Tests: `RunTest(scope: project, scopeName: <project>, filter: ...)` with the filter each step names. Never unfiltered.
  The dispatcher runs them; implementers do not.
- "Test N" in a step is row N of the Tests table. The brief quotes that row (name, fixture, asserts).
- Baselines: after each step the dispatcher runs `LayerReturnShapeRatchetTests` (project `RoslynSentinel.Tests.Server`)
  once with `environment` `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`, checks that the diff of the two files only
  removes entry lines (the count headers change with them), and commits them with the step. Nobody edits the files by hand. This is "**rewrite the baselines**" below.
- Every new rooted type falls under `OperationResultFactsTests`. If that test names a type, the type declares
  `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts` and forwards the facts of the member it wraps.
- A type that implements `IHasFacts` today gets `IOperationSuccess` in its place (it derives from `IHasFacts`).
- No step starts before the one above it is committed. Exception: Steps 1 to 6 are independent, except Step 5 on
  Step 3, so a blocked one can be skipped and resumed. Steps 7 to 9 run in order.
- NEW-DTO: `ProposedChange` (owner decision; no existing record holds a multi-file proposal with an outcome:
  `DocumentEditResult` is one file, `AppliedChangeSummary` is an applied change). `DocumentationRefusedException` is an
  exception, not a DTO.
- ASCII only in comments, docs and messages.
- Overlap: `plan_common_phase6c_hub_families_move` (done 2026-12-24) moved `EditApplication` out of `Common`, and
  `plan_service_tests_into_service_projects` (APPROVED) moves tests out of `Tests.Server`. Either order works: find a moved
  file by type name with `Search(mode: symbol)`. No baseline is pinned.

| Step | Files | Edits | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 18 | 18 | 4 | S3: 200 files, 30 tool calls | implementer-sweep |
| 2 | 6 | 8 | 3 | S3 | implementer-sweep |
| 3 | 6 | 9 | 3 | S3 | implementer-sweep |
| 4 | 6 | ~17 | 5 | over D2 | implementer-senior |
| 5 | 6 | ~18 | 5 | over D2 | implementer-senior |
| 6 | 11 | ~60 | 5 | over D2 | implementer-senior |
| 7 | 9 | 1 call | 3 | S3 | implementer-sweep |
| 8 | 4 | ~55 | 3 | over D2 | implementer-senior |
| 9 | 8 | ~60 | 3 | over D2 | implementer-senior |
| 10 | 4 docs | ~5 | 0 | - | main session |

File counts are without the two baseline files.

## Steps

### Step 1 - Eighteen engine-returned types gain the interface

- **Files and types:**

  | File | Type |
  | --- | --- |
  | `RoslynSentinel.Services.Basic/Snippets/ReplaceSnippetResult.cs` | `ReplaceSnippetResult` (replaces `IHasFacts`) |
  | `RoslynSentinel.Common/WorkspaceManagement/CompilationWarmupModels.cs` | `CompilationWarmupResult` |
  | `RoslynSentinel.Engines.Basic/ChangeSignatureContracts.cs` | `ChangeSignatureTarget` |
  | `RoslynSentinel.Engines.Basic/ChangeSignatureTargetShape.cs` | `ChangeSignatureTargetShape` |
  | `RoslynSentinel.Engines.Basic/ForwarderRetargetResult.cs` | `ForwarderRetargetResult` |
  | `RoslynSentinel.Engines.Basic/MemberExtractionTypes.cs` | `MemberExtractionResult` |
  | `RoslynSentinel.Engines.Basic/MoveMemberResult.cs` | `MoveMemberResult` |
  | `RoslynSentinel.Engines.Core/Navigation/CallGraphNode.cs` | `CallGraphNode` |
  | `RoslynSentinel.Engines.Core/Navigation/ReverseCallGraphNode.cs` | `ReverseCallGraphNode` |
  | `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs` | `MemberSourceInfo` |
  | `RoslynSentinel.Engines.Core/Navigation/TypeHierarchyReport.cs` | `TypeHierarchyReport` |
  | `RoslynSentinel.Engines.Core/Navigation/TypeLookupItems.cs` | `TypeLookupItems<T>` |
  | `RoslynSentinel.Engines.Core/Navigation/UsageTargetResolver.cs` | `UsageSearchHits<T>` |
  | `RoslynSentinel.Engines.Core/Support/BestInsertionResult.cs` | `BestInsertionResult` |
  | `RoslynSentinel.Engines.Core/Support/DiscoveryEngine.cs` | `RenameImpactPreview` |
  | `RoslynSentinel.Engines.Core/Support/StaticConversionEdits.cs` | `StaticConversionResult` |
  | `RoslynSentinel.Engines.Core/Snippets/DiffEngine.cs` | `DiffApplyResult` |
  | `RoslynSentinel.Engines.Core/EditApplication/ValidationEngine.cs` | `ValidationCandidateResult` |

- **Depends on:** the precondition. **Effect:** text-neutral (the interface has no serialized member).
- **Change:** add `IOperationSuccess` to the type's base list; keep every other interface. Add
  `using RoslynSentinel.Common.ResultContract;` where it is missing. In `TypeHierarchyReport`, delete the comment that starts "Not an IOperationResult:".
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~LayerReturnShapeRatchetTests|FullyQualifiedName~OperationResultFactsTests|FullyQualifiedName~OperationResultCodeSweepTests`.
- **Defaults:** no other member is added or removed. A type with a member that already means failure is left alone and
  reported.
- **Lane:** implementer-sweep, one `ReplaceSnippet` per file. **Effort:** S.

### Step 2 - Seven service-returned types gain the interface

- **Files and types:**

  | File | Type |
  | --- | --- |
  | `RoslynSentinel.Engines.Analysis/TypePlacementModels.cs` | `TypeConsumersResult`, `SuggestTypePlacementResult` |
  | `RoslynSentinel.Services.Basic/Refactoring/ExtractClassWithForwardersResult.cs` | `ExtractClassWithForwardersResult` |
  | `RoslynSentinel.Services.Basic/Refactoring/RetargetForwarderCallersResult.cs` | `RetargetForwarderCallersResult` (replaces `IHasFacts`) |
  | `RoslynSentinel.Services.Core/Data/FileOutlineResult.cs` | `FileOutlineResult` |
  | `RoslynSentinel.Services.Core/Navigation/WorkspaceReadNavigationService.cs` | `MethodSourceResult` |
  | `RoslynSentinel.Services.Core/WorkspaceManagement/WorkspaceHealthReport.cs` | `WorkspaceHealthReport` (replaces `IHasFacts`) |

- **Depends on:** the precondition. **Effect:** text-neutral, except that `ExtractClassWithForwarders` renders the hints of
  its applied change.
- **Change:** as Step 1. `ExtractClassWithForwardersResult` also declares
  `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts => Applied.Facts;`.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; the filter of Step 1; `RoslynSentinel.Tests.Services.Basic`,
  filter `FullyQualifiedName~ExtractClass`.
- **Defaults:** as Step 1.
- **Lane:** implementer-sweep. **Effort:** S.

### Step 3 - Eight methods become internal

- **Files:** `RoslynSentinel.Engines.Basic/NamedArguments/NamedArgumentsEngine.cs` (`Rewrite`),
  `RoslynSentinel.Engines.Basic/SemanticReplace/SemanticReplaceEngine.cs` (`CollectSitesAsync`, `DescribeDeclaration`),
  `RoslynSentinel.Engines.Basic/TestCategorization/TestCategoryTaggingEngine.cs` (`PlanForSolutionAsync`),
  `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs` (`BuildFindReferencesNextCall`,
  `FindStructuralInterfaceMatchesAsync`, `GetFileUsingContextAsync`),
  `RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs` (`FirstFailureRerunHint`),
  `RoslynSentinel.Services.Basic/RoslynSentinel.Services.Basic.csproj`.
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:** `public` becomes `internal` on the eight methods. The project file gains
  `<InternalsVisibleTo Include="RoslynSentinel.Tests.Tools.Basic.BuildRunTest" />` beside the existing entries: `RunTestTests`
  calls `FirstFailureRerunHint`. The other test callers are in projects that already see the internals.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~LayerReturnShapeRatchetTests`.
- **Defaults:** a caller in another production project that the build names: leave that method public, give its result type
  `IOperationSuccess` (not `TestCategoryPlan`: Step 5 does that) and report it. The result types keep their accessibility.
- **Lane:** implementer-sweep. **Effort:** S.

### Step 4 - `ProposedChange` for the three move-all methods

- **Files:** `RoslynSentinel.Engines.Core/EditApplication/ProposedChange.cs` (new),
  `RoslynSentinel.Engines.Basic/TypeFiles/BasicRefactoringEngine.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`,
  `RoslynSentinel.Tests.Engines.Basic/MoveAllTypesToFilesTests.cs`, `RoslynSentinel.Tests.Engines.Basic/RegressionTests.cs`,
  `RoslynSentinel.Tests.Engines.Advanced/BasicRefactoringEngineFormatCharacterizationTests.cs`.
- **Depends on:** the precondition. **Effect:** text-neutral on the wire.
- **Change:**
  - `public record ProposedChange : IOperationSuccess` in namespace `RoslynSentinel.Engines.Core.EditApplication`, the shape of
    the design doc without `Status`: `public required EditOutcome Outcome { get; init; }`,
    `public required DocumentChangeSet Changes { get; init; }` and
    `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; init; } = [];`. Not sealed: stage 6 derives records from it.
    Doc comment: the change an engine proposes and has not written; `AlreadyInTargetState` with an empty set means there was
    nothing to change.
  - `MoveAllTypesToFilesAsync`, `MoveAllTypesToFilesInProjectAsync` and `MoveAllTypesToFilesInSolutionAsync` return
    `Task<ProposedChange>`: `Outcome` is `EditOutcome.AlreadyInTargetState` for an empty set (every type already
    has its own file; design rule 1), else `EditOutcome.Modified`. One
    private helper builds it. The private `MoveAllTypesToFilesForDocumentAsync` stays as it is.
  - `CoreRefactoringService.MoveAllTypesToFilesTool` passes `.Changes` to `MoveAllTypesToFilesCore`, which stays as it is.
  - Tests: every use that reads the returned set reads `.Changes`; the three `ThrowsAsync` uses do not change. In the two ternaries of `BasicRefactoringEngineFormatCharacterizationTests` it goes on
    the `MoveAllTypesToFilesAsync` arm only. `MoveAllTypesToFiles_MovesAllSecondaryTypes` also asserts
    `Outcome` `Modified`. New test `MoveAllTypesToFiles_SingleTypeFile_IsAlreadyInTargetState` in `MoveAllTypesToFilesTests`:
    one type in a file of its name gives `AlreadyInTargetState` and an empty set.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Engines.Basic`, filter
  `FullyQualifiedName~MoveAllTypesToFilesTests|FullyQualifiedName~RegressionTests`; `RoslynSentinel.Tests.Engines.Advanced`,
  filter `FullyQualifiedName~BasicRefactoringEngineFormatCharacterizationTests`.
- **Defaults:** no other engine method moves to `ProposedChange` here (stage 6).
- **Lane:** implementer-senior. **Effort:** M.

### Step 5 - Test category planning throws

- **Files:** `RoslynSentinel.Engines.Basic/TestCategoryTaggingModels.cs`,
  `RoslynSentinel.Engines.Basic/TestCategorization/TestCategoryTaggingEngine.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/TestCategoryTaggingService.cs`,
  `RoslynSentinel.Tests.Engines.Basic/TestCategoryTaggingEngineTests.cs`,
  `RoslynSentinel.Tests.Services.Basic/TestCategoryApplyTests.cs`,
  `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`.
- **Depends on:** Step 3. **Effect:** same code and message for the four refusals. The unknown scope entry also
  records its missing target kind on the operation context, as every `NotFoundException` with a kind does.
- **Change:**
  - `PlanCoreAsync`: the three `InvalidArgument` failures throw `InvalidArgumentException`; the unknown `testScope` entry throws
    `NotFoundException` with the same `ProjectNotFoundDetail.Build` text, kind `MissingTargetKinds.Project` and the entry as name.
  - `PlanForSolutionAsync`: the `try`/`catch` goes; the server maps an unexpected exception. Its doc comment says failures are thrown.
  - `TestCategoryPlan`: `Error` and `Failed` go; it implements `IOperationSuccess`; `Parameters` becomes non-nullable.
  - `TestCategoryTaggingService.TagAsync`: the `plan.Error` check goes.
  - `OperationResultCodeSweepTests.ResultErrorMemberAllowlist`: remove `RoslynSentinel.Engines.Basic.TestCategoryPlan.Error`.
  - Tests: `InvalidOptions_ReturnStructuredErrors` becomes `InvalidOptions_ThrowTypedExceptions`: `Assert.ThrowsAsync` with the
    exception type and `ErrorCode` per case, without the message asserts, plus a new case for an out-of-range
    `ClassLevelThreshold` (four in all). Delete the three `plan.Error, Is.Null` asserts: one in the helper `Project` of
    `TestCategoryTaggingEngineTests`, two in `TestCategoryApplyTests`.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Engines.Basic`, filter
  `FullyQualifiedName~TestCategoryTaggingEngineTests`; `RoslynSentinel.Tests.Services.Basic`, filter
  `FullyQualifiedName~TestCategoryApplyTests`; `RoslynSentinel.Tests.Server`,
  filter `FullyQualifiedName~OperationResultCodeSweepTests|FullyQualifiedName~OperationResultFactsTests`.
- **Defaults:** if a non-nullable
  `Parameters` needs an edit outside these files, keep it nullable.
- **Lane:** implementer-senior. **Effort:** M.

### Step 6 - Trailer scan, ID check and close throw

- **Files:** `RoslynSentinel.Engines.Basic/Docs/DocumentationRefusedException.cs` (new),
  `RoslynSentinel.Engines.Basic/Docs/DocTrailerEngine.cs`, `RoslynSentinel.Services.Basic/Docs/DocumentationService.cs`,
  `RoslynSentinel.Tests.Engines.Basic/DocCloseTests.cs`, `RoslynSentinel.Tests.Engines.Basic/DocTrailerEngineTests.cs`, in
  `RoslynSentinel.Tests.Services.Basic`: `DocumentationResultMappingTests.cs`, `DocumentationToolsTests.cs`,
  `DocumentationFoldFactsTests.cs`, `DocumentationPinTests.cs`, and in `RoslynSentinel.Tests.Server`:
  `DocumentationWireShapeTests.cs`, `RenderSeamTests.cs`.
- **Depends on:** the precondition. **Effect:** same code, message and hints, except `WriteFailed` for an interrupted close.
- **Change:**
  - `public sealed class DocumentationRefusedException : EditRefusedException` with constructor
    `(DocumentationOutcome outcome, string errorCode, string message, Exception? innerException = null)` and a public `Outcome`.
  - `DocTrailerEngine`: the two failures of `ScanTrailers`, the three of `ValidateId` and every `CloseFail` throw it with
    today's outcome, message and `DocHint` facts. The code is `FailureCode.InvalidArgument`; the close interrupted by an
    `IOException` or `UnauthorizedAccessException` uses `FailureCode.WriteFailed` and passes that exception as inner.
    `CloseFail` returns the exception and its callers write `throw CloseFail(...)`; its parameters that only filled the result go.
    An ID that is not found by `ValidateId` stays a success with its message.
  - `DocTrailerScanResult`, `DocTrailerIdResult` and `DocCloseResult`: `Error` goes; each implements `IOperationSuccess`; `Facts`
    and `Outcome` stay. The class comment "Nothing here throws for git or IO problems" says that a failure throws.
  - `DocumentationService.ProjectDocCore`: `catch (DocumentationRefusedException) { throw; }` before the catch-all.
    `Fold`: the three arms return null (no failure is possible); its doc comment follows.
  - Tests: an assert on `Error` and `Outcome` becomes an assert on the thrown exception's `Outcome` and `ErrorCode`.
    `AssertRefusedWithoutWriting` in `DocCloseTests` loses its message-fragment parameter and its two asserts on result flags; it
    keeps the outcome, adds the code, and keeps the unchanged-files snapshot. In `DocumentationResultMappingTests` delete
    `Fold_DocTrailerScanResult_Error`, `Fold_DocTrailerIdResult_Error`, `Fold_DocCloseResult_Error` and
    `Fold_ErrorWithUnspecifiedOutcome_IsError`; the `_Success` ones stay. Test 7 extends an existing test.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Engines.Basic`, filter
  `FullyQualifiedName~DocCloseTests|FullyQualifiedName~DocTrailerEngineTests`; `RoslynSentinel.Tests.Services.Basic`, filter
  `FullyQualifiedName~Documentation`; `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~DocumentationWireShapeTests|FullyQualifiedName~RenderSeamTests|FullyQualifiedName~OperationResultFactsTests`.
- **Defaults:** all `DocumentationOutcome` values stay. A listed test file that compiles and passes unchanged is not edited.
  The read, write and list results of `ProjectDocCore` keep their error members (stage 5).
- **Lane:** implementer-senior. **Effort:** M.

### Step 7 - Rename `CallerRewriteResult.Facts` to `Notes`

- **Files:** `RoslynSentinel.Engines.Basic/CopyAndObsoleteCallerRewriteResult.cs` and the files `RenameSymbol` updates (the engines,
  services and tests of Steps 8 and 9).
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:** one `RenameSymbol` call on the record's `Facts` parameter-property, new name `Notes`. Then the parameter's doc
  comment and any `with { Facts = ... }` the tool reports as a residual mention.
- **Done when:** `Build` 0 errors.
- **Defaults:** the word "facts" in local names and comments stays.
- **Lane:** implementer-sweep. **Effort:** S.

### Step 8 - The namespace planner throws

- **Files:** `RoslynSentinel.Engines.Basic/NamespaceEdit/ChangeNamespaceEngine.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`,
  `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`,
  `RoslynSentinel.Tests.Engines.Basic/ChangeNamespaceEngineTests.cs`.
- **Depends on:** Step 7. **Effect:** same code, message and detail on the wire.
- **Change:**
  - The 13 `return CallerRewriteResult.Refused(...)` become `throw WriteRefusal.ToException(<the same ResultError>)`.
    `ExpandMovesAsync` returns `Task`; its two callers in `PlanAsync` only await it. A result of
    `CopyAndObsoleteCallerRewrite.RewriteAsync` that still holds a `Refusal` (Step 9 ends that) is thrown the same way before
    `PlanAsync` returns.
  - `CoreRefactoringService.ChangeNamespaceTool`: the `plan.Refusal` check goes.
  - `WholeFileWriteService.ComposeNamespaceUpdateAsync`: the `rewrite.Refusal` check goes. The `PlanAsync` call goes into a `try`; `catch (SentinelException ex)`
    returns the tuple it returns today, with `ToolErrorDetail.ToResultError(ex, "MoveFile")` in place of `refusal`, so the
    message keeps its "MoveFile: namespaceHandling update could not plan the namespace change: ... Nothing was moved." form.
  - Tests: the helper `AssertRefused` takes the planning call as a delegate, asserts `EditRefusedException` and its `ErrorCode`,
    and returns the exception; asserts on `Refusal` read the exception. One test keeps the old form until Step 9, because it
    calls `CopyAndObsoleteCallerRewrite.RewriteAsync` directly: `Change_OverlappingEdits_RefusesWithEditOverlap_NotSkipped`
    asserts `result.Refusal!.ErrorCode` inline. The asserts `IsRefusal, Is.False` stay until Step 9 too.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Engines.Basic`, filter
  `FullyQualifiedName~ChangeNamespaceEngineTests`; `RoslynSentinel.Tests.Services.Basic`, filter
  `FullyQualifiedName~ChangeNamespace|FullyQualifiedName~MoveFile`.
- **Defaults:** `CallerRewriteResult.Refusal` stays until Step 9. No baseline changes in this step.
- **Lane:** implementer-senior. **Effort:** M.

### Step 9 - The caller rewrite throws, and the last type gains the interface

- **Files:** `RoslynSentinel.Engines.Basic/CopyAndObsolete/CopyAndObsoleteCallerRewrite.cs`,
  `RoslynSentinel.Engines.Basic/CopyAndObsolete/CopyAndObsoleteMigration.cs`,
  `RoslynSentinel.Engines.Basic/CopyAndObsoleteCallerRewriteResult.cs`,
  `RoslynSentinel.Engines.Basic/NamespaceEdit/ChangeNamespaceEngine.cs`,
  `RoslynSentinel.Tests.Engines.Basic/CopyAndObsoleteCallerRewriteTests.cs`,
  `RoslynSentinel.Tests.Engines.Basic/CopyAndObsoleteMigrationTests.cs`,
  `RoslynSentinel.Tests.Engines.Basic/ChangeNamespaceEngineTests.cs`, plus one line in
  `RoslynSentinel.Tests.Server/OperationResultCodeSweepTests.cs`.
- **Depends on:** Step 8. **Effect:** same code, message and detail on the wire.
- **Change:**
  - The 11 `Refused(...)` returns throw `WriteRefusal.ToException(...)`. The overload that does not use `await` becomes `async`,
    so its refusal is a faulted task and not a throw at the call.
  - `CopyAndObsoleteMigration.RunAsync`: before the catch-all,
    `catch (SentinelException ex) { return CopyAndObsoleteMigrationResult.Refused(ToolErrorDetail.ToResultError(ex, "copyAndObsolete")); }`.
    The two `pass.Refusal` checks in `RunCoreAsync` go. The doc comment says a typed refusal keeps its code.
    `// TODO:` at the catch: the `CopyAndObsolete*Result` records still carry `Refusal`; one `INBOX.md` line.
  - `CallerRewriteResult`: `Refusal`, `IsRefusal` and both `Refused` go; it implements `IOperationSuccess`. The rethrow of Step 8 in
    `ChangeNamespaceEngine` goes, and its doc comment that refers to `Refusal` names the thrown exception.
  - `OperationResultCodeSweepTests.ResultErrorMemberAllowlist`: remove `RoslynSentinel.Engines.Basic.CallerRewriteResult.Refusal`.
  - Tests: `AssertFactsAndOptions` and the refusal tests take the call as a delegate, as in Step 8. Asserts
    `IsRefusal, Is.False` on a `CallerRewriteResult` go (a returned result is a success); those on a check or an edit result
    stay. `Refused_RefusedCheck_PassesItsRefusalThrough` compares the exception's `ErrorCode` and `Message` with
    `check.Refusal`. `Change_OverlappingEdits_RefusesWithEditOverlap_NotSkipped` asserts `EditRefusedException` with
    `PreconditionNotMet` and the `EditOverlap` in its structured detail. Test 5 passes an accepted check whose `Types` holds
    only names the source does not declare, so the rewrite refuses with `PreconditionNotMet`.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Engines.Basic`, filter
  `FullyQualifiedName~CopyAndObsolete|FullyQualifiedName~ChangeNamespaceEngineTests`; `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~OperationResultCodeSweepTests|FullyQualifiedName~OperationResultFactsTests|FullyQualifiedName~LayerReturnShapeRatchetTests`.
- **Defaults:** if an earlier stage refuses the check of test 5 first, stop and report (RESCOPE): test 5 is the only proof that the catch-all keeps the code.
- **Lane:** implementer-senior. **Effort:** M.

### Step 10 - Final count and docs

- **Files:** `docs/current/design/design_result_taxonomy.md`, `docs/current/references/reference_common_family_map.md` (only if it
  lists a file whose role changed), `.claude/skills/dto-conventions/SKILL.md`, `docs/current/TODO.md`.
- **Depends on:** Steps 1 to 9. **Effect:** text-neutral.
- **Change:**
  - Check that the two baselines hold no `named-no-root` line under the headers `Engines.Core`, `Engines.Basic`,
    `Services.Core` and `Services.Basic`, except `ValidateAndApplyService.ValidateAndApplyAsync` (Decision, re-ground after phase 6c).
  - Design doc: `ProposedChange` exists and where; the stage 3 progress row says this plan is done, and the stage is done only when
    [plan_operation_success_contract](../plan_operation_success_contract.md) is too. Stage 6 may start when the Core, Basic, Git and
    BuildTest projects have left both baselines (stages 4 and 5). `dto-conventions`: name `ProposedChange` as the record for a multi-file proposal.
  - `TODO.md`: this plan's line goes.
- **Done when:** the check finds only that one line and the docs say so.
- **Defaults:** a line that is left is not hidden: report the method and why, and keep the plan open.
- **Lane:** main session. **Effort:** S.

## Out of scope

See the non-goals in "Original intent".

## Risks and open decisions

None open.
