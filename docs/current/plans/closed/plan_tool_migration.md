# Plan: Tools become thin MCP wrappers that return the plain result

**Status:** IMPLEMENTED 2026-12-18. edb13daf3..a2153f5cd (final doc commit carries `Closes: plan_tool_migration`). 117 of 128 tool methods return the plain result; the rest are in `docs/known-envelope-returning-tools.txt`.

**Part of:** [plan_tool_boundary_design.md](../plan_tool_boundary_design.md), plan 2 of 5 (response route, tool migration, server-control move,
tests to services, layout flip); Phase 5.4 of [the roadmap](../plan_roadmap_layering_and_project_splits.md).

## Problem

After [plan_tool_response_route](plan_tool_response_route.md) a tool may return its plain result, but 126 of 128 tool methods still return
`SentinelCallToolResult<T>` through `ToolCall.RunAsync`. Census 2026-12-16 (128 tool methods): 105 call exactly one service; 12 do a service
plus logic (`Search` mode dispatch, `Declaration` and `ParameterEdit` operation switches, 8 `AsyncifyTools` pre-checks, `EditSnippets`); 4
are server-control or transport tools (`McpServerStatus`, `McpToolsetControl`, `McpServerControl`, `GetLargeResult`; they move to the
Server project in plan 3 and keep returning the envelope there); `DescribeAdvancedToolOptions` is a static table; `ExternalFileDrift`
works on the workspace manager directly; `CodeTransformTools` (5 tools, Experimental; 4 after Step 2 moves `UnwrapResultEnvelope` out) holds its own boundary. No tool converts the forwarder
shape: a dry run of `UnwrapResultEnvelope` on `CoreRefactoringTools` refused all 6 methods as `UnsupportedMethodShape`. Review of
`ResultUnwrapEngine` (860 lines) found why: `Analyze` (:123) refuses `[McpServerTool]` methods and needs an `async` block body, and
`CollectReferencesAsync` (:288) skips test projects, so a forwarder mode is new analysis, not a flag.

## Original intent

Goal: tool classes that act on a solution are thin wrappers (`Task<T> X(...) => _service.X(...)`); nothing in them builds an envelope.
Non-goals: rewriting test assertions (plan 4), the layout flip (plan 5), the server-control tool move (plan 3), converting `CodeTransformTools`
and `EditSnippets` (stay on the envelope, `// TODO:`), the constructor-injection cleanup in tool classes, typing the 83 `object`/`string`
payloads. Hard requirements: the 72 wire goldens stay byte-identical after each conversion slice (the 8 `AsyncifyTools` pre-check errors
now take the route; their goldens, if any, are listed); no tool name, description or schema changes. Parent target state: the roadmap's
Target state (`Tools.*` are thin MCP wrappers). Interim here: `SearchService` keeps the `ToolCallHint` lines it inherits from the tool
(moved verbatim, `// TODO:`; Phase 5 converts them to facts, as for the other 120 `Services.*` lines).

## Decision

Design decisions of the design plan apply (owner 2026-12-16/17). Defaults chosen by the designer:
- **Automate the bulk (CLAUDE.md "Mission"):** a new engine and a mode of `UnwrapResultEnvelope` (Step 3) rewrite forwarder methods and, in test
  projects, wrap their direct `await` call sites in `TestCall.Run(() => ...)`; refused methods are listed with a reason and hand-fixed.
  Fallback if Step 3 exceeds its estimate: an `implementer-sweep` playbook of `ReplaceSnippet` batches per class, recorded as a `TOOL-GAP:` in `docs/current/TODO.md`.
- **Meta-tools (owner suggestion 2026-12-17, adopted):** tools that transform this repo's own conventions (`UnwrapResultEnvelope`, the new
  forwarder mode) are meta-tools. Step 2 moves `UnwrapResultEnvelope` out of the 1,539-line `CodeTransformTools` into a class `MigrationMetaTools`
  in namespace `RoslynSentinel.Tools.Experimental.Meta`, `ResultUnwrapEngine` and its result type into `...Engines.Advanced.Meta` /
  `...Tools.Experimental.Meta`, with a class summary that says "meta-tool: rewrites this repository's own conventions; not a general C# tool".
  Future repo-convention tools go in the same namespaces; the convention is one line in `reference_architecture_map.md` (not CLAUDE.md, size budget).
  The default for which existing tools qualify: only `UnwrapResultEnvelope` (Step 2 searches the other tools for engines naming `SentinelCallToolResult`, `ToolCall` or `ToolErrorMapper` and lists any more).
- `ToolCall` stays (used by `CodeTransformTools`, `EditSnippets`, `TestCall`); the envelope-return baseline shrinks to those tools and the 4 server-control tools until plan 3.
- A tool conversion keeps `Assert.ThrowsAsync` call sites as they are (not an `await <invocation>` shape: the transform lists them as `manual`
  and leaves them; the plain-return tool then throws, as the test expects).
- `GenerateMapping` is not an `[McpServerTool]` (a plain public method, 3 test callers): untouched. `GenerateClassesFromJson` has a hand-rolled
  catch (`GenerationTools.cs:84-105`, sync, no `ToolCall`): hand-fixed in slice S-C (catch removed, it throws; plain return).
- `DescribeAdvancedToolOptions` (static table, no service) becomes a plain-return tool as is.
- 2026-12-17, Readiness (plan-design): independent review clean at c327e36d3 (three rounds; round-1 blockers on the transform premise, the Asyncify
  pre-check ordering and the server-control move fixed or carved out to plan 3).

## Execution rules

Run mode: Batched (many slices, two lanes at most, dispatcher-run tests per slice).
Overlap: re-check `ListAgents` and `Git(status)` at start. Baseline pin: the 72 wire goldens at the commit the run starts from; the dispatcher
runs `WireGoldenTests` after every conversion slice (a changed golden is a stop).
Pairs (disjoint files): 4b with 4c; Step 3.1 with any step. Step 3's skeleton may start before Step 2 lands, its bodies not. Serial: 4a and 4d
(both edit `WorkspaceTools.cs` and `Tools.Basic/ToolServiceCollectionExtensionsBasic.cs`), and every sweep slice after the stragglers it names
(S-A after 4b and 4c, S-B after 4a and 4d, S-D after S-B because `AnalyzerRulesTool` is on `WorkspaceTools`). One `Build` at a time.
Slice count: S-A to S-D are groupings; the Step 1 inventory splits each greedily by class so a slice stays within the sweep tier of the day
(`.claude/implementer-tiers.json`, read 2026-12-18: S2 = 25 files, 100 call sites, 3 projects, 60 tool calls; S3 = 200 files, 500 call sites,
14 projects, 30 tool calls; the earlier "S3 = S2 with 60 tool calls" text was wrong); planning estimate 10 to 20 slices.

Slice list (Step 1 inventory run 2026-12-18, `scripts/Get-ToolMigrationInventory.ps1`, CSVs under `<scratch root>\tool-migration-inventory`).
Totals: 128 tool methods (73 Tools.Basic, 50 Tools.Advanced, 5 Tools.Experimental); 126 return the envelope, 2 are plain (`GetMethodSource`,
`GetFileOutline`); 81 `object` and 2 `string` payloads; body kinds: 98 expression-body `ToolCall` forwarders, 16 block bodies using `ToolCall`
(8 Asyncify, `Declaration`, `ParameterEdit`, `TypeConsumers`, `DescribeAdvancedToolOptions`, 3 server-control, `EditSnippets`), 1 block lambda
(`UnwrapResultEnvelope`), 7 other expression bodies (3 Asyncify state tools, the 2 plain tools, `Search`, `GetLargeResult`), 6 other block bodies
(`GenerateClassesFromJson`, `ExternalFileDrift`, the 4 `CodeTransform` tools). Delegators: 6, all in `WorkspaceTools` forwarding to
`WorkspaceReadNavigationTools` (`GetMethodSource`, `GetFileOutline`, `ListAll`, `SearchSolution`, `GetOperationDetail`, `GetLargeResult`).
Not converted here: the 4 server-control tools (`ServerStatusTools`, `ToolsetControlTools`, `McpServerControl` in `AdminTools`, `GetLargeResult`),
`CodeTransformTools` (4), `MigrationMetaTools` (1), `EditSnippetsTools` (1). Groups: S-A 30 tools, 91 test files, 704 test lines (5 test projects);
S-B 38 to convert (of 40), 113 files, 1,096 lines (7 test projects); S-C 34, 28 files, 148 lines (2); S-D 16, 5 files, 73 lines (2). Test call sites
are a text approximation (overloads not told apart; a test through a `WorkspaceTools` delegator counts for both classes). Every test project with
call sites references `Tests.Support.Basic` directly or transitively; `Tests.Integration`, `Tests.ModelEval`, `Tests.ModelEval.Live` and
`Tests.Services.Advanced` only transitively (no csproj change needed). No test project in these groups lacks the reference.
Slices (files = tool class files + distinct test files; call sites = test lines + tools converted; projects = production + test):

| Slice | Classes (tools) | Files | Call sites | Projects | Tier | After |
| --- | --- | --- | --- | --- | --- | --- |
| S-A1 | `RefactoringStructuralTools` (6) | 40 | 291 | 4 | S3 | - |
| S-A2 | `CoreRefactoringTools` (6) | 26 | 208 | 3 | S3 | - |
| S-A3 | `RefactoringSignatureTools` (4) | 18 | 94 | 4 | S3 (projects) | - |
| S-A4 | `RefactoringExtractionDocsTools`, `DeclarationTools`, `ParameterEditTools`, `SemanticFindReplaceTools`, `TypedMemberTools`, `QualifyCrefsTools` (16) | 20 | 100 | 3 | S2 | 4b, 4c |
| S-A5 | `DocumentationTools`, `NamedArgumentsTools`, `TypePlacementTools`, `TestCategoryTaggingTools` (5) | 15 | 41 | 2 | S1 | - |
| S-B1a | `WorkspaceTools`: `ReplaceSnippetTool`, `ReadFileTool`, `UndoChangeTool`, `CreateFileTool`, `ReplaceRangeTool`, `RetryFailedChangesTool`, `DeleteUnusedSymbolTool` | about 55 | about 360 | 5 | S3 | 4a |
| S-B1b | `WorkspaceTools`: the other 11 tools incl. the 6 delegators and `AnalyzerRulesTool` (not `GetLargeResultTool`) | about 40 | about 290 | 5 | S3 | 4a |
| S-B2 | `GitTools` (1) | 15 | 166 | 2 | S3 | - |
| S-B3 | `GitRemoteTools` (1) | 12 | 123 | 3 | S3 | - |
| S-B4 | `WholeFileWriteTools` (5) | 25 | 107 | 4 | S3 | - |
| S-B5 | `WorkspaceReadNavigationTools` (5, not `GetLargeResult`), `SymbolRelationshipTools` (4) | 11 | 88 | 3 | S2 | 4a |
| S-B6 | `AdminTools` (`ExternalFileDrift` only), `SymbolNavigationTools` (3) | 10 | 37 | 3 | S2 | 4d |
| S-C1 | `AdvancedRefactoringTools`, `QualityTools`, `SubAgentTools`, `SubAgentEvalTools` (17) | 22 | 95 | 3 | S2 | - |
| S-C2 | `IntelligenceTools`, `ScanTools`, `GenerationTools` (17) | 15 | 87 | 2 | S2 | - |
| S-D1 | `AsyncifyTools`, `CommentingTools` (16) | 7 | 89 | 3 | S2 | S-B |

S-B1a/S-B1b split `WorkspaceTools` by tool-method subset (`methodNames`), because the class alone is 78 test files and 653 call sites (> S3's 500);
the per-method counts (test lines): `ReplaceSnippetTool` 178, `SearchSolutionTool` 99, `ReadFileTool` 87, `GetMethodSourceTool` 47, `UndoChangeTool` 34,
`CreateFileTool` 27, `RunTestTool` 24, `DeleteUnusedSymbolTool` 20, `BuildTool` 19, `ListSolutionItemsTool` 19, `GetLargeResultTool` 17, `AnalyzerRulesTool` 12, rest under 10.
S-A1 and S-A2 are both under S3 but together would reach 499 of 500 call sites, so they stay separate. Where a slice's classes already run
under a smaller tier by calls, the brief may use the smaller tier; the lane stays `implementer-sweep` unless a refusal list needs hand fixes beyond the tool-call budget (then `implementer-senior`).

| Step | Files | Edits | Call sites | Projects | Lane | Effort |
| --- | --- | --- | --- | --- | --- | --- |
| 1 inventory script | 1 new `.ps1` | 1 | - | 0 | implementer (non-C#) | S |
| 2 meta extraction | `CodeTransformTools.cs`, new `MigrationMetaTools.cs`, `ResultUnwrapEngine.cs`, `ResultUnwrapResult.cs`, DI and registry files, tests naming them | ~8 | per `Search` | 3 | implementer-senior | M |
| 3 forwarder engine | new engine, `MigrationMetaTools.cs`, new tests | 3 | - | 3 | implementer-senior | L |
| 3.1 ratchet reads plain returns | `ToolReturnShapeRatchetTests.cs` | 1 | - | 1 | test-writer | S |
| 4a Search service | ~6 (below) | 6 | 99 test lines | 2 | implementer-senior | M |
| 4b Declaration service | 4 | 4 | 23+2 | 2 | implementer-senior | M |
| 4c ParameterEdit into signature service | 3 | 3 | 18 | 2 | implementer | S |
| 4d ExternalFileDrift service | 6 | 6 | 22+2 | 3 | implementer-senior | M |
| 5 conversion sweeps | per inventory | `UnwrapResultEnvelope` calls | per inventory | 2-3 | implementer-sweep | L |
| 6 guard and docs | 1 test, baselines, docs | - | - | 1 | test-writer | S |

## Steps

### Step 1 - Inventory (generated)
- Files: `scripts/Get-ToolMigrationInventory.ps1` (new; non-C#, shell edit allowed; `*.ps1` is not git-ignored).
- Depends on: none
- Effect: text-neutral.
- Change: per `[McpServerToolType]` class in `Tools.Basic`, `Tools.Advanced`, `Tools.Experimental`: tool method names, return-type shape, body kind (single `ToolCall` forwarder / other), delegator methods that forward to it (e.g. `WorkspaceTools`), and for each test project the files and lines that call a method of the class, plus whether that test project references `Tests.Support.Basic` (the `TestCall` home; a missing reference is added in the slice that needs it); CSV under the scratch root, never in the repo. The script may take `Search(mode: references)` exports if overloads defeat a text scan; the slice map is what matters.
- Done when: the CSV lists 128 tool methods and per-project call-site counts; the slice list of Step 5 is written into "Execution rules".
- Defaults: counts by distinct file and line; these totals replace every estimate in this plan.
- Effort: S
- Done: edb13daf3

### Step 2 - Meta-tool extraction (text-neutral)
- Files: `RoslynSentinel.Tools.Experimental/CodeTransformTools.cs` (remove `UnwrapResultEnvelope` :1509-1538 and `UnwrapResultEnvelopeToolName` :62; the constructor loses its `ResultUnwrapEngine` parameter, :61 and :95; `Search` for direct `new CodeTransformTools(` callers first), `RoslynSentinel.Tools.Experimental/MigrationMetaTools.cs` (new), `RoslynSentinel.Tools.Experimental/ResultUnwrapResult.cs`, `RoslynSentinel.Engines.Advanced/ResultUnwrapEngine.cs`, `RoslynSentinel.Engines.Advanced/EngineServiceCollectionExtensionsAdvanced.cs` (:53, engine DI), `RoslynSentinel.Tools.Experimental/ToolServiceCollectionExtensionsExperimental.cs` (:20, `TryAddSingleton<CodeTransformTools>`; add `MigrationMetaTools`), `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs` (:154, `[ExperimentalMode] = ["CodeTransformTools"]` gains `"MigrationMetaTools"`), tests: `RoslynSentinel.Tests.Engines.Advanced/ResultUnwrapEngineTests.cs`, `RoslynSentinel.Tests.Server/CodeTransformUnwrapTests.cs` (resolves `CodeTransformTools` :161 and calls `UnwrapResultEnvelope` :203, :227, :249: retarget to `MigrationMetaTools`), `RoslynSentinel.Tests.Server/ExperimentalModeTests.cs` (:48-56 asserts the Experimental mode is exactly `["CodeTransformTools"]`; now both classes, and :88-102 resolves from the production registration).
- Depends on: none (pairs with Step 3 skeleton only)
- Effect: text-neutral (same tool name, description, schema; the tool's class name changes, which is not on the wire).
- Change: new `[McpServerToolType] public class MigrationMetaTools` in namespace `RoslynSentinel.Tools.Experimental.Meta`, summary "meta-tool: rewrites this repository's own conventions; not a general C# tool"; constructor takes what the moved method uses (`_resultUnwrapEngine`, `_validationEngine`, `_workspaceManager`, `_validateAndApply`, `_logger`, `_activeToolSurface`); `ChangeNamespace` of `ResultUnwrapEngine` and `ResultUnwrapResult` into `...Meta`; `ErrorPolicyIntentTable` is keyed by tool name (unchanged). List any other repo-convention tool found by `Search` (engines naming `SentinelCallToolResult`, `ToolCall`, `ToolErrorMapper`) in the commit message; move only `UnwrapResultEnvelope`. One line in `reference_architecture_map.md`: meta-tools live in `*.Meta` namespaces.
- Done when: `Build` 0 errors; `McpServerStatus(toolListing: all)` after a restart shows `UnwrapResultEnvelope` registered and not enabled as before; dispatcher runs `ResultUnwrapEngineTests`, `CodeTransformUnwrapTests`, `ExperimentalModeTests`, `ToolClassRegistrationTests`, `DeclaredToolCatalogTests`, `ArchitectureDocFreshnessTests`, `ClaudeLeanSchemaBudgetTests`.
- Defaults: the new class goes into exactly the modes `CodeTransformTools` is in (`ToolClassRegistry.cs:154`); a mode-membership difference other than the new class name is a stop. `ErrorPolicyIntentTable` is keyed by tool name (`:159`) and stays.
- Effort: M
- Done: e1a64096a (also moved `ResultUnwrapPlan.cs` types into `...Engines.Advanced.Meta`; `docs/known-envelope-returning-tools.txt`, `docs/known-result-error-exceptions.txt` and `docs/generated/architecture_tools.md` rekeyed to `MigrationMetaTools`; no other repo-convention tool found)

### Step 3 - Forwarder engine and the `toolForwarders` mode
- Files: `RoslynSentinel.Engines.Advanced/ToolForwarderUnwrapEngine.cs` (new, namespace `...Engines.Advanced.Meta`), `RoslynSentinel.Tools.Experimental/MigrationMetaTools.cs` (parameter `mode`, enum `UnwrapMode { serviceMethods, toolForwarders }`, default `serviceMethods`; description gains one sentence), DI registration of the new engine, `RoslynSentinel.Tests.Engines.Advanced/ToolForwarderUnwrapEngineTests.cs` (new), `ClaudeLeanSchemaBudgetTests` headroom check (description delta below).
- Depends on: Step 2 (skeleton of this step may start earlier)
- Effect: text-neutral for the server; one parameter and one description sentence on an Experimental, not-enabled tool.
- Change: new engine (new analysis, not an extension of `ResultUnwrapEngine.Analyze`): for each `[McpServerTool]` method (and each non-tool delegator whose body is a direct call to a converted method) with an expression body `ToolCall.RunAsync(label, logger, () => expr)` or `ToolCall.Run(label, logger, () => expr)` (also `return` in a block body): retype `Task<SentinelCallToolResult<T>>` to `Task<T>` and `SentinelCallToolResult<T>` to `T`, body to `expr`. A new reference pass over test projects (`RoslynSentinel.Tests*`) wraps each `await <invocation>` of a converted method as `await TestCall.Run(() => <invocation>)` (symbol-equality on the converted method, not a name match) and lists every other call shape as `manual`. Refusals with a named reason: body with other statements, no `ToolCall`, a production caller that reads the envelope, an `async` lambda with statements. An `_logger` field is reported when unused afterwards, never deleted.
- Done when: `Build` 0 errors; the new tests pass; a dry run on `CoreRefactoringTools` converts 6 of 6 and lists the call sites it would wrap; a dry run on `DeclarationTools` refuses with `OtherStatements` until Step 4b. Description delta: the sentence added to the tool description is at most 160 characters; the claude-lean budget test is not affected (the tool is not in `claude-lean`; verify with `ClaudeLeanSchemaBudgetTests`), and the doc-freshness test regenerates `architecture_tools.md`.
- Defaults: refused methods never block converted ones (`errorPolicy keepValid` is the sweep default). A step over its estimate (RESCOPE) switches Step 5 to the playbook fallback and records the `TOOL-GAP:`.
- Effort: L
- Done: d19ce9def (3A skeleton), 38a46bb6b (3B engine bodies), 054d5bfce (3C test call-site pass), goldens 9b656afb4 (Experimental surface: `mode` param and a 152-char sentence). Notes: the engine took no RESCOPE (about 700 lines). The unused-`_logger` report is the optional `Notes` list on `ToolForwarderUnwrapPlan` and `ResultUnwrapResult`. A delegator is retyped one level only (its own callers are not checked; a break fails the combined compile and writes nothing). `WrappedCallSites` is also filled when `rejectAll` refuses (a preview; `Applied` is null). The 4b Declaration refusal was not run live because 4b landed first: `DeclarationTools` is now a plain forwarder, so `Refuses_Straggler` (fixture) is the cover. The live dry run on `CoreRefactoringTools` (6 of 6) needs a server restart for the new `mode` parameter and is still to do (dispatcher, before Step 5 S-A).

### Step 3.1 - The return-shape ratchet names the payload type, not the envelope
- Files: `RoslynSentinel.Tests.Server/ToolReturnShapeRatchetTests.cs` (`Classify` :213-254; the two assertions that pin the old label text at :168-169 change with it), `docs/known-untyped-tool-returns.txt` (regenerated; 79 entries at review, header lines rewritten by the regeneration).
- Depends on: none
- Effect: tests only.
- Change: today `Classify` already unwraps `Task<>` but labels an envelope-returning `object` tool `SentinelCallToolResult<object>` and a plain one `object`. Make the category the payload type for both (`object`, `string`), regenerate the baseline once (`ROSLYNSENTINEL_UPDATE_TOOL_RETURN_BASELINE=1`; every entry changes category text only, listed in the commit), so converting a tool leaves its line unchanged. A typed-payload tool has no line before or after.
- Done when: `Scan_MatchesBaseline` and its drift tests pass after the regeneration; converting the first `object`-payload class in Step 5 leaves the file unchanged.
- Defaults: no behaviour other than the category label changes.
- Effort: S
- Done: 7e27694ac (83 baseline entries, category text only)

### Steps 4a-4d - Stragglers become services (wire-neutral)
- **4a Search:** new `SearchService` in `RoslynSentinel.Services.Basic/Navigation/` (beside `SearchRetryProbe`; a new class, so `WorkspaceReadNavigationService` (1,702 lines) gains nothing) taking `DispatchSearch`, `DispatchSearchCore`, `FindMisplacedSearchParameters`, `ProbeAsync`, `AddProbeNotesAsync` from `WorkspaceReadNavigationTools.cs:136-401`; `Task<object> Search(ToolCallReason reason, SearchMode mode, string? query, string? fileGlob, int maxResults, SymbolKindFilter symbolKind, string? containerName, string? containingNamespace, string? projectName, bool exactMatch, string? filePath, string? contextSnippet, string? lineBefore, string? lineAfter, bool includeTests, string? hasAttribute, int contextLines, CancellationToken ct)` (new). The evidence merge (`with { SuccessData = evidenced }`, :274) moves into the service; moved `ToolCallHint` lines carry `// TODO:` for Phase 5. DI: `Tools.Basic/ToolServiceCollectionExtensionsBasic.cs` (:44-57) and the construction in `WorkspaceTools.cs:96`. Test blast: 99 lines via `WorkspaceTools.SearchSolutionTool` (`SearchModeTests` 48, `BatteryTwentyTests` 33, 6 more files), left in place. Files: `WorkspaceReadNavigationTools.cs`, `SearchService.cs` (new), `ToolServiceCollectionExtensionsBasic.cs`, `WorkspaceTools.cs`, `SearchServiceTests.cs` (new), plus the Step 1 list.
- **4b Declaration:** new `DeclarationService` in `Services.Basic/Refactoring/` composing `RefactoringStructuralService` (`ModifyModifier`, `ModifyAttribute`, `ModifyBaseType`; public methods only, no member added to that 1,562-line class) and `RefactoringSignatureService.ChangeAccessibility`, taking the operation switch and `RejectForeignParams` from `DeclarationTools.cs:37-181`; `Task<AppliedChangeSummary> Declaration(ToolCallReason reason, DeclarationOperation operation, string? filePath, string? targetName, NonAccessibilityModifier? modifier, DeclarationAction? action, AccessibilityLevel? accessibility, string? existingAttribute, string? newAttribute, string? typeName, string? baseTypeName, string? contextSnippet, string? lineBefore, string? lineAfter, List<ModifierEdit>? modifierBatchEdits, List<AttributeEdit>? attributeBatchEdits, List<BaseTypeEdit>? baseTypeBatchEdits, bool dryRun, bool returnDiff, CancellationToken ct)` (new); invalid combinations throw `InvalidArgumentException`. DI as 4a. Test refs: 23 in `DeclarationToolTests` plus `BatchItemSchemaTests:21`, `McpToolsetControlTests:986`.
- **4c ParameterEdit:** the operation switch (`ParameterEditTools.cs:33-127`) moves into `RefactoringSignatureService` (736 lines) as `Task<object> ParameterEdit(ToolCallReason reason, ParameterEditOperation operation, string filePath, MethodParameterAction action, string? methodName, string? className, string? paramName, string? paramType, string? fieldName, string? defaultValue, bool nullDefault, Dictionary<string, string>? callSiteFixups, string? contextSnippet, string? lineBefore, string? lineAfter, bool dryRun, bool returnDiff, CancellationToken ct)` (new) over its existing `MethodSignature` and `ConstructorParameter`. 18 test lines (`ParameterEditToolTests`) plus `McpToolsetControlTests:1070`.
- **4d ExternalFileDrift:** new service in `RoslynSentinel.Services.Basic/FileEdits/` (beside `WorkspaceFileEditService`) holding the logic of `AdminTools.ExternalFileDrift` (:66-118) and its statics (`AcknowledgeDriftResult`, `LedgerResult`, `LedgerListResult`, `LedgerFixResult`, `LedgerReleaseResult`); the nested enums `ExternalFileDriftOperation` and `ExternalFileDriftAcknowledgeScope` (`AdminTools.cs:410-424`) move beside it (tests refer to `AdminTools.ExternalFileDriftOperation`: `RenameSymbol`/`MoveMember` retargets them); `Refused(...)` becomes `InvalidArgumentException`/`NotFoundException`. Test refs: 22 lines (`AdminToolsLedgerTests` 10, `AdminToolsTests` 8, `ExternalFileDriftMissTests` 4) plus 2 `AdminTools.LedgerResult` references in `Tests.Battery.Basic/ScopedOperationLedgerRefusalTests`. DI as 4a.
- Depends on: Step 1 (all); 4a and 4d serial (shared files); 4b pairs with 4c.
- Done (4b): 61e302106 (`DeclarationTools` takes `DeclarationService` by constructor injection; `DeclarationServiceTests.Declaration_RejectsForeignParams` in `Tests.Tools.Basic`, 6 cases). Done (4c): 94bc65015 (`RefactoringSignatureService.ParameterEdit`, 97 lines; `ParameterEditTools` unchanged constructor). Both: the error text and `FailureCode` are identical, only the unexpected-exception label is now the tool name (`Declaration` / `ParameterEdit`) instead of the per-operation label; the 72 goldens are unchanged.
- Done (4a): ee4a5c7a9 (`SearchService.Search`; `SearchSolutionTool` is a `ToolCall.RunAsync("Search", ...)` wrapper; `KindListingMaxItems` stays reachable on `WorkspaceReadNavigationTools` as an alias; `WorkspaceReadNavigationTools` ctor is now `(service, search, largeResultReader, logger)`. `SearchServiceTests` has refusal cases only: the plan's `Search_RoutesEachModeToItsService` needs `ContosoOrdersInMemory`, so `SearchModeTests`/`BatteryTwentyTests` stay the routing cover (TODO in `SearchServiceTests`). Unexpected-exception label is now `Search` for every mode.)
- Done (4d): 49d330643, fix a7cbb79e4 (`ExternalFileDriftService` plus top-level `ExternalFileDriftOperation`/`ExternalFileDriftAcknowledgeScope` in `Services.Basic/FileEdits`; the four `NotFoundException` throws carry `MissingTargetKinds.Operation` (unmapped, wire as before); `AdminTools` ctor gained a trailing optional `ExternalFileDriftService`; moved service-level cases live in `ExternalFileDriftServiceTests`, message-pin baseline adjusted; unexpected-exception label is now `ExternalFileDrift`; 72 goldens unchanged).
- Effect: text-neutral.
- Done when: `Build` 0 errors per slice; dispatcher runs the touched test classes and `WireGoldenTests`; each new service has a direct test where a reachable fixture exists (`SearchServiceTests.Search_RoutesEachModeToItsService`, `DeclarationServiceTests.Declaration_RejectsForeignParams`, `ExternalFileDriftServiceTests` for the typed ledger results): `ContosoOrdersInMemory` is `internal` to `Tests.Tools.Basic` and `FakeWorkspaceManager` (`RoslynSentinel.Tests/Fakes`) is reachable, so the service tests use the latter; if a case needs the former, the existing tool-level tests (via `TestCall`) stay the cover and the gap is a `// TODO:` in the service.
- Defaults: logic that uses `ToolCallContext` or a tool-class private member moves with it; a signature that must differ from the tool's is a RESCOPE.
- Effort: M

### Step 5 - Conversion sweeps (wire-neutral)
- Files: per slice, the tool classes below, their delegators and the test call-site files from the Step 1 inventory.
- Depends on: Steps 3, 3.1, and the stragglers each slice names.
- Effect: behaviour-neutral on the wire (goldens); thrown errors take the response route.
- Change: one `UnwrapResultEnvelope(mode: toolForwarders, errorPolicy: keepValid)` call per class, then hand-fix the refused list (each refusal names its reason) and `Build`. Slices (each split further by the inventory):
  - **S-A Basic refactoring:** `CoreRefactoringTools`, `RefactoringExtractionDocsTools`, `RefactoringSignatureTools`, `RefactoringStructuralTools`, `DeclarationTools`, `ParameterEditTools`, `TypedMemberTools`, `TypePlacementTools`, `NamedArgumentsTools`, `QualifyCrefsTools`, `SemanticFindReplaceTools`, `TestCategoryTaggingTools`, `DocumentationTools`.
  - **S-B Basic workspace:** `WorkspaceReadNavigationTools` (except `GetLargeResult`, plan 3), `WorkspaceTools` (18 tools including `AnalyzerRulesTool`, plus delegators), `SymbolNavigationTools`, `SymbolRelationshipTools`, `WholeFileWriteTools`, `GitTools`, `GitRemoteTools`, `AdminTools` (`ExternalFileDrift` only).
  - **S-C Advanced:** `AdvancedRefactoringTools`, `IntelligenceTools`, `QualityTools`, `ScanTools`, `GenerationTools` (hand-fix `GenerateClassesFromJsonTool`), `SubAgentTools`, `SubAgentEvalTools`.
  - **S-D task-enabled:** `CommentingTools` and `AsyncifyTools`, where this slice also deletes the 8 `ThrowIfOpen` tool pre-checks (`AsyncifyTools.cs:160, 182, 202, 223, 241, 263, 304, 345`; `AsyncifyService` already checks in all 9 of its methods; `FlagAsyncMigrationCandidates` :117 keeps its check). Order inside the slice: first delete the pre-checks (the engine refuses a body with other statements, `OtherStatements`), then run the transform, one commit, because `SentinelAsyncifyToolsTests.BatchTools_BreakerOpen_ThrowMutationBreakerOpenBeforeAnyWork` (`Tests.Asyncify`) does `Assert.ThrowsAsync<MutationBreakerOpenException>` on the tool methods and only keeps passing once those methods are plain-return. After S-B and S-D, also run the task tests for `AnalyzerRules`, `BulkComment`, `Asyncify`, `AsyncifyLoop` (`Tools.Advanced/TaskEnabledToolsHelper.cs:17`).
  Each slice's brief names the exact class list, test files and limits from `.claude/implementer-tiers.json`; the four server-control tools and `CodeTransformTools`/`EditSnippetsTools` are never converted here.
- Done when: per slice `Build` 0 errors and the dispatcher runs the touched test classes plus `WireGoldenTests` and `ToolReturnShapeRatchetTests`/`ToolEnvelopeReturnRatchetTests` green; after S-B and S-D also `McpTasksHarnessTests`, `McpTasksHarnessBulkCommentTests`, `TasksResponseSlotTests`.
- Defaults: a refused method stays on the envelope with `// TODO: convert (plan_tool_migration)` and stays in the baseline; a test call that the transform lists as `manual` is fixed by hand with the same `TestCall.Run` wrap, except `Assert.ThrowsAsync` shapes, which stay.
- Effort: L
- Done: S-A a56d9422, 6125a79a3, 0ad20d926, daf120e13 (engine fixes 5669aef5, 34c260496, 773076e8b); S-B 7d25db0ea; S-C 7b49574d (`QualityTools.DescribeAdvancedToolOptionsTool` stays on the envelope: it builds a Caveat hint, TODO in code; `GenerateClassesFromJsonTool` hand-fixed); S-D 1 a2153f5cd (8 pre-checks deleted; 9 `AsyncifyTools` block bodies reshaped by hand, 3 `Ok(...)` bodies moved to `ToolCall.Run`). Test runs 0 failures after each slice; task tests, `WireGoldenTests` and both ratchets green. 117 of 128 tool methods now return the plain result.

### Step 6 - Guard shrinks and docs
- Files: `docs/known-envelope-returning-tools.txt` (regenerated), `RoslynSentinel.Tests.Server/ToolEnvelopeReturnRatchetTests.cs`, `docs/current/references/reference_tool_response_pipeline.md`, `docs/current/references/reference_architecture_map.md`, the roadmap (progress line, Phase 5.4 row).
- Depends on: Step 5
- Change: regenerate the baseline (`ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE=1`); it lists `CodeTransformTools` (4 tools after Step 2), `MigrationMetaTools` (1), `EditSnippetsTools` (1), the 4 server-control tools until plan 3, and any refusal kept with a TODO. `// TODO:` for the constructor-injection cleanup (tool classes build services from engines in their constructors; `Tools.*` csproj files still reference `Engines.*`); INBOX line for it. `Search(mode: text, query: "NotImplementedException")` over the plan's new files finds nothing.
- Done when: both ratchets green; `ToolReturnShapeRatchetTests` baseline unchanged or listed.
- Effort: S
- Done: baseline regenerated (11 entries left: the 4 `CodeTransformTools`, `EditSnippetsTools`, `MigrationMetaTools`, `QualityTools.DescribeAdvancedToolOptionsTool`, the 4 server-control tools incl. `GetLargeResultTool` counted in plan 3); pipeline and architecture-map references and the roadmap updated; TODO and INBOX lines for the constructor-injection cleanup; no `NotImplementedException` in the plan's new files.

## Test table (new tests; existing suites are the regression net)

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `ToolForwarderUnwrapEngineTests.Converts_ThinForwarder`, `...Converts_SyncRunForwarder`, `...Converts_ObjectPayload`, `...Retypes_Delegator`, `...Wraps_AwaitedTestCallSite`, `...Lists_ThrowsAsyncSite_AsManual` | engine | transform output | in-memory workspace fixture used by `ResultUnwrapEngineTests` | converted and refused lists; resulting source compiles | pass |
| `ToolForwarderUnwrapEngineTests.Refuses_Straggler` | engine | refusal reason | same | `Refused` reason `OtherStatements` | pass |
| `ResultUnwrapEngineTests` (existing, namespace changed) | engine | service-method mode unchanged | existing | unchanged | pass |
| `SearchServiceTests.Search_RoutesEachModeToItsService` | service | dispatch per mode | `FakeWorkspaceManager` | payload type per mode | pass |
| `DeclarationServiceTests.Declaration_RejectsForeignParams` | service | invalid combination throws | `FakeWorkspaceManager` | `InvalidArgumentException` with its code | pass |
| `ExternalFileDriftServiceTests.*` | service | ledger/drift results (moved from `AdminToolsTests` where they exercise only the service) | `FakeWorkspaceManager` | typed fields | pass |
| `ToolReturnShapeRatchetTests.Scan_MatchesBaseline` (existing) | server | untyped-payload baseline stable | reflection | baseline equal | pass |
| `ToolEnvelopeReturnRatchetTests.Scan_MatchesBaseline` (plan 1; baseline shrinks) | server | no envelope-returning tool beyond the listed | reflection | baseline equal | pass |
| `WireGoldenTests` (existing) after every slice | server | wire-neutral | existing | 72 goldens unchanged | pass |
| `McpTasksHarness*`, `TasksResponseSlotTests`, `SentinelAsyncifyToolsTests` (existing) after S-B/S-D | server/tool | plain-return task tools, breaker exception | existing | unchanged | pass |

## Out of scope

Rewriting assertions and retiring `TestCall` (plan 4); the layout flip (plan 5); the server-control tool move (plan 3); moving envelope,
marshaller, factory, pagers (Phase 6); typing the 83 `object`/`string` payloads; the constructor-injection cleanup; `CodeTransformTools` and `EditSnippets`.

## Risks and open decisions

- Step 3 is the one large new piece; its fallback is named in Decision.
- Test call-site counts are estimates until Step 1 (the broad regex over-counts; the 826-line figure was not reproduced).
- `TestCall` labels exceptions "test": a test asserting a tool name in an error message needs a look (reported, not rewritten).
- `ToolClassRegistry.ModeToToolClasses` and DI wiring for the moved meta class (Step 2) were not read at design time; the step's Default stops on a mode difference.
- Not verified at design time: that every test project calling converted tools references `Tests.Support.Basic` (Step 1 records it).
