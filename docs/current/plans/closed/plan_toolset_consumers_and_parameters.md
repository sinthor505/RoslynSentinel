# Plan: move tool-surface consumers to shipped toolsets and add toolset launch parameters (JSON toolsets P3)

**Status:** IMPLEMENTED 2026-12-14. 95e602f1c, cc2f4d08e, ff50eafa1, dde0f7819, bc6a7486d, e3d5426c1, 73092fb45,
76d723178, d02d29d3c, 63a82eb3f, 53f55367c, 1c3527e05, 6abc73c3e, b4359c15c, adcd5f3e7, f9fc35970. Out-of-run: one
real PlanStepRunner step with a model.

**Part of:** [proposal_json_toolset_definitions.md](../../proposals/proposal_json_toolset_definitions.md), JSON toolsets
P3 (consumers and toolset parameters).

## Problem

JSON toolsets P1 and P2 are built, but consumers still choose their tool surface the old way: legacy mode, include,
exclude and hide flags, and client-side name lists (`AgentToolAllowLists`, `FilteringToolHost`). The launch
parameters of `McpServerControl` and `LaunchTestInstance` cannot name a toolset. JSON toolsets P4 (remove the legacy
flags) cannot start until every caller has moved.

Sources: the proposal's "Consumer migration" table, and "Decision" and "Out of scope" in
[plan_json_toolset_definitions.md](plan_json_toolset_definitions.md).

## Decision

- **Scope (owner, 2026-12-14):** the goal, non-goals and success criteria in "Current design".
- **D1 (Q1, owner, 2026-12-14): the script and config callers are in scope**, so JSON toolsets P4 can remove the
  legacy flags.
- **D2 (Q2, owner, 2026-12-14): the unavailable-tool loop guard is kept**; it moves, then `FilteringToolHost` is
  deleted.
- **D2 note (2026-12-14, grounding):** the guard already lives in `ModelAgentRunner.cs:707-726` (it counts names
  outside the listed tools), not in `FilteringToolHost`, so nothing has to move.
- **Grounding at 1905eba7c (2026-12-14):** P1 and P2 built the flags and the five named shipped files; no consumer
  has moved. `onDemand` was never built. `ActiveToolSurface` carries no toolset name or source. The subagent child
  still uses legacy flags (`SubAgentChildServerLauncher.cs:65-71`). `planstep-runner` does not serve `LoadSolution`,
  which the runner calls itself (`PlanStepRunner/Program.cs:223-231`). The claude-lean schema budget has about 200
  characters of headroom (`ClaudeLeanSchemaBudgetTests.cs:49-51`).
- **Q4 (investigation, 2026-12-14, traced in code, not run):** `--solution=` can replace the runner's `LoadSolution`.
  The load starts at `PostStartupActions.cs:39-47`; file-path tools, `Search`, `ListSolutionItems(kind: projects)`,
  full `Build` and solution `RunTest` wait up to 30 s for it (`PersistentWorkspaceManager.cs:1796-1807`,
  `:3433-3441`). A failed load is only logged and reported by later calls. `--mode=all,Experimental` equals
  `--tools=*,CodeTransformTools` (`ToolsetResolver.cs:141-169`, `ToolClassRegistry.cs:154`; no test covers the
  pair).
- **D3 (Q3, owner, 2026-12-14): the runner launches with `--solution=`**, then calls `ListSolutionItems(kind:
  projects)` on the raw client before the model starts and fails the step if nothing loaded. The model's tool names
  do not change. Run once for real before a step relies on it.
- **D5 (Q5, owner, 2026-12-14): the server's off-surface text names only served tools**; when neither
  `McpServerStatus` nor `McpToolsetControl` is served it lists the served tools instead. Surfaces serving either keep
  today's text.
- **No forbidden-tools field (2026-12-14, answer to the owner's question):** the toolset file's `exclude` already does
  this. Excluded names are not served and cannot be enabled (`ToolSurfaceFilter.Set`), and fact-rendered hints skip
  tools that are not callable (`ActiveToolSurface.IsCallable`). Not checked: tool names written inline in other error
  texts and descriptions.

- **D6 (Q6, owner, 2026-12-14): ModelEval surfaces with no file are built in test code** on top of a shipped
  toolset. Owner addition: review which tools the evals need; most need the same small group, so use an existing
  toolset or one ModelEval base that code extends (Q19).
- **D7 (Q7, owner, 2026-12-14): the new launch parameters replace `mode` and `includeTools`.**
- **D8 (Q8, owner, 2026-12-14): if the schema budget does not fit, raise it to the measured size plus 200.**
- **`--toolsets` and the `toolsets` parameter stay** (not on the P4 removal list): extra tool, class or toolset
  names enabled at startup, on a launched child, or on a restarted server (`AdminTools.cs:576`).

- **D9 (Q18, owner, 2026-12-14): the new parameters are `toolset` and `tools`; the `toolsets` parameter is renamed
  `additionalTools`** (owner's name). The `--toolsets` server flag keeps its name.

- **Q19 data (probe, 2026-12-14):** `<scratch>\plan_design_toolset_consumers\scan_tools.py ModelTestingResults
  2026-11-01`: 16803 transcripts, 109 scenarios. The most-called tools are all in `eval-lean` (19 names). Outside it,
  runs served about 55 tools used mainly `ListAll`, `LocateSymbol` and `GetWorkspaceHealth`. The whole-file-rewrite
  family records no served list and calls retired names (`SearchSolutionText`), so its runs predate the current
  surface. Prompts and asserts were not checked for required tools.

- **D10 (Q19, owner, 2026-12-14): `eval-lean`, unchanged, is the base for every ModelEval fixture**; a fixture adds
  tools in code only where its purpose needs them. `ROSLYNSENTINEL_MODELEVAL_TOOLSET=full` stays an opt-in to
  `eval-full` (Q16). Fixtures on the basic surface today see a shorter list (changes the "same tool names" success
  criterion for them).
- **Design review, checklist items 1-7 and 13 (2026-12-14):** all pass except item 6 (Q20). `IKnownToolClassNames`
  (not registered on a toolset launch) is only used to validate `includeTools` in `TestInstanceLauncher`, which D7
  removes.

- **Q21 (investigation, 2026-12-14, names scanned, prompt bodies not all read):** prompts, asserts or metrics need
  beyond `eval-lean`: `OrderPricingRefactorAgentTests` ApplyDiff, ApplyUnifiedDiff, WriteFile, ListAll;
  `PlanImplementVerify` ApplyDiff, ListAll; `PlanThenExecute` and `SizeThreshold` ApplyDiff; `WholeFileRewrite`
  WriteFile, ListAll; `LargeResultPaging`, `PlanOnly` none. Fake-model fixtures script `McpServerStatus` and
  `LocateSymbol`. Implementer default: a fixture adds a tool only if it is needed and on its surface today, proved by
  a before and after list of served names. `PlanOnly`'s block list gains `eval-lean`'s write tools.
  `ApplyDiffWithConfirmationCode` in three block lists is a dead name; remove it. A toolset's `exclude` cannot be
  undone by a definition that extends it.

- **D11 (Q20, owner, 2026-12-14): the served-tools list of D5 is a typed field on the error**, not text in the
  message; the message states the fact and names the field.
- **D12 (Q22, owner, 2026-12-14): the fake-model runner tests keep their own set, built in code**
  (`McpServerStatus`, `LocateSymbol`, `GetFileOutline`); D10 covers model evals only.

- **Probe (2026-12-14, `<scratch>\plan_design_toolset_consumers\probe_launch.py`, `probe_load.py`; fresh
  `Build` output at 1905eba7c):** `--toolset=planstep-runner --solution=RoslynSentinel.slnx` serves 20 tools;
  `ListSolutionItems(kind: projects)` returns 42 projects after 26.4, 26.6, 26.7 and 27.7 s, against the fixed 30 s
  auto-load timeout. A missing solution returns `isError:false`, `successData: []`, `workspaceStale: true`, so the
  D3 check must test for an empty project list. An off-surface `WriteFile` call offers `McpServerStatus`, which is
  not served. `--mode=all,Experimental` and `--tools=*,CodeTransformTools` serve the same 124 names.

- **Grounding 2 (2026-12-14, test inventory, nothing run):**
  - D6 works with public APIs: `ToolsetResolver.Resolve` on a code-built `ToolsetDefinition`, then the
    resolved-surface registration overloads (`ServiceRegistrationExtensionsBasic.cs:146`, `...Advanced.cs:107`).
    Advanced-only names under Basic registration are silently not served.
  - D11's carrier is `ResultError.StructuredDetail` (`SentinelCallToolResult.cs:543-579`).
  - The fake-model default surface serves 37 tools, not three. D12 keeps those names (extends `workspace` and
    `symbolnavigation`).
  - `PlanOnly`, `PlanImplementVerify` and `LargeResultPaging` block lists already miss `ReplaceSnippet` and `Member`
    today, so this plan leaves them (replaces the Q21 default) and records the gap with a `// TODO:`.
  - The Basic surface serves no `WriteFile` or `ApplyDiff`, so the Q21 rule adds neither to Basic fixtures.
  - `LegacyArgsFor` (`ServiceRegistrationExtensionsBasic.cs:158-171`) leaves `ModeArg` empty for
    `--toolset=subagent-child`.
  - Incidental: the four `replaceSnippet*` parameters of `SubAgentChildServerLauncher.BuildServerArguments` are never
    emitted. Not part of this plan; a step adds the `// TODO:` and the INBOX line.

- **D13 (Q23, owner, 2026-12-14): the start-up load started by `--solution` gets 120 s**
  (`PostStartupActions.cs:44`). `LoadSolution`'s default and a call's wait for a load stay 30 s; the runner repeats
  its D3 check until the load finishes.
- **Since D13 (2026-12-14):** commit 5e543307c raised the shared load default from 30 s to 60 s, so the 30 s figures
  above are out of date (Q25).
- **D12 note:** the set kept is today's 37 names, not the three tools named in D12.
- **D14 (Q25, owner, 2026-12-14): D13 is dropped.** The start-up load keeps the shared 60 s default; the step
  that raised it is gone (Step 2 is now D16) and the runner waits up to `SolutionLoadWait.DefaultTimeout`.
- **D15 (Q26, owner, 2026-12-14): `launchSettings.json` profiles that combine modes or exclude are left for JSON
  toolsets P4**, beside `~/.mcp.json`; single-mode profiles move now.
- **D16 (Q27, owner, 2026-12-14): `DeleteFile` is removed from `eval-lean`** (18 names), so `planstep-runner` loses it
  too. `eval-full` is an opt-in and is not changed. Changes D10's "unchanged". `ChainEvalToolSurface.cs:190` asserts
  it today, for cleaning up self-made duplicate files; that assertion is inverted.

- **D17 (Q28, owner, 2026-12-14): `ChangeAccessibility` and `ModifyModifier` stay in `eval-lean`.**

- **Readiness (plan-design): independent review clean at 9605fd2d1** (2026-12-14; four rounds, the last two minor
  fixes applied as the reviewer specified and not re-reviewed).

## Tests and measurement

Baseline: 0 test failures; claude-lean schema budget 51885, measured 51685
(`ClaudeLeanSchemaBudgetTests.cs:49-51`); tool surfaces pinned by the goldens at 1905eba7c. No model eval run: D10's
shorter ModelEval lists are accepted without an A/B.

| Test (class: method) | Layer | Behaviour | Fixture | Pass criterion |
| --- | --- | --- | --- | --- |
| `PlanStepRunnerSurfaceTests`: `ServerArguments_UseToolsetAndSolution` | runner | D3 | pure (extracted builder) | has `--toolset=planstep-runner` and `--solution=`, no `--include-tools` |
| same: `SolutionCheck_EmptyProjectList_Fails` | runner | D3 | pure (extracted check) | empty list fails, non-empty passes |
| `RunnerToolHostTests`: guard tests, rehosted | runner | D2 | `FakeToolHost` | limit ends `UnknownToolRequested`; a listed call resets the count |
| `CallToolFailureFilterTests`: `OffSurface_NoStatusOrControl_ListsServedNames` | server | D5, D11 | handler, unstarted host | `structuredDetail[0].ServedTools` equals the enabled names |
| same: `OffSurface_StatusServed_HasNoList` | server | D5 | same | `structuredDetail` null, code `TargetIneligible` |
| same: `OffSurface_LockedName_OffersNoEnableCall` | server | Q15 | same | no `McpToolsetControl` enable call (shared constant) |
| `EvalToolSurfaceParityTests`, `EvalSurfaceCallabilityTests`: updated cases | eval harness | D6, D10, D12 | in-process MCP host | served names equal base plus declared additions; fake-model names unchanged |
| `EditArmToolSurfaceTests`: updated | eval harness | D6 | same | each arm serves only its edit tool |
| `TestInstanceLauncherTests`: `BuildServerArguments_ToolsetAndTools` | engine | D7, D9 | pure | the matching flag is emitted, no `--mode` |
| `AdminToolsTests`: `LaunchTestInstance_UnknownToolset_RefusedWithCandidates` | tool | Q13 | fake | typed candidates, launcher not called |
| `PlanStepRunnerSurfaceTests`: `ServerArguments_ToolsFlag_SuppressesDefaultToolset`, `SolutionCheck_LoadTimeout_Retries` | runner | D3 | pure | one source flag; retries, then succeeds |
| `TestInstanceLauncherTests`: `Launch_DefaultSurface_FollowsParent` | engine | Q24 | pure | shipped parent passes its name; legacy parent passes `--mode`; else `claude-lean` |
| `AdminToolsTests`: `LaunchTestInstance_DefaultSurface_ReportsToolset` | tool | Q24 | fake | result `Toolset` names what was used |
| `McpServerStatusToolListingTests`: `Status_LockedName_OffersNoEnableCall` | tool | Q15 | in-process host | no `McpToolsetControl` enable call |
| `AdminToolsTests`: `LaunchTestInstance_ToolsetAndTools_Refused` | tool | D7 | fake | `InvalidArgument`, nothing launched |
| `McpServerStatusToolListingTests`: `Status_ToolsetLaunch_ReportsNameAndSource` | tool | Q9 | in-process host | typed name and source fields |
| `McpToolsetControlTests`: `LegacyFlagBesideToolset_Warns` | server | Q12 | built host | one warning naming the flag |
| `SubAgentLaunchTests`: updated | service | D9 child | pure | `--toolset=subagent-child`; resolved set lacks subagent tools and `WriteFile` |
| `KnownArgSetsTests`: script cases | scripts | D1 | static parse | each script's launch arguments parse |
| `ClaudeLeanSchemaBudgetTests` | server | D8 | existing | within budget, or raised to measured + 200 |
| `StartupDumpNameTests`: `StartupDump_ToolsetLaunch_UsesToolsetName` | server | Q9 | pure | dump name uses the toolset name |

## Current design

- ModelEval base is `eval-lean` (D10); fake-model runner tests keep today's names (D12).
- The off-surface error carries the served names as a typed field (D11).
- Launch tool parameters: `toolset` or `tools` choose the surface, `additionalTools` adds to it (D9).
- ModelEval surfaces are built in code on a shipped base (D6); `toolset`/`tools` replace `mode`/`includeTools` (D7).
- Success: the subagent child, PlanStepRunner and script callers serve the same tool names as before; ModelEval
  fixtures on the larger surface move to `eval-lean` (D10), and `eval-lean` and `planstep-runner` drop `DeleteFile`
  (D16). The HTTP launcher's `-Tools` serves exactly the named tools instead of adding to `all`. No client-side
  name list remains.
- Built: subagent child, PlanStepRunner and ModelEval hosts launch with a shipped toolset; `AgentToolAllowLists`
  and `FilteringToolHost` are deleted; `McpServerControl` and `LaunchTestInstance` gain `toolset` and `tools`
  parameters; `McpServerStatus.toolSurface` gains toolset fields; the runner loads by `--solution=` (D3); the
  off-surface text is fixed in the server (D5).
- Left out: a forbidden-tools field; a "served but never suggested" setting (no user for it).

## Execution rules

Run mode: Batched - thirteen steps across eight projects.

- One `Build`/`RunTest` at a time; paired lanes edit, the dispatcher builds once. C# goes through the MCP tools.
- Goldens are re-recorded by the dispatcher in the step that changes them: set
  `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1`, run the named fixtures (that run writes and fails by design), unset,
  run again. A golden whose tool-name list changes outside the cases a step names is a RESCOPE.
- Overlap: `docs/current/TODO.md` and `INBOX.md` had uncommitted edits at design start (another session); commit
  only this run's lines. `plan_unknown_parameter_rejection_reduction` and
  `plan_prebuild_and_idle_stale_server_restart` are in progress and mention files here; check for held files first.
  `plan_shared_text_builders_typed_facts` was a DRAFT in another session at approval and named none of the tool
  classes here.
- No contract skeleton: the two new types are each created and first used inside one step (Steps 3 and 7); the
  Step 10 helper is used only after Step 10 lands.

| Step | Files | Edits (est.) | Projects | Lane | Effort | Pairs with |
| --- | --- | --- | --- | --- | --- | --- |
| 1 Surface name and source | 3 | 6 | 2 | implementer | S | - |
| 2 Remove `DeleteFile` from `eval-lean` | 6 + goldens | 10 | 4 | implementer-senior | S | - |
| 3 Off-surface error | 3 | 10 | 2 | implementer | S | 5 |
| 4 Status fields, dump name | 4 | 10 | 4 | implementer-senior | S | 6 |
| 5 Subagent child | 3 | 8 | 2 | implementer | S | 3 |
| 6 Legacy-flag warning | 2 | 4 | 2 | implementer | S | 4 |
| 7 Launch parameters | 8 | 45 | 5 | implementer-senior | M | - |
| 8 PlanStepRunner | 7 | 30 | 3 | implementer-senior | M | 10 |
| 9 Scripts | 9 | 25 | 2 | implementer-senior | S | - |
| 10 ModelEval helper, lean/full/arms | 9 | 40 | 2 | implementer-senior | M | 8 |
| 11 Basic-surface and fake-model fixtures | 13 | 40 | 3 | implementer-senior | M | - |
| 12 Delete the client lists | 8 | 15 | 4 | implementer-senior | S | - |
| 13 Docs and closeout | docs | - | - | dispatcher | S | - |

Blast radius (grounding, 2026-12-14): `LaunchAsync` 2 references, `ValidateToolSelection` 10 (9 in tests),
`AgentToolAllowLists.Lean` 5, `PlanStepRunnerSurface` 5, `FilteringToolHost` 11.

Golden fixtures are `ToolSurfaceParityTests` (Tests.Harness) and `EvalToolSurfaceParityTests` (Tests.ModelEval). The
update variable goes through `RunTest(environment: {...})` (parameter checked 2026-12-14; used in 778327fa).

## Steps

Every step's `Build` is a full-solution `Build` with 0 errors; that is not repeated in "Done when".

### Step 1 - Surface name and source
- Files: `RoslynSentinel.Common/ToolSurface/ToolsetModels.cs` (`ToolSurfaceNames`, `:88-111`),
  `RoslynSentinel.Common/ActiveToolSurface.cs` (record at `:125-139`),
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (`:417`, the only production construction).
- Depends on: none
- Effect: text-neutral.
- Change: add `ToolSurfaceNames.EvalLean = "eval-lean"` and `EvalFull = "eval-full"`. Add optional trailing
  `ToolsetName` (string?) and `Source` (`ToolSurfaceSource?`) to `ActiveToolSurface`, filled from the resolved
  `surface` at `:417`.
- Done when: Build.
- Defaults: existing test constructions keep compiling; no other member changes.
- Effort: S
- Done: 95e602f1c

### Step 2 - Remove `DeleteFile` from `eval-lean` (D16)
- Files: `RoslynSentinel.Common/ToolSurface/Shipped/eval-lean.json`, `RoslynSentinel.AgentLoop/AgentToolAllowLists.cs`
  (`Lean`, `:13`), `Tests.ModelEval/ChainEvalToolSurface.cs` (fixture, `:190`), `ChainEvalToolSurfaceLeanTests.cs`
  (`:77-83`, count 19), `EditArmToolSurfaceTests.cs` (`:25`), `Tests.Harness/FilteringToolHostTests.cs` (`:95`),
  `docs/generated/toolsets/eval-lean.txt` and `planstep-runner.txt` (regenerate), and the goldens of surfaces built
  from the lean list.
- Depends on: none
- Effect: behaviour-changing: lean ModelEval runs and PlanStepRunner no longer offer `DeleteFile`.
- Change: remove the name from the JSON and from `AgentToolAllowLists.Lean` together, so the parity tests stay
  green until Step 12 deletes the list. Count assertions become 18.
- Tests: the classes above, plus `ArchitectureDocFreshnessTests`, `EvalToolsetParityTests`,
  `ToolsetSurfaceParityTests`. Rename `OfferedTools_HaveDeleteFile_…` and `…HasExactly19DistinctNames…` to match,
  and update the "DeleteFile is kept" comment (`ChainEvalToolSurface.cs:21`).
- Done when: those pass; the five goldens in `Tests.ModelEval/ToolSurfaceGolden` (four `eval-Advanced_edit_arm_*`,
  `eval-Harness_default__toolset_lean`) are re-recorded with only `DeleteFile` removed; no other golden changes.
- Defaults: `eval-full`, `claude-lean` and block lists that name `DeleteFile` are not changed. A prompt or assert
  that needs `DeleteFile` is a RESCOPE.
- Effort: S
- Done: cc2f4d08e

### Step 3 - Off-surface error names only served tools (D5, D11, Q15)
- Files: `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs` (`UnknownToolError`, `:159-203`),
  `RoslynSentinel.Server.Advanced/ServedToolsDetail.cs` (new), `RoslynSentinel.Tests.Server/CallToolFailureFilterTests.cs`.
- Depends on: none
- Effect: behaviour-changing, only where today's text names a tool that is not served or cannot be enabled.
- Change: `NEW-DTO:` `public sealed record ServedToolsDetail(IReadOnlyList<string> ServedTools)` - no existing
  record carries a list of tool names on `ResultError.StructuredDetail`. Registered-but-disabled and
  declared-not-registered branches: offer `McpToolsetControl` only when it is enabled and the name is not in
  `ToolSurfaceFilter.LockedToolNames` (registered branch only offers it today); else offer `McpServerStatus` only
  when it is enabled; else state the fact, say that the served tools are listed in `structuredDetail`, and put
  `ServedToolsDetail` (`EnabledToolNames`, ordinal order) there. Nonexistent-tool branch (`:200-203`): offer
  `McpServerStatus` when enabled, else the same list; never `McpToolsetControl`. Error codes and the text of
  branches that stay valid do not change. Text rules: facts and options only, no policy, no exception text.
- Tests: `OffSurface_NoStatusOrControl_ListsServedNames` (asserts `structuredDetail[0].ServedTools`),
  `OffSurface_StatusServed_HasNoList`, `OffSurface_LockedName_OffersNoEnableCall` (assert on `ToolSurfaceNames`
  constants and structured fields).
- Done when: the three tests and the existing fixture pass.
- Defaults: a missing `ToolSurfaceFilter` keeps today's text; lower-risk option on a tie.
- Effort: S
- Done: ff50eafa1, dde0f7819

### Step 4 - Status fields and dump file name (Q9)
- Files: `RoslynSentinel.Tools.Basic/ServerStatusTools.cs` (`McpServerStatusToolSurface`, `:383-400`, built at
  `:194-213`), `RoslynSentinel.Server.Advanced/ConsoleMode.cs` (`WriteStartupDump`, `:560-570`),
  `Tests.Tools.Basic` `McpServerStatusToolListingTests`, `Tests.Server/StartupDumpNameTests.cs` (new).
- Depends on: 1
- Effect: behaviour-changing: `McpServerStatus` reports the toolset name and source.
- Change: add nullable `Toolset` and `Source` to the record. Extract
  `public static string ConsoleMode.StartupDumpFileName(string? modeArg, string? toolsetName)`: `ModeArg` when set,
  else the toolset name (so toolset `all` still writes `tool_list_all.json`), else `custom`. The status
  how-to-enable hint (`ServerStatusTools.cs:312-316`) offers no `McpToolsetControl` call for a locked name (Q15).
- Tests: `Status_ToolsetLaunch_ReportsNameAndSource` (Tests.Tools.Basic);
  `StartupDump_ToolsetLaunch_UsesToolsetName` (Tests.Server); `Status_LockedName_OffersNoEnableCall`
  (Tests.Tools.Basic).
- Done when: the three tests pass. If a golden's schema hash moves, the dispatcher re-records it.
- Defaults: no other status field changes.
- Effort: S
- Done: bc6a7486d (`ToolSurfaceSource` in `Common` now serializes as a string; `StartupDumpFileName` returns the
  name suffix only)

### Step 5 - Subagent child launches `subagent-child`
- Files: `RoslynSentinel.Services.Advanced/SubAgent/SubAgentChildServerLauncher.cs` (`BuildServerArguments`, `:64`;
  `:34-49`), `RoslynSentinel.Tests.Harness/SubAgentLaunchTests.cs` (helper `:199-218`, tests `:220-286`),
  `docs/current/INBOX.md`.
- Depends on: none
- Effect: text-neutral for the model: same tool names (parity test). The child's `ModeArg` becomes empty.
- Change: emit `--toolset=` + `ToolSurfaceNames.SubAgentChild`; drop the mode, exclude and hide flags and the
  constants left unused. Tests resolve the toolset instead of parsing legacy flags. Add a `// TODO:` and one INBOX
  line: the four `replaceSnippet*` parameters are never emitted.
- Tests: `SubAgentLaunchTests`, asserting the flag and that the resolved set lacks the subagent tools and
  `WriteFile`.
- Done when: `SubAgentLaunchTests` passes.
- Defaults: no handling for a child built from a pre-P1 ref beyond a `// TODO:` (Q14).
- Effort: S
- Done: e3d5426c1

### Step 6 - Warn on a legacy flag beside a new surface flag (Q12)
- Files: `RoslynSentinel.Server.Advanced/ServerStartupHelpers.cs` (`ApplyStartupToolsets`, about `:146`, whose
  warnings both hosts already log), `RoslynSentinel.Tests.Server/McpToolsetControlTests.cs` (pattern at `:676`).
- Depends on: none
- Effect: behaviour-changing: one startup warning names each ignored legacy flag.
- Change: when `--toolset`, `--toolset-file` or `--tools` is present, `ApplyStartupToolsets` adds a warning for
  each of `--mode`, `--modes`, `--include-tools`, `--exclude-tools`, `--hide-tools` also present.
  The warnings are added before the `store is null` early return, and that branch
  (`ServerStartupHelpers.cs:180-183`) returns `warnings` instead of `Array.Empty<string>()`; the test covers it.
  `ResolveSurface` is not touched: it can only return a configuration problem, which halts the server.
- Tests: `LegacyFlagBesideToolset_Warns`.
- Done when: the test passes.
- Defaults: resolution itself does not change.
- Effort: S
- Done: 73092fb45

### Step 7 - Launch parameters `toolset`, `tools`, `additionalTools` (D7, D9, Q10, Q13, Q24)
- Files: `Engines.BuildTest/TestInstanceLauncher.cs` (`:63`, `:128`, `:367`, `:575`, `:822`, `:833`),
  `TestInstanceModels.cs` (`:35`, `:52`), `Tools.Basic/AdminTools.cs` (`:452-583`, StopServer about `:596-620`,
  `ApplyStopToolsets`), tests `TestInstanceLauncherTests`, `TestInstanceStopMissTests`, `AdminToolsTests`,
  `ClaudeLeanSchemaBudgetTests`, `docs/current/references/reference_live_server_freshness.md` (`:19`).
- Depends on: 1
- Effect: behaviour-changing: `McpServerControl` drops `mode` and `includeTools`, adds `toolset` and `tools`, and
  renames `toolsets` to `additionalTools`.
- Change: `NEW-DTO:` `TestInstanceSurface(TestInstanceSurfaceKind Kind, string Value)` with kinds `Toolset`,
  `Tools`, `LegacyMode`; `LaunchAsync`/`LaunchFromOutputAsync`/`BuildServerArguments` take it in place of
  `mode`/`includeTools`. Both `toolset` and `tools` given: refuse `InvalidArgument` naming both. Unknown `toolset`:
  `AdminTools` refuses before calling the launcher, with `NEW-DTO:`
  `UnknownToolsetDetail(string Toolset, IReadOnlyList<string> Candidates)` on `ResultError.StructuredDetail`
  (`TestInstanceException` carries only code and message), candidates from `ToolsetFileLoader.ShippedNames` and
  `NameCandidates.Rank`. Unknown names in `tools` are left to the child (`// TODO:`). Neither given (Q24): pure
  `TestInstanceSurface.ForLaunch(string? toolset, string? tools, string? parentToolset, ToolSurfaceSource?
  parentSource, string? parentModeArg)` (replaces `AdminTools.cs:474-476`): a shipped parent passes its name; else
  a non-empty `ModeArg` passes as `LegacyMode` (`// TODO:` P4); else `ToolSurfaceNames.ClaudeLean`. The result's
  `Toolset` field states what was used. `ControlTestInstancesAsync` and its `Result` form become
  `(operation, build, string? toolset, string? tools, int? pid, CancellationToken, string? additionalTools = null)`.
  Result DTOs (`LaunchedTestInstance`, `RunningTestInstance`): `Mode` becomes nullable, add trailing
  `string? Toolset = null`. The schema delta is not measured (D8 rule applies). Remove the
  `includeTools` branch of `ValidateToolSelection`; `IKnownToolClassNames` stays with a `// TODO:` for P4.
  Parameter descriptions state what each accepts (`tools`: tool or class names or `*`; `additionalTools`: tool,
  class or toolset names). `keepToolsets` keeps its name.
- Tests: `BuildServerArguments_ToolsetAndTools`, `Launch_DefaultSurface_FollowsParent` (engine);
  `LaunchTestInstance_UnknownToolset_RefusedWithCandidates`, `LaunchTestInstance_ToolsetAndTools_Refused`,
  `LaunchTestInstance_DefaultSurface_ReportsToolset` (`AdminToolsTests`); update the existing
  positional and named calls and the signature test (`TestInstanceLauncherTests` `:322-440`, `:470`).
- Done when: the three test classes and `ClaudeLeanSchemaBudgetTests` pass; the eight goldens that serve
  `McpServerControl` are re-recorded with unchanged name lists (D8: if over budget 51885, raise to measured + 200).
- Defaults: per `Defaults` of the skill; unlisted behaviour is a RESCOPE.
- Effort: M
- Done: 76d723178, d02d29d3c (schema budget 51885 to 52166, measured 51966)

### Step 8 - PlanStepRunner on `planstep-runner` (D2, D3, D14)
- Files: `Utilities.PlanStepRunner/RunnerOptions.cs` (`:62-214`), `Program.cs` (`:202-238`),
  `scripts/roslynsentinel-planstep.ps1` (`:105-111`, `:172`, `:259`),
  `Tests.Harness/PlanStepRunnerSurfaceTests.cs`, `docs/current/references/reference_model_eval_procedure.md`
  (`:581-599`), `Utilities.PlanStepRunner/RunnerServerLaunch.cs` (new), `docs/generated/configuration.md`
  (regenerate with `ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`; it lists `IncludeTools` at `:241`).
- Depends on: 3
- Effect: behaviour-changing: same tool names for the model; an off-surface call now gets the server's reply.
- Change: replace `IncludeTools` with `--toolset` (default `ToolSurfaceNames.PlanStepRunner`) and `--tools`
  (`--tools` suppresses the default, or the child halts on two sources); the script gets `-ToolSet`/`-Tools`. New
  `public static class RunnerServerLaunch`: `BuildServerArguments(...)` and
  `Task<bool> WaitForProjectsAsync(Func<Task<CallToolResult>> call, TimeSpan limit, CancellationToken)`. Delete
  here only the tests in `PlanStepRunnerSurfaceTests.cs:29-98` that reference `IncludeTools` or
  `DefaultIncludeTools`, since they stop compiling; the others (for example
  `Options_RelativeScratchRoot_ThrowsArgumentExceptionNamingTheVariable`) stay.
  Launch with `--solution=`; remove the `LoadSolution` call; before the model starts, call
  `ListSolutionItems(kind: projects)` on the raw client, repeating while it returns `SolutionLoadTimeout`, up to
  `SolutionLoadWait.DefaultTimeout`; an empty project list fails the step with a stated reason. Replace
  `FilteringToolHost` with the plain `McpClientToolHost`. Update the stale `--solution` comment at `:207-211`.
  `// TODO:` pre-P1 worktree refs do not know `--toolset` (Q14).
- Tests: `ServerArguments_UseToolsetAndSolution`, `ServerArguments_ToolsFlag_SuppressesDefaultToolset`,
  `SolutionCheck_EmptyProjectList_Fails`, `SolutionCheck_LoadTimeout_Retries`.
- Done when: `PlanStepRunnerSurfaceTests` (its allow-list cases may wait for Step 12) and
  `ConfigurationReferenceFreshnessTests` pass.
- Defaults: the loop guard in `ModelAgentRunner` is not touched.
- Effort: M
- Done: 53f55367c (the runner refuses `--toolset` together with `--tools`)

### Step 9 - Scripts and launch settings (D1)
- Files: `scripts/Launch-RoslynSentinelHttpServer.ps1` (`:22-28`, `:51-62`, `:89-90`),
  `roslynsentinel-vscode-control.ps1` (`:323-339`), `install.ps1` (`:37`), `Measure-ToolSchemaCost.ps1`
  (`:28`, `:41`, `:74`), `Invoke-ToolComparison.ps1` (`:29`, `:194`, `:212`), `Measure-CompilationWarmup.ps1`
  (`:186`), `roslynsentinel-movedriver.ps1` (`:7`, `:108`), `Properties/launchSettings.json` (git-ignored: edit
  locally, not committed), `Tests.ModelEval/KnownArgSetsTests.cs`.
- Depends on: 4 (or `tool_list_all.json` stops being written), 7 (or a toolset parent's child gets `claude-lean`)
- Effect: behaviour-changing for script callers: parameter names change. Served tools stay the same except HTTP
  `-Tools`, which today adds to `all` and will serve exactly the named tools.
- Change: `--mode=X` becomes `--toolset=<x lowercased>`. HTTP launcher: `-ToolSet` (default `all`) replaces
  `-Mode`; `-Tools` maps to `--tools` and suppresses the default; `-ExcludeTools` is removed. Movedriver:
  `--tools=*,CodeTransformTools`. `launchSettings.json` profiles with several modes or excludes stay as they are
  (D15); profiles with only `--include-tools` become `--tools=` with the same class names. Update any in-repo caller of a renamed script parameter (`Grep`). `ServerMode` keeps its field name.
- Tests: `KnownArgSetsTests`: one case per source flag a script emits (the HTTP launcher has two: `--toolset=`
  and `--tools=`, never together), taking its literal flag strings with variables replaced: toolset `all`, tools
  `ReadFile`, `$Port` `5000`, `$Bind` `loopback`, `$Depth` `off` (both settings accept only enum names, `StartupSetting.cs:236-256`), any other
  with a valid literal for its flag;
  today it scans only `roslynsentinel-mcp-launch.ps1` (`:226-255`).
- Done when: `KnownArgSetsTests` passes; `Grep` over this step's scripts finds no `--mode=`, `--include-tools` or
  `--exclude-tools` (comments in the pass-through `mcp-launch` scripts stay).
- Defaults: no other script behaviour changes.
- Effort: S
- Done: 6abc73c3e

### Step 10 - ModelEval surface helper; lean, full and edit arms (D6, D10, Q16)
- Files: `Tests.Harness/ModelEvalSurface.cs` (new), `Tests.ModelEval/ChainEvalToolSurface.cs`,
  `EditArmToolSurface.cs`, `ModelEvalMcpEnvironment.cs` (`:143-146`), tests `ChainEvalToolSurfaceLeanTests`,
  `EditArmToolSurfaceTests`, `EvalSurfaceCallabilityTests`, `EvalToolSurfaceParityTests`, `EvalToolsetParityTests`.
- Depends on: 1
- Effect: text-neutral: lean, full and each Advanced arm serve the same names as before.
- Change: `public static ToolsetResolveResult ModelEvalSurface.Resolve(string baseToolset,
  IReadOnlyList<string>? additions = null, IReadOnlyList<string>? exclude = null)` builds a `ToolsetDefinition`,
  calls `ToolsetResolver.Resolve(def, ToolSurfaceSource.Inline, ToolsetFileLoader.TryLoadShipped,
  DeclaredToolCatalog.Instance)` and throws on any problem; callers pass the result to the resolved-surface
  overloads. Member fates:
  `ChainEvalToolSurface` keeps `ToolsetEnvVar`, `IsFullValue`, `IsLeanValue`; `LeanAllowList` becomes the resolved
  `eval-lean` names; add `BaseToolsetName(string? value)` (`eval-lean` or `eval-full`); delete `NewModes`, both
  `NewHiddenTools`, `NewFullSurfaceHiddenTools`; update the fixture in the same file.
  `EditArmToolSurface` keeps `ArmHiddenTools` (the arm's excludes), `RegisterAdvanced`, `RegisterBasic` and
  `ArmTextRewrites`; add `Resolve(EditArm arm, string? toolsetValue)` (adds `EditSnippets` for that arm); delete
  `NewAdvancedModes` and `NewAdvancedHiddenTools`. `RegisterBasic` and `NewBasicModes` change in Step 11.
- Tests: the five classes above, updated; arms assert the served edit tool. If golden hashes move with unchanged
  names, re-record and report.
- Done when: those classes and `ChainEvalToolSurfaceTests` pass with unchanged name lists.
- Defaults: the env var names and values are unchanged.
- Effort: M
- Done: 1c3527e05 (under lean only `exclude` and arm-excluded names are locked now; `eval-lean` serves no
  `McpToolsetControl`)

### Step 11 - Basic-surface and fake-model fixtures (D10, D12, Q21)
- Files: `Tests.Harness/ModelEvalToolSurfaces.cs`; `Tests.ModelEval.Live/` `LargeResultPagingAgentTests`,
  `OrderPricingRefactorAgentTests`, `PlanImplementVerifyAgentTests`, `PlanOnlyAgentTests`,
  `PlanThenExecuteAgentTests`, `SizeThresholdAgentTests`, `WholeFileRewriteAgentTests`;
  `Tests.ModelEval/EditArmToolSurface.cs` (`RegisterBasic`, `NewBasicModes`), `ModelEvalToolSurfacesTests.cs`,
  `EditArmToolSurfaceTests.cs`, `EvalSurfaceCallabilityTests.cs`, `EvalToolSurfaceParityTests.cs` (hand copy of
  the `EditSnippets` arm at `:141-151`).
- Depends on: 2, 10
- Effect: behaviour-changing: the Basic-surface fixtures see `eval-lean` plus declared additions. As today, they
  ignore `ROSLYNSENTINEL_MODELEVAL_TOOLSET`.
- Change: record the names `ModelEvalToolSurfaces.Basic` serves today (its golden), then make it `eval-lean`, with
  `BasicWith(params string[] additions)` returning the registration callback, and add
  `EditArmToolSurface.RegisterBasicWith(params string[] additions)` returning the same for the arm-aware fixtures
  (`OrderPricingRefactor`, `WholeFileRewrite`, which register through `RegisterBasic`). Each non-default arm on
  Basic is `ModelEvalSurface.Resolve("eval-lean", additions, [.. ArmHiddenTools(arm)])`, with `EditSnippets` added for
  that arm, registered through the Basic overload (also used by `EvalSurfaceCallabilityTests.cs:59`); delete
  `NewBasicModes` and
  `NewWorkspaceAndSymbolNavigationModes`. A fixture adds a tool only if a prompt, assert or metric needs it and
  today's list serves it (candidate: `ListAll` for `OrderPricingRefactor`, `PlanImplementVerify`, `WholeFileRewrite`;
  `ApplyDiff` and `WriteFile` are not served today). `WorkspaceAndSymbolNavigation` becomes `Extends:
  ["workspace", "symbolnavigation"]` with unchanged names. Remove `ApplyDiffWithConfirmationCode` from three block
  lists and add a `// TODO:` there for the `ReplaceSnippet`/`Member` gap. `TranscriptReplayTests` stays on modes.
- Tests: `ModelEvalToolSurfacesTests`, `EvalSurfaceCallabilityTests`, `EvalToolSurfaceParityTests`: names equal
  base plus declared additions.
- Done when: those classes pass; the `Basic` goldens are re-recorded and the report lists names added and removed;
  the `WorkspaceAndSymbolNavigation` names are unchanged; `Grep` shows no prompt naming a tool its fixture lacks,
  except "do not call" mentions.
- Defaults: a fixture that needs a tool not listed here but served today gets it, named in the report.
- Effort: M
- Done: b4359c15c, adcd5f3e7 (Basic 58 to 18 names; `ListAll` added back for three fixtures)

### Step 12 - Delete `AgentToolAllowLists` and `FilteringToolHost` (D2)
- Files: `AgentLoop/AgentToolAllowLists.cs`, `AgentLoop/FilteringToolHost.cs`, `Tests.Harness/FilteringToolHostTests.cs`
  (all three via `DeleteFile`), `Tests.ModelEval.ErrorVariants/RunnerToolHostTests.cs` (`:157-225`),
  `EvalToolsetParityTests`, `ToolsetSurfaceParityTests` (`:82`), `PlanStepRunnerSurfaceTests`,
  `docs/current/references/reference_removed_code.md`.
- Depends on: 8, 10, 11
- Effect: text-neutral.
- Change: delete the two classes and the tests that exist only for them. In `RunnerToolHostTests`, make
  `FakeToolHost` (`:432`) return an error for unlisted names; keep the guard tests on it (limit reached ends
  `UnknownToolRequested`; a listed call resets the count, added if no remaining test covers it); delete
  `UnlistedCall_…` and `ListedCall_IsUnaffectedByTheFilter`, which test the filter. Rewrite
  `PlanStepRunnerSurfaceTests.Prompts_…` to resolve `planstep-runner`. Drop the parity tests that compare a toolset
  with a deleted list; log the removal.
- Done when: `Search` finds neither type name; `RunnerToolHostTests` and the parity classes pass.
- Defaults: no production caller may remain; one found is a RESCOPE.
- Effort: S
- Done: f9fc35970

### Step 13 - Docs and closeout
- Files: `reference_architecture_map.md`, `reference_roslynsentinel_mcp_launch.md`,
  `reference_vscode_control_script.md`, `reference_tool_comparison_harness.md`,
  `docs/generated/configuration.md` (regenerate), the proposal's Status and Progress, `TODO.md`.
- Depends on: 1-12
- Effect: text-neutral.
- Change: update the docs; run `Search(mode: text, query: "NotImplementedException")` over the touched files; run
  the touched test classes once more. After a full build, launch `--toolset=planstep-runner --solution=` once and
  confirm 19 tools and a non-empty project list.
- Done when: `ArchitectureDocFreshnessTests` and `ConfigurationReferenceFreshnessTests` pass.
- Out-of-run: one real PlanStepRunner step with a model, when a host is free.
- Effort: S
- Done: the closing commit. Live launch: 19 tools, 42 projects.

## Out of scope

- JSON toolsets P4: removing `--mode` and the other legacy flags, `ModeToToolClasses`, the `ClaudeLean*` sets, and
  switching `~/.mcp.json`.
- Per-session surfaces on a shared server.

## Risks and open decisions


Implementer defaults:

- Q9: `ActiveToolSurface` records the toolset name and source; status, the tool-list dump file name and the child
  launch default use it (today they read `ModeArg`, which is empty on a toolset launch).
- Q10: launch result DTOs gain a nullable toolset field beside `Mode`.
- Q11: tool-name lists in goldens and parity tests stay unchanged except the ModelEval fixtures of D10. Hashes are
  re-recorded only for the eight golden cases that serve `McpServerControl` (D7, D9) and for those ModelEval cases.
  Loop guard tests are rehosted on a plain fake host.
- Q24: a launch with neither `toolset` nor `tools` follows the parent: a shipped toolset passes its name, a legacy
  mode passes `--mode` (`// TODO:` JSON toolsets P4), a file or inline source gets `claude-lean`, stated in the
  response.
- Q15: for an excluded name the off-surface text offers no enable call (today `CallToolFailureHandler.cs:170-178`
  offers `McpToolsetControl`, which refuses a locked name).
- Q16: `ROSLYNSENTINEL_MODELEVAL_TOOLSET` keeps its values (unset is `eval-lean`, `full` is `eval-full`).
- Q17: the per-phase tool filters in `PlanImplementVerifyAgentTests` (`BlockedToolNames`,
  `ROSLYNSENTINEL_LLM_MINIMAL_TOOLS`) are phase rules, not surface selection, and stay.

Low-likelihood edges:

- Q12: a legacy flag beside a new surface flag is silently ignored (warn, naming it).
- Q13: an unknown toolset name given to a launch tool (refuse before launching).
- Q14: a pre-P1 worktree ref does not know `--toolset` (no handling; `// TODO:`).
