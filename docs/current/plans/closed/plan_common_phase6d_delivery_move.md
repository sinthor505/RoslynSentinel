# Plan: Phase 6d - move result delivery and tool-surface types out of Common

**Status:** IMPLEMENTED 2026-12-23. 8784fa872, d58cf2e03, d00b290d6, 5b768c48e, 25a9a31f0, 6eba4ebbe, 2769ab0d3, ee6b8df29, fffc551e0, 7b00c0a25, 67c363da4.

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 6, slice 6d.

## Problem

`Common` still holds the tool layer's result delivery (envelope family, `WireKeys`, `ToolResultMarshaller`, `WirePaths`, `EnvelopeWire`), the
tool-surface types (17 files under `Common/ToolSurface`) and `Common/CallContext/ToolCallContext.cs`, so `Common`
holds tool concepts. (`Common` lost its MCP SDK package 2026-12-23; `ToolResultMarshaller` and `ActiveToolSurface` reach the SDK through static hooks.) The `ToolCallContext` ratchet baseline `docs/known-tool-call-context-references.txt` lists the four files that remain.
Prerequisites done: Phase 6b ([plan](plan_common_phase6b_operation_context_split.md)) and tool boundary plan 4 Steps 1-6
([plan](plan_tool_tests_to_services.md)).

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
- **2026-12-23 (owner):** 6d.1, 6d.3 and 6d.5 confirmed as still holding; the hold is lifted.
- **2026-12-23, 6d.7 (decided; replaces "`WirePaths` moves" in Original intent, under 6d.5):** `WirePaths` stays in `Common` (used by
  `WireShapeConverter` and `LargeResultHints`, which `Services.Basic/Refactoring/ResidualMentionSummarizer` calls). Its one pin, the
  `ToolCallContext.Current?.WireShape` read, is deleted, not replaced by a seam: the per-call shape differs from the startup setting only when
  a `WireShapeSettings` singleton is registered, and the only registration found is the test rig `WireGoldenRig`. So
  `ToolCallContext.WireShape`, `WireShapeSettings` and the `wireShape` parameter of `AgentIdentityCapture.Enter` go, `WirePaths.Current`
  returns `WireShapeOptions.Selected`, and the golden fixture (already `[NonParallelizable]`) selects the shape with
  `WireShapeOptions.Configure` and restores it. Rejected: a static hook in `Common` (reads state from above), callers passing a mapped path
  (puts wire-shape knowledge in a service).
- **2026-12-23, 6d.8 (decided):** `SequenceDescriptor`, `SequenceKind` and `PagingOrder` are split into files that stay in `Common`.
  `LargeResultHelper.StoreEnvelopeAsync` takes a `SequenceDescriptor` and `ResidualMentionSummarizer.StoreAsync` calls it, so the store half
  cannot move to `Server.Advanced`.
- **2026-12-23, 6d.9 (probe, server build 2cfb709f, all `dryRun: true`, `update`, both add flags true, nothing written):**
  (a) 18 files (delivery set to `Server.Advanced/Delivery` and `/Paging`, envelope set to `Tools.Core/Envelope`) in one plain `MoveFile`:
  refused with 20 pins, and none between the two sets. Pins: `ToolCallContext` in `WirePaths`, `CandidateRowRendering`,
  `RenderingResultMarshaller`; `IToolResultMarshaller` in `RenderingResultMarshaller`; `SequencePager.cs` types in `LargeResultHelper`; crefs
  to `SentinelCallToolResult` in `Common/ResultContract.cs` and `Services.Core/ToolErrorMapper.cs`; crefs to `ResultPager` in
  `LargeResultHelper`, `OmittedPart`, `ResultRecordsAttribute`, `Services.Basic/Navigation/EnvelopePageResult.cs`.
  (b) 14 tool-surface files (11 to `Server.Advanced/ToolSurface`, `HintGaps` to `Rendering`, `IToolCallArgs` and `CallArg` to
  `Tools.Core/CallArgs`): refused with 8 pins: `ToolSurfaceNames`/`ToolSurfaceSource` in `ErrorPolicyIntentTable`,
  `Engines.BuildTest/TestInstanceModels.cs` and `SubAgentChildServerLauncher`; `ActiveToolSurface` in `RenderingResultMarshaller`.
  (c) `RenderingResultMarshaller.cs` alone to `Server.Advanced/Delivery`: no cycle; refused because the file relies on the project-wide
  `<Using Include="RoslynSentinel.Common" />` in `RoslynSentinel.Rendering.csproj`. An explicit using goes in first.
  (d) `ResultContract.cs` to `Common/ResultContract/`: `dry_run_ok`, validated, 516 files, 2530 references.
  A cycle refusal comes before the compile check, so (a) and (b) do not show which test projects lose visibility (question 8).
- **2026-12-23, 6d.10 (probe, question 8; throwaway worktree at 1e2f848f8, items 1-6 applied for real):** full build 0 errors in 49 projects;
  `WireGoldenTests`, `CandidateRowRenderingTests`, `WirePathsTests` 15 of 15 passed; `Tests.Ratchets` 142 passed, 5 failed (all baseline or
  allowlist entries, named in the steps). Other test projects were not run. Routes that worked: `ReplaceSnippet` batch, `MoveType` with
  `destination: ownFile`, `Member` remove, `DeleteFile`, `UsingDirective` add, plain `MoveFile` (18 files, 209 rewritten; 14 files, 97 rewritten;
  30 JSON files with `keep`). `ChangeSignature` failed twice: on `AgentIdentityCapture.Enter` (16 call sites unbound) and on an empty
  parameter list; both used `ReplaceSnippet`. No new `ProjectReference` was needed.
- **2026-12-23, 6d.11 (decided):** the three split sequence files go on to `Common/Paging` (namespace updated), not the root namespace.
- **2026-12-23, 6d.12 (decided):** a test class moves to `Tests.Server` whole only when the class is about a moved type. From `OperationContextTests`
  and `SearchRelationshipResultsWireTests` only the one test that names a moved type moves, so the rest stay at the layer that owns them.
- **2026-12-23, 6d.13 (decided):** the hooks `ToolResultMarshaller.SdkContentPredicate` and `ActiveToolSurface.DeclaredToolSource` are deleted once
  both types sit beside the SDK code. `ToolCallHint.FallbackCatalogFactory` stays until 6e. Not probed; an ordinary edit.
- **2026-12-23, 6d.14 (decided under 6d.5; interim departure from the roadmap):** the roadmap says `WireKeys` moves up with result delivery. It
  stays in `Common` for now with the other files listed under "Stay in `Common`" in "Current design", because lower layers use them; 6e re-checks.
- **2026-12-23, 6d.15 (decided):** the aim "fewer MCP SDK references in `Common`" was met before this plan by
  [plan_sdk_free_below_tools](plan_sdk_free_below_tools.md); 6d only removes two of the three hooks it left.
- **2026-12-23, 6d.16 (probe detail and one exception):** the 6d.10 worktree also held the real move of `RenderingResultMarshaller.cs` and the
  move of the test files to `Tests.Server` (`OperationContextTests` whole there, not split); only the two `CreateFile` splits, the `Common/Paging`
  move and the hook deletion are unprobed, all ordinary edits or a small `MoveFile`. `RejectedSnippetEditTests` moves whole although it is not
  about a moved type: its shared helper `CreateService` takes an `ActiveToolSurface`, so a split would divide the fixture.
- **2026-12-23, Readiness (plan-design):** independent review clean at 1e2f848f8 (three reviewers, two rounds; the last five small findings, file
  lists and wording, were settled after round 2 without a third).

## Current design

The order of the steps: unpin by text, drop the per-call wire shape, split the stayers out, free `Rendering` of the call context, relocate tests,
move delivery and envelope in one call, move the tool surface, delete the two hooks, sweep `ResultContract.cs`, then docs. All text-neutral.

Stay in `Common` (lower-layer users, re-checked in 6e): `WirePaths`, `WireShapeKeys`, `WireShapeOptions`, `WireShapeConverter`, `WireKeys`,
`LargeResultHelper`, `LargeResultHints`, `OmittedPart`, `ServerBuildInfo`, `ToolSurfaceNames`, `ToolSurfaceSource`, `SequenceDescriptor`,
`SequenceKind`, `PagingOrder`, `ToolGuidanceCollector`, `ToolErrorDetail`.

Simplest alternative: leave the types in `Common` with TODOs. Rejected: it is the parent's target state to move them. The design adds no seam,
flag or new abstraction; it deletes one override and two static hooks.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Common/CallContext/ToolCallContext.cs` | exists |
| path | `RoslynSentinel.Common/ToolResultMarshaller.cs` | exists |
| path | `RoslynSentinel.Common/SequencePager.cs` | exists |
| path | `RoslynSentinel.Common/PagingHints.cs` | exists |
| path | `RoslynSentinel.Common/DetachedPayloads.cs` | exists |
| path | `RoslynSentinel.Common/ActiveToolSurface.cs` | exists |
| path | `RoslynSentinel.Common/ToolSurface/ToolsetModels.cs` | exists |
| path | `RoslynSentinel.Common/ResultContract.cs` | exists |
| path | `RoslynSentinel.Server.Advanced/WireShapeSettings.cs` | exists |
| path | `RoslynSentinel.Rendering/RenderingResultMarshaller.cs` | exists |
| path | `RoslynSentinel.Server.Advanced/Delivery/ToolCallContext.cs` | absent |
| path | `RoslynSentinel.Common/ResultContract/ResultContract.cs` | absent |
| path | `docs/known-tool-call-context-references.txt` | exists |
| path | `docs/known-common-root-namespace-files.txt` | exists |
| path | `docs/known-symbol-picks.txt` | exists |
| type | `RoslynSentinel.Common.CallContext.ToolCallContext` | exists; public |
| type | `RoslynSentinel.Common.ToolSurface.ToolSurfaceNames` | exists; public |
| type | `RoslynSentinel.Common.ToolSurface.ToolSurfaceSource` | exists; public |
| snippet | `RoslynSentinel.Common/Envelope/WirePaths.cs`: `public static WireShapeKind Current => ToolCallContext.Current?.WireShape ?? WireShapeOptions.Selected;` | 1 match |
| snippet | `RoslynSentinel.Common/ToolSurface/ToolsetFileLoader.cs`: `public const string ResourcePrefix = "RoslynSentinel.Common.ToolSurface.Shipped.";` | 1 match |
| snippet | `RoslynSentinel.Rendering/CandidateRowRendering.cs`: `public static IReadOnlyList<object>? Fill(IReadOnlyList<object>? detail, string? toolName)` | 1 match |
| snippet | `RoslynSentinel.Common/DetachedPayloads.cs`: `<see cref="ToolCallContext.Detach"/>` | 1 match |
| tool | `MoveFile.namespaceHandling` | parameter exists |
| tool | `MoveFile.addInternalsVisibleTo` | parameter exists |
| tool | `MoveType.destination` | parameter exists |
| number | `(Get-ChildItem RoslynSentinel.Common/ToolSurface/Shipped -Filter *.json).Count` | 30 |
| probe | `MoveFile` delivery and tool-surface sets | probe record: Decision 2026-12-23, 6d.10 |
| probe | `MoveFile` of `ResultContract.cs` | probe record: Decision 2026-12-23, 6d.9 (d) |
| probe | `MoveType` own file | probe record: Decision 2026-12-23, 6d.10 |

## Execution rules

Run mode: Batched (ten steps across most projects). Lane: `implementer-senior` for every step except 10.

- **Order:** 6d runs before [6c](../plan_common_phase6c_hub_families_move.md), which re-measures after it. Baseline: HEAD at the run's start. If
  `proposal_sequence_pager.md` has a running plan at that time, stop before Step 6 and coordinate.
- **Before Step 1** the dispatcher saves the tool names from `McpToolSearch(mode: showList)` in the tracker; Step 10 compares against them.
- **Deleted code** (`WireShapeSettings` in Step 2, the two hooks in Step 8) gets its `reference_removed_code.md` entry in the same commit.
- **Every `MoveFile`** runs `dryRun: true` first, then the same call for real, with `namespaceHandling: "update"`, `addProjectReferences: true` and
  `addInternalsVisibleTo: true`. A refusal lists its pins: fix those pins as Decision 6d.10 did; a pin of another kind is a RESCOPE.
- **Tests:** the dispatcher runs the named tests plus `Tests.Ratchets` after every step, one run at a time. A ratchet entry whose file moved is
  re-keyed in the same commit; a new violation is not baselined.
- The probe's patch and scripts (`<scratch root>\plan_design_phase6d\`, `probe.patch`, `item1.json` to `item6.ps1`) are a reference if still
  present; the steps do not depend on them.

| Step | Files | Operations | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 9 | 1 snippet batch | 4 | implementer-senior (over the depth tier's 3 files) |
| 2 | 9 | snippets, 1 remove, 1 delete | 4 | implementer-senior |
| 3 | 8 | 5 `MoveType`, 1 `MoveFile` | 1 | implementer-senior |
| 4 | 5, 1 of them moved | edits, 1 `MoveFile` | 4 | implementer-senior |
| 5 | 9 test files, 5 setups | edits | 8 | implementer-senior |
| 6 | 18 moved, about 209 rewritten | 1 `MoveFile` | many | implementer-senior |
| 7 | 14 and 30 JSON moved, about 97 rewritten | 2 `MoveFile` | many | implementer-senior |
| 8 | 5 | edits | 2 | implementer-senior |
| 9 | 1 moved, about 516 rewritten | 1 `MoveFile` | all | implementer-senior |
| 10 | docs, TODO comments | edits | - | dispatcher for docs, implementer for comments |

## Steps

### Step 1 - Doc-comment pins become text
- Files: `RoslynSentinel.Common/` `DetachedPayloads.cs`, `ResultContract.cs`, `LargeResultHelper.cs`, `OmittedPart.cs`, `ResultRecordsAttribute.cs`,
  `SequencePager.cs`; `RoslynSentinel.Services.Core/ToolErrorMapper.cs`; `RoslynSentinel.Services.Basic/Navigation/EnvelopePageResult.cs`;
  `RoslynSentinel.Tests.Support.Basic/OperationContextScope.cs`.
- Depends on: none.
- Effect: text-neutral.
- Change: every `<see cref="X..."/>` to `ToolCallContext`, `SentinelCallToolResult` or `ResultPager` in these files, and the one to
  `SequencePager.BuildPage` in `LargeResultHelper.cs`, becomes `<c>X...</c>`; in
  `SequencePager.cs` only the crefs to `SequencePager` inside the `SequenceKind` and `SequenceDescriptor` declarations. One `ReplaceSnippet` `batchEdits` call.
- Done when: `Build` 0 errors.
- Defaults: comment text otherwise unchanged.
- Effort: S
- Done: 8784fa872

### Step 2 - Drop the per-call wire shape (6d.7)
- Files: `RoslynSentinel.Common/Envelope/WirePaths.cs`, `RoslynSentinel.Common/CallContext/ToolCallContext.cs`; `RoslynSentinel.Server.Advanced/`
  `AgentIdentityCapture.cs`, `Response/RecordStages.cs`, `WireShapeSettings.cs` (deleted); `RoslynSentinel.Tests.Server/` `AgentIdentityFilterTests.cs`,
  `WireGoldens/WireGoldenRig.cs`, `WireGoldens/WireGoldenTests.cs`; `RoslynSentinel.Tests.Common/OperationContextShapeTests.cs`;
  `docs/current/references/reference_removed_code.md`.
- Depends on: none.
- Effect: text-neutral (production never set the override).
- Change: `WirePaths.Current` returns `WireShapeOptions.Selected`. Remove `ToolCallContext.WireShape` (`Member` remove), the `wireShape` parameter
  of `AgentIdentityCapture.Enter` with its assignment, the last argument in `RecordStages`, and `WireShapeSettings.cs` (`DeleteFile`). Remove the
  `wireShape` parameters from the rig and `RunRigsAsync`; `SingleData_Responses_MatchTheGoldens` calls
  `WireShapeOptions.Configure(["--wire-shape=single-data"])` and restores with `Configure([])` in `finally`. Drop the `WireShape` assert in
  `AgentIdentityFilterTests` and `"WireShape"` from the member list in `OperationContextShapeTests`. Use `ReplaceSnippet` for the signatures.
- Done when: `Build` 0 errors; dispatcher: `WireGoldenTests`, `WirePathsTests`, `AgentIdentityFilterTests`, `OperationContextShapeTests`, `GetLargeResultShapeTests`.
- Defaults: goldens do not change; a changed golden is a RESCOPE.
- Effort: S
- Done: d58cf2e03

### Step 3 - Split the stayers out (6d.8, 6d.11)
- Files: `RoslynSentinel.Common/ToolSurface/ToolsetModels.cs`, `RoslynSentinel.Common/SequencePager.cs`, `RoslynSentinel.Common/PagingHints.cs`, five new files,
  `docs/known-common-root-namespace-files.txt` (unchanged if the move works).
- Depends on: Step 1.
- Effect: text-neutral.
- Change: `McpToolsetControl(names: ["MoveType"], enabled: true)`; `MoveType` with `destination: "ownFile"` for `ToolSurfaceNames`, `ToolSurfaceSource`,
  `SequenceDescriptor`, `SequenceKind`, `PagingOrder`. Then one `MoveFile` of the last three to `RoslynSentinel.Common/Paging/`.
- Done when: `Build` 0 errors; dispatcher: `SequencePagerTests`, `SequencePagerNestedRowTests`.
- Defaults: the stored wrapper's JSON shape is unchanged (property names, not type names).
- Effort: S
- Done: d00b290d6 (16 files; the move tools also rewrote callers and tests)

### Step 4 - `Rendering` reads no call context (6d.1)
- Files: `RoslynSentinel.Rendering/CandidateRowRendering.cs`, `RoslynSentinel.Rendering/RenderingResultMarshaller.cs`,
  `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`, `RoslynSentinel.Tests.Ratchets/ToolCallContextReferenceRatchetTests.cs`, and
  `RoslynSentinel.Tests.Server/CandidateRowRenderingTests.cs`.
- Depends on: none.
- Effect: text-neutral.
- Change: `Fill` gains a third parameter `IReadOnlyDictionary<string, JsonElement>? arguments` and uses its parameters only; both callers pass
  `ToolCallContext.Current?.Arguments` and keep today's operation-name rule, including its non-empty check. Add
  `using RoslynSentinel.Common;` to `RenderingResultMarshaller.cs` (`UsingDirective`), then `MoveFile` it to
  `RoslynSentinel.Server.Advanced/Delivery/`. Add `Rendering` to the ratchet's scanned projects with no baseline line, and correct its comments that
  say "not Rendering". New test `CandidateRowRenderingTests.Fill_NoCallContext_UsesThePassedArguments`: clear the context with
  `OperationContext.Set(null)`, call `Fill` with the `Refusal()` rows (from `ToolErrorDetail.ToResultError(...).StructuredDetail`), `"Member"` and a
  dictionary with `filePath` and `memberName`; assert two `AmbiguousCandidate` rows whose `Call` equals `CandidateCallRenderer.RenderRow` of
  the same row, name and dictionary. The three existing tests keep their asserts.
- Done when: `Build` 0 errors; dispatcher: `Tests.Server` classes matching `CandidateRowRendering`, `RenderSeam`, `WireGolden`, `SelectionNote`, `HintRendering`.
- Defaults: if `Arguments` has another declared type, the parameter takes that type.
- Effort: S
- Done: 5b768c48e

### Step 5 - Tests that would lose sight of moved types (6d.12)
- Files, whole class to `RoslynSentinel.Tests.Server/`: `Tests/ResponseHintsWireShapeTests.cs`, `Tests/ParameterSurfaceTests.cs`,
  `Tests.Tools.Basic/DocumentationWireShapeTests.cs`, `Tests.Common/ChangedContentOffloadTests.cs`, `Tests.Common/OperationContextShapeTests.cs`,
  `Tests.Services.Basic/RejectedSnippetEditTests.cs`, `Tests.Engines.Basic/ResultStatusTests.cs` (project prefix `RoslynSentinel.`). One test each:
  `OperationContextTests.Current_DerivedToolCallContext_FlowsAsBaseAndTypedAccessor` to a new `ToolCallContextTests`, and
  `SearchRelationshipResultsWireTests.ReferencesSearchResult_PagesBothLists` to a new `SearchResultPagingTests`. Also
  `Tests/TestHostAmbientDefaults.cs`, `Tests.Server/ServerAssemblySetUp.cs`, `Tests.Harness/HarnessAssemblySetUp.cs`, `Tests.ModelEval/ModelEvalRootSetUp.cs`,
  `Tests.ModelEval.Live/ModelEvalAssemblySetUp.cs`, `Tests.Ratchets/ProcessStateWriteRatchetTests.cs`,
  `RoslynSentinel.Services.Basic/RoslynSentinel.Services.Basic.csproj`.
- Depends on: Step 2.
- Effect: text-neutral.
- Change: `MoveFile` for the seven classes; the two single tests by `Member` remove and `CreateFile`, with the setup and teardown they need.
  `Services.Basic` grants `InternalsVisibleTo` to `Tests.Server` (`DocumentationService.Fold`). `ToolCallTranscript.UseTestHostDefaults()` leaves
  `TestHostAmbientDefaults.Apply` and is called first in the four setups. The ratchet's allowlist entry for `ToolCallTranscript.UseTestHostDefaults` in `TestHostAmbientDefaults.cs` (not the
  `SolutionRestore.AmbientRestore` entry, which stays) is replaced by one
  for `RoslynSentinel.Tests.Server/ServerAssemblySetUp.cs`, reason "assembly setup, before any test"; the other three setups get none, because the
  ratchet only scans assemblies marked `Parallelizable` and refuses an entry that matches no write.
- Done when: `Build` 0 errors; dispatcher: the moved classes in `Tests.Server`, `ToolCallTranscriptTests`, `ProcessStateWriteRatchetTests`.
- Defaults: the number of tests over the affected projects is the same before and after.
- Effort: M
- Done: 25a9a31f0 (moved and split classes: 232 tests before and after)

### Step 6 - Delivery to `Server.Advanced`, envelope to `Tools.Core`
- Files from `RoslynSentinel.Common/`: to `Server.Advanced/Delivery/`: `CallContext/ToolCallContext.cs`, `CallContext/ToolCallEchoOptions.cs`,
  `CallContext/ToolCallTranscript.cs`, `Envelope/EnvelopeWire.cs`, `ToolResultMarshaller.cs`, `IToolResultMarshaller.cs`, `ResultMarshallerOptions.cs`,
  `InlineBudgetSignal.cs`; to `Server.Advanced/Paging/`: `ResultPager.cs`, `SequencePager.cs`, `SequenceMessages.cs`, `OffloadPointerResult.cs`; to
  `Tools.Core/Envelope/`: `Envelope/SentinelCallToolResult.cs`, `Envelope/LargeResultInfo.cs`, `Envelope/IErrorItemsEnvelope.cs`, `PagingHints.cs`,
  `OversizeUnitSignal.cs`, `DetachedPayloads.cs`. Baselines: `docs/known-tool-call-context-references.txt`, `docs/known-common-root-namespace-files.txt`,
  `docs/known-symbol-picks.txt`, `docs/known-envelope-references.txt`, `Tests.Ratchets/BareFileWriteRatchetTests.cs`. Also
  `Tests.Server/OperationResultCodeSweepTests.cs` (type names as strings).
- Depends on: Steps 1 to 5.
- Effect: text-neutral.
- Change: first, `ResultPager.cs` gets `using RoslynSentinel.Common.Utilities;` and `ToolResultMarshaller.cs` names
  `RoslynSentinel.Common.Resolution.ISelectionResult` in full (both relied on `Common`'s own usings). Then one `MoveFile` of the 18 files. It adds
  `InternalsVisibleTo` from `Tools.Core` to `Server.Advanced` and `Tests.Server`. The `ToolCallContext` baseline ends with no entries.
  In `OperationResultCodeSweepTests.ResultErrorMemberAllowlist` the strings `RoslynSentinel.Common.OffloadPointerResult.ErrorData` and
  ``RoslynSentinel.Common.Envelope.SentinelCallToolResult`1.ErrorData`` and their comments take the new namespaces. Remove the "moves to Tools.Core in
  Phase 6d" TODO from `SentinelCallToolResult.cs`, `LargeResultInfo.cs` and `IErrorItemsEnvelope.cs`.
- Done when: `Build` (full) 0 errors; dispatcher: `Tests.Server` whole project, then every other test project the move rewrote.
- Defaults: re-key moved paths in the baselines (`ResultPager.cs::LargestOf`, `ToolCallTranscript.cs::Record`); add no new entry.
- Effort: M
- Done: 6eba4ebbe

### Step 7 - Tool surface to `Server.Advanced`
- Files from `RoslynSentinel.Common/`: to `Server.Advanced/ToolSurface/`: `ToolSurface/` `ToolsetModels.cs`, `ToolsetResolver.cs`, `ToolsetFileLoader.cs`,
  `ToolSurfaceFilter.cs`, `ToolSurfaceSnapshot.cs`, `ToolSurfaceStartupRequest.cs`, `ParameterSurface.cs`, `ParameterRules.cs`, and `SchemaOptions.cs`,
  `ActiveToolSurface.cs`, `TabToolsetState.cs`; to `Rendering/`: `ToolSurface/HintGaps.cs`; to `Tools.Core/CallArgs/`:
  `ToolSurface/CallArgs/IToolCallArgs.cs`, `CallArg.cs`; `ToolSurface/Shipped/*.json` to `Server.Advanced/ToolSurface/Shipped/`. Also both csproj files,
  `.gitignore`, `Tests.Ratchets/BareFileWriteRatchetTests.cs`, `docs/known-common-root-namespace-files.txt`, `docs/known-engine-tool-names.txt` (remove
  the `ActiveToolSurface.cs` line; the file leaves the scanned projects).
- Depends on: Step 6.
- Effect: text-neutral.
- Change: add `using RoslynSentinel.Common.Utilities;` to `ToolsetFileLoader.cs`; `MoveFile` of the 14 files; `MoveFile` with `keep` of the 30 JSON
  files. In the same commit: the `EmbeddedResource` item moves to the `Server.Advanced` csproj with `LogicalName` prefix
  `RoslynSentinel.Server.Advanced.ToolSurface.Shipped.`, `ToolsetFileLoader.ResourcePrefix` gets the same value, and the `.gitignore` exception names the new
  folder. Re-key `TabToolsetState.cs::Load` and `::Save`.
- Done when: `Build` (full) 0 errors; `Git status` lists the 30 JSON files as moved, not ignored; dispatcher: `Tests.Server` whole project and
  `ToolsetSurfaceParityTests` in `Tests.Harness`.
- Defaults: the prefix, the csproj item and the loader constant change together or not at all.
- Effort: M
- Done: 2769ab0d3

### Step 8 - Delete two static hooks (6d.13)
- Files: `RoslynSentinel.Server.Advanced/` `ToolSurface/ToolSurfaceHooks.cs`, `ToolSurface/ActiveToolSurface.cs`, `Delivery/ToolResultMarshaller.cs`;
  `RoslynSentinel.Tests.Server/` `ServerStartupHooksTests.cs`, `ToolSurfaceHookDefaultsTests.cs`; `docs/current/references/reference_removed_code.md`.
- Depends on: Step 7.
- Effect: text-neutral.
- Change: `Passthrough` tests the SDK content types directly (the `IsSdkContent` pattern) and `DeclaringClassByTool` builds its map from
  `McpToolSchemaPatcher.DiscoverAllDeclaredTools` directly (the `DeclaredTools` body). Remove both properties and their two lines in `Install`, which keeps
  only `ToolCallHint.FallbackCatalogFactory`. `ToolSurfaceHookDefaultsTests` drops the saved, unset and restored values of the two hooks and the assert
  that `DeclaringClassByTool()` is empty (the map is now always filled); its comments and those in `ToolSurfaceHooks` that say "three hooks" say one.
  `ServerStartupHooksTests` drops its lines about the two hooks (`InstallIsIdempotent` asserts instead that a second `Install()` leaves
  `ToolCallHint.FallbackCatalogFactory` set and equal) and gains an assert
  that `Passthrough` returns a `CallToolResult` as the same instance.
- Done when: `Build` 0 errors; `Search(mode: text, query: "SdkContentPredicate|DeclaredToolSource", includeTests: true)` 0 hits; dispatcher: `Tests.Server`
  classes matching `ServerStartupHooks`, `ToolSurfaceHook`, `ActiveToolSurface`, `AmbiguousNameTarget`, `ToolResultMarshaller`.
- Defaults: keep the assembly-count cache in `DeclaringClassByTool`.
- Effort: S
- Done: ee6b8df29

### Step 9 - `ResultContract.cs` namespace sweep (6d.4)
- Files: `RoslynSentinel.Common/ResultContract.cs` to `RoslynSentinel.Common/ResultContract/ResultContract.cs`; `docs/known-common-root-namespace-files.txt`.
- Depends on: Step 8.
- Effect: text-neutral.
- Change: one `MoveFile`; about 516 files get the new using. Remove the file's root-namespace baseline line and its TODO about the namespace.
- Done when: `Build` (full) 0 errors; dispatcher: `Tests.Common`, `Tests.Server`, `Tests.Services.Basic`, one project per run.
- Defaults: no hand edits of callers; a caller the tool leaves broken is a tool failure (blocker workflow).
- Effort: M
- Done: fffc551e0 (516 files, 2530 references)

### Step 10 - TODOs, docs, "Done when" check
- Files: the stayers in "Current design"; `RoslynSentinel.Common/Telemetry/` `ToolTelemetry.cs`, `ToolTelemetrySnapshot.cs`; `docs/current/INBOX.md`; `CLAUDE.md`; `.claude/agents/explore-tier2.md`; `scripts/Get-ToolResultFormatArmTable.ps1`,
  `scripts/roslynsentinel-vscode-control.ps1`; `docs/current/references/` `reference_architecture_map.md`, `reference_changing_claude_lean_tools.md`,
  `reference_common_family_map.md`, `reference_exception_wire_routes.md`, `reference_model_eval_procedure.md`, `reference_tool_response_pipeline.md`;
  `docs/current/plans/` `plan_tool_boundary_design.md`, `plan_common_phase6c_hub_families_move.md`, `plan_roadmap_layering_and_project_splits.md`; the path comment in `ToolsetSurfaceParityTests.cs`.
- Depends on: Step 9.
- Effect: text-neutral.
- Change: each stayer gets `// TODO: stays in Common because <user>; re-check in 6e` (one INBOX line for the whole list);
  in `ServerBuildInfo.cs` it replaces the TODO that says it moves in Phase 6d. The INBOX lines of 2026-12-21 13:04 for `FailureCode`,
  `SentinelCallToolResult`, `LargeResultInfo`, `ServerBuildInfo` and `IErrorItemsEnvelope` are removed as done or replaced. The two `ToolTelemetry` TODOs
  and INBOX lines name 6e, not 6d. The roadmap's "Interim today" rows on 6d say what is done and what stays until 6e. Old paths become new ones in
  the docs, scripts and agent file. The type-home table in `plan_tool_boundary_design.md` names the real homes; the 6c plan no longer says 6d moves
  `ToolErrorDetail`. Run `scripts/Generate-ArchitectureMap.ps1`.
- Done when: `Build` 0 errors; `docs/known-tool-call-context-references.txt` has no entries; dispatcher: `Tests.Ratchets`, `ArchitectureDocFreshnessTests`.
  After a server restart, `McpToolSearch(mode: showList)` lists the tool names saved before Step 1.
- Defaults: closed plans are not edited.
- Effort: S
- Done: 7b00c0a25, 67c363da4 (128 tool names listed after restart)

## Test table

| Test | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `WireGoldenTests` (both shapes) | server | the wire is unchanged after every move | `WireGoldenRig` (in-process) | golden JSON | green, goldens unchanged |
| `CandidateRowRenderingTests` (one new: `Fill_NoCallContext_UsesThePassedArguments`) | server | rows render from passed arguments | in-process | each row's `Call` equals `RenderRow` with the passed dictionary | green |
| `OperationResultCodeSweepTests` (allowlist re-keyed) | server | no new serialized error member | reflection | allowlist matches exactly | green |
| `ToolCallContextReferenceRatchetTests` (`Rendering` added) | ratchet | no layer below the server names `ToolCallContext` | source scan | counts against an empty baseline | green |
| `ToolCallContextTests`, `SearchResultPagingTests` (split out) | server | same as before the split | in-process | unchanged asserts | green |
| `ServerStartupHooksTests` (changed) | server | SDK content passes through with no hook | in-process | same instance returned | green |
| `ToolsetSurfaceParityTests` | harness | embedded toolsets load from the new prefix | existing | tool sets equal the goldens | green |
| `ArchitectureDocFreshnessTests`, `Tests.Ratchets` | ratchet | layering, namespaces, generated docs | source scan | baselines | green |

No measurement: nothing is judged against a number.

## Out of scope

The non-goals in "Original intent", the Lifecycle and Telemetry leftovers (6d.2) and `ToolCallHint.FallbackCatalogFactory` (6e).

## Risks and open decisions

None open. Residual: the probe ran only 15 `Tests.Server` tests and the ratchets, so Steps 5 to 7 are the first full runs of the moved test classes.
