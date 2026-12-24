# Finding: the four architecture initiatives improve the code, but the library goal has unowned and unenforced gaps

**Status:** OPEN 2026-12-22. Review only; no fix decided. Each gap has an INBOX line dated 2026-12-22 22:55 for triage.

## Context

Owner-requested review on 2026-12-22: is the repo's direction improving architecture, maintainability and
flexibility? Four read-only reviews (one per initiative) were checked against source at HEAD `b0014894e`:

- [plan_roadmap_layering_and_project_splits.md](../plans/plan_roadmap_layering_and_project_splits.md) (layering roadmap)
- [proposal_pwm_composition_facade.md](../proposals/proposal_pwm_composition_facade.md) (PWM facade)
- [proposal_throw_typed_exceptions_not_failure_results.md](../proposals/proposal_throw_typed_exceptions_not_failure_results.md) (typed exceptions)
- [proposal_engines_report_facts_tool_layer_writes_text.md](../proposals/proposal_engines_report_facts_tool_layer_writes_text.md) (engines report facts)

Measured against the CLAUDE.md Architecture rules and the roadmap "Target state": `Engines.*` and `Services.*`
are a library any .NET app could use (typed facts, no tool names, no MCP), layering is one-way, `Common` is small.
Counts below are text-search counts on 2026-12-22 unless marked; they are a baseline, not exact.

## Scorecard

| Initiative | Goal | State 2026-12-22 | Meeting it? |
| --- | --- | --- | --- |
| Layering roadmap | One-way layers; small `Common`; engines/services as a library | Phases 0-5, 6a, 6b done; 6c-6f are four drafts, all "readiness round 1 not ready" | Mostly. No upward csproj edge; Basic/Advanced split enforced; `Common` 39.6k -> 30.8k lines, 58 root-namespace files |
| Typed exceptions | Failures throw typed exceptions; results carry success only | `SentinelException` family built (`Common/ErrorVocabulary/SentinelException.cs:21-386`); `ResultErrorException` 187 -> 6 sites, all in `Server.*`/`Tools.*`; failure `EditOutcome` values gone | Yes for throws; returned failures remain unenforced (gap 2) |
| Engines report facts | Engines/services emit facts; `Rendering` writes text | ~58 renderers, ~52 `IEngineHint` fact types, `FactRendererCoverageTests`; `ToolCallHint` absent from `Engines.*`/`Services.*`/`Git` | Yes for the ratcheted idiom; bare tool names in literals remain (gap 2) |
| PWM facade | 300-500 line hub, 4 interfaces, fake replaced by real hub | P0-P6b done; PWM 1,743 lines, 124 members; P7 approved, not started | Real for state, partial for behaviour (gap 5) |

## What is broken

1. **The MCP SDK reaches below the tool layer, and no plan owns removing it (verified).**
   `RoslynSentinel.Common/RoslynSentinel.Common.csproj:18` references `ModelContextProtocol` 2.5.0, so every project
   gets it transitively; 13 `Common` files use it. 13 service files still expose tool-shaped methods
   (`XxxTool(ToolCallReason reason, [Consumes(DataTag...)] ..., [ToolOption(...)] ...)`), many taking
   `RequestContext<CallToolRequestParams>` and `IProgress<ProgressNotificationValue>`: `AsyncifyService.cs` (20 hits,
   e.g. lines 81, 85, 250, 383), `AdvancedRefactoringService.cs` (10), `IntelligenceService.cs` (7), `ScanService.cs`
   (6), plus `CoreRefactoringService`, `RefactoringStructuralService`, `DocumentationService`,
   `RefactoringSignatureService`, `CommentingService`, `WholeFileWriteService`, `GitService`. The roadmap's Phase 6
   "Done when" checks only `Common` and `ToolCallContext`/`AgentLoop`; no TODO, INBOX line or open plan names this.

2. **Ratchets measure one idiom, not the rule (verified).**
   - `EngineToolNameRatchetTests.cs:19` counts only the identifiers `ToolCallHint`, `ActiveToolSurface`,
     `isToolActive`, `isCallable`; `ToolHintRatchetTests` needs a trigger word ("Call ", "Use "). About 151 string
     literals in `Engines.*`/`Services.*` name a tool (~113 in `Services.Basic`: `WorkspaceFileEditService` 52,
     `WholeFileWriteService` 47). Most are subject labels ("MoveFile: ..."); some are advice:
     `WholeFileWriteService.cs:69` ("Use operation=ReplaceFile to overwrite"), `MoveSetPlanner.cs:173`
     ("Options: LoadSolution with forceReload..."), `RenameLifter.cs:229`, `ImpactAnalyzer.cs:105`.
     `CodeAugmentEngine.cs:448,470,503` names "convert_foreach_linq", which looks like a stale tool name (hypothesis).
     So `docs/known-service-tool-names.txt` = 0 and `reference_tool_response_pipeline.md:177` ("Services no longer
     name tools") overstate the cleanup.
   - No ratchet counts returned failures: about 40 `new ResultError(` sites in `Engines.*`/`Services.*`
     (`CopyAndObsolete*` 13, `SubAgentModelRun` 8, `TestCategoryTaggingEngine` 5, `RefactoringToolHelpers` 3, singles)
     and 35 `MsAugmentResult.Fail(` calls (`MsToolAugmentEngine` 14, `CodeAugmentEngine` 11,
     `MoveMemberCallBindingCheck` 7, `TestingEngine` 2).
   - No ratchet asserts the project graph direction (Engines never reference Services, Services never reference
     Tools); it holds today by layout only.

3. **The typed-exceptions rule and PWM P7 disagree on chokepoint refusals (hypothesis from reading, not traced).**
   The exceptions proposal (Q3, around line 42) says a refusal that changed nothing throws (`EolChangeRefused`,
   `CollateralChangeRefused`, `ConfirmationRequired`). The approved
   [plan_pwm_p7_write_chokepoint_pipeline.md](../plans/closed/plan_pwm_p7_write_chokepoint_pipeline.md) (lines 87-99) keeps
   guards returning `ApplyChangesResult?` with 11 `Refuse` sites, and Step 2 moves the tool-named "Next: re-read..."
   text from `WriteRefusal.TryMap` into a `WriteRefusalText` in `Common` instead of turning it into facts. The plan
   does not cite the proposal or record a throw-versus-return decision.

4. **Half-migrations leave dual patterns (verified).**
   - Services rebuild a returned failure into an exception, the round trip the exceptions proposal removed, one
     layer up: `WriteRefusal.ToException(new ResultError(...))` in `IntelligenceService.cs:138`,
     `AsyncifyService.cs:322`, `AdvancedRefactoringService.cs:216`, `RefactoringExtractionDocsService.cs:292`,
     `TestCategoryTaggingService.cs:218`, `CoreRefactoringService.cs:741`, `QualifyCrefsService.cs:122`.
   - `FailureRouter` (`Common`) picks a tool from `ToolGraph` and sets `ItemFailure.SuggestedTool`, a third carrier of
     tool names to the wire, used by `AsyncifyService.cs:1393,1432`; no ratchet sees it.
   - The roadmap (line 237) says `ToolErrorMapper` leaves `Services.Core`; it is still at `Services.Core/ToolErrorMapper.cs`.
   - 18 below-layer files import `Services.Core.Hints` because `ToolCallHint` lives in `Common` under a `Services.*`
     namespace (`ToolCallHint.cs:6`); layering is nominal there until Phase 6e.

5. **PWM decomposition is real for state, partial for behaviour (verified).**
   No helper takes PWM; `WorkspaceKernel`, `FileBaseline`, `DriftList`, `PendingFoldQueue`, `WorkspaceLoadTracker`,
   `EditAttributionState` own their data. Remaining:
   - The chokepoint (`ApplyProposedChangesCoreAsync` 724-1314 plus helpers to 1659, ~950 lines) is still PWM code
     on PWM fields (`_failedChangesCache` line 57, `TODO: P7` at 1321, 1395, 1448, 1480).
   - Watcher admission policy (`AcceptWatcherEvent`, 449-481) stays in PWM; helpers get late-bound delegates into
     PWM state (`() => _fileWatcher!`, `() => _disposed`, `() => BaseRepoDirectory`).
   - `_pendingFolds`, `_driftList`, `_fileBaseline` each have several writers (encapsulated, but not one owner).
   - PWM declares 7 types (line 46), redundantly with what `IWorkspaceManager` aggregates; the "4 interfaces" target
     is unmet. About 19 test seams remain on PWM.
   - `FakeWorkspaceManager` (`Tests/Fakes/FakeWorkspaceManager.cs:32`) still implements `IRateLimiter` and
     `IObservedContentLedger` with its own `_observedHashes`, reimplements the chokepoint (264-422), and
     `ObservedContentLedgerFakeParityTests` remains.
   - P7 reaches ~800 lines by its own estimate (Q16, lines 129-133); the rest depends on undesigned plans
     (two interfaces, test-double end state, expected-write registry, test seams).

6. **`Engines.Core` risks becoming a second `Common` (verified sizes; risk is inference).**
   `Engines.Core` is 105 files / 22.9k lines; the Phase 6c draft would add ~100 hub-family files (121 across seven
   families). The drafts' own readiness reviews note 6c contradicts vertical-by-area and that the `MoveFile` set-moves
   plan would make `Git` depend on `Engines.Core` (`plan_movefile_set_moves.md:229`), an upward edge. `Common` still
   holds engines and services (`ValidationEngine`, `ValidateAndApplyService`, `ScopedOperationLedgerEngine`,
   `DiffEngine`, `ToolsetService`), and 19 `Tools.*` files still `using` Engines/Git namespaces.

7. **Doc drift and process overhead (verified).**
   - The engines-report-facts proposal (119 KB, ~1,080 lines) describes mechanisms with zero source hits
     (`IHasEngineHints`, `IResultHintApplier`, `HintRenderContext`, `IEngineHintRenderer`, `ApplyHints`,
     `HintsRendered`; D-Q60 to D-Q125); its Status stops at 4.1c while the roadmap says Phase 5 is complete.
   - The typed-exceptions proposal's "Start here" lists S3, Q4, S4/S5 as next though its body records S4 done;
     `reference_exception_wire_routes.md` (stamped CURRENT 2026-12-04) still says 146 mapper sites (now 15) and lists
     `SubAgentLaunchException` outside the family (it now derives from `SentinelException`, `SubAgentRunNaming.cs:74`).
   - `reference_architecture_map.md` says `Services.Advanced -> ... Engines.Basic` at line 32 and the opposite at
     line 40; line 27 says Engines still build `ToolCallHint` (they do not); header still reads CURRENT 2026-10-09.
   - The roadmap's "Interim" figures (16 engine uses, 59 root files) predate the baselines (10, 58).
   - Status lines have grown into commit-hash lists (PWM proposal line 3); 22 open plans, 240 closed, an 844-line master plan.
   - Handoff `.claude/handoff/2026-12-16_acc829c2.md` ("paused at Step 5") is stale: that plan is IMPLEMENTED.

8. **Some moves are relocation without payoff yet (partly inference).** 158 test files moved to `Tests.Services.*`;
   24 still name tool classes. `Engines.Analysis` and `Engines.Modernization` are still empty.

## Root cause

- **Enforcement targets idioms, not rules.** Each initiative built a ratchet for the pattern it was migrating
  (`ToolCallHint`, `ResultErrorException`), so a different spelling of the same violation (a literal, a returned
  `ResultError`, `SuggestedTool`, an MCP type in a signature) is invisible and the baselines read as done.
- **No initiative owns the MCP boundary below `Tools.*`.** The roadmap scopes SDK removal to `Common` only; the
  service-side tool-shaped methods predate the facts/exceptions work and fall between plans.
- **Initiatives are designed in separate sessions.** The P7 plan was designed against PWM's internals and did not
  pick up the exceptions proposal's chokepoint rule (gap 3).
- **Status lives in prose.** Proposals record progress inline instead of being superseded by the roadmap, so they
  drift once the work moves on.

## Why it matters

The stated mission makes `Engines.*`/`Services.*` a reusable library. Gaps 1, 2 and 4 mean that is not yet true and,
worse, the green ratchets say it is. Gap 3 risks reshaping the write chokepoint (the most-used write path) twice.
Gap 6 can undo the `Common` shrink by moving the junk drawer one project up. Gap 7 means a fresh session reading the
proposals as guides gets an outdated picture.

## Recommendation

Ranked by leverage; nothing here is decided.

1. Add three ratchets before more file moves: no `ModelContextProtocol` package or namespace below `Tools.*`; the
   project-graph direction (Engines -/-> Services -/-> Tools); a shrink-only count of `new ResultError(` and
   `MsAugmentResult.Fail(` in `Engines.*`/`Services.*`. Optionally widen the tool-name ratchet to literals that
   start with a tool name followed by advice.
2. Settle throw-versus-return for chokepoint refusals inside the PWM P7 plan before it runs (gap 3).
3. Plan the MCP removal below `Tools.*`: move `XxxTool` methods and `RequestContext`/progress plumbing up into
   `Tools.*`, with services taking `IProgress<T>` of a library type.
4. Rebase Phase 6c on areas rather than hub families, or accept `Engines.Core` growth explicitly in the roadmap.
5. Mark the engines-report-facts proposal SUPERSEDED (pointing to the roadmap "Target state" and
   `reference_tool_response_pipeline.md`); refresh `reference_architecture_map.md` and
   `reference_exception_wire_routes.md`; close the stale handoff.

## Out of scope

- Test pass state: no build or test run was made for this review.
- Classifying all ~151 tool-name literals as label versus advice, and all ~229 `catch (Exception)` sites.
- The closed sub-plans' individual claims and the engines-report-facts decision log line by line.
