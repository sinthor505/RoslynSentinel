# Finding: the structure now matches the target architecture; tool-shaped services and two unenforced rules remain

**Status:** OPEN 2026-12-25. Gaps 3, 5 and 6 are closed; gaps 1, 2, 4 and 7 are open in part. Gap 1 is APPROVED 2026-12-26: [plan_service_api_library_shape.md](../plans/plan_service_api_library_shape.md). Gap 2 is APPROVED 2026-12-26: [plan_failure_and_tool_name_ratchets.md](../plans/plan_failure_and_tool_name_ratchets.md).

## Context

Owner-requested review, first made 2026-12-22 at `b0014894e`, re-measured 2026-12-23 at `1e2f848f8` and 2026-12-25 at
`7c6151e13` (314 commits later). Question: does the repo's direction improve architecture, maintainability and
flexibility? The four initiatives:

- [plan_roadmap_layering_and_project_splits.md](../plans/plan_roadmap_layering_and_project_splits.md) (layering roadmap)
- [proposal_pwm_composition_facade.md](../proposals/proposal_pwm_composition_facade.md) (workspace manager facade)
- [proposal_throw_typed_exceptions_not_failure_results.md](../proposals/proposal_throw_typed_exceptions_not_failure_results.md) (typed exceptions)
- [proposal_engines_report_facts_tool_layer_writes_text.md](../proposals/proposal_engines_report_facts_tool_layer_writes_text.md) (engines report facts)

Measured against the CLAUDE.md Architecture rules and the roadmap "Target state". Counts are text-search counts: a
baseline, not exact. Small differences between dates can come from the search used. No build or test was run.
Layering roadmap Phase 6e (the rest of `Common`) was at Step 11 of 11 (docs and close-out) when this was measured.

## Scorecard

| Goal | 2026-12-22 | 2026-12-25 | Met? |
| --- | --- | --- | --- |
| One-way layers | Held by layout only | `ProjectDirectionRatchetTests`, empty baseline; no `using` of a higher layer below `Services.*` | Yes |
| Small `Common` | About 300 files / 30.8k lines, 58 root-namespace files | 160 files / 13.6k lines, 0 root-namespace files; four interim groups accepted by the Phase 6e plan | Yes |
| No MCP SDK below the tools | `Common` referenced it, so every project did | Only the MCP clients `AgentLoop` and `SubAgent.Harness` use it; `SdkReferenceRatchetTests` | Yes |
| Workspace manager is a facade | Write path, drift, status and candidates inside it | Every interface it implements is a view of its own job; those responsibilities moved out | Yes, small residue (gap 5) |
| Failures are thrown | Chokepoint refusals returned | A refused write throws; `ApplyChangesResult` means success | Mostly (gaps 2, 4) |
| Engines and services never name a tool | `ToolCallHint` gone from both, literals remain | Hint types moved to `Tools.Core/Hints`; literals remain | Mostly (gap 2) |
| Services usable as a library | 63 tool-shaped methods | 63 tool-shaped methods | No (gap 1) |

## What is broken

Gap numbers are kept from the 2026-12-22 version because other docs cite them.

1. **Services are still tool-shaped, and no plan owns it (OPEN; the SDK half is closed).**
   - 63 `...Tool(` methods in 14 `Services.*` files, unchanged since 2026-12-23. Largest: `AsyncifyService` 15,
     `AdvancedRefactoringService` 10, `IntelligenceService` 7.
   - `ToolCallReason` appears in 30 service files. `[ToolOption]` also remains (5 files); the Phase 6e plan keeps it by
     owner decision.
   - No open plan or `TODO.md` entry covers this. `plan_tool_boundary_design.md` has only the JSON layout left. The
     draft `plan_declared_result_types.md` changes the declared return types of `Services.Core` and `Services.Basic`
     methods, and excludes `Services.Advanced`, which holds most of the tool-shaped ones.
   - Closed: MCP SDK types and the package reference
     ([plan_sdk_free_below_tools.md](../plans/closed/plan_sdk_free_below_tools.md)), and `Services.Advanced` -> `AgentLoop`
     ([plan_subagent_layering_phase6f.md](../plans/closed/plan_subagent_layering_phase6f.md)).

2. **Two rules have no test behind them (OPEN).**
   - Returned failures: about 48 `new ResultError(` sites in `Engines.*` (32) and `Services.*` (16), against about 40
     before; `MsAugmentResult.Fail(` in `MsToolAugmentEngine` 14, `CodeAugmentEngine` 11. Nothing counts either.
     `ResultErrorException` does have a ratchet (6 sites, all `Tools.*`/`Server.*`).
   - Tool names in text: `EngineToolNameRatchetTests` counts identifiers, and `ToolHintRatchetTests` needs a trigger word,
     so a baseline of 0 does not mean no tool is named. Advice still in literals: `WholeFileWriteService.cs:73`
     ("Use operation=ReplaceFile"), `MoveSetPlanner.cs:173` ("Options: LoadSolution..."), `RenameLifter.cs:229`,
     `MoveFileCycleRefusal.cs:68,76`, `WorkspaceReadNavigationService.cs:727`, `CodeAugmentEngine.cs:499`
     (`convert_foreach_linq`, which no tool here declares).
   - Closed: the project-graph direction ratchet. New since the first version: `LayerReturnShapeRatchetTests` and the
     tool return-shape baselines, which cover result shapes but not returned failures.

3. **Chokepoint refusals: throw or return (CLOSED).** Guards throw an internal `WriteRefusedException`, which becomes
   `WriteRejectedException` or `PartialWriteException` for callers
   ([plan_apply_changes_result_outcome.md](../plans/closed/plan_apply_changes_result_outcome.md)). Residue:
   `ApplyChangesResult` still implements the obsolete `IOperationResult`.

4. **Half-migrations (PARTLY).**
   - `WriteRefusal.ToException(new ResultError(...))` still turns a built result into an exception: 7 service sites and
     16 engine sites (`ChangeNamespaceEngine` 8, `CopyAndObsoleteCallerRewrite` 6, `RefactoringToolHelpers` 2).
   - `ToolErrorMapper` is still in `Services.Core`, although the roadmap says it goes.
   - Closed: `FailureRouter` and `ItemFailure.SuggestedTool` are deleted; no file below `Services.*` imports a
     `Services.*` or `Tools.*` namespace.

5. **Workspace manager decomposition (CLOSED, small residue).**
   - The write path is `WriteChokepoint`, drift and watcher admission `WorkspaceDriftTracker`, status
     `WorkspaceStatusReporter`, candidates `SolutionCandidateSource`. `FakeWorkspaceManager` runs the real manager and
     chokepoint over `InMemoryFileSystem`
     ([plan_pwm_test_double_real_hub.md](../plans/closed/plan_pwm_test_double_real_hub.md)).
   - Residue in the manager: symbol-handle tracking that is written and never read, and test seams.
   - Residue in the double: it still substitutes drift, rate limiter, candidates and parts of status, load state and
     reads. 28 direct disk calls bypass the file-system seam in `Engines.Core.Workspace`
     (`docs/known-workspace-disk-access.txt`); the `Services.Basic` file-edit services bypass it too and are not ratcheted.

6. **`Engines.Core` as a second `Common` (CLOSED as a structural risk; watch the size).** It grew from 105 files / 22.9k
   lines to 203 / 31.4k when the hub families moved in, but it is foldered by area and `Git` does not depend on it.
   `Support/` (29 files) is the folder without an area.

7. **Doc drift (PARTLY).**
   - `reference_exception_wire_routes.md` is stale (146 mapper sites, now 13; moved and removed files) and is not in
     Phase 6e Step 11's list.
   - The engines-report-facts proposal still describes mechanisms that were never kept (`IHasEngineHints`,
     `HintRenderContext`, `ApplyHints`) and its Status stops at Phase 4.1c. The workspace manager proposal still says
     PROPOSED although every phase is done.
   - `reference_architecture_map.md` and the roadmap's Status and "Interim" table are being refreshed by Phase 6e Step 11.

8. **Withdrawn.** The first version said `Engines.Analysis` and `Engines.Modernization` were empty; they held 17 and 3
   files. The service-test move is finished and ratcheted (`ServiceTestPlacementRatchetTests`).

### Write-safety defects found on the way

These are behaviour bugs in `WriteChokepoint`, not architecture gaps. All are READY in [TODO.md](../TODO.md).

- `RefuseIfConcurrentEdit` and `RefuseIfForeignWriteBreaksBuildAsync` log a warning and let the write through when the
  guard itself throws.
- `RollbackAsync` deletes a file whose pre-image is null, and `CapturePreImagesAsync` stores null for a failed read as
  well as for a missing file. A file that could not be read, was written, and is then rolled back is lost.
- `RetryFailedChangesAsync` can overwrite newer edits and records no undo.

## Progress

| Item | State | Effort |
| --- | --- | --- |
| Gap 1: tool-shaped service methods ([plan](../plans/plan_service_api_library_shape.md)) | approved, after `plan_declared_result_types` | L |
| Gap 2: ratchets for returned failures and tool names in text ([plan](../plans/plan_failure_and_tool_name_ratchets.md)) | approved, after the overnight run of 2026-12-25 (session 17099ddd) | M |
| Gaps 3, 5 and 6 | done | - |
| Gap 4: half-migrations | partial | U |
| Gap 7: doc drift | partial | U |

## Root cause

- **Ratchets are built for the pattern being migrated, not for the rule.** This held for gaps 1, 2 and 4. Where a
  rule-level ratchet was added (project direction, SDK references, return shapes), the gap closed and stayed closed.
- **The service API was never in a plan's scope.** The SDK plan removed protocol types from the signatures but left the
  tool-shaped methods, and each later plan listed them as somebody else's.
- **Status lives in prose**, so proposals drift once the roadmap takes over.

## Why it matters

`Engines.*` and `Services.*` are meant to be a library any .NET app could use. The layers and dependencies now allow
that, but the service methods themselves still read as tool calls. Without a count, gap 2 can grow while every baseline
stays green.

## Recommendation

Ranked by leverage. Item 1 is decided and queued; the rest is open.

1. Fix the write-safety defects before any new restructuring.
2. Design the service API: names without `Tool`, no `ToolCallReason` parameter, declared results. Settle it together with
   `plan_declared_result_types.md`, since both change the same signatures.
3. Add shrink-only ratchets for returned failures (`new ResultError(`, `MsAugmentResult.Fail(`) and for tool names in
   string literals in `Engines.*` and `Services.*`.
4. Finish gap 4: throw the typed exception directly at the 23 `ToException` sites, and settle where `ToolErrorMapper` goes.
5. Mark the engines-report-facts proposal SUPERSEDED, close the workspace manager proposal, and refresh
   `reference_exception_wire_routes.md`.

## Out of scope

- Test pass state: no build or test run was made.
- Classifying every tool-name literal as label or advice, and every broad `catch (Exception)`.
- Whether tool classes hold logic, or `Server.*` holds solution logic: not checked.
