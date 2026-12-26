# Plan: service methods of the Core and Basic projects declare their result type instead of `object`

**Status:** APPROVED 2026-12-25, amended 2026-12-26. The 46 `object` service methods of the Core and Basic projects get declared result types, mostly by one method per operation; start after overnight session 17099ddd is done.

**Part of:** [design_result_taxonomy](../design/design_result_taxonomy.md), stage 5 (declared types in place of `object`).

## Problem

Rule 2 of the result taxonomy says a public operation returns a named record that implements `IOperationSuccess`.
`docs/known-service-return-shapes.txt` still holds 47 methods of `Services.Core` (10) and `Services.Basic` (37) that return
`object`, and `docs/known-untyped-tool-returns.txt` holds the tools that pass those results on.

## Original intent

Confirmed by the owner 2026-12-25.

- Goal: the 47 service methods (46 since 19bdc0c61) get a declared result type, and the tool methods that pass the results on get one too.
- Hard requirements: each method gets the type that fits it, with no wrapper added just to satisfy the ratchet; no information
  leaves a tool response without being listed.
- Non-goals: the `object` methods of `Services.Advanced` and their tools; `DocumentEditResult` (stage 6).
- It worked when: neither return-shape baseline has a line of the Core, Basic, Git or BuildTest projects, and the tool baseline has
  lost the matching lines.
- Why: these are the last lines that hold back stage 6.
- Parent target: design rule 2 and the Kinds table (the kind of an operation fixes what each layer returns).

## Decision

- 2026-12-25, owner: the goal and scope above are right.
- 2026-12-25, grounding (two explore-tier2 runs at 7c6151e13):
  - A plain tool return is serialized by its runtime type (`PlainReturn.Wrap` puts it in `SentinelCallToolResult<object>`), so the
    declared type of a tool or service method does not change the wire. A nested property typed as a base does lose derived members.
  - 26 of the 47 need no design choice: 23 return one named type, `AnalyzerRules` one bare list, and the two git methods share `GitResult`.
  - 21 return several shapes: `MoveAllTypesToFilesTool`, `SummaryComment`, `UsingDirective`, `ConstructorParameter`, `MethodSignature`,
    `ParameterEdit`, `Member`, `SemanticFindReplaceTool`, `TagAsync`, `ApplyDiffTool`, `ApplyUnifiedDiffTool`, `ProjectDocCore`,
    `ProjectDocTool`, `Search`, `AddZeroHitEvidence`, `FindReferences`, `GetDiagnostics`, `ReadFile`, `GetTypeInfo`, `InspectSymbol`,
    `ListSolutionItems`.
- 2026-12-25, owner (questions 1 and 2, the last answer of the day; it replaces "unions go first"): a service method that covers several
  operations with different results is split into one service method per result. That is this plan, and it does not wait for .NET 11 or
  unions, which get their own design ([draft](plan_net11_and_union_support.md)). The tools keep their names and parameters.
- 2026-12-25, decided and reported: splitting goes before merging, because it changes no output. Shapes are merged only where the output
  stays the same (`FindReferences`, `SemanticFindReplaceTool`). The bare lists of `ListSolutionItems` and
  `AnalyzerRules` become objects that hold the list, as in stage 4.
- 2026-12-25, grounding (second round, both explorers, from source, nothing run): the tool method is the only production caller of every
  method, except `SearchRetryProbe` (calls `SearchSolutionText`, `LocateSymbol`, `ListAll`), `ParameterEdit` (calls `MethodSignature` and `ConstructorParameter`) and `Search` (calls `FindReferences` and
  `AddZeroHitEvidence`). About 690 test call sites use the service methods. The wire options omit null properties.
- 2026-12-25, decided and reported (after that grounding):
  - `ListSolutionItems` is not split: every kind returns one record with the optional parts of `SolutionItemsAllResult`. The lists have to
    be wrapped anyway, and one record keeps one field name per kind of row. `RunnerServerLaunch.ReadProjectListing` (PlanStepRunner) reads the
    bare list today and changes in the same step.
  - The apply methods of the two diff services return one record derived from `ApplyChangesResult` with `Diff` and `DiffHunkFindings`. Plain
    output stays; with `returnDiff` the fields under `result` move up one level. `LargeResultOffloadFilter` reads the old path and follows.
  - `MoveAllTypesToFiles`: "nothing to move" becomes an empty result instead of a string.
  - `DocWriteResult` loses `isError` on the wire; the failures of `ProjectDocCore` are thrown where they arise, so `Fold` goes.
  - `GitTool` and `GitRemoteTool` declare `GitResult` and are not split; `GitEngine` still returns failures, so `GitResult` keeps
    `IOperationResult`. The same holds for `ProjectEditResult` (one Advanced producer). Both pass the ratchet.
  - Checks that a parameter does not fit the operation move to the tool method, because the split service methods no longer have the
    parameter. The search check runs a retry search, so it stays a service method that returns `Task`.
- 2026-12-25, owner (question 3): a tool method that still covers several operations with different results declares
  `Task<IOperationSuccess>`, with a `// TODO:` that names the union follow-up. This is an approved exception to rule 2, which asks for a
  named record; it is interim until unions are available.
- 2026-12-25, owner (question 4): the split goes to one service method per operation, each with only its own parameters.
- 2026-12-25, decided and reported (source read at 446ba197d; the split methods by name):
  - `MethodSignature` -> `ViewMethodParameters`, `AddMethodParameter`, `RemoveMethodParameter`, `SetParamsModifier(bool present)`.
  - `ConstructorParameter` -> `ViewConstructorParameters`, `AddConstructorParameter` (only this one takes `callSiteFixups`), `RemoveConstructorParameter`.
  - `ParameterEdit` leaves the service; its checks (`RejectForeignParams`, `MissingForAction`) move to `ParameterEditTool`.
  - `Member` -> `ViewContainerMembers`, `ViewMemberSource`, `ReplaceMember`, `RemoveMember`, `RemoveMembers` (the set), `AddTopLevelType`, `AddMember`; the
    private helpers of the same operations become these methods.
  - `UsingDirective`, `SummaryComment` -> `View...`, `Add...`, `Remove...` each.
  - `ApplyDiffTool` and `ApplyUnifiedDiffTool` hold the same diff code twice. Four methods replace both: `ApplyFiles`, `ValidateFiles`, `ApplyUnifiedDiff`,
    `ValidateUnifiedDiff`; the last two take the `operationLabel` that the write path and the messages already use. `WholeFileWriteService` (1604 lines) shrinks.
  - `MoveAllTypesToFilesTool` -> `MoveAllTypesInFile`, `MoveAllTypesInProject`, `MoveAllTypesInSolution`. `TagAsync` -> `PlanSummaryAsync`,
    `PlanDetailAsync`, `ApplyCategoriesAsync`. `ReadFile` -> `ReadSource`, `ReadMember`. `InspectSymbol` -> `GetSymbolInfo`, `GetBlastRadius`.
    `GetTypeInfo` -> `GetTypeHierarchy`, `GetTypeMembers`, `GetTypeHierarchyAndMembers`.
  - `Search` -> `SearchText`, `SearchSymbol`, `SearchUsages(kind)`, `SearchAttribute`, `SearchDeclarations(kind)`: operations whose parameters are equal share a
    method. `RequireFittingParametersAsync` holds the missing-query check and the misplaced-parameter check, in today's order; the tool calls it first.
  - `ProjectDocCore` and `ProjectDocTool` -> `ScanTrailers`, `ValidateTrailerId`, `CloseDocument`, `ListDocuments`, `ReadDocument`, `WriteDocument`.
  - The new methods have no `autoStage` parameter. Every tool passes true and the branches for false are unreachable from the wire (parked TODO.md entry
    "SummaryComment preview remove claims a removal that did not happen", which this closes). Three tests use false: two in `MemberOutcomeFollowsCauseTests`, one
    in `UsingDocsTypedMemberTests`.
  - `AddZeroHitEvidence<T>(SearchMode, string?, T payload) where T : class, IOperationSuccess, IOtherDataResult`; `IsZeroHit` stays. `ReturnShapeClassifier`
    rule 3 returns `Other` for every type parameter, so it learns: a parameter constrained to `IOperationSuccess` is `Root`.
  - Root facts (metadata of the probe build): `IHasFacts.Facts` has a default implementation, so a record without facts takes the root by adding
    `IOperationSuccess` only. Without any root today: `MemberSourceViewResult`, `SummaryCommentViewResult`, `FileSourceResult`, `TypeMembersResult`, `TypeInfoResult`,
    `MoveAllTypesPreview`, `CallersSearchResult`, `ImplementationsSearchResult`, `ReferencesSearchResult`, `SymbolListResult`, `TextSearchResult`,
    `SymbolRelationshipsResult`, `SolutionItemsAllResult`, `DiagnosticsSummaryResult`, `NamedArgumentsResult`, `RenameSymbolView`, `UndoChangeResult`,
    `OperationDetailResult`, `LoadSolutionResult`. On `IOperationResult` today: `ApplyChangesResult`, `DiagnosticReport`, `DocReadResult`, `DocWriteResult`,
    `DocListResult`, `TestCategoryAppliedSummary`, `QualifyCrefsSummary`, `ProjectEditResult`, `GitResult`.
  - No tool emits an output schema (`UseStructuredContent` is unused), so a declared type does not change the schema budget.
- 2026-12-25, probe, **split and convert** (`MethodSignature`, throwaway worktree of 446ba197d, private server of the newest committed build):
  `Member(addMember)` added the new methods in one call; a scratch Roslyn program emitted `ReplaceSnippet` edits; two batches applied. 23 of 25 test calls
  were converted, 2 are for hand work (one passes a parameter the new method does not take, one is a switch arm typed `Task<object>`).
  - The converted tests pass in the worktree (81 passed, 0 failed; filter MethodSignature, ParameterEdit, ViewFileResolved, BareName).
  - Finding: a context that declares `Task<object>` does not accept `Task<X>`. Lambdas passed to `Assert.ThrowsAsync` are fine. Over all 47 methods only 40
    test contexts are affected (`ctx.csv`): `ParameterEditToolTests` 13 more, `ViewFileResolvedTests` 5 switch arms, `ServiceHintRenderingTests` 1, and 21
    expression-bodied helpers (Git 3, `QualifyAsync` 2, `RenameSymbol` 2, `Member` 5, `Search` 2, `SemanticFindReplaceTool` 4, `TagAsync` 3). A step
    that gives a method an exact type changes those helpers' own return type in the same step. The emitter now makes only the declared cases async (the pilot
    run still made 16 lambdas async, more than needed).
  - Inventory (semantic, 708 test calls): the selector argument is a constant in all but about 25.
  - The programs: `<scratch root>\plan_design_taxonomy_stage5\` `sites` (inventory, `sites.csv`), `emit` (edits from a `map.json`), `pilot` (map, driver, new methods).
- 2026-12-25, decided and reported: `GetDiagnostics` is split (`GetDiagnostics`, `SummarizeDiagnostics`) instead of merged. A merged record would copy
  the fields of the engine's `DiagnosticSummary` (rule 4). The output does not change.
- 2026-12-25, owner ("all as recommended"): the "Current design" table as presented, with one record each for `FindReferences`, `SemanticFindReplaceTool` and
  `ListSolutionItems`, and the output changes. The split of `GetDiagnostics` came later and is reported, not asked.
- 2026-12-25, decided and reported (independent review, round 1; source read at ca87fed5b):
  - **Where a check goes:** a check that a value is missing stays in the service method, whose parameter stays nullable. A check that a parameter does not fit the
    operation moves to the tool, because the new method has no such parameter. The checks that `MethodSignature`, `ConstructorParameter` and `ParameterEdit` share sit in one
    helper in `Tools.Basic`; `ParameterEdit` has no service method left, so all its checks are in its tool. A check that has to try an edit or a search stays a public service method that returns `Task`: `RequireFittingParametersAsync` (`Search`)
    and `RefuseContainerForTopLevelTypeAsync(filePath, containerName, newMemberSource)` (`Member`).
  - `AddZeroHitEvidence<T>` waits for the split of `Search`: until then its caller passes `object`, which meets no constraint.
  - `RenameSymbolView` and `MoveAllTypesPreview` derive from `AppliedChangeSummary`, as the parent design asks (Kinds table and "becomes a derived record"). The three
    methods of `MoveAllTypesToFiles` then share that base, so the tool declares `Task<AppliedChangeSummary>` and needs no exception. `RenameSymbolView` leaves `LineChanges` null,
    so a wide rename does not list every file twice.
  - `TagAsync`: the dry-run records hold the engine rows (rule 4), not copies: `TestCategoryPlanSummary` and `TestCategoryProjectDetail` (fields in Step 15).
    `ApplyCategoriesAsync` keeps `reportProject`, only for the retry that an unknown `applyProjects` offers.
  - The documentation methods and their parameters are in Step 16. The engine results `DocTrailerScanResult`, `DocTrailerIdResult` and `DocCloseResult` have the success root.
  - `GitResult`, `ProjectEditResult` and `DiagnosticReport` on `IOperationResult`, and `ApplyChangesResult` as a service result, are interim. Stage 6 settles
    `ApplyChangesResult`; Step 18 adds one TODO.md line for the other three.
- 2026-12-25, Readiness (plan-design): independent review clean at d7ecf8853 (three reviewers, three rounds; anchors verified).
- 2026-12-26, owner (question 3 of [plan_service_api_library_shape](plan_service_api_library_shape.md), which runs after this plan): the split methods are created without a
  `ToolCallReason` parameter and without `Tool` in the name, so their test calls are converted once. Methods that are not split keep `reason` and their names here.
- 2026-12-26, decided and reported (what follows from it, and from 19bdc0c61, which folded `GetDiagnostics` into `Build`):
  - `GetDiagnostics` is out: 46 methods, 16 of them split. `Build` still returns one type, `BuildResult`. The entries of 2026-12-25 about `GetDiagnostics` and `DiagnosticsSummaryResult` no longer apply.
  - The emitter is the extended copy at `<scratch root>\plan_design_service_api_library_shape\emit`. It drops `reason` whatever its value (`"drop": {"reason": "*"}`) and lists
    `autoStage: false` as hand work, which the first version silently dropped. Probe on 443d30814: 36 of 38 test calls converted, builds 0 errors, 161 tests pass.
  - A split service method that calls a method that still has `reason` passes a literal text; `plan_service_api_library_shape` removes it.

## Current design

- **Exact type, no split (28):** the 23 one-type methods, `AnalyzerRules`, the two git methods, `SemanticFindReplaceTool`, `ListSolutionItems`.
- **One merged record (1):** `FindReferences`: `ReferencesSearchResult` with nullable `Callers` and `Implementations` replaces three records.
- **Split (16), without `reason` and without `Tool`:** `MethodSignature`, `ConstructorParameter`, `ParameterEdit`, `Member`, `UsingDirective`, `SummaryComment`, `ApplyDiffTool`,
  `ApplyUnifiedDiffTool`, `MoveAllTypesToFilesTool`, `TagAsync`, `ProjectDocCore`, `ProjectDocTool`, `Search`, `ReadFile`, `GetTypeInfo`,
  `InspectSymbol`.
- **Generic (1):** `AddZeroHitEvidence<T>`.
- **Tools:** a tool whose service method has one type declares that type; a tool over several split methods declares `Task<IOperationSuccess>` (question 3), or their shared base record when they have one (`MoveAllTypesToFiles`).
- **Output changes:** `ListSolutionItems` and `AnalyzerRules` return an object that holds the lists; `ApplyDiff` and `ApplyUnifiedDiff` with `returnDiff` or with hunk
  findings put the fields of `result` one level up; a failed `ApplyDiff` validate in diff format uses the message and `StructuredDetail` of `ApplyUnifiedDiff`;
  `MoveAllTypesToFiles` with nothing to move returns an empty result, and with file scope it gains the `AppliedChangeSummary` fields, with paths instead of
  file names in `affectedFiles`; `RenameSymbol` gains `affectedFiles`, `description`, `status`, `note`, `validated` and the hints every applied change has (undo, read the one changed file, the retries of a dry run); `ProjectDoc` writes lose the inner `isError`; the `TagTestCategories` dry runs
  hold the engine rows and lose `mode` and `view`; `SemanticFindReplace` has one fixed field order.
- **Left out:** the root contract of `GitResult`, `ProjectEditResult` and `DiagnosticReport`; `ApplyChangesResult` as a service result although
  the Kinds table names `AppliedChangeSummary` (stage 6 decides); unions ([draft](plan_net11_and_union_support.md)).

## Tests

Main proof: the ratchets and the converted tests, which keep their asserts. A new test exists only where behaviour is new.

| # | Test (class.method) | Layer | Behaviour | Fixture | Asserts and pass criterion |
| --- | --- | --- | --- | --- | --- |
| 1 | `LayerReturnShapeRatchetTests`, `ToolReturnShapeRatchetTests` (existing) | server ratchet | the lines are gone | reflection | pass after each rewrite; the diff removes exactly the lines the step names |
| 2 | `ReturnShapeClassifierTests` (new case) | server ratchet | a type parameter constrained to `IOperationSuccess` is `Root`, an unconstrained one stays `Other` | `Shapes` in that class | both shapes |
| 3 | `OperationResultCodeSweepTests`, `OperationResultFactsTests` (existing) | server ratchet | no record has both roots; wrappers forward facts | reflection | pass; `RemainingOperationResultTypes` drops with each moved type |
| 4 | converted service tests of each split method | service | same behaviour through the new methods | as today | asserts unchanged, except where a step names a changed output |
| 5 | `ParameterEditToolTests` (converted) | tool | the parameter-fit refusals now come from the tool | as today | `InvalidArgument` for each foreign or missing parameter |
| 6 | `MoveAllTypesToFilesTests.File_WithOneType_ReturnsAnEmptyResult` (new) | service | nothing to move | the class's workspace | no change id, no affected file, nothing written |
| 7 | converted `ListSolutionItemsAllTests`; `RunnerServerLaunch` project listing test | service, runner | one record per kind; the runner reads `projects` | as today | only the parts of the asked kind are set |
| 8 | converted `ProjectDocCore` tests | service | a failure is thrown | as today | exception type and `ErrorCode` equal what `ToException` maps today |
| 9 | diff-tool tests with `returnDiff` | service | the diff sits beside the apply fields | as today | `Diff` set, `ChangeId` on the same record |
| 10 | `LargeResultOffloadFilterHandlerTests` (converted) | server | the change id of an offloaded diff answer is found at the root | as today | the pointer names `changeId`, not `result.changeId` |
| 11 | `ApplyDiffToolTests.ValidateDiff_WithErrors_CarriesTheDiagnostics` (new; in the class that holds the `ApplyDiff` validate tests) | service | the unified validate failure | the class's workspace | error code, and `StructuredDetail` holds the diagnostics |
| 12 | `BatteryTwentyTests`, `AnalyzerRulesToolLevelTests` (converted) | service, tool | `AnalyzerRules` and `ListSolutionItems` as objects | as today | the lists under `Rules`, `Projects`, `ProjectDetails` |
| 13 | tool-level refusal tests of `MethodSignature`, `ConstructorParameter` and `Member` (moved from the service tests) | tool | a parameter that does not fit is refused | as today | the same error code and facts |
| 14 | converted `TagTestCategories` dry-run tests | service | summary and detail records | as today | typed properties, no dictionary or reflection reads |
| 15 | converted `RenameSymbol` view and wire tests | service, server | the derived view | as today | old, new name and changed files (the new path after a file move); `LineChanges` null; the residual-mention facts are in `Facts`; a rename to the current name has the reason in `Note` (compared with the shared constant) |

No out-of-process test is added.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `docs/known-service-return-shapes.txt` | exists |
| path | `docs/known-untyped-tool-returns.txt` | exists |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs`: `public async Task<object> MethodSignature(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs`: `public async Task<object> ConstructorParameter(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs`: `public async Task<object> ParameterEdit(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`: `public async Task<object> Member(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/RefactoringExtractionDocsService.cs`: `public async Task<object> UsingDirective(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/RefactoringExtractionDocsService.cs`: `public async Task<object> SummaryComment(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`: `public async Task<object> MoveAllTypesToFilesTool(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/TestCategoryTaggingService.cs`: `public async Task<object> TagAsync(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/SemanticFindReplaceService.cs`: `public async Task<object> SemanticFindReplaceTool(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`: `public async Task<object> ApplyDiffTool(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`: `public async Task<object> ApplyUnifiedDiffTool(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`: `private sealed record DiffApplyResponse(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`: `public async Task<object> ReadFile(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Docs/DocumentationService.cs`: `public object ProjectDocCore(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Docs/DocumentationService.cs`: `public object ProjectDocTool(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Navigation/SearchService.cs`: `public async Task<object> Search(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`: `public async Task<object> FindReferences(` | 1 match |
| snippet | `RoslynSentinel.Services.Core/Navigation/WorkspaceReadNavigationService.cs`: `public object AddZeroHitEvidence(` | 1 match |
| snippet | `RoslynSentinel.Services.Core/Navigation/SymbolNavigationService.cs`: `public async Task<object> GetTypeInfo(` | 1 match |
| snippet | `RoslynSentinel.Services.Core/Navigation/SymbolNavigationService.cs`: `public async Task<object> InspectSymbol(` | 1 match |
| snippet | `RoslynSentinel.Services.Core/WorkspaceManagement/WorkspaceManagementService.cs`: `public async Task<object> ListSolutionItems(` | 1 match |
| snippet | `RoslynSentinel.Tests.Server/ReturnShapeClassifier.cs`: `if (type.IsGenericParameter)` | 1 match |
| type | `RoslynSentinel.Common.ResultContract.IOperationSuccess` | exists |
| type | `RoslynSentinel.Common.EditApplication.ApplyChangesResult` | exists |
| type | `RoslynSentinel.Tests.Server.LayerReturnShapeRatchetTests` | exists |
| type | `RoslynSentinel.Tests.Server.ToolReturnShapeRatchetTests` | exists |
| type | `RoslynSentinel.Tests.Server.OperationResultFactsTests` | exists |
| tool | `ReplaceSnippet.batchEdits` | parameter exists |
| tool | `Member.insertBeforeMemberName` | parameter exists |
| tool | `RunTest.environment` | parameter exists |
| slice | Step 1: 17 files, 1 operation, 5 projects | within tier S3 |
| probe | split and convert | probe record: Decision 2026-12-25 |

## Execution rules

Run mode: Batched - 18 steps over six production projects, most for the senior lane.

- **Overlap:** session 17099ddd (overnight queue items 6 to 8) writes `WorkspaceFileEditService`, `SearchService`, `MemberMoveEngine` and
  `WholeFileWriteService`. Start after that queue is done, and run `scripts/Verify-PlanAnchors.ps1` first.
- All C# through the MCP tools. `Build` 0 errors before every commit. One `Build` or `RunTest` at a time. One commit per step (Step 17: one per service).
- Tests: `RunTest(scope: project, scopeName: <project>, filter: <the test classes that call the step's methods>)`, run by the dispatcher. Never unfiltered.
- "**Rewrite the baselines**": the dispatcher runs `LayerReturnShapeRatchetTests` with `environment` `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1` and
  `ToolReturnShapeRatchetTests.Scan_MatchesBaseline` with `ROSLYNSENTINEL_UPDATE_TOOL_RETURN_BASELINE=1` (project `RoslynSentinel.Tests.Server`), checks that the
  diff removes exactly the step's lines, and commits the files with the step.
- "**Convert the calls**" (split steps), in this order: add the new methods beside the old one (`Member(addMember)`); `Build` the test projects; write a
  `map.json` (old method, selector parameter, constant -> new method, `"drop": {"reason": "*"}` and `autoStage=true`; `false` is hand work); `Build(level: "fullBuild")`, because the
  emitter reads `bin/`; run the emitter (`<scratch root>\plan_design_service_api_library_shape\emit`); apply its edits with `ReplaceSnippet(batchEdits)`, 20 per call, through the playbook library
  (driver: `pilot\pilot.ps1`); convert the calls it lists as manual by hand; switch the tool method; delete the old method. If the scratch folder is gone, write
  the emitter again from the probe record: bind each call, pick the new method by the constant, drop `reason`, null, false (not `autoStage: false`) and mapped arguments, name an argument
  whose position changed.
- An expression-bodied test helper typed `Task<object>` over a changed method changes its own return type in the same step (40 contexts, see the probe record).
- A tool method that declares `Task<IOperationSuccess>` carries `// TODO: declare a union of its result types once the solution targets C# 15`.
- A refusal text does not change when its check moves to the tool. A test of a moved check moves to the tool's test class (test rows 5 and 13).
- The three tests that pass `autoStage: false` pass `dryRun: true` instead and keep their asserts; one that only tests the not-staged branch is deleted.
- New records implement `IOperationSuccess`: `[JsonPropertyName]` on each property, null parts omitted (`WhenWritingNull`), no `IOtherDataResult` unless the step says so.
- Every step from 3 on declares the type on the tool method too, and on forwarders between the two (`ListAllTool`, `GetOperationDetailTool` in `WorkspaceTools`).
- Steps run one after another; no pairs, because most edit the same services and test files.

| Step | Test calls to convert (files) | Lane | Effort |
| --- | --- | --- | --- |
| 1 | 0 | implementer-sweep | S |
| 2 | dead reads listed by CS0618 | implementer-senior | M |
| 3 to 6 | helpers only | implementer-senior | M each |
| 7 | 19 (5) | implementer-senior | M |
| 8 | 17 (6) | implementer-senior | S |
| 9 | 42 (9), casts only | implementer-senior | S |
| 10 | 66 (6) | implementer-senior | M |
| 11 | 168 (32) | implementer-senior | L |
| 12 | 24 (9) | implementer-senior | M |
| 13 | 56 (20) | implementer-senior | M |
| 14 | 8 (2) | implementer-senior | M |
| 15 | 9 (4) | implementer-senior | M |
| 16 | 40 (6) | implementer-senior | M |
| 17 | 232 (31) | implementer-senior | L |
| 18 | 0 | dispatcher | S |

## Steps

### Step 1 - The success root on records that have none
- Files: the records listed under "Without any root today" in the Decision log, except `CallersSearchResult` and `ImplementationsSearchResult` (Step 9 removes them).
- Depends on: none
- Effect: text-neutral
- Change: add `IOperationSuccess` to each record. Where `OperationResultFactsTests` names a record, add a `[JsonIgnore]` `Facts` member that forwards the facts of the wrapped member.
- Done when: `Build` 0 errors; test row 3 passes.
- Defaults: a record that needs more than this is a RESCOPE.
- Effort: S

### Step 2 - Three records move to the success root
- Files: `ApplyChangesResult`, `QualifyCrefsSummary`, `TestCategoryAppliedSummary`, their dead readers, `ToolsBasicResultStatusTests`, `OperationResultCodeSweepTests`, `QualifyCrefsToolTests`, `TestCategoryApplyTests`, `ResultStatusTests`, `FactCarrierTests`, `WriteRefusalHintWireTests`.
- Depends on: Step 1
- Effect: text-neutral
- Change: replace `IOperationResult` with `IOperationSuccess`; remove the error members nobody sets and the reads that can never be true; delete the tests that build a failed instance.
  Asserts through `IOperationResult` (`PartialSuccess`, `AlreadyInState`) go; asserts on the string `Status` of the record stay. Tests that build `SentinelCallToolResult<ApplyChangesResult>` by hand use `.Ok(payload)`, because the envelope treats any other payload as an error.
- Done when: `Build` 0 errors; test row 3 passes with the lower count; the test classes named under Files pass.
- Defaults: a producer that does set an error is a RESCOPE, not a conversion.
- Effort: M

### Step 3 - Exact types: refactoring and project services
- Methods: `DeleteUnusedSymbol`, `ExtractLocalVariable`, `SyncTypeAndFilename`, `TypedMember`, `NamedArgumentsTool`, `CreateProject`, `SplitProjectByFolder`, `QualifyAsync`, `RenameSymbol`, and their tool methods.
- Depends on: Step 2
- Effect: text-neutral
- Change: declare the type each method returns today, in the service and in the tool.
- Done when: `Build` 0 errors; baselines rewritten.
- Defaults: a private helper typed `object` on the way gets the same type.
- Effort: M

### Step 4 - Exact types: file, build and relationship services
- Methods: `DeleteFileTool`, `WriteFileTool`, `CreateFile`, `RetryFailedChanges`, `UndoChange`, `Build`, `RunTest`, `PreviewRenameImpact`, `QuerySymbolRelationships`, and their tool methods.
- Depends on, Effect, Done when, Defaults, Effort: as Step 3.
- Change: as Step 3. `SearchService.DispatchSearchCore` returns `QuerySymbolRelationships` as `Task<object>` today: it becomes `async` and awaits it.

### Step 5 - Exact types: Services.Core
- Methods: `LocateSymbol`, `LoadSolution`, `GetOperationDetail`, `ListAll`, `SearchSolutionText`, `AnalyzerRules`, and their tool methods.
- Depends on: Step 1
- Effect: behaviour-changing for `AnalyzerRules`: `{ "rules": [...] }` instead of a bare list.
- Change: as Step 3. New `AnalyzerRulesResult(IReadOnlyList<AnalyzerRuleStatus> Rules)`. The new record goes in `Services.Core`. `DispatchSearchCore` awaits the calls of this step too. Tests: row 12.
- Done when, Defaults, Effort: as Step 3.

### Step 6 - Exact types: git
- Methods: `GitTool`, `GitRemoteTool` and their tool methods declare `GitResult`. Three test helpers follow.
- Depends on: none. Effect: text-neutral. Done when, Defaults: as Step 3. Effort: S

### Step 7 - `ListSolutionItems` returns one record
- Files: `WorkspaceManagementService`, `SolutionItemsAllResult`, the tool method, `RunnerServerLaunch`, the tests of rows 7 and 12, `PlanStepRunnerSurfaceTests` (it builds a bare array).
- Depends on: Step 1
- Effect: behaviour-changing: every kind returns `projects`, `solutionItems`, `projectDetails`, only the asked parts set.
- Change: rename the record to `SolutionItemsResult` with optional parts. `files` and `dependencies` fill `projectDetails`, with one row when `projectName` is given; its `ProjectName` is the name the workspace uses, not the text the caller passed. The record stays in its project. `RunnerServerLaunch.ReadProjectListing` reads `projects`.
- Done when: `Build` 0 errors; test rows 7 and 12 pass; baselines rewritten.
- Defaults: a missing part is null, never an empty list. Effort: M

### Step 8 - `SemanticFindReplaceTool` returns one record
- Depends on: Step 1. Effect: same fields and names, one fixed field order.
- Change: new `SemanticFindReplaceResult` in `Services.Basic/Refactoring`, names pinned to today's wire names: `Mode`, `ChangeId?`, `Rewritten?`, `Skipped?`, `SkippedSitesNotListed?`, `FilesChanged?`, `Sites`; each arm sets the fields it writes today.
- Done when: `Build` 0 errors; its tests pass; baselines rewritten. Defaults: null parts are omitted. Effort: S

### Step 9 - `FindReferences` returns one record
- Depends on: Step 1. Effect: text-neutral.
- Change: `ReferencesSearchResult` with nullable lists replaces the callers and implementations records. The method keeps its name and its `reason`.
- Done when: `Build` 0 errors; test row 4 and `SearchRelationshipResultsWireTests` pass; baselines rewritten.
- Defaults: field order on the wire stays. Effort: S

### Step 10 - Split the signature methods
- Methods: `MethodSignature`, `ConstructorParameter`, `ParameterEdit`. Depends on: Step 2. Effect: text-neutral.
- Change: convert the calls. `<scratch root>\plan_design_taxonomy_stage5\pilot\new_methods.txt` holds the compiled methods for `MethodSignature`; leave out their `ToolCallReason` parameters. The pilot dropped the "paramName is required" and "paramType is required" checks: put them back in the new methods. Checks by the rule in the Decision log.
- Done when: `Build` 0 errors; test rows 4, 5 and 13 pass; baselines rewritten.
- Defaults: a check for a parameter the tool never passes is deleted. Effort: M

### Step 11 - Split `Member`
- Depends on: Step 10. Effect: text-neutral.
- Change: convert the calls. `MemberTool` first turns empty anchors and blank `memberNames` into null, then refuses what does not fit the operation: anchors, `memberNames`, `memberName` or a selector with
  `memberNames`. The check for both anchors stays in `AddMember`. The tool calls `RefuseContainerForTopLevelTypeAsync` when `addTopLevelType` gets a container. `WithFileFinding` stays on every method. An enum container stays a case of `AddMember`.
- Size: `RefactoringStructuralService` (1598 lines) shrinks: private helpers become the methods, the dispatcher and the `autoStage` branches go.
- Done when, Defaults: as Step 10. Effort: L

### Step 12 - Split `UsingDirective` and `SummaryComment`
- Depends on: Step 10. Effect: text-neutral. Change: convert the calls; close the parked TODO.md entry named in the Decision log.
- Done when, Defaults: as Step 10. Effort: M

### Step 13 - One diff path for both diff tools
- Files: `WholeFileWriteService`, its two tool methods, `LargeResultOffloadFilter`, the tests.
- Depends on: Step 2. Effect: behaviour-changing: with `returnDiff`, or when there are hunk findings, the fields under `result` move up one level; the validate failure of `ApplyDiff` in diff format.
- Change: `ApplyFiles`, `ValidateFiles`, `ApplyUnifiedDiff`, `ValidateUnifiedDiff`. New `AppliedDiffResult : ApplyChangesResult` with `Diff` and `DiffHunkFindings` replaces the private `DiffApplyResponse`.
  Each tool keeps its own argument checks and their text; the service methods get complete arguments, the operation label and the undo blob name (`apply_diff`, `apply_unified_diff`). In `LargeResultOffloadFilter` the nested `result` fallback and `result.changeId` in `PointerWireNames` go.
  A validate method throws on errors, so it returns a new success record `DiffValidationResult(Diagnostics, OtherData)`, which implements `IOtherDataResult` as `DiagnosticReport` does.
- Done when: `Build` 0 errors; test rows 9, 10 and 11 pass; the file has fewer lines than before; baselines rewritten.
- Defaults: a message keeps the label of the tool that was called; the unified form of the validate failure is used for both diff-format tools; `ValidateFiles` keeps its own. Effort: M

### Step 14 - Two change views derive from `AppliedChangeSummary`; split `MoveAllTypesToFilesTool`
- Files: `RenameSymbolView`, `MoveAllTypesPreview`, `CoreRefactoringService`, `RefactoringSignatureService`, the two tool methods, their tests.
- Depends on: Steps 2 and 3. Effect: behaviour-changing, see "Output changes".
- Change: both views derive the way `NamespaceChangeView` does (copy constructor over `AppliedChangeSummary.From(apply, ...)`, own properties as `init`, no positional parameters) and drop the members the base has.
  The base `Facts` is not virtual: the facts a view adds today (residual mentions) go into `ExtraFacts`, and the `UndoChangeHint` that `MoveAllTypesToFilesCore` adds goes, because the base has it.
  `RenameSymbolView` keeps its own fields. Its `AffectedFiles` are the paths after the file moves (the keys of `changes` without `deletePaths`), and `LineChanges` is null, with a comment that says why.
  New `[JsonIgnore] string? NoChangeReason` on `AppliedChangeSummary`: when set, `Note` uses it for a result without changes in place of "the operation matched no target". The rename to the current name and "nothing to move" set it.
  `MoveAllTypesPreview` adds only `ContentPreviews`. `MoveAllTypesInFile` returns `MoveAllTypesPreview`, `MoveAllTypesInProject` and `MoveAllTypesInSolution` return `AppliedChangeSummary`.
  Nothing to move: the same type with no change id, no affected file and the description "No secondary types found to move.". The tool declares `Task<AppliedChangeSummary>`.
- Done when: `Build` 0 errors; test rows 4, 6 and 15 pass; baselines rewritten.
- Defaults: a base field that has no value stays null. Effort: M

### Step 15 - Split `TagAsync`
- Files: `TestCategoryTaggingService`, three new records beside it, the tool method, their tests.
- Depends on: Step 2. Effect: behaviour-changing: the dry runs hold the engine rows.
- Change: `PlanSummaryAsync` returns `TestCategoryPlanSummary`: `Parameters`, `ApplyProjects?`, `TotalTestsScanned`, `AutoExcludedTypes`, `CollisionGroups`, `Warnings` (engine types) and `Projects`, one new row
  `TestCategoryProjectCounts` per project with the ten values of today. `Next` stays as text. `PlanDetailAsync` returns `TestCategoryProjectDetail`: `Project` (the engine's `TestProjectPlan`) and `Warnings`.
  `mode` and `view` go: the type tells them apart. `ApplyCategoriesAsync` returns `TestCategoryAppliedSummary`. One private method holds the shared checks, the plan and `ResolveApplyProjects`.
- Done when: `Build` 0 errors; test rows 4 and 14 pass; baselines rewritten.
- Defaults: shares stay rounded (`with` copies of the engine rows); enums stay strings on the wire. Effort: M
### Step 16 - Split the documentation service
- Depends on: Step 1. Effect: behaviour-changing: no inner `isError`.
- Methods: `ScanTrailers()`, `ValidateTrailerId(string? id)`, `CloseDocument(string? id, string? statusText)`, `ListDocuments()`, `ReadDocument(DocType, string? name)`,
  `WriteDocument(DocType, string? name, string? content, bool append)`, each with a `CancellationToken` as today and without `ToolCallReason`. All checks stay in the service, in today's order; the tool only dispatches.
- Change: six methods over one private prelude (rate limit, docs root, testing mode, and the catch-all that renames an unexpected exception); each failure throws the exception that `ToException` maps today; `Fold`, `ToException` and the error members go; the read, write and list records move to `IOperationSuccess`; `Found` stays on the wire. The forwarder `DocumentationTools.ProjectDocCore` goes; its test calls use the service. The `Fold` tests (`DocumentationResultMappingTests`, `DocumentationWireShapeTests`) become asserts on the thrown exception; one that only tests `Fold` itself is deleted.
- Done when: `Build` 0 errors; test rows 3 and 8 pass; baselines rewritten. Defaults: code, message and facts of every failure stay. Effort: M

### Step 17 - Split `Search`, `ReadFile`, `GetTypeInfo`, `InspectSymbol`
- Depends on: Steps 5 and 9. Effect: text-neutral.
- Change: convert the calls, one service per commit. `AddZeroHitEvidence<T>` and the classifier rule as in the Decision log, in the `Search` commit; the zero-hit test that passes a dictionary passes a search record. A test of a misplaced or missing parameter calls `RequireFittingParametersAsync`.
- Size: `WorkspaceFileEditService` (2461 lines) gets two methods in place of one; no new logic.
- Done when: `Build` 0 errors; test rows 2 and 4 pass; baselines rewritten. Defaults: as Step 10. Effort: L

### Step 18 - Close
- Depends on: all. Change: no line of the Core, Basic, Git or BuildTest projects is left in either return-shape baseline; restart the server and call each tool with a changed output once; add the TODO.md line for `GitResult`, `ProjectEditResult` and `DiagnosticReport`; update the Progress table of the design doc and the reference docs that name a removed method.
- Done when: test row 1 passes and the live calls show the shapes under "Output changes". Defaults: a tool of another project keeps its line. Effort: S

## Out of scope

`Services.Advanced` and its tools; `DocumentEditResult`; unions and .NET 11; new or narrower tools.

## Risks and open decisions

None open.
