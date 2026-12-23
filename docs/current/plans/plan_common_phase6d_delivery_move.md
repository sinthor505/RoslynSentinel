# Plan: Phase 6d - move result delivery and tool-surface types out of Common

**Status:** DRAFT 2026-12-22, ON HOLD (owner 2026-12-22): re-planned after plan_movefile_set_moves lands, from its Step 5 live dry runs (probe records appended at the end); readiness round 1 findings at the end. 2026-12-23: plan_movefile_set_moves landed (a5395bb4a), so the hold condition is met; the re-plan has not started, and the probe records predate the SDK-free plan's moves (e0b7bc9f3), so a fresh dry run is needed first.

**Part of:** [plan_roadmap_layering_and_project_splits.md](plan_roadmap_layering_and_project_splits.md), Phase 6, slice 6d.

## Problem

`Common` still holds the tool layer's result delivery (envelope family, `WireKeys`, `ToolResultMarshaller`, `WirePaths`, `EnvelopeWire`), the
tool-surface types (17 files under `Common/ToolSurface`) and `Common/CallContext/ToolCallContext.cs`, so `Common` references the MCP SDK and
holds tool concepts. The `ToolCallContext` ratchet baseline `docs/known-tool-call-context-references.txt` lists the four files that remain.
Prerequisites done: Phase 6b ([plan](closed/plan_common_phase6b_operation_context_split.md)) and tool boundary plan 4 Steps 1-6
([plan](closed/plan_tool_tests_to_services.md)).

## Original intent

(Drafted 2026-12-22 from the roadmap's Phase 6 slice table and TODO.md; owner-confirmed 2026-12-22.)

- **Goal:** move result delivery and the tool-surface types out of `Common` to `Server.Advanced`, `Rendering` or `Tools.Core`, including one
  `MoveFile` of `ToolCallContext.cs` to `Server.Advanced` together with `WirePaths`, `EnvelopeWire` and `ToolResultMarshaller`, so the
  `ToolCallContext` ratchet baseline becomes empty. Includes the namespace sweep of `FailureCode`/`ResultError` and moving the delivery types
  out of `Common/Envelope`.
- **Hard requirements (must hold):** same information on the wire (roadmap Decision 2026-12-14); every slice compiles and its tests stay green;
  moves go through the tools.
- **Aims:** fewer MCP SDK references in `Common` (the last ones leave in 6e); `Rendering` reads no server-owned context.
- **Non-goals:** hint rendering and tool metadata (6e), the JSON layout flip (tool boundary plan 5), the hub families (6c), SubAgent (6f).
- **Parent target state:** roadmap "Target state": envelope, marshaller, tool surface and the MCP SDK reference leave `Common` for `Server`,
  `Rendering` or `Tools.Core`; only `Rendering` and `Server` see tool-call data.

## Decision

- **2026-12-22, 6d.2 (grounding):** the Lifecycle/Telemetry leftovers stay out of 6d: none is unblocked by it.
- **2026-12-22, 6d.1 (owner, Option G):** `Rendering` stays its own project as the tool layer's advice (it names the tools of both flavours;
  another MCP host running our tools would ship it with them; a plain library user of `Services.*` needs no rendering). The host glue
  leaves it: `RenderingResultMarshaller` (wraps the server's `IToolResultMarshaller`, builds `RenderContext` from the active surface and the
  call context, writes hints) moves to `Server.Advanced`; `CandidateRowRendering.Fill` takes the tool name and arguments as parameters (its
  callers, the marshaller and `CallToolFailureHandler`, already hold a `RenderContext`); `ToolCallContext` moves to `Server.Advanced` with all
  its delivery members, no seam. `Rendering` then reads no ambient call context: facts plus `RenderContext` in, hints out.
- **2026-12-22, 6d.3 (owner):** `SentinelCallToolResult`, `IErrorItemsEnvelope`, `LargeResultInfo` and the CallArgs types go to `Tools.Core`
  (`IErrorItemsEnvelope` may go to `Rendering` if only `Rendering` and above use it), not `Server.Advanced`: the tool projects use them and
  cannot see `Server.Advanced`. The type-home table in plan_tool_boundary_design and the 6a INBOX lines are updated to match.
- **2026-12-22, 6d.4 (earlier decision, 6a D1):** the `FailureCode`/`ResultError` namespace sweep (`ResultContract.cs` from the root namespace to
  a `Common` sub-namespace) is in this plan, one `MoveFile` with `namespaceHandling: update`.
- **2026-12-22, 6d.5 (decided):** the stay-in-Common list (Grounding) stays as interim, each file with a `// TODO:` naming its blocker,
  re-checked in 6e.
- **2026-12-22, 6d.6 (probe, server at HEAD b25973b49, `dryRun: true`, nothing written):** `MoveFile` of `ToolCallContext.cs`,
  `EnvelopeWire.cs`, `WirePaths.cs`, `ToolResultMarshaller.cs` to `RoslynSentinel.Server.Advanced/Delivery/`, `update`, both add flags true:
  refused, two project cycles: `RoslynSentinel.Common` references `ToolCallContext` (the remaining pin is the cref in
  `Common/DetachedPayloads.cs`; the other Common mentions are comments) and `RoslynSentinel.Rendering` references it (the `Arguments` reads).
  So the set moves after (1) the cref becomes plain text and (2) the `Arguments` seam lands (6d.1).

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Common/CallContext/ToolCallContext.cs` | exists |
| path | `RoslynSentinel.Common/Envelope/EnvelopeWire.cs` | exists |
| path | `RoslynSentinel.Common/Envelope/WirePaths.cs` | exists |
| path | `RoslynSentinel.Common/ToolResultMarshaller.cs` | exists |
| path | `RoslynSentinel.Common/IToolResultMarshaller.cs` | exists |
| path | `RoslynSentinel.Common/CallContext/ToolCallEchoOptions.cs` | exists |
| path | `RoslynSentinel.Common/CallContext/ToolCallTranscript.cs` | exists |
| path | `RoslynSentinel.Common/SentinelToolFactory.cs` | exists |
| path | `RoslynSentinel.Common/SentinelToolBoundary.cs` | exists |
| path | `RoslynSentinel.Common/IToolFailureMapper.cs` | exists |
| path | `RoslynSentinel.Common/ResultPager.cs` | exists |
| path | `RoslynSentinel.Common/SequencePager.cs` | exists |
| path | `RoslynSentinel.Common/PagingHints.cs` | exists |
| path | `RoslynSentinel.Common/Envelope/WireShapeKeys.cs` | exists |
| path | `RoslynSentinel.Common/Envelope/WireShapeOptions.cs` | exists |
| path | `RoslynSentinel.Common/Envelope/LargeResultInfo.cs` | exists |
| path | `RoslynSentinel.Common/Envelope/IErrorItemsEnvelope.cs` | exists |
| path | `RoslynSentinel.Common/Envelope/SentinelCallToolResult.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/CallArgs/IToolCallArgs.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/CallArgs/CallArg.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/ToolsetModels.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/HintGaps.cs` | exists |
| path | `RoslynSentinel.Common/McpToolSchemaPatcher.cs` | exists |
| path | `RoslynSentinel.Common/ResultContract.cs` | exists |
| path | `RoslynSentinel.Common/Paging/ContentBudget.cs` | exists |
| path | `RoslynSentinel.Server.Advanced/Delivery/ToolCallContext.cs` | absent (new home) |
| path | `RoslynSentinel.Common/ResultContract/ResultContract.cs` | absent (new home) |
| path | `docs/known-tool-call-context-references.txt` | exists |
| path | `RoslynSentinel.Rendering/RenderingResultMarshaller.cs` | exists |
| path | `RoslynSentinel.Rendering/CandidateRowRendering.cs` | exists |
| path | `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs` | exists |
| path | `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/ToolCallContextReferenceRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/CandidateRowRenderingTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/WireGoldens/WireGoldenTests.cs` | exists |
| type | `RoslynSentinel.Common.CallContext.ToolCallContext` | exists; public |
| type | `RoslynSentinel.Rendering.RenderContext` | exists; public |
| type | `RoslynSentinel.Common.Server.ErrorRouteAIFunction` | exists; internal |
| type | `RoslynSentinel.Common.Server.PlainReturn` | exists; internal |
| type | `RoslynSentinel.Common.ToolSurface.ToolSurfaceNames` | exists; public |
| type | `RoslynSentinel.Common.ToolSurface.ToolSurfaceSource` | exists; public |
| snippet | `RoslynSentinel.Common/DetachedPayloads.cs`: `<see cref="ToolCallContext.Detach"/>` | 1 match |
| snippet | `RoslynSentinel.Common/Paging/ContentBudget.cs`: `SentinelToolFactory.WireSerializerOptions` | 2 matches |
| snippet | `RoslynSentinel.Common/ToolSurface/ToolsetFileLoader.cs`: `public const string ResourcePrefix = "RoslynSentinel.Common.ToolSurface.Shipped.";` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs`: `services.AddSingleton<IToolResultMarshaller>(sp => new RenderingResultMarshaller(` | 1 match |
| snippet | `RoslynSentinel.Rendering/CandidateRowRendering.cs`: `public static IReadOnlyList<object>? Fill(IReadOnlyList<object>? detail, string? toolName)` | 1 match |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| tool | `MoveFile.dryRun` | parameter exists |
| tool | `ChangeSignature.reason` | parameter exists |
| probe | `MoveFile` of the four baseline files to `Server.Advanced/Delivery` | probe record: Decision 2026-12-22, 6d.6 |

## Execution rules

Run mode: Batched (default; nine steps across `Common`, `Rendering`, `Server.Advanced`, `Tools.Core` and test projects).

- **Run order:** this plan runs first of three (6d, then [6c](plan_common_phase6c_hub_families_move.md), then
  [5.5 workspace](closed/plan_services_core_tools_core_workspace.md)); 6c re-measures after it (6c Decision 6c.6).
- **Compile gate:** every `MoveFile` runs `dryRun: true` first, then the real call with `namespaceHandling: "update"` and
  `addProjectReferences: true`; `addInternalsVisibleTo` stays false and a needed grant is added by `Edit` to the csproj (navigation plan R6:
  the flag did not add the grants). On a project-cycle refusal, `Search(mode: text)` for the named type in the source project finds the pin;
  fix or defer it (a stayer, Step 9), never brute-force.
- **A stayer** is a file a lower layer still uses (Grounding list). It stays in `Common` and gets `// TODO: stays in Common because <user>;
  re-check in 6e` above its first declaration (Step 9). Every TODO is also one INBOX line (CLAUDE.md, Deferred issues).
- **Tests per step:** the dispatcher runs `RunTest` on the test projects the step names, plus `-WithRatchets` (`Tests.Ratchets`) after every
  step; never a solution-wide unfiltered run. A test project that loses visibility of a moved type gets a `ProjectReference` (`Edit` of the
  csproj) when it already references a project at that layer or above it; otherwise the test file moves with `MoveFile` to a project that
  sees it (`Tests.Server` for `Server.Advanced` types).
- **Overlap:** none on these files (PWM P7 touches `Common/EditApplication` and `Engines.Core.Workspace` only). Baseline: HEAD at the run's
  start.

| Step | Files (approx.) | Edits / operations | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 4 | 4 edits, 1 `MoveType` | 1 | implementer (D1) |
| 2 | 4 plus tests | 1 `ChangeSignature`, 1 `MoveFile`, 1 edit | 3 | implementer-senior |
| 3 | 7 moved, callers by tool | 1 `MoveFile` | many | implementer-senior |
| 4 | 4 moved | 1 `MoveFile` | many | implementer-senior |
| 5 | 5 moved | 1-2 `MoveFile` | many | implementer-senior |
| 6 | 6 moved | 2 `MoveFile` | many | implementer-senior |
| 7 | about 15 `.cs` plus 33 JSON | several `MoveFile`, csproj edits | 3 | implementer-senior |
| 8 | 1 moved, about 500 callers | 1 `MoveFile` | all | implementer-senior |
| 9 | stayers, baselines, docs | edits | - | implementer (D1) per batch, docs by the dispatcher |

## Steps

### Step 1 - Enabling edits (text-neutral)
- Files: `RoslynSentinel.Common/DetachedPayloads.cs`, `RoslynSentinel.Common/Paging/ContentBudget.cs`, `RoslynSentinel.Common/SentinelToolFactory.cs`,
  `RoslynSentinel.Common/ToolSurface/ToolsetModels.cs`.
- Depends on: none.
- Effect: text-neutral.
- Change: (1) `ReplaceSnippet` in `DetachedPayloads.cs`: `<see cref="ToolCallContext.Detach"/>` becomes `<c>ToolCallContext.Detach</c>`
  (the cref pins `ToolCallContext` in `Common`, probe 6d.6). (2) `ContentBudget` stops reading `SentinelToolFactory.WireSerializerOptions`: move
  the `WireSerializerOptions` field and its private `CreateWireOptions` factory out of `SentinelToolFactory` into a new
  `RoslynSentinel.Common/Paging/WireJson.cs` (`public static class WireJson { public static readonly JsonSerializerOptions WireSerializerOptions }`)
  with `MoveMember` (callers follow), so `ContentBudget` and the factory both read `WireJson.WireSerializerOptions`. Placement: `Common/Paging`
  because `ContentBudget` (disk-reading tools below the server) needs it; the options carry no SDK type (verify by the build). (3)
  `McpToolsetControl(names: ["MoveType"], enabled: true)`, then `MoveType` of `ToolSurfaceNames` and of `ToolSurfaceSource` out of
  `ToolsetModels.cs` to their own files in the same folder (they stay in `Common`: Engines.BuildTest, Services.Advanced and PlanStepRunner use
  them).
- Done when: `Build` 0 errors; `Search(mode: text, query: "SentinelToolFactory.WireSerializerOptions", fileGlob: "RoslynSentinel.Common/**/*.cs")` 0 hits.
- Defaults: if `CreateWireOptions` reads other `SentinelToolFactory` privates, move those too or make the new class build its own options with
  the same settings (no setting changes); a setting difference is a RESCOPE.
- Effort: S

### Step 2 - Rendering reads no ambient call context (Option G, 6d.1)
- Files: `RoslynSentinel.Rendering/CandidateRowRendering.cs`, `RoslynSentinel.Rendering/RenderingResultMarshaller.cs` (moves to
  `RoslynSentinel.Server.Advanced/Response/RenderingResultMarshaller.cs`), `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`,
  `RoslynSentinel.Tests.Ratchets/ToolCallContextReferenceRatchetTests.cs`, `RoslynSentinel.Tests.Server/CandidateRowRenderingTests.cs`.
- Depends on: none (pairs with Step 1: disjoint files).
- Effect: text-neutral.
- Change: (1) `ChangeSignature` on `CandidateRowRendering.Fill`: add `IReadOnlyDictionary<string, System.Text.Json.JsonElement>? arguments`
  as the third parameter (call sites pass `ToolCallContext.Current?.Arguments` at first so the build stays green); the body uses the parameter and
  the passed `toolName` instead of `ToolCallContext.Current` (keep the rule "the current call's operation name, else `toolName`" by having the
  callers pass `ToolCallContext.Current?.OperationName ?? toolName`). (2) `MoveFile` of `RenderingResultMarshaller.cs` to
  `RoslynSentinel.Server.Advanced/Response/` (`update`); its DI registration is already in
  `ServiceRegistrationExtensionsBasic.AddRoslynSentinelToolsBasicCore`. After the move both `Fill` callers are in `Server.Advanced`.
  (3) In `ToolCallContextReferenceRatchetTests`, add the `Rendering` project to the scanned projects; its baseline is 0 lines.
  (4) `CandidateRowRenderingTests`: pass the arguments explicitly where a test set them on a `ToolCallContext`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "ToolCallContext", fileGlob: "RoslynSentinel.Rendering/**/*.cs")` 0 code hits;
  dispatcher: `RunTest` `Tests.Server` filter `FullyQualifiedName~CandidateRowRendering|FullyQualifiedName~RenderingResultMarshaller|FullyQualifiedName~WireGolden|FullyQualifiedName~SelectionNote|FullyQualifiedName~RetryCallRendering|FullyQualifiedName~RenderSeam`, plus ratchets.
- Defaults: a `Rendering` test that only exercised the marshaller moves with `MoveFile` only if its project cannot see `Server.Advanced`
  (`Tests.Server` can).
- Effort: S

### Step 3 - The `ToolCallContext` set moves to `Server.Advanced`
- Files: `ToolCallContext.cs`, `EnvelopeWire.cs`, `WirePaths.cs`, `ToolResultMarshaller.cs`, `IToolResultMarshaller.cs`, `ToolCallEchoOptions.cs`,
  `ToolCallTranscript.cs` (paths in Anchors) to `RoslynSentinel.Server.Advanced/Delivery/`; `docs/known-tool-call-context-references.txt`.
- Depends on: Steps 1 and 2.
- Effect: text-neutral.
- Change: one `MoveFile` of the seven files, `namespaceHandling: "update"` (namespace `RoslynSentinel.Server.Advanced.Delivery`). If the dry
  run names a remaining `Common` or `Rendering` user, it is either a comment-only mention (fine) or a pin to clear first. The baseline file ends
  with no entries.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Server` (whole project), `Tests.Ratchets`, and every test project whose files the
  move rewrote (from the `MoveFile` result).
- Defaults: a test file in a project without a `Server.Advanced` reference moves to `Tests.Server` (Execution rules).
- Effort: M

### Step 4 - Tool factory and boundary to `Server.Advanced`
- Files: `RoslynSentinel.Common/SentinelToolFactory.cs`, `RoslynSentinel.Common/SentinelToolBoundary.cs` (`ErrorRouteAIFunction`,
  `PlainReturn`), `RoslynSentinel.Common/IToolFailureMapper.cs` to `RoslynSentinel.Server.Advanced/Delivery/`.
- Depends on: Step 3.
- Effect: text-neutral.
- Change: one `MoveFile` (`update`). `ErrorRouteAIFunction` and `PlainReturn` are `internal`: callers in other projects need a grant (dry run reports them).
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Server`, ratchets, and the rewritten test projects.
- Defaults: none beyond Execution rules.
- Effort: S

### Step 5 - Pagers and wire-shape options to `Server.Advanced`
- Files: `RoslynSentinel.Common/ResultPager.cs`, `RoslynSentinel.Common/SequencePager.cs`, `RoslynSentinel.Common/PagingHints.cs`,
  `RoslynSentinel.Common/Envelope/WireShapeKeys.cs`, `RoslynSentinel.Common/Envelope/WireShapeOptions.cs`.
- Depends on: Step 3.
- Effect: text-neutral.
- Change: first read the Status of `docs/current/proposals/proposal_sequence_pager.md` (IN PROGRESS on 2026-12-22); if a plan of it is running,
  skip `SequencePager.cs` and leave a TODO. Then `MoveFile` (`update`) into `RoslynSentinel.Server.Advanced/Paging/` (pagers, `PagingHints`) and
  `RoslynSentinel.Server.Advanced/Delivery/` (wire-shape files): two calls, one per namespace. A file a lower layer uses is a stayer.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Server`, ratchets, rewritten test projects.
- Defaults: `PagingHints` signals that a lower layer sets stay with a TODO.
- Effort: S

### Step 6 - Result envelope and call-args contract to `Tools.Core` (6d.3)
- Files: `RoslynSentinel.Common/Envelope/SentinelCallToolResult.cs`, `LargeResultInfo.cs`, `IErrorItemsEnvelope.cs`,
  `RoslynSentinel.Common/ToolSurface/CallArgs/IToolCallArgs.cs`, `CallArg.cs`; test csproj files that need `Tools.Core` (`Tests.Git` at least).
- Depends on: Step 3.
- Effect: text-neutral.
- Change: two `MoveFile` calls (`update`): the envelope files to `RoslynSentinel.Tools.Core/Envelope/`; the two CallArgs files to
  `RoslynSentinel.Tools.Core/CallArgs/` (their namespace is already `RoslynSentinel.Tools.Core.CallArgs`; use `keep` if `update` reports no
  change). `IErrorItemsEnvelope` goes to `Tools.Core` (its lowest user is `Tools.Core/ToolCall.cs`).
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Git`, `Tests.Server`, `Tests.Tools.Basic`, ratchets, rewritten test projects.
- Defaults: none beyond Execution rules.
- Effort: M

### Step 7 - Tool surface to `Server.Advanced`
- Files: `RoslynSentinel.Common/ToolSurface/*.cs` except the stayers, `RoslynSentinel.Common/ToolSurface/Shipped/*.json`,
  `RoslynSentinel.Common/McpToolSchemaPatcher.cs`, `RoslynSentinel.Common/RoslynSentinel.Common.csproj`,
  `RoslynSentinel.Server.Advanced/RoslynSentinel.Server.Advanced.csproj`.
- Depends on: Steps 3 and 6.
- Effect: text-neutral.
- Change: (1) `HintGaps.cs` (`HintGapKind`, `HintGap`, `IHintGapRecorder`) to `RoslynSentinel.Rendering/` if only `Rendering` and above use
  it, else stayer. (2) The rest of `ToolSurface` and `McpToolSchemaPatcher` to `RoslynSentinel.Server.Advanced/ToolSurface/` (`update`).
  Stayers: `ToolSurfaceNames`, `ToolSurfaceSource`, `ToolGuidanceCollector` (6e), `ActiveToolSurface` while `Tools.Experimental` uses it, and any
  file the dry run pins (for example `NameCandidates` users). (3) The embedded JSON: `MoveFile` (`keep`) of `Shipped/*.json` to
  `RoslynSentinel.Server.Advanced/ToolSurface/Shipped/`, the `EmbeddedResource` item with its `LogicalName` moves from the Common csproj to the
  Server.Advanced csproj with the prefix `RoslynSentinel.Server.Advanced.ToolSurface.Shipped.`, and `ToolsetFileLoader.ResourcePrefix`
  changes to match, in the same commit.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Server` (whole project; covers the toolset loader and `ArchitectureDocFreshnessTests`),
  ratchets; one `McpToolSearch(mode: showList)` on a test instance after the run lists the same tools as before (the live check is done once at
  the end of the run, after a restart).
- Defaults: any `.cs` file whose dry run reports a lower-layer user stays (TODO). The resource prefix and the loader constant change together or not at all.
- Effort: M

### Step 8 - `ResultContract.cs` namespace sweep
- Files: `RoslynSentinel.Common/ResultContract.cs` to `RoslynSentinel.Common/ResultContract/ResultContract.cs`;
  `docs/known-common-root-namespace-files.txt`.
- Depends on: Step 3 (fewer callers after the moves).
- Effect: text-neutral.
- Change: one `MoveFile` with `namespaceHandling: "update"` (namespace `RoslynSentinel.Common.ResultContract`); callers (about 110 production
  and 398 test files) follow. Remove its line from the root-namespace baseline. Remove the `FailureCode` TODO comment in the file (6a D1 done).
- Done when: `Build` 0 errors; dispatcher: `RunTest` ratchets plus the fast suites of `Tests.Services.Basic`, `Tests.Server`, `Tests.Engines.Basic`.
- Defaults: if a type named `ResultContract` would clash with the namespace's last segment (check with `Search(mode: symbol)`), name the folder
  `Results` instead.
- Effort: M

### Step 9 - Stayers, baselines, docs, Done-when check
- Files: every stayer file (one `// TODO:` each), `docs/known-common-root-namespace-files.txt`, `docs/known-services-namespace-users.txt` and the
  other path-keyed baselines the moves touched (A5 of Grounding), `docs/current/plans/plan_tool_boundary_design.md` (type-home table),
  `docs/current/references/reference_architecture_map.md`, `docs/current/references/reference_tool_response_pipeline.md`,
  `docs/current/INBOX.md` (append), generated docs.
- Depends on: Steps 1-8.
- Effect: text-neutral.
- Change: (1) `// TODO: stays in Common because <lower-layer user>; re-check in 6e` on each stayer and one INBOX line each. (2) Baselines: rows
  of moved files re-keyed or removed (the ratchet output lists them). (3) Docs: the type-home table names the actual homes (6d.3); the
  pipeline reference names `RecordChangedFiles` instead of `DetachChangedFiles`; the architecture map's file lists; `scripts/Generate-ArchitectureMap.ps1`.
  (4) Check: `Search(mode: text, query: "ToolCallContext", fileGlob: "RoslynSentinel.{Common,Rendering}/**/*.cs")` only comment hits;
  `docs/known-tool-call-context-references.txt` holds no entries.
- Done when: `Build` 0 errors; dispatcher: `RunTest` `Tests.Ratchets`, `Tests.Server` (`ArchitectureDocFreshnessTests`).
- Defaults: a stale INBOX line is not edited (append-only); the closing report lists the 6a INBOX lines (SentinelCallToolResult,
  LargeResultInfo, ServerBuildInfo, IErrorItemsEnvelope homes) for triage.
- Effort: S

## Test table

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `ToolCallContextReferenceRatchetTests` (Rendering added, Step 2) | ratchet | `Rendering` and every layer below the server name no `ToolCallContext` | source scan | per-file counts vs baseline; baseline empty after Step 3 | green |
| `CandidateRowRenderingTests` (changed, Step 2) | server | retry rows rendered from the passed arguments | in-process | rows' call arguments equal the passed dictionary | green |
| `WireGoldenTests` (existing) | server | the same information reaches the wire after every move | `WireGoldenRig` | golden JSON | green, unchanged goldens |
| `CommonFamilyNamespaceRatchetTests`, `LayeringRatchetTests`, `FlavorReferenceRatchetTests` (existing) | ratchet | folder=namespace, layering, no Basic/Advanced cross-reference | source scan | baselines | green after re-keying |
| `ArchitectureDocFreshnessTests` (existing) | server | generated architecture docs match | regeneration | file equality | green after `Generate-ArchitectureMap.ps1` |

No measurement: moves only (same information on the wire, roadmap Decision 2026-12-14).

## Out of scope

See "Original intent", non-goals. Also: the `Lifecycle`/`Telemetry` leftovers (6d.2), dropping the MCP SDK `PackageReference` from `Common`
(6e: `McpProgressAdapter` and `ToolSignatureCatalogReflection` still use it; the receiving projects need their own reference first, Grounding A3).

## Grounding (2026-12-22, explore-tier2 sonnet)

- Homes: `SentinelCallToolResult` (Tools.* use it: 7 tool-project files, 13 Tests.Git files), `IErrorItemsEnvelope` and `ToolSurface/CallArgs`,
  `IToolCallArgs` cannot go to `Server.Advanced`; their reachable homes are `Tools.Core` (or `Rendering` for `IErrorItemsEnvelope`). This
  contradicts the type-home table in [plan_tool_boundary_design.md](plan_tool_boundary_design.md) and the 6a INBOX lines (Server.Advanced).
- Movable to `Server.Advanced`: `EnvelopeWire`, `WirePaths`, `ToolCallContext` (after the `Arguments` seam), `ToolResultMarshaller` (609),
  `ToolCallEchoOptions`, `ToolCallTranscript`, `SentinelToolFactory` (380, after `ContentBudget` stops reading its `WireSerializerOptions`),
  `SentinelToolBoundary`, `IToolFailureMapper`, `ResultPager` (568), `SequencePager` (574, `proposal_sequence_pager` IN PROGRESS),
  `PagingHints`, `WireShapeKeys`, `WireShapeOptions`, `LargeResultInfo`, most of `ToolSurface` (17 `.cs` plus 33 embedded JSON addressed by the
  `RoslynSentinel.Common.ToolSurface.Shipped.` resource prefix in `Common.csproj` and `ToolsetFileLoader`). `IToolResultMarshaller` and
  `HintGaps` go to `Rendering`.
- Stay in `Common` (lower-layer users): `ResultContract.cs` (`FailureCode`, `ResultError`, `ResultErrorException`: about 110 production, 398 test
  files; namespace sweep to a sub-namespace only), `WireKeys` and `WireShapeConverter` (AgentLoop client reader), `OperationContext`,
  `ToolCallReason`, `LargeResultHints`, `LargeResultHelper`, `OmittedPart`, `InlineBudgetOptions`, `ToolSurfaceNames`/`ToolSurfaceSource` (split
  out of `ToolsetModels.cs`), `McpProgressAdapter` (Services use it), `ToolGraph` (`FailureRouter`), `ServerBuildInfo` and
  `ToolGuidanceCollector` (blocked by Telemetry and `ToolCallHint`, 6e).
- `Arguments` reads in `Rendering`: `RenderingResultMarshaller` (2 sites), `CandidateRowRendering.Fill` (also called from
  `Server.Advanced/CallToolFailureHandler`). `IToolResultMarshaller.MarshalAsync` is repo-owned: the 6b claim that option (c) needs an SDK
  signature change is stale.
- Lifecycle/Telemetry leftovers: none is unblocked by 6d (their lower-layer users are in `Engines.BuildTest`, `Engines.Core.Workspace`,
  `OperationContext`). Question 2 settled: they stay out.
- Test projects without a `Server.Advanced` reference that use moving types: Tests.Common (about 7 files), Tests.Services.Basic (6+),
  Tests.Tools.Basic, root Tests, Tests.Engines.Basic, Tests.Git.
- Path-keyed pins: `known-common-root-namespace-files.txt`, `known-services-namespace-users.txt`, `ToolCallContextReferenceRatchetTests`,
  `known-engine-tool-names.txt`, `known-symbol-picks.txt`, `PathComparisonRatchetTests`, `known-envelope-*`, `known-untyped-tool-returns`,
  `known-transport-field-setters`, `known-long-message-pins`.
- 13 `Common` files use the MCP SDK; 12 are in 6d scope; `ToolSignatureCatalogReflection` and `McpProgressAdapter` keep the SDK in `Common`
  until 6e.

## Risks and open decisions

1. How `Rendering` gets the call `Arguments` once `ToolCallContext` is in `Server.Advanced` (owner).
2. Lifecycle/Telemetry leftovers: settled by grounding - not unblocked by 6d, they stay out.
3. Homes of `SentinelCallToolResult`, `IErrorItemsEnvelope`, `LargeResultInfo` and the CallArgs: `Tools.Core` instead of the `Server.Advanced`
   named by plan_tool_boundary_design (owner: changes an approved table).
4. `FailureCode`/`ResultError` namespace sweep (about 500 files through one `MoveFile` with namespace update): in this plan (6a D1).
5. The stay-in-Common list above: interim with a `// TODO:` each, re-checked in 6e.
6. Tool probe: `MoveFile` dry run of the four-file baseline set (`ToolCallContext`, `EnvelopeWire`, `WirePaths`, `ToolResultMarshaller`) to
   `Server.Advanced`.

## Readiness round 1 (2026-12-22, explore-tier2 sonnet): not ready

Steps 3-7 would hit project-cycle refusals: the delivery files are tangled with each other and with stayers. `IToolResultMarshaller` is used
by `SentinelToolFactory`/`SentinelToolBoundary`; `WirePaths` by stayers `WireShapeConverter`, `LargeResultHints`; crefs to
`ToolResultMarshaller` in `InlineBudgetSignal`, `OversizeUnitSignal`, `ResultPager`, `SequencePager`; 139 test refs (incl. Tests.Engines.Advanced,
Tests.Engines.RoslynFeatures, Tests.Resolution, Tests.Tools.Advanced, Tests.Asyncify); `McpToolSchemaPatcher` <-> `SentinelToolFactory` circular
(Steps 4/7), `ActiveToolSurface` stayer uses the patcher; `PagingHints` used by `SentinelCallToolResult.Paging` (goes to Tools.Core);
`OversizeUnitSignal`, `InlineBudgetSignal`, `SequenceMessages` unlisted; crefs to `ResultPager` in `LargeResultHelper`, `OmittedPart`,
`ResultRecordsAttribute`; `WireShapeKeys` used by stayer `WireShapeConverter`; crefs to `SentinelCallToolResult` in `Common/ResultContract.cs`,
`Services.Core/ToolErrorMapper.cs`; `.gitignore` line `!RoslynSentinel.Common/ToolSurface/Shipped/*.json` (blanket `*.json`) and path consumers
(`Tests.Harness/ToolsetSurfaceParityTests.cs`, `scripts/roslynsentinel-vscode-control.ps1`, CLAUDE.md, `.claude/agents/explore-tier2.md`,
`reference_changing_claude_lean_tools.md`); 30 shipped JSONs not 33; `Common/ToolsetService.cs` uses ToolSurface types; Rendering
(`HintGapRecorder`, `FactRenderDispatcher`, `SharedFactSurfaceCheck`, `RenderingServiceCollectionExtensions`) uses HintGaps/ToolSurface. Step 1:
`NullOmittingSdkOptions` is built from `McpJsonUtilities.DefaultOptions`; `MoveMember` puts a new class in the source folder (Common root), 49
refs/39 files. Step 2: keep the `{ Length: > 0 }` check; ChangeSignature spec; baseline via `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`,
header total and test comments. `IToolResultMarshaller` home is Server.Advanced (after G), `IToolFailureMapper` moves; `ResultContract.cs`
declares only `FailureCode` and `ResultError`. Gate: no Readiness entry, Risks not marked resolved, no `slice`/`refs`/`number` rows.
Proposed restructure: after the MoveFile plan lands, one `MoveFile(movableSubsetOnly: true)` call over every delivery candidate with
per-file destinations (Tools.Core, Server.Advanced; Rendering for HintGaps), enabling steps first.

## Probe record 2026-12-23 (plan_movefile_set_moves Step 5, live `MoveFile(movableSubsetOnly)` dry runs)

Server at HEAD 39765683b, all calls `dryRun: true, movableSubsetOnly: true, addProjectReferences: true, namespaceHandling: "update"`, nothing written, run before this plan's Steps 1-2 (the enabling edits and the Option G seam), so the pins named in 6d.6 are still present. File lists are from the plan's Steps 3-6 (paths in Anchors and the step Files lines); the Step 7 tool-surface files and `RenderingResultMarshaller.cs` (a different source project) are not included. Wall time includes tool round trip.

| Call | Destination | Requested | Moved | Left behind | Left-behind blocker kinds | Wall time |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `Server.Advanced` (`Delivery/` for Steps 3, 4 and the wire-shape files, `Paging/` for the pagers and `PagingHints`) | 15 | 1 (`ToolCallEchoOptions.cs`) | 14 | all `ReferencedFrom` | about 28 s |
| 2 | `Tools.Core` (6d.3: `SentinelCallToolResult`, `LargeResultInfo`, `IErrorItemsEnvelope` to `Envelope/`; `IToolCallArgs`, `CallArg` to `CallArgs/`) | 5 | 2 (`IToolCallArgs.cs`, `CallArg.cs`; namespace already right, no change) | 3 (`IErrorItemsEnvelope.cs`, `LargeResultInfo.cs`, `SentinelCallToolResult.cs`) | all `ReferencedFrom` | about 28 s |

Call 1 left-behind files and their outside pins: `ToolCallContext` (`Common/DetachedPayloads.cs`, the 6d.6 cref pin, plus `Common/Envelope/*` and the marshaller, which are in the set), `ToolCallTranscript` (`Tests/TestHostAmbientDefaults.cs`), `WirePaths` (`Common/Envelope/WireShapeConverter.cs`, `Common/LargeResultHints.cs`), `ResultPager` (`Common/Envelope/LargeResultInfo.cs`, `Common/LargeResultHelper.cs`, `Common/OmittedPart.cs`), `SequencePager` (`Common/LargeResultHelper.cs`), `PagingHints` (`Common/Envelope/SentinelCallToolResult.cs`), `SentinelToolFactory` (`Common/McpToolSchemaPatcher.cs`), `ToolResultMarshaller` (`Common/InlineBudgetSignal.cs`, `Common/OversizeUnitSignal.cs`, `Tests.Tools.Basic/DocumentationWireShapeTests.cs`); the others are pinned only by files of the same set that are themselves pinned. Call 2: the three Tools.Core envelope files are pinned by `Common/ToolResultMarshaller.cs`, `Common/ResultContract.cs`, `Common/PagingHints.cs` and `Common/SentinelToolBoundary.cs`, so they move with or after call 1's set (the envelope files and the marshaller cycle through `Common`). Residual-risk note for the MoveFile plan: a 15-file, 3-project analysis pass took about 28 s and a 109-file pass about 85 s.
