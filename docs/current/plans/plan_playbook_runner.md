# Plan: playbook scripts over a private HTTP server, plus in-session tool schema lookup (McpToolSearch)

**Status:** IN PROGRESS 2026-12-19. All six steps done (c256b67b2, ba845604a, 851d87a9c, 8053d3297, a5434c9e0, 186773a2d). Not closed: the owner's `CLAUDE.md` and `.claude/agents/` edits are pending.

## Problem

Repetitive mechanical work is driven today by a model or subagent looping on tool calls. The move runner
(`scripts/roslynsentinel-movedriver.ps1`, generator `scripts/New-MoveScript.ps1`) already does this as a
script for 10 tools and has carried out real refactors. It is hard to discover, limited to a hand-kept tool
table, and a script author cannot easily get the schema of a gated-off tool.

Source: [proposal_playbook_runner.md](../proposals/proposal_playbook_runner.md).

## Original intent

(Drafted 2026-12-19 and posted to the owner, who did not correct it.)

- Goal: run a repetitive mechanical job as one script run, through the server's semantic tools and compiler
  validation, that Claude can author easily.
- Hard requirements: writes go only through server tools; a run stops at the first failure and names the step.
- Aims: the process is readily available to any session; tool schemas are easy to get.
- Non-goals: an in-server `Playbook` tool (parked), loop or condition features in the file format,
  auto-rollback, weak-model use, compile-gate report mode
  ([idea](../ideas/idea_compile_gate_report_mode.md)).
- Parent: none; the proposal is the source.

## Decision

- 2026-12-19 Q1-Q3: phase 1 is PowerShell scripts driving a private HTTP server, extended from the move
  runner; it is the whole plan. Why: proven in real runs, no server-side runner to build. Loops and fallbacks
  are ordinary PowerShell; no startup-argument mode.
- 2026-12-19 Q4: the in-server `Playbook` tool stays in the proposal as a parked later phase.
- 2026-12-19 Q5: the move runner and its generator are renamed to a playbook runner. Why: no longer move-only.
- 2026-12-19 Q6: the process is documented in a `run-playbook` skill. Why: every session sees the skill list.
- 2026-12-19 Q7: schema lookup is a new tool, named `McpToolSearch`, with `mode: showList | showSchemas`.
  Why: one tool to list and then read schemas, gated tools included; the name reads like `ToolSearch`. Its text
  says it does not enable a tool; `McpToolsetControl` does.
- 2026-12-19 Q8: the tool listing moves out of `McpServerStatus` into `McpToolSearch`; `McpServerStatus` loses
  `toolListing` and `toolNameFilter` and keeps the tool counts. Why: one place to look. (The simpler design,
  schema lookup only with the listing left where it is, was rejected for that reason.)
- 2026-12-19 Q9: this plan takes the listing; the `McpServerStatus` `view` proposal keeps only
  `status | summary | settings | allSettings`. Why: one owner of the listing.
- 2026-12-19 Q10 (owner: dispatch together overnight, pick what is easier): one plan, script steps first.
- 2026-12-19 Q11: `McpToolSearch` is built after the server-control tools move, created in `Server.Advanced`.
- 2026-12-19 Q12: `toolListing` and `toolNameFilter` are removed; a call using them is rejected with the
  `McpToolSearch` call to make. Why: no compatibility burden.
- 2026-12-19 Q13 (probe, build 516977d5): a private server launched with `--tools=*,CodeTransformTools` does
  not serve `Declaration`, `ParameterEdit`, `UnwrapResultEnvelope`, `EditSnippets`, `McpToolsetControl`. Adding
  `MigrationMetaTools,DeclarationTools,ParameterEditTools` leaves only `EditSnippets` and `McpToolsetControl`.
- 2026-12-19 Q14: the always-available tools are one named set in code, `ToolSurfaceNames.AlwaysAvailable`,
  not a toolset JSON file. Why: a server guarantee with one definition. `[UnrecoverableBreaker]` stays separate.
- 2026-12-19 (plan-design, from readiness review): no `Tools.Basic` fallback. Steps 4-6 wait until the
  server-control move has landed on master; if it has not, the run finishes Steps 1-3 and leaves them. Why: Q11,
  and two layouts would double the C# steps.
- 2026-12-19 Readiness (plan-design): independent review clean at ffc84ae94.

## Execution rules

Run mode: Batched. Six steps in order, no pairs. One fresh session implements the night's batch of plans; no
coordination with the authoring sessions is needed.

- Steps 1-3 (scripts and skill) depend on nothing outside this plan.
- Steps 4-6 (C#) start only when [plan_server_control_tools_move.md](closed/plan_server_control_tools_move.md) is
  IMPLEMENTED and its worktree has landed on master. Queue it first. It is DRAFT on 2026-12-19. They never run
  alongside it (shared files).
- **SC** below is the folder that plan creates: `RoslynSentinel.Server.Advanced/ServerControl/` (namespace
  `RoslynSentinel.Server.Advanced.ServerControl`). Read where `ServerStatusTools` actually is before Step 4;
  its tests are in `Tests.Server` after the move.
- Anchor by member name; line numbers in shared files move.
- Baseline: 0 failing tests. Other sessions may hold uncommitted files; commit only this plan's files.
- Surface regeneration and the test loop:
  [reference_changing_claude_lean_tools.md](../references/reference_changing_claude_lean_tools.md), section 4.
- Every step is lane `implementer-senior` (each is over the Haiku tier limits), except the test call sites in
  Step 6 (`implementer-sweep`).

| Step | Files (about) | Projects |
| --- | --- | --- |
| 1 | 3 | scripts, Tests.ModelEval |
| 2 | 3 | scripts |
| 3 | 1 | guidance |
| 4 | 9 | Common, Server.Advanced, Tests.Server |
| 5 | 22 | Common, Server.Advanced, 3 test projects, agents |
| 6 | 28 | Server.Advanced, Tools.Basic, 5 test projects, docs |

## Steps

### Step 1 - Rename the move runner to the playbook runner
- Files: `scripts/roslynsentinel-movedriver.ps1` -> `scripts/roslynsentinel-playbook.ps1`;
  `scripts/New-MoveScript.ps1` -> `scripts/New-PlaybookScript.ps1`;
  `RoslynSentinel.Tests.ModelEval/KnownArgSetsTests.cs` (the `"MoveDriver"` row's name and file name).
- Depends on: none
- Effect: text-neutral (names only).
- Change: `git mv` both scripts. Rename `Read-MoveFile`, `Invoke-MoveRun`, `Start-MoveServer`,
  `Stop-MoveServer` to `Read-PlaybookFile`, `Invoke-PlaybookRun`, `Start-PlaybookServer`,
  `Stop-PlaybookServer`; `-MoveFile` to `-PlaybookFile`; `-MoveJson` to `-PlaybookJson`; scratch folder
  `movedriver\` to `playbook\`; help text. Keep the `$serverArgs` variable name (the test matches it).
- Done when: `Build` 0 errors; no `movedriver` or `New-MoveScript` hit outside `docs/`, `.claude/journal` and
  `.claude/handoff`; `KnownArgSetsTests` passes.
- Defaults: no behaviour change; anything else found is a `# TODO:`.
- Effort: S
- Done: c256b67b2

### Step 2 - Accept any served tool, read from `tools/list`
- Files: `scripts/roslynsentinel-playbook.ps1`, `scripts/New-PlaybookScript.ps1`,
  `scripts/roslynsentinel-playbook.Tests.ps1` (new)
- Depends on: 1
- Effect: behaviour-changing: any served tool may be a step; the tool check moves from generation to run start.
- Change:
  - Delete the `$script:MoveTools` table. `Read-PlaybookFile` checks structure only (name, steps, unique ids,
    `tool` and `args` present, no `dryRun` in args).
  - New functions, none of which needs a server:
    `Test-PlaybookSteps($Playbook, $Tools)` returns the list of problems (empty = ok), where `$Tools` is the
    `tools/list` result (follow `nextCursor` when present): a tool the server does not serve; a missing argument
    from the schema's `required` (except `reason`, filled in as today); `McpServerControl` or
    `McpToolsetControl` steps. All steps are checked, also with `-StartAt`.
    `Get-PlaybookPhases($Step, $Tool, [switch]$DryRunOnly)` returns the phases to run: `dryRun` when the schema
    has a `dryRun` property (keep the `MoveFile` `copyAndObsolete` exception), then `apply` unless
    `-DryRunOnly`. No phase means a skipped row, as today.
    `Invoke-PlaybookSteps($Steps, $Tools, [scriptblock]$CallTool, [switch]$DryRunOnly)` holds the step loop now
    inside `Invoke-PlaybookRun` and returns the rows and a failed flag; a real run stops at the first failure.
    The response-file and residual-mention writes, which need the run directory and repo root, stay in the
    caller's `$CallTool`.
  - `Invoke-PlaybookTool($Server, $StepId, $Tool, $Arguments)` for hand-written scripts: calls
    `Invoke-McpTool` and throws `step '<id>' failed: <code> <message>` when not `Ok`.
  - Add `reason` only when the tool's schema has it.
  - Launch with `--tools=*,CodeTransformTools,MigrationMetaTools,DeclarationTools,ParameterEditTools`.
  - The test script follows `scripts/Get-SlipCounts.Tests.ps1` (plain asserts, no server): it dot-sources the
    library and uses a hand-written tool list and a fake `$CallTool`.
- Done when: `pwsh -NoProfile -File scripts/roslynsentinel-playbook.Tests.ps1` exits 0; `KnownArgSetsTests`
  passes. LIVE (run once, outputs under the scratch root): a playbook with a `MoveFile` step and a `Build`
  step run with `-DryRunOnly` reports `MoveFile` dry run ok and `Build` skipped; a playbook naming
  `UnwrapResultEnvelope` passes the tool check.
- Defaults: a tie goes to refusing with the fact; schema checks stay at tool name and `required` (the server
  rejects the rest at the dry run); anything more is a RESCOPE.
- Effort: M
- Done: ba845604a

### Step 3 - `run-playbook` skill
- Files: `.claude/skills/run-playbook/SKILL.md` (new)
- Depends on: 2
- Effect: text-neutral for the server; a new skill in every session's list.
- Change: when to use a playbook; the file format with one worked example; the generator and the runner
  switches (`-DryRunOnly`, `-StartAt`, `-AllowDirty`, `-SolutionPath`, `-ServerDir`); a hand-written loop or
  fallback calls tools only through `Invoke-PlaybookTool`, so a failure stops and names the step; the server is
  the newest committed build; schemas are in the run directory's `wd/tool_list_*.json` (Step 6 replaces this
  with `McpToolSearch`). Do not copy tool schemas into the skill. Under 80 lines.
- Done when: `scripts/Test-GuidanceHygiene.ps1` reports nothing new; the example playbook passes
  `Test-PlaybookSteps`.
- Defaults: shorter wins.
- Effort: S
- Done: 851d87a9c

### Step 4 - One definition of the always-available tools
- Files: `RoslynSentinel.Common/ToolSurface/ToolsetModels.cs` (`ToolSurfaceNames`), `ToolsetResolver.cs`,
  `ToolSurfaceController.cs` (`ApplyNames`), `RoslynSentinel.Server.Advanced/ServerStartupHelpers.cs`
  (`HaltedSurface`), `BreakerFilters.cs` (`CreateConfigurationHaltFilter`), `ToolClassRegistry.cs`
  (`ClaudeLeanToolNames`), SC `ServerStatusTools.cs` (`McpServerStatusTool`, `DescribeHowToEnable`),
  `RoslynSentinel.Tests.Server/ToolsetResolverTests.cs`, `ToolSurfaceControllerTests.cs`
- Depends on: the server-control move (Execution rules)
- Effect: text-neutral: the set holds only `McpServerStatus`.
- Change: add `public static readonly IReadOnlySet<string> AlwaysAvailable` to `ToolSurfaceNames`. These
  by-name special cases use it (about 8 sites): the resolver's force-add, `ApplyNames`' refusal to disable,
  `HaltedSurface`, the configuration halt filter, `ClaudeLeanToolNames`, and the two
  `className == nameof(ServerStatusTools)` checks (which become `AlwaysAvailable.Contains(toolName)`).
  `ControlTool`'s own refusal stays. The class list `ToolClassRegistry.AlwaysOnToolClasses` stays. Hints that
  *name* `McpServerStatus` are not changed here.
- Done when: `Build` 0 errors; `ToolSurfaceControllerTests.ApplyNames_DisableAlwaysAvailableTool_IsRefused` and
  `ToolsetResolverTests.Resolve_EveryShippedToolset_HasAlwaysAvailableToolsUnlessExcluded` pass; goldens
  unchanged.
- Defaults: a special case whose meaning is not "always available" is left as is.
- Effort: M
- Done: 8053d3297

### Step 5 - `McpToolSearch`
- Files: SC `McpToolSearchTools.cs` (new), SC `DeclaredToolListing.cs` (new), SC `ServerStatusTools.cs`;
  `ToolsetModels.cs`, `ToolClassRegistry.cs`, `ErrorPolicyIntentTable.cs`, `Shipped/claude-lean.json`,
  `eval-lean.json`, `eval-full.json`; `Tests.Server` `McpToolSearchToolTests.cs` (new), `ClaudeLeanModeTests`
  (`CoreTools` and `ClaudeAdvancedBaseline`), `ClaudeLeanSchemaBudgetTests`, `UnrecoverableBreakerPolicyTests`,
  `ToolClassSelectionTests`, `ToolsetResolverTests` (its `EquivalentTo` asserts), `ToolSurfaceArgsTests`,
  `ArchitectureDocGenerator` (use `AlwaysOnToolClasses`, not the `ServerStatusTools` special case);
  `Tests.ModelEval/ChainEvalToolSurfaceLeanTests` (locked names);
  `Tests.Harness/ToolSurfaceEmptyCollectionTests` (hidden names); `.claude/agents/` `explore-tier1.md`,
  `explore-tier2.md`, `implementer-advisor.md`, `journal-improvement-planner.md` (add the tool beside
  `McpServerStatus` in `tools:`); goldens and generated docs
- Depends on: 4
- Effect: behaviour-changing: a new tool wherever `McpServerStatus` is served. `McpServerStatus` is unchanged in
  this step.
- Change:
  - `internal static class DeclaredToolListing` takes over the row building, `IsActive` and
    `DescribeHowToEnable` from `ServerStatusTools`, taking what that code reads as parameters; both tools use
    it. Rename `McpServerStatusDeclaredTool` to `McpDeclaredTool` (`RenameSymbol`).
  - Tool: `McpToolSearch(reason, mode: showList | showSchemas, toolNames?, nameFilter?)`, class
    `McpToolSearchTools`, attributes `ReadOnly`, `UnrecoverableBreaker(Allowed)`, `InlineBudget(Whole)`,
    `Produces(ResultOnly)`. Returns a plain DTO. Takes `ToolRegistry` as a required dependency. Register it the
    way the move registered `ServerStatusTools`.
  - `showList`: every declared tool (name, class, active, enabledBy, exposedBy, hidden parameters), narrowed by
    `nameFilter`, plus hidden parameter groups and unmatched hide rules.
  - `showSchemas`: `toolNames` is comma-separated; for each known name its description, `inputSchema` as a JSON
    object (from `ToolRegistry.Find(name).ProtocolTool`, already patched; `Find` is case-sensitive), active and
    enabledBy. An unknown name goes to `unknownNames` with `NameCandidates.Rank` suggestions. At most
    `MaxSchemaNames` = 8 names (an ordinary reply then stays inline; a larger one is paged anyway).
  - Refusals (`InvalidArgumentException`), each naming the one call to make: more than 8 names (call with the
    first 8); `showSchemas` without `toolNames` (`showList`); `toolNames` with `showList`, or `nameFilter` with
    `showSchemas`.
  - Description states that it does not enable a tool and that `McpToolsetControl` does.
  - Add `ToolSurfaceNames.SearchTool = "McpToolSearch"` and use the constant everywhere the name is needed in
    code. Add it to `AlwaysAvailable`, the class to `AlwaysOnToolClasses`, the name to `claude-lean.json` and
    the `exclude` lists that hold `McpServerStatus`. `ErrorPolicyIntentTable` needs a dispatch row on `mode`
    (values `showList,showSchemas`), not the fixed row `McpServerStatus` has. Confirm
    `ActiveToolSurface.IsCallable` is true for it.
  - NEW-DTO: `McpToolSearchResult` (Result, Server.Advanced.ServerControl). Evaluated: `McpServerStatusResult` -
    a status snapshot. NEW-DTO: `McpToolSchema` (Item, same). Evaluated: `ModelContextProtocol.Protocol.Tool` -
    extra wire fields, no active or enabledBy. NEW-DTO: `McpUnknownToolName` (Item, same). Evaluated:
    `McpDeclaredTool` - describes a real tool.
  - Raise both total schema budgets (`AdvancedTotalBudget` and `BasicTotalBudget`, 53,782, headroom 200) to
    measured + 200. The new tool is estimated at 1,500 characters (`McpServerStatus` is 2,289; not measured).
- Done when: `Build` 0 errors; `McpToolSearchToolTests` passes; `Test-ClaudeLeanSurface.ps1` passes; `RunTest`
  on `Tests.Server`, `Tests.Tools.Basic`, `Tests.Harness` and `Tests.ModelEval` (filter: tool surface fixtures
  only, no live models) passes; goldens and docs regenerated.
- Defaults: unspecified behaviour is a RESCOPE; a `// TODO:` for unlikely input shapes.
- Effort: M
- Run note 2026-12-19: `ActiveToolSurface.IsCallable` answered false for always-on classes (their class is never in
  `ActiveToolClasses`); it now answers true for `AlwaysAvailable` names that pass `IsToolAllowed`, so hints may also
  name `McpServerStatus` where they left it out before.
- Done: a5434c9e0

### Step 6 - Remove the listing from `McpServerStatus` and repoint everything
- Files: SC `ServerStatusTools.cs`, `DeclaredToolListing.cs`; `Server.Advanced/CallToolFailureHandler.cs`
  (`UnknownToolError`, three hints), `ToolArgumentValidator.cs` (`BuildUnknownParameterHints`);
  `ToolsetControlTools.cs` (description and `SwitchTools` hint); tests `McpServerStatusToolListingTests.cs`
  (cases move to `McpToolSearchToolTests`), `McpServerStatusWireSizeTests`, `McpToolsetControlTests`,
  `CallToolFailureFilterTests`, `PayloadWorkspaceVersionTests`, the
  `McpServerStatus{HintGaps,OperatingMode,ToolsetCount,GitBackend}Tests`, `Tests.Harness`
  `ReasoningReplayRunnerTests`, `ThinkingRunnerTests`, `IdenticalSuccessRunnerTests`; goldens in
  `Tests.Harness` and `Tests.ModelEval`; `CLAUDE.md` ("Gated tools"), `.claude/agents/explore-tier2.md`,
  `.claude/skills/plan-design/SKILL.md`, `.claude/skills/run-playbook/SKILL.md`, `docs/current/references/`
  `reference_gated_tools.md`, `reference_changing_claude_lean_tools.md`, `reference_architecture_map.md`,
  `reference_not_found_error_inventory.md`; generated docs
- Depends on: 5
- Effect: behaviour-changing: `McpServerStatus` loses two parameters; hints name `McpToolSearch`.
- Change:
  - Remove `toolListing`, `toolNameFilter`, `McpServerStatusToolListing`, `AllDeclaredTools` and the two
    hidden-parameter listing fields (keep `DeclaredToolCount`, `InactiveToolCount`, `InlineBudget(Whole)`). In
    the description, "call with toolListing=inactive" becomes "McpToolSearch(mode: showList) lists them".
  - An `enabledBy` string in `DeclaredToolListing` that points at the status listing drops the pointer and keeps
    the fact (the reader is already in the listing).
  - Add `McpServerStatus.toolListing` and `McpServerStatus.toolNameFilter` entries to
    `BuildUnknownParameterHints`, built with `ToolCallHint.Call` for `McpToolSearch` (`mode: showList`, and the
    supplied filter as `nameFilter`). `ToolArgumentValidator` is over 1500 lines; two table entries in its
    existing hint table need no extraction.
  - Repoint the other hints, gated on `filter.IsEnabled` for the search tool.
  - `ReasoningReplayRunnerTests` and `ThinkingRunnerTests` need unlimited distinct arguments: use
    `McpToolSearch(mode: showList, nameFilter: "x" + index)`. `IdenticalSuccessRunnerTests` can use `settings`.
  - Blast radius: about 65 matching lines in 11 test files, 8 source sites.
- Done when: `Build` 0 errors; `RunTest` on `Tests.Server`, `Tests.Tools.Basic`, `Tests.Git`, `Tests.Harness`
  and `Tests.ModelEval` (surface fixtures) passes; goldens and docs regenerated; `toolListing` is found only in
  planning docs (`docs/current/` other than `references/`, `docs/generated/todo_markers.md`), journals,
  handoffs, the two hint keys and their tests. LIVE: after the commit, a playbook calling
  `McpToolSearch(mode: showSchemas, toolNames: "ParameterEdit")` against the new committed build returns a
  schema.
- Defaults: hint wording carries facts and the call only.
- Effort: M
- Run note 2026-12-19: status-only cases of `McpServerStatusToolListingTests` are now `McpServerStatusFieldTests`.
  The `CLAUDE.md` and `.claude/agents/` text edits (Steps 5 and 6) were left for the owner to apply.
- LIVE 2026-12-19: passed on build 186773a2 (schema returned).
- Done: 186773a2d

## Tests

| Test (class.method) | Layer | Asserts (structured) | Step |
| --- | --- | --- | --- |
| playbook `.Tests.ps1`: structure; unserved tool; missing required arg; refused tool; phases from schema | script | problem list, phase list | 2 |
| playbook `.Tests.ps1`: stops at the first failed step | script | rows, failed flag, step id | 2 |
| `ToolSurfaceControllerTests.ApplyNames_DisableAlwaysAvailableTool_IsRefused` | service | `Refused` holds the name | 4 |
| `ToolsetResolverTests.Resolve_EveryShippedToolset_HasAlwaysAvailableToolsUnlessExcluded` | service | resolved names | 4 |
| `McpToolSearchToolTests.ShowList_ReturnsEveryDeclaredToolWithActiveFlag` | tool | row count = declared count, flags | 5 |
| `McpToolSearchToolTests.ShowList_NameFilter_NarrowsRows` | tool | names | 5 |
| `McpToolSearchToolTests.ShowSchemas_InactiveTool_ReturnsServedSchema` | tool | schema equals the registry's `InputSchema`; active false | 5 |
| `McpToolSearchToolTests.ShowSchemas_UnknownName_ReturnsSuggestions` | tool | `unknownNames` item | 5 |
| `McpToolSearchToolTests.ShowSchemas_MoreThanCap_Refuses` | tool | error code, against the cap constant | 5 |
| `McpToolSearchToolTests.WrongParameterForMode_Refuses` (cases) | tool | error code | 5 |
| `CallToolFailureFilterTests.RemovedStatusListingParameter_HintsToolSearchCall` (cases) | server | hint equals the `ToolCallHint.Call` value | 6 |
| `McpServerStatusWireSizeTests` listing case, repointed to `McpToolSearch` `showList` | server | under the `Whole` threshold | 6 |

Fixtures are in-process, as `McpServerStatusToolListingTests.Call` builds them today. No measurement or eval.

## Out of scope

- In-server `Playbook` tool, `--playbook` startup mode.
- `compileGate: report`: a write that would leave compile errors stays rejected.
- The proposal's 2026-12-01 `onError: continue` format option: a hand-written script can catch and continue.
- The `view` parameter for `McpServerStatus` (its own proposal).

## Risks and open decisions

- The server-control move is DRAFT; its final layout may differ from SC above. Steps 4-6 follow what landed.
- Schema `required` is weaker than the old hand table for tools that need an argument per operation; the dry
  run reports it (not measured).
- Shared files with the move (list in its plan): `ToolClassRegistry.cs`, `BreakerFilters.cs`, toolset surface
  code, `Shipped/*.json`, `DeclaredToolCatalog`, `ServerStatusTools.cs`, surface goldens.

## Grounding (2026-12-19, explore-tier2 and explore-tier1, MCP tools; nothing run except Q13)

- Listing code: `ServerStatusTools` `McpServerStatusTool`, `DescribeHowToEnable`; DTOs at the file's end.
- The registry holds every tool, gated or not, with the served, patched schema
  (`McpToolSchemaPatcher.CreateSentinelTool`, `ToolRegistry.Find`).
- A new always-on class is not picked up by toolset files without `ToolsetResolver`'s force-add.
- `UnknownParameterHints` already gives per-(tool, parameter) text, so the removed-parameter rejection needs
  table entries only.
