# Plan: move the server-control tools into Server.Advanced

**Status:** IN PROGRESS 2026-12-19. Steps 1-5 done (124b363e3, 35679b78a, 38e6499b9, 023a6ffe5, 4769cf554); the step 5 `CLAUDE.md` line is still to apply. Five sequential steps move the four server-control tools into `Server.Advanced`.

**Worktree:** ..\RoslynSentinel-wt-server-control (moves many files; peer sessions share the main tree.
Rules: references/reference_autonomous_run_conventions.md, "Worktree runs"). Commit this plan before creating it.

**Part of:** [plan_tool_boundary_design.md](plan_tool_boundary_design.md), plan 3 (server-control tools into `Server.Advanced`).

**Followed by:** [plan_playbook_runner.md](plan_playbook_runner.md) runs after this plan: its `McpToolSearch` is created in
`Server.Advanced` beside `McpServerStatus` (peer session coordination, 2026-12-19).

## Problem

The server-control tools (`McpServerStatus`, `McpToolsetControl`, `McpServerControl`, `GetLargeResult`) control the MCP server or
how it handles returned data, but live in `Tools.Basic`. Source: the parent plan's Step 3 outline.

## Original intent

Proposed at intake 2026-12-19; the owner answered "continue" without corrections.
- **Goal:** the server-control tools and `GetLargeResult` (with `LargeResultReader`) live in `Server.Advanced`, their tests in
  `Tests.Server`.
- **Non-goals:** tool schema, description or behaviour changes (beyond Visible changes, accepted 2026-12-19); pager extraction; moving `Common` types (Phase 6); the
  tests-to-services rewrite (plan 4) and layout flip (plan 5).
- **Hard requirements:** every shipped mode and toolset serves the same tools with the same names, schemas and responses
  (reworded by the owner 2026-12-19); layering stays one-way; nothing at or below `Services.*` knows MCP.
- **Why:** these tools act on the server, not on a C# solution.
- **Parent target state:** [roadmap "Target state"](plan_roadmap_layering_and_project_splits.md), Server row.

## Decision

- 2026-12-19, Q2 (owner: "keep Q2 as written"): `McpServerControlOperation` (un-nested from `AdminTools`) and
  `McpServerControlCallArgs` go to the `Tools.Core` project, folder `CallArgs` (namespace `RoslynSentinel.Tools.Core.CallArgs`),
  breaking the `Rendering` -> moved-type cycle. An interface was rejected (one implementation, DI into a renderer, hint logic split).
- 2026-12-19, Q3 (implementer default): `AdminTools` keeps `ExternalFileDrift` in `Tools.Basic`; `McpServerControl` is in a new
  `ServerControlTools`; `GetLargeResult` is in a new `LargeResultTools`; the `WorkspaceTools` delegator goes. `ServerStatusTools`
  and `ToolsetControlTools` keep their names.
- 2026-12-19, Q4 (implementer default): moved classes live in namespace `RoslynSentinel.Server.Advanced.ServerControl`
  (one constant, `DeclaredToolCatalog.ServerControlNamespace`), and `DeclaredToolCatalog.BasicTypes` is `Tools.Basic` plus
  that namespace (no hand list).
- 2026-12-19, Q5 (implementer default): fixtures that test the moved tools move to `Tests.Server`; incidental users stay.
- 2026-12-19, Q7 (implementer default): the moved code gets `InternalsVisibleTo` where the build asks for it (`Git`, and
  possibly `Common` and `Services.Basic`, which grant `Tools.Basic` today); `TestInstanceJson` and `LaunchOverride` become public.
- 2026-12-19, Q8 (implementer default, approved with the plan): CLAUDE.md "a new MCP tool needs its class in a `Tools.*`
  project" gains the exception "server-control tools live in `Server.Advanced/ServerControl`".
- 2026-12-19, Q10 (implementer default): the hint catalog needs no production change (the server assembly is loaded);
  tests in projects without the server that look up a moved tool move to `Tests.Server` or use a tool that stays.

- 2026-12-19, Q9 (owner): accept that class-name selection changes (Visible changes); tool list order is not important.
- 2026-12-19, order (owner): still sort by tool name. `ToolRegistry.Discover` orders by `ToolName` only, in Step 1; surface
  goldens are regenerated there once, and Steps 3 and 4 change only class-selection cases.
- 2026-12-19, Readiness (plan-design): independent review clean at 7c6931251 (three rounds and a narrow confirmation).

## Visible changes

- `tools/list` order: sorted by tool name instead of class name then tool name (once, Step 1).
- Selecting by class name: `AdminTools` no longer includes `McpServerControl`, and `WorkspaceReadNavigationTools` no longer
  includes `GetLargeResult`, for `McpToolsetControl`, `--include-tools` and `--exclude-tools`.
- `McpServerStatus(toolListing)` shows the new class names.
- Unchanged: the set of tools in every shipped mode and toolset, and every tool's name, schema and description.

## Execution rules

Run mode: Batched - compile-coupled moves over shared files, run in order, no pairs.

- All steps: lane `implementer-senior` (hand edits plus moves, over the Haiku limits of 3 files and 20 edits). `MoveType` and
  `GitRemote` are on demand in claude-lean. Anchor by member name; line numbers are from `ed6d08dda`.
- Each step ends with `Build` 0 errors and the affected tests green before its commit. A ratchet baseline or generated doc a
  step changes (`docs/known-*.txt`, `docs/generated/architecture_*.md`) is regenerated in that step, including moved file and
  `Class.Method` keys (`known-exception-code-uses`, `known-result-error-exceptions`, `known-long-message-pins`,
  `known-untyped-tool-returns`, `known-envelope-returning-tools`, `known-transport-field-setters`). Moved keys are not growth.
- Affected test projects: `Tests.Server`, `Tests.Tools.Basic`, `Tests.Tools.Basic.BuildRunTest`, `Tests.Git`, `Tests.Harness`,
  `Tests.Ratchets`, `RoslynSentinel.Tests`, `Tests.Services.Basic`, `Tests.ModelEval` (surface parity only).
- Baseline: 0 failures (CLAUDE.md). The nightly at `f48bdb1b` had one red, `Test_Literals_AreDeclared`; check it at run start.
- Overlap: session "Plan-design playbook runner proposal" runs its plan after this one; baseline is the worktree's start commit.
- A `MoveFile` or `MoveType` refusal with no fix inside the step: create the new file with `CreateFile`, delete the old one
  with `DeleteFile`. A project-cycle refusal is a RESCOPE, never a `Common` placement.

| Step | Files (about) | Projects | Edits (about) | Lane |
| --- | --- | --- | --- | --- |
| 1 anchors | 27 | 6 | 40 | implementer-senior |
| 2 shared types | 7 | 5 | 30 | implementer-senior |
| 3 GetLargeResult | 22 | 6 | 50 | implementer-senior |
| 4 server tools | 35 | 8 | 90 | implementer-senior |
| 5 docs | 5 | 0 | 10 | implementer-senior |

## Steps

### Step 1 - Re-anchor the catalog and prepare Server.Advanced
- Files: `Server.Advanced.csproj`, `RoslynSentinel.Git.csproj`, `Server.Advanced/DeclaredToolCatalog.cs`, test scanners below.
- Depends on: none. Effect: `tools/list` order changes; otherwise text-neutral.
- Change:
  - `Common/ToolSurface/ToolRegistry.cs`, `Discover`: order by `ToolName` only (drop the `TypeName` key and the tuple field).
  - `ToolSurfaceStartupPopulationTests`: rewrite `Tools_OrderedByClassThenToolNameOrdinal` and its `ExpectedMethods` mirror as
    `Tools_OrderedByToolNameOrdinal`. Update the comments stating the old order (`ToolRegistry.cs`, `ConsoleMode.cs`,
    `ServiceRegistrationExtensionsBasic.cs`).
  - Regenerate the order-sensitive surface goldens in `Tests.Harness` and `Tests.ModelEval`.
  - `Server.Advanced.csproj`: `<Using Include="ModelContextProtocol.Server" />` and `ModelContextProtocol.Protocol`.
  - `Git.csproj`: `InternalsVisibleTo` `RoslynSentinel.Server.Advanced`.
  - `DeclaredToolCatalog`: add `ServerControlNamespace`; `LoadToolAssemblies` anchors `Tools.Basic` on
    `typeof(WorkspaceReadNavigationTools)` and adds `typeof(DeclaredToolCatalog).Assembly`; `BasicTypes` = `Tools.Basic` types
    plus `Server.Advanced` types in that namespace; `AdvancedTypes` = the rest.
  - Test scanners: every `typeof(ServerStatusTools|ToolsetControlTools|AdminTools).Assembly` anchor moves to a staying type;
    every scanner meaning "all tool classes" also loads `Server.Advanced`. Known: `ArchitectureDocGenerator` (its generated
    doc gains a server section), `CallArgsCatalogTests`, `DeclaredToolCatalogTests`, `GitToolNameRatchetTests`,
    `OperationResultCodeSweepTests`, `ToolReturnShapeRatchetTests`, `ToolEnvelopeReturnRatchetTests`,
    `SentinelToolFactoryParityTests`, `McpToolsetControlTests`, `StartupToolsetRestoreTests`, `ClaudeLeanModeTests`,
    `ErrorPolicyIntentTableTests`, `ToolHintRatchetTests`, `UnrecoverableBreakerPolicyTests`, `DependencyInjectionTests`,
    `FactRendererCoverageTests`, `OperationResultFactsTests`, `ToolSurfaceStartupPopulationTests` (`Tests.Server`);
    `ToolClassRegistrationTests`, `ToolsBasicProjectContentTests`, `McpServerStatusToolListingTests` (`Tests.Tools.Basic`);
    `ChainEvalToolSurfaceLeanTests` (`Tests.ModelEval`). Check `ServiceToolNameRatchetTests` and other folder scanners.
- Done when: `Build` 0 errors; `Tests.Server`, `Tests.Tools.Basic`, `Tests.Ratchets`, `Tests.Harness` and the surface
  parity tests of `Tests.ModelEval` (filtered; no model runs) green; regenerated goldens differ only in order.
- Defaults: an unlisted scanner gets the same treatment; a test project without the server that only needs `Tools.*` keeps
  its anchor on a staying type and gets no new reference.
- Effort: M
- Done: 124b363e3. Also re-anchored beyond the list: the source ratchets `BroadCatchFamilyFilterTests`,
  `TransportFieldSetterRatchetTests`, `WhitespaceRatchetTests`, `ErrorPolicyKindRatchetTests` now scan
  `Server.Advanced/ServerControl`. `McpServerStatusToolListingTests` still scans only `Tools.*` until it moves in Step 4.

### Step 2 - Move the operation enum and call args to Tools.Core
- Files: `AdminTools.cs`, `McpServerControlCallArgs.cs`, `TestInstanceHintRenderer.cs`, `AdminToolsTests.cs`,
  `TestInstanceStopMissTests.cs`, `TestInstanceLauncherTests.cs`; `CallArgsCatalogTests.cs`.
- Depends on: 1. Effect: text-neutral (same enum member names, same schema).
- Change: un-nest `McpServerControlOperation` and update all qualified uses (27) with `ReplaceSnippet` batches,
  `validateOnApply: false`, one `Build` at the end. Then `MoveType(ownFile)` and
  `MoveFile(namespaceHandling: update, addProjectReferences: true)` of the enum file and `McpServerControlCallArgs.cs` into
  `Tools.Core/CallArgs/`. `McpServerStopConfirmation` stays nested until Step 4.
- Done when: `Build` 0 errors; `CallArgsCatalogTests` asserts it finds `McpServerControlCallArgs` and passes.
- Defaults: see Execution rules.
- Effort: S
- Done: 35679b78a

### Step 3 - GetLargeResult and its reader
- Files: `LargeResultTools.cs` (new, `Server.Advanced/ServerControl/`), `LargeResultReader.cs`, `WorkspaceReadNavigationTools.cs`,
  `WorkspaceTools.cs`, `ToolServiceCollectionExtensionsBasic.cs`, `ServiceRegistrationExtensionsBasic.cs`,
  `ToolClassRegistry.cs`, shipped `claude.json`, `eval-full.json`, `workspace.json`, `workspacereadnav.json`,
  `Tests.Server.csproj`, `Tests.Tools.Basic.csproj`, surface goldens, test files below.
- Depends on: 1. Effect: class selection changes (Visible changes).
- Change:
  - `CreateFile` `LargeResultTools` (`[McpServerToolType]`) with `GetLargeResultTool` copied exactly, attributes included;
    delete it from the navigation class and drop `largeResultReader` there and in `WorkspaceTools` (ctor, pass-through,
    delegator).
  - Then, in this order (a `MoveFile` while `Tools.Basic` still registers the reader is refused as a cycle): (1) the
    removals above, so no `largeResultReader` use (nor the class doc's `LargeResultReader` cref) remains in the two workspace classes; (2) delete the reader's DI line in
    `ToolServiceCollectionExtensionsBasic`; (3) `MoveFile` `LargeResultReader.cs` to `ServerControl/` (`namespaceHandling: update, addProjectReferences: true, addInternalsVisibleTo: true`);
    (4) register it in `ServiceRegistrationExtensionsBasic`.
  - Add `LargeResultTools` wherever `ToolClassRegistry` and the JSON files list `WorkspaceReadNavigationTools`.
  - Move to `Tests.Server`: `LargeResultPagingFixtureBase` and every fixture derived from it (`ReadFilePagingLoopTests`
    included), `GetLargeResultTests`, `LargeResultMissTests`, `EnvelopeLargeResultPagingTests`, `GetLargeResultShapeTests`,
    `SequenceLargeResultPagingTests`, `ResidualMentionDetailPagingTests`, with their golden resources. They build the tool
    through one new `TestLargeResultTools.Create(IWorkspaceManager)`. Give the moved resources in `Tests.Server.csproj` the
    `LogicalName="Golden.*"` form `Tests.Tools.Basic.csproj` uses; add the `Tests.Support.Basic` global using there.
  - Hint tests that expect the `GetLargeResult` call move to `Tests.Server` (projects without the server render a bare
    name): the affected methods of `ToolSignatureCatalogReflectionTests`, `ConvertedToolHintTests`,
    `ResidualMentionSummarizerTests`, `CompactResultDefaultTests`, and `LargeResultHintsTests`. Each moved test touches a
    `Server.Advanced` type before building the hint catalog (the catalog only force-loads `Tools.*`).
  - `McpToolsetControlTests`: `GetLargeResult` is on `LargeResultTools`, and its declared class array gains it.
  - `ToolSurfaceParityTests` include-tools case adds `LargeResultTools`.
- Done when: `Build` 0 errors; affected test projects green; surface goldens unchanged except class-selection cases.
- Defaults: a helper only moved fixtures use moves with them; one that staying tests also use is copied.
- Effort: M
- Done: 38e6499b9
  - Also moved beyond the list: hint tests in `Tests.Common` (`AppliedChangeSummaryTests`) and one more in
    `ResidualMentionSummarizerTests`; `CallableToolHintTests` uses `GetFileOutline`, which stays.
    `ErrorPolicyIntentTableTests` now expects four tool assemblies. So `Tests.Common` and `Tests.Services.Basic` are
    affected test projects too.
  - For Step 4: check the same projects for moved-tool hint asserts. `ToolCallHint` caches its fallback catalog per
    process, so a `Tests.Server` test that builds it before a server type is loaded would break these fixtures by test
    order (not observed); an assembly-level `[SetUpFixture]` that loads the server assembly would close that.

### Step 4 - McpServerControl, McpServerStatus and McpToolsetControl
- Files: `AdminTools.cs`, `ServerControlTools.cs` (new), `ServerStatusTools.cs`, `ToolsetControlTools.cs`,
  `ToolServiceCollectionExtensionsBasic.cs`, `ToolClassRegistry.cs`, `admin.json`, `claude.json`, surface goldens, test
  files below.
- Depends on: 1, 2, 3 (shared registry and JSON files). Effect: class selection changes.
- Change:
  - `ToolsetControlTools` first (probed): remove its DI line, then `MoveFile(namespaceHandling: update,
    addProjectReferences: true, addInternalsVisibleTo: true)`; then `ServerStatusTools.cs` the same way.
  - `ServerControlTools`: `CreateFile` it with every `AdminTools` member except `_externalFileDrift` and
    `ExternalFileDriftTool`, with their attributes; its ctor is today's without `externalFileDrift`. Do not use
    `RenameSymbol`. `AdminTools` keeps only the drift tool with ctor
    `(IWorkspaceManager, ExternalFileDriftService? externalFileDrift = null)` (optional as today; three tests call
    `new AdminTools(manager)`), plus the logger if that method uses it; keep its DI line. `TestInstanceJson` and `LaunchOverride` become public.
  - `ToolClassRegistry` and JSON: add `ServerControlTools` beside every `AdminTools`.
  - Tests to `Tests.Server`: `McpServerStatusToolListingTests`, `McpServerStatusToolsetCountTests`,
    `McpServerStatusHintGapsTests`, `McpServerStatusOperatingModeTests`, `WorkspaceReloadFailureStatusTests`,
    `WorkspaceBrokenProjectReloadTests` (all its tests read status), `TestDeclaredToolCatalog.cs`,
    `Tests.Git/McpServerStatusGitBackendTests`, `TestInstanceStopMissTests`; the server-control half of `AdminToolsTests`
    into `ServerControlToolsTests`; the `AdminTools`-using tests of `TestInstanceLauncherTests` into a new
    `Tests.Server/TestInstanceToolTests` (launcher tests stay; a shared private helper is copied).
  - `Engines.Core.Workspace.csproj`: `InternalsVisibleTo` `RoslynSentinel.Tests.Server` (moved reload tests use
    `OpenSolutionOverride`, `ApplyInMemoryDocumentUpdatesAsync`, `DebounceRetryDelayMs`). Any further CS0122 gets the same
    grant on the owning project.
  - `McpServerStatusGitBackendTests` uses the nested `GitReaderParityTests.ScriptedReader` (stays in `Tests.Git`): copy
    that class into `Tests.Server`.
  - Fix in place: `RoleInjectionTests` (drop its `ServerStatusTools` assertions and add them to a `Tests.Server` test), `ToolClassRegistrationTests`
    (drop `ServerStatusTools` from its filter), `ToolSurfaceParityTests` exclude-`AdminTools` and `NoActiveToolsStartupTests`
    (exclude `ServerControlTools` too), `RealWorkspaceManagerRatchetTests` allowlist paths,
    hint tests that expect a call to a moved tool (handled as in Step 3).
  - Add `DeclaredToolCatalogTests.ServerControlClasses_AreBasicNotAdvanced`.
- Done when: `Build` 0 errors; all affected test projects green; surface goldens unchanged except class-selection cases.
- Defaults: a test covering both tools goes with the server-control half; `ToolsetControlTools` alone may be committed first.
- Effort: L
- Done: 023a6ffe5
  - Also moved beyond the list: two `LaunchBuildMarkerTests` hint tests (`Tests.Server/LaunchBuildMarkerRestartHintTests`);
    `ServerStatusRoleInjectionTests` joins the real-manager allowlist beside `RoleInjectionTests`.
  - Test files moved before the classes (moving `ServerStatusTools` first was refused with CS1705). `ServerControlTools` is
    `AdminTools.cs` renamed and moved, with a new small `AdminTools.cs`.
  - `ToolClassRegistrationTests` and `RoleInjectionTests` no longer construct the moved classes (not in `Tools.Basic`).
  - `scripts/Get-ToolMigrationInventory.ps1` scans only `Tools.*`; its `$serverControlClasses` list is stale.

### Step 5 - Docs
- Files: `CLAUDE.md` (Architecture, Q8 line), `reference_architecture_map.md`, `reference_tool_response_pipeline.md`,
  `plan_tool_boundary_design.md` (Progress row), roadmap if it names the old homes.
- Depends on: 3, 4. Effect: docs only.
- Change: state the new homes; search `docs/current` for the old paths of the moved files.
- Done when: no current reference doc names an old path.
- Defaults: closed docs are not edited.
- Effort: S
- Done: 4769cf554
  - Not applied: the `CLAUDE.md` Architecture line (Q8), left to the main session: after "its `[McpServerToolType]` class
    in a `Tools.*` project**" insert " (server-control tools: `Server.Advanced/ServerControl`)".

### After landing (out of run)
Restart the server and check `McpServerStatus(toolListing: all)` shows the four tools with their new classes and that
`GetLargeResult` pages a stored result.

## Tests

| Test (class.method) | Layer | Behaviour | Asserts | Fixture |
| --- | --- | --- | --- | --- |
| `DeclaredToolCatalogTests.ServerControlClasses_AreBasicNotAdvanced` (new, Step 4) | server | Q4 | four classes in `BasicTypes`, not `AdvancedTypes`; four tool names map to them | reflection |
| `CallArgsCatalogTests.EveryCallArgsType_MatchesCatalog` (extended) | server | Q2 | scan contains `McpServerControlCallArgs` | reflection |
| `ToolSurfaceParityTests` (goldens regenerated) | server | same tools per mode; class selection | same names; include and exclude cases name the new classes | existing |
| `NoActiveToolsStartupTests` (updated) | server | exclude by class | excluding both admin classes leaves no tool | existing |
| `McpToolsetControlTests` (updated) | server | class names | `GetLargeResult` is on `LargeResultTools` | existing |
| Wire goldens, schema budget (existing) | server | responses and schemas unchanged | unchanged files | existing |
| Moved fixtures (Steps 3, 4) | tool | behaviour unchanged | existing asserts | existing; `TestLargeResultTools` |

## Design review (checklist items 1-15)

| Item | Result |
| --- | --- |
| 1-3 types, one definition, reuse | pass: no new DTO; one namespace constant; rejected a new `Server.Core` project |
| 4 layering, size | pass: nothing added to `Common`; no touched class over 1500 lines |
| 5 blast radius | tests, registry, JSON, DI, tool order; a later server tool goes in one folder |
| 6, 11 structured, no text asserts | pass: no output change |
| 7 simplicity | simplest is leaving the tools in `Tools.Basic`; rejected by the parent's Q3 and Q10 |
| 8-10 tests, fixtures, processes | pass: table above; moved fixtures keep their current weight |
| 12 slices | sequential: shared registry and JSON |
| 13 envelope keys | pass: none |
| 14 direction | pass: toward the Server row of the target state |
| 15 generated | pass: `BasicTypes` comes from the namespace; baselines regenerated by their tests |

## Out of scope

- `McpToolSearch` (`plan_playbook_runner.md`), pager extraction, `LargeResultOffload`, plans 4 and 5.

## Risks and open decisions

- Not proven: the `MoveType(ownFile)`, `Tools.Core`, `LargeResultReader` and test-file moves; fallback in Execution rules.
- Internal-member use in moved files was found by search only; the build is the definitive check.

## Probe record (2026-12-19, throwaway worktree at `ed6d08dda`, removed afterwards)

- `MoveFile(namespaceHandling: update, addProjectReferences: true)` of `ToolsetControlTools.cs` into
  `Server.Advanced/ServerControl/`: validated, namespace rewritten, 1 outside user updated. Needed first: its DI line removed
  (else refused as a cycle) and the `<Using>` lines (else CS0246 x4). `MoveType` does not move files.
- `MoveType(destination: outerScope)` on `McpServerControlOperation`: refused, qualified uses are not rewritten.
- `MoveMember` of `GetLargeResultTool` to a new class: refused (private `_largeResultReader`).
- No in-progress navigation or Engines.Basic plan names the moved classes.
