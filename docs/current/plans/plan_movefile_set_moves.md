# Plan: MoveFile set moves - every blocker in one refusal, a namespace per file, a movable-subset mode

**Status:** IN PROGRESS 2026-12-23. Steps 1-4 done (c9b93d25b, 7b0d8bbca, 04cdc9390, 34221c2b5); Step 5 (live acceptance) left. Was: APPROVED 2026-12-22. `MoveFile` cycle refusals list every blocker, `update` gives each file its folder namespace, and an opt-in `movableSubsetOnly` moves the largest movable subset to one destination project.

**Part of:** [plan_roadmap_layering_and_project_splits.md](plan_roadmap_layering_and_project_splits.md), Phase 6 enabling work (owner
2026-12-22, 6c.10 = B). Runs first in the 2026-12-22 overnight chain, before [5.5 workspace](plan_services_core_tools_core_workspace.md);
[6d](plan_common_phase6d_delivery_move.md) and [6c](plan_common_phase6c_hub_families_move.md) are re-planned after it lands, from its live
dry runs (Step 5).

## Problem

Moving a set of files out of a project with `MoveFile` takes one dry run per blocking reference. Probes for 6c (2026-12-22, recorded in the
6c plan, Decision 6c.7):
- a project-cycle refusal names one moved type the source project still references, not the referencing file, and stops at the first
  ("project 'RoslynSentinel.Common' references 'RoslynSentinel.Common.LineEndings.EolUtilities', moved by ...");
- `namespaceHandling: update` refuses files whose destination folders give different namespaces ("the planner changes one namespace per
  call; the files expect 2 different namespaces");
- there is no way to ask for "move what can move": 6c's 121 hub files hold about 48 that must stay, so finding the movable set by retries
  costs 50 to 80 dry runs (one per pin).

Every split out of `Common` so far hit these refusals (6a, 6b, navigation, the PWM move), and 6c, 6d and 6e will too.

## Original intent

(Owner decision 2026-12-22, 6c.10 = B.)

- **Goal:** `MoveFile` moves a set of files out of a project in a few calls: (1) a project-cycle refusal lists every blocking reference with
  the referencing file; (2) `update` gives each file its own folder's namespace in one call; (3) an optional mode moves the largest subset no
  remaining source file still uses and reports each file left behind with its pins.
- **Hard requirements (must hold):** existing calls behave as today (the new mode is opt-in); refusals name a verified one-call retry or a
  concrete block reason (CLAUDE.md); tool error text carries facts and options only (plan-design, "Tool authoring rules").
- **Aims:** 6c and 6d run as a handful of `MoveFile` calls by `implementer-senior`, with no playbook or private server.
- **Non-goals:** moving types (`MoveType`), changing `ChangeNamespace`, a new tool.
- **Parent target state:** roadmap Phase 6 "Done when" (Common holds only what "Target state" lists); this plan is tooling that makes the
  remaining moves cheap.

## Grounding (2026-12-22, explore-tier2 sonnet, corrected by readiness rounds 1-2)

- Route: `Tools.Basic` `WholeFileWriteTools.MoveFileTool` (thin) -> `Services.Basic/FileEdits/WholeFileWriteService.MoveFileTool` (1419 lines;
  `ExpandAndCheckAsync`, `ComposeNamespaceUpdateAsync`, `AnalyzeEdgesAsync`, `LiftMoveFacts`) -> `Engines.Basic` `MoveSetPlanner`,
  `MemberMove/MoveSetEdgeAnalyzer` (451), `NamespaceEdit/ChangeNamespaceEngine` (503), `CopyAndObsolete/CopyAndObsoleteCallerRewrite` (1125);
  carriers in `RoslynSentinel.Engines.Basic/MoveSetPlanResult.cs` (`MoveFact`, `NeededProjectEdge`, `MoveSetEdgeAnalysis`,
  `MoveSetRefusedException`). `WholeFileWriteService` has 81 lines to spare: new logic goes to an engine. `MoveFileTool` returns `NamespaceChangeView`.
- Point 1: `MoveSetEdgeAnalyzer.AnalyzeCoreAsync` finds every reference (one `SymbolFinder.FindReferencesAsync` per moved type, crefs
  included), skips references from documents in the moved set, keeps one prose reason per `(Kind, From, To)` edge (`seenEdges`), accepts
  edges greedily (`dependencies[from.Id].Add(to.Id)`) and counts a project as seeing another only by a direct edge or the referenced assembly
  name (its step (g)); it returns early when no move crosses a project. `WholeFileWriteService.AnalyzeEdgesAsync` returns only accepted
  edges and turns cyclic ones into prose `MoveFact`s; the cycle refusal is a plain `InvalidArgumentException` from `MoveFileTool`, only when
  `addProjectReferences` is true. `MoveSetEdgeAnalyzerTests.AssertMatchesWrappersAsync` compares Accepted, Cyclic and PackageFacts by value.
- Point 2: a guard in `ComposeNamespaceUpdateAsync` and in `ChangeNamespaceEngine.PlanMovesAsync`; `MoveFile` enters through the public
  `ChangeNamespaceEngine.PlanAsync(ChangeNamespaceRequest, ...)` (also used by `ChangeNamespaceEngineTests`; the `ChangeNamespace` tool uses
  the `PlanAsync(path, ...)` overload); the rewrite core handles several `(old, new)` pairs; `ShadowingFactsAsync` checks only the first
  target. Per-file expected namespaces already use `FolderNamespace.Expected(document.Project, ...)` per document.
- Point 3: an acyclic edge is accepted and written even when it points up the layering (`Git/GitEngine.cs` uses `Common.WorkspaceManagement`;
  moving that to `Engines.Core` would add `Git -> Engines.Core`); no ratchet catches it.
- Retry fact precedent: `RetryInputsHint(IReadOnlyDictionary<string, string> Set, IReadOnlyList<string> Remove, ...)` in
  `Common/EngineHints/RetryInputsHint.cs` (same call, inputs changed). `copyAndObsolete` returns before any edge analysis. Parameter-name
  constants: `MoveFileParameterNames` (`Engines.Basic/FileMovePair.cs`) and `ToolParams` (`Tools.Core`). Schema budgets:
  `ClaudeLeanSchemaBudgetTests.AdvancedTotalBudget` and `BasicTotalBudget` (both 56515).
- Tests: `Tests.Tools.Basic/MoveFileSetTests` (writes through the real manager; pins the different-namespaces refusal in
  `NamespaceHandling_Update_FilesExpectingDifferentNamespaces_RefusesAsync`); `Tests.Services.Basic/MoveFileProjectEdgeTests` (uses
  `InMemoryEdgeSolution`, never writes); `Tests.Engines.Basic/MoveSetEdgeAnalyzerTests`, `ChangeNamespaceEngineTests`.

## Decision

- **2026-12-22, M.1 (decided, revised after rounds 1-2):** the analyzer reports typed reference rows beside the edges: `MoveSetEdgeAnalysis`
  gains `IReadOnlyList<MoveSetReference> References` (default empty), one row per non-candidate reference location (`IsCandidateLocation`
  hits excluded) in either direction: (i) to a type declared in a requested file, from any file, requested or not; (ii) from a requested file
  to a type declared in a non-requested file. `MoveSetReference(string FromFile, string FromProject, bool FromRequested, string ToFile,
  string ToProject, bool ToRequested, string TypeName, bool TypeIsInternal, int Line)`; absolute paths in the engine, the service relativizes.
  Rows are built whenever the analyzer runs (cross-project requests; its early return for same-project requests stays). `NeededProjectEdge`
  is unchanged, so its 21 references and `AssertMatchesWrappersAsync` are untouched. NEW-DTO: no existing row carries both files, the line
  and the type (`MoveFact` is prose, `ItemFailure` is per edit item).
- **2026-12-22, M.2 (decided, revised after round 2):** the cycle refusal becomes typed: a new `MoveSetCycleRefusedException :
  EditRefusedException` beside `MoveSetRefusedException` (whose rows describe the set-check refusal), code `InvalidArgument`, message with the
  edge and counts ("N references in M files"), detail rows `MoveBlocker` (M.3) as `StructuredDetail`. `AnalyzeEdgesAsync` returns the cyclic
  edges with their rows to the throw site; a row matches an edge when its ends, each taken as its project after the move (a requested file
  counts by its destination project, any other file by its own project), equal the edge's `From` and `To`. Pin or own need is read from the
  rows: a cyclic edge whose rows all have `FromRequested: false` is a pin, and when the call has one source and one destination project the
  refusal carries `RetryInputsHint(Set: {movableSubsetOnly: "true"})` (rendered as the same call with that input changed, so no copy of up to
  200 `moves` pairs); with several destination projects it carries the rows and no retry (the subset precondition would refuse); a cyclic
  edge with a row from a requested file is a moved file's own need: a concrete block reason (the moved file, the type, the project it cannot
  reference), no retry. NEW-DTO `MoveSetCycleRefusedException`: the existing exception carries
  rows of the set-check shape.
- **2026-12-22, M.3 (decided, revised after rounds 1-2: one destination project, visibility rule):** new parameter `movableSubsetOnly`
  (bool, default false). Precondition: every requested file moves to one destination project D other than the source project (folders may
  differ); otherwise a refusal stating the projects found (one call per destination project). The service computes two project sets, fixed
  for the call: `Sees(D)` = D plus every project with a direct `ProjectReference` to D or with D's assembly in its compilation's
  `ReferencedAssemblyNames` (the analyzer's own visibility test); `Cyclic(D)` = the projects that depend on D directly or transitively
  (`Solution.GetProjectDependencyGraph()`), so an edge from D to them closes a cycle. The moved set S starts as all requested `.cs` files
  (non-C# files have no rows and always move); a file f is dropped when (a) a row `To = f` comes from a file outside S whose project (the
  source project for a requested file outside S) is not in `Sees(D)`, or the type is internal and that project is not D
  (`addInternalsVisibleTo` does not add grants, navigation R6); or (b) a row `From = f` goes to a file outside S whose project (the source
  project for a requested file outside S) is in `Cyclic(D)`; repeat until stable. The sets are fixed and dropping a file only moves row ends
  outside S, so violations only grow: the fixed point is unique. Subset mode adds project references only from D (f's own needs), never from
  another project. Result: `NamespaceChangeView` gains `LeftBehind`: `MoveLeftBehind(string File, int BlockerCount, IReadOnlyList<MoveBlocker> Blockers)`
  (at most 5 blockers each, ordered by file then line); `MoveBlocker(MoveBlockerKind Kind, string MovedFile, string OtherFile, string TypeName,
  int Line)`, `MoveBlockerKind` = `ReferencedFrom` (a), `InternalAccess` (a, internal type), `Needs` (b). Empty subset: a
  `MoveSetCycleRefusedException` (code `InvalidArgument`) with the rows and no retry (concrete reasons). Flag combinations (low likelihood):
  `addProjectReferences: false` refuses with `RetryInputsHint(Set: {addProjectReferences: "true"})`; `namespaceHandling: "copyAndObsolete"`
  refuses with `RetryInputsHint(Set: {namespaceHandling: "update"})`. Several source projects in one subset call: refused like several
  destination projects (one call per pair). Internal access in rule (a) pins because a moved internal type becomes cross-assembly and the
  `addInternalsVisibleTo` flag does not add the grant (navigation R6); a moved file needing an internal type of a staying project is left to
  the compile gate (low likelihood). NEW-DTO `MoveBlocker`, `MoveLeftBehind`, `MoveBlockerKind`: no existing row carries a
  blocked file with the other file, type and line.
- **2026-12-22, M.4 (decided):** point 2 lifts the one-namespace guard for `MoveFile` only: `ChangeNamespaceRequest` gains an init property
  `bool AllowSeveralTargets { get; init; }` (default false; `MoveFile` sets it), `PlanMovesAsync` keeps its guard when it is false (the
  `ChangeNamespace` tool path never sets it); `ComposeNamespaceUpdateAsync` drops its guard; `ShadowingFactsAsync` loops over every target.
  The `namespaceHandling` description drops "(one namespace per call)"; the stale `MoveFileNamespaceHandling` XML summary is fixed.
- **2026-12-22, M.5 (decided):** schema budget: the parameter description is kept short ("true = move only the files nothing outside the
  moved set still needs; the rest stay, listed in leftBehind. Default false."); Step 5 measures, and both `AdvancedTotalBudget` and
  `BasicTotalBudget` are raised to measured + 200 with a dated comment if over.
- **2026-12-22, M.6 (decided, revised after round 2):** new logic lives in `Engines.Basic/MemberMove/MoveSetSubsetPlanner.cs`, a pure static
  method: in `MoveSetSubsetInput(IReadOnlyList<string> RequestedFiles, string SourceProject, IReadOnlySet<string> SeesDestination,
  IReadOnlySet<string> CyclicWithDestination, IReadOnlyList<MoveSetReference> References)`, out `MoveSetSubsetPlan(IReadOnlyList<string> MovedFiles,
  IReadOnlyList<MoveLeftBehind> LeftBehind)` (engine-internal carriers; NEW-DTO: planner contract). The service: expand the request
  (`ExpandAndCheckAsync`), analyze once, plan; then rebuild the request from the moved files' pairs and run the whole normal route from
  `ExpandAndCheckAsync` (the first pass's facts are discarded; emptied-folder facts come from the second pass); then set `LeftBehind`.
  Parameter name constants: `MoveFileParameterNames.MovableSubsetOnly` and `ToolParams.MovableSubsetOnly`.
- **2026-12-22, M.7 (decided, listed wire changes):** the hard requirement "existing calls behave as today" covers successful calls; goals 1 and
  2 change two refusals by design: the cycle refusal gains rows and a hint (M.2), and a multi-namespace `update` set succeeds instead of
  refusing (M.4).
- **2026-12-22, M.8 (probe):** route probes are the 6c probes (6c plan, Decision 6c.7: cycle refusal and two-namespace refusal at HEAD
  b25973b49); the new behaviour has no live route before Step 5, which runs the live acceptance dry runs.
- **2026-12-22, Readiness (plan-design):** independent review clean at b0014894e (explore-tier2 sonnet, three rounds; round 3 text fixes applied, see "Readiness rounds").

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Tools.Basic/WholeFileWriteTools.cs` | exists |
| path | `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/MoveSetPlanResult.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/MemberMove/MoveSetEdgeAnalyzer.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/MemberMove/MoveSetSubsetPlanner.cs` | absent (new) |
| path | `RoslynSentinel.Engines.Basic/NamespaceEdit/ChangeNamespaceEngine.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/FileMovePair.cs` | exists |
| path | `RoslynSentinel.Common/EngineHints/RetryInputsHint.cs` | exists |
| path | `RoslynSentinel.Common/ToolEnums.cs` | exists |
| path | `RoslynSentinel.Tests.Tools.Basic/MoveFileSetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Basic/MoveFileProjectEdgeTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/MoveSetEdgeAnalyzerTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/MoveSetSubsetPlannerTests.cs` | absent (new) |
| path | `RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs` | exists |
| path | `docs/known-long-message-pins.txt` | exists |
| type | `RoslynSentinel.Engines.Basic.MoveSetEdgeAnalysis` | exists; public |
| type | `RoslynSentinel.Engines.Basic.MoveSetRefusedException` | exists; public |
| number | `(Get-Content RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs).Count` | <= 1500 |
| number | `(Select-String -Path RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs -Pattern '56515').Count` | >= 2 |
| tool | `MoveFile.addProjectReferences` | parameter exists |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| tool | `MoveFile.dryRun` | parameter exists |
| probe | `MoveFile` cycle and namespace refusals on 6c sets | probe record: plan_common_phase6c_hub_families_move, Decision 6c.7 |

## Execution rules

Run mode: Batched (default). First plan of the overnight chain. Every code step is `implementer-senior` (engine and service design work);
no implementer tier row applies, so the plan has no `slice` rows.

- Tool authoring rules (plan-design skill) apply to Steps 2 and 3: no raw exceptions or internal paths in a `ResultError` (rows carry
  solution-relative paths); error and hint text carries facts and options only
  (`docs/current/references/reference_tool_error_text_facts_options_policy.md`); every refusal names a verified one-call retry (a
  `RetryInputsHint`) or a concrete block reason. Tests assert structured fields (rows, codes, the exception's `RetryInputsHint.Set`/`Remove`),
  not text; a test that pinned old wording is changed to the fact that remains, and `docs/known-long-message-pins.txt` is updated, not grown.
- Tests per step: the named test classes plus `Tests.Ratchets`; never a solution-wide run. Engine tests are in-memory; write-path tests use
  `MoveFileSetTests`' real-manager fixture (the in-memory `InMemoryEdgeSolution` never writes).
- Steps 2-4 share `WholeFileWriteService.cs`: they run in order. A rebuilt server is needed for the live acceptance (Step 5): commit, restart,
  then the dry runs.

| Step | Files | Edits | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 2 plus 1 test | about 8 | 2 | implementer-senior |
| 2 | 7 plus 2 tests | about 25 | 4 | implementer-senior |
| 3 | 1 plus 1 test | about 10 | 2 | implementer-senior |
| 4 | 5 plus 2 tests | about 12 | 4 | implementer-senior |
| 5 | budget test, goldens, docs, plan records | regeneration, dry runs | 3 | dispatcher |

## Steps

### Step 1 - Typed reference rows in the edge analyzer (text-neutral)
- Done: c9b93d25b
- Files: `RoslynSentinel.Engines.Basic/MoveSetPlanResult.cs`, `RoslynSentinel.Engines.Basic/MemberMove/MoveSetEdgeAnalyzer.cs`,
  `RoslynSentinel.Tests.Engines.Basic/MoveSetEdgeAnalyzerTests.cs`.
- Depends on: none.
- Effect: text-neutral (no output changes in this step).
- Change: add `MoveSetReference` (M.1) and `MoveSetEdgeAnalysis.References` (default empty). In `AnalyzeCoreAsync`, collect rows (i) for every
  non-candidate reference location to a type declared in a requested file, including locations in requested documents, before the existing
  moved-document skip and the `seenEdges` dedupe (both stay); and (ii) for every reference from a requested document to a type declared in a
  non-requested document (where the analyzer already resolves the moved files' own needs). The internal result tuple grows one element.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Engines.Basic` filter `FullyQualifiedName~MoveSetEdgeAnalyzer`.
- Tests: new `MoveSetEdgeAnalyzerTests.Analyze_TwoReferencingFilesAndOneRequestedReferrer_RecordsEveryReference` (two source files and one
  requested file reference a moved type, and the moved file uses a staying type: 4 rows with the right directions and flags; edges unchanged).
- Defaults: rows hold absolute paths; Step 2's service relativizes them.
- Effort: S

### Step 2 - `movableSubsetOnly` (M.3, M.6, behaviour-changing, opt-in)
- Done: 7b0d8bbca
- Files: new `RoslynSentinel.Engines.Basic/MemberMove/MoveSetSubsetPlanner.cs`; `RoslynSentinel.Engines.Basic/MoveSetPlanResult.cs`
  (`MoveBlocker`, `MoveBlockerKind`, `MoveLeftBehind`, `MoveSetSubsetInput`, `MoveSetSubsetPlan`, `MoveSetCycleRefusedException`);
  `RoslynSentinel.Engines.Basic/FileMovePair.cs` (`MoveFileParameterNames.MovableSubsetOnly`); `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`;
  `RoslynSentinel.Tools.Basic/WholeFileWriteTools.cs`; `ToolParams` in `RoslynSentinel.Tools.Core` (`Search(mode: symbol, query: "ToolParams")`);
  `NamespaceChangeView` (`Search(mode: symbol)`; gains `LeftBehind`); new `RoslynSentinel.Tests.Engines.Basic/MoveSetSubsetPlannerTests.cs`;
  `RoslynSentinel.Tests.Tools.Basic/MoveFileSetTests.cs`.
- Depends on: Step 1.
- Effect: behaviour-changing for callers that pass `movableSubsetOnly: true`; existing calls unchanged.
- Change: per M.3 and M.6. The service computes `Sees(D)` and `Cyclic(D)` from the current solution, builds `MoveSetSubsetInput`, plans, re-runs
  the normal route on the moved files and relativizes the `LeftBehind` rows. Refusals per M.3 (several destination projects; empty subset;
  `addProjectReferences: false`; `namespaceHandling: "copyAndObsolete"`), each a typed exception with code `InvalidArgument`; retries as `RetryInputsHint`
  facts the way existing refusals carry facts (`Search(mode: references)` on `RetryInputsHint` for a refusal precedent). Parameter description per M.5.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Engines.Basic` filter `FullyQualifiedName~MoveSet`, `Tests.Tools.Basic` filter `FullyQualifiedName~MoveFileSet`, ratchets.
- Tests: `MoveSetSubsetPlannerTests` (in-memory input): `FixedPoint_DropsPinnedFilesUntilStable` (B referenced by a staying source file, A
  referenced by B: both left behind); `ReferencedFromProjectThatCannotSeeDestination_IsLeftBehind` (an acyclic referrer outside `Sees(D)`,
  the Git case); `MovedFileNeedingCyclicProject_IsLeftBehind` (rule (b) to a non-requested file); `InternalTypeReferencedFromOtherProject_IsLeftBehind`.
  `MoveFileSetTests` (real manager, writes): `MovableSubsetOnly_MovesSubsetAndListsLeftBehindAsync` (3 files, 1 pinned: 2 moved, 1 row with the
  pin's referencing file and type); `MovableSubsetOnly_DryRun_WritesNothingAsync`; `MovableSubsetOnly_NothingMovable_RefusesWithRowsAsync`;
  `MovableSubsetOnly_WithoutAddProjectReferences_RefusesWithRetryAsync` (exception's `RetryInputsHint.Set` has `addProjectReferences: "true"`).
- Defaults: the several-destinations and `copyAndObsolete` refusals get no test (low likelihood). If the fixture cannot build a third project
  for a visibility case, that case stays at engine level (the planner tests cover it).
- Effort: M

### Step 3 - The cycle refusal lists every blocker (M.2, behaviour-changing)
- Done: 04cdc9390
- Files: `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs` (`AnalyzeEdgesAsync` and the throw site),
  `RoslynSentinel.Tests.Tools.Basic/MoveFileSetTests.cs`.
- Depends on: Step 2 (the exception type, the rows and the retry name).
- Effect: behaviour-changing: the refusal carries every blocker as structured rows and, for pins, a `RetryInputsHint`.
- Change: `AnalyzeEdgesAsync` also returns the cyclic edges with the rows behind them (matched per M.2: a requested file counts by its
  destination project);
  the plain `InvalidArgumentException` becomes `MoveSetCycleRefusedException` per M.2. The existing prose `MoveFact` for the cyclic edge stays
  for the `addProjectReferences: false` Warning path.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Tools.Basic` filter `FullyQualifiedName~MoveFile`, `Tests.Services.Basic` filter `FullyQualifiedName~MoveFileProjectEdge`,
  `Tests.Server` filter `FullyQualifiedName~WireGolden|FullyQualifiedName~HintRendering`, ratchets.
- Tests: new `MoveFileSetTests.CycleRefusal_ListsEveryBlockerAndSubsetRetryAsync` (2 referencing files: 2 rows; the exception's
  `RetryInputsHint.Set` has `movableSubsetOnly: "true"`).
- Defaults: the own-need cycle (no retry) gets no separate test (low likelihood; concrete block reason).
- Effort: S

### Step 4 - `update` gives each file its own folder namespace (M.4, behaviour-changing)
- Done: 34221c2b5
- Files: `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs` (`ComposeNamespaceUpdateAsync`),
  `RoslynSentinel.Engines.Basic/NamespaceEdit/ChangeNamespaceEngine.cs` (`PlanMovesAsync`, `ShadowingFactsAsync`), `ChangeNamespaceRequest`
  (`Search(mode: symbol)`), `RoslynSentinel.Common/ToolEnums.cs` (`MoveFileNamespaceHandling` summary), `RoslynSentinel.Tools.Basic/WholeFileWriteTools.cs`
  (description), `RoslynSentinel.Tests.Tools.Basic/MoveFileSetTests.cs`, `RoslynSentinel.Tests.Engines.Basic/ChangeNamespaceEngineTests.cs`.
- Depends on: Step 3 (shared file).
- Effect: behaviour-changing: a set whose destination folders give different namespaces moves in one call instead of refusing.
- Change: per M.4.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Tools.Basic` filter `FullyQualifiedName~MoveFile`, `Tests.Engines.Basic` filter `FullyQualifiedName~ChangeNamespace`, ratchets.
- Tests: `MoveFileSetTests.NamespaceHandling_Update_FilesExpectingDifferentNamespaces_RefusesAsync` becomes
  `..._MovesEachToItsFolderNamespaceAsync` (two files that reference each other move to two folders; each carries its folder's namespace and
  a `using` for the other's; a caller outside the set gets both and compiles); new
  `ChangeNamespaceEngineTests.PlanAsync_SeveralTargets_ReportsShadowingForEachTarget` (the class's existing fixture); the `ChangeNamespace`
  multi-target refusal keeps working (existing tests).
- Defaults: none beyond Execution rules.
- Effort: M

### Step 5 - Schema budget, goldens, docs, live acceptance and the 6c/6d probe records
- Files: `RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs`, `RoslynSentinel.Tests.Harness/ToolSurfaceGolden/*`,
  `docs/known-long-message-pins.txt`, `docs/current/references/reference_splitting_functionality_out_of_common.md` (move route: the subset
  mode), `docs/current/plans/plan_common_phase6c_hub_families_move.md` and `plan_common_phase6d_delivery_move.md` (probe records only),
  `docs/current/INBOX.md` (append).
- Depends on: Steps 2-4.
- Effect: text-neutral.
- Change: measure the claude-lean totals; raise both budgets per M.5 if over; regenerate the tool-surface golden the way its test file's
  header states; update the reference. Live acceptance (after commit and a restart), all `dryRun: true`, `movableSubsetOnly: true`,
  `addProjectReferences: true`, `namespaceHandling: "update"`: (a) the 8 `Common/LineEndings` files except `IEolResolver.cs` to
  `RoslynSentinel.Engines.Core/LineEndings/` report `EolUtilities.cs` left behind with a blocker in `RoslynSentinel.Common/Snippets/DiffEngine.cs`;
  (b) the 6c hub files, one call per destination project named in the 6c Decision log (6c.12), and (c) the 6d delivery files, one call per
  destination project in the 6d Decision log (`Tools.Core` for 6d.3's files, `Server.Advanced/Delivery/` for the rest): record per call the
  moved and left-behind counts and the left-behind files with their blocker kinds as a dated probe record at the end of each plan (no other
  edit to those plans). One INBOX line pointing at the 2026-12-22 20:47 MoveFile refusal line as fixed.
- Done when: dispatcher: `RunTest` `Tests.Server` filter `FullyQualifiedName~ClaudeLeanSchemaBudget|FullyQualifiedName~ToolSurfaceGolden`,
  `Tests.Harness` golden tests, ratchets; (a) reports as stated; (b) and (c) recorded.
- Defaults: a dry run (b) or (c) that refuses records the refusal rows instead; the file lists for (b) and (c) are built from the plans'
  folders (`Search(mode: text)` or the folder listing), not by hand.
- Effort: S

## Test table

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `MoveSetEdgeAnalyzerTests.Analyze_TwoReferencingFilesAndOneRequestedReferrer_RecordsEveryReference` | engine | rows in both directions, requested referrers flagged | existing analyzer fixture | row count, paths, flags | green |
| `MoveSetSubsetPlannerTests` (4) | engine | fixed point, visibility pin, own-need drop, internal access | in-memory input | moved and left-behind sets, blocker kinds | green |
| `MoveFileSetTests.MovableSubsetOnly_*Async` (4) | tool | subset move, dry run, empty subset, flag combination refusal | real manager (writes) | moved files on disk, `LeftBehind` rows, error code, `RetryInputsHint` | green |
| `MoveFileSetTests.CycleRefusal_ListsEveryBlockerAndSubsetRetryAsync` | tool | refusal rows and retry | real manager | rows, `RetryInputsHint.Set` | green |
| `MoveFileSetTests.NamespaceHandling_Update_..._MovesEachToItsFolderNamespaceAsync` | tool | per-file namespaces, cross references | real manager | namespaces, usings, caller compiles | green |
| `ChangeNamespaceEngineTests.PlanAsync_SeveralTargets_ReportsShadowingForEachTarget` | engine | shadowing per target | existing engine fixture | facts per target | green |
| `ClaudeLeanSchemaBudgetTests` | server | schema size | report | totals <= budgets | green after the raise |

## Out of scope

See "Original intent", non-goals. Also: the `ChangeNamespace` `mappings` form (TODO.md); typed facts for the existing prose `MoveFact`
findings; layering checks for plain-mode (non-subset) calls; several destination projects in one subset call (refused; one call each).

## Risks and open decisions

None open. Settled after rounds 1-2: the layering hole and uniqueness (M.3: one destination project, fixed `Sees(D)`/`Cyclic(D)` sets),
row data in both directions (M.1), the throw-site route and pin/own-need split (M.2), record equality (M.1), names, constants and DTOs (M.1-M.3,
M.6), the retry route and its size (`RetryInputsHint`), budgets (M.5), wire changes (M.7). Residual risk: the cost of one analysis pass over a
large set (about 120 files, 49 projects) is unmeasured; Step 5's dry runs (b) and (c) measure it.

## Readiness rounds

- Round 1 (2026-12-22, explore-tier2 sonnet): not ready; findings 1, 3, 5, 6, 10, 11, 12 and the MoveFile parts of 8 and 14 folded into M.1-M.8.
- Round 2 (2026-12-22): not ready; N1 (uniqueness with several destinations), N2 (visibility definition), N3 (own-need rows), N4 (plumbing),
  N5 (hint route, counts, NEW-DTO lines) folded into M.1-M.3, M.6 and Steps 1-5.
- Round 3 (2026-12-22): ready after three text fixes, applied: the `copyAndObsolete` retry sets `namespaceHandling` (M.3); row-to-edge
  matching by post-move project (M.2, Step 3); the subset retry only for one source and one destination project (M.2).
