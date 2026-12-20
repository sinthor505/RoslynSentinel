# Plan: `data` becomes the only JSON layout (tool boundary plan 5)

**Status:** DRAFT 2026-12-20. Deferred to the end of the roadmap (owner); plan-design resumes then at phase 3, 0 owner questions open.

**Part of:** [plan_tool_boundary_design.md](plan_tool_boundary_design.md), Step 5 (plan 5, layout flip), under
[the roadmap](plan_roadmap_layering_and_project_splits.md).

## Problem
The server writes responses in the interim `successData`/`errorData` layout; `single-data` exists only as the opt-in
`--wire-shape single-data`. Source: tool boundary design, Step 5 outline.

## Original intent
- **Goal:** `single-data` is the only layout: default flipped, `default` shape and `--wire-shape` flag deleted,
  `SuccessData` renamed `Data`, goldens and readers updated.
- **Non-goals:** moving `Common` types (Phase 6); new envelope keys; changing tool schemas or descriptions beyond what
  the flip forces.
- **Hard requirements:** a response never holds both a result and an error; no information is lost by the flip.
- **Aim:** `WireShapeConverter` deleted or an identity.
- **Parent target state:** roadmap "Target state", "How a result travels".

## Decision
- 2026-12-20, scope (owner): part of an overnight run with tool boundary plan 4 and roadmap area plans 6 to 8; this
  design comes first because the running area-plan session barely affects it.
- 2026-12-20, Q2 (owner): option B, one layout inside the server too: the envelope property becomes `Data`, paging,
  offload and readers use the final keys, and only `GetLargeResult` page flattening stays a rewrite. Why: A keeps two
  layouts to maintain.
- 2026-12-20, order (owner): this plan runs last in the roadmap, not in the overnight run. Why: it is large and would
  delay the other changes. Nothing in the roadmap depends on it (hypothesis until re-checked when it is picked up).
- 2026-12-20, Q3 (owner): option A, one converter reversed so it upgrades saved old-layout bodies on read. Why: old
  eval runs stay comparable.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Server.Advanced/Response/SingleDataWireShape.cs` | exists |
| path | `RoslynSentinel.Common/Envelope/WireShapeOptions.cs` | exists |
| path | `RoslynSentinel.Services.Advanced/SubAgent/SubAgentChildServerLauncher.cs` | exists |
| path | `scripts/Verify-PlanAnchors.ps1` | exists |

## Grounding (2026-12-20)
- `single-data` is a JSON rewrite of default-shaped bodies (`SingleDataWireShape`: FlattenPage, RenameSuccessData,
  HoistErrorData, MapPaths). Server internals, pagers and stored envelopes use the default keys.
- `SuccessData` has no `JsonPropertyName`, so renaming it changes the JSON key; the rename and `WireKeys.SuccessData`
  must change in one step. 1,349 references in 206 files (98 product).
- 71 wire goldens (62 default, 9 `Shape.*`); 17 `.ps1` files mention the keys or the converter. No tool description
  names `successData.fullResults` (the outline's claim is stale).
- No converter: `RunTestOnFixtureTests`, `StopAdherenceControlRunTestTests`, `ResultOverride`, `TranscriptToolHost`,
  `scripts/Verify-PlanAnchors.ps1` (anchors would falsely miss after the flip).
- Saved old-layout files: run transcripts read by the `Get-*` and `eval-review` scripts, ModelEval `TestData`
  transcripts, stored `largeresults` (7 days).
- Proposal result envelope D44 renames to `Data` and `Error`; the outline names only `Data`.
- The offload pointer keeps `errorData` nested (`HoistErrorData` NOTE).

## Risks and open decisions
- Session 0d0e5910: area plan 5 landed (63d9835fb); area plan 4 runs in main (MemberMove/SignatureEdit,
  Services.Basic/Refactoring, LedgerEntryBase, their tests, `docs/known-*.txt`).
- Re-ground when picked up: counts and anchors are from 2026-12-20, and Phase 6 will have moved envelope types.
- Implementer defaults: rename to `Data` and `Error` (D44); offload pointer flat too; convert ModelEval sample
  transcripts; `Verify-PlanAnchors.ps1` updated in the same step as the flip.
- Low-likelihood: `GetLargeResult` on a pre-flip stored file refuses with the existing older-version `NotFound`; a
  sub-agent child from an older ref is read tolerantly.
