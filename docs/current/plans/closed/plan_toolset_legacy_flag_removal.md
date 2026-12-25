# Plan: Remove the legacy tool-surface flags (JSON toolsets P4)

**Status:** IMPLEMENTED 2026-12-25. Commits: b7bfc5d08 (1), ca62a37d9 (2), 57cfc191d (3), 4e8d2eaf2 (4), 42c455de7 (5), local host config, no commit (6), b1fc36ddc (7), 35997732d (8), c1f396e68 (9), a06ec810a and 5af28714b (10), 5b72d281f (11), 9ce37aca2 (12). Deviation, Step 10: the parity case `planstep-default-include` passes its old class list through `--tools=`, because `planstep-runner` serves fewer tools than its golden.

**Part of:** [proposal_json_toolset_definitions.md](../../proposals/proposal_json_toolset_definitions.md), P4
(tool-surface controller stage G).

## Problem
P1-P3 made named JSON toolset files the way to choose a tool surface, but the old inputs (`--mode`,
`--include-tools`, `--exclude-tools`, `--hide-tools`) are still accepted beside them, so two systems
remain and the composition problem in the proposal's "The gap" section is still possible.

## Original intent
Approved by the owner 2026-12-23; changed by the owner the same day (`--toolsets` is renamed, see Q8 and B8).

**Goal:** the toolset flags (`--toolset`, `--toolset-file`, `--tools`) are the only way to choose a tool
surface.

Hard requirements:
- Delete `--mode`, `--modes`, `--include-tools`, `--exclude-tools`, `--hide-tools` and the test-instance
  `--mode` pass-through outright.
- `--toolset` takes a comma list.
- Registrations that apply only to `claude-lean` read the resolved surface instead of the toolset name,
  before anything is deleted.
- The host MCP config and the `launchSettings` profiles move to the toolset flags.
- A server started with a removed flag fails startup and names the replacement.
- `--toolsets` is renamed to `--additional-tools`: additive on top of the surface; it and
  `McpServerControl` `additionalTools` accept class, toolset and tool names alike.

**Non-goals:** no change to which tools any shipped toolset serves;
per-session surfaces on a shared server and the proposal's other open questions stay deferred.

**It worked when:** no script, config, launcher or test passes a legacy flag; every shipped toolset's
resolved tool list is unchanged; a removed flag fails startup naming the replacement; Build has 0 errors and
tests have 0 failures.

**Why:** one surface source per launch, stated in one file.

**Parent target state:** [proposal](../../proposals/proposal_json_toolset_definitions.md): a launch takes
exactly one surface source and `ModeToToolClasses` is gone.

## Decision
- 2026-12-23 (owner, before this session): delete the legacy flags outright, no deprecation period; let
  `--toolset` take a comma list; surface-read the `claude-lean`-only registrations first.
- 2026-12-23 (owner): intake confirmed, including fail-startup on a removed flag and `--toolsets` staying
  (the second is replaced by Q8 below).
- 2026-12-23 Q1 (owner): a removed flag or bad surface launch leaves the server halted (McpServerStatus
  reports the reason and the replacement), not exited; it is what every configuration problem does.
- 2026-12-23 Q2 (owner): a launch with no surface flag is halted the same way, naming `--toolset`,
  `--toolset-file` and `--tools`; no default surface and no exit code 2.
- 2026-12-23 Q3 (owner): the implementing run edits `~/.mcp.json` itself, after the comma list builds and
  before the legacy flags are removed; the owner restarts the server.
- 2026-12-23 Q8 (owner): keep the startup flag, renamed `--additional-tools`, so it is clearly additive.
  `--toolsets` becomes a removed flag under Q1.
- 2026-12-23 design review (phase 5): checklist items 1-7, 14, 15 pass, no exception. `OptInClasses` is kept
  by hand (item 15) because which classes `*` skips is a policy choice; the `all` golden catches drift.
- 2026-12-23 B8 (owner, replaces "tool names only" in Q8): `--additional-tools` and `McpServerControl`
  `additionalTools` both accept class, toolset and tool names, in parity.
- 2026-12-23 A11 (owner): launches used for evals keep excluding WholeFileWrite: eval models misuse it, and
  strong models use it as a bypass (writing whole files instead of editing with tools). So both `--bind=any`
  launch profiles keep the exclusion, each through a toolset file (`extends` + `exclude`; an excluded tool is
  also locked). The other profiles may drop it. No shipped toolset changes.
- 2026-12-24 A16 (owner): the owner's Claude Code registration (`~/.mcp.json`) excludes `WriteFile` only, through
  a local toolset file; `CreateFile`, `DeleteFile` and `MoveFile` stay. Shipped `claude-lean` is unchanged.
- 2026-12-24 (owner, amends Q3): the `~/.mcp.json` part of Step 6 (its toolset file and both blocks) runs early, right
  after Step 1 and before Step 4, because `--toolset-file` with `extends` already works. The rest of the plan can then run
  unattended. Checked at 9914abee9 with `--list-tools`: same tools as `--mode=claude-lean,subagenteval` minus `WriteFile`.
  Every open session must be reloaded before Step 10 is committed: a server started with `--mode` halts from then on.
- 2026-12-23 B15 (implementer default): enable hints name `--additional-tools` (additive), not `--tools` as
  the proposal says.
- 2026-12-23 Readiness (plan-design): independent review clean at 0ef7a247c (two rounds; the round 2 findings
  were mechanical and were applied without a third).

## Anchors
| Kind | Target | Expect |
| --- | --- | --- |
| snippet | `RoslynSentinel.Server.Advanced/ToolSurfaceArgs.cs`: `result = BuildLegacy(catalog);` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`: `internal static (HashSet<string> ActiveModes, HashSet<string> IncludeTools) LegacyArgsFor(ToolsetResolveResult surface)` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`: `if (activeModes.Contains(ToolClassRegistry.ClaudeLeanMode))` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`: `var surfaceToolClasses = ServerStartupHelpers.ResolveActiveToolClasses(` | 1 match |
| snippet | `RoslynSentinel.Common/ToolSurface/ToolSurfaceNames.cs`: `public const string ControlTool = "McpToolsetControl";` | 1 match |
| snippet | `RoslynSentinel.Common/Configuration/StartupSettings.cs`: `private static void AddUnknownFlags(` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ServerStartupHelpers.cs`: `internal static IReadOnlySet<string> AllModeClasses()` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/DeclaredToolCatalog.cs`: `WildcardClasses = ServerStartupHelpers.AllModeClasses();` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ToolSurface/Shipped/all.json`: `"tools": ["*"]` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ToolSurface/ToolsetResolver.cs`: `foreach (var entry in definition.Exclude)` | 1 match |
| path | `RoslynSentinel.Server.Advanced/ShippedToolsets.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Common/Configuration/RemovedFlagAttribute.cs` | absent (new); not git-ignored |
| probe | `MoveMember` `ForModes` into `ShippedToolsets` | probe record: "Q7, route" below |
| slice | Step 1: 2 files, 3 edits | within tier D0 |
| slice | Step 5: 3 files, 4 edits | within tier D0 |

## Grounding notes (2026-12-23, HEAD 0ef7a247c)
- `*` in `all.json` expands through `AllModeClasses()`, so deleting `ModeToToolClasses` needs a
  replacement: declared tool classes minus an opt-out list (proposal, "File schema") minus the always-on
  classes.
- An unknown flag today is an `UnknownFlag` configuration problem: the server stays up halted
  (McpServerStatus and tool search only). Exit code 2 comes only from `HandleNoActiveTools`, on the legacy
  path.
- The served tools already come from the resolved surface. `activeModes`/`includeTools` feed only the
  tab-store gate, the status report, hints, logs and the stdio smoke resolve.
- `--toolset=claude-lean` still reaches the mode table through `LegacyArgsFor`.
- `ToolsetResolver.ResolveNames` is shared by `--toolsets`, `McpToolsetControl`, `StopServer` and tab restore,
  and already accepts class, toolset and tool names.
- `--toolset-file` resolves `extends` against the shipped files (`ToolsetFileLoader.TryLoadShipped`).
- `ActiveToolSurface` keeps no toolset file path or inline list.
- The host config `~/.mcp.json` passes `--mode=claude-lean, subagenteval` in its `mcpServers` and its
  `servers` block. The remote host's `start-server.cmd` passes `--tools=`; nothing to change there.
- `*.json` is git-ignored, so `launchSettings.json` and local toolset files are never committed.
- Overlap: `plan_service_tests_into_service_projects.md` (APPROVED) moves test files. Do not run the two
  at the same time.
- Baseline note: the nightly at e30cb84a failed 3 `DescribeAsync_Cs01xx` tests.

## Investigation and probe results (2026-12-23)

**Q4, removed flags (implementer default).** `ConfigureAll` (`Common/Configuration/StartupSettings.cs`) runs
group `PostConfigure` (surface resolution) before `AddUnknownFlags`; any problem halts; McpServerStatus
returns the `ConfigurationProblem` records, stderr prints `Expected`.

**Q5, `LegacyModeToolset.ForModes` inventory.** 81 calls in 64 test files (`Tests.Server`, `Tests.Harness`),
no production caller; every mode name used has a shipped file. About a dozen files pass extra arguments,
mostly an empty `include` set (Step 2).

**Q7, route.** Dry run: `MoveMember(sourceFilePath: RoslynSentinel.Server.Advanced/ToolSurfaceArgs.cs,
LegacyModeToolset, [ForModes, Build] -> ShippedToolsets, createStaticTarget, dryRun)` validated with no new
errors and retargeted every caller. Moving `ForModes` alone fails while its body calls `Build` (CS0103).
`ChangeSignature` refuses to remove a parameter the body uses, and cannot change a parameter type.
`MoveMember` creates a new target class only as `<source folder>\ShippedToolsets.cs`.

## Execution rules
Run mode: Batched - 12 steps, most of them cross-project or wider than the Haiku tiers.

- Every step except 6 ends with `Build` 0 errors and its own commit. Tests are run by the dispatcher, one
  run at a time; never a solution-wide unfiltered run.
- A step also adds the rows of the test table that carry its number.
- Do not run while `plan_service_tests_into_service_projects.md` is in progress.
- The served tool LIST of every shipped toolset must not change; a tool-list golden diff is a RESCOPE, not an
  update. Steps 4 and 7 do change the `McpServerControl` description, so its hash in
  `Tests.Harness/ToolSurfaceGolden/*.txt` and its text in `_catalog.json` change; update those.
- The `DescribeAsync_Cs01xx` nightly failures predate this plan: if they still fail, report them as such.
- Pair: Steps 4 and 5. Everything else runs in order.

| Step | Files | Projects | Lane | Effort |
| --- | --- | --- | --- | --- |
| 1 Tab store reads the surface | 2 | 2 | implementer | S |
| 2 Hand-rewrite the special `ForModes` calls | ~20 | 2 | implementer-senior | M |
| 3 Move `ForModes` to `ShippedToolsets` | 2 by hand, ~62 by tool | 3 | implementer-senior | M |
| 4 `--toolset` comma list | ~14 | 3 | implementer-senior | M |
| 5 `RemovedFlag` mechanism | 3 | 2 | implementer | S |
| 6 Host configs move | 4 | 0 | dispatcher | S |
| 7 `--additional-tools` | ~25 | 4 | implementer-senior | M |
| 8 Test-instance pass-through | 4 | 3 | implementer-senior | S |
| 9 Stop reading modes | ~35 | 3 | implementer-senior | M |
| 10 Remove the flags and legacy path | ~20 | 5 | implementer-senior | M |
| 11 Delete the mode table | ~17 | 3 | implementer-senior | M |
| 12 Docs and leftover sweep | ~10 | 2 | dispatcher | S |

## Tests
No baseline run: nothing is judged against a number. Schema budget: the `McpServerControl` description
changes are small (headroom about 200, `ClaudeLeanSchemaBudgetTests`); if a budget fails, raise it to
measured + 200.

| Test (class.method) | Layer | Behaviour and asserts | Step |
| --- | --- | --- | --- |
| `TabToolsetRegistrationTests.InlineSurfaceServingToolsetControl_RegistersTabStore` (new) | server | tab dir given, surface names `McpToolsetControl`: a `TabToolsetStateStore` is registered | 1 |
| `TabToolsetRegistrationTests.SurfaceWithoutToolsetControl_RegistersNoStore` | server | the service is absent | 1 |
| `ToolSurfaceArgsTests.ToolsetList_IsUnion` | server | `--toolset=a,b` enables exactly the union of `a` and `b` | 4 |
| `ToolSurfaceArgsTests.ToolsetList_UnknownName_ReportsCandidates` | server | problem names the unknown entry; `Candidates` not empty | 4 |
| `ToolSurfaceArgsTests.ToolsetList_MatchesLegacyModeList` (temporary) | server | `claude-lean,subagenteval` equals the `--mode` list's enabled and locked sets; deleted in Step 10 | 4 |
| `StartupSettingRegistryTests.RemovedFlag_ProblemNamesReplacement` | common | `Kind == UnknownFlag`, `Candidates` holds the replacement (synthetic setting group) | 5 |
| `McpToolsetControlTests.AdditionalTools_ClassAndToolsetNames_AreApplied` (new) | server | a class name and a toolset name given to the flag enable their tools | 7 |
| `McpToolsetControlTests` and `StartupToolsetRestoreTests` `ApplyStartupToolsets_*` (new flag name) | server | restored tab state still replaces the flag | 7 |
| `ServerControlToolsTests.AdditionalTools_ClassName_IsAccepted` (new) | tool | a class name passes validation, same as a tool name | 7 |
| `TestInstanceLauncherTests.BuildServerArguments_*` (rewritten) | engine | child gets `--additional-tools`, never `--mode`; a `--toolset` list passes through | 4, 7, 8 |
| `McpToolSearchToolTests` `EnabledBy` cases (rewritten) | tool | equals the one shared hint formatter | 9 |
| `ToolSurfaceArgsTests.RemovedFlags_Halt_NamingReplacement` (6 cases) | server | each removed flag: problem with the replacement in `Candidates` | 7 (`--toolsets`), 10 |
| `ToolSurfaceArgsTests.NoSurfaceFlag_Halts_NamingSurfaceFlags` | server | `Candidates` is the three surface flags | 10 |
| `DeclaredToolCatalogTests.Wildcard_IsDeclaredMinusOptIn` | server | set equality: declared minus opt-in minus always-on | 11 |
| `ToolsetSurfaceParityTests`, `ToolSurfaceParityTests`, `EvalToolsetParityTests` | server | served tool lists unchanged | 3, 4, 7, 10, 11 |

## Steps

### Step 1 - Tab store reads the surface
- Files: `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`,
  `RoslynSentinel.Tests.Server/TabToolsetRegistrationTests.cs` (new)
- Depends on: none
- Effect: behaviour-changing only for a surface that serves `McpToolsetControl` without being `claude-lean`
  and has `--tab-state-dir`: it now gets the tab store.
- Change: extract the tab-store registration into
  `internal static void AddTabToolsetState(IServiceCollection services, ToolsetResolveResult surface, string? tabStateDir)`,
  called from `RegisterRoslynSentinelToolsBasic` with `ServerInstancePaths.Current.TabStateDir` (a test cannot
  set that path). Its condition is `surface.EnabledToolNames.Contains(ToolSurfaceNames.ControlTool)` and a
  non-empty dir, replacing the two nested checks (`activeModes.Contains(ToolClassRegistry.ClaudeLeanMode)` and
  `surfaceToolClasses.Contains("ToolsetControlTools")`). Tests call the new method.
- Done when: `Build` 0 errors; `TabToolsetRegistrationTests` and `McpToolsetControlTests` pass.
- Defaults: `LegacyArgsFor` stays until Step 9. Unspecified behaviour is a RESCOPE.
- Effort: S

### Step 2 - Hand-rewrite the special ForModes calls
- Files (test projects only):
  - calls that pass a second argument (mostly an EMPTY `include` set): `ToolManifestListToolsTests`,
    `ActiveToolSurfaceLiveTests`, `CallToolFailureFilter`, `ClaudeLeanSchemaBudgetTests`,
    `HiddenParametersParityTests`, `HttpToolsetEnablementTests` (a multi-line call), `ServerStartupHooks`,
    `ToolSurfaceCache`, `ToolSurfaceController`, `ToolSurfaceControllerWiringTests`, `ToolSurfaceParameter`
    test files;
  - calls with real include, exclude, hide, all-mode or empty-mode inputs: `ToolSurfaceEmptyCollectionTests`,
    `ToolSurfaceParityTests`, `McpToolsetControlTests`, `ClaudeLeanModeTests`, `DependencyInjectionTests`,
    `IMethodExtractorRegistrationTests`, `ErrorPolicyFilterTests`;
  - deleted: `LegacyModeToolsetForModesTests`, `UmbrellaIncludeToolsTests`.
  Find the exact set with `Search(mode: references, query: "ForModes", includeTests: true)`.
- Depends on: 1
- Effect: text-neutral (tests only).
- Change: leave every `ForModes` call passing one argument, the mode set.
  - An empty include/exclude/hide argument: drop it and its now-unused local.
  - `ToolSurfaceParityTests.ListToolsForArgvAsync`: get the surface for its argv the way `ServerStdio.cs` does
    (configure from the argv, then take the resolved surface) instead of calling `ForModes`. Cases and goldens
    are not touched here.
  - Real include or exclude elsewhere: build the surface with
    `ToolsetResolver.Resolve(definition, ToolSurfaceSource.Inline, ToolsetFileLoader.TryLoadShipped,
    DeclaredToolCatalog.Instance)` from `ToolsetFileLoader.FromInlineList(...)`, or delete the case when it
    tests only legacy composition.
  - A surface meant to serve no tools: a `ToolsetDefinition` with `Exclude` (the shape of
    `Shipped/eval-lean.json`), not an empty inline list.
  - Calls passing every `ModeToToolClasses` key stay as they are.
- Done when: `Build` 0 errors; `Tests.Harness` and `Tests.Server` pass; no `ForModes` call passes a second
  argument.
- Defaults: kept cases keep their golden file unchanged. Delete rather than emulate legacy composition.
- Effort: M

### Step 3 - Move ForModes to ShippedToolsets
- Files: `ToolSurfaceArgs.cs`, `RoslynSentinel.Server.Advanced/ShippedToolsets.cs` (new, project root); the
  remaining test files by tool
- Depends on: 2
- Effect: text-neutral for production; tests now get the shipped surface (`Source == Shipped`).
- Change, in order:
  1. `ReplaceSnippet`: the `ForModes` body returns the union over `activeModes` of
     `ToolsetResolver.Resolve(ToolsetFileLoader.LoadShipped(name), ToolSurfaceSource.Shipped,
     ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance)`: `ToolsetName` = the loaded
     definitions' `Name` values joined with `,` (not the caller's casing), enabled = union, locked = union of
     locked minus enabled.
  2. `ChangeSignature`: remove `includeTools`, `excludeTools`, `hideTools`.
  3. `ReplaceSnippet`: parameter type `IReadOnlyCollection<string>`.
  4. `MoveMember`: `ForModes` into new static class `ShippedToolsets`.
  5. `RenameSymbol`: `ForModes` to `Resolve`, parameter `names`.
  6. Callers that pass every `ModeToToolClasses` key pass `ToolsetFileLoader.ShippedNames` instead.
- Done when: `Build` 0 errors; `Tests.Harness` and `Tests.Server` pass.
- Defaults: duplicate names count once; order as given. A test that fails because a shipped surface differs
  from the old mode surface is a RESCOPE naming the tool and toolset.
- Effort: M

### Step 4 - --toolset comma list
- Files: `ToolSurfaceArgs.cs`, `ShippedToolsets.cs`, `ServerControl/ServerControlTools.cs`,
  `ToolSurfaceArgsTests`, `TestInstanceLauncherTests`, `docs/generated/configuration.md`,
  `Tests.Harness/ToolSurfaceGolden/*.txt` and `_catalog.json`
- Depends on: 3. Pairs with: Step 5
- Effect: behaviour-changing: `--toolset` and `McpServerControl` `toolset` accept a comma list.
- Change: one split helper on `ShippedToolsets` (split on `,`, trim, drop empties), used by `ResolveSurface`
  (which then calls `ShippedToolsets.Resolve`) and `LaunchSurfaceRefusal`. An unknown entry reports as
  today's `UnknownToolset` problem with candidates; a list with no entries is the same problem on the raw
  value. `LaunchSurfaceRefusal` checks each entry; its retry repeats the whole list with only the bad entry
  replaced, and its "names one shipped toolset" wording changes to match. Update the flag and parameter
  descriptions; regenerate `configuration.md` as `ConfigurationReferenceFreshnessTests` says.
- Done when: `Build` 0 errors; `ToolSurfaceArgsTests`, `TestInstanceLauncherTests`,
  `ConfigurationReferenceFreshnessTests`, `ClaudeLeanSchemaBudgetTests`, `ToolSurfaceParityTests`,
  `ToolsetSurfaceParityTests`, `EvalToolsetParityTests`, `ServerControlToolsTests` pass.
- Defaults: a single name behaves exactly as today. Budget raised to measured + 200.
- Effort: M

### Step 5 - RemovedFlag mechanism
- Files: `RoslynSentinel.Common/Configuration/RemovedFlagAttribute.cs` (new),
  `RoslynSentinel.Common/Configuration/StartupSettings.cs`,
  `RoslynSentinel.Tests.Common/StartupSettingRegistryTests.cs`
- Depends on: none. Pairs with: Step 4
- Effect: text-neutral (nothing carries the attribute yet).
- Change: `[AttributeUsage(Class, AllowMultiple = true)] RemovedFlagAttribute(string flag, string replacement)`
  in `RoslynSentinel.Common.Configuration`; `replacement` is the flag to use, comma separated if several.
  `AddUnknownFlags` reads it from the setting group types: for a matching unknown flag, `Candidates` = the
  replacement flag names and `Expected` = one sentence naming them. `Kind` stays `UnknownFlag`.
- Done when: `Build` 0 errors; `StartupSettingRegistryTests` passes.
- Defaults: the sentence states facts only. A flag with no attribute behaves as today.
- Effort: S

### Step 6 - Host configs move to --toolset
- Files: `C:\Users\Administrator\.mcp.json`, `C:\Users\Administrator\claude-lean-nowritefile.toolset.json` (new, outside
  the repo so a clean cannot remove it), and under `RoslynSentinel.Server.Advanced/Properties/` (all
  git-ignored, local only, so no commit): `launchSettings.json`, `claude-lean-nowrite.toolset.json` (new),
  `all-nowrite.toolset.json` (new)
- Depends on: 4, committed and built; the `.mcp.json` part and its toolset file only on 1 (Decision, 2026-12-24)
- Effect: behaviour-changing for this host after its next server restart.
- Change:
  - Create `claude-lean-nowritefile.toolset.json`, in the shape of `Shipped/eval-lean.json`: `extends`
    `claude-lean`, `subagenteval`; `exclude` `WriteFile` (the tool, not the class).
  - In both `.mcp.json` blocks replace `--mode=claude-lean, subagenteval` with
    `--toolset-file=C:\Users\Administrator\claude-lean-nowritefile.toolset.json`.
  - Create the two toolset files, in the shape of `Shipped/eval-lean.json`:
    `claude-lean-nowrite` = `extends` `claude-lean`, `subagent`; `exclude` `WholeFileWriteTools`.
    `all-nowrite` = `extends` `all`, `admin`; `exclude` `WholeFileWriteTools`.
  - Profile `Claude-Lean (HTTP)`: replace `--modes=claude-lean,subagent` and `--exclude-tools=...` with
    `--toolset-file=<absolute path of claude-lean-nowrite.toolset.json>`. Profile `All (HTTP)`: the same with
    `all-nowrite`.
  - Every other `--mode`/`--modes` value becomes `--toolset=<same list, lower case>`.
  - Profiles `Avaal`, `RoslynSentinel`, `Avaal (HTTP)` have no surface flag: add `--toolset=all`.
  - Tell the owner to restart the server; do not wait for it.
- Done when: every file parses as JSON, `.mcp.json` and `launchSettings.json` contain no `--mode` or
  `--exclude-tools`; `KnownArgSetsTests` passes; for each toolset file, the server run with
  `--toolset-file=<path> --list-tools` lists no `WriteFile` and still lists `CreateFile`. (Excluding
  `WholeFileWriteTools` also drops `DeleteFile`, `MoveFile` and the diff tools, as today's exclude does.)
  The same run of the `claude-lean-nowritefile` file lists no `WriteFile` and still lists `CreateFile`,
  `DeleteFile` and `MoveFile`.
- Defaults: no other argument changes. A refused edit is reported to the owner with the exact line to change.
- Effort: S

### Step 7 - --additional-tools replaces --toolsets
- Files: `ServerHostSettings.cs`, `ServerStartupHelpers.cs`, `ServerControl/ServerControlTools.cs`,
  `ServerControl/ToolsetControlTools.cs`, `ToolSurfaceArgs.cs`,
  `RoslynSentinel.Common/ToolSurface/ToolSurfaceNames.cs`,
  `RoslynSentinel.Engines.BuildTest/TestInstanceLauncher.cs`; comments in `ServerStdio.cs`, `ServerHttp.cs`,
  `ActiveToolSurface.cs`, `TabToolsetState.cs`; tests `McpToolsetControlTests`, `StartupToolsetRestoreTests`,
  `ActiveToolSurfaceLiveTests`, `HttpToolsetEnablementTests`, `TestInstanceLauncherTests`,
  `ServerControlToolsTests`, `ToolSurfaceControllerWiringTests`, `ToolSurfaceArgsTests`; `docs/generated/configuration.md`,
  `Tests.Harness/ToolSurfaceGolden/*.txt` and `_catalog.json`
- Depends on: 5, 6
- Effect: behaviour-changing: the flag is renamed; what it and `McpServerControl` `additionalTools` accept
  (class, toolset and tool names, through `ResolveNames`) does not change.
- Change: define the string `--additional-tools` once in `RoslynSentinel.Common.ToolSurface`; rename
  `ToolsetsSetting` to `AdditionalToolsSetting` with that flag; add
  `[RemovedFlag("--toolsets", "--additional-tools")]` to `ToolSurfaceSettings`; `ParseToolsetNames` and the
  launcher use the new flag. Update the descriptions and all seven `--toolsets` hint strings
  (`Search(mode: text, query: "--toolsets")`). Both the flag and the parameter description say they take tool,
  class or toolset names.
- Done when: `Build` 0 errors; `McpToolsetControlTests`, `StartupToolsetRestoreTests`,
  `ActiveToolSurfaceLiveTests`, `HttpToolsetEnablementTests`, `TestInstanceLauncherTests`,
  `ServerControlToolsTests`, `ToolSurfaceControllerWiringTests`, `ConfigurationReferenceFreshnessTests`,
  `ClaudeLeanSchemaBudgetTests`, `ToolSurfaceParityTests`, `EvalToolsetParityTests`, `ToolSurfaceArgsTests` pass; a search for `--toolsets` over production
  code finds only the `RemovedFlag` line.
- Defaults: an unknown name behaves as today. Restored tab state still replaces the flag's names. Tests that
  assert the literal text get the new flag name.
- Effort: M

### Step 8 - Test-instance --mode pass-through
- Files: `RoslynSentinel.Engines.BuildTest/TestInstanceModels.cs`, `.../TestInstanceLauncher.cs`,
  `ServerControl/ServerControlTools.cs`, `TestInstanceLauncherTests`, `ServerControlToolsTests`,
  `LaunchedTestInstanceRenderSeamTests`
- Depends on: 7
- Effect: behaviour-changing: a child no longer receives `--mode`, and the launch and list responses lose
  their mode field.
- Change: delete `TestInstanceSurfaceKind.LegacyMode`, `ReportedMode`, the `Mode` field of
  `LaunchedTestInstance` and `RunningTestInstance`, and the `parentModeArg` parameter of `ForLaunch`. With no
  `toolset` or `tools`: a parent with a shipped toolset (or list) passes it on; any other parent gives
  `claude-lean` (today's behaviour for a File or Inline parent). Add
  `// TODO: a child built before the toolset flags does not start`.
- Done when: `Build` 0 errors; `TestInstanceLauncherTests`, `ServerControlToolsTests` and
  `LaunchedTestInstanceRenderSeamTests` pass.
- Defaults: the response keeps reporting the child's surface.
- Effort: S

### Step 9 - Stop reading modes
- Files: `ServiceRegistrationExtensionsBasic.cs`, `...Advanced.cs`, `ToolSurface/ActiveToolSurface.cs`,
  `ServerControl/ServerStatusTools.cs`, `ServerControl/DeclaredToolListing.cs`,
  `ServerControl/ToolsetControlTools.cs`, `ServerStartupHelpers.cs` (`LogStartup`), `ConsoleMode.cs`
  (`StartupDumpFileName`, `WriteStartupDump`), `ServerStdio.cs`, `ServerHttp.cs`, `PostStartupActions.cs`;
  tests `McpToolSearchToolTests`, `EvalSurfaceCallabilityTests`, `StartupDumpNameTests`, the roughly 20 that
  construct `ActiveToolSurface`, and any other test reading a removed field
- Depends on: 8
- Effect: behaviour-changing: `McpServerStatus` drops the mode, active-modes, include and exclude fields;
  hints, the startup log line and the dump file name use the toolset name.
- Change: active tool classes = classes of `surface.EnabledToolNames` (this replaces `LegacyArgsFor`, which is
  deleted, the `ResolveActiveToolClasses` call that sets `surfaceToolClasses`, and the `ClassModes` /
  `BuildClassToModes()` use in `ServiceRegistrationExtensionsBasic.cs`). The stdio smoke resolve runs over
  those classes. In `DeclaredToolListing.DescribeHowToEnable` replace only the mode, include and exclude
  branches with two cases, defined once: a locked tool ("excluded by this surface") and any other ("add
  `--additional-tools=<tool>`"). The `McpToolsetControl` enable hint and the "not registered" diagnostic stay.
  The `ToolsetControlTools` error names `--toolset claude-lean`.
- Done when: `Build` 0 errors; `Tests.Server` and `Tests.Harness` pass (includes `EvalSurfaceCallabilityTests`).
- Defaults: a removed field is removed, not renamed. Log and dump naming use `ToolsetName`; the dump name
  keeps today's `,` to `_` mapping.
- Effort: M

### Step 10 - Remove the flags and the legacy path
- Files: `ToolSurfaceArgs.cs`, `ServerHostSettings.cs`, `ServerStartupHelpers.cs`, `ServerStdio.cs`,
  `ServerHttp.cs`, `ConsoleMode.cs`, `RoslynSentinel.Common/ToolSurface/ToolSurfaceSource.cs`,
  `RoslynSentinel.Utilities.PlanStepRunner/Program.cs`, `docs/generated/configuration.md`; the tests in
  "Test disposition" below
- Depends on: 9, and Step 6's Done when (both `.mcp.json` blocks use `--toolset-file`)
- Effect: behaviour-changing: the five flags halt the server naming their replacement; no surface flag halts
  instead of exiting with code 2.
- Change: delete the five setting descriptors and add their `RemovedFlag` attributes (`--mode`, `--modes`,
  `--include-tools` to `--toolset,--tools`; `--exclude-tools`, `--hide-tools` to `--toolset-file`). Replace
  `result = BuildLegacy(catalog);` with a problem whose candidates are the three surface flags. Delete
  `BuildLegacy`, `LegacyModeToolset`, `ParseHideTools`, `HandleNoActiveTools`, the three `Describe*`
  diagnostics, the legacy warning block in `ApplyStartupToolsets`, `KnownToolClassNames`,
  `NormalizeToolClassNames`, `ParseArgs`' `allModes` parameter and mode/include/exclude outputs, and the
  `AllModes` fields in `ServerStdio.cs`, `ServerHttp.cs` and `ToolSurfaceParityTests`. `RenameSymbol`
  `ToolSurfaceSource.ModeAlias` to `Halted`. In `Program.cs` add
  `// TODO: a removed flag passed to the runner is ignored silently`.
- Test disposition: delete `NoActiveToolsStartupTests`, `ToolClassNameResolutionTests`, the legacy parse,
  hide and include cases in `ClaudeLeanModeTests`, `ExperimentalModeTests` and `ToolSurfaceArgsTests`,
  `LegacyFlagBesideToolset_Warns`, the temporary parity test.
  `DeclaredToolCatalogTests.WildcardEqualsModeAllExpansion`: rewrite or delete if it calls a removed member.
  `ToolSurfaceParityTests` argv: a mode-only case passes `--toolset=<same list, lower case>`;
  `planstep-default-include` passes `--toolset=planstep-runner`; `subagent-child` passes
  `--toolset=subagent-child`; `include-WorkspaceTools` passes `--tools=WorkspaceTools`; the exclude, hide and
  mode-plus-include cases are deleted. Delete a golden file only when no test reads it
  (`ToolsetSurfaceParityTests.CaseFor` reads the `mode-*` ones). Rewrite to toolset flags:
  `ToolManifestListToolsTests`, `ToolSurfaceEmptyCollectionTests`, `ToolClassSelectionTests`. Give a surface
  flag to `McpServerStatusWireSizeTests` and the `ConfigureAll` tests of `KnownArgSetsTests` (keep its script
  scan). Drop the absence asserts in `SubAgentLaunchTests` and `PlanStepRunnerSurfaceTests`.
- Done when: `Build` 0 errors; `Tests.Harness`, `Tests.Server`, `Tests.Common`, `KnownArgSetsTests`,
  `ConfigurationReferenceFreshnessTests` pass.
- Defaults: delete a test that only covers legacy parsing. A converted parity case whose golden differs is a
  RESCOPE naming the case and tools.
- Effort: M

### Step 11 - Delete the mode table
- Files: `ToolClassRegistry.cs`, `DeclaredToolCatalog.cs`, `ServerStartupHelpers.cs`; tests
  `DeclaredToolCatalogTests`, `ToolsetSurfaceParityTests`, `ToolSurfaceParityTests`, `ClaudeLeanModeTests`,
  `ExperimentalModeTests`, `ToolClassSelectionTests`, `SubAgentRegistrationTests`, `McpToolsetControlTests`,
  `McpServerStatusWireSizeTests`, `McpToolSearchToolTests`, `ArchitectureDocGenerator`;
  `docs/generated/architecture_tools.md`
- Depends on: 10
- Effect: text-neutral on the wire.
- Change: add `ToolClassRegistry.OptInClasses` (CodeTransformTools, EditSnippetsTools, ToolsetControlTools,
  DeclarationTools, ParameterEditTools); `WildcardClasses` = declared classes minus `OptInClasses` minus
  `AlwaysOnToolClasses` (`ServerStatusTools`, `McpToolSearchTools`). Delete `ModeToToolClasses`,
  `ClaudeLeanToolNames`, `ClaudeLeanMode`, `ClaudeLeanOnDemandToolClasses`, `AllModeClasses`,
  `ExpandAllModes`, `ResolveActiveToolClasses`, `SelectStartupToolTypes`, `ToolsetAliases`,
  `BuildClassToModes`. The architecture doc drops its Modes column.
- Test disposition: tests of the mode table itself and `SelectStartupToolTypes_*` are deleted; tests of
  on-demand-only tools are rewritten against `claude-lean.json`; `ArchitectureDocGenerator` drops
  `FindUnregisteredToolClasses`; `ToolsetSurfaceParityTests.CaseFor` and the per-mode loop in
  `ToolSurfaceParityTests.Cases` use an explicit shipped-name-to-golden-case map;
  `ShippedNames_CountMatchesModesPlusSix` asserts 30 shipped files.
- Done when: `Build` 0 errors; `Tests.Harness`, `Tests.Server` pass with every shipped tool list unchanged.
- Defaults: a class found in `*` today but left out by the new rule (or the reverse) is a RESCOPE naming it.
- Effort: M

### Step 12 - Docs and leftover sweep
- Files: `reference_changing_claude_lean_tools.md`, `reference_roslynsentinel_mcp_launch.md`,
  `reference_live_server_freshness.md`, `reference_model_eval_procedure.md`,
  `reference_architecture_map.md`, `reference_removed_code.md`, comments in
  `scripts/roslynsentinel-mcp-launch*.ps1`, `SentinelHostOptions.cs`, `TestCategoryTaggingTools.cs`, the
  parent proposal's status, `.claude/skills/plan-writer/SKILL.md`, `.claude/skills/dto-conventions/SKILL.md`
- Depends on: 11
- Effect: text-neutral.
- Change: replace legacy flags with toolset flags; log the deleted mode composition in
  `reference_removed_code.md`. Where the two skills tell an agent to use `WriteFile`, name only the allowed
  tools (`CreateFile`, the edit tools).
- Done when: a search for `--modes?\b` (not `--model`), `--include-tools`, `--exclude-tools`, `--hide-tools`,
  `--toolsets` over `scripts/`, `docs/current/references/`, tracked config, production C# and test projects
  finds only `RemovedFlag` lines, tests of removed flags (including asserts that a flag is absent) and the
  removed-code entry; `Build` 0 errors.
- Defaults: closed docs, findings and other plans are left as history.
- Effort: S

## Out of scope
- Per-session tool surfaces on a shared server.
- Whether the shipped `claude-lean` itself should stop serving `WriteFile` (a shipped toolset change).

## Risks and open decisions
No open questions.

Low-likelihood edges (each has its `// TODO:` in a step): a test instance built from a commit older than the
toolset flags does not start (Step 8); PlanStepRunner ignores a removed flag (Step 10).

## Review log
- Round 1 (2026-12-23): reviewers `review-batch-a` (steps 1-6), `review-batch-b` (steps 7-12),
  `review-seams`; all three: not ready. Findings A1-A15, S1-S12, B1-B15 applied in this text.
- Round 2 (2026-12-23): round 1 findings fixed; 11 new mechanical findings (test files and Done-when lists,
  the Step 6 check, the Step 12 search, `AllModes`), applied.
