# Plan: TypeConsumers and SuggestTypePlacement - project-level consumer and placement tools

**Status:** IMPLEMENTED 2026-11-30. Steps 1-20 done; Step 19 live acceptance EXPLAINED (94.0 percent reproduced, cold 44.5 s, warm 20.0 s; walker retargeting bug fixed in ddabfa65); Step 20 compile check of the first slice COMPILES; full tests 0 failures.

## Problem
Architecture cleanup asks "which types declared in project X can move to a lower-visibility project?".
Today that needs one reference query per type plus manual grouping. A manual audit of 316 Common DTOs cost
68 tool calls, about 14 minutes and about 260k tokens, and the result was heuristic. Source and evidence:
[proposal_type_consumers_placement_tool.md](../../proposals/closed/proposal_type_consumers_placement_tool.md).

Goal: one read-only MCP call (`TypeConsumers`) returns, for a declaring project, every named type with where
it can live (`Placement` plus the narrowest projects every consumer sees, from the real `ProjectReference`
graph), summarised by placement and pageable per type. A second call (`SuggestTypePlacement`) answers the
same question for a list of projects without scanning code.

Non-goals: moving types (stays `MoveType`/`MoveFile`; batch moves are the second plan
`plan_batch_type_moves`); listing reference sites; wire-sensitivity flags; reflection or by-name use;
downward moves.

"It worked" (D15): on `RoslynSentinel.Common` the tool, in one call, reproduces the audit table's picture
with every disagreement explained and no unexplained "moves" where the audit says "stays" (outcome classes
in Step 19); first call under the timing thresholds there.

## Decision
- 2026-11-29 Q1 "D1: two plans, TypeConsumers first": batch moves (Q18-Q25) go to a second plan,
  `plan_batch_type_moves` (designed after this one, same session). Why: batch moves do not depend on
  `TypeConsumers` design; the hand-off is a list of file paths plus a target project (Q25 stays open there).
  Evidence: grounding found `MoveFile` already moves up to 200 files across projects atomically.
- 2026-11-29 Q3 probe done (spike under `<scratch>\plan_design_type_consumers\`, own MSBuildWorkspace, one
  run, machine shared with another session, Roslyn 5.12.0): solution is `RoslynSentinel.slnx`, 27 projects
  (15 test), 1796 non-generated docs (1104 in test projects). Common declares 580 named types (554
  top-level, 26 nested), not ~316. Load 11-12 s.
  A (`FindReferencesAsync` per type, all 580): 34.0 s loop (first type 12.9 s cold; rest 21 s), p50 14 ms,
  p95 109 ms. B (one `GetSymbolInfo` pass over all identifiers, 26 projects): 65.6 s sequential, 34.1 s
  8-way parallel; tests excluded 33.9 s sequential, 12.6 s parallel.
  Agreement on explicitly named uses (with doc-comment cref trivia and implicit `new()`): 580 of 580.
  B also finds consumers A cannot: 161 (type, project) pairs via `var`, 298 in total with member access on
  returned values (type never written). Raw: `A.json`, `B_*.json`, `c_*.txt` in the spike dir.
  Caveat (review): the Step 7 walker also calls `GetTypeInfo` on receivers and invocation results and runs
  `ImplicitExtensionUses`, so it does more work than the spike's `GetSymbolInfo` pass; timings are a floor.
- 2026-11-29 Q2 "settled by investigation": `proposal_dto_ownership_role_lineage` Phase 1 is a
  reflection-based DTO catalog (role per DTO, no project-level aggregate); its Phase 3 is deferred DTO moves,
  not a lookup tool. `TypeConsumers` stays separate; neither lands first; `kinds` is a plain kind filter.
- 2026-11-29 Q26 "D2: consumer = everything that needs the type's assembly": named uses, `var`, and member
  access on values the type flows through (option c). Why: a project using `var x = Foo(); x.Prop` still
  needs `Foo`'s assembly (CS0012 after a move), so named-only gives false "can move" answers.
  Evidence: spike, 161 var-only and 298 total extra (type, project) pairs vs `FindReferencesAsync`.
- 2026-11-29 Q4 "D3: one syntax pass, new walker in Engines.Basic": one `GetSymbolInfo`/`GetTypeInfo` pass
  per document, cost independent of type count. Built on `CopyAndObsoleteCallerRewrite.CollectUsedTypes`
  (private static, `:864`) and `ImplicitExtensionUses.Collect` precedents, not `ReferenceCollector` (misses
  declared-type positions).
- 2026-11-29 Q6 "D4: typed Placement enum plus candidate list": result carries `Placement`
  (`Stays`, `Moves`, `Unused`, `TestOnly`) and `placementCandidates` (project names, usually one). A project
  sees another if it is that project or reaches it transitively; candidates are projects every consumer
  sees; the answer is the narrowest candidates (no other candidate reaches them). Why: the proposal's
  null-plus-"unused" string mixed meanings (checklist item 6) and ties must stay visible. Checked by hand
  against the real graph: {Engines.Basic, Engines.Advanced} gives Engines.Basic; {Tools.Basic,
  Tools.Advanced} gives Engines.Basic; {Tools.Basic} gives Tools.Basic; {Engines.Basic,
  Utilities.PlanStepRunner} gives Git.
- 2026-11-29 Q8 "D5: in-project propagation, no hub threshold": types are placed users-first over the
  condensation of the declaring project's type-use graph; a type's effective consumers are its external
  consumers plus the placements of in-project types that use it; a staying user pins everything it uses;
  mutually-using types are placed together. Per type: `externalConsumers`, `effectiveConsumers`,
  `pinnedBy`. Why: without it the tool says "can move" for types a staying Common type uses (audit: 170
  pinned). The walker also visits the declaring project's own documents.
- 2026-11-30 Q10 "D6: always walk tests; includeTests only affects placement": the walker visits test
  documents on every call; `includeTests` (default false) decides whether test projects count as consumers
  for placement; each type always carries `testConsumers`, so `Unused` and `TestOnly` are exact (`TestOnly`
  only when `includeTests` is false). Test projects = `TestProjectDetector` plus a caller-supplied list
  (`treatAsTestProjects`, for `Tests.Support.*`). Why: a skipped test walk would label test-only types
  `Unused` (deletion risk), and `testConsumers` tells the batch plan which test projects a move touches.
- 2026-11-30 Q28 "D10: separate graph-only tool for the project-list query": owner pick D (B now, the
  outbound-dependency `below` analysis later as an INBOX idea, written 2026-11-30). New tool
  `SuggestTypePlacement` (`ProjectPlacement` rejected: reads as the location of projects). Input: projects
  that must share a type; output: the narrowest project every listed project sees (the D4 function with
  caller-supplied consumers), no code scan; one placement-graph helper shared with `TypeConsumers`.
- 2026-11-30 Q7 "D7: drop `direction`" (a first answer B was superseded after Q28). `TypeConsumers` considers
  only the declaring project and projects that reach it; the limitation (no downward moves, outbound
  dependencies not analysed) goes in the tool description.
- 2026-11-30 Q12 "D11: one new class `TypePlacementTools` in `Tools.Basic`" holding both tools; impl
  `TypePlacementImpl` (Tools.Basic); walker, planner and graph helper in `Engines.Basic` (not in the
  over-1500-line files). New `[McpServerToolType]` class: needs a `ToolClassRegistry` row, a
  `ClaudeLeanOnDemandToolClasses` entry and a fresh chat session.
- 2026-11-30 Q29 "D12: toolset `projectAdmin`": add both names to `ToolsetCatalog.ToolsBySet`, its summary and
  the `McpToolsetControl` description (+37 characters, verified: ", TypeConsumers, SuggestTypePlacement").
  Premise (hypothesis): `explore-tier1`/`explore-tier2` cannot enable a gated tool (neither lists
  `McpToolsetControl`, verified); Step 17 adds the two tool names to the explore-tier2 allow-list.
- 2026-11-30 Q30 "D13: name `SuggestTypePlacement`" (as recommended; `TypeConsumers` unchanged).
- 2026-11-30 Q13 "D14: wire-sensitivity flags out of v1": a separate check covers wire safety (the batch
  plan's dry run, schema and doc-freshness tests). Why: the audit's wire flags are lexical, and a partial
  flag risks a caller trusting a type as safe.
- 2026-11-30 Q5 "D15: acceptance = real-Common diff against the audit table plus synthetic-fixture unit
  tests; compile check later": outcome classes in Step 19. The compile-based check (Step 20) is optional and
  last. Baseline: the audit table (315 rows) assumed at HEAD `25b00292` (hypothesis, the table has no hash;
  review found one Common commit since, a comment fix `def220c5`); only types present in both are compared.
- 2026-11-30 Q11 "D8: grouping by placement, no `groupBy` parameter" - shape reopened by D16.
- 2026-11-30 Q9 "D9: `connectedGroups` out of v1": D5 already places mutually-using types in one
  placement group, and `MoveSetPlanner` (`Engines.Basic/MoveSetPlanner.cs`, static class) clusters mutual
  references when `MoveFile` runs.
- 2026-11-30 Q33 "D16: summary groups plus a flat paged `Types` list" (reopens the D8 shape only; intent
  unchanged: callers read "what moves where"). `TypeConsumersResult.Groups` is a small summary (placement,
  candidates, type count); `Types` is a flat list of `TypePlacement` rows, each carrying its placement and
  candidates, marked `[ResultRecords]` so it is the paging unit. Why (review, `reference_tool_response_pipeline.md`
  lines 75-80, 108): the only array directly under the result is the paging unit, and a nested ~170-type
  `Stays` group (about 76 KB, estimate at 450 characters per row, unmeasured) would go out whole and unpaged.
- 2026-11-30 Q34 "D17: reproduced-rate is an investigate trigger at 70%": Step 19 reports the share of the
  audit's 133 `Moves` rows (Tools.Basic 42, Engines.Basic 36, Engines.Advanced 28, Tools.Advanced 23,
  Server.Advanced 3, Tools.Experimental 1) where the tool also says `Moves` to the same single project.
  Below 70%, trace the 10 largest disagreement causes before closing. Adjudicate all tool-pins-more rows by
  reading code if there are 40 or fewer, otherwise 40 (every k-th by sorted name). 70% and 40 are owner-set
  heuristics with no measured source.
- 2026-11-30 Q35 "D18: shared multi-project test builder as enabling Step 3a": add
  `TestSolutionBuilder.CreateSolution(...)` plus a spec record to `RoslynSentinel.Tests`; Steps 8, 10 and 15
  use it. Migrating the existing private copies (`MoveSetEdgeAnalyzerTests`, `FindReferencesIncludeTestsTests`)
  is out of scope.
- 2026-11-30 review defaults (implementer defaults Q14-Q17, Q27, Q31, Q32 and the readiness-review fixes,
  all spelled out in the steps): conservative pinning (a use with no enclosing type, a delegate user, an
  `Unused` or `TestOnly` user all pin the used type to the declaring project); planning always runs over all
  declared types and kinds, `kinds` and delegate omission filter only the output; `TypeName` is the
  namespace-qualified metadata name with arity (`KeyOf`); project names go through
  `ProjectLookup.RequireProject` (`Common/ProjectLookup.cs:26`, full project name, case-insensitive default,
  `paramName` passed as `project`/`projects`, "Did you mean" hint; a bare short name does not resolve);
  results are `SentinelCallToolResult<T, ResultError>` (typed template `GetBestInsertionPoint`,
  `SymbolRelationshipTools.cs` around line 33), so no untyped-return baseline line is needed; project
  parameters carry `[Consumes(DataTag.ProjectName)]` as in `QuerySymbolRelationshipsTool` (line 23).
- 2026-11-30 Simplicity (checklist item 7): the simplest version is a flat per-type list of consumer projects
  from `SymbolFinder` with the caller computing placement. It fails on false "can move" answers: D2 (inferred
  uses) and D5 (in-project pins) are correctness requirements. Every knob has a user: `project`; `kinds` (the
  audit was scoped by kind: 158 records, 111 enums, 39 classes, 8 structs); `includeTests`;
  `treatAsTestProjects` (`Tests.Support.*`). `SuggestTypePlacement` was the owner's request and reuses the
  graph helper at the cost of one small method.
- 2026-11-30 Readiness (plan-design): independent review clean at bbe08d9e (round 4 verdict READY; rounds 1-3
  fixed blockers A-I, N1, N2, M1, M2 and nits). Accepted without change: the Step 19 PASS/EXPLAINED overlap for
  Git rows (a grader records which rows took the explained path). Owner-approved checklist exceptions: none.

## Current design
Two read-only tools in one new class `TypePlacementTools` (`Tools.Basic`, toolset `projectAdmin`):
- `TypeConsumers(project, kinds?, includeTests?, treatAsTestProjects?)`: engine `TypeConsumersEngine`
  (`Engines.Basic`) walks every document once (`TypeUseWalker`, D2/D3), collects per declared type the
  consuming projects (production and test) and the declaring project's type-use edges, and
  `TypePlacementPlanner` places all types users-first (D5, conservative pins) using
  `PlacementGraph.Narrowest` (D4). The engine then filters rows by `kinds` and drops delegates. Result:
  `TypeConsumersResult` = `Groups` summary (`PlacementGroup`: placement, candidates, type count) plus a flat
  `[ResultRecords]` `Types` list of `TypePlacement` rows (D16).
- `SuggestTypePlacement(projects)`: `PlacementGraph.Narrowest(projects, null)`, no code scan (D10).
Left out: `direction`, `connectedGroups`, `groupBy`, wire flags, reflection/by-name uses, delegate types in the
output, downward moves, moving anything.

## Execution rules
Run mode: Batched. 19 in-run steps, five parallel pairs, three senior-sized bodies and two gate steps need
supervision; Direct would crowd the main context. Steps 19 and 20 are out-of-run.

Build gates and tests:
- One `Build`/`RunTest` at a time (dispatcher builds; lanes edit). `Build` 0 errors before every commit.
- Expected-red window, from Step 3 until the clearing step, because the class `TypePlacementTools` exists
  but is not yet registered: `ToolClassTableTests.EveryToolTypeInTheToolsAssemblies_HasARow` and
  `ToolClassRegistrationTests` (the DI half clears at Step 12, the registry half at Step 13);
  `DependencyInjectionTests.DynamicDiscovery_AllClassesWithToolAttribute_ShouldBeResolvable` (Step 12);
  `ErrorPolicyIntentTableTests.EveryDeclaredTool_HasATableEntry` (Step 14); `ArchitectureDocFreshness`
  (Step 16); the tool-surface goldens only go red at Step 13 (they depend on registered classes) and clear
  at Step 16. The reflection suites `SentinelToolFactoryParityTests`,
  `ToolHintRatchetTests` and `ToolSurfaceEmptyCollectionTests` scan every declared tool and MAY also go red
  on stubs or the placeholder description (not verified). Run only the named step tests in that window; the
  full gate runs in Step 16. Test baseline is 0 failures at close.
- A new `[McpServerToolType]` class needs a server restart and a fresh chat session before the tools are
  callable (Step 19 runs in one).
- Dog-fooding: all `.cs` edits through MCP tools; new DTOs carry the `NEW-DTO:` block in the tool call
  `reason` (blocks given in Step 1); `.md`/`.json` edits with Edit/Write.
- ASCII only in code comments, docs and commit messages. Commits: scope `listed`, `Plan:
  plan_type_consumers_tool` and `Co-Authored-By` trailers, never push.

Overlap: no plan IN PROGRESS touches these files. Draft `plan_json_toolset_definitions` would reshape
`ToolsetCatalog` (Step 13 edits it). Another session is editing other files (review saw
`WorkspaceHealthMiscImpl.cs`, `WorkspaceTools.cs`, `SurfaceAwareHintsBuildTestingTests.cs` dirty, none in this
plan's files); re-check `ListAgents` and `Git(status)` before Steps 12 and 13 and before each commit.
Baselines: the acceptance baseline is the audit table (scratch dir), pinned by "types present in both"; no
A/B steps.

Sizing (D tier limits from `.claude/implementer-tiers.json`, stricter reading: 3 files, 10 edits; S tier: 8
files, 25 call sites, 2 projects; each slice has one acceptance, `Build`):

| Step | Files | Edits | Call sites | Projects | Tier | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 3 new | 3 CreateFile | 0 | 1 | D | implementer |
| 2 | 2 new | 2 CreateFile | 0 | 1 | D | implementer |
| 3 | 2 new | 2 CreateFile | 0 | 1 | D | implementer |
| 3a | 1 | 2 | 0 | 1 | D | implementer |
| 4 | 1 | 4 bodies | 0 | 1 | D | implementer |
| 5 | 1 | 4 bodies | 0 | 1 | D | implementer-senior (algorithm) |
| 6 | 2 new | 2 CreateFile | 0 | 1 | D | test-writer |
| 7 | 1 | 4 bodies | 0 | 1 | D | implementer-senior (Roslyn semantics) |
| 8 | 1 new | 1 CreateFile | 0 | 1 | D | test-writer |
| 9 | 1 | 5 bodies | 0 | 1 | D | implementer-senior |
| 10 | 1 new | 1 CreateFile | 0 | 1 | D | test-writer |
| 11 | 2 | 6 bodies | 0 | 1 | D | implementer |
| 12 | 2 | 3 | 0 | 2 | D | implementer |
| 13 | 3 | 9 | 0 | 3 | D | implementer |
| 14 | 2 | 4 | 0 | 2 | D | implementer |
| 15 | 1 new | 1 CreateFile | 0 | 1 | D | test-writer |
| 16 | generated files | 0 | 0 | 0 | - | dispatcher (plain calls) |
| 17 | 1 (.md) | 1 | 0 | 0 | D | direct edit |
| 18 | 0 | 0 | 0 | 0 | - | dispatcher (Search) |
| 19-20 | scratch only | - | - | - | - | out-of-run |

Order and parallel pairs (disjoint files, dispatcher builds once per pair): 1, 2, 3 in order (each needs the
previous types to compile); then (4, 5), (3a, 7), (6, 9), (8, 10), (11, 12), (13, 14); then 15, 16, 17, 18.

## Steps

### Step 1 - Contract skeleton A (models, graph, planner) in Engines.Basic
- Files (new, all `RoslynSentinel.Engines.Basic/`): `TypePlacementModels.cs`, `PlacementGraph.cs`,
  `TypePlacementPlanner.cs`. One `CreateFile` per file, models first.
- Depends on: none.
- Effect: text-neutral (new types, no callers; bodies are stubs).
- Change: namespace `RoslynSentinel.Engines.Basic`; first `Search(mode: symbol)` for `Placement`,
  `PlacementGroup`, `TypePlacement`, `TypeUse`, `DeclaredTypeUsage` and rename a clashing new name (record the
  rename in the report). Final signatures (every method body `throw new NotImplementedException(); // TODO
  implement (Step 4|5)`):
  - `TypePlacementModels.cs`:
    - `[JsonConverter(typeof(JsonStringEnumConverter))] public enum Placement { Stays, Moves, Unused, TestOnly }`
    - `public sealed record TypePlacement(string TypeName, string FilePath, ListAllKind Kind, Placement
      Placement, IReadOnlyList<string> PlacementCandidates, IReadOnlyList<string> ExternalConsumers,
      IReadOnlyList<string> EffectiveConsumers, IReadOnlyList<string> PinnedBy, IReadOnlyList<string>
      TestConsumers)`
    - `public sealed record PlacementGroup(Placement Placement, IReadOnlyList<string> PlacementCandidates, int
      TypeCount)`
    - `public sealed record TypeConsumersResult(string Project, bool IncludeTests, int TypeCount,
      IReadOnlyList<PlacementGroup> Groups, [property: ResultRecords] IReadOnlyList<TypePlacement> Types)`
      (copy the `[ResultRecords]` placement from `TextSearchResult.LiteralResults`)
    - `public sealed record SuggestTypePlacementResult(IReadOnlyList<string> Projects, IReadOnlyList<string>
      PlacementCandidates)`
    - `public sealed record DeclaredTypeUsage(string TypeName, string FilePath, ListAllKind Kind,
      IReadOnlySet<string> ProductionConsumers, IReadOnlySet<string> TestConsumers, IReadOnlySet<string>
      UsedByTypes, bool UsedByUnattributedCode, bool PinsUsedTypes)` (`PinsUsedTypes` is true for types the
      tool never lists or moves in v1, i.e. delegates: their uses of other types pin those types)
    - `public sealed record TypeUse(string UsedType, string? EnclosingType)`
    - `TypeName`, `UsedType`, `EnclosingType`, `UsedByTypes` entries all hold the walker's `KeyOf` string
      (namespace-qualified metadata name with arity, e.g. `RoslynSentinel.Common.Result`1`); `FilePath` is
      the absolute path of the lexically first declaration (ordinal); other partial-type files are ignored in
      v1. `ListAllKind` is `RoslynSentinel.Common` (`ToolEnums.cs:209`).
  - `PlacementGraph.cs`: `public sealed class PlacementGraph` with `public PlacementGraph(IReadOnlyDictionary<
    string, IReadOnlySet<string>> directDependencies)`, `public static PlacementGraph FromSolution(Solution
    solution)`, `public bool Sees(string fromProject, string targetProject)`, `public IReadOnlyList<string>
    Narrowest(IReadOnlyCollection<string> consumers, string? declaringProject)`.
  - `TypePlacementPlanner.cs`: `public static class TypePlacementPlanner` with `public static
    IReadOnlyList<TypePlacement> Plan(PlacementGraph graph, string declaringProject,
    IReadOnlyList<DeclaredTypeUsage> types, bool includeTests)` and `public static IReadOnlyList<PlacementGroup>
    Summarize(IReadOnlyList<TypePlacement> rows)`.
  NEW-DTO blocks for the `reason` of the creating call (one block per type, each line at line start):
  ```
  NEW-DTO: TypeConsumersResult (Result, Engines.Basic.TypePlacement)
  Evaluated: ProjectDependencyReport - direct project names for one project, no types; ProjectFilesAndDependencies - files per project, no consumers
  Wire impact: new tool output field(s)

  NEW-DTO: PlacementGroup (Item, Engines.Basic.TypePlacement)
  Evaluated: GroupedCountSummary - counts only, no placement or candidates
  Wire impact: new tool output field(s)

  NEW-DTO: TypePlacement (Item, Engines.Basic.TypePlacement)
  Evaluated: OutlineTypeItem - declaration outline with no consumer data
  Wire impact: new tool output field(s)

  NEW-DTO: SuggestTypePlacementResult (Result, Engines.Basic.TypePlacement)
  Evaluated: ProjectDependencyReport - one project's direct dependencies, not a shared home
  Wire impact: new tool output field(s)

  NEW-DTO: DeclaredTypeUsage (Item, Engines.Basic.TypePlacement)
  Evaluated: TypePlacement - an output row, lacks the user set the planner needs
  Wire impact: none

  NEW-DTO: TypeUse (Item, Engines.Basic.TypePlacement)
  Evaluated: none fits - a walker output pair of type keys
  Wire impact: none
  ```
  (`GroupedCountSummary`, `OutlineTypeItem`, `ProjectDependencyReport` and `ProjectFilesAndDependencies` were
  verified in grounding; re-confirm each with `Search(mode: symbol)` before quoting it.)
- Done when: `Build` 0 errors.
- Defaults: a signature the implementer believes wrong is reported, not changed (RESCOPE); tie goes to the
  lower-risk reading.
- Effort: S
- Done: 5644a48f

### Step 2 - Contract skeleton B (walker, engine) in Engines.Basic
- Files (new): `RoslynSentinel.Engines.Basic/TypeUseWalker.cs`, `RoslynSentinel.Engines.Basic/TypeConsumersEngine.cs`.
- Depends on: Step 1. No pair.
- Effect: text-neutral.
- Change: `public static class TypeUseWalker` with `public static IReadOnlyList<TypeUse>
  Collect(SemanticModel model, SyntaxNode root, IAssemblySymbol declaringAssembly, CancellationToken
  cancellationToken)` and `public static string KeyOf(INamedTypeSymbol type)` (key of the top-level
  container type: namespace-qualified metadata name with arity; used by walker and engine). `public sealed
  class TypeConsumersEngine` with ctor `(IWorkspaceManager workspaceManager)` and: `public
  Task<TypeConsumersResult> AnalyzeAsync(string projectName, IReadOnlyCollection<ListAllKind>? kinds, bool
  includeTests, IReadOnlyCollection<string>? treatAsTestProjects, IProgress<EngineProgress>? progress,
  CancellationToken cancellationToken)`; `public static Task<TypeConsumersResult> AnalyzeSolutionAsync(Solution
  solution, string projectName, IReadOnlyCollection<ListAllKind>? kinds, bool includeTests,
  IReadOnlyCollection<string>? treatAsTestProjects, IProgress<EngineProgress>? progress, CancellationToken
  cancellationToken)`; `public Task<SuggestTypePlacementResult> SuggestPlacementAsync(
  IReadOnlyCollection<string> projectNames, CancellationToken cancellationToken)`; `public static
  SuggestTypePlacementResult SuggestPlacementForSolution(Solution solution, IReadOnlyCollection<string>
  projectNames)`. Also `public static readonly IReadOnlySet<ListAllKind> AllowedKinds` (class, interface,
  struct, record, enum, all), the single home of the allowed kinds (Step 3's impl validates the
  caller's `kinds` against it). Stub bodies `throw new NotImplementedException(); // TODO implement (Step 7|9)`.
- Done when: `Build` 0 errors.
- Defaults: as Step 1.
- Effort: S
- Done: 2f155650

### Step 3 - Contract skeleton C (impl and tool class) in Tools.Basic, not registered
- Files (new): `RoslynSentinel.Tools.Basic/TypePlacementImpl.cs`, `RoslynSentinel.Tools.Basic/TypePlacementTools.cs`.
- Depends on: Step 1 (result types), Step 2 (engine type, constructor parameter of the impl). No pair.
- Effect: text-neutral, but the new class makes the suites listed in Execution rules expected-red until their
  clearing steps.
- Change: the tool-class shape is `TestCategoryTaggingTools` (attributes, ctor, delegation); the TYPED return
  and error shape is `SymbolRelationshipTools.GetBestInsertionPointTool` (around line 33,
  `SentinelCallToolResult<BestInsertionResult, ResultError>`), NOT the untyped `object` return of the
  TestCategoryTagging pair. Impl: `public class TypePlacementImpl` with a ctor `(TypeConsumersEngine engine,
  IWorkspaceManager workspaceManager, ILogger ...)` (logger type as `TestCategoryTaggingImpl`), one
  `private const string` tool name per tool (`TypeConsumers`, `SuggestTypePlacement`, used to prefix errors),
  `public Task<SentinelCallToolResult<TypeConsumersResult, ResultError>> TypeConsumersAsync(string project,
  IReadOnlyList<ListAllKind>? kinds, bool includeTests, IReadOnlyList<string>? treatAsTestProjects,
  IProgress<EngineProgress>? progress, CancellationToken cancellationToken)` and `public
  Task<SentinelCallToolResult<SuggestTypePlacementResult, ResultError>> SuggestTypePlacementAsync(
  IReadOnlyList<string> projects, CancellationToken cancellationToken)`. Tool class: `[McpServerToolType]
  public class TypePlacementTools` with ctor `(TypePlacementImpl impl)` and two methods
  `TypeConsumersTool(ToolCallReason reason, [Consumes(DataTag.ProjectName)] string project, ListAllKind[]?
  kinds = null, bool includeTests = false, string[]? treatAsTestProjects = null,
  RequestContext<CallToolRequestParams>? requestParams = null, CancellationToken cancellationToken = default)`
  and `SuggestTypePlacementTool(ToolCallReason reason, string[] projects, CancellationToken cancellationToken
  = default)`, with `[McpServerTool(Name = "TypeConsumers", ReadOnly = true)]` /
  `[McpServerTool(Name = "SuggestTypePlacement", ReadOnly = true)]`, `[Produces(DataTag.Report)]`, a
  placeholder `[Description("TODO description (Step 11)")]`, `[Description(ToolParams.Reason)]` on `reason`,
  and a placeholder `[Description("TODO (Step 11)")]` on every other parameter. The progress parameter shape
  is `requestParams` before `cancellationToken` as in `RoslynSentinel.Tools.Advanced/AsyncifyTools.cs:86-87`. Impl bodies `throw new
  NotImplementedException(); // TODO implement (Step 11)`; tool bodies delegate to the impl.
  Do NOT touch `ToolClassRegistry.cs`, the DI extension files or `ToolsetCatalog.cs`.
  Add a comment on `projects` of `SuggestTypePlacementTool`: "deliberate deviation: a list parameter cannot
  carry `[Consumes(DataTag.ProjectName)]`".
- Done when: `Build` 0 errors.
- Defaults: logger type and attribute order exactly as the template; unspecified parameter names are a
  RESCOPE.
- Effort: S
- Done: 73b8a0dc

### Step 3a - Shared multi-project test solution builder (enabling)
- Files: `RoslynSentinel.Tests/TestSolutionBuilder.cs` (existing; `CreateTwoProjectSolution` at line 128).
- Depends on: none (pairs with Step 7).
- Effect: text-neutral (test infrastructure).
- Change: add, beside `CreateTwoProjectSolution`, `public sealed record TestSourceFile(string Name, string
  Content)`, `public sealed record TestProjectSpec(string Name, IReadOnlyList<string> References,
  IReadOnlyList<TestSourceFile> Files, string? AssemblyName = null)` and `public static Solution
  CreateSolution(string root, params TestProjectSpec[] projects)`, built from the body of
  `MoveSetEdgeAnalyzerTests.BuildSolution` (`RoslynSentinel.Tests.Basic/MoveSetEdgeAnalyzerTests.cs:260`:
  `AdhocWorkspace`, `ProjectInfo.Create(..., LanguageNames.CSharp)` with the shared metadata references,
  `CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)`, `FilePath` =
  `Path.Combine(root, name, name + ".csproj")`, `AddProjectReferences`, documents with absolute
  `Path.Combine(root, project, file)` paths). Use `TestSolutionBuilder`'s own private framework references
  (its class comment says they stay private); if they lack `System.Linq.dll`/`System.Collections.dll`,
  add them there. Records are test fixtures: the creating call's reason carries `DTO-EXEMPT: test fixture
  record, test project`. Existing private copies are NOT migrated (out of scope).
- Done when: `Build` 0 errors.
- Defaults: signature as written; a different shape is a RESCOPE.
- Effort: S
- Done: 11a23162

### Step 4 - PlacementGraph body
- Files: `RoslynSentinel.Engines.Basic/PlacementGraph.cs`.
- Depends on: Step 1. Pairs with: Step 5.
- Effect: text-neutral (no callers yet).
- Change: store the direct-dependency map by project name; `FromSolution` builds it from
  `solution.GetProjectDependencyGraph()` (`GetProjectsThatThisProjectDirectlyDependsOn`, names from
  `solution.GetProject(id).Name`); a workspace-free constructor is kept so tests need no solution (the
  Roslyn transitive API is not used directly for that reason). `Sees(from, target)` is true when `from ==
  target` or `target` is reachable over transitive dependencies (memoised closure). `Narrowest(consumers,
  declaringProject)`: empty `consumers` returns empty; candidates are all known projects every consumer
  `Sees`; when `declaringProject` is non-null, keep only the declaring project and projects that `Sees(project,
  declaring)`; result is the candidates that no OTHER candidate `Sees`, sorted `StringComparer.Ordinal`
  (`MoveSetEdgeAnalyzer.Reaches` is private and not reused). Transitive visibility assumption already
  checked 2026-11-30: no `ProjectReference` in any csproj carries `PrivateAssets`, `ExcludeAssets` or
  `ReferenceOutputAssembly`.
- Done when: `Build` 0 errors.
- Defaults: unknown project name in `consumers` is ignored for `Sees` (the engine validates names); output
  order always ordinal.
- Effort: S
- Done: 8214d148

### Step 5 - TypePlacementPlanner body
- Files: `RoslynSentinel.Engines.Basic/TypePlacementPlanner.cs`.
- Depends on: Step 1. Pairs with: Step 4.
- Effect: text-neutral.
- Change: pure function, no Roslyn types. Algorithm (D5, D16): (1) edge `user -> used` for every
  `UsedByTypes` entry (ignore self-edges and names that are not in `types`); (2) condense strongly connected
  components (Tarjan) and process components users before used (Tarjan emits used types first, so reverse
  its emission order); (3) consumer set `C` of a component = union of members' `ProductionConsumers`, plus
  `TestConsumers` when `includeTests`, plus the declaring project when any member has
  `UsedByUnattributedCode`, plus, for each already-placed user component OUTSIDE the component itself: the
  declaring project (and the user's names added to `PinnedBy`) when the user's placement is `Stays`,
  `Unused` or `TestOnly`, or when the user has `PinsUsedTypes` (whatever its own placement), or each of the
  user's candidates when it is `Moves` and does not pin (members of one cycle never list each other in
  `PinnedBy`); (4) no production consumers, no users and no
  `UsedByUnattributedCode`: if `TestConsumers` is non-empty and `!includeTests` => `TestOnly` with empty
  candidates; if both are empty => `Unused` with empty candidates; (5) otherwise `candidates =
  graph.Narrowest(C, declaringProject)`; `Stays` when the candidates equal `[declaringProject]`, else `Moves`
  (candidates are empty only when `C` is empty, handled in (4)); members of one component share placement and
  candidates; (6) per row: `ExternalConsumers` = production set (ordinal), `EffectiveConsumers` = `C`
  (ordinal; contains the declaring project when pinned, which with an empty `PinnedBy` means an unattributed
  use), `PinnedBy` (the users added to it in (3): direct in-project users outside the component whose placement is
  `Stays`, `Unused` or `TestOnly`, or that have `PinsUsedTypes`; ordinal),
  `TestConsumers` (ordinal), `PlacementCandidates`; (7) rows sorted by placement order `Moves`, `Stays`,
  `Unused`, `TestOnly`, then candidates joined (ordinal), then `TypeName` (ordinal). `Summarize` groups rows by
  (`Placement`, candidates) in the same order with `TypeCount`.
- Done when: `Build` 0 errors.
- Defaults: a cycle member counts as a user of the others only for pinning; ties go to the lower-risk reading
  (`Stays`).
- Effort: M
- Done: 04a6854f. Note: a cycle member's `PinnedBy` can list users of a sibling member (EffectiveConsumers and PinnedBy are shared per component); Step 6 `CycleWithStayingUser_AllMembersStay` must match that.

### Step 6 - Tests for graph and planner
- Files (new, `RoslynSentinel.Tests.Basic/`): `PlacementGraphTests.cs`, `TypePlacementPlannerTests.cs`.
- Depends on: Steps 4, 5. Pairs with: Step 9.
- Effect: text-neutral (tests).
- Change: fixture = hand-built project-name dictionary, no workspace. Copy the edges for `Common`, `Git`,
  `Engines.Core`, `Engines.Basic`, `Engines.Advanced`, `Tools.Basic`, `Tools.Advanced`, `AgentLoop`,
  `Utilities.PlanStepRunner` from `docs/generated/architecture_projects.md` and note the source in a
  comment. `PlacementGraphTests`: `Narrowest_ConsumersByCase_ReturnsExpectedCandidates` ([TestCase]:
  {Engines.Basic, Engines.Advanced} gives [Engines.Basic]; {Tools.Basic, Tools.Advanced} gives
  [Engines.Basic]; {Tools.Basic} gives [Tools.Basic]; {Engines.Basic, Utilities.PlanStepRunner} gives
  [Git], each with declaring `Common`), `Narrowest_SiblingDiamond_ReturnsBothInOrdinalOrder`,
  `Narrowest_NoConsumers_ReturnsEmpty`, `Narrowest_WithDeclaringProject_ExcludesProjectsThatDoNotReachIt`
  (declaring `Engines.Basic`, consumers {Tools.Basic, Tools.Advanced} gives [Engines.Basic], not
  Engines.Core), `Sees_IsReflexiveAndTransitive`. `TypePlacementPlannerTests` (types built as
  `DeclaredTypeUsage`): `UsedByStayingType_IsPinnedAndReportsPinnedBy`,
  `UsedByMovingType_InheritsUsersPlacement`, `MutuallyUsingTypes_ShareOnePlacement`,
  `HubWithManyConsumersAndCommonUser_Stays`, `NoConsumers_IsUnused`,
  `OnlyTestConsumers_IsTestOnly_WhenIncludeTestsFalse`, `IncludeTests_TestProjectsCountAsConsumers`,
  `ConsumersSharingNoProjectAboveDeclaring_Stays_WithEmptyPinnedBy`,
  `UnusedUser_PinsUsedType`, `TestOnlyUser_PinsUsedType`, `UnattributedUse_PinsUsedType_WithEmptyPinnedBy`,
  `PinningUser_PinsUsedTypeEvenWhenItsOwnPlacementIsMoves`, `CycleWithStayingUser_AllMembersStay`,
  `Plan_ReportsExternalAndEffectiveConsumers`, `Summarize_GroupsRowsByPlacementAndCandidates_InStableOrder`.
  Assert structured fields only (lists, enum, counts); candidates as ordinal-ordered lists.
- Done when: `RunTest` of the two classes passes.
- Defaults: new tests only in these files; no text asserts; a failing test points at the body step, not at
  the test (report, do not weaken).
- Effort: S
- Done: 0eaa929f (23 tests green). Note: `CycleWithStayingUser_AllMembersStay` asserts the real planner behaviour (cycle member PinnedBy lists a sibling's user), same as the plan body text (6).

### Step 7 - TypeUseWalker body
- Files: `RoslynSentinel.Engines.Basic/TypeUseWalker.cs`.
- Depends on: Step 2. Pairs with: Step 3a.
- Effect: text-neutral.
- Change: one pass over `root.DescendantNodes(descendIntoTrivia: true)`. Record a use of a type declared in
  `declaringAssembly` (compare with `SymbolEqualityComparer.Default`) for: every `SimpleNameSyntax` whose
  `GetSymbolInfo` (fall back to `CandidateSymbols`) is a type, or a member/constructor (use
  `ContainingType`), or a local/parameter/field/property/event (also use its `Type`), which covers named
  uses, `var` and attribute constructors; every `ExpressionSyntax` that is a member-access receiver or
  invocation result (`GetTypeInfo(expr).Type`), which covers member access on returned values;
  `ImplicitObjectCreationExpression` (`GetTypeInfo`); doc-comment `cref` names (via trivia descent); and
  `ImplicitExtensionUses.Collect(root, model, ct)`. Unwrap arrays, pointers, nullable and generic
  constructions (`OriginalDefinition` plus type arguments, recursively); a nested type counts as its
  top-level container (`KeyOf`). `EnclosingType` = `KeyOf` of the top-level type declaration (class, struct,
  record, interface, enum or delegate) containing the node, null for none (top-level statements, assembly
  attributes); skip a use whose used key equals its enclosing key. `ThrowIfCancellationRequested` once per
  node batch.
- Done when: `Build` 0 errors.
- Defaults: unresolved symbols are skipped silently; no per-site list is kept (sites are never listed).
- Effort: M
- Done: 8b989397. Beyond the plan: `ImplicitExtensionUses.Collect` runs once per outermost type declaration and once per global statement (null enclosing type); compiler-generated types skipped; alias symbols resolved to targets; `a?.b` receivers treated like member-access receivers.

### Step 8 - Walker tests
- Files (new): `RoslynSentinel.Tests.Basic/TypeUseWalkerTests.cs`.
- Depends on: Steps 7, 3a. Pairs with: Step 10.
- Effect: text-neutral.
- Change: in-memory solutions from `TestSolutionBuilder.CreateSolution` (Step 3a). Tests:
  `NamedUse_IsRecorded`, `VarOnlyUse_IsRecorded`, `MemberAccessOnReturnedValue_IsRecorded`,
  `ImplicitObjectCreation_IsRecorded`, `DocCommentCref_IsRecorded`, `ExtensionMethodOwner_IsRecorded`,
  `NestedType_IsFoldedIntoContainer`, `UseInDeclaringProject_IsAttributedToEnclosingTopLevelType`,
  `SelfUse_IsNotRecorded`, `AssemblyAttributeUse_HasNullEnclosingType`. Each asserts the
  `TypeUse.UsedType`/`EnclosingType` fields.
- Done when: `RunTest` of the class passes.
- Defaults: as Step 6.
- Effort: S
- Done: 88b086eb (10 tests green).

### Step 9 - TypeConsumersEngine body
- Files: `RoslynSentinel.Engines.Basic/TypeConsumersEngine.cs`.
- Depends on: Steps 4, 5, 7. Pairs with: Step 6.
- Effect: text-neutral (not registered).
- Change: `AnalyzeAsync` gets the solution with `_workspaceManager.GetSolutionAsync(ReadSource.Committed,
  cancellationToken)` and calls `AnalyzeSolutionAsync`. `AnalyzeSolutionAsync`: `ProjectLookup.RequireProject(
  solution, projectName, paramName: "project")` (throws `ToolNotFoundException`; a duplicate project name
  throws `ToolAmbiguousMatchException`, left to the impl's error mapper); declared types = ALL named types of
  the declaring compilation, top-level only (nested folded in), every kind including delegates, `Kind` from
  the symbol (record struct and record class map to `ListAllKind.record`; delegates carry `ListAllKind.all`
  as a placeholder and are dropped by symbol identity, never listed); `treatAsTestProjects` names validated with `RequireProject`; test projects =
  `TestProjectDetector.IsTestProject(project)` or named; per C# project one `GetCompilationAsync`; per
  non-generated document `compilation.GetSemanticModel(tree)` and `TypeUseWalker.Collect`, run with
  `Parallel.ForEachAsync` at `MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8)` (spike used
  8-way); uses from the declaring project become `UsedByTypes` edges (user = `EnclosingType`, used =
  `UsedType`) or `UsedByUnattributedCode` when `EnclosingType` is null; uses from other projects become
  production or test consumer names (project `Name`); build `DeclaredTypeUsage` for every declared type
  (`PinsUsedTypes` = true for delegates), call
  `PlacementGraph.FromSolution` + `TypePlacementPlanner.Plan` over ALL types, then drop rows for delegates and
  rows whose `Kind` is not in `kinds` (null or `all` = every listed kind), call `Summarize` on the remaining
  rows and fill `TypeConsumersResult` (`TypeCount` = rows kept). Add a private static `IsGeneratedPath` that
  copies the suffix rules of `TestCategoryTaggingEngine.IsGeneratedPath` (`:820`, private there) with a
  `// TODO consolidate with TestCategoryTaggingEngine.IsGeneratedPath` comment and an INBOX line. Progress:
  `progress?.Report(new EngineProgress(...))` after each project's documents. `OperationCanceledException` is
  rethrown. `SuggestPlacementForSolution`: resolve each name with `RequireProject(..., paramName:
  "projects")`, `PlacementGraph.FromSolution(solution).Narrowest(names, null)`, result `Projects` = resolved
  full names sorted ordinal (duplicates collapsed).
- Done when: `Build` 0 errors.
- Defaults: parallelism cap 8 (source: spike); consumer name is `project.Name`; documents shared by several
  projects count once per project; planning over all kinds is mandatory (a kinds filter must never remove a
  pinning user).
- Effort: M
- Done: 1b2cb602. Beyond the plan: implicitly declared and source-less types are skipped as declared types; a same-named multi-target twin of the declaring project is not scanned; the declaring project never counts as a test consumer; empty `kinds` = all kinds; null declaring compilation throws ToolPreconditionException. IsGeneratedPath has three private copies (INBOX line added).

### Step 10 - Engine tests
- Files (new): `RoslynSentinel.Tests.Basic/TypeConsumersEngineTests.cs`.
- Depends on: Steps 9, 3a. Pairs with: Step 8.
- Effect: text-neutral.
- Change: solutions from `TestSolutionBuilder.CreateSolution` (projects Common, A, B, T; T is a test project
  via `treatAsTestProjects` because in-memory projects have no csproj for `TestProjectDetector`). Tests:
  `Analyze_MultiProjectSolution_PlacesTypesByConsumers` (leaf used by A only => `Moves [A]`; var-only
  consumer B counts; a type used by a staying Common type => `Stays` with `PinnedBy`; a type used by a moving
  type inherits its placement; mutual pair shares one placement; hub used by A, B and Common plumbing =>
  `Stays`), `Analyze_ReportsExternalAndEffectiveConsumers`,
  `Analyze_TypeWithOnlyTestConsumer_IsTestOnly_AndCarriesTestConsumers`,
  `Analyze_IncludeTests_TestProjectCountsAsConsumer`, `Analyze_UnusedType_IsUnused`,
  `Analyze_KindsFilter_LimitsTypes`, `Analyze_KindsFilter_DoesNotRemovePinsFromFilteredOutKinds` (a record used
  only by a staying class, `kinds: [record]` => the record is still `Stays`),
  `Analyze_DelegateUser_PinsUsedType` (the delegate has a consumer in project A, so its own placement is
  `Moves`; the type it uses must still be `Stays`, and no delegate row appears in `Types`; the delegate-in-cycle
  edge case is not tested), `Analyze_UnattributedUse_PinsUsedType`,
  `Analyze_RecordStruct_MapsToRecordKind`, `Analyze_TreatAsTestProjects_ReclassifiesProject`,
  `Analyze_NestedType_ConsumersFoldedIntoContainer`, `Analyze_UnknownProject_ThrowsToolNotFound` (asserts
  exception type and `MissingTargetName`), `SuggestPlacementForSolution_TwoProjectsReferencingShared_
  ReturnsShared`. Asserts: result `Groups`, `Types` rows, `Placement`, candidates.
- Done when: `RunTest` of the class passes.
- Defaults: as Step 6.
- Effort: S
- Done: 0e745fc4, fixture fix cb4c6114 (14 tests green; one test fixture bug, not a body bug).

### Step 11 - Impl and tool bodies
- Files: `RoslynSentinel.Tools.Basic/TypePlacementImpl.cs`, `RoslynSentinel.Tools.Basic/TypePlacementTools.cs`.
- Depends on: Step 9. Pairs with: Step 12.
- Effect: text-neutral until registration (Step 13), then behaviour-changing (two new tools).
- Change: impl follows the error mapping of `TestCategoryTaggingImpl` and the typed return of
  `GetBestInsertionPointTool`: `catch (OperationCanceledException) { throw; }`, `catch (Exception ex)` ->
  `ToolErrorMapper.ToResultError(ex, _workspaceManager, ToolName)`, success via
  `new SentinelCallToolResult<T, ResultError>`; empty `projects` -> `InvalidArgument`; `kinds` containing
  members other than class, interface, struct, record, enum or all -> `InvalidArgument` (the allowed set is
  one `public static readonly` collection `TypeConsumersEngine.AllowedKinds`, added to the Step 2 skeleton,
  used by the impl for validation and by the engine for filtering); `ToolNotFoundException`
  and `ToolAmbiguousMatchException` from the engine pass through the mapper. Progress via the
  `RoslynSentinel.Tools.Advanced/AsyncifyTools.cs:86-87` pattern (`requestParams` plus `McpProgressAdapter.ToEngineProgress()`).
  Tool descriptions (facts and options only; target about 1500 characters or less, an owner-set heuristic no
  test enforces; on-demand tools are outside the claude-lean budget), built with const-string interpolation
  from `nameof(...)` of the `Placement` and `ListAllKind` members so no value is typed twice: what a
  consumer is (named, `var` and inferred uses), the `Placement` values, that `Unused` means "no compile-time
  consumers" held in one `private const string UnusedMeaning` used in the attribute, that candidates are the
  declaring project and projects that reach it, tests are always walked and `includeTests` only changes
  placement, `treatAsTestProjects` for helper projects, delegates not listed, no downward moves, reflection
  and by-name uses not checked, the result is a `Groups` summary plus a pageable `Types` list, and the cost
  note (about 35 to 50 s on Common with tests per the spike, a floor). Parameter `[Description]`s say what
  each value does; `project` carries `[Consumes(DataTag.ProjectName)]`.
- Done when: `Build` 0 errors.
- Defaults: description wording carries no policy words ("must", "stop"); project names are full project
  names, matched case-insensitively (Q31).
- Effort: S
- Done: 3a9a0ff4. Notes: TypeConsumers description 1166 characters, SuggestTypePlacement 207; `McpProgressAdapter` is in Common (reachable); `ToolErrorMapper` and `ProgressNotificationValue` are referenced fully qualified (no using added); the `TypePlacementImpl` class summary still says "Skeleton only" (stale).

### Step 12 - DI registration
- Files: `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`,
  `RoslynSentinel.Tools.Basic/ToolServiceCollectionExtensionsBasic.cs`.
- Depends on: Steps 3, 9. Pairs with: Step 11.
- Effect: behaviour-changing only together with Step 13 (no tool is listed without a registry row).
- Change: add `services.AddSingleton<TypeConsumersEngine>();` beside `TestCategoryTaggingEngine` (`:56`);
  add `services.TryAddSingleton<TypePlacementImpl>();` in `AddRoslynSentinelToolImplsBasic` (`:42`) and the
  `TypePlacementTools` tool-class registration in `AddRoslynSentinelToolClassesBasic` beside
  `TestCategoryTaggingTools` (`:75`).
- Done when: `Build` 0 errors.
- Defaults: mirror the `TestCategoryTagging` lines exactly.
- Effort: S
- Done: af1e83ce. Note: `DependencyInjectionTests.DynamicDiscovery_...` only clears with Step 13 (the test registers classes by registry mode, so it needs the registry rows).

### Step 13 - Registry, toolset catalog and McpToolsetControl description
- Files: `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs`, `RoslynSentinel.Common/ToolsetCatalog.cs`,
  `RoslynSentinel.Tools.Basic/ToolsetControlTools.cs`.
- Depends on: Steps 3, 11. Pairs with: Step 14.
- Effect: behaviour-changing (two new tools in projectAdmin; one new mode `TypePlacement`).
- Change: `ToolClassRegistry`: add `"TypePlacementTools"` right after `"SymbolRelationshipTools"` in
  `ClaudeLeanToolClasses` (`:74`) and `ClaudeLeanOnDemandToolClasses` (`:90`); add `typeof(TypePlacementTools)`
  right after `typeof(SymbolRelationshipTools)` in `BasicToolClassTypes` (`:101`, tools/list order);
  in `ModeToToolClasses` add `"TypePlacementTools"` after `"SymbolRelationshipTools"` in `"Workspace"` (`:251`)
  and `"Claude"` (`:269`) and a new entry `["TypePlacement"] = ["TypePlacementTools"],` after
  `["SymbolRelationship"]` (`:283`). `ToolsetCatalog`: append `"TypeConsumers", "SuggestTypePlacement",` to
  the `projectAdmin` entry (`:51-57`) and ", type consumers and placement" to its summary (`:78`).
  `ToolsetControlTools.cs:27`: append `, TypeConsumers, SuggestTypePlacement` to the projectAdmin list in the
  `[Description]` (+37 characters). Common edit justification: the existing toolset catalog is the designed
  home of tool names.
- Done when: `Build` 0 errors.
- Defaults: mirror every table row that holds `SymbolRelationshipTools`; a missing table named by
  `ToolClassTableTests` output is added the same way; a name placed elsewhere is a RESCOPE.
- Effort: S
- Done: c1f7397d. Correction found in Step 16 (e4eec039): `TypePlacementTools` must NOT be in `ModeToToolClasses["Claude"]` (that mode is pinned to its pre-claude-lean set by `ClaudeLeanModeTests.Claude_Mode_StillExposesItsPreExistingToolSet`; `TestCategoryTaggingTools` is not there either). It stays in `"Workspace"`, `ClaudeLeanToolClasses`, `ClaudeLeanOnDemandToolClasses`, `BasicToolClassTypes` and the new `"TypePlacement"` mode. The "mirror every row that holds SymbolRelationshipTools" default was wrong for the `Claude` row.

### Step 14 - ErrorPolicyIntentTable and test factory
- Files: `RoslynSentinel.Common/ErrorPolicyIntentTable.cs`, `RoslynSentinel.Tests.Support.Basic/TestTools.cs`.
- Depends on: Step 3. Pairs with: Step 13.
- Effect: behaviour-changing (policy entries) / text-neutral (factory).
- Change: add `["SuggestTypePlacement"] = Fixed(L),` between `["SubAgentEval"]` and `["SummaryComment"]` and
  `["TypeConsumers"] = Fixed(L),` between `["TraceVariableLifetime"]` and `["TypedMember"]` (the table is
  ordinal-sorted; both are read-only lookups like `QuerySymbolRelationships`, `:132`); add `public static
  TypePlacementTools TypePlacementTools(IWorkspaceManager workspaceManager) =>
  ActivatorUtilities.CreateInstance<TypePlacementTools>(TestEngines.CreateProvider(workspaceManager));`
  beside `SymbolRelationshipTools` (`TestTools.cs:134-135`). `TestEngines.CreateProvider` uses the real DI
  extensions, so Step 12 covers resolution and no `TestEngines` factory is added. Common edit justification:
  the existing intent table must list every declared tool (`EveryDeclaredTool_HasATableEntry`).
- Done when: `Build` 0 errors.
- Defaults: `Fixed(L)` for both; a `TestFactoryResolveTests` failure naming the new class gets a `[TestCase]`
  beside the others (`TestFactoryResolveTests.cs:438`) in this step.
- Effort: S
- Done: 88bbe932

### Step 15 - Tool tests
- Files (new): `RoslynSentinel.Tests.Tools.Basic/TypePlacementToolsTests.cs`.
- Depends on: Steps 11, 12, 14, 3a.
- Effect: text-neutral.
- Change: `[TestFixture]` on `FakeWorkspaceManager.ReadWrite()` + `SetTestSolution(...)` with a solution from
  `TestSolutionBuilder.CreateSolution` (three projects: A, B and C referencing A), following
  `TestCategoryApplyTests.cs` in the same project. Tests: `TypeConsumers_UnknownProject_ReturnsNotFoundError`
  (error code `NotFound`), `TypeConsumers_InvalidKind_ReturnsInvalidArgument`,
  `TypeConsumers_ValidProject_ReturnsGroupsAndTypesWithPlacementEnum`,
  `SuggestTypePlacement_TwoProjectsReferencingShared_ReturnsShared`,
  `SuggestTypePlacement_UnknownProject_ReturnsNotFoundError`,
  `SuggestTypePlacement_EmptyList_ReturnsInvalidArgument`. Assert `ErrorData.Code` and typed fields, never
  wording.
- Done when: `RunTest` of the class passes.
- Defaults: as Step 6.
- Effort: S
- Done: aa2474a1 (6/6 green at 47a37b81; the property is `ErrorData.ErrorCode`, not `Code`)

### Step 16 - Generated artifacts and gates (dispatcher, plain calls)
- Files: generated only: `docs/generated/architecture_tools.md`,
  `RoslynSentinel.Tests.Harness/ToolSurfaceGolden/*.txt` and `_catalog.json` (including a new
  `mode-TypePlacement.txt`), placement baseline only if `TestPlacementRatchetTests` fails.
- Depends on: Steps 12-15.
- Effect: text-neutral (regeneration).
- Change: run `scripts/Test-ClaudeLeanSurface.ps1 -Regenerate`; run `ToolSurfaceParityTests` with
  `$env:ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` (it fails by design), then rerun green; run
  `ArchitectureDocFreshness` with `$env:ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`. Then run, one at a time:
  `ToolClassTableTests`, `ToolClassRegistrationTests`, `DependencyInjectionTests`, `McpToolsetControlTests`,
  `ErrorPolicyIntentTableTests`, `ToolSurfaceParityTests`, `ClaudeLeanSchemaBudgetTests`,
  `ClaudeLeanModeTests`, `ToolReturnShapeRatchetTests`, `SentinelToolFactoryParityTests`,
  `ToolHintRatchetTests`, `ToolSurfaceEmptyCollectionTests`, `ArchitectureDocFreshnessTests`, then the full
  solution tests. Record the measured `McpToolsetControl` schema size and the budget total from
  `.roslynsentinel/schema-sizes/claude-lean-Advanced.txt`.
- Done when: all of the above green; diff of generated files mentions only the two new tool names, the new
  `TypePlacement` mode and `TypePlacementTools` rows.
- Defaults: if `ClaudeLeanSchemaBudgetTests` is red because the +37 characters exceed the headroom (file at
  design time: total 50561, headroom 439; the test comment says 50530), raise `AdvancedTotalBudget` and
  `BasicTotalBudget` (`ClaudeLeanSchemaBudgetTests.cs:47,55`) to measured + 500 rounded up to the next 500
  (pre-authorised); a generated diff beyond the named items, or a red reflection suite not caused by the new
  tools, is a RESCOPE.
- Effort: S
- Done: e4eec039. Beyond the plan: removed `TypePlacementTools` from the `Claude` mode row (see Step 13); added `TypeConsumers` and `SuggestTypePlacement` to the on-demand exclusion list of `McpToolsetControlTests.DynamicTools_AreIdenticalToTheSameToolsRegisteredAtStartup`. Goldens regenerated in `Tests.Harness` (13 files plus `mode-TypePlacement.txt`) and in `Tests.ModelEval` (8 `eval-*` surfaces, +2 lines each: the eval arms that include Workspace tools now list the two tools); every diff is only the two names. `docs/generated` already held the tools (no diff). Measured: claude-lean-Advanced total 50804, budget 51000, headroom 196 (no budget change); `McpToolsetControl` 1578 characters. Gates: claude-lean surface script 174 pass; named suites green; full run at e4eec039: 0 failures in 13 projects (11 in the main tree, Tests.Tools.Basic 2694 and Tests.Tools.Advanced 547 in a clean worktree because a peer's uncommitted edits broke the main tree's Common build).

### Step 17 - Subagent allow-list
- Files: `.claude/agents/explore-tier2.md` (the `tools:` frontmatter line, line 4).
- Depends on: Step 13.
- Effect: text-neutral (agent definition; takes effect after restart and a fresh chat).
- Change: append `mcp__root_roslyn_sentinel_advanced_stdio__TypeConsumers` and
  `mcp__root_roslyn_sentinel_advanced_stdio__SuggestTypePlacement` to the tools list, next to the
  existing `QuerySymbolRelationships` entry.
- Done when: the line contains both names and nothing else changed (`Git(diff)`).
- Defaults: tier1 unchanged (audit-sized work is tier2); no prose added to the agent file.
- Effort: S
- Done: d34f2c1c

### Step 18 - Stub check
- Files: none.
- Depends on: Steps 11, 14, 15.
- Effect: text-neutral.
- Change: `Search(mode: text, query: "NotImplementedException")` over the seven new production files
  (`TypePlacementModels.cs`, `PlacementGraph.cs`, `TypePlacementPlanner.cs`, `TypeUseWalker.cs`,
  `TypeConsumersEngine.cs`, `TypePlacementImpl.cs`, `TypePlacementTools.cs`) and the five new test files.
- Done when: zero matches; any match fails the run.
- Defaults: none.
- Effort: S
- Done: d34f2c1c (one match was a fixture string in `TypeUseWalkerTests` nested-type test; changed to `default!`, walker tests 10/10; zero matches after).

### Step 19 - [OUT-OF-RUN] Acceptance run and live-server timing (fresh chat)
- Files: scratch only (`<scratch>\plan_design_type_consumers\accept\`, not committed).
- Depends on: Steps 1-18 committed.
- Effect: measurement only.
- Change: restart the server on committed HEAD, open a fresh chat, `McpToolsetControl(projectAdmin)`, call
  `TypeConsumers(project: "RoslynSentinel.Common", includeTests: false, treatAsTestProjects:
  ["RoslynSentinel.Tests.Support.Basic", "RoslynSentinel.Tests.Support.Advanced"])` cold, then again warm;
  page `types` through `GetLargeResult` and save the JSON and the wall times. Diff against
  `common_dto_placement_audit.md` with a throwaway script (types present in both only; added/removed types
  listed separately; UNINFORMATIVE only when more than 10% of audit rows are missing from the tool output,
  a heuristic; today one Common commit, `def220c5`, is newer than `25b00292`). Audit abbreviation mapping:
  EngBasic = RoslynSentinel.Engines.Basic, EngAdv = RoslynSentinel.Engines.Advanced, EngCore =
  RoslynSentinel.Engines.Core, ToolsBasic, ToolsAdv, ToolsExp = RoslynSentinel.Tools.Experimental, ServerAdv =
  RoslynSentinel.Server.Advanced, PlanStep = RoslynSentinel.Utilities.PlanStepRunner, Git =
  RoslynSentinel.Git, AgentLoop = RoslynSentinel.AgentLoop (the audit header omits Git and AgentLoop; rows
  use both). Also call `SuggestTypePlacement` for the four hand-checked project sets in D4/D10.
  Timing action table (thresholds owner-confirmed 2026-11-30, about 2x and 4x the spike's ~47 s, a floor
  since the walker does more work; a per-call client timeout was not checked): first call 90 s or less =>
  keep D6; 90-180 s => add an INBOX item for a fast path; over 180 s => reopen Q10 (D6).
  Outcome table. Two checks. (a) DANGEROUS-CANDIDATE (mechanical): the audit bucket is exactly `STAY-Common`
  (not `STAY-Common(Git)`, those rows are GIT-POLICY) and the tool says `Moves`; the audit's
  Common-internal-users cell holds file or folder tokens (`TS`, `Cfg`, `BatchTypes+18`), not type names, so
  each candidate is then adjudicated by reading code and counts as DANGEROUS only when unexplained.
  Adjudicate all candidates if there are 40 or fewer, otherwise 40 (every k-th by sorted name, as D17).
  (b) DANGEROUS (fully mechanical): the tool says `Moves` and some project the audit lists as consumer of
  that type does not see a returned candidate in the real graph.
  - PASS: zero unexplained DANGEROUS rows, every `STAY-Common(Git)` row (GIT-POLICY, 7 rows) is either `Moves
    [Git]` or a `Stays`/other answer whose cause is read from code (a consumer that does not see Git, for
    example `AgentLoop`, which references only Common, so `ResultStatus` correctly `Stays`; or a staying pin),
    with the count that moved to `Git` recorded, not asserted; the 4 `DELETE` and 1 `TEST-ONLY` rows match `Unused` and `TestOnly`, the audit's 10-type first slice is
    reproduced with the same targets, and the reproduced-rate (D17) is at least 70% => close.
  - EXPLAINED: as PASS but each remaining disagreement carries a cause read from code (D2 inferred use, D5
    pin), per D17 sampling => record causes in a finding and close.
  - Reproduced-rate below 70% => trace the 10 largest disagreement causes first (D17), then classify.
  - FAIL-FALSE-MOVE: any unexplained DANGEROUS row => trace to `file:line`, new fix step, no close.
  - UNINFORMATIVE: baseline drifted past the 10% rule => rerun at a checkout pinned to the audit's HEAD.
  Verdict examples: audit `Engines.Basic` with `[EngBasic, ToolsBasic]` and tool `Moves [Engines.Basic]` =>
  AGREE; audit `STAY-Common(Git)` and tool `Moves [Git]` => GIT-POLICY agree, and tool `Stays` because an `AgentLoop`
  consumer does not see Git => GIT-POLICY explained; audit `STAY-Common` with a
  Common-internal user and tool `Moves [any]` => DANGEROUS unless explained; audit `Tools.Basic` and tool
  `Stays` with `pinnedBy` or a larger consumer set => TOOL-PINS-MORE (adjudicated by reading code, not
  inferred from output, since the output has no named-versus-`var` field); audit `Tools.Basic` and tool
  `Moves [Engines.Basic]` with every audit consumer seeing it => TOOL-DIFFERENT (safe, adjudicated); a tool
  that answers `Stays` for everything fails the first-slice and reproduced-rate checks.
- Done when: outcome class, reproduced-rate and timing row recorded in the plan.
- Defaults: one cold and one warm call; an unexplained case is never closed as EXPLAINED.
- Effort: M
- Done 2026-11-30: outcome EXPLAINED, reproduced-rate 94.0 percent (125 of 133 audit Moves rows), 0 unexplained
  DANGEROUS rows, first slice 10 of 10, timing cold 44.5 s and warm 20.0 s (keep D6). The first live call exposed
  a walker bug (symbol-equality on the declaring assembly dropped every cross-project use under retargeting);
  fixed in `ddabfa65` with a regression test. Details and causes:
  `docs/current/findings/closed/finding_type_consumers_live_acceptance_retargeting_and_audit_agreement.md`.

### Step 20 - [OUT-OF-RUN, optional, last] Compile check of the first slice
- Files: scratch worktree only.
- Depends on: Step 19 PASS or EXPLAINED, and everything else landed.
- Effect: measurement only.
- Change: in a throwaway worktree under the scratch root, move the audit's 10 first-slice types to the
  targets the tool reports (`MoveFile` with `addProjectReferences`) and run `Build`; record errors.
- Done when: `Build` 0 errors on the moved slice, or the errors are recorded as findings.
- Defaults: never in the repo; outcome classes: compiles (tool placement confirmed), compile errors
  (FAIL-FALSE-MOVE, reopens Step 19).
- Effort: M
- Done 2026-11-30: COMPILES. In a scratch worktree at HEAD (removed afterwards), `MoveFile` (namespaceHandling keep,
  addProjectReferences true) moved the audit's 10 first-slice types plus two closure types to the targets TypeConsumers
  reports; full-solution `Build` (27 projects incl. tests) 0 errors, 0 warnings; no `.csproj` changed (no new reference
  was needed). The audit's slice alone is not self-contained: `OutlineItem` is used by Common's `OutlineTypeItem`,
  which is used by Common's `FileOutlineResult`; `MoveFile` refused the first two attempts with a project-cycle error
  naming the staying user, and the tool's own placements already covered the closure (`OutlineTypeItem` Moves
  [Engines.Basic], `FileOutlineResult` Moves [Tools.Basic]). Moves of a subset must therefore include the types that
  use a moved type.

## Tests (table)
| Test | Behaviour | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- |
| `PlacementGraphTests` (5) | narrowest candidates, ties, declaring restriction | name dictionary | candidate lists | lists equal the expected ordinal lists |
| `TypePlacementPlannerTests` (15) | propagation, pinning (staying, unused, test-only, unattributed users), consumer sets, summary and order | `DeclaredTypeUsage` lists | `Placement`, candidates, `PinnedBy`, consumer lists, group order | enum and list equality |
| `TypeUseWalkerTests` (10) | D2 uses, enclosing attribution | `TestSolutionBuilder.CreateSolution` (in-process) | `TypeUse` fields | recorded or not recorded as listed |
| `TypeConsumersEngineTests` (14) | end-to-end on 4 projects, kinds without losing pins, delegates, test classification, unknown project | `TestSolutionBuilder.CreateSolution` | `Groups`, `Types`, `ToolNotFoundException` type | as listed |
| `TypePlacementToolsTests` (6) | tool mapping and errors | `FakeWorkspaceManager` | `ErrorData.Code`, typed fields | codes match |
| existing: `ToolClassTableTests`, `ToolClassRegistrationTests`, `DependencyInjectionTests`, `McpToolsetControlTests`, `ErrorPolicyIntentTableTests`, `ToolSurfaceParityTests`, `ClaudeLeanSchemaBudgetTests`, `ArchitectureDocFreshnessTests` and the three reflection suites in Step 16 | registration and surface consistency | existing | existing | green after Step 16 |
No out-of-process work in run; no text asserts. Real-solution acceptance is Step 19 (out-of-run, justified: it
needs the live server and the real Common).

## Out of scope
- Moving types; batch moves (`plan_batch_type_moves`); cross-project `MoveType`.
- Listing reference sites; `connectedGroups`; `groupBy`; `direction` and downward moves (INBOX idea).
- Wire-sensitivity flags (`JsonDerivedType`, output-schema membership).
- Delegate types in the output (they still pin, Step 9). A delegate in a cycle with a normal type does not
  pin its cycle partner (pinning only comes from outside the component); untested edge case.
- A user dropped by the `kinds` filter that is a `Moves` user of a kept type is not listed in `PinnedBy`
  (only pinning users are); the kept type's candidates still account for it.
- Reflection, serializer and by-name uses; partial-type files beyond the first declaration.
- Internal-type accessibility and `InternalsVisibleTo` are not modelled: any use counts as a consumer, so a
  type used through an `InternalsVisibleTo` grant still counts; widening visibility on a move is the move
  tool's concern.
- Unit tests for progress reporting, determinism under `Parallel.ForEachAsync` (covered indirectly by the
  ordinal-sorted outputs the planner tests assert) and case-insensitive project resolution (the shared helper's
  behaviour).
- CLAUDE.md "sibling projects cannot see each other" wording (INBOX entry 2026-11-30).
- Migrating existing private multi-project test builders to `TestSolutionBuilder.CreateSolution`.
- Consolidating `TestCategoryTaggingEngine.IsGeneratedPath` with the new private copy (`// TODO` plus INBOX).

## Risks and open decisions
Open owner questions: none. Hypotheses and risks:
- Live-server timing is unmeasured: the spike used its own `MSBuildWorkspace` (one run, shared machine) and
  a lighter algorithm; Step 19 measures it and carries the action table; a client call timeout was not checked.
- Audit table has no commit hash; HEAD `25b00292` is an assumption; Step 19 compares only types present in
  both.
- Schema budget: design-time file says total 50561 / headroom 439, the test comment says 50530 / 470; the +37
  characters fit either way, Step 16 measures.
- `plan_json_toolset_definitions` (DRAFT) would reshape `ToolsetCatalog`; if it lands first, Step 13's
  catalog edit moves to its new definition format.
- Reflection suites other than those named may fail on stubs between Step 3 and Step 12 (unverified).
- Tier numbering in `implementer-tiers.json` (`"tier": 1` against a 0-based array) was read as the stricter
  limit; sizing holds under either reading.
- Subagent premise: `explore-tier2` cannot enable gated tools (neither agent lists `McpToolsetControl`,
  verified); Step 17 only adds the names, the main session still enables `projectAdmin`.
- Response size of the `Types` rows (about 450 characters each) is an estimate; Step 19 pages the real result.
- Q16 (CLAUDE.md wording) is an INBOX entry written 2026-11-30, not a step.
- Batch-move questions Q18-Q25 belong to `plan_batch_type_moves`.
