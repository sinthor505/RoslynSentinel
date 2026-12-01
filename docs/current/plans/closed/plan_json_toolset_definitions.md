# Plan: Tool surfaces from JSON toolset files over a registry of every tool, filtered live (P1)

**Status:** IMPLEMENTED 2026-12-01. All steps done (786dbf21, 1a004c09, fff8044a, cf572c7a, 8088e396, 2f3676eb, 13c96e7f, de24ec41, 30af6eb6, 0e143b96, 8a8223a0, c17b661e, dd46e3d5, 33a65485, 4235d668, f7ab251a, a609fa30, 032672fc, 17679633, b22263d3, af4db85d, 686b225f, f54d6dde, 1a8193be, 2c8c59d6, 2e66c689, ec724b43, fcfd9093, f5bf403b, abe3b8bb, 3e163a53, f10650eb, 96afcf87, b6450050, 3a9ae862, 1369e431); full run 13,916 tests, 0 failed. Live outcomes (Step 14, binary built at 1369e431): A exact, B halt-with-candidates (`claude-lean`, `claude`), C live, D live, E union (checked on the binary with `--mode=claude-lean,subagenteval`; the owner's `~/.mcp.json` was not touched). P1 of four: a registry of every tool filtered live by one name set, JSON toolset files
for startup (`--toolset`, `--toolset-file`, `--tools`) and `McpToolsetControl(names)` at runtime; 15 steps.
Implements [proposal_json_toolset_definitions.md](../../proposals/proposal_json_toolset_definitions.md)
as redesigned on 2026-11-30 (Decision log below). The 2026-11-23 draft of this file (24 steps, written for the
per-class DI blocks that stage F removed) is in git history; nothing of it runs as written.

## Problem

The active tool surface is built from four inputs that work in two units: modes and `--include-tools`/`--exclude-tools`
(tool classes) and `--hide-tools` (tool names). Which classes exist is hand-kept in three places in
`RoslynSentinel.Server.Advanced/ToolClassRegistry.cs` (`ModeToToolClasses`, `BasicToolClassTypes`,
`AdvancedToolClassTypes`), so a new tool class needs registry edits or startup fails. The claude-lean surface is
hand-kept again in `ClaudeLeanToolNames`, `ClaudeLeanToolClasses`, `ClaudeLeanOnDemandToolClasses`,
`ClaudeLeanOnlyToolClasses` and in the C# runtime groups `ToolSetName`/`ToolsetCatalog`
(`RoslynSentinel.Common/ToolsetCatalog.cs`), which only claude-lean uses. Runtime switching works per C# group, never per
tool. Evidence and the full consumer list: the proposal's Motivation section; grounding of 2026-11-30 (Decision log).

## Decision

P1 makes the tool surface data:

- **Registry.** Every `[McpServerToolType]` class in the loaded `RoslynSentinel.Tools.*` assemblies is registered and each
  tool is built once. `tools/list` is ordered ordinal by declaring class name, then by tool name (Q7, Q27).
- **Filter.** The exposed surface is the registry filtered by one live-mutable set of enabled tool names
  (`ToolSurfaceFilter`, new), read on every options build, so stdio and stateless HTTP both see changes (Q6, Q18).
- **JSON toolset files.** A file names tools: `{"name", "description", "extends": [...], "tools": [...],
  "exclude": [...]}`. Every name list accepts a tool name, a class name (all its tools) or `"*"` (only in `tools`)
  (Q15a, Q17). `extends` is resolved depth first (a cycle is a problem); the result is the union of `tools` over the
  chain minus the union of `exclude` over the chain, plus `McpServerStatus` unless excluded. Excluded names are locked:
  they cannot be enabled at runtime (Q23). `McpToolsetControl` is served only where a file lists it (Q20).
- **Startup.** One of `--toolset=<shipped name>`, `--toolset-file=<path>`, `--tools=<a,b>`; more than one, or an
  unknown name in them or in `--toolsets`, is a configuration problem with typed `Candidates`, which halts every tool
  except `McpServerStatus`; a server whose surface fails to resolve serves only `McpServerStatus` (Q11, Q19, Q24). The
  legacy `--mode`/`--modes`/`--include-tools`/`--exclude-tools`/`--hide-tools` path keeps today's semantics exactly,
  except that a `--mode` list is the union of the mode files (Q12, Q26). `--toolsets=<names>` applies names at startup
  (Q10).
- **Runtime.** `McpToolsetControl(names, enabled)` enables or disables any registered tool, class or toolset live;
  an entry resolves as tool first, then class, then toolset (Q15a, Q22). Per-tab state saves the resolved tool names the
  runtime enabled and disabled (Q15b).
- **No longer read by production after P1:** the C# runtime groups (`ToolSetName`, `ToolsetCatalog`; content moves to
  `claude-lean.json`), the class tables (`BasicToolClassTypes`, `AdvancedToolClassTypes`) as the source of registered
  classes, and `ToolAllowList`. They stay compiled, `[Obsolete]` where marked, for P2 to delete. The legacy mode path
  still uses `SelectStartupToolTypes` and the `ClaudeLean*` sets to compute its names until P4 (Q26).

The later plans (Q1), each written after the previous one's result: **P2** deletes `ToolSetName`, `ToolsetCatalog`, the
class tables and `ToolAllowList` and moves their remaining (mostly test) references; **P3** moves the consumers
(subagent child, PlanStepRunner, ModelEval hosts) to shipped toolsets, deletes `AgentToolAllowLists` and
`FilteringToolHost`, and adds `McpServerControl`/`LaunchTestInstance` `toolset` and `tools` parameters (Q13); **P4**
removes the legacy flags, `ModeToToolClasses`, `BuildClassToModes` and the `ClaudeLean*` sets, with an owner step
switching `~/.mcp.json` (Q16).

### Shipped files (Q9)

31 embedded files under `RoslynSentinel.Common/ToolSurface/Shipped/` (resource prefix
`RoslynSentinel.Common.ToolSurface.Shipped.`). `ModeToToolClasses` has 26 keys (verified at 3d0b2732: Workspace, Admin,
WholeFileWrite, Refactor, Intelligence, Modernize, Quality, Generation, Asyncify, SubAgentEval, SubAgent,
NamedArguments, TestCategories, QualifyCrefs, Claude, SemanticFindReplace, claude-lean, Experimental,
EditSnippetsExperiment, WorkspaceReadNav, RefactorSignature, RefactoringStructural, RefactorExtractionDocs,
SymbolNavigation, SymbolRelationship, TypePlacement). Count rule (Steps 6 and 7): keys minus 1 (`claude-lean`), plus 6.

| File | Content |
| --- | --- |
| one per `ModeToToolClasses` key except `claude-lean` (25 files; file name = the key lowercased, e.g. `workspace.json`) | `{"name": "<file name>", "tools": [<the mode's class names, verbatim>]}` |
| `all.json` | `{"name": "all", "tools": ["*"]}` |
| `claude-lean.json` | `tools` = the 28 `ToolClassRegistry.ClaudeLeanToolNames` (`ToolClassRegistry.cs:55`, includes `McpToolsetControl`), in source order |
| `subagent-child.json` | `{"name": "subagent-child", "extends": ["claude-lean"], "exclude": ["SubAgentTools", "SubAgentEvalTools", "WriteFile"]}` (today's `SubAgentChildServerLauncher.BuildServerArguments` values) |
| `eval-lean.json` | `tools` = the 19 names of `AgentToolAllowLists.Lean` (`RoslynSentinel.AgentLoop/AgentToolAllowLists.cs:10`), `exclude` = `["McpServerStatus"]` |
| `eval-full.json` | `tools` = the `Refactor`, `Workspace` and `WholeFileWrite` mode classes; `exclude` = `ChainEvalToolSurface.NewFullSurfaceHiddenTools()` (11 names) |
| `planstep-runner.json` | `{"name": "planstep-runner", "extends": ["eval-lean"], "tools": ["GetDiagnostics"]}` |

`ModeToToolClasses` has no `all` key (`ParseArgs` expands `all`, `ServerStartupHelpers.cs:74-90`). `"*"` expands to the
classes `--mode=all` activates today; one helper computes it for both (Step 4).

### Decision log

Grounding at HEAD b4685d39 (2026-11-30): the per-class DI blocks are gone (registration is `BasicToolClassTypes`/
`AdvancedToolClassTypes` + `SelectStartupToolTypes` + `ToolSurfaceStartupPopulation`); `ToolSurfaceController.ApplyToolset`
(`ToolSurfaceController.cs:134`) is the only runtime front door, keyed by `ToolSetName`; `Services.Core` is a namespace
only (its project arrives in roadmap Phase 4.1; tool-surface files move out of Common in Phase 6); the configuration
registry is built (`ServerHostSettings.cs:17-29` declares `--mode`, `--modes`, `--include-tools`, `--exclude-tools`,
`--hide-tools`, `--toolsets`); `plan_stateless_http_toolset_enablement` Step 2 has not landed; the stage-F goldens
(`ToolSurfaceGolden`, 37 Harness + 13 ModelEval case files) pin the surfaces with order (`SequenceEqual`,
`ToolSurfaceGolden.cs:217`); `ToolSetName` has 164 refs in 23 files (50 production in 8 files), `ToolsetCatalog` 32 in
12; 47 callers in 41 files of `AddRoslynSentinelToolsBasic` and about 30 of `AddRoslynSentinelToolsAdvanced`.

- **Q7 (2026-11-30): the class set comes from reflection; `tools/list` is sorted** (key refined by Q27). The goldens
  are regenerated once for the new order (Step 5). Facts (I2): all 35 non-test `[McpServerToolType]` classes are in a
  table (24 Basic, 11 Advanced incl. Experimental); test projects hold 15 more, so discovery is limited to
  `RoslynSentinel.Tools.*` assemblies.
- **Q1 (2026-11-30): four plans** (P1 this doc; P2, P3, P4 as in "Decision").
- **Q2 (2026-11-30): no layers or compose step in the controller.** The file composes at startup in the resolver.
- **Q3 (2026-11-30): strings, with `[Obsolete]` enum members** kept compiling until P2.
- **Q4 (2026-11-30; namespace replaced by Q28): new Common types in `RoslynSentinel.Common/ToolSurface/`.**
  Owner-approved checklist item-4 exception (new code in Common) and departure from the layering proposal's Reshape row
  (`proposal_engines_report_facts_tool_layer_writes_text.md:857`, `Services.Core` namespace): the types sit beside the
  controller and move with it in roadmap Phase 6. Consequence: `TestInstanceLauncher` does not resolve toolsets; the
  child server validates its own names at startup.
- **Q14/Q15 (2026-11-30): the exposed surface is controlled entirely by filtering.** All tools registered, the surface
  is a live filter, all surfaces are JSON files; the C# runtime groups go. The former groups' 46 tools stay registered
  and are reachable at runtime by name (declarations 5, moveExtract 23, projectAdmin 15, testCategories 1, modelEval 1,
  git 1). The design is the owner's (this session); no earlier doc held it.
- **Q15a (2026-11-30): `McpToolsetControl(names, enabled)`.** Each entry is a tool, class or toolset name; no generated
  enum or description; tool name unchanged. (Its collision rule is replaced by Q22.)
- **Q15b (2026-11-30): per-tab state saves resolved tool names** (each entry expanded at save time). Restore re-applies
  them against the registry; a name no longer registered is dropped with one warning; old group names in existing tab
  files are dropped the same way.
- **Q5 (2026-11-30): P1 goes before the tool-list review** (TODO.md, "Review the hand-kept tool lists"). P1 moves the
  `ToolsetCatalog` and claude-lean content into `claude-lean.json` verbatim and updates that TODO line.
- **Q6 (2026-11-30): no dependency on the stateless HTTP plan.** The population (`IPostConfigureOptions`, runs on every
  options build; stateless HTTP builds one per request, `ToolSurfaceStartupPopulation.cs:7`; SDK v2.4.0
  `StreamableHttpHandler.cs:589` calls `IOptionsFactory<McpServerOptions>.Create` per stateless request) serves registry
  intersected with the current filter, so an HTTP request sees a change on its next `tools/list` (no `list_changed`
  under stateless). Step 12 proves the mechanism; if it fails, run that plan's Step 2 first.
- **Q8 (2026-11-30): the stage-F goldens are the parity oracle** (no new snapshot set), plus a generated catalog
  `docs/generated/toolsets/<name>.txt`, which `docs/generated/configuration.md:7` already links to.
- **Q9 (2026-11-30): one shipped file per mode plus `claude-lean` and the composites** (table above). Registering every
  class makes `--mode=WholeFileWrite` start (today it fails ValidateOnBuild:
  `ToolSurfaceParityTests.Mode_WholeFileWrite_Alone_FailsHostValidation_Today`, `ToolSurfaceParityTests.cs:115`).
- **Q10 (2026-11-30): `--toolsets=<names>` applies names at startup** through the same resolver as `McpToolsetControl`.
- **Q11 (2026-11-30, narrowed by Q26): unknown names in the new flags and in `--toolsets` are configuration problems**,
  not exit code 2; `StartupSettings.HaltOnErrors` is `true` (`StartupSettings.cs:24`). Problems from a group's
  `PostConfigure` are re-kinded `ConfigurationProblemKind.PostConfigure` by the framework (`StartupSettings.cs:369-409`).
- **Q12 (2026-11-30): a `--mode` list is the union of the mode files**; `--mode=claude-lean,subagenteval` serves
  claude-lean plus `SubAgentEval` (deliberate change).
- **Q13 (2026-11-30): launcher and `McpServerControl` toolset parameters are P3.**
- **Q16 (2026-11-30): P4 removes the legacy flags** (see "Decision").
- **Q17 (2026-11-30): one `tools` field** (no `classes` field).
- **Q18 (2026-11-30): one filter state** replaces `ToolAllowList` and the controller's runtime layer; disabling a
  startup tool live works; `McpServerStatus` and `McpToolsetControl` cannot be disabled. The state is a
  `ToolSurfaceFilter` singleton (not a controller field) because the population must never resolve the controller
  (`ToolSurfaceStartupPopulation.cs:38-39`); the controller is its only runtime writer.
- **Q19 (2026-11-30): `ConfigurationProblem` gains `IReadOnlyList<string>? Candidates = null`** as its last parameter
  (`StartupSettings.cs:7-8`).
- **Q20 (2026-11-30): `McpToolsetControl` is served only where a file lists it** (`claude-lean.json` does; the eval files
  do not, keeping `eval-lean` at 19 names).
- **Q21 (2026-11-30): Step 13 updates CLAUDE.md** ("A new MCP tool needs two things" becomes the class only).
- **Q22 (2026-11-30): precedence instead of a collision error.** An entry of `names` or `--toolsets` resolves as tool
  name (ordinal), then class name (case-insensitive), then toolset name (case-insensitive); `--toolset=` always means a
  toolset. Six mode files share a name with a tool ignoring case (`asyncify`, `subagent`, `subagenteval`,
  `namedarguments`, `qualifycrefs`, `semanticfindreplace`); their classes are reachable by class name.
- **Q23 (2026-11-30): excluded names are locked.** The resolved surface carries the names its `exclude` lists removed;
  `ApplyNames` refuses to enable them (listed in `Refused`). Keeps the sub-agent recursion guard
  (`SubAgentChildServerLauncher.cs:32`) and the hidden `WriteFile`, as today's supported-class set does
  (`ServiceRegistrationExtensionsBasic.cs:456-461`).
- **Q24 (2026-11-30): resolution runs in a `[StartupSettingGroup(PostConfigure = ...)]` hook** (a parameterless static
  method returning `IReadOnlyList<ConfigurationProblem>`, `StartupSetting.cs:49`, `StartupSettings.cs:286-295`). On
  failure the server is halted and serves only `McpServerStatus`, which lists the problems with candidates.
- **Q25 (2026-11-30): `ToolsetService` is registered in every mode.** Consequences accepted: `McpServerStatus` reports the
  `list_changed` counters in every mode (`ServerStatusTools.cs:228-230`), `DescribeHowToEnable` takes its runtime branch
  (`:285`), `--toolsets` acts in every mode.
- **Q26 (2026-11-30): the legacy mode path keeps today's semantics until P4**, except the Q12 union: unknown `--mode`
  names stay warnings (the `transcript-replay` golden and `CallToolFailureFilterTests` pass `--mode=Refactoring`),
  claude-lean-only classes named by `--include-tools` stay ignored outside claude-lean
  (`ToolClassRegistry.ClaudeLeanOnlyToolClasses`, `:116`), `--include-tools` under claude-lean stays narrowed to
  `ClaudeLeanToolNames`, `Toolset1` (`ServerStartupHelpers.cs:23-30`) and `--modes` (`ServerHostSettings.cs:19`) keep
  working. Only the `claude-lean+subagenteval` golden changes (Q12).
- **Q27 (2026-11-30): sort key is declaring class name, then tool name** (the wire name), both ordinal.
- Design review (checklist items 1-7, 2026-11-30): items 1-5 pass (item 4 by the Q4 exception); item 6 gave Q19; item 7
  gave Q17 and Q18. Simplest version: a registry plus one name set, files as named name sets.
- Reuse record (item 3): `McpToolSchemaPatcher.DiscoverAllDeclaredTools` (`:255`) and `CreateSentinelTool` are reused;
  `ToolSignatureCatalogReflection.LoadToolAssemblies` (`:28`) is private with a hard-coded assembly list and is not
  reused (a `// TODO` there notes it can call the catalog later); `ActiveToolSurface.DeclaringClassByTool()` (`:99`)
  stays as is (P2 may fold it onto the catalog); `NameCandidates` and `StartupSetting.Custom<T>` (`StartupSetting.cs:258`)
  are reused.
- Probes (2026-11-30, HEAD b4685d39):
  - **Schema size.** `McpToolsetControl`'s `[Description]` (`ToolsetControlTools.cs:24-31`) lists the six groups:
    about 1,000 characters (counted from the source literal) plus a 6-value enum. Step 11's replacement sentence is
    about 130 characters plus a `names` parameter description of about 60, so the net delta is about -800 characters
    (estimate; Step 11 records `scripts/Measure-ToolSchemaCost.ps1` before and after). `ClaudeLeanSchemaBudgetTests`
    is a ceiling only (`Is.LessThanOrEqualTo`, `ClaudeLeanSchemaBudgetTests.cs:140-150`; budget 51000, Basic measured
    50530 on 2026-11-29), so a shrink cannot fail it.
  - **Cost of building every tool.** `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Harness, filter:
    "FullyQualifiedName~ToolSurfaceParityTests", resultsType: all)`: 38 passed; host build plus `tools/list`:
    `ModeAll_Advanced_MatchesGolden` 0.45 s, `mode-claude-lean` 0.15 s, `subagent-child` 0.14 s. About 0.3 s more per
    host; viable, no cap. Step 5 re-times the full Tests.Server, Tests.Tools.Basic and Tests.ModelEval runs.
  - **Tool routes.** No move/extract route: `CreateFile` (new `.cs`), `Member`/`ReplaceSnippet`/`ApplyDiff` (edits),
    the non-C# `Write`/`Edit` tools (JSON, Markdown, `.gitignore`, csproj), `RunTest(environment: {...})` for golden and
    generated-doc regeneration (parameter present, schema checked 2026-11-30). `DeleteFile` is P2's.
  - **git-ignore.** `git check-ignore -v RoslynSentinel.Common/ToolSurface/Shipped/claude-lean.json` returns
    `.gitignore:10:*.json` (reviewer, 2026-11-30): the shipped folder needs a negation (Step 2).
- Readiness round 1 (2026-11-30, fresh sonnet reviewer, HEAD 3d0b2732): 4 blockers (git-ignored JSON, name collisions,
  lost recursion guard, no channel for resolver problems) and about 16 fixes; settled by Q22-Q27 and applied as F1-F14
  in this revision. Round 2: no blockers, N1-N7 (legacy lock test, test setup over process statics, framework scope
  facts, pins, a placeholder, golden membership, slice order) applied. Round 3: N1-N7 fixed; two TearDown nits applied.
- **Q28 (2026-11-30, after approval; reopens Q4's namespace): the new Common types use the family namespace
  `RoslynSentinel.Common.ToolSurface`** (the Phase 4.0b family-namespace style, e.g. the existing
  `RoslynSentinel.Common.AgentLoop`), so roadmap Phase 6 moves them with the rest of the tool-surface family in one
  `ChangeNamespace` plus file move. Not `RoslynSentinel.Services.Core`: that would add about 10 entries to the
  shrink-only `docs/known-services-namespace-users.txt` ratchet (65 today). The 18 existing tool-surface files keep
  `RoslynSentinel.Common` until Phase 4.0b. Consumers (Server.Advanced, Tools.Basic, Common's
  `ToolSurfaceController`/`ToolSurfaceStartupPopulation`/`ToolsetService`, tests) add
  `using RoslynSentinel.Common.ToolSurface;`. Behaviour-neutral; no new review round.
- **Readiness (plan-design): independent review clean at 3d0b2732** (2026-11-30, three rounds, same reviewer for
  rounds 2-3 after a list of fixes).
- **Run settings (2026-11-30, /implement-plan):** owner present; Batched mode, batches A (Steps 1a-4), B (5), C (6-8b),
  D (9), E (10), F (11), G (12-14); batch B and later wait for the owner's go-ahead. Staleness review at HEAD c36ae36a:
  no drift; `ApplyStartupToolsets` is at `ServerStartupHelpers.cs:151` (Step 11 cites `:149`).

## Execution rules

Run mode: Batched (15 steps, several `implementer-senior` slices and a wire change; an orchestrator per batch).

- **Gates.** `Build` 0 errors per slice; test baseline 0 failures (any red test is new). One `Build` or `RunTest` at a
  time; at most two implementing agents at once; the dispatcher builds and runs tests, implementers do not.
- **Order.** Steps 1-4 and 6-8 are text-neutral. Step 5 changes the `tools/list` order (deliberate) and the status
  counters (Q25). Steps 9-11 change behaviour and run after Step 7's parity proof.
- **Migration first.** New members beside old ones; old ones `[Obsolete("Use X")]`; CS0618 warnings are expected.
- **Goldens.** Regenerate `ToolSurfaceGolden` cases only with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` (the run
  writes, then fails by design; re-run without it to go green), and only in Step 5 (all cases: order), Step 10 (the
  `claude-lean+subagenteval` case: union) and Step 11 (cases serving `McpToolsetControl`: its schema hash). Review each
  diff against that step's stated change; any other golden diff is a defect. Generated docs regenerate with
  `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`.
- **DTOs.** Each new record carries the `NEW-DTO:` block in its step in the creating call's `reason`.
- **Live checks.** A server-source change needs a commit, then a restart of the dispatcher's own server (CLAUDE.md,
  Verification), before Step 14.
- **Overlap.** `plan_background_compilation_warmup.md` (APPROVED; peer session "Background compilation warmup" was
  active on 2026-11-30) edits `ServerStdio.cs` and `ServerHttp.cs`; `plan_stateless_http_toolset_enablement.md`
  (APPROVED, not started) names `ServerHttp.cs`, `ServiceRegistrationExtensionsBasic.cs`, `ToolsetService.cs` and
  `TestInstanceLauncher.cs`. Before Steps 5, 9, 10 and 11 run `Git(status)` and `ListAgents`; if another session holds
  one of the step's files, coordinate (`peer-coordination` skill). Baseline pin: the goldens and test results at the
  commit each of Steps 5, 10 and 11 starts from.

Sizing (depth tier 1: 3 files, 10 edits; sweep tier 0: 8 files, 1 operation; `.claude/implementer-tiers.json`):

| Step | Files | Edits (est.) | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1a / 1b / 1c | 3 new / 2 new / 1 new + 2 | 3 / 2 / 3 writes | Common / Common / Server.Advanced | implementer (two at a time) |
| 2, 3, 4 | 3 + test / 1 + test / 2 + test | <10 each | Common, Server.Advanced, Tests.Server | implementer, then test-writer |
| 5 | 5 production + ~6 test files + goldens | >10 | Common, Server.Advanced, tests | implementer-senior, then test-writer |
| 6a-6d | 8 / 8 / 8 / 7 JSON | 1 write per file | Common | implementer-sweep (one operation: write the listed JSON files), two at a time |
| 7 / 8 / 8b | 3 test files / 2 + test / 3 | <10 | tests / Common, Tools.Basic / Common, Tools.Basic, Server.Advanced | test-writer / implementer / implementer |
| 9a / 9b | 5 production / ~10 test files | >10 | Common, Server.Advanced, Tests.Server, Tests.Basic | implementer-senior / test-writer |
| 10a / 10b / 10c | 3 / 3 / ~6 test files | >10 | Server.Advanced, tests | implementer-senior (10a then 10b) / test-writer |
| 11a / 11b / 11c / 11d | 4 / 4 / ~6 / ~6 test files | >10 | Common, Server.Advanced, Tools.Basic, Engines.Basic, tests | implementer-senior x2 / test-writer x2 |
| 12 | 1 test file | <10 | Tests.Server | test-writer |
| 13 | Markdown only | - | docs | main session |
| 14 | none | - | - | dispatcher |

## Steps

### Step 1a - Contract skeleton: toolset model, loader, resolver
- Done: 786dbf21
- Files: `RoslynSentinel.Common/ToolSurface/ToolsetModels.cs` (new), `RoslynSentinel.Common/ToolSurface/ToolsetFileLoader.cs`
  (new), `RoslynSentinel.Common/ToolSurface/ToolsetResolver.cs` (new).
- Depends on: none. Pairs with: Step 1b.
- Effect: text-neutral (new types, no callers).
- Change: three `CreateFile` calls, models first; namespace `RoslynSentinel.Common.ToolSurface` (Q28; Steps 1b and
  every later new file under `RoslynSentinel.Common/ToolSurface/` use it too, and each consuming file adds
  `using RoslynSentinel.Common.ToolSurface;`); several small types in one file
  is the convention here (`ToolsetService.cs` holds `ToolsetChange`). Method bodies and get-only property bodies are
  `throw new NotImplementedException(); // TODO implement (Step 2)` (loader) or `(Step 3)` (resolver); properties use
  an expression body that throws.
  ```csharp
  // ToolsetModels.cs
  public sealed record ToolsetDefinition(string Name, string? Description, IReadOnlyList<string> Extends,
      IReadOnlyList<string> Tools, IReadOnlyList<string> Exclude);
  public enum ToolSurfaceSource { Shipped, File, Inline, ModeAlias }
  public enum ToolsetProblemKind { UnknownName, UnknownToolset, Cycle, InvalidJson, MissingFile, EmptyList,
      WildcardOutsideTools, MoreThanOneSource }
  public sealed record ToolsetProblem(ToolsetProblemKind Kind, string Name, string Source, int? Line,
      IReadOnlyList<string> Candidates);
  public sealed record ToolsetResolveResult(string ToolsetName, ToolSurfaceSource Source,
      IReadOnlySet<string> EnabledToolNames, IReadOnlySet<string> LockedToolNames);
  public sealed record ToolSurfaceChange(IReadOnlyList<string> Names, bool Enabled, bool Changed,
      IReadOnlyList<string> AddedTools, IReadOnlyList<string> RemovedTools, IReadOnlyList<string> Refused,
      IReadOnlyList<string> ActiveTools) : IOperationResult
  {   // same IOperationResult members as ToolsetChange (ToolsetService.cs:26-37): IsError false,
      // Status => Changed ? ResultStatus.Success : ResultStatus.AlreadyInState, Code and Message null, all [JsonIgnore]
  }
  public interface IDeclaredToolCatalog
  {
      IReadOnlyDictionary<string, string> ClassByTool { get; }   // tool name -> declaring class name
      IReadOnlySet<string> WildcardClasses { get; }              // what "*" expands to
  }
  public sealed class ToolsetValidationException(IReadOnlyList<ToolsetProblem> problems)
      : Exception($"{problems.Count} toolset problem(s).")
  { public IReadOnlyList<ToolsetProblem> Problems { get; } = problems; }
  public static class ToolSurfaceNames
  {
      public const string StatusTool = "McpServerStatus";
      public const string ControlTool = "McpToolsetControl";
      public const string Wildcard = "*";
      public const string ClaudeLean = "claude-lean";
      public const string SubAgentChild = "subagent-child";
      public const string PlanStepRunner = "planstep-runner";
      public const string Inline = "inline";
  }

  // ToolsetFileLoader.cs
  public static class ToolsetFileLoader
  {
      public const string ResourcePrefix = "RoslynSentinel.Common.ToolSurface.Shipped.";
      public static IReadOnlyList<string> ShippedNames { get; }
      public static ToolsetDefinition LoadShipped(string name);
      public static ToolsetDefinition? TryLoadShipped(string name);   // null when unknown (resolver's loadByName)
      public static ToolsetDefinition LoadFile(string path);
      public static ToolsetDefinition Parse(string json, string sourceLabel);
      public static ToolsetDefinition FromInlineList(string commaSeparatedNames);
  }

  // ToolsetResolver.cs
  public static class ToolsetResolver
  {
      public static ToolsetResolveResult Resolve(ToolsetDefinition root, ToolSurfaceSource source,
          Func<string, ToolsetDefinition?> loadByName, IDeclaredToolCatalog catalog);
      public static IReadOnlySet<string> ResolveNames(IReadOnlyCollection<string> names,
          Func<string, ToolsetDefinition?> loadByName, IDeclaredToolCatalog catalog);
  }
  ```
  NEW-DTO justifications, one per creating call:
  - `NEW-DTO: ToolsetDefinition (Request, Common)`. Evaluated: `ActiveToolSurface` (resolved snapshot of mode,
    include and exclude; no extends); `TabToolsetState` (persisted names only). Wire impact: none.
  - `NEW-DTO: ToolsetProblem (Item, Common)`. Evaluated: `ConfigurationProblem` (startup-setting scoped, no line or
    source label; Step 10 maps each `ToolsetProblem` to one `ConfigurationProblem`). Wire impact: none.
  - `NEW-DTO: ToolsetResolveResult (Result, Common)`. Evaluated: `ActiveToolSurface` (built after registration, no
    source or locked set); `ToolAllowList` (a name set only). Not an MCP operation result. Wire impact: none.
  - `NEW-DTO: ToolSurfaceChange (Result, Common)`. Evaluated: `ToolsetChange` (`ToolsetService.cs:17-25`, keyed by
    `ToolSetName ToolSet` and `IReadOnlyList<ToolSetName> EnabledToolSets`; reshaping breaks its positional callers, so
    it stays `[Obsolete]` for P2). Wire impact: becomes `McpToolsetControl`'s output in Step 11 (fields `names`,
    `enabled`, `changed`, `addedTools`, `removedTools`, `refused`, `activeTools`; `toolSet`, `enabledToolSets` and
    `unavailableTools` go).
- Done when: `Build` 0 errors.
- Defaults: signatures as written; one-line doc comments; unspecified behaviour is a RESCOPE.
- Lane: `implementer` (D1). Effort: S.

### Step 1b - Contract skeleton: filter and registry
- Done: 1a004c09
- Files: `RoslynSentinel.Common/ToolSurface/ToolSurfaceFilter.cs` (new), `RoslynSentinel.Common/ToolSurface/ToolRegistry.cs` (new).
- Depends on: none. Pairs with: Step 1a.
- Effect: text-neutral.
- Change: two `CreateFile` calls, namespace `RoslynSentinel.Common.ToolSurface` (Q28); bodies
  `throw new NotImplementedException(); // TODO implement (Step 5)`.
  ```csharp
  // ToolSurfaceFilter.cs - the one enabled-name set (Q18); thread-safe (lock); registered once per host from one
  // resolved surface; the controller is its only runtime writer.
  public sealed class ToolSurfaceFilter
  {
      public ToolSurfaceFilter(IEnumerable<string> startupToolNames, IEnumerable<string> lockedToolNames);
      public IReadOnlySet<string> StartupToolNames { get; }   // the resolved startup set, never changes
      public IReadOnlySet<string> LockedToolNames { get; }    // names excluded by the toolset (Q23)
      public IReadOnlySet<string> EnabledToolNames { get; }   // snapshot copy of the current set
      public long Version { get; }                            // bumped on every real change
      public bool IsEnabled(string toolName);
      public bool Set(string toolName, bool enabled);         // true when the set changed; never enables a locked name
  }

  // ToolRegistry.cs - every tool built once, ordered ordinal by declaring class name, then tool name (Q27).
  public sealed class ToolRegistry
  {
      public ToolRegistry(IServiceProvider services, IEnumerable<ToolSurfaceStartupRequest> requests);
      public IReadOnlyList<McpServerTool> Tools { get; }      // built lazily on first read, thread-safe
      public McpServerTool? Find(string toolName);
  }
  ```
- Done when: `Build` 0 errors.
- Defaults: as Step 1a.
- Lane: `implementer` (D1). Effort: S.

### Step 1c - Contract skeleton: startup resolution and registration overloads (Server.Advanced)
- Done: fff8044a
- Files: `RoslynSentinel.Server.Advanced/ToolSurfaceArgs.cs` (new), `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`,
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsAdvanced.cs`.
- Depends on: 1a. Pairs with: Step 2 or Step 3.
- Effect: text-neutral (new members, no callers).
- Change: one `CreateFile` and one `batchEdits` call per existing file; bodies throw as above with `(Step 10)`.
  ```csharp
  // ToolSurfaceArgs.cs
  [StartupSettingGroup(PostConfigure = nameof(ResolveSurface))]   // attribute arguments per StartupSetting.cs:45-50
  public static class ToolSurfaceSettings
  {
      // Step 10 adds the --toolset, --toolset-file and --tools StartupSetting fields here.
      public static ToolsetResolveResult? Resolved { get; }        // null until resolved or when resolution failed
      private static IReadOnlyList<ConfigurationProblem> ResolveSurface();
  }
  public static class LegacyModeToolset
  {
      public static ToolsetResolveResult Build(HashSet<string> activeModes, HashSet<string> includeTools,
          HashSet<string> excludeTools, IReadOnlySet<string> hideTools, IDeclaredToolCatalog catalog);
  }

  // ServiceRegistrationExtensionsBasic.cs / ...Advanced.cs (beside the existing overloads)
  public static IMcpServerBuilder AddRoslynSentinelToolsBasic(this IMcpServerBuilder mcpBuilder,
      IServiceCollection services, ToolsetResolveResult surface);
  public static IMcpServerBuilder AddRoslynSentinelToolsAdvanced(this IMcpServerBuilder mcpBuilder,
      IServiceCollection services, ToolsetResolveResult surface);
  ```
- Done when: `Build` 0 errors (an unused group with no settings may need its first setting in Step 10; if the
  framework rejects an empty group at startup, add the attribute in Step 10 instead and say so in the report).
- Defaults: as Step 1a.
- Lane: `implementer` (D1). Effort: S.

### Step 2 - Loader implementation, embedded resources, git-ignore negation, tests
- Done: cf572c7a
- Files: `RoslynSentinel.Common/ToolSurface/ToolsetFileLoader.cs`, `RoslynSentinel.Common/RoslynSentinel.Common.csproj`,
  `.gitignore`; `RoslynSentinel.Tests.Server/ToolsetFileLoaderTests.cs` (new; test-writer half).
- Depends on: 1a. Pairs with: Step 1c, 3 or 4.
- Effect: text-neutral.
- Change:
  - `.gitignore`: add `!RoslynSentinel.Common/ToolSurface/Shipped/*.json` after line 10 (`*.json`), as the existing
    `!RoslynSentinel.Tests.Harness/ToolSurfaceGolden/*.json` negation does; confirm with
    `git check-ignore -v RoslynSentinel.Common/ToolSurface/Shipped/claude-lean.json` (no output, exit 1).
  - csproj: `<EmbeddedResource Include="ToolSurface\Shipped\*.json" LogicalName="RoslynSentinel.Common.ToolSurface.Shipped.%(Filename)%(Extension)" />`.
  - Parsing: `System.Text.Json` with `new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }`
    in a `private static readonly` field; missing arrays become empty; a missing `name` takes the source label's file
    name without extension; unknown properties are ignored.
  - `ShippedNames`: the assembly's manifest resource names with `ResourcePrefix`, without prefix and `.json`, sorted
    ordinal. `TryLoadShipped`: case-insensitive lookup, null when unknown. `LoadShipped`: unknown throws
    `ToolsetValidationException` with one `ToolsetProblem(UnknownToolset, name, "shipped", null, <NameCandidates matches over ShippedNames>)`
    (`RoslynSentinel.Common/NameCandidates.cs`).
  - `LoadFile`: missing file -> `MissingFile`; invalid JSON -> `InvalidJson` with `Line` = `JsonException.LineNumber + 1`.
    No stack trace or exception text in problems.
  - `FromInlineList`: split on commas, trim, drop empties; name `ToolSurfaceNames.Inline`; every entry to `Tools`;
    an empty result throws `EmptyList`.
- Tests (`ToolsetFileLoaderTests`): `Parse_MinimalFile_DefaultsEmptyCollections`; `Parse_InvalidJson_ReportsLine`
  (`Kind == InvalidJson`, `Line == 3` for a fixture whose error is on line 3); `LoadFile_Missing_IsMissingFile`;
  `FromInlineList_TrimsAndDropsEmpty` (`" A, ,B "` -> `["A","B"]`); `FromInlineList_Empty_IsEmptyList`;
  `LoadShipped_UnknownName_HasCandidates` (`claude-lea` -> `UnknownToolset`, `Candidates` contains `claude-lean`;
  `Assume.That(ShippedNames, Is.Not.Empty)` until Step 6 lands).
- Done when: `Build` 0 errors; `git check-ignore` as above prints nothing; the dispatcher runs
  `FullyQualifiedName~ToolsetFileLoaderTests` (Tests.Server), all green.
- Defaults: no file-system globbing beyond the csproj line.
- Lane: `implementer` (D1), then `test-writer`. Effort: S.

### Step 3 - Resolver implementation and tests
- Done: 8088e396
- Files: `RoslynSentinel.Common/ToolSurface/ToolsetResolver.cs`, `RoslynSentinel.Tests.Server/ToolsetResolverTests.cs` (new).
- Depends on: 1a. Pairs with: Step 2 or Step 4.
- Effect: text-neutral.
- Change: `Resolve` in this order:
  1. Walk `extends` depth first via `loadByName`; a revisit on the current path is a `Cycle` problem; a null load is
     `UnknownToolset`.
  2. Expand each entry of every `tools` and `exclude` list: a key of `catalog.ClassByTool` (ordinal) is that tool; else
     a value of it (class name, case-insensitive) is all that class's tools; `"*"` in `tools` is every tool of
     `catalog.WildcardClasses`; `"*"` in `exclude` is `WildcardOutsideTools`; anything else is `UnknownName` with
     `NameCandidates` matches over tool and class names.
  3. `EnabledToolNames` = union of the chain's `tools` minus union of the chain's `exclude`, plus
     `ToolSurfaceNames.StatusTool` unless an `exclude` names it. `LockedToolNames` = the expanded `exclude` union.
  4. Collect all problems, then throw one `ToolsetValidationException`.
  `ResolveNames` (runtime and `--toolsets`): each entry resolves as tool (ordinal), then class (case-insensitive), then
  toolset (via `loadByName`, case-insensitive, its full chain's enabled names) (Q22); an entry matching none is
  `UnknownName` with candidates over tool, class and shipped toolset names; the result never adds `StatusTool`.
- Tests (`ToolsetResolverTests`, fake `IDeclaredToolCatalog` with 2 classes x 2 tools and a fake loader):
  `ClassShorthand_ExpandsToItsTools`, `ClassName_IsCaseInsensitive`, `Wildcard_ExpandsToWildcardClasses`,
  `Wildcard_InExclude_IsAProblem`, `Extends_UnionsThenExcludesAcrossChain`, `Extends_UnknownToolset_IsAProblem`,
  `Cycle_IsAProblem`, `UnknownNames_AllReportedWithCandidates` (two unknowns -> two problems with candidates),
  `StatusTool_AddedUnlessExcluded`, `Excluded_AreLocked` (`LockedToolNames` equals the expanded exclude),
  `ResolveNames_ToolsetEntry_ExpandsItsChain`, `ResolveNames_ToolBeatsToolsetOfSameName` (Q22),
  `ResolveNames_NeverAddsStatusTool`. Asserts on sets, kinds and lists.
- Done when: `Build` 0 errors; the dispatcher runs `FullyQualifiedName~ToolsetResolverTests`, all green.
- Defaults: result sets use `StringComparer.Ordinal`.
- Lane: `implementer` (D1), then `test-writer`. Effort: S.

### Step 4 - Declared tool catalog in Server.Advanced
- Done: 2f3676eb
- Files: `RoslynSentinel.Server.Advanced/DeclaredToolCatalog.cs` (new), `RoslynSentinel.Server.Advanced/ServerStartupHelpers.cs`,
  `RoslynSentinel.Tests.Server/DeclaredToolCatalogTests.cs` (new).
- Depends on: 1a. Pairs with: Step 2 or Step 3.
- Effect: text-neutral.
- Change: `public sealed class DeclaredToolCatalog : IDeclaredToolCatalog` with a lazily built static `Instance`:
  - Assemblies: `Assembly.Load` every entry of `typeof(ToolClassRegistry).Assembly.GetReferencedAssemblies()` whose name
    starts with `RoslynSentinel.Tools.` (the `ChainEvalToolSurface.LoadToolAssemblies` pattern, Tests.ModelEval `:106`).
  - `ClassByTool`: `McpToolSchemaPatcher.DiscoverAllDeclaredTools(<those assemblies>)` (`McpToolSchemaPatcher.cs:255`),
    tool name -> class name.
  - `public IReadOnlyList<Type> ToolClassTypes` (not on the interface): every `[McpServerToolType]` class in those
    assemblies, sorted ordinal by `Type.Name`; `public IReadOnlyList<Type> TypesIn(params Assembly[] assemblies)`
    filters it.
  - `WildcardClasses`: extract the class set `--mode=all` activates into
    `internal static IReadOnlySet<string> ServerStartupHelpers.AllModeClasses()`: the modes `ParseArgs` puts in
    `activeModes` for `all` (`ServerStartupHelpers.cs:74-90`: every `ModeToToolClasses` key not in
    `ToolClassRegistry.ExclusiveModes` or `ToolClassRegistry.OptInModes`) passed to
    `ResolveActiveToolClasses(activeModes, ToolClassRegistry.ModeToToolClasses, <empty>, <empty>)` (`:296`). `ParseArgs`
    calls the same mode-list helper.
- Tests (`DeclaredToolCatalogTests`): `CoversEveryToolsAssemblyTool_ExcludesTestAssemblies` (no type from a
  `RoslynSentinel.Tests.*` assembly; every `ClassByTool` value names a type in `ToolClassTypes`),
  `ClassesSortedOrdinal`, `WildcardEqualsModeAllExpansion` (equals `ResolveActiveToolClasses` over the modes
  `ParseArgs(new[] { "--mode=all" }, allModes, out _, out var activeModes, out _, out _, out _, out _, out _)` yields,
  where `allModes` is the set `ServerStdio` builds from `ToolClassRegistry.ModeToToolClasses` keys (`ServerStdio.cs:22`);
  signature `ServerStartupHelpers.cs:52`).
- Done when: `Build` 0 errors; the dispatcher runs `FullyQualifiedName~DeclaredToolCatalogTests`, all green.
- Defaults: `ParseArgs` behaviour unchanged (extraction only).
- Lane: `implementer` (D1), then `test-writer`. Effort: S.

### Step 5 - Register every class, build every tool once, sort; served names unchanged
- Done: 13c96e7f, de24ec41, 30af6eb6, 0e143b96, 8a8223a0
- Files: `RoslynSentinel.Common/ToolSurface/ToolRegistry.cs`, `RoslynSentinel.Common/ToolSurface/ToolSurfaceFilter.cs`,
  `RoslynSentinel.Common/ToolSurface/ToolSurfaceStartupPopulation.cs`,
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`,
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsAdvanced.cs`; tests (test-writer half):
  `RoslynSentinel.Tests.Server/ToolSurfaceStartupPopulationTests.cs`, `ToolClassSelectionTests.cs`,
  `RoslynSentinel.Tests.Harness/ToolSurfaceParityTests.cs`, `RoslynSentinel.Tests.Harness/ToolManifestListToolsTests.cs`,
  the status-counter tests (`McpServerStatusToolsetCountTests.cs`, Tests.Tools.Basic); regenerated goldens under
  `RoslynSentinel.Tests.Harness/ToolSurfaceGolden/` and `RoslynSentinel.Tests.ModelEval/ToolSurfaceGolden/`.
- Depends on: 1b, 4.
- Effect: behaviour-changing: `tools/list` sorted by class then tool name (Q27); `McpServerStatus` reports the
  `list_changed` counters in every mode (Q25); `--mode=WholeFileWrite` starts (Q9). Served tool names are unchanged
  for every other surface.
- Change:
  - `ToolRegistry`: builds every tool of every request's types with `McpToolSchemaPatcher.CreateSentinelTool` (no allow
    list), sorted by declaring type name, then `ProtocolTool.Name`, ordinal. `ToolSurfaceFilter`: implement Step 1b.
  - `ToolSurfaceStartupPopulation.PostConfigure` (`:41`): add `registry.Tools.Where(t => filter.IsEnabled(t.ProtocolTool.Name))`
    on every call (not cached), replacing the `Lazy` over `BuildStartupTools`. The constructor takes `ToolRegistry` and
    `ToolSurfaceFilter` instead of the requests and `ToolAllowList?`; it still never resolves the controller.
  - Registration: `RegisterRoslynSentinelToolsBasic` (`:335`) registers `DeclaredToolCatalog.Instance.TypesIn(typeof(ServerStatusTools).Assembly)`
    and `AddRoslynSentinelToolsAdvanced` (`ServiceRegistrationExtensionsAdvanced.cs:50`) the Tools.Advanced and
    Tools.Experimental types, each through `AddStartupToolClasses` (`:488`), so a Basic-only host serves no Advanced tool
    (the 3 `basic-*` goldens stay name-identical). `ToolRegistry` is registered once (`TryAddSingleton`) over all
    `ToolSurfaceStartupRequest`s.
  - Filter, registered once: the Basic method computes today's served names for Basic types and stores them in a
    builder singleton (`ToolSurfaceFilterBuilder`, internal to Server.Advanced, new); the Advanced method adds today's
    served names for Advanced types; the `ToolSurfaceFilter` singleton is a factory over the builder's final set
    (today's served names = tool names of `SelectStartupToolTypes(...)` classes, same arguments as today, intersected
    with today's `toolAllowList` when non-null). Locked names on the legacy path: the `--hide-tools` names (so a
    hidden `WriteFile` is locked) and the tools of `--exclude-tools` classes (today's toolset behaviour, Q23). `ToolAllowList` stays registered for its other readers until Step 9.
  - Dependencies: ValidateOnBuild now constructs every class. The only required conditional dependency is
    `ToolsetControlTools(ToolsetService)` (`ToolsetControlTools.cs:17`): register `ToolsetService` in every mode (Q25),
    outside claude-lean with an empty supported-class set. `IKnownToolClassNames` stays conditional (optional parameter,
    `TestInstanceLauncher.cs:46`).
  - Tests: `ToolSurfaceStartupPopulationTests.BuildStartupTools_FollowsRequestTypeMethodOrder_AndTheAllowList` (`:55`)
    becomes `Tools_OrderedByClassThenToolNameOrdinal`; `ToolClassSelectionTests.SelectStartupToolTypes_KeepsTableOrderAndNeverReordersByActiveSet`
    (`:103`) asserts selection only (order is the registry's); `Mode_WholeFileWrite_Alone_FailsHostValidation_Today`
    becomes `Mode_WholeFileWrite_Alone_Starts` with a new golden case `mode-WholeFileWrite`;
    `ToolManifestListToolsTests.ListTools_WritesTheServedStartupNames` (`:78`) follows the new order; status-counter
    tests expect non-null counters outside claude-lean.
  - Goldens: `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Harness, filter: "FullyQualifiedName~ToolSurface",
    environment: {ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN: "1"})`, the same for `RoslynSentinel.Tests.ModelEval` with
    `filter: "FullyQualifiedName~EvalToolSurfaceParityTests"`, then both without the variable. Every case must differ in
    order only (same name set), plus the new `mode-WholeFileWrite` case.
- Done when: `Build` 0 errors; second golden runs green; the dispatcher runs the full Tests.Server, Tests.Tools.Basic,
  Tests.Harness and Tests.ModelEval (non-live) projects, all green, and records each project's duration against the
  run before the step (47 Basic-registration callers in 41 files now build every Basic tool).
- Defaults: a name-set difference in any golden, or a project slower by more than 20 percent, stops the step
  (RESCOPE); never accept a name difference by regenerating.
- Lane: `implementer-senior` (DI ordering), then `test-writer`. Effort: M.

### Step 6 - Author the shipped toolset files
- Done: c17b661e, dd46e3d5, 33a65485, 4235d668
- Files: `RoslynSentinel.Common/ToolSurface/Shipped/*.json` (new, 31). Mode files follow `ModeToToolClasses` key order,
  skipping the `claude-lean` key (25 mode files). 6a: `all` plus the first 7 mode files; 6b: the next 8 mode files;
  6c: the next 8; 6d: the last 2 mode files plus `claude-lean`, `subagent-child`, `eval-lean`, `eval-full`,
  `planstep-runner`.
- Depends on: 2 (csproj glob and `.gitignore` negation). Two slices at a time.
- Effect: text-neutral (embedded data; no production reader yet).
- Change: one `Write` per file, content per the "Shipped files" table, `"name"` equal to the file name. Mode files copy
  the `ModeToToolClasses` entry (`ToolClassRegistry.cs:248` onward) verbatim into `tools`.
- Done when: `Build` 0 errors; `Git(status)` lists the new files as untracked (not ignored).
- Defaults: no `description` unless the mode has a doc comment in `ModeToToolClasses`.
- Lane: `implementer-sweep` (one operation: write the listed JSON files; sweep tier 0, at most 8 files). Effort: S.

### Step 7 - Parity proof and generated catalog
- Done: f7ab251a
- Files: `RoslynSentinel.Tests.Harness/ToolSurfaceGolden.cs` (add a name reader), `RoslynSentinel.Tests.Harness/ToolsetSurfaceParityTests.cs`
  (new), `RoslynSentinel.Tests.ModelEval/EvalToolsetParityTests.cs` (new), `RoslynSentinel.Tests.Server/ArchitectureDocFreshnessTests.cs`;
  output `docs/generated/toolsets/*.txt` (new).
- Depends on: 3, 5, 6. Pairs with: Step 8.
- Effect: text-neutral.
- Change:
  - `ToolSurfaceGolden`: `public static IReadOnlyList<string> ReadCaseNames(string goldenFolder, string caseName)`
    (new): the tool names of one committed case file (the format `AssertMatchesGolden` writes, `:134` onward).
  - `ToolsetSurfaceParityTests` (Tests.Harness): one `[TestCaseSource]` over the shipped mode files plus
    `claude-lean` and `subagent-child`; for each, `ToolsetResolver.Resolve(ToolsetFileLoader.LoadShipped(name),
    ToolSurfaceSource.Shipped, ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance).EnabledToolNames` equals,
    as a set, the golden case's names. Membership check (verified 2026-11-30 on `mode-NamedArguments.txt`: line 1 is
    `McpServerStatus`): every server golden lists `McpServerStatus`, which the resolver adds; only `mode-claude-lean`
    and `subagent-child` list `McpToolsetControl`, which only `claude-lean.json` names. Mapping: mode file `<key lowercased>` -> case `mode-<key>` (case-insensitive key
    match, e.g. `admin` -> `mode-Admin`); `all` -> `mode-all-advanced`; `claude-lean` -> `mode-claude-lean`;
    `subagent-child` -> `subagent-child`. Plus `PlanStepRunner_EqualsTheRunnerSurface` (equals
    `AgentToolAllowLists.PlanStepRunnerSurface`), `ShippedNames_CountMatchesModesPlusSix` and
    `EveryShippedFile_ParsesAndResolves`.
  - `EvalToolsetParityTests` (Tests.ModelEval): `eval-lean` equals `ChainEvalToolSurface.LeanAllowList` (19 names) and
    contains neither `McpServerStatus` nor `McpToolsetControl` (`EvalLean_ServesNoStatusOrControlTool`, Q20);
    `eval-full` equals the names of case `eval-Harness default, toolset=full` (file
    `eval-Harness_default__toolset_full.txt`).
  - Catalog, inside `ArchitectureDocFreshnessTests` (its `RegenerateWhenRequested` `:82` and `AssertCommittedFileIsFresh`
    `:95` are private and stay so): one regenerate test and one `[Category("Ratchet")]` freshness test, each a
    `[TestCaseSource]` over `ToolsetFileLoader.ShippedNames`, writing `toolsets/<name>.txt` (resolved names, ordinal,
    one per line); `RegenerateWhenRequested` creates the subfolder of a relative file name.
- Done when: `Build` 0 errors; the dispatcher runs `FullyQualifiedName~ToolsetSurfaceParityTests` (Tests.Harness) and
  `FullyQualifiedName~EvalToolsetParityTests` (Tests.ModelEval), all green; runs `ArchitectureDocFreshnessTests` once with
  `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1` and once without, second all green. A mismatch is fixed in the JSON file,
  never in a golden.
- Defaults: set equality, not order (order is the registry's, proven in Step 5).
- Lane: `test-writer`. Effort: M.

### Step 8 - Typed candidates on configuration problems
- Done: a609fa30, 032672fc
- Files: `RoslynSentinel.Common/Configuration/StartupSettings.cs`, the status DTO that carries configuration problems
  (the `McpServerStatus` configuration section in `RoslynSentinel.Tools.Basic/ServerStatusTools.cs`; confirm with
  `Search(mode: references, query: "ConfigurationProblem", projectName: "RoslynSentinel.Tools.Basic")`), and the
  Tests.Basic fixture asserting `ConfigurationProblem` (`Search(mode: references, query: "ConfigurationProblem", includeTests: true, projectName: "RoslynSentinel.Tests.Basic")`).
- Depends on: none. Pairs with: Step 7.
- Effect: text-neutral (new optional field, null everywhere until Step 10).
- Change: `public sealed record ConfigurationProblem(ConfigurationProblemKind Kind, string? SettingName, string? Flag,
  string? EnvName, string? RawValue, string? Expected, IReadOnlyList<string>? Candidates = null);`;
  `StartupSettings.DescribeProblems` appends the candidates when present; the status DTO carries the list as a typed
  field. Extending an existing DTO needs no `NEW-DTO`; wire impact: one optional field in `McpServerStatus`'s
  configuration problems.
- Tests: `ConfigurationProblem_Candidates_DefaultNull_AndCarriedToStatus`.
- Done when: `Build` 0 errors; the dispatcher runs the touched fixture, all green.
- Defaults: JSON omits a null `candidates`.
- Lane: `implementer` (D1). Effort: S.

### Step 8b - One definition for the surface names
- Done: 17679633
- Files: `RoslynSentinel.Tools.Basic/ServerStatusTools.cs` (`ToolName`, `:14`), `RoslynSentinel.Common/ToolsetCatalog.cs`
  (`ControlToolName`, `:30`), `RoslynSentinel.Server.Advanced/ToolClassRegistry.cs` (`ClaudeLeanMode`, `:25`).
- Depends on: 1a. Pairs with: Step 7.
- Effect: text-neutral.
- Change: each constant becomes `= ToolSurfaceNames.<StatusTool|ControlTool|ClaudeLean>` (checklist item 2).
- Done when: `Build` 0 errors.
- Defaults: no renames.
- Lane: `implementer` (D1). Effort: S.

### Step 9 - The filter becomes the runtime state
- Done: b22263d3, af4db85d, 686b225f, f54d6dde
- Files (9a production): `RoslynSentinel.Common/ToolSurface/ToolSurfaceController.cs`, `RoslynSentinel.Common/ToolsetService.cs`,
  `RoslynSentinel.Common/ToolAllowList.cs`, `RoslynSentinel.Common/ActiveToolSurface.cs`, the `WriteToolAdviceHelper`
  file (`Search(mode: class, query: "WriteToolAdviceHelper")`); registration lines in
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`. (9b tests): Tests.Server
  `ToolSurfaceFilterTests.cs` (new), `ToolSurfaceCacheTests.cs`, `ClaudeLeanModeTests.cs` (`:102-176`, `:327-374`),
  `WriteToolAdviceHelperTests.cs`, `McpServerStatusWireSizeTests.cs` (`:87-94`); RoslynSentinel.Tests
  `EditImpactToolNamesTests.cs`, `SurfaceAwareHintsBuildTestingTests.cs`, `CallableToolHintLiveSurfaceTests.cs`,
  `RejectedSnippetEditTests.cs` (each constructs `ActiveToolSurface` or `WriteToolAdviceHelper`).
- Depends on: 5, 7.
- Effect: behaviour-changing: `ActiveToolSurface.allowedToolNames` and write-tool advice are per-tool in every mode
  (today a null allow list means "whole class" outside claude-lean and with no `--hide-tools`,
  `ServiceRegistrationExtensionsBasic.cs:400`, `:406-414`); `McpServerStatus` shows the allowed names in every mode.
  Enabling a claude-lean group still serves the same tools.
- Change:
  - `ToolSurfaceController` constructor (`:49-50`): append optional trailing parameters
    `ToolRegistry? registry = null, ToolSurfaceFilter? filter = null` (the comment at `:44-47` forbids a second
    constructor; existing direct constructions in 12 test files compile unchanged). New
    `public ToolSurfaceChange ApplyNames(IReadOnlyCollection<string> toolNames, bool enabled)`: read
    `_serverOptions.Value.ToolCollection` before any `filter.Set` (so the options build cannot pre-add the tool); for
    each name, `filter.Set`; enable adds `registry.Find(name)` to the live collection, disable removes it; one
    `DeferChangedEvents` scope (one `tools/list_changed`); refuses to disable `ToolSurfaceNames.StatusTool` and
    `ToolSurfaceNames.ControlTool` and to enable a `filter.LockedToolNames` entry (all listed in `Refused`); throws
    `InvalidOperationException` when constructed without registry or filter. Snapshot attribution: a tool added by
    `ApplyNames` has `Origin = RuntimeToolset` and no toolset name; `RuntimeToolNames` (`:248`) = filter enabled minus
    filter startup; `RuntimeToolSets` lists only sets switched through the old `ApplyToolset`.
  - `ApplyToolset(ToolSetName, ...)` (`:134`) keeps its body (its 18 `createTool` tests in
    `ToolSurfaceControllerApplyTests` stay valid) and becomes `[Obsolete("Use ApplyNames")]`.
  - `ToolsetService.SetEnabled(ToolSetName, bool)` (`:142`): unchanged body, `[Obsolete]`.
  - `ToolAllowList` `[Obsolete("Use ToolSurfaceFilter")]`; its remaining readers after Step 5,
    `McpToolSchemaPatcher.ToolMethodsOf(type, allowList)` (`:139`) and `ToolSurfaceController.BuildStartupTools` (`:72`),
    become `[Obsolete]` too (P2 deletes them); the two registration lines that build and register it
    (`ServiceRegistrationExtensionsBasic.cs` `toolAllowList` block, about `:366-381`) are removed.
    `ActiveToolSurface` and `WriteToolAdviceHelper` keep their
    constructor shapes; the registration passes `filter.EnabledToolNames` where it passed `toolAllowList?.ToolNames`
    (about 25 `new ActiveToolSurface(` sites in 20 files and about 12 `new WriteToolAdviceHelper(` sites keep compiling;
    only the registration call changes). Registration stops registering `ToolAllowList`.
  - Tests: `ToolSurfaceFilterTests`: `Enable_ServesNames_OneListChanged`, `Disable_StartupTool_Removes`,
    `Disable_StatusTool_Refused`, `Disable_ControlTool_Refused`, `Enable_LockedName_Refused` (Q23),
    `RepeatedApply_NoOp` (`Changed == false`), `ToolSurfaceChange_SerializesWithoutStatusFields` (like
    `ResultStatusTests.cs:404-414`). Update the listed fixtures to the per-tool behaviour (assert on names).
- Done when: `Build` 0 errors (CS0618 expected); the dispatcher runs the full Tests.Server and RoslynSentinel.Tests
  projects plus the Tests.Harness golden run without regeneration, all green.
- Defaults: unknown names in `ApplyNames` are ignored (validation is the resolver's, Step 11).
- Lane: `implementer-senior` (9a), then `test-writer` (9b). Effort: M.

### Step 10 - Startup resolves through toolset files; new flags; `--mode` union
- Done: 1a8193be, 2c8c59d6, 2e66c689, ec724b43
- Files (10a): `RoslynSentinel.Server.Advanced/ToolSurfaceArgs.cs`, `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`,
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsAdvanced.cs`. (10b): `ServerStdio.cs`, `ServerHttp.cs`,
  `ServerStartupHelpers.cs`. (10c tests): `ToolSurfaceArgsTests.cs` (new), `ClaudeLeanModeTests.cs` (`ParseArgs_*`
  exclusivity, `:178-201`), `ExperimentalModeTests.cs` (`ParseArgs_All_DoesNotExpandToExperimental` stays; union
  cases), `KnownArgSetsTests.cs` (Tests.ModelEval); regenerated `docs/generated/configuration.md` and the
  `claude-lean+subagenteval` golden.
- Depends on: 1c, 3, 4, 8, 9. 10a before 10b (10b calls 10a's members).
- Effect: behaviour-changing. `--toolset`, `--toolset-file`, `--tools` exist. More than one surface flag, or an unknown
  name in them, is a configuration problem (`Kind == PostConfigure`, typed `Candidates`); the server halts and serves
  only `McpServerStatus` (Q24). A `--mode` list is the union of the mode files (Q12); the rest of the legacy path is
  unchanged (Q26).
- Change:
  - `ToolSurfaceSettings` (10a): three `StartupSetting` fields via `StartupSetting.Custom<string?>(flag, env, defaultValue: null, defaultText, parse, expected, description, scope, kind)`
    (`StartupSetting.cs:258`) for `--toolset`, `--toolset-file`, `--tools`; `parse` accepts any non-empty string (names
    are resolved in `ResolveSurface`, which has the catalog). `ResolveSurface` (the group's `PostConfigure`): reads the
    three settings and `ServerHostSettings` (`ModeSetting`, `ModesSetting`, `IncludeToolsSetting`, `ExcludeToolsSetting`,
    `HideToolsSetting`); more than one new flag -> `MoreThanOneSource`; one new flag -> `ToolsetResolver.Resolve` over
    `TryLoadShipped`/`LoadFile`/`FromInlineList` with `DeclaredToolCatalog.Instance`; none -> `LegacyModeToolset.Build`;
    stores `Resolved` (null on failure) and returns one `ConfigurationProblem(PostConfigure, <setting name>, <flag>, null, problem.Name, null, problem.Candidates)`
    per `ToolsetProblem`. A failure resets only this group (framework behaviour, `StartupSettings.cs:369`), not
    `ServerHostSettings`. Framework facts this relies on: a group's `PostConfigure` runs only when one of its settings
    is in the scope `ConfigureAll` was called with (`StartupSettings.cs:112-143`, `touchedGroups`), and every group's
    values are applied before any `PostConfigure` runs (so `ServerHostSettings.*Setting.Value` is current). Declare the
    three settings with the same scope as `ServerHostSettings.ModeSetting`, so both `ServerStdio.cs:44` and
    `ServerHttp.cs:32` (`SettingScope.Server`) run the hook; `ResolveSurface` runs even when none of the three flags is
    given (it then takes the legacy path).
  - `LegacyModeToolset.Build` (10a): today's semantics (Q26): the names today's registration serves for these inputs
    (the Step 5 filter-builder computation over `SelectStartupToolTypes` and the claude-lean allow list, with unknown
    modes ignored and `Toolset1`/`--modes` expanded as `ParseArgs` does), except that a list of several modes unions
    each mode's served names; `LockedToolNames` = hidden names plus excluded classes' tools; `Source = ModeAlias`.
  - Registration (10a): the Step 1c overloads set the filter from `surface.EnabledToolNames`/`LockedToolNames`
    (registered once). The old overloads (`ServiceRegistrationExtensionsBasic.cs:48`, `ServiceRegistrationExtensionsAdvanced.cs:50`)
    call `LegacyModeToolset.Build` and the new overload; `[Obsolete("Use the ToolsetResolveResult overload")]`. No
    caller moves in P1.
  - Startup (10b): `ServerStdio.cs:41` and `ServerHttp.cs:26` read `ToolSurfaceSettings.Resolved` after `ConfigureAll`
    and call the new overloads; when it is null, the surface is `{McpServerStatus}` with `Source = ModeAlias` and name
    `halted`. `HandleNoActiveTools` and `HandleListTools` take the resolved surface. `ConsoleMode.WriteStartupDump` keeps
    subtracting runtime-enabled tools (owner ruling 2026-11-30, CLOSED.md).
- Tests (`ToolSurfaceArgsTests`, in-process hosts like `ClaudeLeanModeTests.ListToolNamesAsync`):
  `Tools_ServesExactlyThoseAndStatus` (`--tools=ReadFile,GetFileOutline` -> those 2 + `McpServerStatus`),
  `TwoSurfaceFlags_IsProblem_AndHalts` (`Kind == PostConfigure`, `Halted == true`, served = `{McpServerStatus}`),
  `ToolsetFile_ExtendsAndExclude`, `ModeList_IsUnion` (`--mode=claude-lean,subagenteval` serves `SubAgentEval`),
  `UnknownToolset_HasCandidates` (`--toolset=claude-lea` -> `Candidates` contains `claude-lean`),
  `UnknownMode_StaysAWarning` (`--mode=Refactoring`, Q26), `SubAgentChildToolset_LocksSubAgent` (Q23),
  `LegacyExcludeAndHide_AreLocked` (today's child arguments `--mode=claude-lean --exclude-tools=SubAgentTools,SubAgentEvalTools --hide-tools=WriteFile`,
  `SubAgentChildServerLauncher.cs:32-68`: `ApplyNames(["SubAgent","WriteFile"], true)` lists both in `Refused`),
  `ResolveSurface_RunsUnderStdioAndHttpScopes`. Fixture setup: each test drives
  `StartupSettings.ConfigureAll(args, typeof(ServerStdio).Assembly, <scope>)` the way `McpServerStatusWireSizeTests.SetUp`
  does (`McpServerStatusWireSizeTests.cs:23`), which overwrites `ToolSurfaceSettings.Resolved` and
  `StartupSettings.LastReport` (process-wide statics), then builds the host from `Resolved`; TearDown resets
  `LastReport` as `McpServerStatusWireSizeTests.cs:33` does (an empty `ConfigureAll`), which also re-runs
  `ResolveSurface` and so overwrites `Resolved`; the fixture is `[NonParallelizable]` with a comment saying why
  (CLAUDE.md). Update
  `ParseArgs_*` exclusivity tests to the union; regenerate the `claude-lean+subagenteval` golden and
  `configuration.md`.
- Done when: `Build` 0 errors; the dispatcher runs the full Tests.Server project, the Tests.Harness golden run (only
  the one deliberate case changed) and `KnownArgSetsTests` (Tests.ModelEval), all green.
- Defaults: setting and env names follow `ServerHostSettings`' naming; help text facts only.
- Lane: `implementer-senior` (10a, then 10b), then `test-writer` (10c). Effort: M.

### Step 11 - `McpToolsetControl(names)`, `--toolsets` names, tab state, hints
- Done: fcfd9093, f5bf403b, abe3b8bb, 3e163a53, f10650eb, 96afcf87, 5df78407
- Files (11a): `RoslynSentinel.Common/ToolsetService.cs`, `RoslynSentinel.Common/TabToolsetState.cs`,
  `RoslynSentinel.Server.Advanced/ServerStartupHelpers.cs` (`ParseToolsets` `:122`, `ApplyStartupToolsets` `:149`),
  `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs` (`UnknownToolError`, `:91-133`). (11b):
  `RoslynSentinel.Tools.Basic/ToolsetControlTools.cs`, `RoslynSentinel.Tools.Basic/ServerStatusTools.cs`
  (`DescribeHowToEnable`, `:285`), `RoslynSentinel.Tools.Basic/AdminTools.cs` (`McpServerControlTool` `:563-619`,
  `ApplyStopToolsets` `:715`), `RoslynSentinel.Engines.Basic/TestInstanceLauncher.cs` (`ValidateToolSelection` `:542`).
  (11c tests, Tests.Server): `McpToolsetControlTests.cs`, `StartupToolsetRestoreTests.cs`, `TabToolsetStateStoreTests.cs`,
  `ActiveToolSurfaceLiveTests.cs`, `ToolSurfaceControllerWiringTests.cs`. (11d tests): Tests.Tools.Basic
  `AdminToolsTests.cs`, `McpServerStatusToolsetCountTests.cs`, `McpServerStatusToolListingTests.cs`,
  `TestCategoryTaggingToolTests.cs`, `ToolClassRegistrationTests.cs` (`:38`); Tests.Basic `ResultStatusTests.cs`
  (`ToolsetChange_ChangedMapsToSuccessOrAlreadyInState_AndSerializationHasNoStatusFields`, `:404`);
  `TestInstanceLauncherTests.cs`; regenerated goldens of the cases that serve `McpToolsetControl`.
- Depends on: 9, 10.
- Effect: behaviour-changing (wire). `McpToolsetControl` takes `names: string[]` and `enabled`, returns
  `ToolSurfaceChange`, and has a one-sentence description. An unknown entry returns `InvalidArgument` listing the
  unknown names with candidates and changes nothing. `--toolsets` takes names; an unknown one is a configuration
  problem. Tab state saves resolved tool names. Hints for a registered-but-disabled tool name
  `McpToolsetControl(names: ["<tool>"])` when the control tool is served, else `McpServerStatus`.
- Change:
  - `ToolsetService` (11a): new `public ToolSurfaceChange SetEnabled(IReadOnlyCollection<string> names, bool enabled)`:
    `ToolsetResolver.ResolveNames(names, ToolsetFileLoader.TryLoadShipped, catalog)` then `controller.ApplyNames`;
    new `public event Action<IReadOnlyList<string>, IReadOnlyList<string>>? RuntimeNamesChanged` (enabled and disabled
    names relative to `filter.StartupToolNames`). The catalog arrives as an optional trailing constructor parameter
    `IDeclaredToolCatalog? catalog = null` (8 constructions in 7 files compile unchanged; the registration passes
    `DeclaredToolCatalog.Instance`; a null catalog makes the names overload throw `InvalidOperationException`).
  - `TabToolsetState` (11a, positional record, `TabToolsetState.cs:8`): `EnabledToolSets` (JSON `enabledToolSets`)
    now holds enabled tool names; add `IReadOnlyList<string>? DisabledTools = null`. New
    `TabToolsetStateStore.Save(IReadOnlyList<string> enabledTools, IReadOnlyList<string> disabledTools)` beside the enum
    `Save` (`:126`, `[Obsolete]`); new `IReadOnlyList<string> ConfiguredEnabledTools` and `ConfiguredDisabledTools` beside
    `ConfiguredToolSets` (`:42`, `[Obsolete]`). Restore applies them, dropping names the registry lacks with one warning
    (old group names such as `git` fall out here).
  - `ParseToolsets`/`ApplyStartupToolsets` (11a): names through `ResolveNames`; unknown names become configuration
    problems as in Step 10; restore reads the new store members.
  - `UnknownToolError` (11a) and `DescribeHowToEnable` (11b): decide by `registry.Find(name) != null && !filter.IsEnabled(name)`
    instead of `ToolsetCatalog.FindSet`; use the hint mechanism current at the step's HEAD (`ToolCallHint` at
    `CallToolFailureHandler.cs:111` today; a typed response-hint slot may have landed, plan
    `plan_typed_response_hints_slot.md`); wording facts and options only (`reference_tool_error_text_facts_options_policy.md`).
  - `McpToolsetControlTool` (11b, `ToolsetControlTools.cs:22-36`): `[McpServerTool(Name = ToolSurfaceNames.ControlTool)]`;
    parameter `[Description("Tool, class or toolset names.")] string[] names` replaces `ToolSetName toolSet`;
    description: "Enables or disables tools on this server's surface by tool, class or toolset name;
    McpServerStatus(toolListing: inactive) lists the disabled tools."
  - `McpServerControlTool` `toolsets` parameter (11b): passes names through unchanged (the child resolves them);
    `ApplyStopToolsets` passes the runtime-enabled names as `--toolsets=<names>`. `ValidateToolSelection` (11b) checks
    toolsets as non-empty names only (Q4).
  - Schema: run `scripts/Measure-ToolSchemaCost.ps1` before and after; record both totals in the commit message.
- Tests: `McpToolsetControlTests.Names_ToolClassAndToolsetEntries_Enable`, `.UnknownEntry_InvalidArgumentWithCandidates`
  (error code and candidate list), `.Schema_HasNamesArray_NoEnum` (input schema `names` is an array of strings);
  `TabToolsetStateStoreTests.SaveLoad_RoundTripsResolvedToolNames`;
  `StartupToolsetRestoreTests.UnregisteredName_DroppedWithOneWarning` (warning count 1). Delete
  `Catalog_EveryToolIsDeclared_AndTheDescriptionNamesEverySetAndTool` (`:267`); the `Declaration_*`/`ParameterEdit_*`
  enum calls become `names` calls with the same served-name asserts; `ResultStatusTests` gains the `ToolSurfaceChange`
  case beside the `ToolsetChange` one; update the other listed fixtures to names. Regenerate the goldens of cases
  serving `McpToolsetControl` (the claude-lean cases and `subagent-child`) and check the diff is the
  `McpToolsetControl` hash line only.
- Done when: `Build` 0 errors; the dispatcher runs the full Tests.Server, Tests.Tools.Basic and Tests.Basic projects,
  the `TestInstanceLauncherTests` fixture, `ClaudeLeanSchemaBudgetTests` and the Tests.Harness golden run, all green.
- Defaults: `ToolSetName` and `ToolsetCatalog` stay compiled (P2 deletes them); any other wording is a RESCOPE.
- Lane: `implementer-senior` (11a, 11b), then `test-writer` (11c, 11d). Effort: L.

### Step 12 - Stateless options build sees filter changes (Q6)
- Files: `RoslynSentinel.Tests.Server/StatelessOptionsFilterTests.cs` (new).
- Depends on: 11.
- Effect: text-neutral.
- Change: one test, `FilterChange_VisibleInNextOptionsBuild`: build a claude-lean in-process host; resolve
  `IOptionsFactory<McpServerOptions>`; `Create(Options.DefaultName)` does not list `GitRemote`;
  `ToolsetService.SetEnabled(new[] { "GitRemote" }, true)`; a second `Create` lists it. This is the call stateless
  HTTP makes per request (SDK v2.4.0 `StreamableHttpHandler.cs:589`); no HTTP fixture exists in the solution (searched
  2026-11-30), and live case D covers the real transport.
- Done when: the dispatcher runs `FullyQualifiedName~StatelessOptionsFilterTests`, green. If red, stop: the Q6 fallback
  (run `plan_stateless_http_toolset_enablement` Step 2 first) needs an owner decision.
- Defaults: no network.
- Lane: `test-writer`. Effort: S.

### Step 13 - Docs, guidance and TODO
- Files: `CLAUDE.md` (Architecture: "A new MCP tool needs two things" becomes "a new MCP tool needs its
  `[McpServerToolType]` class in a `Tools.*` project; tool classes are discovered by reflection", Q21),
  `docs/current/references/reference_architecture_map.md` (registration section), `docs/current/references/reference_changing_claude_lean_tools.md`
  (rewrite: edit `claude-lean.json`, regenerate the catalog and goldens), `docs/current/TODO.md` (the "Review the hand-kept
  tool lists" line: `ToolsetCatalog` and the claude-lean lists are data in `claude-lean.json`; the "Tool-surface
  controller stage G" line: P1 done, P2-P4 next; one `[OPEN]` line for `plan_stateless_http_toolset_enablement`
  re-review, its Step 2 optional), `docs/current/proposals/proposal_json_toolset_definitions.md` (Status); a `// TODO`
  at `ToolSignatureCatalogReflection.LoadToolAssemblies` (reuse record) is added in Step 4's slice instead if that is
  simpler.
- Depends on: 11.
- Effect: none (docs).
- Change: as listed; ASCII only.
- Done when: `scripts/Test-GuidanceHygiene.ps1` passes; `ArchitectureDocFreshnessTests` green without regeneration.
- Defaults: no new rule text beyond the listed lines.
- Lane: main session. Effort: S.

### Step 14 - Stub sweep, full run, live check
- Files: none.
- Depends on: 12, 13.
- Effect: none.
- Change:
  - `Search(mode: text, query: "NotImplementedException", fileGlob: "RoslynSentinel.Common/ToolSurface/**/*.cs")` and the
    same over `RoslynSentinel.Server.Advanced/ToolSurfaceArgs.cs` and the two registration files return no match from
    this plan.
  - `RunTest(suite: full)` across the solution against the 0-failure baseline.
  - Live, after commit and the dispatcher's server restart (`McpServerStatus` `lastLaunch.servedSha` equals HEAD), one
    outcome class per case:
    - **A.** `--tools=ReadFile,GetFileOutline`: `tools/list` is exactly those plus `McpServerStatus` (`exact` | `widened`).
    - **B.** `--toolset=claude-lea`: the server starts halted, lists only `McpServerStatus`, and its configuration
      problems name `claude-lean` among `candidates` (`halt-with-candidates` | `starts` | `exit`).
    - **C.** stdio claude-lean: `McpToolsetControl(names: ["GitRemote"], enabled: true)` makes `GitRemote` callable
      (`live` | `missing`).
    - **D.** HTTP (`scripts/Launch-RoslynSentinelHttpServer.ps1` with mode claude-lean): enable `GitRemote`; the next
      `tools/list` lists it (`live` | `stale`).
    - **E.** the owner's `--mode=claude-lean,subagenteval`: `SubAgentEval` is served (`union` | `lean-only`).
- Done when: every case has an outcome class in this plan's Status; a non-ideal class gets a `// TODO` and an INBOX line.
- Defaults: case E needs the owner's config; ask before touching `~/.mcp.json`.
- Lane: dispatcher (main session). Effort: S.

## Out of scope

- Deleting `ToolSetName`, `ToolsetCatalog`, the class tables and `ToolAllowList` (P2).
- Consumers: subagent child, PlanStepRunner, ModelEval hosts, `AgentToolAllowLists`, `FilteringToolHost`,
  `McpServerControl`/`LaunchTestInstance` `toolset`/`tools` parameters, `McpServerStatus.toolSurface` toolset fields (P3).
- Removing `--mode`, `--modes`, `--include-tools`, `--exclude-tools`, `--hide-tools`, `ModeToToolClasses`,
  `BuildClassToModes` and the `ClaudeLean*` sets (P4).
- Moving the registration callers off the obsolete overloads (P3/P4).
- An A/B of the `tools/list` order change on model evals (accepted as deliberate, Q7).
- Per-session surfaces on a shared server; the process-wide filter is shared by every HTTP client.
- Layers or a compose step in the controller (Q2).

## Risks and open decisions

- **R1. Conditional dependencies (Step 5).** Registering every class makes ValidateOnBuild construct every class. The
  reviewer found `ToolsetService` as the only required conditional dependency; any other surfaces in the Step 5 runs
  and becomes an unconditional registration in that step.
- **R2. Golden name drift (Steps 5, 10, 11).** Any golden difference beyond the step's stated change is a defect; the
  step stops on it.
- **R3. HTTP mechanism (Step 12).** Q6 rests on code reading of the SDK path; Step 12 proves the factory path; red
  means the stateless plan's Step 2 goes first (owner decision at that point).
- **R4. `"*"` after P4.** `WildcardClasses` derives from `ModeToToolClasses`; P4 must give `"*"` another definition
  before deleting the map.
- **R5. Old tab files.** Existing per-tab files hold group names; after Step 11 they are dropped with one warning, so a
  tab loses its saved groups once (accepted, Q15b).
- **R6. Overlap.** See Execution rules; `ServiceRegistrationExtensionsBasic.cs`, `AdminTools.cs`, `ServerStartupHelpers.cs`,
  `ServerStdio.cs` and `ServerHttp.cs` are frequent edit targets.
- **R7. Empty settings group (Step 1c).** Until Step 10 adds settings, the group's `PostConfigure` never runs (no
  setting in scope), which is harmless; if group discovery rejects a group with no settings, the attribute moves to
  Step 10 (stated in Step 1c).
- **Pins.** Grounding and probes ran at HEAD b4685d39; the readiness reviews ran at 3d0b2732 (the 9 commits between
  touch RenameSymbol and hints, no surface file). Steps re-check anchors at their own start.
