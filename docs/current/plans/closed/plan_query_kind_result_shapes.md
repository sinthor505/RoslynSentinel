# Plan: engine methods of the Core, Basic, Git and BuildTest projects stop returning bare collections, primitives and tuples

**Status:** IMPLEMENTED 2026-12-25. Commits: 9b506468b (1), 11025ad10 (2), f71f24397 (3), 407e847ce (4), 21603daac (5), 57b4a3e83 (6, its fallback: the constructor parameters stay, TODO.md tool gap), 00d680c4c (7), 8a4507e4d (8), a31a6ff88 (9), 92e2bf21e (10), e113272a1 (11), 432657134 (12), 0f3b5de34 (13), 1976a8fb9 (14), c083eeac5 (baseline key after Step 8), 15 with this close. The 49 collection, primitive and tuple lines of the Core, Basic, Git and BuildTest projects are gone from the two return-shape baselines.

**Part of:** [design_result_taxonomy](../../design/design_result_taxonomy.md), stage 4 (Query kind).

## Problem

Rule 2 of the result taxonomy says a public operation of an engine or service returns a named record that
implements `IOperationSuccess`, or nothing. The two return-shape baselines (`docs/known-engine-return-shapes.txt`,
`docs/known-service-return-shapes.txt`) still hold 46 engine methods of these projects that return a bare
collection, a primitive or a tuple (`Engines.Core` 21, `Engines.BuildTest` 12, `Engines.Basic` 11, `Git` 2) and 3
service methods of the same kinds (`CoreRefactoringService.IsRefusalThatMustNotBeMasked`,
`WorkspaceManagementService.ListProjectFrameworkTargets`, `WorkspaceManagementService.ListWorkspaceSolutions`).

## Original intent

Confirmed by the owner 2026-12-25.

- Goal: no collection, primitive or tuple line of the Core, Basic, Git or BuildTest projects is left in the two
  return-shape baselines.
- Hard requirement: each method gets the fix that suits it (a named result, `internal`, a merge into its caller,
  deletion), as in stage 3. No wrapper record is added just to satisfy the ratchet.
- Non-goals: the Advanced and Analysis projects; `object` returns (stage 5); `DocumentEditResult` (stage 6).
- It worked when: both ratchets pass with none of those 49 lines left.
- Why: these lines, with the `object` lines that stage 5 clears, gate stage 6.
- Parent target: design rule 2 and the Query kind (an engine returns a named `*Result` with typed items; the service
  returns it unchanged or a `*View`).

## Decision

- 2026-12-25, owner: the scope and intent above are right.
- 2026-12-25, decided and reported (grounding, explore-tier2 sonnet at 4e8d2eaf2): the split of the 49 lines in
  "Current design". No line is a wrapper added for the ratchet; the wire changes are the ones the design doc lists for
  this stage (a bare list becomes an object that holds the list).
- 2026-12-25, decided and reported: a yes/no probe about a declaration returns the Roslyn node it found (exempt under
  rule 2), and is deleted where the caller already holds that node.

- 2026-12-25, owner (question 1): a helper or state holder that another project calls lives in a class named for its job,
  not on an `*Engine` class, because an engine holds operations; a wrapper record around one value and an exemption list
  were both rejected. `ScopedOperationLedgerEngine` becomes `ScopedOperationLedger`, the two static helpers move to small
  static classes in their own projects, and the root lookup leaves `GitEngine` for `GitRootLocator`, which throws when there
  is no repository. The design doc gains the rule, with: moving a real operation out to avoid the ratchet is a violation.
- 2026-12-25, investigation (question 4): `GitFailedException` lives in `Common`, `GitHint` and `GitErrorCodes` in `Git`, so
  `GitRootLocator` throws the finished exception itself. `GitRootFailure` and `GitResultErrors.RootNotFound` go. After the move
  nothing in `GitEngine` reads its `ISolutionProvider`, so its constructors lose that parameter.
- 2026-12-25, tool probes (dry runs on the live server, build 4e8d2eaf2 line):
  - `RenameSymbol` `ScopedOperationLedgerEngine` -> `ScopedOperationLedger`: ok, 7 files, the file is renamed; two comments keep
    the old name (`WorkspaceFileEditService`, `FakeWorkspaceManager`).
  - `MoveMember` `DeclaredNamespacesAsync` to a new static class `DeclaredNamespaces`: ok, 4 files, callers in two projects rewritten.
  - `MoveMember` of the unchecked-path helpers to a new static class `UncheckedPathFindings`: ok, 9 files, but only with four
    names: `FindUncheckedPaths`, `BuildUncheckedFindings`, `FindUncheckedTargets`, `UncheckedFindingSource`. Without the constant it is
    refused with CS0103.
  - `MoveMember` of `TryGetGitRoot`: refused (`_workspaceManager` is set by the constructor). `GitRootLocator` is written by hand.
  - `ChangeSignature` on the `GitEngine` constructors: refused while the body still uses the parameter; not provable before
    the move.
- 2026-12-25, decided and reported (review round 1):
  - The 49 lines are what is left of stage 4 for the first-scope projects; the 73 and 153 in the design doc were counted before stage 3
    and include Advanced and Analysis, which wait until an area is touched (owner, 2026-12-24).
  - Steps 2, 11 and 13 edit consumers in the Advanced and Analysis projects (a registration and two calls). No method of theirs changes shape.
  - `DeclaredNamespacesAsync` becomes `DeclaredNamespaces.InDocumentAsync`, so the class name is not repeated.
  - Two rare differences in `Member(remove)` are accepted (Step 8): the old probes ignored the snippet.
- 2026-12-25, owner: the plan is approved, including the two `Member(remove)` differences of Step 8.
- 2026-12-25, Readiness (plan-design): independent review in two rounds, the second a delta review of Steps 1-15 without the seams
  reviewer; its four findings (all in the later steps: tests 8 and 8a, a test filter, a live call) were applied and not reviewed
  again. Anchors verified at b1fc36ddc: 43 MATCH, 2 SKIP. No question is open.
- 2026-12-25, as built, Step 6 (its fallback): `ChangeSignature` refused all three `GitEngine` constructors (the internal one: 37 broken
  uses in 13 files, target-typed `new(...)` not migrated; the public ones: TargetIneligible). The unused field is gone, the parameters stay
  with a `// TODO:`, and the tool gap is a TODO.md entry.
- 2026-12-25, as built, Step 8: `docs/known-symbol-picks.txt` had to follow the rename to `FindRemainingDeclarationsAsync`
  (`FirstMatchRatchetTests`, found by the batch check, not by the step's filters).
- 2026-12-25, Step 15: no line of these projects is left in either baseline; live on build 1976a8fb9, `ListWorkspaceSolutions` returns
  `solutions`, `ListProjectFrameworkTargets` `projects` and `GetPublicApiSurface` `entries`. Direction: matches the original intent.

## Current design
| Fix | Lines | Methods |
| --- | --- | --- |
| `internal` or `private`: only the own project calls it | 24 | all 12 `Engines.BuildTest`; `CreateDiff`, `DescribeCandidateLocations`, `DescribeNameOnlyCandidates`, `EligibleForImplementations`, `GetEnclosingTypeNameAsync`, `GetNamesInScopeAsync`, `FindUncheckedPaths` (private); `TryFindDocPaths`, `AddInstanceMoveStructuralEditsAsync`, `PreviewInstanceMoveCallSitesAsync`, `FormatAttribute`; `IsRefusalThatMustNotBeMasked` |
| An existing result, which gains the root | 5 | `LocateSymbolAsync` (`SymbolSearchResult`), `GetContainerMembersAsync` (`MemberViewResult`, moves to `Engines.Core`), `GetUsingDirectivesAsync`, `GetConstructorParametersAsync`, `GetMethodParametersAsync` (their `*ViewResult`) |
| A new named result | 7 | `GetPublicApiSurfaceAsync`, `FindReadonlyFieldCandidatesAsync`, `FindCallersOfDeclarationAsync` and `FindImplementationsOfDeclarationAsync` (one shared result), `FindIdenticalContentRenames`, `ListProjectFrameworkTargets`, `ListWorkspaceSolutions` |
| Returns the Roslyn node | 3 | `IsEnumContainerAsync`, `TryGetEnumMemberContainerNameAsync`, `IsDeclarationStillPresentAsync` |
| Deleted: `MemberRemoveAsync` already holds the node from `RequireRemovalTargetAsync` | 2 | `IsTypeRemovalTargetAsync`, `IsLocalFunctionRemovalTargetAsync` |
| Lives in a class named for its job | 8 | the five `ScopedOperationLedgerEngine` methods (the class is renamed); moved out: `BuildUncheckedFindings`, `DeclaredNamespacesAsync`, `TryGetGitRoot` |

- New test friends: `Engines.Core` for `Tests.Engines.Advanced`; `Engines.Basic` for `Tests.Battery.Basic` and
  `Tests.Services.Basic`.
- The scan that reads `FindReadonlyFieldCandidatesAsync` unwraps the list, so all its detectors keep one shape until the
  Advanced project is converted (`// TODO:`).
- Implementations alone must stay cheap: `MemberRemoveSetAsync` asks for them without the caller search.
- `MemberEditEngine` 1464 lines, `SymbolNavigationEngine` 3004, `GitEngine` 4167, `MemberMoveEngine` 3133: nothing is added
  to the last three beyond changed return types, and `FindDeclarationUsagesAsync`, which replaces two methods of `SymbolNavigationEngine`.

## Tests

Main proof: the two ratchets. Existing tests move to the new shapes with the step that changes them; a new test exists only
where behaviour is new.

| # | Test (class.method) | Layer | Behaviour | Fixture | Asserts and pass criterion |
| --- | --- | --- | --- | --- | --- |
| 1 | `LayerReturnShapeRatchetTests` (existing, both layers) | server ratchet | the lines are gone | reflection | passes after each step's rewrite; the step removes exactly the lines it names |
| 2 | `GitRootLocatorTests.Locate_RepoPathOutsideARepository_ThrowsRootNotFound` (new, `Tests.Git`) | engine | a bad `repoPath` throws | temp folder, `FakeWorkspaceManager` | `GitFailedException`, `ErrorCode` `GitErrorCodes.RootNotFound`, `Facts` empty |
| 3 | `GitRootLocatorTests.Locate_SolutionOutsideARepository_ThrowsAndDoesNotFallBack` (new) | engine | a loaded solution is authoritative | as 2, solution root in the temp folder, fallback list holding a real repository | as 2 |
| 4 | `GitRootLocatorTests.Locate_NoRepositoryAnywhere_CarriesTheRepositoryNotFoundFact` (new) | engine | the fact travels on the exception | as 2, no solution, fallback list holding only the temp folder | `ErrorCode` as 2; `Facts` equals one `GitHint(GitHintKey.RepositoryNotFound)` |
| 5 | `GitRootLocatorTests.Locate_NoSolution_UsesTheFirstFallbackInARepository` (new) | engine | fallback order | as 2, two fallback folders, the second with a `.git` folder | returns the second folder |
| 6 | converted `BasicRefactoringTests` and `MemberRefactoringTests` (enum probes, remaining declaration) | engine | the node comes back, or null | as today | the node's `Identifier.Text`; null where today asserts false or null |
| 7 | existing `MemberRemoveTests` (its `RemoveMember_OnSelfReferencingClass_RemovesWithoutSkipPrecheck` pins the type route), `MemberTargetToolTests`, `MemberLocalFunctionRemoveTests`, `MemberAddReplaceViewTests`, `SafeDeletePartialTests`, `PreferredTargetFilterTests` | service, engine | removing a type, a local function and an enum member still takes the right route | as today | pass unchanged |
| 8 | `MemberTargetToolTests.Remove_UsedEnumMemberBesideASameNamedClass_IsRefusedByTheCallerCheck` (new) | service | the first accepted difference of Step 8: the caller check runs for an enum member picked by snippet | the class's workspace; an enum with two members and a class named like one of them, the member used in code; the snippet is that member's own line | `TargetIneligibleException`, nothing written (the old route skipped the check) |
| 8a | `MemberTargetToolTests.Remove_SnippetPicksAShadowedLocalFunction_RemovesTheLocalFunction` (new) | service | guard: the picked node is the one removed; it does not tell the old route from the new one | the class's workspace; an unused local function and a member of the same name | the local function is gone, the member is still there |
| 9 | existing `MemberRemoveSetTests` | service | set removal still sees implementations | as today | pass unchanged |
| 10 | converted `ListProjectFrameworkTargetsTests`, `BatteryTwentyTests.ListWorkspaceSolutions_PathWrappedInQuotes_StillResolvesDirectory` | service | the list sits in a named result | as today | `Projects` holds the same rows; `Solutions` is not null |
| 11 | converted `DiscoveryEngineTests.GetPublicApiSurface_*`, `SymbolNavigationEngineTests.FindReadonlyFieldCandidates_*` | engine | the lists sit in named results | as today | `Entries` and `Candidates` hold the same rows |
| 12 | `SymbolNavigationEngineTests.FindDeclarationUsages_WithoutCallers_LeavesCallersNull` (new) | engine | "not searched" differs from "none" | the class's fixture | `Callers` null with `includeCallers: false`, one row with the default |

No out-of-process test is added (tests 2 to 5 need only a folder named `.git`).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `docs/known-engine-return-shapes.txt` | exists |
| path | `docs/known-service-return-shapes.txt` | exists |
| type | `RoslynSentinel.Common.ResultContract.IOperationSuccess` | exists |
| type | `RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider` | exists |
| type | `RoslynSentinel.Common.ErrorVocabulary.GitFailedException` | exists |
| type | `RoslynSentinel.Git.GitHint` | exists |
| type | `RoslynSentinel.Git.GitErrorCodes` | exists |
| type | `RoslynSentinel.Git.GitRootFailure` | exists |
| type | `RoslynSentinel.Engines.Core.OperationLedger.ScopedOperationLedgerEngine` | exists |
| type | `RoslynSentinel.Engines.Core.Navigation.SymbolSearchResult` | exists |
| type | `RoslynSentinel.Engines.Basic.MemberViewResult` | exists |
| type | `RoslynSentinel.Engines.Basic.UsingDirectiveViewResult` | exists |
| type | `RoslynSentinel.Engines.Basic.ConstructorParameterViewResult` | exists |
| type | `RoslynSentinel.Engines.Basic.MethodSignatureViewResult` | exists |
| type | `RoslynSentinel.Tests.Server.LayerReturnShapeRatchetTests` | exists |
| type | `RoslynSentinel.Tests.Server.OperationResultFactsTests` | exists |
| path | `RoslynSentinel.Git/GitRootLocator.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Git/GitIdenticalContentRenamesResult.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Git/GitRootLocatorTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core/EditApplication/UncheckedPathFindings.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Basic/NamespaceEdit/DeclaredNamespaces.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core/Navigation/MemberViewResult.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core/Navigation/DeclarationUsagesResult.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core/Navigation/ReadonlyFieldCandidatesResult.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Engines.Core/Support/PublicApiSurfaceResult.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Services.Core/WorkspaceManagement/WorkspaceSolutionsResult.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Services.Core/WorkspaceManagement/ProjectFrameworkTargetsResult.cs` | absent (new); not git-ignored |
| snippet | `RoslynSentinel.Engines.Basic/MemberEdit/MemberEditEngine.cs`: `public async Task<SyntaxNode?> RequireRemovalTargetAsync(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`: `IsTypeRemovalTargetAsync(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`: `IsLocalFunctionRemovalTargetAsync(` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/GitOps/GitService.cs`: `throw GitResultErrors.RootNotFound(rootError, rootFailure);` | 1 match |
| snippet | `RoslynSentinel.Services.Basic/GitOps/GitRemoteService.cs`: `throw GitResultErrors.RootNotFound(rootError, rootFailure);` | 1 match |
| snippet | `RoslynSentinel.Tools.Core/WorkspaceManagementTools.cs`: `public List<SolutionFileInfo> ListWorkspaceSolutionsTool(` | 1 match |
| snippet | `RoslynSentinel.Tools.Core/WorkspaceManagementTools.cs`: `public Task<List<ProjectFrameworkSummary>> ListProjectFrameworkTargetsTool(` | 1 match |
| tool | `MoveMember.createStaticTarget` | parameter exists |
| tool | `RenameSymbol.newName` | parameter exists |
| tool | `ChangeSignature.oldSignature` | parameter exists |
| tool | `RunTest.environment` | parameter exists |
| slice | Step 1: 10 files, 1 operation, 4 projects | within tier S3 |
| slice | Step 2: 8 files, 1 operation | within tier S3 |
| slice | Step 3: 10 files, 1 operation | within tier S3 |
| slice | Step 4: 4 files, 2 operations | within tier S3 |
| slice | Step 6: 22 files, 1 operation, 5 projects | within tier S3 |
| probe | `RenameSymbol` on the ledger class | probe record: Decision 2026-12-25 |
| probe | `MoveMember` of the static helpers | probe record: Decision 2026-12-25 |

## Execution rules

Run mode: Batched - 15 steps over nine production projects, nine of them for the senior lane.

- All C# through the MCP tools; several edits to one file go in one `batchEdits` call. `.csproj` files with Edit.
- `Build` 0 errors before every commit. One `Build` or `RunTest` at a time. One commit per step.
- Tests: `RunTest(scope: project, scopeName: <project>, filter: ...)` with the step's filter, run by the dispatcher. Never unfiltered.
- "Test N" is row N of the Tests table; the brief quotes the row.
- "**Rewrite the baselines**": the dispatcher runs `LayerReturnShapeRatchetTests` (project `RoslynSentinel.Tests.Server`) once with
  `environment` `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`, checks that the diff of the two files removes exactly the lines the
  step names (the count headers change with them), and commits them with the step. Nobody edits the files by hand.
- Every type that gains `IOperationSuccess` falls under `OperationResultFactsTests`: run it in each such step. If it names a type,
  that type declares `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts` and forwards the facts of the member it wraps.
- No contract skeleton: each new type is complete in the step that adds it, and no step refers to another step's new type.
- Live window: Steps 13 and 14 change tool output. After Step 14 the server is restarted once and Step 15 checks it live.
- A new result record is `public sealed record`, one file, with a doc comment that says what the list holds.
- Steps 1 to 14 depend on each other only where "Depends on" says so, but several edit `SymbolNavigationEngine`,
  `MemberEditEngine` or `RefactoringStructuralService`: run them one after another, no pairs. A blocked step can be skipped
  and resumed.
- NEW-DTO justifications (role Result unless stated; wire impact in the step):
  - `GitIdenticalContentRenamesResult`, `IdenticalContentRename` (Item): evaluated `MovePair` (internal to `Services.Basic`, carries a
    `ChangeId`), `GitStatusResult` (the whole status).
  - `DeclarationUsagesResult`: evaluated `UsageSearchHits<T>` (one list, needs a resolved usage target), `ImpactReport` (position-based).
  - `ReadonlyFieldCandidatesResult`, `PublicApiSurfaceResult`: evaluated `TypeLookupItems<T>` (carries a type-name selection that
    neither has).
  - `WorkspaceSolutionsResult`, `ProjectFrameworkTargetsResult`: evaluated `WorkspaceHealthReport` (a health answer), `FileOutlineResult`
    (one file).
- ASCII only in comments, docs and messages.
- Overlap: `plan_toolset_legacy_flag_removal` (running) edits the tool surface and `StartupSettings`, not these files.
  `plan_concurrent_runtest_solution_scope` and the draft `plan_runtest_affected_selection` name `TestRunEngine`; Step 1 changes only
  accessibility there. `plan_pwm_test_double_real_hub` edits `PersistentWorkspaceManager`, `WriteChokepoint` and `FakeWorkspaceManager`
  too: never in parallel, this plan preferably second. `plan_common_phase6e_rest_of_common` (draft) may move `GitFailedException`:
  Step 5 needs it in `Common` or `Git`. Whichever plan runs second re-runs its anchors. Nothing is judged against a number, so no baseline is pinned.

| Step | Files | Projects | Baseline lines removed | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 10 | 4 | 23 | S3 | implementer-sweep |
| 2 | 8 | 6 | 5 | S3 | implementer-sweep |
| 3 | 10 | 5 | 2 | S3 | implementer-sweep |
| 4 | 4 | 2 | 1 | S3 | implementer-sweep |
| 5 | 13 | 4 | 1 | over D2 | implementer-senior |
| 6 | 22 | 5 | 0 | S3 | implementer-sweep |
| 7 | 5 | 2 | 1 | over D2 | implementer-senior |
| 8 | 6 | 5 | 5 | over D2 | implementer-senior |
| 9 | 6 | 3 | 3 | over D2 | implementer-senior |
| 10 | 8 | 5 | 1 | over D2 | implementer-senior |
| 11 | 14 | 8 | 1 | over D2 | implementer-senior |
| 12 | 5 | 4 | 2 | over D2 | implementer-senior |
| 13 | 8 | 4 | 2 | over D2 | implementer-senior |
| 14 | 6 | 3 | 2 | over D2 | implementer-senior |
| 15 | docs | 0 | 0 | - | main session |

The 23, 5, 2, 1, 1, 0, 1, 5, 3, 1, 1, 2, 2 and 2 lines add up to the 49. File counts are without the baseline files.

## Steps

### Step 1 - Methods that only their own project calls become internal

- **Files and methods:** `RoslynSentinel.Engines.BuildTest`: `BuildEngine.ParseDiagnostics`; `TestRunEngine` `AggregateOutcome`,
  `BlameHangArguments`, `ClassifyOutcome`, `DetectFileLock`, `InvalidFilterDetail`, `NoTrxDetail`, `OrderProjectSummaries`,
  `ParseFixtureTearDownFailures`, `ParseHungTestName`, `ParseTrx`, `PrependTearDownFailures`. `RoslynSentinel.Engines.Core`:
  `DiffEngine.CreateDiff`; `SymbolNavigationEngine` `DescribeCandidateLocations`, `DescribeNameOnlyCandidates`,
  `EligibleForImplementations`, `GetEnclosingTypeNameAsync`, `GetNamesInScopeAsync`. `RoslynSentinel.Engines.Basic`:
  `DocTrailerEngine.TryFindDocPaths`, `MemberMoveEngine` `AddInstanceMoveStructuralEditsAsync` and
  `PreviewInstanceMoveCallSitesAsync`, `TestCategoryTaggingEngine.FormatAttribute`. `RoslynSentinel.Services.Basic`:
  `CoreRefactoringService.IsRefusalThatMustNotBeMasked`. Project files of `Engines.Core` and `Engines.Basic`.
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:** `public` becomes `internal` on the 23 methods. `Engines.Core` gains `InternalsVisibleTo` `RoslynSentinel.Tests.Engines.Advanced`;
  `Engines.Basic` gains `RoslynSentinel.Tests.Battery.Basic` and `RoslynSentinel.Tests.Services.Basic`.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines.
- **Defaults:** a caller in another production project that the build names: leave that method public and report it (RESCOPE). A test
  project that the build names gets an `InternalsVisibleTo` entry. The two tuple returns stay: they no longer cross a project boundary.
- **Lane:** implementer-sweep, one `ReplaceSnippet` `batchEdits` call per file. **Effort:** S.

### Step 2 - `ScopedOperationLedgerEngine` becomes `ScopedOperationLedger`

- **Files:** `RoslynSentinel.Engines.Core/OperationLedger/ScopedOperationLedgerEngine.cs` (renamed with the type), its users in production
  (`EngineServiceCollectionExtensionsAdvanced`, `PersistentWorkspaceManager`) and tests, and the comments in
  `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs` and `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`.
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:** `RenameSymbol(docCommentId: "T:RoslynSentinel.Engines.Core.OperationLedger.ScopedOperationLedgerEngine", newName: "ScopedOperationLedger")`,
  then the two comments by hand. The class gets a doc comment: it holds the state of the scoped operation ledger; it is not an engine.
- **Done when:** `Build` 0 errors; `Search(mode: text, query: "ScopedOperationLedgerEngine", includeTests: true)` finds nothing.
  Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Services.Basic`, filter `FullyQualifiedName~Ledger|FullyQualifiedName~ExternalFileDrift`.
- **Defaults:** the interface `IScopedOperationLedger` and every signature stay as they are.
- **Lane:** implementer-sweep. **Effort:** S.

### Step 3 - The unchecked-path findings leave `ValidationEngine`

- **Files:** `RoslynSentinel.Engines.Core/EditApplication/ValidationEngine.cs`, `UncheckedPathFindings.cs` (new, same folder), and the callers
  the move rewrites (four production, three test files).
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:** `MoveMember` with `sourceClassName` `ValidationEngine`, `memberNames` `["FindUncheckedPaths", "BuildUncheckedFindings",
  "FindUncheckedTargets", "UncheckedFindingSource"]`, `targetClassName` `UncheckedPathFindings`, `createStaticTarget` true. All four names are needed
  (probe). Then `FindUncheckedPaths` becomes private, the class gets a doc comment, and the comments that still say
  `ValidationEngine.BuildUncheckedFindings` are corrected (`NonProjectFile`, `ValidationEngine`, `WorkspaceFileEditService`).
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Services.Basic`, filter
  `FullyQualifiedName~ReplaceSnippetNonProjectFileTests|FullyQualifiedName~CreateFileDeleteFileTests`; `RoslynSentinel.Tests.Common`, filter
  `FullyQualifiedName~EolChokepointConversionTests`.
- **Defaults:** remove `using` lines the new file does not need only if the build warns about them.
- **Lane:** implementer-sweep. **Effort:** S.

### Step 4 - The declared namespaces of a document get their own class

- **Files:** `RoslynSentinel.Engines.Basic/NamespaceEdit/ChangeNamespaceEngine.cs`, `DeclaredNamespaces.cs` (new, same folder),
  `RoslynSentinel.Engines.Basic/CopyAndObsolete/CopyAndObsoleteCallerRewrite.cs`, `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`.
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:** `MoveMember` with `sourceClassName` `ChangeNamespaceEngine`, `memberNames` `["DeclaredNamespacesAsync"]`, `targetClassName`
  `DeclaredNamespaces`, `createStaticTarget` true; then `RenameSymbol` the method to `InDocumentAsync`, so a call reads
  `DeclaredNamespaces.InDocumentAsync(document, ct)`.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Engines.Basic`, filter
  `FullyQualifiedName~ChangeNamespace|FullyQualifiedName~CopyAndObsolete`.
- **Defaults:** the method keeps its return type (the class is a helper, not an engine).
- **Lane:** implementer-sweep. **Effort:** S.

### Step 5 - `GitRootLocator` finds the repository root or throws

- **Files:** `RoslynSentinel.Git/GitRootLocator.cs` (new), `GitEngine.cs`, `IGitOperations.cs`, `GitRootFailure.cs` (deleted) in the same
  project; `RoslynSentinel.Services.Basic/GitOps/GitService.cs`, `GitRemoteService.cs`, `GitResultErrors.cs`;
  `RoslynSentinel.Tests.Git/GitRootLocatorTests.cs` (new), `GitLogToolParityTests.cs`, `GitStatusToolParityTests.cs`,
  `GitPathClassificationToolParityTests.cs`, `GitToolsSmokeTests.cs`; `RoslynSentinel.Tests.Services.Basic/GitResultErrorsTests.cs`.
- **Depends on:** nothing. **Effect:** text-neutral on the wire (same codes, messages and hints).
- **Change:**
  - `public sealed class GitRootLocator` with `public GitRootLocator(ISolutionProvider solutionProvider)`, an internal constructor
    that also takes `Func<IReadOnlyList<string>> fallbackDirectories` (production: `AppContext.BaseDirectory`, then
    `Directory.GetCurrentDirectory()`), and `public string Locate(string? repoPath = null)`.
  - `Locate` is the body of `GitEngine.TryGetGitRoot` with the same order and the same three texts, copied verbatim with their
    `hint-ok` comments. Each `return null` becomes `throw new GitFailedException(GitErrorCodes.RootNotFound, <text>)`; only the last one (no
    repository found) carries `Facts = [new GitHint(GitHintKey.RepositoryNotFound)]`. `FindRepositoryRoot` moves with it.
  - `TryGetGitRoot` leaves `GitEngine` and `IGitOperations`; `GitRootFailure` is deleted with `DeleteFile`;
    `GitResultErrors.RootNotFound` goes.
  - `GitService` and `GitRemoteService` create a `GitRootLocator` beside their `GitEngine` and call
    `Locate(isReadOnlyOperation ? repoPath : null)`; the null check goes.
  - Tests: tests 2 to 5; the four `Tests.Git` files call the locator; the two `RootNotFound_*` tests of `GitResultErrorsTests` go (tests 2
    to 4 replace them), and so does the `GitToolsSmokeTests` test whose name starts `Git_TryGetGitRoot_LoadedSolutionOutsideAnyRepo` (test 3 replaces
    it). The comment in `GitStatusToolParityTests` that names `TryGetGitRoot` is reworded.
  - Nothing deleted here is reusable (the enum and the factory only carried the old null result), so `reference_removed_code.md` gets no line.
- **Done when:** `Build` 0 errors; no `TryGetGitRoot` or `GitRootFailure` left in any `.cs` file. Dispatcher: rewrite the baselines;
  `RoslynSentinel.Tests.Git`, filter `FullyQualifiedName~GitRootLocatorTests|FullyQualifiedName~GitToolsSmokeTests|FullyQualifiedName~ToolParityTests`;
  `RoslynSentinel.Tests.Services.Basic`, filter `FullyQualifiedName~GitResultErrorsTests`.
- **Defaults:** `GitEngine` keeps its `ISolutionProvider` parameter in this step (Step 6). The new tests make their folder
  the way the deleted `GitToolsSmokeTests` test does, because it must lie outside every repository.
- **Lane:** implementer-senior. **Effort:** M.

### Step 6 - `GitEngine` no longer takes the solution provider

- **Files:** `RoslynSentinel.Git/GitEngine.cs`, the two Git services, the `Tests.Git` and `Tests.Git.ProcessState` files that construct the
  engine, and `RoslynSentinel.Tests.Services.Basic/GitStatusRenameHintTests.cs`. About 29 sites, `new GitEngine(` and target-typed `new(...)`.
- **Depends on:** Step 5. **Effect:** text-neutral.
- **Change:** delete the unused `_workspaceManager` field and its assignment. Then `ChangeSignature` with `oldSignature` `remove`, dropping the first
  parameter, on the internal constructor first, then on `(ISolutionProvider, ILogger<GitEngine>)`, then on `(ISolutionProvider)`.
- **Done when:** `Build` 0 errors. Dispatcher: `RoslynSentinel.Tests.Git`, filter `FullyQualifiedName~ToolParityTests|FullyQualifiedName~GitCommit`.
- **Defaults:** run each call with `dryRun` first (this route could not be probed before Step 5). If it is refused or misses a
  target-typed site, edit that constructor and its sites with `ReplaceSnippet` (at most 20 sites for one constructor). If all three calls are refused, that
  is a TOOL-GAP: keep the parameters, leave a `// TODO:` on them and report.
- **Lane:** implementer-sweep. **Effort:** S.

### Step 7 - The identical-content renames get a named result

- **Files:** `RoslynSentinel.Git/GitIdenticalContentRenamesResult.cs` (new), `GitIdenticalContentRenames.cs`, `GitEngine.cs`,
  `IGitOperations.cs`; `RoslynSentinel.Services.Basic/GitOps/GitStatusRenameHints.cs`.
- **Depends on:** nothing. **Effect:** text-neutral (the pairs are rendered into the same findings).
- **Change:** `GitIdenticalContentRenamesResult(IReadOnlyList<IdenticalContentRename> Pairs) : IOperationSuccess` and
  `IdenticalContentRename(string Deleted, string Untracked)`, both in the new file. `GitIdenticalContentRenames.Find` returns
  `IReadOnlyList<IdenticalContentRename>`; `FindIdenticalContentRenames` wraps it. The `DTO-EXEMPT` sentence in the class comment goes.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Services.Basic`, filter
  `FullyQualifiedName~GitStatusRenameHintTests`; `RoslynSentinel.Tests.Server`, filter `FullyQualifiedName~OperationResultFactsTests`.
- **Defaults:** private tuples inside `Find` may stay.
- **Lane:** implementer-senior. **Effort:** S.

### Step 8 - Member probes return the node, and two go

- **Files:** `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Basic/MemberEdit/MemberEditEngine.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`, `RoslynSentinel.Tests.Engines.Basic/BasicRefactoringTests.cs`,
  `RoslynSentinel.Tests.Engines.Basic/MemberRefactoringTests.cs`, `RoslynSentinel.Tests.Services.Basic/MemberTargetToolTests.cs`.
- **Depends on:** nothing. **Effect:** text-neutral, except the two differences below.
- **Change:**
  - `IsEnumContainerAsync` becomes `FindEnumContainerAsync`, returning `Task<EnumDeclarationSyntax?>`; `TryGetEnumMemberContainerNameAsync` becomes
    `FindEnumMemberAsync`, returning `Task<EnumMemberDeclarationSyntax?>`. Same lookups, same catch rules (an ambiguity that involves an enum
    member still throws). Null means "not an enum (member)", as false and null do today.
  - `MemberRemoveAsync`: `isTypeTarget` is `!skipPrecheck && removalNode is BaseTypeDeclarationSyntax`; `isLocalFunctionTarget` is
    `removalNode is LocalFunctionStatementSyntax`. `IsTypeRemovalTargetAsync` and `IsLocalFunctionRemovalTargetAsync` are deleted
    (nothing reusable: `RequireRemovalTargetAsync` answers both).
  - Two accepted differences, both because the old probes ignored the snippet: an enum member picked by snippet beside a class of the same
    name now gets the caller check like any other enum member; a local function picked by snippet although a member shadows it now skips
    the name-based check and gets the engine's local-function usage check.
  - The enum's name comes from the member's parent: in `MemberRemoveAsync` from `removalNode`, in `MemberReplaceAsync` from
    `FindEnumMemberAsync`.
  - `IsDeclarationStillPresentAsync` becomes `FindRemainingDeclarationsAsync`, returning `Task<IReadOnlyList<SyntaxNode>?>`: null when the check cannot
    run, empty when nothing resolves, the resolved node, or every filtered node when the lookup is ambiguous. The caller keeps its two sentences:
    empty is "Verified", one or more is "still resolves", null adds nothing.
  - Tests: tests 6, 8 and 8a.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Engines.Basic`, filter
  `FullyQualifiedName~BasicRefactoringTests|FullyQualifiedName~MemberRefactoringTests|FullyQualifiedName~SafeDeletePartialTests|FullyQualifiedName~PreferredTargetFilterTests`;
  `RoslynSentinel.Tests.Services.Basic`, filter `FullyQualifiedName~MemberRemove|FullyQualifiedName~MemberTargetToolTests|FullyQualifiedName~MemberLocalFunctionRemoveTests|FullyQualifiedName~MemberAddReplaceViewTests`;
  `RoslynSentinel.Tests.Server`, filter `FullyQualifiedName~MemberEditHintRenderingTests`.
- **Defaults:** an existing remove test that fails shows a third difference: stop and report (RESCOPE), do not change the test.
- **Lane:** implementer-senior. **Effort:** M.

### Step 9 - Three view lookups return their view result

- **Files:** `RoslynSentinel.Engines.Basic/ViewResults.cs`, `SignatureEdit/SignatureEditEngine.cs`, `TypeFiles/BasicRefactoringEngine.cs` in the same
  project; `RoslynSentinel.Services.Basic/Refactoring/RefactoringSignatureService.cs`, `RefactoringExtractionDocsService.cs`;
  `RoslynSentinel.Tests.Engines.Basic/SnippetPickTests.cs`.
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:** `UsingDirectiveViewResult`, `ConstructorParameterViewResult` and `MethodSignatureViewResult` gain `IOperationSuccess` and keep
  `IOtherDataResult`. `GetUsingDirectivesAsync`, `GetConstructorParametersAsync` and `GetMethodParametersAsync` return them; the services pass the
  result to `WithFinding` unchanged. `SnippetPickTests` reads `.Parameters`.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Engines.Basic`, filter
  `FullyQualifiedName~SnippetPickTests|FullyQualifiedName~MemberRefactoringTests`; `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~OperationResultFactsTests`.
- **Defaults:** the type names stay, although `*View` means a tool-side projection: renaming them is not worth a step.
- **Lane:** implementer-senior. **Effort:** S.

### Step 10 - `GetContainerMembersAsync` returns `MemberViewResult`

- **Files:** `RoslynSentinel.Engines.Core/Navigation/MemberViewResult.cs` (new), `SymbolNavigationEngine.cs` (same folder);
  `RoslynSentinel.Engines.Basic/ViewResults.cs`, `DeclarationEdit/EnumMemberEditEngine.cs`;
  `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`; `RoslynSentinel.Tests.Engines.Basic/MemberRefactoringTests.cs`,
  `BasicRefactoringTests.cs`; `RoslynSentinel.Tests.Services.Basic/MemberAddReplaceViewTests.cs`.
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:** `MemberViewResult` moves to `Engines.Core`, namespace `RoslynSentinel.Engines.Core.Navigation`, unchanged except that it gains
  `IOperationSuccess`. The engine returns it; `MemberViewAsync` returns it unchanged; the three enum edits and the tests read `.Members`.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; the two filters of Step 8 plus `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~OperationResultFactsTests`.
- **Defaults:** write the new file and remove the old declaration in one edit sequence; other files that need the new `using` are named by the build.
- **Lane:** implementer-senior. **Effort:** S.

### Step 11 - `LocateSymbolAsync` returns `SymbolSearchResult`

- **Files:** `RoslynSentinel.Engines.Core/Navigation/SymbolSearchResult.cs`, `SymbolNavigationEngine.cs`, `Support/CompilerErrorLookupHelper.cs` (9 calls);
  `RoslynSentinel.Services.Core/Navigation/SymbolNavigationService.cs` (3); `RoslynSentinel.Engines.Analysis/UsageQueryEngine.cs` (1);
  `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs` (1); tests: `LocateSymbolDocCommentIdTests` (5), `LocateSymbolIncludeTestsTests` (5),
  `RenameSymbolTests` (3) in `Tests.Services.Basic`; `SymbolNavigationEngineTests` (3), `SnippetDeclaredNameResolutionTests` (1) in `Tests.Engines.Core`;
  `MassiveRefactoringTests` (3) in `Tests.Services.Advanced`; `DiscoveryEngineTests` (2), `RefactoringTests` (1) in `Tests.Engines.Advanced`.
- **Depends on:** nothing. **Effect:** text-neutral.
- **Change:** `SymbolSearchResult` gains `IOperationSuccess`. The engine returns `new SymbolSearchResult(<the list>)`. Each of the 37 callers reads
  `.Matches`. `SymbolNavigationService.LocateSymbol` keeps building its own result, because it filters by glob and adds notes and facts.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Services.Basic`, filter
  `FullyQualifiedName~LocateSymbol|FullyQualifiedName~RenameSymbolTests`; `RoslynSentinel.Tests.Engines.Core`, filter
  `FullyQualifiedName~SymbolNavigationEngineTests|FullyQualifiedName~SnippetDeclaredNameResolutionTests`; `RoslynSentinel.Tests.Services.Advanced`, filter
  `FullyQualifiedName~MassiveRefactoringTests`; `RoslynSentinel.Tests.Engines.Advanced`, filter
  `FullyQualifiedName~DiscoveryEngineTests|FullyQualifiedName~RefactoringTests`; `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~OperationResultFactsTests`.
- **Defaults:** a caller that needs a mutable list calls `.ToList()` on `.Matches`.
- **Lane:** implementer-senior. **Effort:** M.

### Step 12 - One result for the usages of a declaration

- **Files:** `RoslynSentinel.Engines.Core/Navigation/DeclarationUsagesResult.cs` (new), `SymbolNavigationEngine.cs` (same folder);
  `RoslynSentinel.Engines.Basic/MemberEdit/MemberEditEngine.cs`; `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`;
  `RoslynSentinel.Tests.Engines.Core/SymbolNavigationEngineTests.cs` (test 12).
- **Depends on:** Step 8 (same lines of `MemberRemoveAsync`). **Effect:** text-neutral.
- **Change:** `DeclarationUsagesResult(IReadOnlyList<CallerInfo>? Callers, IReadOnlyList<ImplementationInfo> Implementations) : IOperationSuccess`; `Callers` is null
  when they were not searched. `FindDeclarationUsagesAsync(FilePathWrapper filePath, TextSpan declarationSpan, bool includeCallers = true,
  CancellationToken cancellationToken = default)` replaces `FindCallersOfDeclarationAsync` and `FindImplementationsOfDeclarationAsync` and resolves the
  declared symbols once. `MemberRemoveAsync` makes one call. `MemberRemoveSetAsync` passes `includeCallers: false`, because set removal has its own
  reference check; the delegate parameter of `RemoveMemberSetAsync` becomes `Func<TextSpan, Task<IReadOnlyList<ImplementationInfo>>>`.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Services.Basic`, filter `FullyQualifiedName~MemberRemove|FullyQualifiedName~MemberTargetToolTests` (tests 7 and 9);
  `RoslynSentinel.Tests.Engines.Core`, filter `FullyQualifiedName~SymbolNavigationEngineTests`;
  `RoslynSentinel.Tests.Engines.Basic`, filter `FullyQualifiedName~MemberRefactoringTests`; `RoslynSentinel.Tests.Server`, filter
  `FullyQualifiedName~OperationResultFactsTests|FullyQualifiedName~MemberEditHintRenderingTests`.
- **Defaults:** the refusal text of `MemberRemoveAsync` and its JSON of callers and implementations stay as they are.
- **Lane:** implementer-senior. **Effort:** M.

### Step 13 - Two scans return a named result

- **Files:** `RoslynSentinel.Engines.Core/Support/PublicApiSurfaceResult.cs` (new), `Support/DiscoveryEngine.cs`,
  `Navigation/ReadonlyFieldCandidatesResult.cs` (new), `Navigation/SymbolNavigationEngine.cs`; `RoslynSentinel.Services.Advanced/Scan/ScanService.cs`;
  `RoslynSentinel.Tests.Engines.Advanced/DiscoveryEngineTests.cs`, `BatteryTwentyTwoTests.cs`; `RoslynSentinel.Tests.Engines.Core/SymbolNavigationEngineTests.cs`.
- **Depends on:** nothing. **Effect:** behaviour-changing: `GetPublicApiSurface` with `persistBaseline: false` returns `{"entries": [...]}` instead of a bare
  array.
- **Change:** `PublicApiSurfaceResult(IReadOnlyList<ApiSurfaceEntry> Entries)` and `ReadonlyFieldCandidatesResult(IReadOnlyList<ReadonlyFieldCandidate> Candidates)`, both
  `IOperationSuccess`. The two engine methods return them. `GetPublicApiSurfaceTool` returns the result unchanged. `RunScanDetectorCoreAsync` returns
  `.Candidates`, with `// TODO: return the result itself once the other detectors have named results (Advanced part of result taxonomy stage 4)`.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Engines.Advanced`, filter
  `FullyQualifiedName~DiscoveryEngineTests|FullyQualifiedName~BatteryTwentyTwoTests`; `RoslynSentinel.Tests.Engines.Core`, filter
  `FullyQualifiedName~SymbolNavigationEngineTests`; `RoslynSentinel.Tests.Server`, filter `FullyQualifiedName~OperationResultFactsTests`.
  Tests: test 11.
- **Defaults:** the `persistBaseline: true` branch (`SolutionStructureEngine`, Advanced) keeps its bare list.
- **Lane:** implementer-senior. **Effort:** S.

### Step 14 - The two workspace lists get a named result

- **Files:** `RoslynSentinel.Services.Core/WorkspaceManagement/WorkspaceSolutionsResult.cs` (new), `ProjectFrameworkTargetsResult.cs` (new),
  `WorkspaceManagementService.cs` (same folder); `RoslynSentinel.Tools.Core/WorkspaceManagementTools.cs`;
  `RoslynSentinel.Tests.Services.Basic/ListProjectFrameworkTargetsTests.cs`, `BatteryTwentyTests.cs`.
- **Depends on:** nothing. **Effect:** behaviour-changing: `ListWorkspaceSolutions` returns `{"solutions": [...]}` and `ListProjectFrameworkTargets`
  `{"projects": [...]}` instead of bare arrays.
- **Change:** `WorkspaceSolutionsResult(IReadOnlyList<SolutionFileInfo> Solutions)` and
  `ProjectFrameworkTargetsResult(IReadOnlyList<ProjectFrameworkSummary> Projects)`, both `IOperationSuccess`. The service methods and the two tool methods
  return them. Tests: test 10.
- **Done when:** `Build` 0 errors. Dispatcher: rewrite the baselines; `RoslynSentinel.Tests.Services.Basic`, filter
  `FullyQualifiedName~ListProjectFrameworkTargetsTests|FullyQualifiedName~BatteryTwentyTests|FullyQualifiedName~WorkspaceLookupMissTests`;
  `RoslynSentinel.Tests.Server`, filter `FullyQualifiedName~ReturnShapeRatchetTests|FullyQualifiedName~OperationResultFactsTests`.
- **Defaults:** a golden or generated doc that changes because of the return type is regenerated by its own script or test, never by hand.
- **Lane:** implementer-senior. **Effort:** S.

### Step 15 - Final count and docs

- **Files:** `docs/current/design/design_result_taxonomy.md`, `.claude/skills/dto-conventions/SKILL.md`,
  `docs/current/references/reference_architecture_map.md`, `docs/current/references/reference_common_family_map.md`,
  `docs/current/TODO.md`.
- **Depends on:** Steps 1 to 14. **Effect:** text-neutral.
- **Change:**
  - Check that neither baseline holds a `collection`, `primitive` or `tuple` line under `Engines.Core`, `Engines.Basic`, `Engines.BuildTest`,
    `Git`, `Services.Core` or `Services.Basic`.
  - Design doc, rule 2: an `*Engine` holds operations. A helper or state holder that another project calls lives in a class named for its job;
    moving a real operation out to avoid the ratchet is a violation. Progress row for stage 4 done for these projects; the Advanced and Analysis
    lines stay until an area is touched. Correct the sentence that suspects calls through an interface for the 12 `Engines.BuildTest` rows: only
    their own classes call them. `dto-conventions` section 4 gets the rule in one line.
  - The two reference maps: `ScopedOperationLedger`, `GitRootLocator`.
  - `TODO.md`: the stage 4 line goes; the stage 5 line loses "after stage 4".
  - Live, on the restarted server: `ListWorkspaceSolutions` returns an object with `solutions`, `ListProjectFrameworkTargets` one with `projects`,
    `GetPublicApiSurface` (`persistBaseline: false`) one with `entries`.
- **Done when:** the check finds nothing, the three live calls show the new shape, and the docs say so.
- **Defaults:** a line that is left is not hidden: report the method and why, and keep the plan open.
- **Lane:** main session. **Effort:** S.

## Out of scope

- The non-goals in "Original intent".
- The `Message` text that `AddedMembersClause` parses in `RefactoringStructuralService` (stage 6), and the callers and implementations that
  `MemberRemoveAsync` writes into its refusal text.

## Risks and open decisions

None open. Known risk: Step 6's `ChangeSignature` route could not be probed before Step 5; its Defaults hold the fallback.
