# Finding: about ten hand-kept lists classify tools by kind, set or class; two are dead or near-dead, one duplicates reflection

**Status:** CLOSED 2026-12-07 (moved in the 2026-12-23 doc cleanup). Reviewed by the owner on 2026-12-07 (CLOSED.md entry "Hand-kept tool lists review - resolved (2026-12-07)"): FailureRouter stays until Asyncify goes tier 2, [ToolRole] stays with layering Q89, the advice table and set membership moved to their own items.

Earlier status: OPEN 2026-11-28. No fix decided; to be reviewed in its own session (TODO.md), with Q89 of the layering proposal.

## Context

Found during the design review (phase 5) of
[proposal_engines_report_facts_tool_layer_writes_text.md](../../proposals/proposal_engines_report_facts_tool_layer_writes_text.md). Its D-Q52
adds a role -> ordered tools table and names four existing classifications it overlaps with (Q102). An `explore-tier2` survey of 2026-11-28
(searches and source reads at e1f9ae18, no tests run) read those four and looked for others. Counts are from that survey; items marked
"hypothesis" were not traced.

## What is broken

Nothing fails today. The same facts about tools (which tool fits which situation, which set or mode exposes it, which class declares it) are
kept by hand in about ten places, with uneven drift guards, and the role table of D-Q52 would add one more.

### The four lists named by the proposal

| List | Declaration | Size | Effect | Drift guard |
| --- | --- | --- | --- | --- |
| `FailureRouter` + `ItemFailure.SuggestedTool` | `Common/FailureRouter.cs:10`, `Common/ItemFailure.cs:43` (with `ToolGraph.cs`, `ProducesAttribute.cs`, `DataTag.cs`) | 213 lines; 2 live cases in the reason -> tag switch | error routing; wire text in the `UpliftCallers` result | unit tests only, none for drift |
| `GuidanceHint.SuggestedToolNames` | removed since the survey (no `GuidanceHint` type in the tree) | 16 lines | telemetry only | 2 tests |
| `ToolsetCatalog.ToolsBySet` | `Common/ToolsetCatalog.cs:33` | 6 sets, 43 names | toolset enablement; wire text | 4 tests |
| `WriteToolAdviceHelper` | `Common/WriteToolAdviceHelper.cs:94`, table `:100-114` | 235 lines, 8 entries | wire text (oversize-edit advice) | none against source |

**`FailureRouter` / `ItemFailure.SuggestedTool`.** Chain: `FailureReason` -> `DataTag` (switch at `FailureRouter.cs:55-83`) -> producers of
that tag (`ToolGraph`) -> best producer, returned as a `ToolHint` (`ToolName`, `PrefilledArgs`, `RequiresFromModel`, `Rationale`). Tool names
are not hand-written: `BuildToolGraph` (`Tools.Advanced/ToolServiceCollectionExtensionsAdvanced.cs:49-105`) reflects every `[McpServerTool]`
method and its `[Produces]` attributes (131 applications; preference on the attribute, e.g.
`[Produces(DataTag.CancellationTokenSlot, Preference = 100)]`). Only two reasons map to a tag (`OverloadAlreadyExists` ->
`CancellationTokenSlot`, `SymbolNotResolved` -> `SymbolHandle`); the rest return null. One production reader: `AsyncifyTools.cs:1916` and
`:1966` (`SuggestedTool = hint` at `:1927`); the result ships in the `UpliftCallers` result. No production code reads `ItemFailure.SuggestedTool`.
Near-dead: only `AsyncifyTools.cs:800` carries `[Produces(DataTag.CancellationTokenSlot)]` and no tool carries `[Produces(DataTag.SymbolHandle)]`,
so the `SymbolNotResolved` route always returns null. Tests: 4 router tests in `OperationOutcomeRoutingTests`, 4 files construct it.

**`GuidanceHint.SuggestedToolNames`** (removed since the survey; the rest of this paragraph and recommendation 2 are historical). A `[JsonIgnore]` DTO field, not a table. One production reader, `ToolResultMarshaller.ForwardGuidance`
(`:186-215`), which records the names into `ToolGuidanceCollector` for guidance-adherence telemetry. No production setter; the only
`new GuidanceHint(` calls are `Tests.Server/ToolGuidanceTrackingTests.cs:278, :295`. Dead (already recorded under D-Q54 of the proposal).

**`ToolsetCatalog.ToolsBySet`.** `Dictionary<ToolSetName, string[]>` of literal tool names, e.g. `declarations` -> `"Declaration",
"ParameterEdit", "ModifyEnum", ...`; `moveExtract` -> 22 names ending `"ApplyDiff", "ApplyUnifiedDiff"`; `git` -> `"GitRemote"`. Readers:
`ToolsetService.cs:159, :187` (enable/disable, resolve candidates), `Server.Advanced/CallToolFailureHandler.cs:103` (`FindSet`, the
"call McpToolsetControl(...)" error), `Tools.Basic/ServerStatusTools.cs:284` (`enabledBy`), `DescribeSets` (the `McpToolsetControl`
description); about 21 test hits in 8 files. Upkeep is manual: `ToolsetCatalog.cs:3-12` lists the steps for a new set (enum member,
`ToolsBySet`, `Summaries`, the `McpToolsetControl` `[Description]`, a `[TestCase]`, optionally `ClaudeLeanOnDemandToolClasses`). Guards in
`Tests.Server/McpToolsetControlTests.cs`: `Catalog_SetsAreDisjoint_AndExcludeCoreTools` (`:241`), `Catalog_EverySetIsRegisteredAndDescribed`
(`:254`), `Catalog_EveryToolIsDeclared_AndTheDescriptionNamesEverySetAndTool` (`:267`), `DynamicTools_AreIdenticalToTheSameToolsRegisteredAtStartup`.
No "every non-core tool is in a set" check, and that is not an invariant (some Advanced tools are in no set).

**`WriteToolAdviceHelper`.** `ToolToDeclaringClass` (`:100-114`, 8 entries): `WriteFile`, `DeleteFile`, `ApplyDiff`, `ApplyUnifiedDiff` ->
`WholeFileWriteTools`; `Member` -> `RefactoringStructuralTools`; `RenameSymbol`, `ChangeSignature`, `ExtractMethod` -> their own classes.
`IsExposed` (`:147`) is true when the declaring class is active and the name passes the allow-list; an unknown name returns false. Production
readers: `WorkspaceFileEditService.cs:1852` (`ReplaceSnippet`) and `:2407` (`ReplaceSnippetBatch`) through `AdviseForOversizedEdit`; DI at
`ServiceRegistrationExtensionsBasic.cs:399`, `ToolServiceCollectionExtensionsBasic.cs:33`. Tests: about 60 hits (`WriteToolAdviceHelperTests` 45,
`ClaudeLeanModeTests` 12). No test checks the table against source; a stale entry makes `IsExposed` false and drops the advice silently.

### Other hand-kept lists the proposal did not name

1. **`ErrorPolicyIntentTable`** (`Common/ErrorPolicy/ErrorPolicyIntentTable.cs:26`, 255 lines, about 125 entries): tool -> `Lookup` or `Edit`, with
   selector values for dispatch tools (`["Git"] = Dispatch("operation", E, lookup: "status,log,diff,show,hunks", edit: ...)`). One production
   reader, `ErrorPolicyClassifier.cs:89`. Best guarded: `Tests.Server/ErrorPolicyIntentTableTests.cs:51-110` (every declared tool has an entry,
   no stale entry, every enum selector covered, a lower bound). The closest existing precedent for a tool-to-kind table.
2. **`ToolClassRegistry`** (`Server.Advanced/ToolClassRegistry.cs`): `ClaudeLeanToolNames` (`:55`, 28 names), `ClaudeLeanToolClasses` (`:72`),
   `ClaudeLeanOnDemandToolClasses` (`:88`), `BasicToolClassTypes` (`:101`, 23 types), `AdvancedToolClassTypes` (`:107`, 11 types),
   `ClaudeLeanOnlyToolClasses` (`:116`), `AlwaysOnToolClasses` (`:121`), `ModeToToolClasses` (`:248-284`, about 28 modes). Class- and
   mode-level. `DescribeToolClassTableProblems` (`:147`) guards the type rows against the mode map; no self-check found for the claude-lean name
   and class lists.
3. **`McpToolsetControl` `[Description]`** (`Tools.Basic/ToolsetControlTools.cs`): a third copy of set membership, guarded by
   `Catalog_EveryToolIsDeclared_...`.
4. **`ToolsetCatalog.Summaries`** (`ToolsetCatalog.cs:73`): parallel to `ToolsBySet`, guarded by `Catalog_EverySetIsRegisteredAndDescribed`.
5. **`SubAgentChildServerLauncher.ExcludedToolClasses`** (`Tools.Advanced/SubAgentChildServerLauncher.cs:31`): a class exclusion list.
6. **`ErrorPolicyClassifier.cs:20-23`**: hand-mirrors two Git error codes (proposal, findings to place).

### The proposed role table and `[ToolRole]`

Not built: no `ToolRole` in any C# file, tests included. [proposal_tool_role_attribute.md](../../proposals/closed/proposal_tool_role_attribute.md)
(SUPERSEDED 2026-12-20; proposed 2026-11-05) gives an illustrative vocabulary only (`EnumerateFiles`, `WholeFileWrite`, `StructuredEdit`), puts the attribute in
`Common` (D-Q52 moves it to `Services.Core`), would replace `ToolToDeclaringClass`, leans yes on `ToolsBySet`, and proposes a presence-only ratchet
(every registered tool carries the attribute). `FailureRouter` has no counterpart in its vocabulary (keyed on a failure reason, not a
situation); `GuidanceHint` has nothing to replace.

## Root cause

No single source for facts about a tool beyond its method and `[McpServerTool]`. Each feature that needed a classification (toolsets,
claude-lean, error policy, oversize advice, failure routing) added its own table, mostly in `Common`, with its own guard or none.

## Why it matters

- A new or renamed tool has to be entered in several tables by hand; a missed entry in an unguarded one (`WriteToolAdviceHelper`, the
  claude-lean lists) silently drops advice or exposure instead of failing a test.
- Hint and error text names tools from these tables, so drift reaches the wire.
- Two callable rules coexist (`ActiveToolSurface.IsCallable` and `WriteToolAdviceHelper.IsExposed`, proposal Q72/R10).
- Most of the tables sit in `Common` and are tool-layer code (roadmap Appendix B, tool surface role).

## Derivable and not derivable

Derivable from what exists:
- `ToolSignatureCatalog` / `ToolSignatureCatalogReflection` (`Common/ToolSignatureCatalogReflection.cs:50`): tool name -> parameter specs
  (name, required, JSON type, enum values, hidden). Validates that a listed tool name exists; no class, set, mode or role.
- `ActiveToolSurface.DeclaringClassByTool()` (`Common/ActiveToolSurface.cs:89`): tool -> declaring class by reflection. Replaces
  `WriteToolAdviceHelper.ToolToDeclaringClass`; `ActiveToolSurface.IsCallable` (`:60`) is a superset of `IsExposed` and also counts runtime
  toolsets.
- `ToolClassRegistry.ModeToToolClasses`: class -> modes; with the previous item, tool -> modes.
- Attribute precedents read by reflection: `ProducesAttribute` (`BuildToolGraph`), `UnrecoverableBreakerAttribute`
  (`ArchitectureDocGenerator.cs:189`). `docs/generated/architecture_tools.md` is a one-way product and gives a table nothing to read.

Not derivable (human judgement): which tool is the best next step in a situation and in what order; which tools are on demand (set
membership); `Lookup` versus `Edit` per tool and dispatch value; the failure reason -> data tag map and its wording.

## Recommendation

Not decided; for the review session (TODO.md), together with Q89 of the layering proposal. Candidate items, highest leverage first:

1. Replace `WriteToolAdviceHelper.ToolToDeclaringClass` and `IsExposed` with `ActiveToolSurface.DeclaringClassByTool()` and `IsCallable`
   (removes the second callable rule R10 and an unguarded table); keep only the preference order, which is what a role would hold.
2. Delete the dead `GuidanceHint.SuggestedToolNames` reader path, or give it a producer.
3. Decide whether `FailureRouter` stays (one live route) or folds into the role table.
4. Add drift tests for the claude-lean name and class lists (the `ErrorPolicyIntentTableTests` pattern: every name declared, no stale entry).
5. Settle how `[ToolRole]` / the D-Q52 role table, `ToolsetCatalog` and `plan_json_toolset_definitions.md` (which would move `ToolsBySet` to
   JSON) relate, so set membership has one source.

## Out of scope

- Moving these tables out of `Common`: roadmap Phase 6 (tool surface role).
- R8 (runtime-toolset tools counted as not callable): fixed 2026-11-24 (e622f7cb, b4661b98; `plans/closed/plan_tool_surface_controller_stage_e.md`).
- Not checked by the survey: other readers of `[Produces]` beyond `BuildToolGraph` (the attribute search paged at 131); whether the guard tests
  pass today; `ToolsetService`/`ToolSurfaceController` runtime state; tool names in `AgentSystemPrompts` (flagged unverified by the role-attribute
  proposal).
