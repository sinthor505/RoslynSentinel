# Plan: Tool boundary: tools return plain results, one server route builds every response

**Status:** APPROVED 2026-12-17. Phase 5.4 design record (no code of its own): tools return the plain result, one server route builds every response; child plans: [plan_tool_response_route](closed/plan_tool_response_route.md) and [plan_tool_migration](closed/plan_tool_migration.md); plans 3-5 are outlines below.

**Part of:** [plan_roadmap_layering_and_project_splits.md](plan_roadmap_layering_and_project_splits.md), Phase 5.4 (tool boundary design).

## Progress

| Item | State | Effort |
| --- | --- | --- |
| Phase 5.4 design (this plan) | done 2026-12-17 | DS |
| Plan 1: [response route](closed/plan_tool_response_route.md) | done 2026-12-17 (a12831608..be20ff99e) | M |
| Plan 2: [tool migration](closed/plan_tool_migration.md) | done 2026-12-18 (edb13daf3..a2153f5cd) | L |
| Plan 3: [server-control tools](closed/plan_server_control_tools_move.md) into `Server.Advanced` | done 2026-12-19 (124b363e3..023a6ffe5) | L |
| Plan 4: tests to services (merges Phase 5.2b) | DONE 2026-12-24; [Steps 1-6](closed/plan_tool_tests_to_services.md) done 2026-12-21 (c11c5c2d1..9a3739cd1) and plan 4b done; the assertion rewrite is done 2026-12-24 ([plan](closed/plan_tests_assert_dtos_testcall_retires.md)); the remaining service tests moved 2026-12-24 ([plan](closed/plan_service_tests_into_service_projects.md)) | L |
| Plan 4b: [codemod retarget](closed/plan_tool_tests_codemod_retarget.md) of the 25 tool-test classes onto services (rest of plan 4) | done 2026-12-21 (0c3fc030b..b60d267b2 plus close-out); 152 files moved to `Tests.Services.*`, tool-surface tests and `AsyncifyTools` tests stay on the tools | L |
| Plan 5: layout flip and deletion of `default` | open, after plan 2: tool migration | L |

## Problem

Phase 5.4 of the roadmap: now that a tool body is one service call, settle what a tool is, where the response is built, how
thrown errors and results share one route, the default JSON layout and the test split. Source: roadmap Phase 5.4, "Target state"
(How a result travels) and open point 1.

Grounding (2026-12-16, `explore-tier2` report; anchors are current source):
- 128 `[McpServerTool]` methods, all returning `SentinelCallToolResult<T>`; 129 production `ToolCall.RunAsync` sites. Most are pure
  forwarders. Not thin: `Search` (Basic, 4 services, post-edits the envelope), `GetLargeResult` (Basic, builds its own envelope and paging
  flags), `McpServerStatus`, `ExternalFileDrift` and `McpServerControl` (Basic, logic in the tool), plus Advanced and Experimental
  tools (`CodeTransformTools` about 1,518 lines, own boundary).
- Thrown errors today: `ToolCall.RunAsync` catches nearly everything and returns a failure, so a service error already reaches the
  marshaller and the filters. Only an exception that escapes the tool method (SDK argument binding, unknown tool, unwrapped bodies)
  goes to `CallToolFailureHandler` and skips `LargeResultOffload` and `WirePathRelativize` (stages run after `next`; the handler is
  outermost). If tools stop catching, every service failure joins that set. Owner decision D57 (2026-12-06, envelope proposal) already
  asks for one path for every body; it was never built.
- MCP SDK (pinned `ModelContextProtocol` 2.4.1): a tool may return any object (JSON-serialized) and the SDK catches exceptions
  outermost; call filters see only serialized text for a returned object. The only typed interception point is the `MarshalResult`
  hook in `SentinelToolFactory` (in `Common`). No output schema is used, so the return type does not enter the schema budget.
- The `single-data` layout already exists as the opt-in `--wire-shape single-data`; its error layout matches the Target state. The
  sub-agent child server is pinned to `default`; client readers go through `WireShapeConverter.ToDefaultShape`.
- Test size: 3,992 `.SuccessData`/`.ErrorData` hits (3,937 in tests; the roadmap's 3,800 has grown 4%). 826 lines construct or call
  tool classes (116 files); `TestCall` (bridge from service call to envelope, deleted 2026-12-24) is used 246 times in 48 files.
- Tool census (2026-12-16, 129 tool methods): 105 (81%) call exactly one service (A). 12 do a service plus logic (B: `Search`
  mode dispatch over 3 services, `DeclarationTools`/`ParameterEdit` operation switches over 2 services, 8 `AsyncifyTools` that call
  `IWorkspaceManager.ThrowIfOpen()` first, `EditSnippets`). 7 call engines or the workspace manager directly (C: `ExternalFileDrift`,
  `McpServerControl` test-instance branch, `GenerateMapping` where `GenerationService` already wraps the engine, 5
  `CodeTransformTools`, about 76 engine methods, no covering service). 5 touch no service (D): `McpServerStatus`,
  `McpToolsetControl`, `McpServerControl`, `GetLargeResult` read or change server state; `DescribeAdvancedToolOptions` is a static
  table. Tool projects reference `Engines.*`, `Git` and `AgentLoop` directly (csproj), so "tools call only services" is not yet
  enforced. Unverified: several injected engine fields in `WorkspaceTools`, `WholeFileWriteTools`, `IntelligenceTools`,
  `QualityTools` look unused.
- Roadmap text corrected by grounding: "thrown errors skip path shortening and the size limit" is true only for escaped exceptions today.

## Original intent

Proposed from the roadmap at intake; the owner's answers of 2026-12-16/17 (Q1 to Q13, below) were checked against it in the final direction
check and add the Server-owned server-control tools (Q3, Q10) and the four-then-five plan split. Only the owner changes this section.
- **Goal:** a tool is a thin MCP wrapper (parameters, descriptions, one service call). The server builds every response, results and
  thrown errors through one route (path shortening, size limit, stamps, hints). Phase 6 can name a project for each envelope and
  delivery type.
- **Non-goals:** moving `Common` types (Phase 6); changing the exception taxonomy (Phase 5.3); changing tool schemas or descriptions
  except where the layout flip forces it; new or removed tools.
- **Hard requirements:** nothing at or below `Services.*` knows MCP; a response never holds both a result and an error; strong callers
  get no extra round trips and no slower calls.
- **Aims:** one `data` layout as the only layout; tests at the layer that owns the behaviour.
- **Parent target state:** [roadmap "Target state"](plan_roadmap_layering_and_project_splits.md), "How a result travels".

## Decision

- 2026-12-16, Q3 (part, owner): non-thin tools are of three kinds. Stragglers (logic that belongs in a service: `Search` mode
  dispatch, operation switches, `ThrowIfOpen` pre-checks, `ExternalFileDrift`, `GenerateMapping`, `CodeTransformTools`) convert to
  services. Server-state tools (`McpServerStatus`, `McpToolsetControl`, `McpServerControl`) are part of the MCP server itself, and
  `GetLargeResult` is a server/transport handler of output data; it does not act on solutions. Neither group is under "tools call
  services". Still open: which project they live in.
- 2026-12-16, Q3 (rest, owner lean, to confirm with the Target-state change): the server-state tools and `GetLargeResult` move into the
  Server project, because services operate on the C# solution and return typed data, and these tools control the server or handle how
  the server processes returned data. The pager could arguably sit in services for a future non-MCP caller (see the write-up; open as
  Q9, owner-decision, placement of the typed pager). Only the owner changes the Target state, so the Server row's "Never does: hold tool
  logic" needs an amendment (Q10).
- 2026-12-17, Q1 (owner): option B. Tools return the plain result or throw; a wrapper in the server's tool factory builds every
  response through one route. Status quo with an error-route fix (A) rejected because tools keep knowing the envelope.
- 2026-12-17, Q5 (owner): option A. The envelope, marshaller, factory and error mapping live on the Server side; one error mapper
  (the `Services.Core` `ToolErrorMapper` goes; no `IToolFailureMapper` interface in `Common`). Exact projects for types that
  `Rendering` also uses: open as Q12 (Rendering sits below Server, so types it needs cannot move above it).
- 2026-12-17, Q6 (owner): option B. Three plans in order: response route, tool migration (wire-neutral), then layout flip + C# rename +
  deletion of `default`.
- 2026-12-17, Q10 (owner): yes. Target state, Server row, amended (done in the roadmap, same date). Owner note: tool logic of the server-control
  tools may be extracted into services inside the Server project where that gains clarity; the server stays self-contained.
- 2026-12-17, Q11 (owner): no marker; plain-return detection by declared return type.
- 2026-12-17, Q13 (owner, as recommended): option A. Plan 1 adds a small `IToolFailureMapper` in `Common`, implemented in `Server.Advanced`;
  it is interim and is deleted when Phase 6 moves `SentinelToolFactory` with `McpToolSchemaPatcher` and the tool surface (add it to the
  roadmap's interim table).
- 2026-12-17, Q7 (owner, as recommended): option A. Plan 2 wraps the 826 tool call-site lines in `TestCall` and leaves assertions alone;
  plan 3 (tests to services, merges Phase 5.2b) rewrites assertions to DTOs and `Assert.ThrowsAsync`, retires `TestCall` and shrinks tool
  tests to MCP correctness in `Tests.Server`. (2026-12-24: `ServiceError.ExpectAsync` is used instead of `Assert.ThrowsAsync`.) Four plans in total: response route, tool migration, tests to services, layout flip.
- 2026-12-17, Q11 refinement (designer, listed): detection is by run-time value, not declared type (83 tools declare `object` or `string`
  payloads, so the spike's exclusion of declared `object`/`string` is dropped); `TestCall` wraps tool call sites; the 8 `AsyncifyTools`
  `ThrowIfOpen` pre-checks are duplicates of the service's and are deleted; `GenerateMapping` is not a tool; `ToolCall` stays for
  `CodeTransformTools` and `EditSnippets`.
- 2026-12-20, tests to services (owner; changes Q7): retarget the calls and move the files, keeping `TestCall` and the
  assertions. The assertion rewrite to DTO reads and `Assert.ThrowsAsync` stays a possible follow-up
  (done 2026-12-24 with the `ServiceError` helper: [plan](closed/plan_tests_assert_dtos_testcall_retires.md)), because it needs
  a complex one-off tool and risks weaker assertions. Amended 2026-12-20: retargeting the calls is parked in
  [proposal_retarget_forwarder_callers_extension](../proposals/closed/proposal_retarget_forwarder_callers_extension.md)
  ([plan 4](closed/plan_tool_tests_to_services.md) is cut to Slices 0 and 1).
- 2026-12-20, layout flip (owner): plan 5 runs at the end of the roadmap, not before the remaining phases.
- 2026-12-17, meta-tools (owner suggestion, adopted by the designer as an enabling step of plan 2): tools that rewrite this repository's own
  conventions (`UnwrapResultEnvelope` and its new forwarder mode) are meta-tools: commented as such, in `*.Meta` namespaces
  (`RoslynSentinel.Tools.Experimental.Meta`, `RoslynSentinel.Engines.Advanced.Meta`), one convention line in `reference_architecture_map.md`.
  Moving the tool out of the 1,539-line `CodeTransformTools` also removes the over-1,500 exception. Only `UnwrapResultEnvelope` qualifies today
  (Step 2 of plan 2 searches for others and lists them).
- 2026-12-17, readiness round 1 (designer): plan 3 (server-control move) carved out of plan 2 (review found its scope under-specified; inputs
  recorded in this plan's Steps); plan numbering is now response route, tool migration, server-control move, tests to services, layout flip.
  The review's other findings were fixed in the plans: string payloads are wrapped (passthrough test changes), one mapping definition
  (`ToolFailureMapping`), Asyncify pre-check deletion moved into the sweep that converts it, Step 2 premise corrected (new engine, not a flag),
  sizing and anchors.
- 2026-12-17, Readiness (plan-design): independent review clean at c327e36d3 for plans 1 and 2 (three rounds).
- 2026-12-17, Q4 probe result (spike worktree `<scratch>\plan_design_tool_boundary_design\wt`, branch `spike/tool-boundary`, evidence
  files `p1p2-evidence.txt`, `bench.txt` there): works. A `DelegatingAIFunction` in `SentinelToolFactory.Create` catches the exception,
  maps it and sends it through the same `IToolResultMarshaller` as a result: a thrown error with an absolute path is relativized
  (old route: absolute), a 108,981-char error becomes a 15,949-char offload pointer (old: whole body), hints render byte-identically,
  live-token cancellation and `JsonException` results are identical. Two converted Basic tools (`GetMethodSource`, `GetFileOutline`)
  returning the plain DTO give byte-identical wire goldens, identical `tools/list` (no `outputSchema`) and a passing schema-budget test.
  The marshaller needs no change (about 20 lines in the factory closure wrap the DTO). 1,000-call timing: hit path within noise
  (2.13 vs 2.25 ms median), miss path +26 KB allocated per call. Task-enabled tools unaffected (10 of 10 task tests pass). Surprise:
  declared-type detection broke `SentinelToolFactoryParityTests` (its probe tools return plain DTOs). Wire differences of the new
  route: thrown errors now get path shortening and offload; a thrown `NotFound` gains top-level `solutionRoot`; the `Search` label
  prefix is gone. Spike size: 5 tracked files +24 -9, 3 new production files (about 160 lines), 2 new test files (about 330 lines);
  147 compile errors in `Tests.Tools.Basic` and `Tests.Tools.Advanced` from converting just those two tools. Production estimate:
  about 6 files and 250 lines.
- 2026-12-16, Q9 (owner): the pager stays in the server for now; extract a typed slicing helper only when a second caller exists. The
  design notes which pager pieces are wire-bound (`successData.` paths in `ResultPager`, `SequencePager`) so a later split stays easy.
- 2026-12-16, Q1 (owner): firm in direction, pending the effort, blast radius and architecture table (option A status quo with an error-route
  fix, B plain return with the factory wrapper, C B plus layout flip).
- 2026-12-16, Q2 (owner): explore and settle the design before writing any implementation plan; this session produces the design first.
- 2026-12-16, Q4 (owner): the throwaway-worktree probe is approved (dispatched; evidence goes into this log).
- 2026-12-16, owner premise (verified by grounding, with exceptions): budget, paging and error stamping happen in the marshaller and the
  filters. What still sits in the tool layer: the catch and error mapping (`ToolCall.RunAsync`, `ToolErrorMapper`), the hint lift
  (`Succeed`), and disk-reading tools that page their own content through `ContentBudget`.

## Current design

Updated 2026-12-17 (after Q1, Q3, Q4, Q5, Q6, Q9, Q10, Q11 and the type-home inventory).

**Built (as four plans, in order):**
1. Response route (wire: thrown errors gain path shortening and offload, a thrown `NotFound` gains `solutionRoot`, the `Search`
   label prefix goes). A `DelegatingAIFunction` in `SentinelToolFactory.Create` catches, maps (one Server-side mapper shared with
   `CallToolFailureHandler`) and sends errors through the same marshaller as results; plain DTO returns are wrapped as success and
   their hints lifted there. Interim `IToolFailureMapper` until Phase 6 moves the factory (Q13); the factory has moved to
   `Server.Advanced/ToolSurface/` with the interface, so the interface can now be deleted (TODO in the code). Pilot: `GetMethodSource`,
   `GetFileOutline`. Detection by declared return type, no marker.
2. Tool migration (wire-neutral, proved by the 72 wire goldens): stragglers into services (the 12 B tools, `GenerateMapping`,
   `ExternalFileDrift`); the server-control tools and `GetLargeResult` into `Server.Advanced` with their tests into `Tests.Server`;
   the ~105 thin tools converted per class (`Task<SentinelCallToolResult<T>> X(...) => ToolCall.RunAsync("X", _logger, () => svc.X(...))`
   becomes `Task<T> X(...) => svc.X(...)`); `ToolCall` deleted except for `CodeTransformTools` and any tool that fails under the wrapper
   (coexist, `// TODO:`); generated ratchets (tool return types, tool-project references).
3. Tests to services (5.2b): retire `TestCall`, assert on DTOs and exceptions (done 2026-12-24 with the `ServiceError` helper: [plan](closed/plan_tests_assert_dtos_testcall_retires.md)), tool tests shrink to MCP correctness in `Tests.Server`.
   Gate for moving the envelope above `Rendering`.
4. Layout flip: `single-data` default, `default` shape and `--wire-shape` flag deleted, `SuccessData` renamed `Data`.

**Left out:** pager extraction (Q9), `CodeTransformTools` conversion, constructor-injection cleanup in tool classes (several build
services from engines in their constructors; a later guard), the other Phase 6 moves.

**Type homes after the migration (inventory 2026-12-17, 7 firm projects; counts are production references):**

| Home | Types |
| --- | --- |
| `Server.Advanced` (moved by 6d, 2026-12-23) | `ToolCallContext`, `ToolResultMarshaller`, `IToolResultMarshaller`, `RenderingResultMarshaller`, `ResultMarshallerOptions`, `SentinelToolFactory` (with `McpToolSchemaPatcher` and the tool surface), `ResultPager`, `SequencePager`, `SequenceMessages`, `EnvelopeWire`, `InlineBudgetSignal`, `OffloadPointerResult`, `ToolCallTranscript`, `ToolCallEchoOptions`, `LargeResultReader` and the server-control tools |
| `Tools.Core` (moved by 6d) | `SentinelCallToolResult<T>`, `LargeResultInfo`, `IErrorItemsEnvelope`, `PagingHints`, `OversizeUnitSignal`, `DetachedPayloads`, `IToolCallArgs`, `CallArg` |
| `Tools.Core/Hints` (moved by 6e) | `ToolGuidanceCollector`, `LargeResultHints` |
| `Common`, interim (moved by 6e to sub-namespaces where noted) | `OmittedPart`, `LargeResultHelper` (`Paging/`); `WireKeys`, `WirePaths`, `WireShapeOptions`, `WireShapeKeys`, `WireShapeConverter` (`Envelope/`); `ToolErrorDetail` (`ResultContract/`) |
| `Common`, stays | `ServerBuildInfo` (`Envelope/`); `InlineBudgetOptions`, `InlineBudgetAttribute`, `ContentBudget`, `ReadNotice` (`Paging/`); `ResultError`, `FailureCode` (`ResultContract/`); `ResultErrorException`, the exception family (`ErrorVocabulary/`); `ToolCallReason`, the neutral part of `ToolCallContext` as `OperationContext` (`CallContext/`); `IHasFacts`, `IEngineHint`, `IFallbackHint`, `IHasResponseHints`, `ResponseHint` (`EngineHints/`) |
| `Engines.Core/Support` (moved by 6e) | `WirePathRewriter` |
| `Services.Core/Navigation` (moved by 6e) | `ReadEnvelope` |
| `Tools.Core` | `ToolOptionsResult` |
| deleted | `ToolCall`; `Services.Core.ToolErrorMapper` once the 37 passed-on service sites convert (Phase 5; its 11 `Tools.Experimental` uses stay until `CodeTransformTools` converts) |

Not decided here: `ToolCallContext` split (Phase 6, 12 lower-layer files). The type table is Phase 6's input; no new project is needed.

## Question inventory (numbers fixed for the session)

| # | Class | Question | Depends on |
| --- | --- | --- | --- |
| Q1 | owner | Is "tool returns the plain result, server builds the response" firm, or a lean with the current wrapper an equal option? | - |
| Q2 | owner | What does this session deliver: one plan, or a design plus separate plans (response route, plain-return migration, layout flip)? | Q1 |
| Q3 | owner | What a tool is, and where the 4 server-state tools live (`McpServerStatus`, `McpToolsetControl`, `McpServerControl`, `GetLargeResult`); the B and C stragglers are mechanical (move the switch or pre-check into a service) | Q1 |
| Q11 | implementer default (proposed) | Plain-return detection: declared return type is not an envelope, not string/object/SDK content types; no marker; the 3 parity probe tools in `SentinelToolFactoryParityTests` change to the envelope type or the test opts out | Q4 |
| Q4 | settled 2026-12-17 (probe, see Decision) | Can the factory wrapper catch an exception and marshal the error through the same `MarshalResult` hook, so results and errors share one route? Can a plain `Task<T>` tool run through `SentinelToolFactory` with budget and paging unchanged? | Q1 |
| Q5 | owner | Project homes for the envelope, marshaller, factory, `ToolErrorMapper` and `CallToolFailureHandler` (Phase 6 input) | Q4 |
| Q6 | owner | Layout flip: when `single-data` becomes the default, when `default` is deleted, and the C# rename `SuccessData` to `Data` | Q1 |
| Q7 | implementer default | Test split: service tests read the DTO and `Assert.ThrowsAsync` (replaced 2026-12-24 by `ServiceError`); `TestCall` retires; tool tests shrink to MCP correctness in `Tests.Server`; migrated per tool group | Q2 |
| Q8 | low-likelihood edge | Tools that stay on the envelope for now (task-enabled tools, `CodeTransformTools`, `EditSnippets`, `GenerationTools:100`): refuse with a fact or coexist, `// TODO:` | Q4 |

| Q9 | settled 2026-12-16 | Pager stays in the server for now (owner) | - |
| Q10 | owner | Amend the Target state: Server owns the server-control tools (the "never holds tool logic" line applies to library operations) | Q3 |

| Q13 | owner | Reopens Q5 in part: the factory cannot move to the Server project in plan 1 without `McpToolSchemaPatcher` and the tool surface (Phase 6), so plan 1 needs an interim `IToolFailureMapper` in `Common`; or pull that move forward | Q5 |
| Q7 | owner (changed) | Test route: keep `TestCall` wrapping at the 826 tool call-site lines (assertions untouched) in plan 2 and retire it in plan 3 (retired 2026-12-24, replaced by `ServiceError`); or rewrite all ~3,937 assertion lines now | Q6 |
| Q12 | investigation done 2026-12-17 (see Current design, type homes) | Home per envelope and delivery type (the 5.4 done-when), given `Rendering` sits below `Server` and so types it uses cannot move above it; which of them `Engines.*`, `Git` and `Services.*` still reference | Q5 |

Q1, Q3, Q5, Q6, Q10 and Q11 are settled; see the Decision log (2026-12-16 and 2026-12-17 entries).

Implementer defaults (no question): cancellation unified on the `CallToolFailureHandler` mapping; `ErrorLabel` dropped; hint lift
(`IHasResponseHints`) and `Detach` move into the server route; architecture map and pipeline reference corrected in the same slice;
D57 built as the one-route decision record.

## Steps

This plan is the Phase 5.4 design record and runs no code. Its steps are the child plans (roadmap rule: only the next items carry
detailed plans).

### Step 1 - Run [plan_tool_response_route.md](closed/plan_tool_response_route.md) (plan 1 of 4)
- Files: see the plan. Depends on: none. Effect: thrown errors take the response route; tools may return the plain result. Effort: M.

### Step 2 - Run [plan_tool_migration.md](closed/plan_tool_migration.md) (plan 2 of 4)
- Depends on: Step 1. Effect: wire-neutral; tools become thin wrappers; server-control tools move to `Server.Advanced`. Effort: L.

### Step 3 - Plan 3, server-control tools move into `Server.Advanced` (done 2026-12-19, [plan](closed/plan_server_control_tools_move.md); outline kept below)
- Depends on: Step 1 (independent of Step 2 except shared files). Carved out of plan 2 after the readiness review found its scope under-specified.
  Known inputs from that review (2026-12-17): `GetLargeResultTool` is a method of `WorkspaceReadNavigationTools` (:119-134; `WorkspaceTools.GetLargeResultTool`
  :418-421 is a delegator), so the tool needs its own class in `Server.Advanced`; `WorkspaceTools` constructs `LargeResultReader` (:63, :96-97) and
  `Tools.Basic` cannot reference `Server.Advanced` (cycle); `DeclaredToolCatalog.BasicTypes` (:50) and `AdvancedTypes` (:54) are anchored on
  `typeof(ServerStatusTools).Assembly`, so re-anchor first (`LoadToolAssemblies` :63-69 gains `Server.Advanced`, an explicit Basic list for the moved
  classes); assembly-by-name scanners to update: production `Common/ToolSignatureCatalogReflection.cs:30`; tests `ArchitectureDocGenerator.cs`
  (:125, :184, :249, :276), `CallArgsCatalogTests:15`, `DeclaredToolCatalogTests:59`, `GitToolNameRatchetTests:61`, `OperationResultCodeSweepTests:29`,
  `ToolReturnShapeRatchetTests:20`, `SentinelToolFactoryParityTests:32`, `McpToolsetControlTests:36`, `StartupToolsetRestoreTests:20`,
  `ClaudeLeanModeTests:176`, `ErrorPolicyIntentTableTests:28`, `ToolHintRatchetTests:37,:471`, `UnrecoverableBreakerPolicyTests:16-19`,
  `DependencyInjectionTests:79`, `ToolClassRegistrationTests:51`, `ToolsBasicProjectContentTests:13`, `McpServerStatusToolListingTests:112`; users of
  `ServerStatusTools` in `Tests.Tools.Basic`, `Tests.Git`, `Tests.Server` (`ToolClassSelectionTests` 24 and 7 more files) and `Tests.ModelEval`; about 21
  `GetLargeResultTool` test lines in 8 files; four test csproj files need a `ProjectReference` to `Server.Advanced`, which makes
  `ProjectsArchitectureDocFreshness` need a regenerated `architecture_projects.md`; the ratchet baselines drop the moved tools; `AdminTools`
  constructor dependencies (toolsetService, tabToolsetState, `SentinelHostOptions`, activeToolSurface) and the internal `TestInstanceJson`
  (`InternalsVisibleTo` today only for `Tests.Tools.Basic`, `Tests.Git`, `Tests.Git.ProcessState`). Pilot first: `ToolsetControlTools`. Effort: L.

### Step 4 - Plan 4, tests to services (outline; planned when its gate is met)
- Depends on: Step 2. Gate: plan 2 closed. Scope: rewrite the ~3,937 `.SuccessData`/`.ErrorData` assertion lines to DTO reads and
  `Assert.ThrowsAsync`, retire `TestCall` (done 2026-12-24 with the `ServiceError` helper: [plan](closed/plan_tests_assert_dtos_testcall_retires.md)),
  move tool-class tests that only check a service into `Tests.Services.*` (Phase 5.2b), keep MCP
  correctness in `Tests.Server`. Gate for moving the envelope above `Rendering` (Phase 6). Effort: L (several sessions).

### Step 5 - Plan 5, layout flip (outline)
- Depends on: Step 2 (independent of Step 3). Scope: `single-data` becomes the only layout: flip the default, regenerate the 72 goldens,
  update the 15 `scripts/*.ps1` readers, the sub-agent child pin and RunTest's description (`successData.fullResults`), delete the
  `default` shape and the `--wire-shape` flag, make `WireShapeConverter` an identity or delete it, rename `SuccessData` to `Data`
  (one `RenameSymbol`). The only large wire change; attributable on its own. Effort: L.

### Phase 6 inputs (this plan's done-when)
The type-home table in "Current design" names a project for each envelope and delivery type. Phase 6 plans take it as given.

## Design review (2026-12-17, checklist items 1-7, 14, 15)

| Item | Result |
| --- | --- |
| 1 named types | pass: `IToolFailureMapper`, `ErrorRouteAIFunction`, `PlainReturn` named; no tuples; no new DTO (`SentinelCallToolResult<T>`, `ResultError` reused) |
| 2 one definition | pass: one mapper (`ToolFailureMapper`), `WireKeys`/`WireShapeKeys` untouched; `UnwrapMode` enum one definition |
| 3 reuse | pass: reuses `ToolCall.LogFailure`, `ToolErrorMapper.ToResultError`, `TestCall` (since replaced by `ServiceError`), the `ToolReturnShapeRatchetTests` pattern; rejected: a new marker attribute (no user), a new `Server.Core` project (inventory shows none needed) |
| 4 layering, size | pass with exceptions listed: `CodeTransformTools.cs` is 1,539 lines (one parameter added, Experimental, the tool already lives there); `SentinelToolBoundary.cs` goes in `Common` in sub-namespace `ToolBoundary` (interim, deleted by Phase 6; `Common` addition justified: the factory is in `Common`) |
| 5 blast radius | pass: factory change is 1 caller (`McpToolSchemaPatcher.cs:187`); tool conversion measured per Step 1 inventory; next change to the response route touches `ToolFailureMapper`/marshaller only |
| 6 structured | pass: errors typed (`ResultError`, `FailureCode`); tests assert codes and fields |
| 7 simplicity | simplest version = option A (status quo + stage reorder); rejected because tools keep the envelope; enabling change = the factory wrapper (about 250 lines); the transform tool is the only large new piece and has a named fallback |
| 14 direction | pass: toward Target state; interim items named (`IToolFailureMapper`, `ToolCall` kept for `CodeTransformTools`/`EditSnippets`) with their replacing phase |
| 15 generated | pass: type table is the inventory's output; `known-envelope-returning-tools.txt` generated by the ratchet test; Step 1 inventory is a script |

Wire changes (listed, no decision needed): thrown errors gain path shortening and offload; thrown `NotFound` gains `solutionRoot`;
`ErrorLabel` prefix gone for plain-return tools; 8 `AsyncifyTools` pre-check errors take the route. Exceptions needing an owner answer:
none open.

## Out of scope

- Moving `Common` types (Phase 6), the exception taxonomy (Phase 5.3), changing tool schemas or descriptions.

## Risks and open decisions

None open. Q8 (tools that stay on the envelope) resolved by the designer, listed: `CodeTransformTools` (4 tools), `MigrationMetaTools` (1) and `EditSnippetsTools`
stay on the envelope with `ToolCall` (baseline file, `// TODO:`), the 4 server-control tools stay until plan 3. Q7 resolved per the Decision (Q7, owner).
Not reviewed: the plan 3 to 5 outlines in "Steps" (each is designed when its gate is met).
